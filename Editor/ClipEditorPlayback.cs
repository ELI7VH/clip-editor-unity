#if !CLIP_EDITOR_OFF
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace WaveLoop.ClipEditor
{
    // Playback between the marks plays a copy of the range cut like TRIM cuts it: each edge on a zero crossing,
    // 1 ms fades. Unity's preview player stays silent for clips made in code, so the copy plays on a hidden
    // AudioSource (two, so a new play can choke the last: a short fade written just ahead of its playhead).
    public partial class ClipEditorInspector
    {
        private const double CHOKE_LEAD = 0.03, CHOKE_FADE = 0.01;

        private static GameObject _host;
        private static AudioSource _voice, _spare;
        private static AudioClip _rangeOf;
        private static int _rangeStart;
        private static double _rangeScale = 1.0;

        private static bool RangeActive => _voice != null && _voice.isPlaying;

        [InitializeOnLoadMethod]
        private static void HookVoices() => AssemblyReloadEvents.beforeAssemblyReload += StopRange;

        private static void StopRange()
        {
            foreach (AudioSource s in new[] { _voice, _spare })
            {
                if (s != null)
                    s.Stop();
            }
        }

        private static void EnsureVoices()
        {
            if (_host != null && _voice != null && _spare != null)
                return;
            if (_host != null)
                UnityEngine.Object.DestroyImmediate(_host);
            _host = EditorUtility.CreateGameObjectWithHideFlags("Clip Editor Voices", HideFlags.HideAndDontSave);
            _voice = Voice();
            _spare = Voice();
        }

        private static AudioSource Voice()
        {
            AudioSource s = _host.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.bypassEffects = s.bypassListenerEffects = s.bypassReverbZones = true;
            return s;
        }

        // Edit mode hears nothing without a listener: borrow one when the open scenes have none.
        private static void EnsureListener()
        {
            if (_host.GetComponent<AudioListener>() != null)
                return;
            if (UnityEngine.Object.FindAnyObjectByType<AudioListener>() == null)
                _host.AddComponent<AudioListener>();
        }

        // Where the source clip is playing: through the range copy, its frame mapped back to the source.
        private static bool SourcePosition(out int sample, out bool playing)
        {
            if (RangeActive)
            {
                sample = _rangeStart + (int)(_voice.timeSamples * _rangeScale);
                playing = true;
                return true;
            }
            return PreviewPosition(out sample, out playing);
        }

        private static bool SourcePlaying => SourcePosition(out _, out bool playing) && playing;

        // Unity's own play button (or a click on its waveform) started the whole clip: play the range instead,
        // or stop if the range was already sounding (the button is then a stop).
        private void TakeOverPlayback()
        {
            if (!Single || !Marked || !PreviewPlaying)
                return;
            if (RangeActive && _rangeOf == Clip)
            {
                StopPreview();
                StopRange();
                return;
            }
            PlayRange(Clip, _start, _end, PreviewLooping());
        }

        // False when the clip can't be cut here (not a .wav): the caller plays it the old way.
        private static bool PlayRange(AudioClip source, int start, int end, bool loop)
        {
            AudioClip copy = RangeCopy(source, start, end, out double scale);
            if (copy == null)
                return false;
            StopPreview();
            EnsureVoices();
            EnsureListener();

            if (_voice.isPlaying)
            {
                Choke(_voice);
                (_voice, _spare) = (_spare, _voice);
            }
            if (_voice.clip != null && _voice.clip != copy)
            {
                _voice.Stop();
                UnityEngine.Object.DestroyImmediate(_voice.clip);
            }
            _voice.clip = copy;
            _voice.loop = loop;
            _voice.timeSamples = 0;
            _voice.Play();
            _rangeOf = source;
            _rangeStart = start;
            _rangeScale = scale;
            return true;
        }

        // Fade the sounding copy out just ahead of where it plays, silence after, then stop it.
        private static void Choke(AudioSource s)
        {
            AudioClip clip = s.clip;
            s.loop = false;
            int frames = clip.samples, channels = clip.channels, rate = clip.frequency;
            int from = s.timeSamples + (int)(CHOKE_LEAD * rate), fade = Math.Max(1, (int)(CHOKE_FADE * rate));
            if (from < frames)
            {
                var data = new float[(frames - from) * channels];
                if (clip.GetData(data, from))
                {
                    for (int f = 0; f < frames - from; f++)
                    {
                        float gain = f < fade ? 0.5f + 0.5f * Mathf.Cos(Mathf.PI * f / fade) : 0f;
                        for (int c = 0; c < channels; c++)
                            data[f * channels + c] *= gain;
                    }
                    clip.SetData(data, from);
                }
            }
            s.SetScheduledEndTime(AudioSettings.dspTime + CHOKE_LEAD + CHOKE_FADE + 0.01);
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
    }
}
#endif
