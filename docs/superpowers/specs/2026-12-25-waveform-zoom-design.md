# Waveform Zoom Design

## Intent

Exact placement of a line needs a closer view than a whole song across the pane. This replaces the earlier
"no zoom" non-goal (decided by the user).

## Behavior (decided by the user and approved)

- The scroll wheel zooms in and out around the mouse pointer. The time under the pointer stays in place.
- The span in view goes from the whole song down to 2 s.
- Shift plus the scroll wheel, or a sideways scroll, moves the view left and right.
- A thin scroll bar under the waveform shows the part in view. It shows only when the view is zoomed in.
- A double-click on the waveform fits the whole song again.
- During playback, when the playhead leaves the view, the view jumps so that the playhead is 10 % from the left
  edge. A seek outside the view does the same. If the playhead was already outside the view (the user scrolled away),
  the view stays where it is.
- Click to seek uses the zoomed view. Beat and bar ticks follow the view.

## Approaches

- **A. Fixed-resolution peaks, computed once (chosen).** 200 min/max pairs per second of audio. Each pixel column takes
  the min and max of the pairs in its time range. Resizing the window no longer decodes the song again. Memory is
  about 2.9 MB per hour of audio.
- **B. Decode again at each zoom level.** Exact, but each zoom step waits for a full decode. Rejected.
- **C. Several resolutions (a pyramid).** Faster paint at full view for very long files. Not needed at song length.

## Calls made by the designer

- One wheel notch zooms by a factor of 1.25.
- Shift plus one wheel notch moves the view by 10 % of its span.
- Paging puts the playhead 10 % from the left edge, so a little time before it stays visible.
