# Clip Editor

Trim, normalize and mono AudioClips from their preview in the Inspector. Free, MIT.

Unity 2022.3 or newer. Tested on 6000.3.

## Install

Window > Package Manager > + > Install package from git URL:

```
https://github.com/ELI7VH/clip-editor-unity.git
```

Or in `Packages/manifest.json`:

```json
"com.waveloop.clipeditor": "https://github.com/ELI7VH/clip-editor-unity.git#v0.1.0"
```

## Use

Select a `.wav`. In the preview:

| Do | Result |
|---|---|
| Drag a marker | Move start / end |
| Ctrl-click (Cmd on Mac) | Start here |
| Alt-click | End here |
| **FFT** | Waveform / FFT waterfall (20 Hz bottom, 20 kHz top, log) |
| **RESET** | Markers back to the whole clip |
| **TRIM** | Cut to the markers. Edges snap to a zero crossing within 5 ms, then 1 ms fades |
| **NORM** | Peak to -1 dBFS |
| **MONO** / **L** / **R** | Stereo to one channel: average, left, right |

Destructive buttons take two clicks: the first turns them red.

Edits rewrite the source `.wav` in place. Same file, same GUID, references keep working. No undo: use version control.

The Project window shows waveform thumbnails, and trim marks on clips that have them.

## Settings

Preferences > Clip Editor, or Tools > Clip Editor:

- **Enabled**: off leaves Unity's own preview untouched.
- **Thumbnails**: waveform thumbnails in the Project window.
- **Replace AudioClip Inspector**: off adds the `CLIP_EDITOR_OFF` define for the active build target and the
  custom inspector is not compiled. Use it if another package also replaces the AudioClip inspector.

## Notes

- Wraps Unity's internal `AudioClipInspector` and reads `AudioUtil.GetMinMaxData` by reflection. If a future Unity
  renames them, you get the default inspector and icon thumbnails instead of errors.
- Supports 8-bit, 16/24/32-bit int, 32/64-bit float, plain or extensible WAV. `cue` and `smpl` chunks are dropped on
  trim; everything else is kept.
- The waterfall is UltraKit's analyser: 8192-point Hann, 200 log bars, +4.5 dB/octave pink tilt about 1 kHz, 48 dB
  under the clip's peak.
- `Wav` (`WaveLoop.ClipEditor.Wav`) is plain C#: `Trim`, `Normalize`, `ToMono`, `Parse` on a byte array.

## Tests

Unity Test Runner (EditMode) with `"testables": ["com.waveloop.clipeditor"]` in the manifest, or without Unity:
`sh Tools~/wavtest/run.sh`.
