#if !CLIP_EDITOR_OFF
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace WaveLoop.ClipEditor
{
    // S / D: waveforms single-pole (each channel's amplitude rising from its lane's floor) or double-pole (centred).
    // .wav previews and grid cells are drawn here, over Unity's (whose playhead doesn't know the range copy).
    public partial class ClipEditorInspector
    {
        private const int POLE_BUCKETS = 4096;
        private static readonly Color POLE_GROUND = new Color32(0x20, 0x20, 0x22, 0xFF);

        private sealed class PoleWave
        {
            public long Stamp;
            public float[][] Lo, Hi; // per channel, per bucket
            public Texture2D Texture;
            public int Width, Height;
            public bool Single;
        }

        private static readonly Dictionary<string, PoleWave> _poles = new Dictionary<string, PoleWave>();

        private static void PoleToggle()
        {
            bool single = ClipEditorSettings.SinglePole;
            var label = new GUIContent(single ? "S" : "D", single ? "Single-pole" : "Double-pole");
            if (GUILayout.Button(label, EditorStyles.toolbarButton, GUILayout.Width(22f)))
                ClipEditorSettings.SinglePole = !single;
        }

        private static void DrawPoleView(Rect r, AudioClip clip)
        {
            if (!OwnView(clip) || r.width < 2f || r.height < 2f)
                return;
            string path = AssetDatabase.GetAssetPath(clip);
            long stamp = File.GetLastWriteTimeUtc(path).Ticks;
            if (!_poles.TryGetValue(path, out PoleWave w) || w.Stamp != stamp)
            {
                if (w?.Texture != null)
                    UnityEngine.Object.DestroyImmediate(w.Texture);
                w = new PoleWave { Stamp = stamp };
                Peaks(path, out w.Lo, out w.Hi);
                _poles[path] = w;
            }
            if (w.Lo == null)
                return;

            float ppp = EditorGUIUtility.pixelsPerPoint;
            int width = Mathf.Clamp(Mathf.RoundToInt(r.width * ppp), 2, 4096);
            int height = Mathf.Clamp(Mathf.RoundToInt(r.height * ppp), 2, 4096);
            bool single = ClipEditorSettings.SinglePole;
            if (w.Texture == null || w.Width != width || w.Height != height || w.Single != single)
            {
                if (w.Texture != null)
                    UnityEngine.Object.DestroyImmediate(w.Texture);
                w.Texture = PoleTexture(w.Lo, w.Hi, single, width, height);
                w.Width = width;
                w.Height = height;
                w.Single = single;
            }
            GUI.DrawTexture(r, w.Texture, ScaleMode.StretchToFill, false);
        }

        private static bool OwnView(AudioClip clip)
        {
            if (clip == null)
                return false;
            string path = AssetDatabase.GetAssetPath(clip);
            return path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && File.Exists(path);
        }

        private static void Peaks(string path, out float[][] lo, out float[][] hi)
        {
            lo = hi = null;
            try
            {
                float[] all = Wav.ReadInterleaved(File.ReadAllBytes(path), out int channels, out _);
                int frames = channels > 0 ? all.Length / channels : 0;
                if (frames < 1)
                    return;
                int buckets = Mathf.Min(POLE_BUCKETS, frames);
                var l = new float[channels][];
                var h = new float[channels][];
                for (int c = 0; c < channels; c++)
                {
                    l[c] = new float[buckets];
                    h[c] = new float[buckets];
                }
                for (int f = 0; f < frames; f++)
                {
                    int b = (int)((long)f * buckets / frames);
                    for (int c = 0; c < channels; c++)
                    {
                        float v = all[f * channels + c];
                        l[c][b] = Mathf.Min(l[c][b], v);
                        h[c][b] = Mathf.Max(h[c][b], v);
                    }
                }
                lo = l;
                hi = h;
            }
            catch { }
        }

        // Channel 1 on top, as Unity draws them. Single: up from the lane's floor; double: about its middle.
        private static Texture2D PoleTexture(float[][] lo, float[][] hi, bool single, int width, int height)
        {
            var pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = POLE_GROUND;
            int channels = lo.Length;
            float lane = height / (float)channels;
            for (int c = 0; c < channels; c++)
            {
                float[] l = lo[c], h = hi[c];
                float floor = (channels - 1 - c) * lane, mid = floor + lane * 0.5f;
                for (int x = 0; x < width; x++)
                {
                    int b0 = x * l.Length / width, b1 = Mathf.Max(b0 + 1, (x + 1) * l.Length / width);
                    float min = 0f, max = 0f;
                    for (int b = b0; b < b1 && b < l.Length; b++)
                    {
                        min = Mathf.Min(min, l[b]);
                        max = Mathf.Max(max, h[b]);
                    }
                    float y0, y1;
                    if (single)
                    {
                        y0 = floor;
                        y1 = floor + Mathf.Min(1f, Mathf.Max(-min, max)) * lane * 0.9f;
                    }
                    else
                    {
                        y0 = mid + Mathf.Max(-1f, min) * lane * 0.45f;
                        y1 = mid + Mathf.Min(1f, max) * lane * 0.45f;
                    }
                    int a = Mathf.Clamp(Mathf.RoundToInt(y0), 0, height - 1), z = Mathf.Clamp(Mathf.RoundToInt(y1), 0, height - 1);
                    for (int y = a; y <= z; y++)
                        pixels[y * width + x] = THUMB_WAVE;
                }
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }
    }
}
#endif
