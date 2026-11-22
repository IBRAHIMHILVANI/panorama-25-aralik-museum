using System;
using static AntepMuseum.SoundForge;

namespace AntepMuseum
{
    /// <summary>
    /// The recipe for every sound in the game. Each recipe is deterministic and
    /// thread-safe: it returns mono samples at <see cref="SoundForge.Rate"/>, already
    /// faded and levelled according to the loudness plan below.
    ///
    /// Loudness plan (clip level, before the play volume set by the sound rig):
    ///   stingers and tram bell   peak  -3 … -4 dBFS
    ///   pickup, confirm, deny    peak  -5 … -6 dBFS
    ///   footsteps                peak  -6 dBFS
    ///   interface ticks, pages   peak  -8 … -11 dBFS
    ///   ambience spots           peak -10 … -13 dBFS
    ///   battle and tram loops    RMS  -18 … -20 dBFS
    ///   room tones and drone     RMS  -22 … -28 dBFS
    /// Energy is kept between 300 Hz and 4 kHz, where a phone speaker can play it.
    /// </summary>
    internal static class SoundRecipes
    {
        // Clip ids. The first sixteen match the public Cue enum one to one.
        public const int Steps = 16, StepSurfaces = 5, StepVariants = 5;
        public const int Beds = Steps + StepSurfaces * StepVariants;
        public const int BedStation = Beds, BedCourtyard = Beds + 1, BedAtrium = Beds + 2, BedArchive = Beds + 3,
            BedPassage = Beds + 4, BedGallery = Beds + 5, BedPanorama = Beds + 6, BedCinema = Beds + 7;
        public const int BattleLow = Beds + 8, BattleHigh = Beds + 9, Drone = Beds + 10;
        public const int Kanun = Drone + 1, KanunBases = 3;
        public const int Ud = Kanun + KanunBases, UdBases = 2;
        public const int TramRoll = Ud + UdBases, TramIdle = TramRoll + 1, TramBrake = TramRoll + 2;
        public const int Bird = TramBrake + 1, Birds = 4;
        public const int Drip = Bird + Birds, Drips = 3;
        public const int Far = Drip + Drips, Fars = 3;
        public const int Paper = Far + Fars, Papers = 2;
        public const int Car = Paper + Papers, Cars = 2;
        public const int Count = Car + Cars;

        /// <summary>The tonic of every makam used in the game: D above middle C.</summary>
        public const float Tonic = 293.66f;
        /// <summary>Pitches of the sampled kanun strings (D4, A4, D5) and ud strings (D3, A3).</summary>
        public static readonly float[] KanunHz = { Tonic, Tonic * 1.5f, Tonic * 2f };
        public static readonly float[] UdHz = { Tonic * .5f, Tonic * .75f };

        // Makam colours in cents above the tonic, one octave each.
        public static readonly float[] Rast = { 0, 204, 384, 498, 702, 906, 1088 };
        public static readonly float[] Hicaz = { 0, 113, 385, 498, 702, 792, 996 };
        public static readonly float[] Ussak = { 0, 151, 294, 498, 702, 853, 996 };

        /// <summary>Cents above the tonic for a scale degree; degrees run past the octave in both directions.</summary>
        public static float DegreeCents(float[] makam, int degree)
        {
            int octave = (int)Math.Floor(degree / 7.0);
            return makam[degree - octave * 7] + 1200f * octave;
        }

        private static float Pitch(float[] makam, int degree) => Tonic * Cents(DegreeCents(makam, degree));

        public static bool IsLoop(int id) => id >= Beds && id <= Drone || id == TramRoll || id == TramIdle;

        public static string Name(int id)
        {
            if (id < Steps) return ((Cue)id).ToString();
            if (id < Beds) return "Step " + (id - Steps);
            if (id < BattleLow) return "Room tone " + (id - Beds);
            if (id < Kanun) return id == Drone ? "Drone" : "Battle " + (id - BattleLow);
            if (id < TramRoll) return "String " + (id - Kanun);
            if (id < Bird) return "Tram " + (id - TramRoll);
            return "Spot " + (id - Bird);
        }

        public static float[] Render(int id)
        {
            var rng = new Rng(7919 + id * 104729);
            if (id < Steps) return RenderCue((Cue)id, ref rng);
            if (id < Beds) return Step((id - Steps) / StepVariants, (id - Steps) % StepVariants, ref rng);
            if (id < BattleLow) return Bed(id, ref rng);
            if (id == BattleLow) return BattleRumble(ref rng);
            if (id == BattleHigh) return BattleFire(ref rng);
            if (id == Drone) return DroneLoop(ref rng);
            if (id < Ud) return KanunSample(KanunHz[id - Kanun], ref rng);
            if (id < TramRoll) return UdSample(UdHz[id - Ud], ref rng);
            if (id == TramRoll) return Rolling(ref rng);
            if (id == TramIdle) return Idling(ref rng);
            if (id == TramBrake) return Braking(ref rng);
            if (id < Drip) return BirdCall(id - Bird, ref rng);
            if (id < Far) return WaterDrop(id - Drip, ref rng);
            if (id < Paper) return DistantKnock(id - Far, ref rng);
            if (id < Car) return PaperRustle(id - Paper, ref rng);
            return CarPass(id - Car, ref rng);
        }

        // ───────────────────────────── voices ─────────────────────────────

        /// <summary>Kanun course: three strings a few cents apart and the click of the plectrum.</summary>
        private static void KanunNote(float[] into, float at, float hz, float gain, ref Rng rng, float sustain = 2.6f)
        {
            Pluck(into, at, hz * Cents(-2.5f), gain * .42f, sustain, .78f, .16f, ref rng);
            Pluck(into, at, hz, gain * .42f, sustain * .94f, .82f, .13f, ref rng);
            Pluck(into, at + .0006f, hz * Cents(3f), gain * .36f, sustain * .9f, .74f, .19f, ref rng);
            Burst(into, at, 2500, 7000, gain * .10f, .004f, .0004f, ref rng);
        }

        /// <summary>Ud course: two darker, shorter strings and a little wood from the bowl.</summary>
        private static void UdNote(float[] into, float at, float hz, float gain, ref Rng rng, float sustain = 1.5f)
        {
            Pluck(into, at, hz * Cents(-1.5f), gain * .55f, sustain, .34f, .22f, ref rng);
            Pluck(into, at + .0012f, hz * Cents(1.5f), gain * .5f, sustain * .92f, .30f, .26f, ref rng);
            Burst(into, at, 180, 650, gain * .16f, .02f, .001f, ref rng);
        }

        /// <summary>The kanun's sustained note: the same string plucked again and again, easing off.</summary>
        private static void Tremolo(float[] into, float at, float hz, float gain, float seconds, ref Rng rng)
        {
            for (float t = 0; t < seconds; t += .085f)
                KanunNote(into, at + t, hz, gain * (.45f + .4f * (1f - t / seconds)), ref rng, 1.3f);
        }

        /// <summary>Frame drum. "Dum" is the open centre stroke, "tek" the rim.</summary>
        private static void Bendir(float[] into, float at, float gain, bool dum, ref Rng rng)
        {
            if (dum)
            {
                // The deep note is for headphones; the skin tone and slap above it are what a phone plays.
                Sweep(into, at, 150, 85, .03f, gain * .5f, .16f);
                Tone(into, at, 262, gain * .32f, .09f); Tone(into, at, 396, gain * .2f, .06f);
                Burst(into, at, 250, 1100, gain * .5f, .05f, .001f, ref rng);
            }
            else
            {
                Burst(into, at, 900, 3200, gain * .6f, .025f, .0005f, ref rng);
                Tone(into, at, 520, gain * .3f, .03f);
                Tone(into, at, 1240, gain * .15f, .02f);
            }
        }

        /// <summary>Soft sustained tone that swells and fades, for the bed under a stinger.</summary>
        private static void Pad(float[] into, float at, float hz, float gain, float attack, float seconds)
        {
            int start = Samples(at) - 1, length = Math.Min(into.Length - start, Samples(seconds));
            double a = 2 * Math.PI * hz / Rate, b = 2 * Math.PI * (hz + .7f) / Rate;
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / Rate;
                float envelope = Math.Min(1f, t / attack) * Math.Min(1f, (seconds - t) / (seconds * .5f));
                float v = (float)(Math.Sin(a * i) + Math.Sin(b * i)) * .35f + .4f * (float)Math.Sin(2 * a * i) + .3f * (float)Math.Sin(3 * b * i) + .16f * (float)Math.Sin(4 * a * i);
                into[start + i] += gain * envelope * v;
            }
        }

        /// <summary>Nasal reed note (zurna colour): harmonics pushed towards 1.6 kHz so it cuts through on a phone.</summary>
        private static void Reed(float[] into, float at, float hz, float gain, float seconds)
        {
            int start = Samples(at) - 1, length = Math.Min(into.Length - start, Samples(seconds));
            for (int k = 1; k <= 9 && hz * k < 8000; k++)
            {
                float distance = (hz * k - 1600f) / 700f;
                float weight = (1f / k) * (1f + 2.2f * (float)Math.Exp(-distance * distance));
                double step = 2 * Math.PI * hz * k / Rate;
                for (int i = 0; i < length; i++)
                {
                    float t = (float)i / Rate;
                    float envelope = Math.Min(1f, t / .01f) * Math.Min(1f, (seconds - t) / .05f);
                    into[start + i] += gain * weight * envelope * (float)Math.Sin(step * i);
                }
            }
        }

        /// <summary>Noise pushed through a moving resonance: the air of something sliding open or shut.</summary>
        private static void Whoosh(float[] into, float at, float seconds, float fromHz, float toHz, float gain, ref Rng rng)
        {
            int start = Samples(at) - 1, length = Math.Min(into.Length - start, Samples(seconds));
            var filter = Biquad.BandPass(fromHz, 1.6f);
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / length;
                if ((i & 31) == 0) filter.Retune(fromHz * (float)Math.Pow(toHz / fromHz, t), 1.6f, 2);
                float bump = (float)Math.Sin(Math.PI * Math.Pow(t, .7));
                into[start + i] += gain * bump * bump * filter.Step(rng.Signed()) * 3f;
            }
        }

        private static float[] Finish(float[] data, float peakDb, float tail = .05f)
        {
            Fade(data, .0006f, tail);
            Peak(data, peakDb);
            return data;
        }

        /// <summary>Stingers share one room and one ceiling so they sound like one ensemble.</summary>
        private static float[] FinishStinger(float[] data, float roomSeconds, float wet)
        {
            Thin(data, 70);
            Squash(data, 1.6f);
            Room(data, roomSeconds, wet, 4200);
            return Finish(data, -3f, .3f);
        }

        // ───────────────────────────── cues ─────────────────────────────

        private static float[] RenderCue(Cue cue, ref Rng rng)
        {
            switch (cue)
            {
                case Cue.Tap:
                {
                    // Fingernail on walnut: three short modes and a breath of contact noise.
                    var d = new float[Samples(.09f)];
                    Tone(d, 0, 1180, .6f, .012f, .0005f); Tone(d, 0, 1900, .4f, .009f, .0005f); Tone(d, 0, 2950, .2f, .006f, .0005f);
                    Burst(d, 0, 2000, 6000, .22f, .003f, .0003f, ref rng);
                    return Finish(d, -8f, .01f);
                }
                case Cue.Confirm:
                {
                    // Two small brass bells a fifth apart, rising: D then A.
                    var d = new float[Samples(.6f)];
                    Chime(d, 0, 587.33f, .8f); Chime(d, .085f, 880f, 1f);
                    return Finish(d, -6f);
                }
                case Cue.Deny:
                {
                    // Two dull wooden knocks falling a major third: refusal without a buzzer.
                    var d = new float[Samples(.38f)];
                    Knock(d, 0, 392f, 1f, ref rng); Knock(d, .12f, 311f, .9f, ref rng);
                    return Finish(d, -6f);
                }
                case Cue.Open:
                {
                    // A drawer of papers sliding out, ending on a light brass catch.
                    var d = new float[Samples(.36f)];
                    Whoosh(d, 0, .28f, 900, 3200, .5f, ref rng);
                    Tone(d, .24f, 1400, .22f, .02f); Tone(d, .24f, 2100, .1f, .014f);
                    return Finish(d, -10f);
                }
                case Cue.Close:
                {
                    // The same drawer going home, ending on a soft wooden stop.
                    var d = new float[Samples(.34f)];
                    Whoosh(d, 0, .24f, 3000, 800, .5f, ref rng);
                    Tone(d, .2f, 700, .3f, .03f); Sweep(d, .2f, 300, 180, .012f, .3f, .03f);
                    return Finish(d, -11f);
                }
                case Cue.Page:
                {
                    // A heavy notebook page: the lift, then the flick as it lands.
                    int n = Samples(.4f);
                    var d = Band(n, 900, 5000, ref rng);
                    var crinkle = Wander(n, 70, ref rng);
                    for (int i = 0; i < n; i++)
                    {
                        float t = (float)i / Rate;
                        float lift = Bump(t, 0f, .14f) * .55f, flick = Bump(t, .15f, .36f);
                        d[i] *= (lift + flick * flick) * (.35f + .65f * crinkle[i] * crinkle[i]);
                    }
                    Burst(d, .3f, 300, 1200, .12f, .02f, .002f, ref rng);
                    return Finish(d, -10f);
                }
                case Cue.Pickup:
                {
                    // Two bright kanun strings, fifth to octave: something worth keeping.
                    var d = new float[Samples(.9f)];
                    KanunNote(d, 0, Pitch(Rast, 4), .8f, ref rng, 1.1f);
                    KanunNote(d, .075f, Pitch(Rast, 7), 1f, ref rng, 1.3f);
                    Squash(d, 1.6f);
                    Room(d, .7f, .14f, 5000);
                    return Finish(d, -5f, .2f);
                }
                case Cue.Solve:
                {
                    // Rast answer: segah, çargah, neva, then the octave held in tremolo over an ud tonic.
                    var d = new float[Samples(2.6f)];
                    KanunNote(d, 0, Pitch(Rast, 2), .7f, ref rng); KanunNote(d, .1f, Pitch(Rast, 3), .75f, ref rng);
                    KanunNote(d, .2f, Pitch(Rast, 4), .9f, ref rng);
                    UdNote(d, .44f, Tonic * .5f, .9f, ref rng, 1.8f);
                    Tremolo(d, .44f, Pitch(Rast, 7), 1f, .6f, ref rng);
                    return FinishStinger(d, 1.4f, .22f);
                }
                case Cue.Fail:
                {
                    // Hicaz descent on the ud, slowing through the wide second to a low tonic and a dull drum.
                    var d = new float[Samples(2.2f)];
                    UdNote(d, 0, Pitch(Hicaz, 4), .9f, ref rng); UdNote(d, .16f, Pitch(Hicaz, 3), .8f, ref rng);
                    UdNote(d, .33f, Pitch(Hicaz, 2), .82f, ref rng); UdNote(d, .54f, Pitch(Hicaz, 1), .9f, ref rng);
                    UdNote(d, .9f, Tonic, 1f, ref rng, 1.2f); UdNote(d, .9f, Tonic * .5f, .8f, ref rng, 1.2f);
                    Bendir(d, .9f, .6f, true, ref rng);
                    return FinishStinger(d, 1.2f, .2f);
                }
                case Cue.Chapter:
                {
                    // A drum opens the page; a slow rast line climbs from the tonic to the octave over a swelling drone.
                    var d = new float[Samples(4.8f)];
                    Bendir(d, 0, .9f, true, ref rng);
                    Pad(d, 0, Tonic * .5f, .16f, .9f, 4.4f); Pad(d, 0, Tonic * .75f, .1f, 1.1f, 4.4f); Pad(d, 0, Tonic, .1f, 1.2f, 4.4f);
                    KanunNote(d, .25f, Pitch(Rast, 0), .8f, ref rng); KanunNote(d, .78f, Pitch(Rast, 4), .85f, ref rng);
                    KanunNote(d, 1.3f, Pitch(Rast, 3), .7f, ref rng); KanunNote(d, 1.6f, Pitch(Rast, 2), .7f, ref rng);
                    KanunNote(d, 1.9f, Pitch(Rast, 3), .75f, ref rng); KanunNote(d, 2.3f, Pitch(Rast, 4), .9f, ref rng);
                    UdNote(d, 2.95f, Tonic * .5f, .8f, ref rng, 1.8f);
                    Tremolo(d, 2.95f, Pitch(Rast, 7), 1f, .75f, ref rng);
                    return FinishStinger(d, 2.2f, .28f);
                }
                case Cue.Warning:
                {
                    // Two reed calls a hicaz semitone apart, falling onto the tonic.
                    var d = new float[Samples(.56f)];
                    Reed(d, 0, 622.25f, .8f, .15f); Reed(d, .2f, 587.33f, 1f, .24f);
                    Room(d, .5f, .12f, 4000);
                    return Finish(d, -5f, .08f);
                }
                case Cue.WaveStart:
                {
                    // Drum call, then the hicaz scale climbing to the fifth: the wall is being tested.
                    var d = new float[Samples(2.5f)];
                    Bendir(d, 0, 1f, true, ref rng); Bendir(d, .22f, .7f, false, ref rng); Bendir(d, .33f, .7f, false, ref rng);
                    Bendir(d, .5f, 1f, true, ref rng); Bendir(d, .96f, .9f, true, ref rng);
                    for (int k = 0; k < 4; k++) UdNote(d, .5f + .14f * k, Pitch(Hicaz, k), .75f + .05f * k, ref rng);
                    UdNote(d, 1.08f, Pitch(Hicaz, 4), 1f, ref rng, 1.6f); KanunNote(d, 1.08f, Pitch(Hicaz, 4), .9f, ref rng);
                    KanunNote(d, 1.3f, Pitch(Hicaz, 5), .6f, ref rng); KanunNote(d, 1.48f, Pitch(Hicaz, 4), .7f, ref rng);
                    return FinishStinger(d, 1.3f, .2f);
                }
                case Cue.WaveWon:
                {
                    // Rast arpeggio up to the octave, a turn above it, and a held tremolo with drum accents.
                    var d = new float[Samples(3.4f)];
                    Bendir(d, 0, 1f, true, ref rng); Bendir(d, .15f, .7f, false, ref rng); Bendir(d, .3f, 1f, true, ref rng);
                    KanunNote(d, 0, Pitch(Rast, 0), .8f, ref rng); KanunNote(d, .1f, Pitch(Rast, 2), .8f, ref rng);
                    KanunNote(d, .2f, Pitch(Rast, 4), .9f, ref rng); KanunNote(d, .32f, Pitch(Rast, 7), 1f, ref rng);
                    UdNote(d, .32f, Tonic * .5f, .9f, ref rng, 1.6f);
                    KanunNote(d, .72f, Pitch(Rast, 6), .7f, ref rng); KanunNote(d, .87f, Pitch(Rast, 7), .8f, ref rng);
                    KanunNote(d, 1.16f, Pitch(Rast, 9), .9f, ref rng);
                    Bendir(d, 1.46f, 1f, true, ref rng); UdNote(d, 1.46f, Tonic * .5f, 1f, ref rng, 1.8f);
                    KanunNote(d, 1.46f, Pitch(Rast, 4), .7f, ref rng);
                    Tremolo(d, 1.46f, Pitch(Rast, 7), 1f, .8f, ref rng);
                    return FinishStinger(d, 1.8f, .25f);
                }
                case Cue.Doors:
                {
                    // Air release, two leaves rolling on their track, and the stop at full travel.
                    int n = Samples(1.7f);
                    var d = new float[n];
                    Burst(d, 0, 1800, 6500, .5f, .09f, .01f, ref rng);
                    var roll = Band(n, 300, 1100, ref rng);
                    for (int i = 0; i < n; i++)
                    {
                        float t = (float)i / Rate;
                        float travel = Math.Min(1f, Math.Max(0f, (t - .12f) / .16f)) * Math.Min(1f, Math.Max(0f, (1.26f - t) / .1f));
                        d[i] += roll[i] * travel * .3f * (1f + .25f * (float)Math.Sin(2 * Math.PI * 14 * t));
                        d[i] += travel * .05f * (float)Math.Sin(2 * Math.PI * (420 + 70 * t) * t);
                    }
                    Sweep(d, 1.22f, 200, 120, .015f, .7f, .05f); Tone(d, 1.22f, 430, .3f, .07f); Tone(d, 1.22f, 930, .2f, .05f);
                    Burst(d, 1.22f, 500, 2500, .4f, .015f, .0005f, ref rng);
                    return Finish(d, -6f, .1f);
                }
                case Cue.Bell:
                {
                    // Tram gong: two strikes on one bronze bell.
                    var d = new float[Samples(2.2f)];
                    Gong(d, 0, .9f, ref rng); Gong(d, .38f, 1f, ref rng);
                    Thin(d, 200);
                    return Finish(d, -4f, .3f);
                }
                default:
                {
                    // Arrive: a kanun strum up the rast chord, then a calm walk home to the tonic.
                    var d = new float[Samples(3.2f)];
                    Pad(d, 0, Tonic * .5f, .12f, .5f, 2.8f); Pad(d, 0, Tonic * .75f, .07f, .6f, 2.8f);
                    KanunNote(d, 0, Pitch(Rast, 0), .7f, ref rng); KanunNote(d, .07f, Pitch(Rast, 2), .75f, ref rng);
                    KanunNote(d, .14f, Pitch(Rast, 4), .8f, ref rng); KanunNote(d, .21f, Pitch(Rast, 7), 1f, ref rng);
                    KanunNote(d, .72f, Pitch(Rast, 5), .7f, ref rng); KanunNote(d, 1.02f, Pitch(Rast, 4), .8f, ref rng);
                    KanunNote(d, 1.4f, Pitch(Rast, 2), .7f, ref rng);
                    KanunNote(d, 1.8f, Pitch(Rast, 0), .95f, ref rng); UdNote(d, 1.8f, Tonic * .5f, .9f, ref rng, 1.4f);
                    return FinishStinger(d, 1.6f, .24f);
                }
            }
        }

        private static float Bump(float t, float from, float to)
        {
            if (t <= from || t >= to) return 0f;
            return (float)Math.Sin(Math.PI * (t - from) / (to - from));
        }

        private static void Chime(float[] into, float at, float hz, float gain)
        {
            Tone(into, at, hz, gain * .6f, .16f, .001f); Tone(into, at, hz * 2f, gain * .3f, .11f, .001f);
            Tone(into, at, hz * 3.01f, gain * .15f, .07f, .001f); Tone(into, at, hz * 4.2f, gain * .06f, .05f, .001f);
        }

        private static void Knock(float[] into, float at, float hz, float gain, ref Rng rng)
        {
            Sweep(into, at, hz * 1.3f, hz, .01f, gain * .7f, .035f, .001f);
            Tone(into, at, hz * 2.3f, gain * .5f, .022f, .001f);
            Burst(into, at, 500, 2200, gain * .4f, .012f, .0005f, ref rng);
        }

        private static void Gong(float[] into, float at, float gain, ref Rng rng)
        {
            float[] ratio = { 1f, 2f, 2.76f, 3.6f, 5.4f }, level = { 1f, .6f, .45f, .3f, .2f }, ring = { .9f, .6f, .4f, .3f, .18f };
            for (int k = 0; k < ratio.Length; k++) Tone(into, at, 880f * ratio[k], gain * level[k] * .4f, ring[k] * .45f, .001f);
            Burst(into, at, 1500, 5000, gain * .25f, .004f, .0004f, ref rng);
        }

        // ───────────────────────────── footsteps ─────────────────────────────

        // Per surface: heel thump (from Hz, to Hz, decay, level), sole scuff (low Hz, high Hz, decay, level),
        // contact click (Hz, decay, level). Order: stone, carpet, wood, tram floor, pavement.
        private static readonly float[][] StepTable =
        {
            new[] { 140f, 90f, .025f, .50f,   900f, 4500f, .018f, .70f,  2800f, .004f, .35f },
            new[] {  95f, 70f, .030f, .28f,   350f, 2200f, .030f, .90f,     0f, 0f,    0f   },
            new[] { 110f, 75f, .045f, .40f,   600f, 2800f, .020f, .85f,  1900f, .004f, .30f },
            new[] { 160f, 110f, .020f, .40f, 2000f, 6000f, .010f, .40f,  3200f, .003f, .30f },
            new[] { 130f, 85f, .022f, .45f,   700f, 3800f, .022f, .75f,  2400f, .004f, .25f }
        };

        // Resonances that tell hollow boards and a steel deck apart: Hz, level, decay.
        private static readonly float[] WoodModes = { 310f, .30f, .030f, 540f, .22f, .030f, 820f, .18f, .022f };
        private static readonly float[] DeckModes = { 420f, .30f, .090f, 930f, .20f, .060f, 1650f, .12f, .040f };

        private static float[] Step(int surface, int variant, ref Rng rng)
        {
            var p = StepTable[surface];
            var d = new float[Samples(.3f)];
            // Each variant shifts every parameter a little, so no two footfalls are the same sample.
            float size = rng.Vary(.12f), hard = rng.Vary(.12f), toeAt = rng.Range(.028f, .045f);
            for (int part = 0; part < 2; part++)
            {
                float at = part == 0 ? 0f : toeAt, weight = part == 0 ? 1f : .55f * rng.Vary(.2f);
                Sweep(d, at, p[0] * size, p[1] * size, .012f, p[3] * weight * (part == 0 ? 1f : .5f), p[2] * rng.Vary(.12f), .001f);
                Burst(d, at, p[4] * hard, p[5] * hard, p[7] * weight, p[6] * rng.Vary(.15f), .0015f, ref rng);
                if (p[8] > 0) Tone(d, at, p[8] * hard, p[10] * weight, p[9], .0003f);
                var modes = surface == 2 ? WoodModes : surface == 3 ? DeckModes : null;
                if (modes != null)
                    for (int m = 0; m < modes.Length; m += 3)
                        Tone(d, at, modes[m] * size, modes[m + 1] * weight, modes[m + 2], .001f);
            }
            if (surface == 4)
            {
                // Grit under the sole: a few grains rolling just after the heel lands.
                for (int grain = 0; grain < 5; grain++)
                    Burst(d, rng.Range(.01f, .09f), 2500, 7000, rng.Range(.08f, .2f), .006f, .0004f, ref rng);
            }
            return Finish(d, -6f, .03f);
        }

        // ───────────────────────────── room tones ─────────────────────────────

        private const float LoopOverlap = 1.5f;

        /// <summary>Sums noise layers into one buffer; each layer may breathe with its own slow wander.</summary>
        private static void Layer(float[] into, float lowHz, float highHz, float gain, float breatheHz, float depth, ref Rng rng)
        {
            var noise = Band(into.Length, lowHz, highHz, ref rng);
            if (breatheHz <= 0)
            {
                for (int i = 0; i < into.Length; i++) into[i] += noise[i] * gain;
                return;
            }
            var wander = Wander(into.Length, breatheHz, ref rng);
            for (int i = 0; i < into.Length; i++) into[i] += noise[i] * gain * (1f - depth + depth * wander[i]);
        }

        private static float[] Bed(int id, ref Rng rng)
        {
            bool outside = id == BedStation || id == BedCourtyard;
            int loop = Samples(outside ? 12f : 8f), full = loop + Samples(LoopOverlap);
            var t = new float[full];
            float[] d;
            switch (id)
            {
                case BedStation:
                {
                    // A city heard from a platform: a low wash of traffic that swells and thins, and light wind.
                    Layer(t, 250, 900, .7f, .15f, .45f, ref rng);
                    Layer(t, 900, 2600, .2f, .3f, .6f, ref rng);
                    d = SoundForge.Loop(t, loop);
                    var wind = SoundForge.Loop(Band(full, 350, 1600, ref rng), loop);
                    for (int i = 0; i < loop; i++) d[i] += wind[i] * (.08f + .32f * Gust((float)i / loop));
                    Level(d, -24f, -6f);
                    return d;
                }
                case BedCourtyard:
                {
                    // Open stone court: wind body, the hiss that rides each gust, and leaves that answer it.
                    Layer(t, 250, 700, .14f, .2f, .4f, ref rng);
                    d = SoundForge.Loop(t, loop);
                    var body = SoundForge.Loop(Band(full, 300, 1500, ref rng), loop);
                    var air = SoundForge.Loop(Band(full, 1500, 4200, ref rng), loop);
                    var leaves = Band(full, 2600, 7500, ref rng);
                    var flutter = Wander(full, 7f, ref rng);
                    for (int i = 0; i < full; i++) leaves[i] *= .4f + .6f * flutter[i];
                    leaves = SoundForge.Loop(leaves, loop);
                    for (int i = 0; i < loop; i++)
                    {
                        float g = Gust((float)i / loop);
                        d[i] += body[i] * (.25f + .75f * g) * .8f + air[i] * g * g * .3f + leaves[i] * (.1f + .9f * g * (float)Math.Sqrt(g)) * .42f;
                    }
                    Level(d, -23f, -6f);
                    return d;
                }
                case BedAtrium:
                {
                    // Tall stone atrium: wide slow air and a faint ventilation chord far overhead.
                    Layer(t, 200, 700, .6f, .25f, .3f, ref rng);
                    Layer(t, 700, 2200, .3f, .4f, .35f, ref rng);
                    Layer(t, 2200, 5000, .07f, 0, 0, ref rng);
                    d = SoundForge.Loop(t, loop);
                    Hum(d, 300, .035f); Hum(d, 450, .02f, 1.1f);
                    Level(d, -25f, -8f);
                    return d;
                }
                case BedArchive:
                {
                    // Hushed archive: close, dry, almost still.
                    Layer(t, 400, 1500, .5f, .2f, .2f, ref rng);
                    Layer(t, 1500, 4500, .16f, 0, 0, ref rng);
                    d = SoundForge.Loop(t, loop);
                    Hum(d, 360, .012f);
                    Level(d, -28f, -10f);
                    return d;
                }
                case BedPassage:
                {
                    // Stone water passage: hollow air, a tunnel resonance and a thread of running water.
                    Layer(t, 180, 600, .7f, .3f, .35f, ref rng);
                    var hollow = Resonance(full, 520, 8f, ref rng);
                    var sway = Wander(full, .5f, ref rng);
                    var water = Band(full, 1200, 4200, ref rng);
                    var burble = Wander(full, 11f, ref rng);
                    for (int i = 0; i < full; i++)
                        t[i] += hollow[i] * .25f * (.4f + .6f * sway[i]) + water[i] * .2f * burble[i] * burble[i];
                    d = SoundForge.Loop(t, loop);
                    Level(d, -24f, -6f);
                    return d;
                }
                case BedGallery:
                {
                    // Carpeted gallery: soft air and the hum of lighting ballasts.
                    Layer(t, 300, 1000, .5f, .2f, .25f, ref rng);
                    Layer(t, 1000, 3000, .24f, .35f, .3f, ref rng);
                    d = SoundForge.Loop(t, loop);
                    Hum(d, 240, .03f); Hum(d, 360, .022f, .7f);
                    Level(d, -27f, -9f);
                    return d;
                }
                case BedPanorama:
                {
                    // The painted plain: a big dome of air and a wind that moans on two notes.
                    Layer(t, 250, 900, .6f, .2f, .35f, ref rng);
                    Layer(t, 2000, 5000, .08f, .5f, .5f, ref rng);
                    var low = Resonance(full, 430, 10f, ref rng);
                    var high = Resonance(full, 645, 12f, ref rng);
                    var lowSway = Wander(full, .35f, ref rng);
                    var highSway = Wander(full, .22f, ref rng);
                    for (int i = 0; i < full; i++)
                        t[i] += low[i] * .3f * lowSway[i] + high[i] * .2f * highSway[i] * highSway[i];
                    d = SoundForge.Loop(t, loop);
                    Level(d, -24f, -6f);
                    return d;
                }
                default:
                {
                    // Dark cinema: dead, padded air and a film projector ticking at 24 frames a second.
                    Layer(t, 300, 800, .5f, .2f, .2f, ref rng);
                    d = SoundForge.Loop(t, loop);
                    var click = new float[Samples(.02f)];
                    Burst(click, 0, 1200, 3200, 1f, .003f, .0003f, ref rng);
                    int frames = (int)Math.Round(24.0 * loop / Rate);
                    for (int f = 0; f < frames; f++)
                    {
                        int at = (int)((long)f * loop / frames);
                        float gain = .9f * rng.Vary(.2f);
                        for (int i = 0; i < click.Length; i++) d[(at + i) % loop] += click[i] * gain;
                    }
                    Hum(d, 288, .05f); Hum(d, 384, .03f, .4f);
                    Level(d, -27f, -8f);
                    return d;
                }
            }
        }

        private static void MixWrapped(float[] loop, float[] source, int at, float gain)
        {
            for (int i = 0; i < source.Length; i++) loop[(at + i) % loop.Length] += source[i] * gain;
        }

        // ───────────────────────────── panorama battle ─────────────────────────────

        private static float[] BattleRumble(ref Rng rng)
        {
            // The lower layer: a restless field and artillery far behind the hills.
            int loop = Samples(12f);
            var t = new float[loop + Samples(LoopOverlap)];
            Layer(t, 150, 600, .55f, .4f, .5f, ref rng);
            Layer(t, 600, 1500, .2f, .8f, .7f, ref rng);
            var d = SoundForge.Loop(t, loop);
            var boom = new float[Samples(2.6f)];
            Sweep(boom, 0, 130, 55, .05f, .9f, .35f, .004f);
            Burst(boom, 0, 200, 900, .8f, .25f, .004f, ref rng);
            Room(boom, 2.2f, .6f, 1600);
            Darken(boom, 1400);
            for (int k = 0; k < 6; k++)
                MixWrapped(d, boom, (int)((k + rng.Range(.1f, .9f)) / 6f * loop), rng.Range(.9f, 1.8f));
            Level(d, -20f, -4f);
            return d;
        }

        private static float[] BattleFire(ref Rng rng)
        {
            // The upper layer: rifle fire in ragged volleys and a frame drum driving the defenders on.
            int loop = Samples(12f);
            var d = new float[loop];
            var crack = new float[Samples(1.1f)];
            Burst(crack, 0, 900, 4200, 1f, .02f, .0005f, ref rng);
            Room(crack, 1.4f, .5f, 3000);
            Darken(crack, 3400);
            for (int volley = 0; volley < 9; volley++)
            {
                float centre = rng.Unit();
                int shots = 3 + rng.Index(5);
                for (int s = 0; s < shots; s++)
                    MixWrapped(d, crack, (int)((centre + rng.Range(0f, .05f)) * loop) % loop, rng.Range(.35f, 1.2f));
            }
            // Düyek-like pattern in eighths: dum tek . tek dum . tek .  (four bars fill the loop exactly)
            var dum = new float[Samples(.6f)]; Bendir(dum, 0, 1f, true, ref rng);
            var tek = new float[Samples(.2f)]; Bendir(tek, 0, 1f, false, ref rng);
            const string pattern = "DT.TD.T.";
            int eighth = loop / 32;
            for (int step = 0; step < 32; step++)
            {
                char stroke = pattern[step % 8];
                if (stroke == 'D') MixWrapped(d, dum, step * eighth, .9f);
                else if (stroke == 'T') MixWrapped(d, tek, step * eighth, .6f * rng.Vary(.15f));
            }
            Level(d, -19f, -3f);
            return d;
        }

        // ───────────────────────────── music ─────────────────────────────

        private static float[] DroneLoop(ref Rng rng)
        {
            // Tonic and fifth in three octaves. Each pair sits an eighth of a hertz apart, so it
            // shimmers slowly and still closes exactly on the eight-second loop.
            int loop = Samples(8f);
            var d = new float[loop];
            // Weighted towards the upper octaves: the low pair is warmth for headphones only.
            Hum(d, Tonic * .5f, .18f); Hum(d, Tonic * .5f + .125f, .14f, 1.3f);
            Hum(d, Tonic * .75f, .2f, .4f); Hum(d, Tonic * .75f + .25f, .12f, 2.2f);
            Hum(d, Tonic, .4f, .9f); Hum(d, Tonic + .25f, .34f, 2.9f);
            Hum(d, Tonic * 1.5f, .36f, 1.7f); Hum(d, Tonic * 1.5f + .125f, .28f, .2f);
            Hum(d, Tonic * 2f, .26f, 2.4f); Hum(d, Tonic * 2f + .25f, .18f, 1.1f);
            Hum(d, Tonic * 3f + .125f, .1f, .8f); Hum(d, Tonic * 4f, .04f, 2f);
            for (int i = 0; i < loop; i++) d[i] *= .82f + .18f * (float)Math.Sin(2 * Math.PI * i / loop);
            // A little bowed air on the octave keeps the drone from sounding like a test tone.
            int full = loop + Samples(LoopOverlap);
            var breath = SoundForge.Loop(Resonance(full, Tonic * 2f, 24f, ref rng), loop);
            var reed = SoundForge.Loop(Resonance(full, Tonic * 3f, 30f, ref rng), loop);
            for (int i = 0; i < loop; i++) d[i] += breath[i] * .14f + reed[i] * .08f;
            Level(d, -22f, -8f);
            return d;
        }

        private static float[] KanunSample(float hz, ref Rng rng)
        {
            var d = new float[Samples(3f)];
            KanunNote(d, 0, hz, 1f, ref rng);
            Squash(d, 2.4f);
            Room(d, 1.2f, .16f, 5000);
            return Finish(d, -6f, .35f);
        }

        private static float[] UdSample(float hz, ref Rng rng)
        {
            var d = new float[Samples(2.4f)];
            UdNote(d, 0, hz, 1f, ref rng, 1.8f);
            Squash(d, 2.4f);
            Room(d, .9f, .12f, 3500);
            return Finish(d, -6f, .3f);
        }

        // ───────────────────────────── tram ─────────────────────────────

        private static float[] Rolling(ref Rng rng)
        {
            // Steel wheels on rail, the traction motor's whine and two rail joints per loop.
            // Played slower as the tram brakes, so the joints space out by themselves.
            int loop = Samples(4f);
            var t = new float[loop + Samples(1f)];
            Layer(t, 180, 750, .7f, 3f, .3f, ref rng);
            Layer(t, 750, 2400, .18f, 0, 0, ref rng);
            var d = SoundForge.Loop(t, loop);
            for (int i = 0; i < loop; i++) d[i] *= 1f + .18f * (float)Math.Sin(2 * Math.PI * 36.0 * i / loop);
            Hum(d, 311, .10f); Hum(d, 466, .07f, .9f); Hum(d, 622, .05f, 2f); Hum(d, 933, .03f, .5f);
            var joint = new float[Samples(.25f)];
            Sweep(joint, 0, 190, 120, .01f, .6f, .03f); Burst(joint, 0, 600, 2600, .5f, .012f, .0005f, ref rng); Tone(joint, 0, 780, .2f, .03f);
            foreach (float at in new[] { .9f, 1.08f, 2.9f, 3.08f }) MixWrapped(d, joint, Samples(at), 2.2f);
            Level(d, -18f, -4f);
            return d;
        }

        private static float[] Idling(ref Rng rng)
        {
            // A tram waiting at the platform: compressor hum and a little air.
            int loop = Samples(3f);
            var t = new float[loop + Samples(1f)];
            Layer(t, 500, 2200, .2f, .8f, .4f, ref rng);
            var d = SoundForge.Loop(t, loop);
            Hum(d, 200, .2f); Hum(d, 300, .14f, .6f); Hum(d, 400, .1f, 1.4f); Hum(d, 600, .05f, 2.3f);
            Level(d, -24f, -8f);
            return d;
        }

        private static float[] Braking(ref Rng rng)
        {
            // Brake shoes singing as the wheels slow, under a rising hiss of air.
            int n = Samples(1.9f);
            var d = new float[n];
            var hiss = Band(n, 1500, 5500, ref rng);
            double a = 0, b = 0;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float hz = 2100f - 250f * t + 30f * (float)Math.Sin(2 * Math.PI * 7 * t);
                a += 2 * Math.PI * hz / Rate; b += 2 * Math.PI * hz * 1.34f / Rate;
                float envelope = Math.Min(1f, t / .25f) * Math.Min(1f, (1.9f - t) / .5f);
                d[i] = envelope * (.25f * (float)Math.Sin(a) + .12f * (float)Math.Sin(b) + .32f * hiss[i] * t / 1.9f);
            }
            return Finish(d, -9f, .1f);
        }

        // ───────────────────────────── ambience spots ─────────────────────────────

        private static float[] BirdCall(int kind, ref Rng rng)
        {
            var d = new float[Samples(1.4f)];
            switch (kind)
            {
                case 0: // three falling notes
                    for (int k = 0; k < 3; k++) Sweep(d, .11f * k, 4200 - 150 * k, 3000 - 100 * k, .03f, .8f, .03f, .008f);
                    break;
                case 1: // quick two-pitch trill
                    for (int k = 0; k < 7; k++) Sweep(d, .055f * k, k % 2 == 0 ? 3600 : 4300, k % 2 == 0 ? 3500 : 4150, .02f, .7f, .014f, .005f);
                    break;
                case 2: // "tee-oo"
                    Sweep(d, 0, 3950, 3850, .02f, .8f, .025f, .006f); Sweep(d, .13f, 3150, 2700, .06f, .9f, .06f, .01f);
                    break;
                default: // four rising chips
                    for (int k = 0; k < 4; k++) Sweep(d, .09f * k, 2800 + 120 * k, 3800 + 120 * k, .015f, .75f, .018f, .004f);
                    break;
            }
            Room(d, .6f, .18f, 5000);
            return Finish(d, -10f, .2f);
        }

        private static float[] WaterDrop(int kind, ref Rng rng)
        {
            // A drop into still water under a stone vault: the rising "bloop" and its echo.
            var d = new float[Samples(2.2f)];
            float pitch = kind == 0 ? .85f : kind == 1 ? 1f : 1.22f;
            Sweep(d, 0, 900 * pitch, 1900 * pitch, .02f, .9f, .028f, .002f);
            Sweep(d, .07f, 1300 * pitch, 2300 * pitch, .015f, .35f, .02f, .002f);
            Burst(d, 0, 1500, 5000, .12f, .004f, .0004f, ref rng);
            Room(d, 1.8f, .55f, 3500);
            return Finish(d, -11f, .3f);
        }

        private static float[] DistantKnock(int kind, ref Rng rng)
        {
            // Something far across a big hall: a door settling, two footfalls, a display case closing.
            var d = new float[Samples(3f)];
            if (kind == 0) { Sweep(d, 0, 180, 110, .02f, .9f, .06f); Burst(d, 0, 250, 900, .6f, .04f, .002f, ref rng); }
            else if (kind == 1)
            {
                for (int k = 0; k < 2; k++) { Burst(d, .52f * k, 500, 2200, .6f, .02f, .001f, ref rng); Sweep(d, .52f * k, 150, 95, .015f, .5f, .03f); }
            }
            else { Tone(d, 0, 640, .5f, .03f); Tone(d, 0, 1180, .3f, .02f); Burst(d, 0, 700, 2600, .5f, .012f, .0005f, ref rng); }
            Room(d, 2.6f, .9f, 2200);
            Darken(d, 2000);
            Thin(d, 200);
            return Finish(d, -12f, .4f);
        }

        private static float[] PaperRustle(int kind, ref Rng rng)
        {
            // Someone turning over documents a few tables away.
            int n = Samples(kind == 0 ? .7f : 1f);
            var d = Band(n, 1100, 5200, ref rng);
            var crinkle = Wander(n, kind == 0 ? 45f : 30f, ref rng);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / n;
                d[i] *= (float)Math.Sin(Math.PI * t) * crinkle[i] * crinkle[i] * crinkle[i];
            }
            Room(d, .5f, .2f, 4000);
            return Finish(d, -13f, .1f);
        }

        private static float[] CarPass(int kind, ref Rng rng)
        {
            // A car on the boulevard behind the station wall: engine body, then tyres.
            float seconds = kind == 0 ? 4f : 5.5f;
            int n = Samples(seconds);
            var d = new float[n];
            var engine = Band(n, 200, 1100, ref rng);
            var tyres = Band(n, 1200, 3500, ref rng);
            for (int i = 0; i < n; i++)
            {
                float swell = (float)Math.Sin(Math.PI * i / n);
                d[i] = engine[i] * swell * swell + tyres[i] * .28f * swell * swell * swell * swell;
            }
            return Finish(d, -12f, .2f);
        }
    }
}
