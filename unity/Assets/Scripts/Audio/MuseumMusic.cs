using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The score. SOUND 25 Nov 2026: a recorded piece for soft strings, played as one endless loop
    /// (Resources/Music/Museum, made seamless by Tools/Music/make_loop.py), louder on the title screen,
    /// quieter out of doors and in the cinema. Selected ambient score mixed to remain subtle during gallery exploration.
    /// game: the score before it improvised a phrase of plucked kanun notes every ten to twenty seconds over a
    /// synthesised drone, and that plucking ("tın tın tın") is what he asked to be rid of.
    ///
    /// That older score is kept below and plays only if the recorded piece is missing from a build: a quiet
    /// tonic-and-fifth drone and, every so often, a short phrase improvised on a plucked kanun (sometimes
    /// answered by an ud) in the makam that suits the hall. Driven by the sound rig once a frame.
    /// </summary>
    internal sealed class MuseumMusic
    {
        private enum Mood { Title, Indoor, Outdoor, Finale, Cinema }

        private struct Note { public float at, cents, volume; public bool ud; }

        // Phrase rhythm is drawn from these note lengths (seconds at an unhurried pace).
        private static readonly float[] Cells = { .32f, .48f, .48f, .64f, .96f };
        private static readonly int[] Rests = { 0, 4, 7 };

        private readonly AudioSource drone;
        private readonly AudioSource[] voices;
        private readonly AudioClip[] kanun = new AudioClip[SoundRecipes.KanunBases];
        private readonly AudioClip[] ud = new AudioClip[SoundRecipes.UdBases];
        private readonly Note[] phrase = new Note[24];
        private int notes, head, nextVoice, lastFinal = -1;
        private float clock, nextPhrase = 3f, droneLevel, battle, pressure;
        private bool stringsReady;
        private Mood mood = Mood.Title;
        private float[] makam = SoundRecipes.Rast;
        private Rng rng = new(Environment.TickCount);

        /// <summary>The recorded piece, as a clip under Resources.</summary>
        public const string ScorePath = "Music/Museum";
        private readonly AudioClip score;
        private float scoreLevel;

        public MuseumMusic(AudioSource drone, AudioSource[] voices)
        {
            this.drone = drone; this.voices = voices;
            try { score = Resources.Load<AudioClip>(ScorePath); }
            catch (Exception problem) { Debug.LogException(problem); }
            // With the recorded piece nothing of the old score is rendered at all.
            if (score) return;
            SoundBank.Request(SoundRecipes.Drone);
            for (int i = 0; i < kanun.Length; i++) SoundBank.Request(SoundRecipes.Kanun + i);
            for (int i = 0; i < ud.Length; i++) SoundBank.Request(SoundRecipes.Ud + i);
        }

        /// <summary>Chooses mood and makam for a hall (0 station … 8 cinema); a negative number is the title screen.</summary>
        public void EnterRoom(int room)
        {
            var before = mood;
            mood = room < 0 ? Mood.Title : room <= 1 ? Mood.Outdoor : room == 7 ? Mood.Finale : room == 8 ? Mood.Cinema : Mood.Indoor;
            // Rast for open, settled halls; uşşak for the archive and the stone passage; hicaz for the siege panorama.
            makam = mood == Mood.Finale ? SoundRecipes.Hicaz : room == 3 || room == 4 ? SoundRecipes.Ussak : SoundRecipes.Rast;
            if (mood == before) return;
            // A new hall is greeted fairly soon, but never mid-phrase in the old makam.
            notes = head = 0;
            nextPhrase = clock + rng.Range(2.5f, 5f);
        }

        /// <summary>How much of the battle is sounding (0 … 1) and how hard the wall is pressed (0 … 1).</summary>
        public void SetBattle(float weight, float intensity) { battle = weight; pressure = intensity; }

        /// <summary>The audio output was reset and the clips are gone: fetch them again and start a fresh phrase.</summary>
        public void Forget()
        {
            drone.Stop(); drone.clip = null;
            scoreLevel = 0f;
            stringsReady = false;
            notes = head = 0;
            nextPhrase = Mathf.Max(nextPhrase, clock + 2f);
        }

        /// <param name="gain">Mix level from the rig: menu and stinger ducking already applied.</param>
        /// <param name="hush">True while a stinger rings: the improviser waits its turn.</param>
        public void Tick(float seconds, float gain, bool hush)
        {
            clock += seconds;

            if (score)
            {
                // The recorded piece: one loop for every hall, so walking from hall to hall never restarts it.
                // It swells in from silence, and only its level follows the place.
                if (!drone.isPlaying)
                {
                    if (drone.clip != score) { drone.clip = score; drone.loop = true; scoreLevel = 0f; }
                    drone.Play();
                }
                float wanted = mood switch
                {
                    Mood.Title => .62f, Mood.Indoor => .42f, Mood.Outdoor => .22f, Mood.Cinema => .16f,
                    _ => .40f + .08f * battle
                };
                scoreLevel = Mathf.MoveTowards(scoreLevel, wanted, seconds * .15f);
                drone.volume = scoreLevel * gain;
                return;
            }

            if (!drone.isPlaying)
            {
                var clip = SoundBank.Get(SoundRecipes.Drone);
                // Whenever the drone arrives it swells in from silence rather than starting at its full level.
                if (clip) { drone.clip = clip; droneLevel = 0f; drone.Play(); }
            }
            float target = mood switch
            {
                Mood.Title => .4f, Mood.Indoor => .26f, Mood.Outdoor => .09f, Mood.Cinema => .13f,
                _ => .31f + .13f * battle
            };
            droneLevel = Mathf.MoveTowards(droneLevel, target, seconds * .12f);
            drone.volume = droneLevel * gain;

            if (!stringsReady && !(stringsReady = LoadStrings())) return;
            if (hush)
            {
                notes = head = 0;
                nextPhrase = Mathf.Max(nextPhrase, clock + 2f);
                return;
            }
            if (head >= notes && clock >= nextPhrase) Compose();
            while (head < notes && phrase[head].at <= clock) Sound(phrase[head++], gain);
        }

        private bool LoadStrings()
        {
            bool all = true;
            for (int i = 0; i < kanun.Length; i++) { kanun[i] = SoundBank.Get(SoundRecipes.Kanun + i); if (!kanun[i]) all = false; }
            for (int i = 0; i < ud.Length; i++) { ud[i] = SoundBank.Get(SoundRecipes.Ud + i); if (!ud[i]) all = false; }
            return all;
        }

        private void Compose()
        {
            float heat = mood == Mood.Finale ? battle * pressure : 0f;
            int count = mood == Mood.Outdoor || mood == Mood.Cinema ? 3 + rng.Index(2) : 4 + rng.Index(4) + (heat > .5f ? 2 : 0);
            float pace = Mathf.Lerp(mood == Mood.Finale ? 1.1f : 1.25f, .6f, heat);
            float loud = (mood == Mood.Cinema ? .6f : mood == Mood.Outdoor ? .8f : mood == Mood.Title ? 1.2f : 1f) * (1f + .35f * heat);
            // Now and then the darker ud takes the whole phrase, most often under the siege.
            bool dark = rng.Unit() < (mood == Mood.Finale ? .3f : makam == SoundRecipes.Ussak ? .2f : .08f);

            int degree = rng.Unit() < .5f ? 4 : rng.Unit() < .5f ? 7 : rng.Unit() < .5f ? 2 : 5;
            float at = clock + .05f;
            notes = head = 0;
            for (int i = 0; i < count; i++)
            {
                bool last = i == count - 1;
                if (last) degree = Cadence(degree);
                else if (i > 0)
                {
                    // Mostly stepwise, leaning downwards the way a taksim settles; a third now and then.
                    float roll = rng.Unit();
                    degree += roll < .38f ? -1 : roll < .70f ? 1 : roll < .80f ? 0 : roll < .90f ? -2 : 2;
                    degree = Mathf.Clamp(degree, -1, 9);
                }
                float volume = rng.Range(.5f, .7f) * loud * (last ? 1.12f : 1f);
                if (i > 0 && rng.Unit() < .2f)
                    Add(at - .07f, SoundRecipes.DegreeCents(makam, degree - 1), volume * .55f, dark);
                Add(at, SoundRecipes.DegreeCents(makam, degree), volume, dark);
                // The last note is often grounded by an ud an octave below.
                if (last && !dark && rng.Unit() < .35f) Add(at + .02f, SoundRecipes.DegreeCents(makam, degree) - 1200f, volume * .8f, true);
                at += Cells[rng.Index(Cells.Length)] * pace * (last ? 2f : 1f);
            }
            lastFinal = degree;
            nextPhrase = at + mood switch
            {
                Mood.Title => rng.Range(6f, 12f),
                Mood.Indoor => rng.Range(10f, 20f),
                Mood.Outdoor => rng.Range(22f, 40f),
                Mood.Cinema => rng.Range(18f, 30f),
                _ => Mathf.Lerp(rng.Range(7f, 12f), rng.Range(2.5f, 4.5f), heat)
            };
        }

        /// <summary>The resting tone nearest to where the line is, avoiding the same ending twice running.</summary>
        private int Cadence(int degree)
        {
            int best = Rests[0];
            for (int i = 1; i < Rests.Length; i++)
            {
                int here = Mathf.Abs(Rests[i] - degree), there = Mathf.Abs(best - degree);
                if (here < there || here == there && best == lastFinal) best = Rests[i];
            }
            if (best != lastFinal) return best;
            for (int i = 0; i < Rests.Length; i++)
                if (Rests[i] != best && Mathf.Abs(Rests[i] - degree) <= 4) return Rests[i];
            return best;
        }

        private void Add(float at, float cents, float volume, bool onUd)
        {
            if (notes == phrase.Length) return;
            // Grace notes are added just ahead of their main note; keep the list in time order.
            int slot = notes++;
            while (slot > 0 && phrase[slot - 1].at > at) { phrase[slot] = phrase[slot - 1]; slot--; }
            phrase[slot] = new Note { at = at, cents = cents, volume = volume, ud = onUd };
        }

        /// <summary>Plays one note from the nearest sampled string below it, retuned to the exact makam pitch.</summary>
        private void Sound(Note note, float level)
        {
            if (level <= .001f) return;
            AudioClip clip; float baseCents;
            if (note.ud)
            {
                float cents = note.cents > -200f ? note.cents - 1200f : note.cents;
                bool upper = cents >= -498f;
                clip = ud[upper ? 1 : 0]; baseCents = upper ? -498f : -1200f;
                note.cents = cents;
            }
            else
            {
                int index = note.cents >= 1200f ? 2 : note.cents >= 702f ? 1 : 0;
                clip = kanun[index]; baseCents = index == 2 ? 1200f : index == 1 ? 702f : 0f;
            }
            if (!clip) return;
            var voice = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            voice.clip = clip;
            voice.pitch = SoundForge.Cents(note.cents - baseCents);
            voice.volume = Mathf.Min(1f, note.volume * level);
            voice.panStereo = rng.Range(-.3f, .3f);
            voice.Play();
        }
    }
}
