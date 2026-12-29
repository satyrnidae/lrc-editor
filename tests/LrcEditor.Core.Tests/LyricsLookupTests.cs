// Tests for LyricsLookup: the MusicBrainz and Musixmatch answers are read, the free plan notice is removed, and a
// lookup uses the canonical artist and title. The HTTP calls go to a fake handler.
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LrcEditor.Core.Tests;

public sealed class LyricsLookupTests
{
    private const string KEY = "test-key";
    private const char LF = (char)10;
    private static readonly char BS = (char)92;

    private const string MUSICBRAINZ_ANSWER = """
        {"recordings":[
          {"id":"a","title":"Other Song","length":180000,"artist-credit":[{"name":"Someone","joinphrase":""}]},
          {"id":"b","title":"Song Name","length":241000,"artist-credit":[
            {"name":"Artist A","joinphrase":" feat. "},{"name":"Artist B","joinphrase":""}]},
          {"id":"c","title":"Song Name","length":200000,"artist-credit":[{"name":"Artist A","joinphrase":""}]},
          {"id":"d","title":"","artist-credit":[{"name":"Artist A","joinphrase":""}]}
        ]}
        """;

    /// <summary>Returns a fake Musixmatch answer. A null body gives an answer with no lyrics.</summary>
    private static string Musixmatch(int status, string? lyricsBody = null) =>
        JsonSerializer.Serialize(new
        {
            message = new
            {
                header = new { status_code = status },
                body = lyricsBody is null ? null : new { lyrics = new { lyrics_body = lyricsBody } },
            },
        });

    private sealed class RoutingHandler(Func<Uri, string> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        public List<string> UserAgents { get; } = [];

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        /// <summary>The number of requests that get a 503 before the handler answers with Status.</summary>
        public int BusyCount { get; init; }

        public TimeSpan? RetryAfter { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            UserAgents.Add(request.Headers.UserAgent.ToString());
            if (Requests.Count <= BusyCount)
            {
                var busy = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                if (RetryAfter is { } wait) busy.Headers.RetryAfter = new RetryConditionHeaderValue(wait);
                return Task.FromResult(busy);
            }
            var body = respond(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent(body),
            });
        }
    }

    [Fact]
    public void ParseRecordings_JoinsCreditsAndReadsLengthInSeconds()
    {
        var recordings = LyricsLookup.ParseRecordings(MUSICBRAINZ_ANSWER);

        Assert.Equal(3, recordings.Count);
        Assert.Equal(new MusicBrainzRecording("Song Name", "Artist A feat. Artist B", 241), recordings[1]);
        Assert.Equal(new MusicBrainzRecording("Song Name", "Artist A", 200), recordings[2]);
    }

    [Fact]
    public void ParseRecordings_NoRecordingsArray_ReturnsEmpty()
    {
        Assert.Empty(LyricsLookup.ParseRecordings("{}"));
    }

    [Fact]
    public void Rank_ExactTitleAndClosestLength_First()
    {
        var recordings = LyricsLookup.ParseRecordings(MUSICBRAINZ_ANSWER);
        var query = new LyricsQuery("artist a", "song name", 199);

        var ranked = LyricsLookup.Rank(recordings, query);

        Assert.Equal(new MusicBrainzRecording("Song Name", "Artist A", 200), ranked[0]);
        Assert.Equal(new MusicBrainzRecording("Song Name", "Artist A feat. Artist B", 241), ranked[1]);
    }

    [Fact]
    public void Rank_NoExactTitle_KeepsEveryRecording()
    {
        var recordings = LyricsLookup.ParseRecordings(MUSICBRAINZ_ANSWER);

        Assert.Equal(3, LyricsLookup.Rank(recordings, new LyricsQuery("Artist A", "Song", null)).Count);
    }

    [Fact]
    public void EscapePhrase_EscapesQuoteAndBackslash()
    {
        var input = $"a\"b{BS}c";

        Assert.Equal($"a{BS}\"b{BS}{BS}c", LyricsLookup.EscapePhrase(input));
    }

    [Fact]
    public void MusixmatchLyrics_RemovesFreePlanNotice()
    {
        var body = $"First line{LF}Second line{LF}{LF}******* This Lyrics is NOT for Commercial use *******{LF}(1) x";

        var text = LyricsLookup.MusixmatchLyrics(Musixmatch(200, body));

        Assert.Equal($"First line{LF}Second line", text);
    }

    [Fact]
    public void MusixmatchLyrics_EmptyBody_ReturnsNull()
    {
        Assert.Null(LyricsLookup.MusixmatchLyrics(Musixmatch(200, "")));
        Assert.Null(LyricsLookup.MusixmatchLyrics(Musixmatch(404)));
    }

    [Fact]
    public void MusixmatchStatus_ReadsHeaderCode()
    {
        Assert.Equal(404, LyricsLookup.MusixmatchStatus(Musixmatch(404)));
        Assert.Equal(-1, LyricsLookup.MusixmatchStatus("{}"));
    }

    [Fact]
    public async Task SearchAsync_NoKey_StillSearchesMusicBrainz()
    {
        var handler = new RoutingHandler(_ => MUSICBRAINZ_ANSWER);
        var lookup = new LyricsLookup(new HttpClient(handler), null);

        var ranked = await lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), CancellationToken.None);

        Assert.False(lookup.HasMusixmatchKey);
        Assert.Equal(3, ranked.Count);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task UserAgent_HasContactUrlForMusicBrainzOnly()
    {
        var handler = new RoutingHandler(uri => uri.Host == "musicbrainz.org" ? MUSICBRAINZ_ANSWER : Musixmatch(404));
        var lookup = new LyricsLookup(new HttpClient(handler), KEY);
        var query = new LyricsQuery("Artist A", "Song Name", null);

        await lookup.SearchAsync(query, CancellationToken.None);
        await lookup.FetchAsync(LyricProvider.Lrclib, query, CancellationToken.None);
        await lookup.FetchAsync(LyricProvider.Musixmatch, query, CancellationToken.None);

        Assert.Equal(["LrcEditor/1.0 (https://github.com/satyrnidae/lrc-editor)", "LrcEditor/1.0", "LrcEditor/1.0"],
            handler.UserAgents);
    }

    [Fact]
    public async Task SearchAsync_Busy_WaitsLongerAndTriesAgain()
    {
        var waits = new List<double>();
        var handler = new RoutingHandler(_ => MUSICBRAINZ_ANSWER) { BusyCount = 3 };
        var lookup = new LyricsLookup(new HttpClient(handler), null, RecordWait(waits));

        var ranked = await lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), CancellationToken.None);

        Assert.Equal(3, ranked.Count);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal([1, 2, 4], waits);
    }

    [Fact]
    public async Task SearchAsync_AlwaysBusy_ThrowsAfterFiveAttempts()
    {
        var waits = new List<double>();
        var handler = new RoutingHandler(_ => MUSICBRAINZ_ANSWER) { BusyCount = int.MaxValue };
        var lookup = new LyricsLookup(new HttpClient(handler), null, RecordWait(waits));

        var error = await Assert.ThrowsAsync<LyricsLookupException>(() =>
            lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), CancellationToken.None));

        Assert.Contains("503", error.Message);
        Assert.Equal(5, handler.Requests.Count);
        Assert.Equal([1, 2, 4, 8], waits);
    }

    [Fact]
    public async Task SearchAsync_Busy_UsesRetryAfter()
    {
        var waits = new List<double>();
        var handler = new RoutingHandler(_ => MUSICBRAINZ_ANSWER)
        {
            BusyCount = 1,
            RetryAfter = TimeSpan.FromSeconds(5),
        };
        var lookup = new LyricsLookup(new HttpClient(handler), null, RecordWait(waits));

        await lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), CancellationToken.None);

        Assert.Equal([5], waits);
    }

    [Fact]
    public async Task SearchAsync_OtherError_IsNotTriedAgain()
    {
        var handler = new RoutingHandler(_ => "{}") { Status = HttpStatusCode.BadRequest };
        var lookup = new LyricsLookup(new HttpClient(handler), null, RecordWait([]));

        await Assert.ThrowsAsync<LyricsLookupException>(() =>
            lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), CancellationToken.None));

        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "no json")]
    [InlineData(HttpStatusCode.OK, "[]")]
    public async Task SearchAsync_Fails_FetchStillWorksWithTheTags(HttpStatusCode status, string answer)
    {
        var handler = new RoutingHandler(uri => uri.Host == "musicbrainz.org"
            ? answer
            : JsonSerializer.Serialize(new { plainLyrics = "Hi" })) { Status = status };
        var lookup = new LyricsLookup(new HttpClient(handler), null, RecordWait([]));
        var tags = new LyricsQuery("Artist A", "Song Name", 200);

        await Assert.ThrowsAsync<LyricsLookupException>(() => lookup.SearchAsync(tags, CancellationToken.None));
        handler.Status = HttpStatusCode.OK;
        var result = await lookup.FetchAsync(LyricProvider.Lrclib, tags, CancellationToken.None);

        Assert.Equal(new LyricsResult("Hi"), result);
    }

    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("The wait has no end.");
        }
    }

    [Fact]
    public async Task SearchAsync_NoAnswer_FailsAfterTheTimeout()
    {
        var lookup = new LyricsLookup(new HttpClient(new SilentHandler()), null, RecordWait([]),
            TimeSpan.FromMilliseconds(50));

        var error = await Assert.ThrowsAsync<LyricsLookupException>(() =>
            lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), CancellationToken.None));

        Assert.Contains("did not answer", error.Message);
    }

    [Fact]
    public async Task SearchAsync_CancelBeforeAnAnswer_IsNotAFailure()
    {
        using var cts = new CancellationTokenSource(50);
        var lookup = new LyricsLookup(new HttpClient(new SilentHandler()), null, RecordWait([]));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), cts.Token));
    }

    [Fact]
    public async Task SearchAsync_CancelDuringWait_Stops()
    {
        using var cts = new CancellationTokenSource();
        var handler = new RoutingHandler(_ => MUSICBRAINZ_ANSWER) { BusyCount = int.MaxValue };
        var lookup = new LyricsLookup(new HttpClient(handler), null, (wait, ct) =>
        {
            // The lookup ends before the test does.
            // ReSharper disable once AccessToDisposedClosure
            cts.Cancel();
            return Task.Delay(wait, ct);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            lookup.SearchAsync(new LyricsQuery("Artist A", "Song Name", null), cts.Token));

        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(1, null, 1)]
    [InlineData(2, 1, 2)]
    [InlineData(1, 60, 10)]
    [InlineData(1, -5, 1)]
    public void RetryDelay_UsesTheLongerWaitUpToTheLimit(int attempt, int? retryAfter, int expected)
    {
        TimeSpan? server = retryAfter is { } s ? TimeSpan.FromSeconds(s) : null;

        Assert.Equal(TimeSpan.FromSeconds(expected), LyricsLookup.RetryDelay(attempt, server));
    }

    /// <summary>Returns a wait that stores its length in seconds and ends at once.</summary>
    private static Func<TimeSpan, CancellationToken, Task> RecordWait(List<double> waits) => (wait, _) =>
    {
        waits.Add(wait.TotalSeconds);
        return Task.CompletedTask;
    };

    [Fact]
    public async Task FetchAsync_MusixmatchNoKey_ThrowsWithoutRequest()
    {
        var handler = new RoutingHandler(_ => "{}");
        var lookup = new LyricsLookup(new HttpClient(handler), null);

        var error = await Assert.ThrowsAsync<LyricsLookupException>(() =>
            lookup.FetchAsync(LyricProvider.Musixmatch, new LyricsQuery("Artist A", "Song Name", null),
                CancellationToken.None));

        Assert.Contains("Tools > Options", error.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task FetchAsync_Lrclib_SendsTitleArtistAndDuration()
    {
        var handler = new RoutingHandler(_ => JsonSerializer.Serialize(new { plainLyrics = $"Hi{LF}There" }));
        var lookup = new LyricsLookup(new HttpClient(handler), null);

        var result = await lookup.FetchAsync(LyricProvider.Lrclib,
            new LyricsQuery("Artist A", "Song Name", 200), CancellationToken.None);

        Assert.Equal(new LyricsResult("Hi" + LF + "There"), result);
        var url = handler.Requests.Single().AbsoluteUri;
        Assert.StartsWith("https://lrclib.net/api/get?", url);
        Assert.Contains("track_name=Song%20Name", url);
        Assert.Contains("artist_name=Artist%20A", url);
        Assert.Contains("duration=200", url);
        Assert.DoesNotContain("apikey", url);
    }

    [Fact]
    public async Task FetchAsync_Lrclib_NotFound_ReturnsNull()
    {
        var handler = new RoutingHandler(_ => "{}");
        handler.Status = HttpStatusCode.NotFound;
        var lookup = new LyricsLookup(new HttpClient(handler), null);

        var result = await lookup.FetchAsync(LyricProvider.Lrclib,
            new LyricsQuery("Nobody", "Nothing", null), CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public void LrclibLyrics_SyncedOnly_StripsTimes()
    {
        var synced = $"[00:01.00] One{LF}[00:03.00] Two";
        var json = JsonSerializer.Serialize(new { plainLyrics = (string?)null, syncedLyrics = synced });

        Assert.Equal("One" + Environment.NewLine + "Two", LyricsLookup.LrclibLyrics(json));
    }

    [Fact]
    public void LrclibLyrics_Instrumental_ReturnsNull()
    {
        Assert.Null(LyricsLookup.LrclibLyrics("""{ "instrumental": true, "plainLyrics": null }"""));
    }

    [Fact]
    public async Task SearchAsync_ReturnsRankedRecordings()
    {
        var handler = new RoutingHandler(_ => MUSICBRAINZ_ANSWER);
        var lookup = new LyricsLookup(new HttpClient(handler), KEY);

        var ranked = await lookup.SearchAsync(new LyricsQuery("artist a", "song name", 199), CancellationToken.None);

        Assert.Equal(new MusicBrainzRecording("Song Name", "Artist A", 200), ranked[0]);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task FetchAsync_SendsChosenArtistTitleAndDuration()
    {
        var lyrics = $"Hello{LF}World";
        var handler = new RoutingHandler(_ => Musixmatch(200, lyrics));
        var lookup = new LyricsLookup(new HttpClient(handler), KEY);

        var result = await lookup.FetchAsync(LyricProvider.Musixmatch,
            new LyricsQuery("Artist A", "Song Name", 200), CancellationToken.None);

        Assert.Equal(new LyricsResult("Hello" + LF + "World"), result);
        var musixmatch = handler.Requests.Single().AbsoluteUri;
        Assert.Contains("q_artist=Artist%20A", musixmatch);
        Assert.Contains("q_duration=200", musixmatch);
        Assert.Contains($"apikey={KEY}", musixmatch);
    }

    [Fact]
    public async Task FetchAsync_NotFound_ReturnsNull()
    {
        var handler = new RoutingHandler(_ => Musixmatch(404));
        var lookup = new LyricsLookup(new HttpClient(handler), KEY);

        var result = await lookup.FetchAsync(LyricProvider.Musixmatch,
            new LyricsQuery("Nobody", "Nothing", null), CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task FetchAsync_RejectedKey_Throws()
    {
        var handler = new RoutingHandler(_ => Musixmatch(401));
        var lookup = new LyricsLookup(new HttpClient(handler), KEY);

        var error = await Assert.ThrowsAsync<LyricsLookupException>(() =>
            lookup.FetchAsync(LyricProvider.Musixmatch, new LyricsQuery("Nobody", "Nothing", null),
                CancellationToken.None));

        Assert.Contains("rejects the API key", error.Message);
        Assert.DoesNotContain(KEY, error.Message);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"error\"")]
    [InlineData("<html>")]
    public async Task FetchAsync_MusixmatchAnswerIsNotAnObject_SaysUnreadable(string answer)
    {
        var lookup = new LyricsLookup(new HttpClient(new RoutingHandler(_ => answer)), "key");
        var ex = await Assert.ThrowsAsync<LyricsLookupException>(() => lookup.FetchAsync(LyricProvider.Musixmatch,
            new LyricsQuery("Nobody", "Nothing", null), CancellationToken.None));
        Assert.Equal("Musixmatch sent an unreadable answer.", ex.Message);
    }
}
