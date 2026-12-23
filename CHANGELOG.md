# Changelog

## [0.1.11] - 2026-12-13

- TRIM, NORM and mono no longer log a NullReferenceException after the reimport (Unity's preview drew a stale importer).

## [0.1.10] - 2026-12-04

- Range playback and chokes play on a hidden AudioSource: Unity's preview player was silent for the faded copy. Unity's play button stops a range already sounding.

## [0.1.9] - 2026-12-04

- S / D button: waveforms single-pole (amplitude up from the floor) or double-pole (centred), in the preview, grid cells and Project thumbnails.
- .wav previews and grid cells draw their own waveform; one playhead only.
- Playback between the marks plays a faded copy (zero-crossing edges, 1 ms fades, like TRIM).
- A new play over a sounding one chokes it with a 10 ms fade.

## [0.1.8] - 2026-12-04

- Multi-select grid: Ctrl-click / Alt-click (or drag) on any cell sets the start / end mark on every selected clip at that time (clamped to each clip's length).

## [0.1.7] - 2026-12-04

- Multi-select grid: each cell draws its own clip's waveform; the clip random play picked gets a faint outline and its playhead.

## [0.1.6] - 2026-12-04

- .wav thumbnails are drawn live over the Project window icon from the file (up to 16 MB), so they're right without a reimport and update as soon as the file changes.

## [0.1.5] - 2026-12-04

- Thumbnails of .wav files are drawn from the file's own samples (Unity's internal table stretched stereo clips 2x, worst after a trim).
- Marks whose saved clip length no longer matches the file are dropped (preview, grid and thumbnails).
- TRIM checks the new length (within the snap window) before writing.
- No more "targets array should not be used inside OnPreviewGUI" error with several clips selected.

## [0.1.4] - 2026-12-04

- MONO is now SUM.
- Tooltips on every button.
- Several clips selected: each grid cell shows its marks; RESET, TRIM, NORM, SUM, L, R act on every clip they apply to; play picks a random clip (never the same twice in a row) from its start mark to its end mark.

## [0.1.3] - 2026-12-04

- Play stays between the marks: starts at the start mark, stops at the end mark (or loops back with Unity's loop on).

## [0.1.2] - 2026-12-04

- Playhead moves smoothly: the preview redraws every editor tick while playing, and the FFT playhead runs on by the clock between Unity's audio-buffer updates.

## [0.1.1] - 2026-12-04

- FFT view shows the playhead while the preview plays.

## [0.1.0] - 2026-12-04

- FFT switch: the preview shows an FFT waterfall (UltraKit analyser) instead of the waveform.
- Start / end markers on the AudioClip preview: drag, Ctrl/Cmd-click start, Alt-click end, hover ghost.
- TRIM: edges snap to a zero crossing within 5 ms, then 1 ms half-cosine fades.
- NORM: peak to -1 dBFS. MONO / L / R for stereo files.
- Two-click confirm on every destructive button.
- Waveform thumbnails and trim marks in the Project window.
- Preferences > Clip Editor and Tools > Clip Editor: Enabled, Thumbnails, Replace AudioClip Inspector.
- Falls back to the default inspector if Unity's internal AudioClipInspector or AudioUtil.GetMinMaxData is missing.
