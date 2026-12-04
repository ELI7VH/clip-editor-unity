using System;

namespace WaveLoop.ClipEditor
{
    // UltraKit's analyser (waveloop/windows/ultrakit/src/ultra_spectrum.c), numbers untouched: 8192-point Hann,
    // radix-2, magnitudes / N; 200 log bars 20 Hz .. 20 kHz (or Nyquist), each the peak of its bins; the pink tilt
    // (+4.5 dB an octave about 1 kHz, display only); dB under the peak over 48 dB, 0..1.
    // One difference for a whole clip: the AGC peak is the clip's loudest tilted bar (what the live analyser's
    // instant attack would reach), not a rolling one, so the picture doesn't brighten as it goes. Plain C#.
    public static class Spectrogram
    {
        public const int FFT = 8192;
        public const int BARS = 200;
        public const float FMIN = 20f;
        public const float FMAX = 20000f;
        public const float RANGE_DB = 48f;
        private const float AGC_FLOOR = 0.0004f;
        private const float TILT_DB_OCT = 4.5f;
        private const float TILT_PIVOT = 1000f;

        // [column, bar] 0..1. Column c is centred on sample c * length / columns.
        public static float[,] Compute(float[] mono, int sampleRate, int columns)
        {
            if (mono == null || mono.Length == 0 || sampleRate <= 0 || columns <= 0)
                return new float[0, BARS];
            float fmax = Math.Min(FMAX, sampleRate / 2f);

            // bar edges in bins and tilt gains, once
            var b0 = new int[BARS];
            var b1 = new int[BARS];
            var tilt = new float[BARS];
            for (int i = 0; i < BARS; i++)
            {
                float f0 = FMIN * (float)Math.Pow(fmax / FMIN, (float)i / BARS);
                float f1 = FMIN * (float)Math.Pow(fmax / FMIN, (float)(i + 1) / BARS);
                int lo = Math.Max(0, (int)(f0 * FFT / sampleRate));
                int hi = (int)(f1 * FFT / sampleRate);
                if (hi <= lo) hi = lo + 1;
                b0[i] = lo;
                b1[i] = Math.Min(hi, FFT / 2);
                float fc = FMIN * (float)Math.Pow(fmax / FMIN, (i + 0.5f) / BARS);
                tilt[i] = (float)Math.Pow(10.0, TILT_DB_OCT * Math.Log(fc / TILT_PIVOT, 2.0) / 20.0);
            }

            var window = new float[FFT];
            for (int i = 0; i < FFT; i++)
                window[i] = 0.5f * (1f - (float)Math.Cos(2.0 * Math.PI * i / (FFT - 1)));

            var re = new float[FFT];
            var im = new float[FFT];
            var mags = new float[FFT / 2];
            var tilted = new float[columns, BARS];
            float peak = AGC_FLOOR;
            for (int c = 0; c < columns; c++)
            {
                long centre = (long)c * mono.Length / columns;
                long start = centre - FFT / 2;
                for (int i = 0; i < FFT; i++)
                {
                    long at = start + i;
                    re[i] = at >= 0 && at < mono.Length ? mono[at] * window[i] : 0f;
                    im[i] = 0f;
                }
                Fft(re, im);
                for (int i = 0; i < FFT / 2; i++)
                    mags[i] = (float)Math.Sqrt(re[i] * re[i] + im[i] * im[i]) / FFT;
                for (int i = 0; i < BARS; i++)
                {
                    float m = 0f;
                    for (int k = b0[i]; k < b1[i]; k++)
                        if (mags[k] > m) m = mags[k];
                    float mt = m * tilt[i];
                    tilted[c, i] = mt;
                    if (mt > peak) peak = mt;
                }
            }

            for (int c = 0; c < columns; c++)
                for (int i = 0; i < BARS; i++)
                {
                    float rel = Math.Max(1e-5f, tilted[c, i] / peak);
                    float v = (20f * (float)Math.Log10(rel) + RANGE_DB) / RANGE_DB;
                    tilted[c, i] = v < 0f ? 0f : v > 1f ? 1f : v;
                }
            return tilted;
        }

        // Iterative in-place radix-2 complex FFT (ultra_spectrum.c fft_radix2).
        private static void Fft(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1)
                    j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    float t = re[i]; re[i] = re[j]; re[j] = t;
                    t = im[i]; im[i] = im[j]; im[j] = t;
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                float ang = -2f * (float)Math.PI / len;
                float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    float cr = 1f, ci = 0f;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        float tr = re[b] * cr - im[b] * ci;
                        float ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                        float nr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr;
                        cr = nr;
                    }
                }
            }
        }
    }
}
