// Finds the unsynced lyrics of a song. MusicBrainz gives the canonical artist, title and length of a recording.
// Musixmatch gives the lyrics text for that artist, title and length. Both services are only read. The song file
// never changes.
using System.Net;
using System.Text;
using System.Text.Json;

namespace LrcEditor.Core;

/// <summary>The artist and title of a song. DurationSeconds is null when the song length is unknown.</summary>
public sealed record LyricsQuery(string Artist, string Title, int? DurationSeconds);

/// <summary>A MusicBrainz recording. LengthSeconds is null when MusicBrainz has no length.</summary>
public sealed record MusicBrainzRecording(string Title, string Artist, int? LengthSeconds);

/// <summary>The lyrics text of a song.</summary>
public sealed record LyricsResult(string Text);

/// <summary>The services that give lyrics text. Musixmatch needs a key. LRCLIB needs none.</summary>
public enum LyricProvider
{
    Musixmatch,
    Lrclib,
}

/// <summary>A lookup that cannot run or that a service refuses. The message is shown to the user.</summary>
public sealed class LyricsLookupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Looks up lyrics in two steps. First MusicBrainz finds the recording. Then Musixmatch returns the lyrics for its
/// canonical artist and title. A missing Musixmatch key stops the lookup before any request is sent.
/// </summary>
public sealed class LyricsLookup(HttpClient http, string? musixmatchApiKey,
    Func<TimeSpan, CancellationToken, Task>? delay = null, TimeSpan? searchTimeout = null)
{
    /// <summary>The wait between MusicBrainz attempts. A test replaces it, so that the test does not wait.</summary>
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    private const string MUSICBRAINZ_URL = "https://musicbrainz.org/ws/2/recording/";
    private const string MUSIXMATCH_URL = "https://api.musixmatch.com/ws/1.1/matcher.lyrics.get";
    private const string LRCLIB_URL = "https://lrclib.net/api/get";
    private const string USER_AGENT = "LrcEditor/1.0";

    /// <summary>MusicBrainz asks for a contact address in the User-Agent. The other services get none.</summary>
    private const string MUSICBRAINZ_USER_AGENT = USER_AGENT + " (https://github.com/satyrnidae/lrc-editor)";

    /// <summary>
    /// The longest wait for one MusicBrainz answer. The lookup can go on without MusicBrainz, so it is short.
    /// </summary>
    private static readonly TimeSpan MUSICBRAINZ_TIMEOUT = TimeSpan.FromSeconds(15);

    private const int MUSICBRAINZ_LIMIT = 10;
    private const int MUSICBRAINZ_ATTEMPTS = 5;
    private static readonly TimeSpan FIRST_RETRY_DELAY = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MAX_RETRY_DELAY = TimeSpan.FromSeconds(10);
    private const int MUSIXMATCH_OK = 200;
    private const int MUSIXMATCH_UNAUTHORIZED = 401;
    private const int MUSIXMATCH_NOT_FOUND = 404;

    /// <summary>The line that the free Musixmatch plan adds after the lyrics. The lyrics before it are kept.</summary>
    private const string FREE_PLAN_NOTICE = "*******";

    /// <summary>True if a Musixmatch key is set. Without it, Musixmatch lookups send no request.</summary>
    public bool HasMusixmatchKey => !string.IsNullOrWhiteSpace(musixmatchApiKey);

    /// <summary>
    /// Returns the MusicBrainz recordings for the query, best match first. MusicBrainz needs no key. Throws
    /// <see cref="LyricsLookupException"/> if MusicBrainz cannot be reached or refuses the request. FetchAsync
    /// still works with the query then.
    /// </summary>
    public async Task<IReadOnlyList<MusicBrainzRecording>> SearchAsync(LyricsQuery query, CancellationToken ct)
    {
        var recordings = await SearchRecordingsAsync(query, ct);
        return Rank(recordings, query);
    }

    /// <summary>
    /// Returns the lyrics for the artist, title and length of the query from the chosen provider, or null if the
    /// provider has none. Throws <see cref="LyricsLookupException"/> if a Musixmatch key is missing, a service cannot
    /// be reached, or a service refuses the request.
    /// </summary>
    public async Task<LyricsResult?> FetchAsync(LyricProvider provider, LyricsQuery query, CancellationToken ct)
    {
        var text = provider switch
        {
            LyricProvider.Musixmatch => await FetchMusixmatchAsync(query, ct),
            LyricProvider.Lrclib => await FetchLrclibAsync(query, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
        return text is null ? null : new LyricsResult(text);
    }

    private async Task<string?> FetchMusixmatchAsync(LyricsQuery query, CancellationToken ct)
    {
        if (!HasMusixmatchKey) throw new LyricsLookupException("Musixmatch needs an API key in Tools > Options.");
        return await FetchLyricsAsync(query.Artist, query.Title, query.DurationSeconds, ct);
    }

    private async Task<string?> FetchLrclibAsync(LyricsQuery query, CancellationToken ct)
    {
        var url = $"{LRCLIB_URL}?track_name={Uri.EscapeDataString(query.Title)}"
                  + $"&artist_name={Uri.EscapeDataString(query.Artist)}"
                  + (query.DurationSeconds is { } seconds ? $"&duration={seconds}" : "");
        var (status, body, _) = await GetAsync(url, "LRCLIB", ct);
        if (status == HttpStatusCode.NotFound) return null;
        if (status != HttpStatusCode.OK) throw new LyricsLookupException($"LRCLIB answered {(int)status}.");
        try
        {
            return LrclibLyrics(body);
        }
        catch (JsonException ex)
        {
            throw new LyricsLookupException("LRCLIB sent an unreadable answer.", ex);
        }
    }

    /// <summary>
    /// Returns the lyrics text of an LRCLIB answer. The plain lyrics come first. If there are none, the synced lyrics
    /// are used without their times. An instrumental song gives null.
    /// </summary>
    public static string? LrclibLyrics(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!IsObject(root)) return null;
        if (root.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True)
            return null;
        var plain = StringOf(root, "plainLyrics");
        if (!string.IsNullOrWhiteSpace(plain)) return LyricText.Normalize(plain).Trim();
        var synced = StringOf(root, "syncedLyrics");
        if (string.IsNullOrWhiteSpace(synced)) return null;
        var text = string.Join(Environment.NewLine, LrcFormat.Parse(synced).Lines.Select(l => l.Text)).Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Escapes a value for a quoted Lucene phrase. A backslash and a double quote get a backslash.</summary>
    public static string EscapePhrase(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>
    /// Reads the recordings of a MusicBrainz recording search. A recording without a title or an artist is left out.
    /// </summary>
    public static IReadOnlyList<MusicBrainzRecording> ParseRecordings(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("recordings", out var list) || list.ValueKind != JsonValueKind.Array)
            return [];
        var result = new List<MusicBrainzRecording>();
        foreach (var item in list.EnumerateArray())
        {
            var title = StringOf(item, "title")?.Trim();
            var artist = ArtistCredit(item);
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) continue;
            int? length = item.TryGetProperty("length", out var ms) && ms.ValueKind == JsonValueKind.Number
                ? (int)Math.Round(ms.GetDouble() / 1000)
                : null;
            result.Add(new MusicBrainzRecording(title, artist, length));
        }
        return result;
    }

    /// <summary>
    /// Orders the recordings for the picker. A title and artist match ignores case and comes first. Within each group,
    /// the length closest to the song length comes first when the length is known. Other recordings follow.
    /// </summary>
    public static IReadOnlyList<MusicBrainzRecording> Rank(IEnumerable<MusicBrainzRecording> candidates,
        LyricsQuery query)
    {
        bool Matches(MusicBrainzRecording c) =>
            string.Equals(c.Title.Trim(), query.Title.Trim(), StringComparison.OrdinalIgnoreCase)
            && c.Artist.Contains(query.Artist.Trim(), StringComparison.OrdinalIgnoreCase);
        var wanted = query.DurationSeconds;
        return candidates
            .OrderByDescending(Matches)
            .ThenBy(c => wanted is { } w && c.LengthSeconds is { } length ? Math.Abs(length - w) : int.MaxValue)
            .ToList();
    }

    /// <summary>Returns the status code of a Musixmatch answer, or -1 if the answer has none.</summary>
    public static int MusixmatchStatus(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("message", out var message) && IsObject(message)
               && message.TryGetProperty("header", out var header) && IsObject(header)
               && header.TryGetProperty("status_code", out var code)
               && code.ValueKind == JsonValueKind.Number
            ? code.GetInt32()
            : -1;
    }

    /// <summary>
    /// Returns the lyrics text of a Musixmatch answer, without the free plan notice, or null if the answer has no text.
    /// </summary>
    public static string? MusixmatchLyrics(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("message", out var message) || !IsObject(message)
            || !message.TryGetProperty("body", out var body) || !IsObject(body)
            || !body.TryGetProperty("lyrics", out var lyrics) || !IsObject(lyrics)
            || !lyrics.TryGetProperty("lyrics_body", out var text)
            || text.ValueKind != JsonValueKind.String)
            return null;
        var raw = text.GetString() ?? "";
        var notice = raw.IndexOf(FREE_PLAN_NOTICE, StringComparison.Ordinal);
        if (notice >= 0) raw = raw[..notice];
        var clean = LyricText.Normalize(raw).Trim();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>
    /// Returns the wait after the given failed attempt, counted from 1. The wait starts at 1 s and doubles each time. A
    /// longer Retry-After from the server replaces it. No wait is longer than 10 s.
    /// </summary>
    public static TimeSpan RetryDelay(int attempt, TimeSpan? retryAfter)
    {
        var wait = FIRST_RETRY_DELAY * Math.Pow(2, attempt - 1);
        if (retryAfter > wait) wait = retryAfter.Value;
        return wait < MAX_RETRY_DELAY ? wait : MAX_RETRY_DELAY;
    }

    /// <summary>
    /// Sends the recording search. MusicBrainz answers 503 when it is busy or limits the request rate, so a 503 is
    /// tried again after a wait. Other errors are not tried again.
    /// </summary>
    private async Task<IReadOnlyList<MusicBrainzRecording>> SearchRecordingsAsync(LyricsQuery query,
        CancellationToken ct)
    {
        var lucene = $"recording:\"{EscapePhrase(query.Title)}\" AND artist:\"{EscapePhrase(query.Artist)}\"";
        var url = $"{MUSICBRAINZ_URL}?query={Uri.EscapeDataString(lucene)}&fmt=json&limit={MUSICBRAINZ_LIMIT}";
        var (status, body, retryAfter) = await GetMusicBrainzAsync(url, ct);
        for (var attempt = 1; status == HttpStatusCode.ServiceUnavailable && attempt < MUSICBRAINZ_ATTEMPTS; attempt++)
        {
            await _delay(RetryDelay(attempt, retryAfter), ct);
            (status, body, retryAfter) = await GetMusicBrainzAsync(url, ct);
        }
        if (status == HttpStatusCode.ServiceUnavailable)
            throw new LyricsLookupException("MusicBrainz is busy (503). Try again later.");
        if (status != HttpStatusCode.OK) throw new LyricsLookupException($"MusicBrainz answered {(int)status}.");
        try
        {
            return ParseRecordings(body);
        }
        // JSON that is not an object gives an InvalidOperationException.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new LyricsLookupException("MusicBrainz sent an unreadable answer.", ex);
        }
    }

    /// <summary>Sends a search request that gives up after the MusicBrainz timeout.</summary>
    private async Task<(HttpStatusCode Status, string Body, TimeSpan? RetryAfter)> GetMusicBrainzAsync(string url,
        CancellationToken ct)
    {
        var timeout = searchTimeout ?? MUSICBRAINZ_TIMEOUT;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            return await GetAsync(url, "MusicBrainz", limit.Token, MUSICBRAINZ_USER_AGENT);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new LyricsLookupException($"MusicBrainz did not answer in {timeout.TotalSeconds:0} s.", ex);
        }
    }

    private async Task<string?> FetchLyricsAsync(string artist, string title, int? duration, CancellationToken ct)
    {
        var url = $"{MUSIXMATCH_URL}?q_track={Uri.EscapeDataString(title)}&q_artist={Uri.EscapeDataString(artist)}"
                  + (duration is { } seconds ? $"&q_duration={seconds}" : "")
                  + $"&apikey={Uri.EscapeDataString(musixmatchApiKey!)}";
        var (_, body, _) = await GetAsync(url, "Musixmatch", ct);
        try
        {
            var status = MusixmatchStatus(body);
            if (status == MUSIXMATCH_NOT_FOUND) return null;
            if (status == MUSIXMATCH_UNAUTHORIZED)
                throw new LyricsLookupException("Musixmatch rejects the API key in Tools > Options.");
            if (status != MUSIXMATCH_OK) throw new LyricsLookupException($"Musixmatch answered with status {status}.");
            return MusixmatchLyrics(body);
        }
        // JSON that is not an object gives an InvalidOperationException.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new LyricsLookupException("Musixmatch sent an unreadable answer.", ex);
        }
    }

    /// <summary>
    /// Sends a GET request and returns the status, the body and the Retry-After wait, if the server gives one. The URL
    /// can hold the API key, so the error messages never include it.
    /// </summary>
    private async Task<(HttpStatusCode Status, string Body, TimeSpan? RetryAfter)> GetAsync(string url, string service,
        CancellationToken ct, string userAgent = USER_AGENT)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(userAgent);
        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            var retryAfter = response.Headers.RetryAfter;
            return (response.StatusCode, body, retryAfter?.Delta ?? retryAfter?.Date - DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new LyricsLookupException($"{service} cannot be reached: {ex.Message}", ex);
        }
    }

    private static bool IsObject(JsonElement element) => element.ValueKind == JsonValueKind.Object;

    /// <summary>Returns the string property as it is. A join phrase keeps its spaces.</summary>
    private static string? StringOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>Joins the credit names of a recording, such as "Artist A feat. Artist B".</summary>
    private static string ArtistCredit(JsonElement recording)
    {
        if (!recording.TryGetProperty("artist-credit", out var credits) || credits.ValueKind != JsonValueKind.Array)
            return "";
        var names = new StringBuilder();
        foreach (var credit in credits.EnumerateArray())
        {
            names.Append(StringOf(credit, "name")?.Trim());
            names.Append(StringOf(credit, "joinphrase"));
        }
        return names.ToString().Trim();
    }
}
