#if !CLIP_EDITOR_OFF
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace WaveLoop.ClipEditor
{
    // Start / end markers on every AudioClip's preview. Drag them, or Ctrl-click (Cmd on Mac) / Alt-click to place
    // them. TRIM, NORM, MONO / L / R rewrite the source .wav in place (same GUID). Markers live in SessionState per
    // clip and never touch the .meta. Unity's own AudioClipInspector is wrapped and still draws, plays and scrubs;
    // if it can't be found (an internal renamed in a future Unity) the clip gets the default inspector instead of
    // an error.
    [CustomEditor(typeof(AudioClip)), CanEditMultipleObjects]
    public partial class ClipEditorInspector : Editor
    {
        private const float GRAB_PX = 6f;
        private const string KEY = "WaveLoop.ClipEditor.";
        // UltraKit SILVER
        private static readonly Color MARKER = new Color32(0xE2, 0xE5, 0xE9, 0xFF);
        private static readonly Color CUT = new Color32(0x0C, 0x0C, 0x0D, 0xC0);
        private static readonly Color DANGER = new Color32(0xEB, 0x42, 0x4D, 0xFF);
        private static readonly Color THUMB_GROUND = new Color32(0x2A, 0x2A, 0x2C, 0xFF);
        private static readonly Color THUMB_WAVE = new Color32(0xFF, 0x8C, 0x14, 0xFF);

        private Editor _inner;
        private int _start;
        private int _end;
        private int _dragging = -1; // 0 start, 1 end
        private bool _hovering;

        private AudioClip Clip => target as AudioClip;
        private string Key => KEY + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(target));
        private static bool On => ClipEditorSettings.Enabled;
        // Counted once in OnEnable: Unity forbids reading `targets` inside OnPreviewGUI (the multi-select grid).
        private int _targetCount = 1;
        private readonly List<AudioClip> _clips = new List<AudioClip>(); // the selection, also counted in OnEnable
        private bool Single => On && _targetCount == 1 && Clip != null && Clip.samples > 0;
        private bool Marked => _start > 0 || _end < Clip.samples;

        private void OnEnable()
        {
            _targetCount = targets.Length;
            _clips.Clear();
            foreach (UnityEngine.Object t in targets)
            {
                if (t is AudioClip c)
                    _clips.Add(c);
            }
            CreateInner();
            LoadMarkers();
            EditorApplication.update += RepaintWhilePlaying;
        }

        // The inspector's own constant repaint is throttled; while the preview plays, redraw every editor tick so
        // the playhead (Unity's and the FFT one) moves smoothly.
        private void RepaintWhilePlaying()
        {
            bool preview = PreviewPosition(out int sample, out bool playing) && playing;
            if (preview)
            {
                TakeOverPlayback();
                if (!RangeActive)
                    KeepPlaybackInMarks(sample);
            }
            if (preview || RangeActive)
                Repaint();
        }

        // Playback stays between the marks: it starts at the start mark (or jumps there if it's before it) and at the
        // end mark stops, or goes back to the start when Unity's loop button is on.
        private void KeepPlaybackInMarks(int sample)
        {
            if (Multi)
            {
                if (_playing != null && ReadMarks(_playing, out _, out int end) && sample >= end)
                    StopPreview();
                return;
            }
            if (!Single || !Marked)
                return;
            if (sample < _start)
                SetPreviewSample(_start);
            else if (sample >= _end)
            {
                if (PreviewLooping())
                    SetPreviewSample(_start);
                else
                    StopPreview();
            }
        }

        private void SetPreviewSample(int sample)
        {
            MethodInfo set = AudioUtilMethod("SetPreviewClipSamplePosition");
            if (set == null)
                return;
            var p = set.GetParameters();
            try
            {
                if (p.Length == 2)
                    set.Invoke(null, new object[] { Clip, sample });
                else if (p.Length == 1)
                    set.Invoke(null, new object[] { sample });
            }
            catch { }
        }

        private static void StopPreview()
        {
            try { AudioUtilMethod("StopAllPreviewClips")?.Invoke(null, null); }
            catch { }
        }

        // Unity's loop toggle is a bool on its AudioClipInspector (name varies by version: any bool field with "loop").
        private bool PreviewLooping()
        {
            if (_inner == null)
                return false;
            const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (FieldInfo f in _inner.GetType().GetFields(any))
            {
                if (f.FieldType == typeof(bool) && f.Name.IndexOf("loop", StringComparison.OrdinalIgnoreCase) >= 0)
                    return (bool)f.GetValue(f.IsStatic ? null : _inner);
            }
            return false;
        }

        private static MethodInfo AudioUtilMethod(string name)
        {
            Type util = typeof(Editor).Assembly.GetType("UnityEditor.AudioUtil");
            if (util == null)
                return null;
            foreach (MethodInfo m in util.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name == name)
                    return m;
            }
            return null;
        }

        private void OnDisable()
        {
            EditorApplication.update -= RepaintWhilePlaying;
            if (_inner != null)
                DestroyImmediate(_inner);
        }

        // ---- Unity's built-in inspector, found by reflection ----------------------------------------------------

        private static Type _builtIn;
        private static bool _builtInLooked;

        private static Type BuiltIn
        {
            get
            {
                if (_builtInLooked)
                    return _builtIn;
                _builtInLooked = true;
                try
                {
                    Type t = typeof(Editor).Assembly.GetType("UnityEditor.AudioClipInspector");
                    if (t != null && typeof(Editor).IsAssignableFrom(t) && t != typeof(ClipEditorInspector))
                        _builtIn = t;
                }
                catch (Exception) { }
                if (_builtIn == null)
                    Debug.LogWarning("Clip Editor: UnityEditor.AudioClipInspector not found; markers only, no built-in preview.");
                return _builtIn;
            }
        }

        private void CreateInner()
        {
            if (_inner != null)
                DestroyImmediate(_inner);
            _inner = null;
            if (BuiltIn == null)
                return;
            try { _inner = CreateEditor(targets, BuiltIn); }
            catch (Exception ex) { Debug.LogWarning("Clip Editor: built-in preview unavailable. " + ex.Message); }
        }

        public override void OnInspectorGUI()
        {
            if (_inner != null)
                _inner.OnInspectorGUI();
            else
                base.OnInspectorGUI();
        }

        public override bool HasPreviewGUI() => _inner != null ? _inner.HasPreviewGUI() : Single;
        public override GUIContent GetPreviewTitle() => _inner != null ? _inner.GetPreviewTitle() : base.GetPreviewTitle();
        public override string GetInfoString() => _inner != null ? _inner.GetInfoString() : base.GetInfoString();
        // Redrawn every frame while the pointer is over the preview, so the Ctrl / Alt ghost follows it.
        public override bool RequiresConstantRepaint() =>
            _hovering || _armed != null && Armed(_armed) || FftPending || (ClipEditorSettings.Fft && SourcePlaying) || (_inner != null && _inner.RequiresConstantRepaint());

        // ---- Project window -------------------------------------------------------------------------------------

        // Thumbnail: the waveform from Unity's min/max table. Falls back to the built-in (or the icon) when
        // thumbnails are off or the table can't be read.
        public override Texture2D RenderStaticPreview(string assetPath, UnityEngine.Object[] subAssets, int width, int height)
        {
            if (On && ClipEditorSettings.Thumbnails)
            {
                Texture2D wave = WaveThumbnail(assetPath, width, height);
                if (wave != null)
                    return wave;
            }
            return _inner != null ? _inner.RenderStaticPreview(assetPath, subAssets, width, height)
                                  : base.RenderStaticPreview(assetPath, subAssets, width, height);
        }

        private static MethodInfo _minMax;
        private static bool _minMaxLooked;

        // UnityEditor.AudioUtil.GetMinMaxData(AudioImporter): per point, per channel, a (max, min) pair.
        private static float[] MinMaxData(AudioImporter importer)
        {
            if (!_minMaxLooked)
            {
                _minMaxLooked = true;
                try
                {
                    Type util = typeof(Editor).Assembly.GetType("UnityEditor.AudioUtil");
                    _minMax = util?.GetMethod("GetMinMaxData", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                        null, new[] { typeof(AudioImporter) }, null);
                    if (_minMax != null && _minMax.ReturnType != typeof(float[]))
                        _minMax = null;
                }
                catch (Exception) { _minMax = null; }
            }
            if (_minMax == null)
                return null;
            try { return _minMax.Invoke(null, new object[] { importer }) as float[]; }
            catch (Exception) { return null; }
        }

        private static Texture2D WaveThumbnail(string assetPath, int width, int height)
        {
            if (width < 2 || height < 2)
                return null;
            if (assetPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                float[] mono = null;
                try { mono = Wav.ReadMono(File.ReadAllBytes(assetPath), out _); }
                catch { }
                if (mono != null && mono.Length >= 2)
                    return Thumbnail(width, height, mono.Length, (int p, out float lo, out float hi) => { lo = hi = mono[p]; });
            }

            AudioImporter importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (importer == null || clip == null)
                return null;
            float[] data = MinMaxData(importer);
            int channels = Mathf.Max(1, clip.channels);
            int points = data != null ? data.Length / (2 * channels) : 0;
            if (points < 2)
                return null;
            return Thumbnail(width, height, points, (int p, out float lo, out float hi) =>
            {
                lo = hi = 0f;
                for (int c = 0; c < channels; c++)
                {
                    int at = (p * channels + c) * 2;
                    lo = Mathf.Min(lo, Mathf.Min(data[at], data[at + 1]));
                    hi = Mathf.Max(hi, Mathf.Max(data[at], data[at + 1]));
                }
            });
        }

        private delegate void PointRange(int point, out float lo, out float hi);

        // Min / max of the points under each pixel column, centred, orange on dark.
        private static Texture2D Thumbnail(int width, int height, int points, PointRange range)
        {

            var pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = THUMB_GROUND;
            float mid = (height - 1) * 0.5f, half = (height - 2) * 0.5f;
            for (int x = 0; x < width; x++)
            {
                int p0 = x * points / width, p1 = Mathf.Max(p0 + 1, (x + 1) * points / width);
                float lo = 0f, hi = 0f;
                for (int p = p0; p < p1 && p < points; p++)
                {
                    range(p, out float a, out float b);
                    lo = Mathf.Min(lo, a);
                    hi = Mathf.Max(hi, b);
                }
                int y0, y1;
                if (ClipEditorSettings.SinglePole)
                {
                    y0 = 0;
                    y1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(-lo, hi) * (height - 1)), 0, height - 1);
                }
                else
                {
                    y0 = Mathf.Clamp(Mathf.RoundToInt(mid + lo * half), 0, height - 1);
                    y1 = Mathf.Clamp(Mathf.RoundToInt(mid + hi * half), 0, height - 1);
                }
                for (int y = y0; y <= y1; y++)
                    pixels[y * width + x] = THUMB_WAVE;
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }

        // Grid view: faint start / end lines on the thumbnail, the parts outside them darkened.
        [InitializeOnLoadMethod]
        private static void HookProjectWindow() => EditorApplication.projectWindowItemOnGUI += DrawThumbnailMarks;

        // Unity caches thumbnails until a reimport (a new package version or a stale cache keeps the old picture), so
        // .wav thumbnails are drawn here, over the icon, from the file itself; redrawn when the file changes.
        private const long LIVE_THUMB_MAX_BYTES = 16L * 1024 * 1024; // bigger files keep Unity's own
        private const int LIVE_THUMB_SIZE = 128;
        private static readonly Dictionary<string, (long stamp, Texture2D texture)> _liveThumbs = new Dictionary<string, (long, Texture2D)>();

        private static void DrawLiveThumbnail(string guid, Rect icon)
        {
            if (!ClipEditorSettings.Thumbnails)
                return;
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                return;
            var info = new FileInfo(path);
            if (info.Length > LIVE_THUMB_MAX_BYTES)
                return;
            long stamp = info.LastWriteTimeUtc.Ticks ^ info.Length ^ (ClipEditorSettings.SinglePole ? 1L << 62 : 0);
            if (!_liveThumbs.TryGetValue(guid, out var cached) || cached.stamp != stamp || cached.texture == null)
            {
                if (cached.texture != null)
                    UnityEngine.Object.DestroyImmediate(cached.texture);
                Texture2D texture = WaveThumbnail(path, LIVE_THUMB_SIZE, LIVE_THUMB_SIZE);
                if (texture != null)
                    texture.hideFlags = HideFlags.HideAndDontSave;
                cached = (stamp, texture);
                _liveThumbs[guid] = cached;
            }
            if (cached.texture != null)
                GUI.DrawTexture(icon, cached.texture, ScaleMode.StretchToFill, false);
        }

        private static void DrawThumbnailMarks(string guid, Rect item)
        {
            if (Event.current.type != EventType.Repaint || item.height <= 20f || !On) // list view: icon too small
                return;
            DrawLiveThumbnail(guid, new Rect(item.x, item.y, item.width, item.width));
            string saved = SessionState.GetString(KEY + guid, "");
            if (saved.Length == 0)
                return;
            string[] parts = saved.Split(',');
            if (parts.Length < 3 || !int.TryParse(parts[0], out int start) || !int.TryParse(parts[1], out int end)
                || !int.TryParse(parts[2], out int total) || total <= 0 || (start <= 0 && end >= total))
                return;

            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
            if (clip == null || clip.samples != total)
            {
                SessionState.EraseString(KEY + guid); // stale: the file's length changed
                return;
            }

            Rect icon = new Rect(item.x, item.y, item.width, item.width);
            float xs = icon.x + icon.width * start / total;
            float xe = icon.x + icon.width * end / total;
            EditorGUI.DrawRect(new Rect(icon.x, icon.y, xs - icon.x, icon.height), CUT);
            EditorGUI.DrawRect(new Rect(xe, icon.y, icon.xMax - xe, icon.height), CUT);
            Color line = MARKER;
            line.a = 0.5f;
            EditorGUI.DrawRect(new Rect(xs, icon.y, 1f, icon.height), line);
            EditorGUI.DrawRect(new Rect(xe - 1f, icon.y, 1f, icon.height), line);
        }

        // ---- FFT waterfall --------------------------------------------------------------------------------------

        // UltraKit corridor tint: wake's silver with the blue channel * 0.75, added over the ground by sqrt(level).
        private static readonly Color FFT_GROUND = new Color32(0x0C, 0x0C, 0x0D, 0xFF);
        private static readonly Color FFT_TINT = new Color32(190, 193, 148, 0xFF);
        private const int FFT_MAX_COLUMNS = 1024;

        private sealed class Waterfall
        {
            public long Stamp;
            public Task<float[,]> Job;
            public Texture2D Texture;
        }

        private static readonly Dictionary<string, Waterfall> _waterfalls = new Dictionary<string, Waterfall>();

        private bool FftPending =>
            Single && ClipEditorSettings.Fft && _waterfalls.TryGetValue(Key, out var w) && w.Texture == null && w.Job != null;

        // Over Unity's waveform, the whole preview: time across, 20 Hz at the bottom to 20 kHz at the top (log).
        // Computed off the main thread once per file version; the waveform shows until it's ready.
        private void DrawSpectrogram(Rect r)
        {
            if (!ClipEditorSettings.Fft)
                return;
            Texture2D texture = WaterfallTexture();
            if (texture != null)
                GUI.DrawTexture(r, texture, ScaleMode.StretchToFill, false);
        }

        // The waterfall covers Unity's playhead, so it gets its own: a line where the preview is playing
        // (UnityEditor.AudioUtil, internal; nothing is drawn if Unity renames it).
        private static MethodInfo _previewSample, _previewPlaying;
        private static bool _previewLooked;

        private static bool PreviewPosition(out int sample, out bool playing)
        {
            sample = 0;
            playing = false;
            if (!_previewLooked)
            {
                _previewLooked = true;
                Type util = typeof(Editor).Assembly.GetType("UnityEditor.AudioUtil");
                const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                _previewSample = util?.GetMethod("GetPreviewClipSamplePosition", any, null, Type.EmptyTypes, null);
                _previewPlaying = util?.GetMethod("IsPreviewClipPlaying", any, null, Type.EmptyTypes, null);
            }
            if (_previewSample == null)
                return false;
            try
            {
                sample = Convert.ToInt32(_previewSample.Invoke(null, null));
                playing = _previewPlaying != null && (bool)_previewPlaying.Invoke(null, null);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void DrawFftPlayhead(Rect r)
        {
            bool covered = ClipEditorSettings.Fft || OwnView(Clip);
            if (!covered || !SourcePosition(out int sample, out bool playing) || (!playing && sample <= 0))
                return;
            int frames = Clip.samples;
            if (frames <= 0 || sample > frames)
                return;
            float x = r.x + r.width * (float)(SmoothSample(sample, playing, Clip.frequency) / frames);
            EditorGUI.DrawRect(new Rect(x - 1f, r.y, 2f, r.height), Color.white);
        }

        // Unity's preview position only moves once per audio buffer (~20 ms): between moves, run on by the clock.
        private static int _rawSample = -1;
        private static double _rawAt;

        private static double SmoothSample(int sample, bool playing, int rate)
        {
            double now = EditorApplication.timeSinceStartup;
            if (sample != _rawSample)
            {
                _rawSample = sample;
                _rawAt = now;
            }
            if (!playing)
                return sample;
            double ahead = Math.Min(now - _rawAt, 0.1) * rate; // never more than 100 ms past what Unity reported
            return sample + ahead;
        }

        private static bool PreviewPlaying => PreviewPosition(out _, out bool playing) && playing;

        private Texture2D WaterfallTexture()
        {
            string path = AssetDatabase.GetAssetPath(target);
            long stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
            if (_waterfalls.TryGetValue(Key, out Waterfall w) && w.Stamp == stamp)
            {
                if (w.Texture == null && w.Job != null && w.Job.IsCompleted)
                {
                    if (w.Job.Status == TaskStatus.RanToCompletion)
                        w.Texture = ToTexture(w.Job.Result);
                    w.Job = null;
                }
                return w.Texture;
            }

            if (w?.Texture != null)
                DestroyImmediate(w.Texture);
            w = new Waterfall { Stamp = stamp };
            _waterfalls[Key] = w;
            float[] mono = MonoSamples(path, out int rate);
            if (mono == null)
                return null;
            int columns = Mathf.Clamp(mono.Length / 64, 1, FFT_MAX_COLUMNS);
            w.Job = Task.Run(() => Spectrogram.Compute(mono, rate, columns));
            return null;
        }

        // The .wav's own samples; for other files, the decoded clip if Unity keeps it decompressed.
        private float[] MonoSamples(string path, out int rate)
        {
            rate = Clip.frequency;
            try
            {
                if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    return Wav.ReadMono(File.ReadAllBytes(path), out rate);
                if (Clip.loadType != AudioClipLoadType.DecompressOnLoad)
                    return null;
                int channels = Mathf.Max(1, Clip.channels);
                var all = new float[Clip.samples * channels];
                if (!Clip.GetData(all, 0))
                    return null;
                var mono = new float[Clip.samples];
                for (int f = 0; f < mono.Length; f++)
                {
                    float sum = 0f;
                    for (int c = 0; c < channels; c++)
                        sum += all[f * channels + c];
                    mono[f] = sum / channels;
                }
                return mono;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Texture2D ToTexture(float[,] rows)
        {
            int columns = rows.GetLength(0), bars = rows.GetLength(1);
            if (columns == 0 || bars == 0)
                return null;
            var pixels = new Color[columns * bars];
            for (int c = 0; c < columns; c++)
                for (int b = 0; b < bars; b++)
                {
                    float m = rows[c, b];
                    float g = m > 0.02f ? Mathf.Sqrt(m) : 0f;
                    Color px = FFT_GROUND + FFT_TINT * g;
                    px.a = 1f;
                    pixels[b * columns + c] = px; // row 0 is the bottom of the texture: low frequencies
                }
            var texture = new Texture2D(columns, bars, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }

        // ---- markers --------------------------------------------------------------------------------------------

        private void LoadMarkers()
        {
            if (_targetCount != 1 || Clip == null)
                return;
            ReadMarks(Clip, out _start, out _end);
        }

        // start,end,total frames (the total lets the Project window draw the marks without loading the clip)
        private void SaveMarkers()
        {
            SessionState.SetString(Key, _start + "," + _end + "," + Clip.samples);
            EditorApplication.RepaintProjectWindow();
        }

        private bool Multi => On && _targetCount > 1;

        public override void OnPreviewSettings()
        {
            if (Multi)
            {
                MultiSettings(); // its own play button replaces Unity's
                return;
            }
            if (_inner != null)
            {
                _inner.OnPreviewSettings();
                TakeOverPlayback(); // Unity's play button
            }
            if (!Single)
                return;

            PoleToggle();
            bool fft = GUILayout.Toggle(ClipEditorSettings.Fft, new GUIContent("FFT", "Spectrum waterfall"), EditorStyles.toolbarButton);
            if (fft != ClipEditorSettings.Fft)
                ClipEditorSettings.Fft = fft;
            GUILayout.Space(6f);

            using (new EditorGUI.DisabledScope(!Marked))
            {
                if (GUILayout.Button(new GUIContent("RESET", "Marks back to the ends"), EditorStyles.toolbarButton))
                {
                    _start = 0;
                    _end = Clip.samples;
                    SaveMarkers();
                }
                if (ConfirmButton("TRIM", "Cut to the marks"))
                    Trim();
            }

            GUILayout.Space(6f);
            if (ConfirmButton("NORM", "Peak to -1 dB"))
                Rewrite("NORM", wav => Wav.Normalize(wav));

            if (Clip.channels == 2)
            {
                GUILayout.Space(6f);
                if (ConfirmButton("SUM", "L + R to mono"))
                    Rewrite("SUM", wav => Wav.ToMono(wav, -1));
                if (ConfirmButton("L", "Left to mono"))
                    Rewrite("L", wav => Wav.ToMono(wav, 0));
                if (ConfirmButton("R", "Right to mono"))
                    Rewrite("R", wav => Wav.ToMono(wav, 1));
            }
        }

        // Several clips selected: the same buttons, each acting on every selected clip it applies to
        // (TRIM on the marked ones, SUM / L / R on the stereo ones).
        private void MultiSettings()
        {
            var clips = new List<AudioClip>();
            foreach (UnityEngine.Object t in targets)
            {
                if (t is AudioClip c && c.samples > 0)
                    clips.Add(c);
            }
            int marked = 0, stereo = 0;
            foreach (AudioClip c in clips)
            {
                if (ReadMarks(c, out _, out _))
                    marked++;
                if (c.channels == 2)
                    stereo++;
            }

            GUIContent play = EditorGUIUtility.IconContent("PlayButton");
            play.tooltip = "Random clip, like in game";
            if (GUILayout.Button(play, EditorStyles.toolbarButton) && clips.Count > 0)
                PlayRandom(clips);
            PoleToggle();

            GUILayout.Space(6f);
            using (new EditorGUI.DisabledScope(marked == 0))
            {
                if (GUILayout.Button(new GUIContent("RESET", $"Marks back to the ends ({marked})"), EditorStyles.toolbarButton))
                {
                    foreach (AudioClip c in clips)
                        SessionState.EraseString(KeyOf(c));
                    EditorApplication.RepaintProjectWindow();
                }
                if (ConfirmButton("TRIM", $"Cut to the marks ({marked})"))
                    RewriteEach("TRIM", clips, c => ReadMarks(c, out int s0, out int e0)
                        ? wav => Wav.Trim(wav, s0 / (double)c.samples, e0 / (double)c.samples) : null, resetMarks: true);
            }

            GUILayout.Space(6f);
            if (ConfirmButton("NORM", $"Peak to -1 dB ({clips.Count})"))
                RewriteEach("NORM", clips, c => wav => Wav.Normalize(wav));

            if (stereo > 0)
            {
                GUILayout.Space(6f);
                if (ConfirmButton("SUM", $"L + R to mono ({stereo})"))
                    RewriteEach("SUM", clips, c => c.channels == 2 ? wav => Wav.ToMono(wav, -1) : null);
                if (ConfirmButton("L", $"Left to mono ({stereo})"))
                    RewriteEach("L", clips, c => c.channels == 2 ? wav => Wav.ToMono(wav, 0) : null);
                if (ConfirmButton("R", $"Right to mono ({stereo})"))
                    RewriteEach("R", clips, c => c.channels == 2 ? wav => Wav.ToMono(wav, 1) : null);
            }
        }

        // One of the selected clips at random (never the one just played), from its start mark; KeepPlaybackInMarks
        // stops it at its end mark.
        private static AudioClip _lastRandom;
        private AudioClip _playing;

        private void PlayRandom(List<AudioClip> clips)
        {
            int i = UnityEngine.Random.Range(0, clips.Count);
            if (clips.Count > 1 && clips[i] == _lastRandom)
                i = (i + UnityEngine.Random.Range(1, clips.Count)) % clips.Count;
            AudioClip clip = clips[i];
            _lastRandom = clip;
            _playing = clip;
            ReadMarks(clip, out int start, out int end);
            if (PlayRange(clip, start, end, false))
                return;

            StopPreview();
            MethodInfo play = AudioUtilMethod("PlayPreviewClip");
            if (play == null)
                return;
            var p = play.GetParameters();
            object[] args = p.Length switch
            {
                1 => new object[] { clip },
                2 => new object[] { clip, start },
                _ => new object[] { clip, start, false },
            };
            try { play.Invoke(null, args); }
            catch { }
        }

        private static string KeyOf(UnityEngine.Object o) => KEY + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(o));

        // A clip's saved marks, if they cut anything off.
        private static bool ReadMarks(AudioClip clip, out int start, out int end)
        {
            int frames = clip.samples;
            start = 0;
            end = frames;
            string key = KeyOf(clip);
            string[] parts = SessionState.GetString(key, "").Split(',');
            if (frames <= 0 || parts.Length < 2 || !int.TryParse(parts[0], out int s) || !int.TryParse(parts[1], out int e))
                return false;
            // Marks are saved with the clip's length; if the file changed since (trimmed elsewhere), they're stale.
            if (parts.Length >= 3 && int.TryParse(parts[2], out int total) && total != frames)
            {
                SessionState.EraseString(key);
                return false;
            }
            end = Mathf.Clamp(e, 1, frames);
            start = Mathf.Clamp(s, 0, end - 1);
            return start > 0 || end < frames;
        }

        // Two clicks: the first arms it (red, "?"), the second within ARM_SECONDS runs it. Arming another disarms.
        private const double ARM_SECONDS = 3.0;
        private string _armed;
        private double _armedAt;

        private bool Armed(string label) => _armed == label && EditorApplication.timeSinceStartup - _armedAt < ARM_SECONDS;

        private bool ConfirmButton(string label, string tooltip)
        {
            bool armed = Armed(label);
            GUIStyle style = EditorStyles.toolbarButton;
            if (armed)
                style = new GUIStyle(style) { normal = { textColor = DANGER }, hover = { textColor = DANGER }, active = { textColor = DANGER } };
            Color background = GUI.backgroundColor;
            if (armed)
                GUI.backgroundColor = DANGER;
            bool clicked = GUILayout.Button(new GUIContent(armed ? label + "?" : label, armed ? "Click again" : tooltip), style);
            GUI.backgroundColor = background;
            if (!clicked)
                return false;
            if (armed)
            {
                _armed = null;
                return true;
            }
            _armed = label;
            _armedAt = EditorApplication.timeSinceStartup;
            return false;
        }

        public override void OnPreviewGUI(Rect r, GUIStyle background)
        {
            if (Multi)
            {
                GridCell(r, background, false);
                return;
            }
            if (_inner != null)
                _inner.OnPreviewGUI(r, background);
            if (Single && Event.current.type == EventType.Repaint)
            {
                DrawPoleView(r, Clip);
                DrawSpectrogram(r);
                DrawFftPlayhead(r);
                DrawMarkers(r);
            }
        }

        // One cell of the multi-select grid. Unity points our `target` at the cell's clip; the wrapped built-in
        // editor is pointed at the same one, or every cell would draw the first clip's waveform.
        private static PropertyInfo _referenceTargetIndex;

        private void GridCell(Rect r, GUIStyle background, bool interactive)
        {
            if (_inner != null)
            {
                _referenceTargetIndex ??= typeof(Editor).GetProperty("referenceTargetIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                try { _referenceTargetIndex?.SetValue(_inner, _referenceTargetIndex.GetValue(this)); }
                catch { }
                if (Clip != null && Clip.samples > 0 && GroupMarkMouse(r)) // Unity may route cell input to either path
                    return;
                if (interactive)
                    _inner.OnInteractivePreviewGUI(r, background);
                else
                    _inner.OnPreviewGUI(r, background);
            }
            if (Event.current.type != EventType.Repaint || Clip == null || Clip.samples <= 0)
                return;

            DrawPoleView(r, Clip);
            int frames = Clip.samples;
            if (ReadMarks(Clip, out int s, out int e))
            {
                float xs = X(r, s, frames), xe = X(r, e, frames);
                EditorGUI.DrawRect(new Rect(r.x, r.y, xs - r.x, r.height), CUT);
                EditorGUI.DrawRect(new Rect(xe, r.y, r.xMax - xe, r.height), CUT);
                EditorGUI.DrawRect(new Rect(xs - 0.5f, r.y, 1f, r.height), MARKER);
                EditorGUI.DrawRect(new Rect(xe - 0.5f, r.y, 1f, r.height), MARKER);
            }

            // The clip random play picked: a faint outline and its playhead.
            if (Clip == _playing && SourcePosition(out int sample, out bool playing) && playing)
            {
                Color outline = MARKER;
                outline.a = 0.35f;
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1f), outline);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1f, r.width, 1f), outline);
                EditorGUI.DrawRect(new Rect(r.x, r.y, 1f, r.height), outline);
                EditorGUI.DrawRect(new Rect(r.xMax - 1f, r.y, 1f, r.height), outline);
                float x = r.x + r.width * (float)(SmoothSample(sample, true, Clip.frequency) / frames);
                EditorGUI.DrawRect(new Rect(x - 0.5f, r.y, 1f, r.height), Color.white);
            }
        }

        // In the grid: Ctrl-click (Cmd on Mac) sets the start mark, Alt-click the end mark, on EVERY selected clip,
        // at the time clicked in this cell (clamped to each clip's length), replacing their marks; drag to move.
        private int _groupDragging = -1; // 0 start, 1 end

        private bool GroupMarkMouse(Rect r)
        {
            Event e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition) && (EditorGUI.actionKey || e.alt):
                    _groupDragging = EditorGUI.actionKey ? 0 : 1;
                    GUIUtility.hotControl = id;
                    SetGroupMark(Mathf.InverseLerp(r.x, r.xMax, e.mousePosition.x) * Clip.length);
                    e.Use();
                    return true;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    SetGroupMark(Mathf.InverseLerp(r.x, r.xMax, e.mousePosition.x) * Clip.length);
                    e.Use();
                    return true;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    _groupDragging = -1;
                    e.Use();
                    return true;
            }
            return false;
        }

        private void SetGroupMark(float seconds)
        {
            foreach (AudioClip c in _clips)
            {
                int frames = c.samples;
                if (frames <= 0)
                    continue;
                ReadMarks(c, out int start, out int end);
                int frame = Mathf.Clamp(Mathf.RoundToInt(seconds * c.frequency), 0, frames);
                if (_groupDragging == 0)
                    start = Mathf.Clamp(frame, 0, end - 1);
                else
                    end = Mathf.Clamp(frame, start + 1, frames);
                SessionState.SetString(KeyOf(c), start + "," + end + "," + frames);
            }
            Repaint();
            EditorApplication.RepaintProjectWindow();
        }

        public override void OnInteractivePreviewGUI(Rect r, GUIStyle background)
        {
            if (Multi)
            {
                GridCell(r, background, true);
                return;
            }
            Event e = Event.current;
            if (e.type == EventType.MouseLeaveWindow)
                _hovering = false;
            else if (e.type != EventType.Layout && e.type != EventType.Used)
                _hovering = Single && r.Contains(e.mousePosition);

            if (Single)
                HandleMouse(r); // before the built-in, so a grabbed marker doesn't also scrub
            if (_inner != null)
            {
                _inner.OnInteractivePreviewGUI(r, background);
                TakeOverPlayback(); // a click on the waveform starts Unity's player
            }
            if (Single && e.type == EventType.Repaint)
            {
                DrawPoleView(r, Clip);
                DrawSpectrogram(r);
                DrawFftPlayhead(r);
                DrawMarkers(r);
                DrawGhost(r, e);
            }
        }

        // Holding Ctrl (start) or Alt (end) over the waveform: a faint marker where a click would put it.
        private void DrawGhost(Rect r, Event e)
        {
            if (_dragging >= 0 || !r.Contains(e.mousePosition) || !(EditorGUI.actionKey || e.alt))
                return;
            int frames = Clip.samples;
            int frame = Mathf.RoundToInt(Mathf.InverseLerp(r.x, r.xMax, e.mousePosition.x) * frames);
            bool start = EditorGUI.actionKey;
            frame = start ? Mathf.Clamp(frame, 0, _end - 1) : Mathf.Clamp(frame, _start + 1, frames);
            Color ghost = MARKER;
            ghost.a = 0.45f;
            DrawMarker(r, X(r, frame, frames), ghost, Seconds(frame), !start);
        }

        private static float X(Rect r, int frame, int frames) => r.x + r.width * frame / Mathf.Max(1, frames);

        private void DrawMarkers(Rect r)
        {
            int frames = Clip.samples;
            float xs = X(r, _start, frames);
            float xe = X(r, _end, frames);
            EditorGUI.DrawRect(new Rect(r.x, r.y, xs - r.x, r.height), CUT);
            EditorGUI.DrawRect(new Rect(xe, r.y, r.xMax - xe, r.height), CUT);
            DrawMarker(r, xs, MARKER, Seconds(_start), false);
            DrawMarker(r, xe, MARKER, Seconds(_end), true);
        }

        private string Seconds(int frame) => (frame / (float)Mathf.Max(1, Clip.frequency)).ToString("0.000");

        private static void DrawMarker(Rect r, float x, Color color, string label, bool labelLeft)
        {
            EditorGUI.DrawRect(new Rect(x - 1f, r.y, 2f, r.height), color);
            EditorGUI.DrawRect(new Rect(x - 5f, r.y, 10f, 6f), color); // handle
            GUIStyle style = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = color } };
            if (labelLeft)
                style.alignment = TextAnchor.UpperRight;
            Rect labelRect = labelLeft ? new Rect(x - 63f, r.y + 6f, 60f, 14f) : new Rect(x + 3f, r.y + 6f, 60f, 14f);
            GUI.Label(labelRect, label, style);
        }

        private void HandleMouse(Rect r)
        {
            int frames = Clip.samples;
            float xs = X(r, _start, frames);
            float xe = X(r, _end, frames);
            EditorGUIUtility.AddCursorRect(new Rect(xs - GRAB_PX, r.y, GRAB_PX * 2f, r.height), MouseCursor.ResizeHorizontal);
            EditorGUIUtility.AddCursorRect(new Rect(xe - GRAB_PX, r.y, GRAB_PX * 2f, r.height), MouseCursor.ResizeHorizontal);

            int id = GUIUtility.GetControlID(FocusType.Passive);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition) && (EditorGUI.actionKey || e.alt):
                    _dragging = EditorGUI.actionKey ? 0 : 1;
                    Drag(r, e.mousePosition.x, frames);
                    GUIUtility.hotControl = id;
                    e.Use();
                    break;

                case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition):
                    float toStart = Mathf.Abs(e.mousePosition.x - xs);
                    float toEnd = Mathf.Abs(e.mousePosition.x - xe);
                    if (Mathf.Min(toStart, toEnd) > GRAB_PX)
                        return; // not on a marker: the built-in preview scrubs
                    _dragging = toStart < toEnd || (toStart == toEnd && e.mousePosition.x < xs) ? 0 : 1;
                    GUIUtility.hotControl = id;
                    e.Use();
                    break;

                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    Drag(r, e.mousePosition.x, frames);
                    e.Use();
                    break;

                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    _dragging = -1;
                    SaveMarkers();
                    e.Use();
                    break;
            }
        }

        private void Drag(Rect r, float mouseX, int frames)
        {
            int frame = Mathf.RoundToInt(Mathf.InverseLerp(r.x, r.xMax, mouseX) * frames);
            if (_dragging == 0)
                _start = Mathf.Clamp(frame, 0, _end - 1);
            else
                _end = Mathf.Clamp(frame, _start + 1, frames);
        }

        // ---- rewrite --------------------------------------------------------------------------------------------

        private void Trim()
        {
            double from = _start / (double)Clip.samples, to = _end / (double)Clip.samples;
            Rewrite("TRIM", wav => Wav.Trim(wav, from, to), resetMarks: true);
        }

        // Rewrites each clip's .wav that `changeFor` gives a change for (null = skip), in one asset-editing batch.
        private void RewriteEach(string verb, List<AudioClip> clips, Func<AudioClip, Func<byte[], byte[]>> changeFor, bool resetMarks = false)
        {
            var failed = new List<string>();
            var done = new List<string>();
            foreach (AudioClip clip in clips)
            {
                Func<byte[], byte[]> change = changeFor(clip);
                string path = AssetDatabase.GetAssetPath(clip);
                if (change == null)
                    continue;
                if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                {
                    failed.Add(Path.GetFileName(path) + ": not a .wav");
                    continue;
                }
                try
                {
                    byte[] result = change(File.ReadAllBytes(path));
                    Wav.Parse(result);
                    File.WriteAllBytes(path, result);
                    if (resetMarks)
                        SessionState.EraseString(KeyOf(clip));
                    done.Add(path);
                }
                catch (Exception ex)
                {
                    failed.Add(Path.GetFileName(path) + ": " + ex.Message);
                }
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in done)
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            CreateInner();
            Repaint();
            EditorApplication.RepaintProjectWindow();
            if (failed.Count > 0)
                EditorUtility.DisplayDialog(verb, string.Join("\n", failed), "OK");
            EndGuiAfterReimport();
        }

        // Rewrites the source .wav in place (same GUID), reimports and refreshes the preview. resetMarks: the marks
        // go back to the whole clip (cleared before the reimport, so an inspector rebuilt during it starts clean).
        private void Rewrite(string verb, Func<byte[], byte[]> change, bool resetMarks = false)
        {
            string path = AssetDatabase.GetAssetPath(target);
            if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog(verb, "Only .wav files.", "OK");
                return;
            }
            try
            {
                byte[] result = change(File.ReadAllBytes(path));
                Wav.Parse(result); // never write a file that doesn't parse back
                File.WriteAllBytes(path, result);
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog(verb, ex.Message, "OK");
                return;
            }

            if (resetMarks)
                SessionState.EraseString(Key);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            CreateInner(); // drop the built-in preview's cached waveform
            LoadMarkers();
            Repaint();
            EditorApplication.RepaintProjectWindow();
            EndGuiAfterReimport();
        }

        // The reimport rebuilt Unity's importer inspector under this click: drawing the rest of this event would hit
        // its stale preview (NullReferenceException in ObjectPreview.DrawPreview). End the event; the next one is clean.
        private static void EndGuiAfterReimport()
        {
            if (Event.current != null)
                GUIUtility.ExitGUI();
        }
    }
}
#endif
