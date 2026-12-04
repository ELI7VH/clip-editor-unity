#if !CLIP_EDITOR_OFF
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace WaveLoop.ClipEditor
{
    // Playback between the marks plays a copy of the range cut like TRIM cuts it: each edge on a zero crossing,
    // 1 ms fades. A new play over one still sounding chokes it: a short fade written just ahead of the playhead,
    // then the new one starts.
    public partial class ClipEditorInspector
    {
        private const double CHOKE_LEAD = 0.03, CHOKE_FADE = 0.01, TAKEOVER_GRACE = 0.25;

        private static AudioClip _range, _rangeOf;
        private static int _rangeStart;
        private static double _rangeScale = 1.0, _rangeAt;
        private static Action _afterChoke;
        private static double _chokeUntil;

        private static bool RangeActive => _range != null;
        private static bool RangePlaying(AudioClip source) => _range != null && _rangeOf == source && PreviewPlaying;

        [InitializeOnLoadMethod]
        private static void HookChoke() => EditorApplication.update += ChokeTick;

        private static void ChokeTick()
        {
            if (_afterChoke != null && EditorApplication.timeSinceStartup >= _chokeUntil)
            {
                Action then = _afterChoke;
                _afterChoke = null;
                then();
            }
            else if (_range != null && _afterChoke == null && !PreviewPlaying
                     && EditorApplication.timeSinceStartup - _rangeAt > TAKEOVER_GRACE)
            {
                UnityEngine.Object.DestroyImmediate(_range);
                _range = null;
                _rangeOf = null;
            }
        }

        // Where the source clip is playing: through the range copy, its frame mapped back to the source.
        private static bool SourcePosition(out int sample, out bool playing)
        {
            if (!PreviewPosition(out sample, out playing))
                return false;
            if (_range != null)
                sample = _rangeStart + (int)(sample * _rangeScale);
            return true;
        }

        // Unity's own play button (or a click on its waveform) started the whole clip: play the range instead.
        private void TakeOverPlayback()
        {
            if (!Single || !Marked || RangeActive || _afterChoke != null || !PreviewPlaying)
                return;
            PlayRange(Clip, _start, _end, PreviewLooping());
        }

        // False when the clip can't be cut here (not a .wav): the caller plays it the old way.
        private static bool PlayRange(AudioClip source, int start, int end, bool loop)
        {
            AudioClip copy = RangeCopy(source, start, end, out double scale);
            if (copy == null)
                return false;
            void Start()
            {
                StopPreview();
                if (_range != null)
                    UnityEngine.Object.DestroyImmediate(_range);
                _range = copy;
                _rangeOf = source;
                _rangeStart = start;
                _rangeScale = scale;
                _rangeAt = EditorApplication.timeSinceStartup;
                PlayPreview(copy, loop);
            }

            if (_range != null && PreviewPlaying && Choke())
            {
                if (_afterChoke != null)
                    UnityEngine.Object.DestroyImmediate(copy); // a play already waiting: this one replaces it
                _afterChoke = Start;
                return true;
            }
            if (_afterChoke == null)
                Start();
            else
                _afterChoke = Start;
            return true;
        }

        // Fade the sounding copy out just ahead of where it plays; true if the next play should wait for it.
        private static bool Choke()
        {
            if (_afterChoke != null)
                return true;
            if (!PreviewPosition(out int at, out bool playing) || !playing)
                return false;
            int frames = _range.samples, channels = _range.channels, rate = _range.frequency;
            int from = at + (int)(CHOKE_LEAD * rate), fade = Math.Max(1, (int)(CHOKE_FADE * rate));
            if (from >= frames)
                return false;
            var data = new float[(frames - from) * channels];
            if (!_range.GetData(data, from))
                return false;
            for (int f = 0; f < frames - from; f++)
            {
                float gain = f < fade ? 0.5f + 0.5f * Mathf.Cos(Mathf.PI * f / fade) : 0f;
                for (int c = 0; c < channels; c++)
                    data[f * channels + c] *= gain;
            }
            _range.SetData(data, from);
            _chokeUntil = EditorApplication.timeSinceStartup + CHOKE_LEAD + CHOKE_FADE + 0.005;
            return true;
        }

        private static AudioClip RangeCopy(AudioClip source, int start, int end, out double scale)
        {
            scale = 1.0;
            string path = AssetDatabase.GetAssetPath(source);
            int frames = source.samples;
            if (frames <= 0 || !path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                return null;
            try
            {
                byte[] cut = Wav.Trim(File.ReadAllBytes(path), start / (double)frames, end / (double)frames);
                float[] data = Wav.ReadInterleaved(cut, out int channels, out int rate);
                if (channels <= 0 || data.Length < channels)
                    return null;
                scale = source.frequency / (double)rate; // the import may resample
                AudioClip copy = AudioClip.Create(source.name + " range", data.Length / channels, channels, rate, false);
                copy.hideFlags = HideFlags.HideAndDontSave;
                copy.SetData(data, 0);
                return copy;
            }
            catch
            {
                return null;
            }
        }

        private static void PlayPreview(AudioClip clip, bool loop)
        {
            MethodInfo play = AudioUtilMethod("PlayPreviewClip");
            if (play == null)
                return;
            object[] args = play.GetParameters().Length switch
            {
                1 => new object[] { clip },
                2 => new object[] { clip, 0 },
                _ => new object[] { clip, 0, loop },
            };
            try { play.Invoke(null, args); }
            catch { }
        }
    }
}
#endif
