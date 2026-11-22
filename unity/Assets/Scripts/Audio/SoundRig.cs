using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The mixer behind <see cref="MuseumSound"/>: one hidden object that survives scene
    /// loads and owns every non-spatial AudioSource in the game.
    ///
    /// Play levels (on top of the clip levels documented in <see cref="SoundRecipes"/>):
    ///   stingers .90 – 1.0 · tram bell and doors .85 · pickup, confirm, deny, warning .75 – .85 ·
    ///   interface ticks .75 – .80 · footsteps .70 – .96 by speed · ambience spots .2 – .9 ·
    ///   room tones .94 – 1.0 · battle layers up to .75 · drone .09 – .44 · plucked phrases .5 – .95.
    /// A centred 2D source reaches each speaker 3 dB down, so these levels put a walk through a
    /// gallery near -23 LUFS and a still room near -27 LUFS: loud enough for a phone speaker,
    /// with interface ticks under the stingers and the room tones well under both.
    /// While a panel is open the world (room tone, battle, spots, tram) drops to 40 % behind a
    /// low-pass and music to 60 %; while a stinger rings music drops to 30 % and the world to 75 %.
    /// The loudest coincidence (stinger, bell, running feet, open-air tone) peaks near -3 dBFS,
    /// so no limiter is needed.
    /// </summary>
    internal sealed class SoundRig : MonoBehaviour
    {
        private static SoundRig instance;
        private static bool closing;

        /// <summary>Wind strength 0 … 1 of the outdoor room tone as it is heard right now, or -1 indoors.</summary>
        public static float Gust { get; private set; } = -1f;

        /// <summary>Menu and stinger ducking of the world, 0 … 1, for voices that live in a scene (the tram).</summary>
        public static float WorldGain { get; private set; } = 1f;

        public static SoundRig Instance
        {
            get
            {
                if (instance) return instance;
                if (closing || !Application.isPlaying) return null;
                var host = new GameObject("Museum sound") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(host);
                return host.AddComponent<SoundRig>();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { instance = null; closing = false; Gust = -1f; WorldGain = 1f; }

        /// <summary>Builds the rig as soon as the first scene is up, so the first tap already has its sound.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot() { _ = Instance; }

        // Play level per Cue, in enum order.
        // UI feedback cues tuned for warm, non-fatiguing acoustic resonance: the cues made of plucked kanun strings and
        // small bells (Confirm, Pickup, Solve, Fail, Chapter, WaveStart, WaveWon, Arrive) play about 4 dB lower than
        // before, under the recorded score instead of over it. Before: .75, .85, .95, .9, 1, 1, 1, .95.
        //                                                  Tap  Confirm Deny  Open Close Page Pickup Solve Fail Chapter Warning WaveStart WaveWon Doors Bell Arrive
        private static readonly float[] CueLevel = { .8f, .5f,   .75f, .8f, .75f, .8f, .55f,  .6f,  .6f, .62f,   .75f,   .62f,     .62f,   .85f, .85f, .6f };
        // Hall (0 station … 8 cinema) to room tone.
        private static readonly int[] RoomBed =
        {
            SoundRecipes.BedStation, SoundRecipes.BedCourtyard, SoundRecipes.BedAtrium, SoundRecipes.BedArchive, SoundRecipes.BedPassage,
            SoundRecipes.BedGallery, SoundRecipes.BedGallery, SoundRecipes.BedPanorama, SoundRecipes.BedCinema
        };
        // Per room tone, in clip order: play level, then two sets of occasional sounds
        // (first clip, clip count, shortest gap, longest gap, level). A count of 0 means none.
        private static readonly float[] BedLevel = { .94f, 1f, 1f, .94f, 1f, .94f, 1f, .94f };
        private static readonly int[] SpotClip =
        {
            SoundRecipes.Car, SoundRecipes.Bird, SoundRecipes.Bird, 0, SoundRecipes.Far, 0, SoundRecipes.Paper, SoundRecipes.Far,
            SoundRecipes.Drip, 0, SoundRecipes.Far, 0, SoundRecipes.Far, 0, 0, 0
        };
        private static readonly int[] SpotCount =
        {
            SoundRecipes.Cars, SoundRecipes.Birds, SoundRecipes.Birds, 0, SoundRecipes.Fars, 0, SoundRecipes.Papers, SoundRecipes.Fars,
            SoundRecipes.Drips, 0, SoundRecipes.Fars, 0, SoundRecipes.Fars, 0, 0, 0
        };
        private static readonly float[] SpotGapMin = { 10, 9, 4, 0, 7, 0, 8, 14, 1.5f, 0, 10, 0, 12, 0, 0, 0 };
        private static readonly float[] SpotGapMax = { 24, 20, 11, 0, 16, 0, 18, 30, 6, 0, 22, 0, 26, 0, 0, 0 };
        private static readonly float[] SpotLevel = { .8f, .5f, .75f, 0, .8f, 0, .75f, .45f, .9f, 0, .6f, 0, .6f, 0, 0, 0 };
        // Footstep reverberation per hall: decay in seconds and tail level in millibels. A decay of 0 is open air.
        private static readonly float[] StepDecay = { 0, 0, 2.4f, 1.3f, 2.8f, 1.5f, 1.2f, 3f, .5f };
        private static readonly float[] StepTail = { 0, 0, -900, -1300, -600, -1200, -1400, -800, -2000 };

        private const int Shots = 6, Voices = 6, Spots = 3, LoadedBeds = 5, BedCount = 8;
        private const float CrossFade = 1.6f;

        private struct Bed { public AudioSource source; public AudioLowPassFilter filter; public int clip; public float weight; }
        private struct Waiting { public int id; public float volume, until; }

        private readonly AudioSource[] shots = new AudioSource[Shots];
        private readonly float[] shotBusyUntil = new float[Shots];
        private readonly float[] lastPlayed = new float[SoundRecipes.Steps];
        private readonly Waiting[] waiting = new Waiting[8];
        private int waitingCount, doorShot = -1;

        private AudioSource steps;
        private AudioReverbFilter stepRoom;
        private readonly int[] lastVariant = new int[SoundRecipes.StepSurfaces];

        private readonly Bed[] beds = new Bed[2];
        private readonly float[] bedLastHeard = new float[BedCount];
        private int live, wantedBed = -1;

        private readonly Bed[] fight = new Bed[2];
        private bool battle, fightLoaded;
        private float pressure, fightWeight, heat;

        private readonly AudioSource[] spots = new AudioSource[Spots];
        private readonly float[] nextSpot = new float[2];
        private int nextSpotSource;

        private MuseumMusic music;
        private int room = -1;
        private bool menu;
        private float menuDuck, stingDuck, stingUntil, titleBlend = 1f;
        private Rng rng = new(System.Environment.TickCount ^ 0x5bd1e995);

        private void Awake()
        {
            instance = this;
            for (int i = 0; i < lastPlayed.Length; i++) lastPlayed[i] = -1f;
            for (int i = 0; i < Shots; i++) shots[i] = Source("Cue " + i, false, 16);
            for (int i = 0; i < Spots; i++) spots[i] = Source("Spot " + i, false, 200);

            steps = Source("Steps", true, 64);
            HoldStepsOpen();
            if (MuseumQuality.Current != MuseumQuality.Tier.Low)
            {
                stepRoom = steps.gameObject.AddComponent<AudioReverbFilter>();
                stepRoom.reverbPreset = AudioReverbPreset.User;
                stepRoom.dryLevel = 0; stepRoom.room = 0; stepRoom.roomHF = -600; stepRoom.roomLF = 0;
                stepRoom.decayHFRatio = .6f; stepRoom.reflectionsDelay = .02f; stepRoom.reverbDelay = .03f;
                stepRoom.diffusion = 100; stepRoom.density = 100; stepRoom.hfReference = 5000; stepRoom.lfReference = 250;
                stepRoom.enabled = false;
            }

            for (int i = 0; i < 2; i++)
            {
                beds[i] = World("Room tone " + i, 160);
                fight[i] = World("Battle " + i, 150);
                fight[i].clip = SoundRecipes.BattleLow + i;
            }
            var voices = new AudioSource[Voices];
            for (int i = 0; i < Voices; i++) voices[i] = Source("String " + i, false, 128);
            music = new MuseumMusic(Source("Drone", true, 140), voices);

            Preload();
            AudioSettings.OnAudioConfigurationChanged += OnAudioReset;
        }

        /// <summary>A silent loop keeps the footstep voice alive between footfalls, so their reverberation is never cut short.</summary>
        private void HoldStepsOpen()
        {
            if (steps.clip) Destroy(steps.clip);
            steps.clip = AudioClip.Create("Silence", SoundForge.Rate / 4, 1, SoundForge.Rate, false);
            steps.Play();
        }

        /// <summary>Queues the short sounds: interface first, then the tram floor and pavement of the opening, then the rest.</summary>
        private static void Preload()
        {
            for (int id = 0; id < SoundRecipes.Steps; id++) SoundBank.Request(id, IsStinger(id) ? 3 : 0);
            for (int id = SoundRecipes.Steps; id < SoundRecipes.Beds; id++)
                SoundBank.Request(id, (id - SoundRecipes.Steps) / SoundRecipes.StepVariants >= 3 ? 1 : 3);
        }

        /// <summary>
        /// The audio output changed (headphones, a new default device). Unity stops every source
        /// and empties clips made in code, so the bank is rendered again and each layer restarts
        /// as its clip returns; the hall, the menu state and the music carry on from where they were.
        /// </summary>
        private void OnAudioReset(bool deviceChanged)
        {
            SoundBank.Forget();
            waitingCount = 0; doorShot = -1;
            for (int i = 0; i < 2; i++)
            {
                beds[i].source.Stop(); beds[i].source.clip = null;
                beds[i].clip = -1; beds[i].weight = 0f;
                fight[i].source.Stop(); fight[i].source.clip = null;
            }
            HoldStepsOpen();
            music.Forget();
            Preload();
            if (wantedBed >= 0) SoundBank.Request(wantedBed, 2);
        }

        private AudioSource Source(string label, bool loop, int priority)
        {
            var holder = new GameObject(label);
            holder.transform.SetParent(transform, false);
            var source = holder.AddComponent<AudioSource>();
            source.playOnAwake = false; source.loop = loop; source.priority = priority;
            source.spatialBlend = 0; source.dopplerLevel = 0; source.reverbZoneMix = 0;
            return source;
        }

        /// <summary>A looping world layer with its own low-pass, used to push the world back behind a panel.</summary>
        private Bed World(string label, int priority)
        {
            var source = Source(label, true, priority);
            source.volume = 0;
            var filter = source.gameObject.AddComponent<AudioLowPassFilter>();
            filter.cutoffFrequency = 22000; filter.enabled = false;
            return new Bed { source = source, filter = filter, clip = -1 };
        }

        private void OnApplicationQuit() => closing = true;

        private void OnDestroy()
        {
            if (instance != this) return;
            AudioSettings.OnAudioConfigurationChanged -= OnAudioReset;
            instance = null; Gust = -1f; WorldGain = 1f;
            SoundBank.Shutdown();
        }

        // ───────────────────────────── calls from the facade ─────────────────────────────

        private static bool IsStinger(int id) =>
            id == (int)Cue.Solve || id == (int)Cue.Fail || id == (int)Cue.Chapter || id == (int)Cue.WaveStart || id == (int)Cue.WaveWon || id == (int)Cue.Arrive;

        public void Play(Cue cue, float volume)
        {
            int id = (int)cue;
            if (id < 0 || id >= SoundRecipes.Steps || volume <= 0f || AudioListener.volume <= 0f) return;
            float now = Time.unscaledTime;
            // Two triggers of one cue inside a frame or two would only double its loudness.
            if (now - lastPlayed[id] < .04f) return;
            lastPlayed[id] = now;
            bool stinger = IsStinger(id);
            var clip = SoundBank.Get(id, stinger ? 1 : 0);
            if (clip) Fire(id, clip, volume);
            else if (waitingCount < waiting.Length)
                // Still being rendered: an interface tick is worth playing only if it lands at once, a stinger can wait.
                waiting[waitingCount++] = new Waiting { id = id, volume = volume, until = now + (stinger ? 2f : .25f) };
        }

        private void Fire(int id, AudioClip clip, float volume)
        {
            float now = Time.unscaledTime;
            int pick = 0;
            for (int i = 1; i < Shots; i++) if (shotBusyUntil[i] < shotBusyUntil[pick]) pick = i;
            if (id == (int)Cue.Doors)
            {
                // One pair of doors: a second call while they are still sounding starts them again instead of doubling them.
                if (doorShot >= 0 && shotBusyUntil[doorShot] > now && shots[doorShot].clip == clip) pick = doorShot;
                doorShot = pick;
            }
            var source = shots[pick];
            source.clip = clip;
            source.volume = Mathf.Min(1f, CueLevel[id] * volume);
            // Repeated taps and page turns are never the identical sound twice.
            source.pitch = id == (int)Cue.Tap || id == (int)Cue.Page ? rng.Vary(.03f) : 1f;
            source.Play();
            shotBusyUntil[pick] = now + clip.length;
            if (IsStinger(id)) stingUntil = Mathf.Max(stingUntil, now + clip.length * .75f);
        }

        public void Footstep(int surface, float speed01)
        {
            if (AudioListener.volume <= 0f) return;
            surface = Mathf.Clamp(surface, 0, SoundRecipes.StepSurfaces - 1);
            speed01 = Mathf.Clamp01(speed01);
            int variant = rng.Index(SoundRecipes.StepVariants - 1);
            if (variant >= lastVariant[surface]) variant++;
            AudioClip clip = null;
            // Take the chosen variant, or the next one that has finished rendering.
            for (int i = 0; i < SoundRecipes.StepVariants && !clip; i++)
            {
                int candidate = (variant + i) % SoundRecipes.StepVariants;
                clip = SoundBank.Get(SoundRecipes.Steps + surface * SoundRecipes.StepVariants + candidate, 1);
                if (clip) variant = candidate;
            }
            if (!clip) return;
            lastVariant[surface] = variant;
            steps.pitch = Mathf.Lerp(.96f, 1.07f, speed01) * rng.Vary(.04f);
            steps.PlayOneShot(clip, Mathf.Lerp(.7f, .96f, speed01) * rng.Range(.88f, 1.04f));
        }

        /// <summary>
        /// A hall number selects its tone, its reverberation and the music's mood. A negative number
        /// is the title screen: the tone of the place behind the menu stays, the music comes forward.
        /// </summary>
        public void EnterRoom(int hall)
        {
            // Whatever was sounding in the hall before is over; a wave that is still running says so on its next call.
            battle = false;
            hall = hall < 0 ? -1 : Mathf.Min(hall, RoomBed.Length - 1);
            if (hall == room) return;
            room = hall;
            if (hall < 0) { music.EnterRoom(hall); return; }
            wantedBed = RoomBed[hall];
            SoundBank.Request(wantedBed, 2);
            // The halls next door are rendered ahead, so a doorway never waits for its tone.
            // The visit runs 0 … 7 in order; the cinema (8) opens off the atrium (2).
            if (hall == 8) Prepare(SoundRecipes.BedAtrium);
            else
            {
                if (hall > 0) Prepare(RoomBed[hall - 1]);
                if (hall < 7) Prepare(RoomBed[hall + 1]);
                if (hall == 2) Prepare(SoundRecipes.BedCinema);
            }
            int tone = wantedBed - SoundRecipes.Beds;
            for (int set = 0; set < 2; set++)
            {
                int index = tone * 2 + set;
                for (int i = 0; i < SpotCount[index]; i++) SoundBank.Request(SpotClip[index] + i);
                nextSpot[set] = Time.unscaledTime + rng.Range(SpotGapMin[index], SpotGapMax[index]) * .6f;
            }
            if (hall == 7) { SoundBank.Request(SoundRecipes.BattleLow); SoundBank.Request(SoundRecipes.BattleHigh); fightLoaded = true; }
            if (stepRoom)
            {
                stepRoom.enabled = StepDecay[hall] > 0f;
                if (stepRoom.enabled)
                {
                    stepRoom.decayTime = StepDecay[hall];
                    stepRoom.reverbLevel = StepTail[hall];
                    stepRoom.reflectionsLevel = StepTail[hall] - 500f;
                }
            }
            music.EnterRoom(hall);
        }

        /// <summary>Renders a room tone the visitor is likely to need next and counts it as fresh, so it is not the first to be freed.</summary>
        private void Prepare(int bed)
        {
            SoundBank.Request(bed);
            bedLastHeard[bed - SoundRecipes.Beds] = Time.unscaledTime;
        }

        public void Menu(bool open) => menu = open;

        public void Panorama(bool on, float intensity01)
        {
            battle = on;
            pressure = Mathf.Clamp01(intensity01);
        }

        // ───────────────────────────── the mix, once a frame ─────────────────────────────

        private void Update()
        {
            float seconds = Mathf.Min(Time.unscaledDeltaTime, .1f), now = Time.unscaledTime;
            SoundBank.Pump();
            PlayWaiting(now);

            menuDuck = Mathf.MoveTowards(menuDuck, menu ? 1f : 0f, seconds / .35f);
            bool ringing = now < stingUntil;
            stingDuck = Mathf.MoveTowards(stingDuck, ringing ? 1f : 0f, seconds / (ringing ? .12f : 1.1f));
            float world = Mathf.Lerp(1f, .4f, menuDuck) * Mathf.Lerp(1f, .75f, stingDuck);
            WorldGain = world;
            // On the title screen the menu is the scene, so the music is not held back behind it.
            titleBlend = Mathf.MoveTowards(titleBlend, room < 0 ? 1f : 0f, seconds / .6f);
            float score = Mathf.Lerp(1f, Mathf.Lerp(.6f, 1f, titleBlend), menuDuck) * Mathf.Lerp(1f, .3f, stingDuck);
            // The cutoff slides on a pitch scale, which is how the ear hears a filter move.
            float cutoff = 22000f * Mathf.Pow(1500f / 22000f, menuDuck);

            MixBattle(seconds, world, cutoff);
            MixBeds(seconds, world * (1f - .45f * fightWeight), cutoff);
            MixSpots(now, world);
            music.SetBattle(fightWeight, heat);
            music.Tick(seconds, score, ringing);
        }

        private void PlayWaiting(float now)
        {
            for (int i = waitingCount - 1; i >= 0; i--)
            {
                var item = waiting[i];
                var clip = SoundBank.Get(item.id);
                if (!clip && now < item.until) continue;
                if (clip) Fire(item.id, clip, item.volume);
                waiting[i] = waiting[--waitingCount];
            }
        }

        private void MixBeds(float seconds, float gain, float cutoff)
        {
            // A new hall takes the idle slot once its tone is rendered; until then the old tone keeps playing.
            if (wantedBed >= 0 && beds[live].clip != wantedBed && beds[1 - live].clip == wantedBed && beds[1 - live].weight > 0f)
                live = 1 - live;   // the visitor turned back before the old tone had faded: bring it up again
            else if (wantedBed >= 0 && beds[live].clip != wantedBed && beds[1 - live].weight <= 0f)
            {
                var clip = SoundBank.Get(wantedBed, 2);
                if (clip)
                {
                    live = 1 - live;
                    ref var next = ref beds[live];
                    next.clip = wantedBed;
                    next.source.clip = clip;
                    // Starting somewhere inside the loop means two visits never open on the same second.
                    next.source.timeSamples = rng.Index(clip.samples);
                    next.source.Play();
                    TrimBeds();
                }
            }

            Gust = -1f;
            for (int i = 0; i < 2; i++)
            {
                ref var bed = ref beds[i];
                if (bed.clip < 0) continue;
                bool current = i == live;
                bed.weight = Mathf.MoveTowards(bed.weight, current ? 1f : 0f, seconds / CrossFade);
                if (bed.weight <= 0f && !current)
                {
                    if (bed.source.isPlaying) bed.source.Stop();
                    continue;
                }
                if (current && !bed.source.isPlaying) bed.source.Play();
                int tone = bed.clip - SoundRecipes.Beds;
                bedLastHeard[tone] = Time.unscaledTime;
                // Equal-power curve: the two tones never dip or bulge as they cross.
                bed.source.volume = BedLevel[tone] * Mathf.Sin(bed.weight * Mathf.PI * .5f) * gain;
                bed.filter.enabled = cutoff < 21000f;
                if (bed.filter.enabled) bed.filter.cutoffFrequency = cutoff;
                if (current && tone <= 1 && bed.source.clip)
                    Gust = SoundForge.Gust((float)bed.source.timeSamples / bed.source.clip.samples);
            }
        }

        /// <summary>Room tones are the largest clips; keep the few heard most recently and free the rest.</summary>
        private void TrimBeds()
        {
            while (true)
            {
                int loaded = 0, oldest = -1;
                for (int tone = 0; tone < BedCount; tone++)
                {
                    int id = SoundRecipes.Beds + tone;
                    if (id == beds[0].clip || id == beds[1].clip || id == wantedBed) { loaded++; continue; }
                    if (!SoundBank.Has(id)) continue;
                    loaded++;
                    if (oldest < 0 || bedLastHeard[tone] < bedLastHeard[oldest]) oldest = tone;
                }
                if (loaded <= LoadedBeds || oldest < 0) return;
                SoundBank.Release(SoundRecipes.Beds + oldest);
            }
        }

        private void MixBattle(float seconds, float gain, float cutoff)
        {
            fightWeight = Mathf.MoveTowards(fightWeight, battle && room == 7 ? 1f : 0f, seconds / 1.5f);
            heat = Mathf.MoveTowards(heat, pressure, seconds / .8f);
            if (fightWeight <= 0f)
            {
                if (fight[0].source.isPlaying) fight[0].source.Stop();
                if (fight[1].source.isPlaying) fight[1].source.Stop();
                // Away from the panorama the two long layers are not worth their memory. A layer still
                // being rendered cannot be freed yet, so both are asked again until both have gone.
                if (!fightLoaded || room == 7) return;
                fight[0].source.clip = null; fight[1].source.clip = null;
                fightLoaded = !(SoundBank.Release(SoundRecipes.BattleLow) & SoundBank.Release(SoundRecipes.BattleHigh));
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                ref var layer = ref fight[i];
                if (!layer.source.isPlaying)
                {
                    var clip = SoundBank.Get(layer.clip, 2);
                    if (!clip) continue;
                    // A layer that is rendered late joins from silence, not at the level the battle has reached.
                    layer.weight = 0f; layer.source.volume = 0f;
                    layer.source.clip = clip; layer.source.Play();
                    fightLoaded = true;
                }
                layer.weight = Mathf.MoveTowards(layer.weight, 1f, seconds / .5f);
                // The rumble is always there in battle; rifle fire and the drum arrive with the pressure.
                float level = i == 0 ? .35f + .4f * heat : .7f * Mathf.Pow(heat, 1.3f);
                layer.source.volume = level * fightWeight * layer.weight * gain;
                layer.filter.enabled = cutoff < 21000f;
                if (layer.filter.enabled) layer.filter.cutoffFrequency = cutoff;
            }
        }

        /// <summary>Birds, drips, distant knocks: scattered by chance so the room tone never repeats.</summary>
        private void MixSpots(float now, float gain)
        {
            ref var bed = ref beds[live];
            if (bed.clip < 0 || bed.clip != wantedBed || bed.weight < .9f) return;
            int tone = bed.clip - SoundRecipes.Beds;
            for (int set = 0; set < 2; set++)
            {
                int index = tone * 2 + set;
                if (SpotCount[index] == 0 || now < nextSpot[set]) continue;
                nextSpot[set] = now + rng.Range(SpotGapMin[index], SpotGapMax[index]);
                // Battle noise and open panels leave no room for small sounds.
                if (fightWeight > .2f || menuDuck > .5f || AudioListener.volume <= 0f) continue;
                var clip = SoundBank.Get(SpotClip[index] + rng.Index(SpotCount[index]));
                if (!clip) continue;
                var source = spots[nextSpotSource];
                nextSpotSource = (nextSpotSource + 1) % Spots;
                source.clip = clip;
                source.pitch = rng.Vary(.07f);
                source.panStereo = rng.Range(-.8f, .8f);
                source.volume = SpotLevel[index] * rng.Range(.5f, 1f) * gain;
                source.Play();
            }
        }
    }
}
