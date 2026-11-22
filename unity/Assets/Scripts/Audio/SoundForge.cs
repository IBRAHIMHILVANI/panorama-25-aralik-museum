using System;

namespace AntepMuseum
{
    /// <summary>Small deterministic random source that is safe to use off the main thread.</summary>
    internal struct Rng
    {
        private uint state;

        public Rng(int seed)
        {
            state = (uint)seed * 2654435761u + 0x9E3779B9u;
            if (state == 0) state = 0x1234567u;
        }

        /// <summary>0 … 1.</summary>
        public float Unit()
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return (state & 0xFFFFFF) / 16777216f;
        }

        /// <summary>-1 … 1.</summary>
        public float Signed() => Unit() * 2f - 1f;
        public float Range(float low, float high) => low + (high - low) * Unit();
        /// <summary>A factor around 1, e.g. Vary(.12) is 0.88 … 1.12.</summary>
        public float Vary(float amount) => 1f + Signed() * amount;
        public int Index(int count) => Math.Min(count - 1, (int)(Unit() * count));
    }

    /// <summary>Two-pole filter (RBJ cookbook forms), transposed direct form II.</summary>
    internal struct Biquad
    {
        private float b0, b1, b2, a1, a2, z1, z2;

        public static Biquad LowPass(float hz, float q = .707f) => Make(hz, q, 0);
        public static Biquad HighPass(float hz, float q = .707f) => Make(hz, q, 1);
        /// <summary>Band-pass with unity gain at the centre frequency.</summary>
        public static Biquad BandPass(float hz, float q) => Make(hz, q, 2);

        /// <summary>Retunes the filter without clearing its memory, for swept sounds.</summary>
        public void Retune(float hz, float q, int kind)
        {
            float keep1 = z1, keep2 = z2;
            this = Make(hz, q, kind);
            z1 = keep1; z2 = keep2;
        }

        private static Biquad Make(float hz, float q, int kind)
        {
            hz = Math.Min(Math.Max(hz, 20f), SoundForge.Rate * .45f);
            double w = 2.0 * Math.PI * hz / SoundForge.Rate;
            float cos = (float)Math.Cos(w), alpha = (float)Math.Sin(w) / (2f * q);
            float a0 = 1f + alpha;
            Biquad f = default;
            switch (kind)
            {
                case 0: f.b0 = (1f - cos) * .5f; f.b1 = 1f - cos; f.b2 = f.b0; break;
                case 1: f.b0 = (1f + cos) * .5f; f.b1 = -(1f + cos); f.b2 = f.b0; break;
                default: f.b0 = alpha; f.b1 = 0f; f.b2 = -alpha; break;
            }
            f.b0 /= a0; f.b1 /= a0; f.b2 /= a0;
            f.a1 = -2f * cos / a0; f.a2 = (1f - alpha) / a0;
            return f;
        }

        public float Step(float x)
        {
            float y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return y;
        }
    }

    /// <summary>
    /// Synthesis building blocks for the procedural sound kit. Everything here is
    /// plain arithmetic on float buffers, so recipes can run on a worker thread.
    /// </summary>
    internal static class SoundForge
    {
        public const int Rate = 44100;
        private const float Tau = 6.2831853f;

        public static int Samples(float seconds) => Math.Max(1, (int)(seconds * Rate));
        public static float Db(float decibels) => (float)Math.Pow(10.0, decibels / 20.0);
        public static float Cents(float cents) => (float)Math.Pow(2.0, cents / 1200.0);

        /// <summary>Noise limited to a band and scaled to unit RMS, so layer gains mean what they say.</summary>
        public static float[] Band(int count, float lowHz, float highHz, ref Rng rng)
        {
            var data = new float[count];
            var high = Biquad.HighPass(lowHz);
            var low = Biquad.LowPass(highHz);
            // The filters ring in for a moment; run them before the kept part starts.
            for (int i = 0; i < 512; i++) low.Step(high.Step(rng.Signed()));
            double sum = 0;
            for (int i = 0; i < count; i++)
            {
                float v = low.Step(high.Step(rng.Signed()));
                data[i] = v; sum += v * v;
            }
            float scale = 1f / (float)Math.Sqrt(Math.Max(1e-9, sum / count));
            for (int i = 0; i < count; i++) data[i] *= scale;
            return data;
        }

        /// <summary>Noise through a narrow resonance, unit RMS. Used for hollow, whistling air.</summary>
        public static float[] Resonance(int count, float hz, float q, ref Rng rng)
        {
            var data = new float[count];
            var filter = Biquad.BandPass(hz, q);
            for (int i = 0; i < 2048; i++) filter.Step(rng.Signed());
            double sum = 0;
            for (int i = 0; i < count; i++)
            {
                float v = filter.Step(rng.Signed());
                data[i] = v; sum += v * v;
            }
            float scale = 1f / (float)Math.Sqrt(Math.Max(1e-9, sum / count));
            for (int i = 0; i < count; i++) data[i] *= scale;
            return data;
        }

        /// <summary>A slowly wandering value in 0 … 1 that changes direction about <paramref name="rateHz"/> times a second.</summary>
        public static float[] Wander(int count, float rateHz, ref Rng rng)
        {
            var data = new float[count];
            int span = Math.Max(8, (int)(Rate / rateHz));
            float from = rng.Unit(), to = rng.Unit();
            for (int i = 0, k = 0; i < count; i++, k++)
            {
                if (k == span) { k = 0; from = to; to = rng.Unit(); }
                float t = (float)k / span;
                data[i] = from + (to - from) * (.5f - .5f * (float)Math.Cos(Math.PI * t));
            }
            return data;
        }

        /// <summary>Adds a sine that dies away. <paramref name="decay"/> is the time to fall to 37 %.</summary>
        public static void Tone(float[] into, float at, float hz, float gain, float decay, float attack = .002f)
        {
            int start = Samples(at) - 1;
            int length = Math.Min(into.Length - start, Samples(decay * 7f));
            double step = Tau * hz / Rate;
            float rise = Math.Max(1f, attack * Rate);
            for (int i = 0; i < length; i++)
            {
                float envelope = (float)Math.Exp(-i / (decay * Rate)) * Math.Min(1f, i / rise);
                into[start + i] += gain * envelope * (float)Math.Sin(step * i);
            }
        }

        /// <summary>Adds a sine whose pitch falls from <paramref name="fromHz"/> to <paramref name="toHz"/>: thumps, drum skins, chirps.</summary>
        public static void Sweep(float[] into, float at, float fromHz, float toHz, float glide, float gain, float decay, float attack = .002f)
        {
            int start = Samples(at) - 1;
            int length = Math.Min(into.Length - start, Samples(decay * 7f));
            double phase = 0;
            float rise = Math.Max(1f, attack * Rate);
            for (int i = 0; i < length; i++)
            {
                float hz = toHz + (fromHz - toHz) * (float)Math.Exp(-i / (glide * Rate));
                phase += Tau * hz / Rate;
                float envelope = (float)Math.Exp(-i / (decay * Rate)) * Math.Min(1f, i / rise);
                into[start + i] += gain * envelope * (float)Math.Sin(phase);
            }
        }

        /// <summary>Adds a burst of band noise that dies away: scuffs, slaps, cracks, hisses.</summary>
        public static void Burst(float[] into, float at, float lowHz, float highHz, float gain, float decay, float attack, ref Rng rng)
        {
            int start = Samples(at) - 1;
            int length = Math.Min(into.Length - start, Samples(decay * 7f + attack));
            if (length <= 0) return;
            var noise = Band(length, lowHz, highHz, ref rng);
            float rise = Math.Max(1f, attack * Rate);
            for (int i = 0; i < length; i++)
                into[start + i] += gain * noise[i] * (float)Math.Exp(-Math.Max(0f, i - rise) / (decay * Rate)) * Math.Min(1f, i / rise);
        }

        /// <summary>
        /// One plucked string (Karplus-Strong with a tuning all-pass so makam intervals stay exact).
        /// <paramref name="sustain"/> is the time to fall 60 dB, <paramref name="bright"/> 0 dull … 1 wiry,
        /// <paramref name="pick"/> where along the string it is plucked (0 … .5).
        /// </summary>
        public static void Pluck(float[] into, float at, float hz, float gain, float sustain, float bright, float pick, ref Rng rng)
        {
            int start = Samples(at) - 1;
            int length = Math.Min(into.Length - start, Samples(sustain * 1.15f));
            if (length <= 0) return;
            float period = Rate / hz;
            float stretch = .5f - .44f * Math.Min(1f, Math.Max(0f, bright));
            int size = Math.Max(2, (int)(period - stretch - .1f));
            float fraction = period - stretch - size;
            float allpass = (1f - fraction) / (1f + fraction);
            float loss = (float)Math.Pow(10.0, -3.0 / (hz * sustain));

            var line = new float[size];
            float smooth = 0, mean = 0, hardness = .25f + .7f * bright;
            for (int i = 0; i < size; i++)
            {
                smooth += (rng.Signed() - smooth) * hardness;
                line[i] = smooth; mean += smooth;
            }
            mean /= size;
            int comb = Math.Max(1, (int)(pick * size));
            // Removing what a plucking point cannot excite gives the hollow, nasal colour of a real pluck.
            for (int i = size - 1; i >= 0; i--)
                line[i] = (line[i] - mean) - (i >= comb ? line[i - comb] - mean : 0f);

            float previous = 0, apIn = 0, apOut = 0;
            int head = 0;
            float release = Math.Max(1f, .04f * Rate);
            for (int i = 0; i < length; i++)
            {
                float x = line[head];
                float filtered = ((1f - stretch) * x + stretch * previous) * loss;
                previous = x;
                float y = allpass * filtered + apIn - allpass * apOut;
                apIn = filtered; apOut = y;
                line[head] = y;
                if (++head == size) head = 0;
                float edge = Math.Min(1f, i / 40f) * Math.Min(1f, (length - i) / release);
                into[start + i] += gain * x * edge;
            }
        }

        /// <summary>Adds <paramref name="source"/> at a time offset.</summary>
        public static void Mix(float[] into, float[] source, float at, float gain)
        {
            int start = Samples(at) - 1;
            int length = Math.Min(source.Length, into.Length - start);
            for (int i = 0; i < length; i++) into[start + i] += source[i] * gain;
        }

        /// <summary>
        /// Schroeder room: six damped combs into three all-passes. Works in place, so the
        /// buffer must already be long enough to hold the tail.
        /// </summary>
        public static void Room(float[] data, float decaySeconds, float wet, float dampHz)
        {
            int[] combs = { 1310, 1636, 1813, 1927, 2086, 2342 };
            int[] passes = { 221, 75, 347 };
            var wetSignal = new float[data.Length];
            float damp = 1f - (float)Math.Exp(-Tau * dampHz / Rate);
            foreach (int size in combs)
            {
                var line = new float[size];
                float feedback = (float)Math.Pow(10.0, -3.0 * size / (Rate * decaySeconds)), store = 0;
                for (int i = 0, head = 0; i < data.Length; i++)
                {
                    float y = line[head];
                    store += (y - store) * damp;
                    line[head] = data[i] + store * feedback;
                    if (++head == size) head = 0;
                    wetSignal[i] += y;
                }
            }
            foreach (int size in passes)
            {
                var line = new float[size];
                for (int i = 0, head = 0; i < data.Length; i++)
                {
                    float delayed = line[head], x = wetSignal[i];
                    float y = delayed - .5f * x;
                    line[head] = x + .5f * y;
                    if (++head == size) head = 0;
                    wetSignal[i] = y;
                }
            }
            float level = wet / combs.Length;
            for (int i = 0; i < data.Length; i++) data[i] += wetSignal[i] * level;
        }

        /// <summary>In-place low-pass, for darkening a finished voice.</summary>
        public static void Darken(float[] data, float hz)
        {
            var filter = Biquad.LowPass(hz);
            for (int i = 0; i < data.Length; i++) data[i] = filter.Step(data[i]);
        }

        /// <summary>In-place high-pass: removes what a phone speaker cannot play and would only eat headroom.</summary>
        public static void Thin(float[] data, float hz)
        {
            var filter = Biquad.HighPass(hz);
            for (int i = 0; i < data.Length; i++) data[i] = filter.Step(data[i]);
        }

        /// <summary>Short linear fades so no clip starts or ends on a step.</summary>
        public static void Fade(float[] data, float inSeconds, float outSeconds)
        {
            int a = Math.Min(data.Length / 2, Samples(inSeconds)), b = Math.Min(data.Length / 2, Samples(outSeconds));
            for (int i = 0; i < a; i++) data[i] *= (float)i / a;
            for (int i = 0; i < b; i++) data[data.Length - 1 - i] *= (float)i / b;
        }

        /// <summary>Scales so the loudest sample sits at <paramref name="decibels"/> below full scale.</summary>
        public static void Peak(float[] data, float decibels)
        {
            float peak = 0;
            for (int i = 0; i < data.Length; i++) peak = Math.Max(peak, Math.Abs(data[i]));
            if (peak < 1e-6f) return;
            float scale = Db(decibels) / peak;
            for (int i = 0; i < data.Length; i++) data[i] *= scale;
        }

        /// <summary>
        /// Rounds off the pluck transient so the body of a note carries: a string that is all
        /// attack measures loud and sounds quiet. <paramref name="drive"/> 1 is gentle, 3 is firm.
        /// </summary>
        public static void Squash(float[] data, float drive)
        {
            float peak = 0;
            for (int i = 0; i < data.Length; i++) peak = Math.Max(peak, Math.Abs(data[i]));
            if (peak < 1e-6f) return;
            float scale = drive / peak, unit = 1f / (float)Math.Tanh(drive);
            for (int i = 0; i < data.Length; i++) data[i] = (float)Math.Tanh(data[i] * scale) * unit;
        }

        /// <summary>Scales a bed to an average level, then holds stray peaks under a ceiling with a soft knee.</summary>
        public static void Level(float[] data, float rmsDecibels, float ceilingDecibels)
        {
            double sum = 0;
            for (int i = 0; i < data.Length; i++) sum += data[i] * data[i];
            float rms = (float)Math.Sqrt(sum / data.Length);
            if (rms < 1e-7f) return;
            float scale = Db(rmsDecibels) / rms, ceiling = Db(ceilingDecibels);
            for (int i = 0; i < data.Length; i++)
                data[i] = ceiling * (float)Math.Tanh(data[i] * scale / ceiling);
        }

        /// <summary>
        /// Turns a texture that is longer than the loop into a loop with no seam: the
        /// surplus tail is cross-faded under the head at equal power.
        /// </summary>
        public static float[] Loop(float[] longer, int loopSamples)
        {
            int overlap = longer.Length - loopSamples;
            var loop = new float[loopSamples];
            Array.Copy(longer, loop, loopSamples);
            for (int i = 0; i < overlap; i++)
            {
                double angle = .5 * Math.PI * i / overlap;
                loop[i] = longer[i] * (float)Math.Sin(angle) + longer[loopSamples + i] * (float)Math.Cos(angle);
            }
            return loop;
        }

        /// <summary>
        /// Adds a steady sine to a loop. The pitch is nudged to a whole number of cycles
        /// in the loop so the join is exact.
        /// </summary>
        public static void Hum(float[] loop, float hz, float gain, float phase = 0)
        {
            double seconds = (double)loop.Length / Rate;
            double cycles = Math.Round(hz * seconds);
            double step = 2.0 * Math.PI * cycles / loop.Length;
            for (int i = 0; i < loop.Length; i++) loop[i] += gain * (float)Math.Sin(step * i + phase);
        }

        /// <summary>
        /// Wind strength 0 … 1 at a position in the outdoor loop (0 … 1). Built from whole
        /// cycles so it joins itself; the foliage reads the same curve the ear hears.
        /// </summary>
        public static float Gust(float phase)
        {
            float a = Tau * phase;
            float g = .54f + .25f * (float)Math.Sin(2f * a + .6f) + .14f * (float)Math.Sin(5f * a + 2.1f) + .07f * (float)Math.Sin(9f * a);
            return g < 0f ? 0f : g > 1f ? 1f : g;
        }
    }
}
