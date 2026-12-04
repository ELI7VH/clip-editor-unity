using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WaveLoop.ClipEditor.Tests
{
    // Plain checks (throw on failure), shared by the Unity Test Runner tests and Tools~/wavtest.
    public static class WavChecks
    {
        public struct Case
        {
            public int Tag, Bits, Channels;
            public bool Extensible;
            public override string ToString() => $"{(Tag == 3 ? "float" : "pcm")}{Bits} {Channels}ch{(Extensible ? " ext" : "")}";
        }

        public static IEnumerable<Case> Cases()
        {
            foreach (int bits in new[] { 8, 16, 24, 32 })
                foreach (int ch in new[] { 1, 2 })
                    yield return new Case { Tag = 1, Bits = bits, Channels = ch };
            foreach (int bits in new[] { 32, 64 })
                foreach (int ch in new[] { 1, 2 })
                    yield return new Case { Tag = 3, Bits = bits, Channels = ch };
            yield return new Case { Tag = 1, Bits = 24, Channels = 2, Extensible = true };
            yield return new Case { Tag = 3, Bits = 32, Channels = 2, Extensible = true };
        }

        public const int RATE = 48000;
        public const int FRAMES = 4800;

        // A sine (left 220 Hz at 0.5, right 330 Hz at 0.25), plus an odd-sized LIST chunk before data and a cue
        // chunk after it, so padding and chunk handling get exercised.
        public static byte[] Make(Case c)
        {
            int bytes = c.Bits / 8, block = bytes * c.Channels;
            using (var s = new MemoryStream())
            using (var w = new BinaryWriter(s))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(0); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt "));
                w.Write(c.Extensible ? 40 : 16);
                w.Write((ushort)(c.Extensible ? 0xFFFE : c.Tag));
                w.Write((ushort)c.Channels);
                w.Write(RATE);
                w.Write(RATE * block);
                w.Write((ushort)block);
                w.Write((ushort)c.Bits);
                if (c.Extensible)
                {
                    w.Write((ushort)22); w.Write((ushort)c.Bits); w.Write(c.Channels == 2 ? 3 : 4);
                    w.Write((ushort)c.Tag); w.Write(new byte[] { 0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71 });
                }
                if (c.Tag == 3)
                {
                    w.Write(Encoding.ASCII.GetBytes("fact")); w.Write(4); w.Write(FRAMES);
                }
                w.Write(Encoding.ASCII.GetBytes("LIST")); w.Write(5); w.Write(Encoding.ASCII.GetBytes("INFOx")); w.Write((byte)0);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(FRAMES * block);
                for (int f = 0; f < FRAMES; f++)
                    for (int ch = 0; ch < c.Channels; ch++)
                    {
                        double v = ch == 0 ? 0.5 * Math.Sin(2 * Math.PI * 220 * f / RATE) : 0.25 * Math.Sin(2 * Math.PI * 330 * f / RATE);
                        WriteSample(w, c, v);
                    }
                w.Write(Encoding.ASCII.GetBytes("cue ")); w.Write(4); w.Write(0);
                w.Flush();
                byte[] b = s.ToArray();
                BitConverter.GetBytes(b.Length - 8).CopyTo(b, 4);
                return b;
            }
        }

        private static void WriteSample(BinaryWriter w, Case c, double v)
        {
            if (c.Tag == 3) { if (c.Bits == 32) w.Write((float)v); else w.Write(v); return; }
            switch (c.Bits)
            {
                case 8: w.Write((byte)Math.Round(v * 127 + 128)); break;
                case 16: w.Write((short)Math.Round(v * 32767)); break;
                case 24: int i = (int)Math.Round(v * 8388607); w.Write((byte)i); w.Write((byte)(i >> 8)); w.Write((byte)(i >> 16)); break;
                default: w.Write((int)Math.Round(v * 2147483647.0)); break;
            }
        }

        public static double Sample(byte[] wav, Wav.Format f, int frame, int channel)
        {
            int at = f.DataOffset + frame * f.BlockAlign + channel * (f.Bits / 8);
            if (f.Tag == 3) return f.Bits == 32 ? BitConverter.ToSingle(wav, at) : BitConverter.ToDouble(wav, at);
            switch (f.Bits)
            {
                case 8: return (wav[at] - 128) / 128.0;
                case 16: return BitConverter.ToInt16(wav, at) / 32768.0;
                case 24: return ((wav[at] | (wav[at + 1] << 8) | (wav[at + 2] << 16)) << 8 >> 8) / 8388608.0;
                default: return BitConverter.ToInt32(wav, at) / 2147483648.0;
            }
        }

        private static bool HasChunk(byte[] wav, string id)
        {
            for (int p = 12; p + 8 <= wav.Length;)
            {
                int size = BitConverter.ToInt32(wav, p + 4);
                if (Encoding.ASCII.GetString(wav, p, 4) == id) return true;
                p += 8 + size + (size & 1);
            }
            return false;
        }

        private static int FactFrames(byte[] wav)
        {
            for (int p = 12; p + 12 <= wav.Length;)
            {
                int size = BitConverter.ToInt32(wav, p + 4);
                if (Encoding.ASCII.GetString(wav, p, 4) == "fact") return BitConverter.ToInt32(wav, p + 8);
                p += 8 + size + (size & 1);
            }
            return -1;
        }

        private static void Check(bool ok, Case c, string what)
        {
            if (!ok) throw new Exception($"{c}: {what}");
        }

        public static void Trim(Case c)
        {
            byte[] src = Make(c), before = (byte[])src.Clone();
            byte[] wav = Wav.Trim(src, 0.25, 0.75);
            Wav.Format f = Wav.Parse(wav);
            for (int i = 0; i < src.Length; i++)
                Check(src[i] == before[i], c, "input changed");
            int snap = (int)(RATE * Wav.SNAP_SECONDS);
            Check(Math.Abs(f.Frames - FRAMES / 2) <= 2 * snap + 1, c, $"frames {f.Frames}");
            Check(f.Channels == c.Channels && f.Bits == c.Bits && f.Tag == c.Tag && f.Rate == RATE, c, "fmt changed");
            double tol = c.Bits == 8 ? 1.0 / 128 : 1e-6;
            for (int ch = 0; ch < c.Channels; ch++)
            {
                Check(Math.Abs(Sample(wav, f, 0, ch)) <= tol, c, "first frame not 0");
                Check(Math.Abs(Sample(wav, f, f.Frames - 1, ch)) <= tol, c, "last frame not 0");
            }
            Check(!HasChunk(wav, "cue "), c, "cue kept");
            Check(HasChunk(wav, "LIST"), c, "LIST lost");
            if (c.Tag == 3)
                Check(FactFrames(wav) == f.Frames, c, "fact frames");
        }

        public static void Normalize(Case c)
        {
            byte[] wav = Wav.Normalize(Make(c));
            Wav.Format f = Wav.Parse(wav);
            Check(f.Frames == FRAMES, c, "length changed");
            double peak = 0;
            for (int i = 0; i < f.Frames; i++)
                for (int ch = 0; ch < f.Channels; ch++)
                    peak = Math.Max(peak, Math.Abs(Sample(wav, f, i, ch)));
            double db = 20 * Math.Log10(peak);
            double tol = c.Bits == 8 ? 0.2 : 0.01;
            Check(Math.Abs(db - Wav.NORM_PEAK_DB) <= tol, c, $"peak {db:0.000} dB");
        }

        public static void Mono(Case c)
        {
            if (c.Channels != 2)
            {
                try { Wav.ToMono(Make(c), -1); }
                catch (InvalidDataException) { return; }
                throw new Exception($"{c}: mono of mono should refuse");
            }
            byte[] src = Make(c);
            Wav.Format sf = Wav.Parse(src);
            foreach (int which in new[] { -1, 0, 1 })
            {
                byte[] wav = Wav.ToMono(src, which);
                Wav.Format f = Wav.Parse(wav);
                Check(f.Channels == 1 && f.BlockAlign == c.Bits / 8 && f.ByteRate == RATE * c.Bits / 8, c, "fmt not mono");
                Check(f.Frames == FRAMES && f.Tag == c.Tag && f.Bits == c.Bits, c, "length or format changed");
                double tol = c.Bits == 8 ? 2.0 / 128 : 1e-4;
                foreach (int i in new[] { 37, 1234, 4000 })
                {
                    double l = Sample(src, sf, i, 0), r = Sample(src, sf, i, 1);
                    double want = which < 0 ? (l + r) / 2 : which == 0 ? l : r;
                    Check(Math.Abs(Sample(wav, f, i, 0) - want) <= tol, c, $"mono {which} sample {i}");
                }
            }
        }

        // A 1 kHz sine lights the 1 kHz bar fully and leaves 100 Hz dark; ReadMono averages the channels.
        public static void Waterfall()
        {
            var c = new Case { Tag = 3, Bits = 32, Channels = 1 };
            int n = RATE; // one second
            var mono = new float[n];
            for (int i = 0; i < n; i++)
                mono[i] = 0.5f * (float)Math.Sin(2 * Math.PI * 1000 * i / RATE);
            float[,] rows = Spectrogram.Compute(mono, RATE, 16);
            if (rows.GetLength(0) != 16 || rows.GetLength(1) != Spectrogram.BARS)
                throw new Exception("waterfall shape");
            int bar1k = (int)Math.Floor(Spectrogram.BARS * Math.Log(1000.0 / Spectrogram.FMIN) / Math.Log(Spectrogram.FMAX / Spectrogram.FMIN));
            int bar100 = (int)Math.Floor(Spectrogram.BARS * Math.Log(100.0 / Spectrogram.FMIN) / Math.Log(Spectrogram.FMAX / Spectrogram.FMIN));
            int loudest = 0;
            for (int b = 1; b < Spectrogram.BARS; b++)
                if (rows[8, b] > rows[8, loudest]) loudest = b;
            if (Math.Abs(loudest - bar1k) > 1)
                throw new Exception($"waterfall peak at bar {loudest}, want {bar1k}");
            if (rows[8, loudest] < 0.99f)
                throw new Exception($"waterfall peak {rows[8, loudest]}");
            if (rows[8, bar100] > 0.3f)
                throw new Exception($"waterfall 100 Hz {rows[8, bar100]}");

            byte[] stereo = Make(new Case { Tag = 1, Bits = 16, Channels = 2 });
            float[] m = Wav.ReadMono(stereo, out int rate);
            Wav.Format f = Wav.Parse(stereo);
            if (rate != RATE || m.Length != FRAMES)
                throw new Exception("ReadMono shape");
            double want = (Sample(stereo, f, 1234, 0) + Sample(stereo, f, 1234, 1)) / 2;
            if (Math.Abs(m[1234] - want) > 1e-6)
                throw new Exception("ReadMono mix");
        }

        public static void Garbage()
        {
            foreach (var bad in new[] { new byte[0], Encoding.ASCII.GetBytes("RIFF0000WAVEfmt "), new byte[64] })
            {
                foreach (Func<byte[], byte[]> op in new Func<byte[], byte[]>[] { w => Wav.Trim(w, 0, 1), w => Wav.Normalize(w), w => Wav.ToMono(w, -1) })
                {
                    try { op(bad); }
                    catch (InvalidDataException) { continue; }
                    catch (Exception ex) { throw new Exception("garbage threw " + ex.GetType().Name); }
                    throw new Exception("garbage accepted");
                }
            }
        }
    }
}
