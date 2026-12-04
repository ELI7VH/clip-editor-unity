using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WaveLoop.ClipEditor
{
    // RIFF/WAVE edits on the file's bytes, in the file's own sample format (8-bit unsigned, 16/24/32-bit int,
    // 32/64-bit float, plain or WAVE_FORMAT_EXTENSIBLE). No Unity types: usable and testable outside the editor.
    public static class Wav
    {
        public const double SNAP_SECONDS = 0.005; // edges move to a zero crossing within this
        public const double FADE_SECONDS = 0.001; // then a half-cosine fade over this
        public const double NORM_PEAK_DB = -1.0;

        public struct Format
        {
            public int Tag;        // 1 PCM, 3 float (sub-format when extensible)
            public int Channels;
            public int Rate;
            public int ByteRate;
            public int BlockAlign;
            public int Bits;
            public int DataOffset; // first sample byte
            public int DataSize;
            public int Frames => BlockAlign > 0 ? DataSize / BlockAlign : 0;
        }

        // Parses the header and checks it: RIFF size matches the file, chunks fit, fmt fields agree with each other.
        public static Format Parse(byte[] wav)
        {
            if (wav == null || wav.Length < 12 || Tag(wav, 0) != "RIFF" || Tag(wav, 8) != "WAVE")
                throw new InvalidDataException("Not a RIFF/WAVE file.");
            if (BitConverter.ToUInt32(wav, 4) != wav.Length - 8)
                throw new InvalidDataException("RIFF size does not match the file.");

            var f = new Format { DataOffset = -1 };
            bool fmt = false;
            for (int pos = 12; pos + 8 <= wav.Length;)
            {
                uint size = BitConverter.ToUInt32(wav, pos + 4);
                if (pos + 8 + size > wav.Length)
                    throw new InvalidDataException($"Chunk '{Tag(wav, pos)}' runs past the end.");
                string id = Tag(wav, pos);
                if (id == "fmt ")
                {
                    int at = pos + 8;
                    f.Tag = BitConverter.ToUInt16(wav, at);
                    f.Channels = BitConverter.ToUInt16(wav, at + 2);
                    f.Rate = (int)BitConverter.ToUInt32(wav, at + 4);
                    f.ByteRate = (int)BitConverter.ToUInt32(wav, at + 8);
                    f.BlockAlign = BitConverter.ToUInt16(wav, at + 12);
                    f.Bits = BitConverter.ToUInt16(wav, at + 14);
                    if (f.Tag == 0xFFFE && size >= 26)
                        f.Tag = BitConverter.ToUInt16(wav, at + 24);
                    fmt = true;
                }
                else if (id == "data")
                {
                    f.DataOffset = pos + 8;
                    f.DataSize = (int)size;
                }
                pos += 8 + (int)size + (int)(size & 1);
            }
            if (!fmt || f.DataOffset < 0)
                throw new InvalidDataException("No fmt or data chunk.");
            if (f.BlockAlign != f.Channels * f.Bits / 8 || f.ByteRate != f.Rate * f.BlockAlign)
                throw new InvalidDataException("fmt fields disagree.");
            if (f.DataSize % f.BlockAlign != 0)
                throw new InvalidDataException("data is not whole frames.");
            return f;
        }

        // Peak normalize: every sample scaled so the loudest lands at peakDb (same format, same length).
        public static byte[] Normalize(byte[] wav, double peakDb = NORM_PEAK_DB)
        {
            Header(wav, out int format, out int bits, out int channels, out int block, out _, out var chunks);
            var data = chunks.Find(c => c.id == "data");
            if (data.id == null)
                throw new InvalidDataException("No data chunk.");

            byte[] result = (byte[])wav.Clone();
            var pcm = new Pcm(result, format, bits, channels, block);
            int bytes = bits / 8, samples = data.size / block * channels;
            double peak = 0;
            for (int i = 0; i < samples; i++)
                peak = Math.Max(peak, Math.Abs(pcm.Get(data.offset + i * bytes)));
            if (peak <= 0)
                throw new InvalidDataException("Silent file.");

            double gain = Math.Pow(10.0, peakDb / 20.0) / peak;
            for (int i = 0; i < samples; i++)
            {
                int at = data.offset + i * bytes;
                pcm.Set(at, pcm.Get(at) * gain);
            }
            return result;
        }

        // Stereo to one channel. channel: -1 averages both, 0 keeps left, 1 keeps right. Every chunk is kept.
        public static byte[] ToMono(byte[] wav, int channel)
        {
            Header(wav, out int format, out int bits, out int channels, out int block, out _, out var chunks);
            if (channels != 2)
                throw new InvalidDataException($"{channels} channels; needs stereo.");
            int bytes = bits / 8;

            return Write(chunks, c =>
            {
                byte[] body = new byte[c.size];
                Buffer.BlockCopy(wav, c.offset, body, 0, c.size);
                if (c.id == "fmt ")
                {
                    int rate = BitConverter.ToInt32(body, 4);
                    BitConverter.GetBytes((ushort)1).CopyTo(body, 2);      // channels
                    BitConverter.GetBytes(rate * bytes).CopyTo(body, 8);   // byte rate
                    BitConverter.GetBytes((ushort)bytes).CopyTo(body, 12); // block align
                    if (BitConverter.ToUInt16(body, 0) == 0xFFFE && c.size >= 24)
                        BitConverter.GetBytes(4).CopyTo(body, 20);         // channel mask: front centre
                }
                else if (c.id == "data")
                {
                    int frames = c.size / block;
                    var src = new Pcm(wav, format, bits, 2, block);
                    byte[] mono = new byte[frames * bytes];
                    var dst = new Pcm(mono, format, bits, 1, bytes);
                    for (int f = 0; f < frames; f++)
                    {
                        int at = c.offset + f * block;
                        double l = src.Get(at), r = src.Get(at + bytes);
                        dst.Set(f * bytes, channel < 0 ? (l + r) * 0.5 : channel == 0 ? l : r);
                    }
                    body = mono;
                }
                return body;
            });
        }

        // Cuts the sample data to [from, to) (fractions of its length). Each edge moves to a zero crossing within
        // SNAP_SECONDS, then fades over FADE_SECONDS, so the first and last frames are 0. cue / smpl are dropped
        // (their positions would point at the wrong samples); fact gets the new frame count.
        public static byte[] Trim(byte[] wav, double from, double to)
        {
            Header(wav, out int format, out int bits, out int channels, out int block, out int rate, out var chunks);
            var pcm = new Pcm((byte[])wav.Clone(), format, bits, channels, block);
            int keptFrames = -1;

            chunks.RemoveAll(c => c.id == "cue " || c.id == "smpl");
            byte[] result = Write(chunks, c =>
            {
                int offset = c.offset, size = c.size;
                if (c.id == "data")
                {
                    int frames = size / block;
                    int snap = Math.Max(1, (int)(rate * SNAP_SECONDS));
                    int a = (int)Math.Round(from * frames);
                    int b = Math.Min(frames, Math.Max(a + 1, (int)Math.Round(to * frames)));
                    if (a > 0)
                        a = pcm.NearestCrossing(offset, frames, a, snap);
                    if (b < frames)
                        b = pcm.NearestCrossing(offset, frames, b, snap);
                    if (b <= a)
                        b = Math.Min(frames, a + 1);
                    // Length check: the cut may move each edge by at most the snap window.
                    int expected = (int)Math.Round((to - from) * frames);
                    if (Math.Abs((b - a) - expected) > 2 * snap + 1)
                        throw new InvalidDataException($"Trim length check failed: {b - a} frames, expected about {expected}.");
                    offset += a * block;
                    size = (b - a) * block;
                    keptFrames = b - a;
                    pcm.Fade(offset, keptFrames, Math.Max(1, (int)(rate * FADE_SECONDS)));
                }
                byte[] body = new byte[size];
                Buffer.BlockCopy(pcm.Bytes, offset, body, 0, size);
                return body;
            });
            if (keptFrames < 0)
                throw new InvalidDataException("No data chunk.");

            for (int p = 12; p + 12 <= result.Length;)
            {
                int size = BitConverter.ToInt32(result, p + 4);
                if (Tag(result, p) == "fact")
                    BitConverter.GetBytes(keptFrames).CopyTo(result, p + 8);
                p += 8 + size + (size & 1);
            }
            return result;
        }

        // Every sample, channels interleaved, -1..1.
        public static float[] ReadInterleaved(byte[] wav, out int channels, out int rate)
        {
            Header(wav, out int format, out int bits, out channels, out int block, out rate, out var chunks);
            var data = chunks.Find(c => c.id == "data");
            if (data.id == null)
                throw new InvalidDataException("No data chunk.");
            var pcm = new Pcm(wav, format, bits, channels, block);
            int bytes = bits / 8, frames = data.size / block;
            var all = new float[frames * channels];
            for (int f = 0; f < frames; f++)
                for (int c = 0; c < channels; c++)
                    all[f * channels + c] = (float)pcm.Get(data.offset + f * block + c * bytes);
            return all;
        }

        // All channels averaged, -1..1, plus the sample rate.
        public static float[] ReadMono(byte[] wav, out int rate)
        {
            Header(wav, out int format, out int bits, out int channels, out int block, out rate, out var chunks);
            var data = chunks.Find(c => c.id == "data");
            if (data.id == null)
                throw new InvalidDataException("No data chunk.");
            var pcm = new Pcm(wav, format, bits, channels, block);
            int bytes = bits / 8, frames = data.size / block;
            var mono = new float[frames];
            for (int f = 0; f < frames; f++)
            {
                double sum = 0;
                for (int c = 0; c < channels; c++)
                    sum += pcm.Get(data.offset + f * block + c * bytes);
                mono[f] = (float)(sum / channels);
            }
            return mono;
        }

        // ---- internals ----------------------------------------------------------------------------------------

        private struct Chunk
        {
            public string id;
            public int offset, size;
        }

        private static void Header(byte[] wav, out int format, out int bits, out int channels, out int block,
            out int rate, out List<Chunk> chunks)
        {
            if (wav == null || wav.Length < 12 || Tag(wav, 0) != "RIFF" || Tag(wav, 8) != "WAVE")
                throw new InvalidDataException("Not a RIFF/WAVE file.");
            format = bits = channels = block = rate = 0;
            chunks = new List<Chunk>();
            for (int pos = 12; pos + 8 <= wav.Length;)
            {
                string id = Tag(wav, pos);
                int size = (int)Math.Min(BitConverter.ToUInt32(wav, pos + 4), (uint)(wav.Length - pos - 8));
                chunks.Add(new Chunk { id = id, offset = pos + 8, size = size });
                if (id == "fmt ")
                {
                    int f = pos + 8;
                    format = BitConverter.ToUInt16(wav, f);
                    channels = BitConverter.ToUInt16(wav, f + 2);
                    rate = (int)BitConverter.ToUInt32(wav, f + 4);
                    block = BitConverter.ToUInt16(wav, f + 12);
                    bits = BitConverter.ToUInt16(wav, f + 14);
                    if (format == 0xFFFE && size >= 26)
                        format = BitConverter.ToUInt16(wav, f + 24); // WAVE_FORMAT_EXTENSIBLE: the sub-format
                }
                pos += 8 + size + (size & 1);
            }
            if (block == 0 || channels == 0)
                throw new InvalidDataException("No fmt chunk.");
            if (!(format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32)) && !(format == 3 && (bits == 32 || bits == 64)))
                throw new InvalidDataException($"Unsupported WAV format {format}, {bits}-bit.");
        }

        private static byte[] Write(List<Chunk> chunks, Func<Chunk, byte[]> body)
        {
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(0); // filled in below
                w.Write(Encoding.ASCII.GetBytes("WAVE"));
                foreach (var c in chunks)
                {
                    byte[] b = body(c);
                    w.Write(Encoding.ASCII.GetBytes(c.id));
                    w.Write(b.Length);
                    w.Write(b);
                    if ((b.Length & 1) == 1)
                        w.Write((byte)0);
                }
                w.Flush();
                byte[] result = stream.ToArray();
                BitConverter.GetBytes(result.Length - 8).CopyTo(result, 4);
                return result;
            }
        }

        private static string Tag(byte[] b, int at) => Encoding.ASCII.GetString(b, at, 4);

        private sealed class Pcm
        {
            public readonly byte[] Bytes;
            private readonly int _format, _bits, _channels, _block, _bytes;

            public Pcm(byte[] b, int format, int bits, int channels, int block)
            {
                Bytes = b; _format = format; _bits = bits; _channels = channels; _block = block; _bytes = bits / 8;
            }

            public double Get(int at)
            {
                if (_format == 3)
                    return _bits == 32 ? BitConverter.ToSingle(Bytes, at) : BitConverter.ToDouble(Bytes, at);
                switch (_bits)
                {
                    case 8: return (Bytes[at] - 128) / 128.0;
                    case 16: return BitConverter.ToInt16(Bytes, at) / 32768.0;
                    case 24: return ((Bytes[at] | (Bytes[at + 1] << 8) | (Bytes[at + 2] << 16)) << 8 >> 8) / 8388608.0;
                    default: return BitConverter.ToInt32(Bytes, at) / 2147483648.0;
                }
            }

            public void Set(int at, double v)
            {
                if (_format == 3)
                {
                    byte[] raw = _bits == 32 ? BitConverter.GetBytes((float)v) : BitConverter.GetBytes(v);
                    Buffer.BlockCopy(raw, 0, Bytes, at, raw.Length);
                    return;
                }
                switch (_bits)
                {
                    case 8: Bytes[at] = (byte)Clamp(Math.Round(v * 128.0) + 128, 0, 255); return;
                    case 16: BitConverter.GetBytes((short)Clamp(Math.Round(v * 32768.0), -32768, 32767)).CopyTo(Bytes, at); return;
                    case 24:
                        int i = (int)Clamp(Math.Round(v * 8388608.0), -8388608, 8388607);
                        Bytes[at] = (byte)i; Bytes[at + 1] = (byte)(i >> 8); Bytes[at + 2] = (byte)(i >> 16);
                        return;
                    default: BitConverter.GetBytes((int)Clamp(Math.Round(v * 2147483648.0), int.MinValue, int.MaxValue)).CopyTo(Bytes, at); return;
                }
            }

            private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

            private double Mix(int data, int frame)
            {
                double sum = 0;
                for (int c = 0; c < _channels; c++)
                    sum += Get(data + frame * _block + c * _bytes);
                return sum / _channels;
            }

            // Nearest frame within `window` where the mixed signal crosses zero (either way); the frame itself if none.
            public int NearestCrossing(int data, int frames, int frame, int window)
            {
                bool Crosses(int i) => i > 0 && i < frames && (Mix(data, i - 1) <= 0) != (Mix(data, i) <= 0);
                for (int d = 0; d <= window; d++)
                {
                    if (Crosses(frame - d)) return frame - d;
                    if (Crosses(frame + d)) return frame + d;
                }
                return frame;
            }

            // Half-cosine in over the first `n` frames and out over the last `n`: the first and last frames are 0.
            public void Fade(int data, int frames, int n)
            {
                n = Math.Min(n, Math.Max(1, frames / 2));
                for (int i = 0; i < n; i++)
                {
                    double g = 0.5 - 0.5 * Math.Cos(Math.PI * i / n);
                    for (int c = 0; c < _channels; c++)
                    {
                        int head = data + i * _block + c * _bytes;
                        int tail = data + (frames - 1 - i) * _block + c * _bytes;
                        Set(head, Get(head) * g);
                        Set(tail, Get(tail) * g);
                    }
                }
            }
        }
    }
}
