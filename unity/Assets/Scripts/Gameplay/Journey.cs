using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace AntepMuseum
{
    public enum Chapter { Arrival, Diary, Voices, Map, Water, Telegram, Supply, Panorama, Farewell, Complete }
    /// <summary>Stored as a number in the generated scenes: new values are appended, never inserted.</summary>
    public enum SiteAction { Arrive, Diary, Clue, Map, Water, Telegram, Supply, Panorama, Exhibit, Keeper, Spot }

    [Serializable]
    public sealed class MuseumRoute
    {
        public float eyeHeight;
        public Sample[] samples;
        [Serializable] public sealed class Sample
        {
            public int room;
            public float[] position, look;
            public float t;
            public Vector3 Eye;
            public Vector3 Look;
        }
        public void Prepare()
        {
            foreach (var sample in samples)
            {
                sample.Eye = Convert(sample.position);
                sample.Look = Convert(sample.look);
            }
            // The original recording tagged the middle of the outdoor court
            // as hall 2. The glazed door is 20.6 m farther along this route.
            // Keep sample IDs and times stable for old saves and story cues.
            if (samples.Length>3552 && samples[3318].room==1 && samples[3552].room==2)
                for(int i=3319;i<=3551;i++) samples[i].room=1;
            // The recording stopped for a photograph looking back down the tram.
            // Keep every original sample and timestamp for saves, but use that pause
            // to look up the platform. Manual look is layered above this in UpdateGuide.
            if (samples.Length > Exit && samples[Exit].room == 0)
            {
                Vector3 throughDoor = samples[Platform].Eye - samples[Threshold].Eye;
                throughDoor.y = 0f;
                Vector3 ahead = PlatformForward;
                for (int i = 234; i <= 387; ++i)
                {
                    Vector3 original = samples[i].Look - samples[i].Eye;
                    Vector3 way = Vector3.Slerp(throughDoor.normalized, ahead,
                        Mathf.SmoothStep(0, 1, Mathf.InverseLerp(251, 295, i)));
                    float weight = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(234, 246, i)) *
                                   Mathf.SmoothStep(0, 1, Mathf.InverseLerp(387, 365, i));
                    samples[i].Look = samples[i].Eye + Vector3.Slerp(original.normalized,
                        (way + Vector3.down * .045f).normalized, weight) * 5f;
                }
            }
        }
        public const int Threshold = 230, Platform = 322, Exit = 790;
        public Vector3 PlatformForward => Vector3.ProjectOnPlane(samples[Exit].Eye - samples[Platform].Eye, Vector3.up).normalized;
        public static Vector3 Convert(float[] p) => new(-p[0], p[2], -p[1]);
    }

    [Serializable]
    public sealed class Journey
    {
        public int version = 2;
        public Chapter chapter;
        public int checkpoint;
        public int clues;
        public int supply;
        public int supplies;
        public int wave = 1;
        public int[] waveStart = { 100, 100, 100, 100 };
        public int waveReserve;
        public int aid = 2;
        public bool help;
        public bool completedBefore;
        /// <summary>Failed attempts at the current panorama wave. Each one adds outside support to the next try.</summary>
        public int waveRetries;

        // ---- Version 2: the approved story. Rules live in Quest; ranges are enforced by JourneyStore.Valid.
        // Every field is zero in a state the quest has not adopted yet (a new story, or a version 1 save).
        /// <summary>0 not adopted by the quest yet, 1 "Üç Soru, Üç Anahtar", 2 "1920'ye Dönüş".</summary>
        public int level;
        /// <summary>One bit per <see cref="StepId"/> that is done.</summary>
        public int steps;
        /// <summary>One bit per <see cref="ItemId"/> held.</summary>
        public int items;
        /// <summary>One bit per <see cref="GateId"/> opened. Only grows within one run of a level.</summary>
        public int gates;
        /// <summary>One bit per question answered correctly.</summary>
        public int answers;
        /// <summary>One bit per question closed by a wrong guess until its source has been seen.</summary>
        public int closed;
        /// <summary>One bit per <see cref="SourceId"/> reached or opened.</summary>
        public int seen;
        /// <summary>One bit per <see cref="SubjectId"/> photographed.</summary>
        public int photos;
        /// <summary>Lives left, 0 to 3.</summary>
        public int kandil = 3;
        /// <summary>Kandil lost in this run of the level; decides the stars.</summary>
        public int lost;
        /// <summary>What cost the last three kandil: three groups of three bits, newest lowest, each <see cref="Cause"/> + 1.</summary>
        public int causes;
        /// <summary>"Son kapıdan sürdür" was used in this run: it earns one star at most.</summary>
        public bool capped;
        /// <summary>The three-card relight has been spent in this run.</summary>
        public bool oil;
        /// <summary>One bit per exhibit card opened in this run.</summary>
        public int levelCards;
        /// <summary>The 1920 moment in progress: 0 none, 1 to 4.</summary>
        public int moment;
        /// <summary>The "last gate": route sample of the last opened gate, the level start or the start of the current moment.</summary>
        public int anchor;
        /// <summary>The questions this run asks: one bit per question, three per keeper. 0 is the base set. Written only by Quest.Draw.</summary>
        public int draw;
        /// <summary>Best result of each level, 0 to 3 stars.</summary>
        public int[] stars = { 0, 0 };
        /// <summary>Small facts that are neither step nor item: one bit per <see cref="Flag"/>.</summary>
        public int flags;

        public static readonly int[] MapSolution = { 0, 2, 1, 3, 5 };
        public static readonly int[] Code = { 3, 1, 4, 2 };
        /// <summary>Kastel valves that send the full flow to the passage: inlet open, side branch shut, outlet open.</summary>
        public static readonly bool[] Valves = { true, false, true };
        public static readonly int[][] Deliveries = { new[] { 0, 2, 1, 0, 1, 2 }, new[] { 2, 0, 1 }, new[] { 1, 2, 0 } };

        /// <summary>Aid that reaches the city between two panorama waves. The reserve never exceeds 130.</summary>
        public const int Resupply = 40;
        /// <summary>Support added per failed attempt at a wave: aid for the reserve and strength for every neighbourhood.</summary>
        public const int RetrySupply = 15, RetryStrength = 8, RetryLimit = 6;
        /// <summary>Strength one aid box restores to a neighbourhood between waves.</summary>
        public const int AidBox = 18;

        public static Journey New() => new Journey { chapter = Chapter.Arrival };

        public bool Arrive() => Move(Chapter.Arrival, Chapter.Diary);
        public bool Read() => Move(Chapter.Diary, Chapter.Voices);
        public bool Listen(int index)
        {
            if (chapter != Chapter.Voices || index < 0 || index >= 3) return false;
            int bit = 1 << index;
            if ((clues & bit) != 0) return false;
            clues |= bit;
            if (clues == 7) chapter = Chapter.Map;
            return true;
        }
        public bool SolveMap(int[] path) => Same(path, MapSolution) && Move(Chapter.Map, Chapter.Water);

        // The pure tests of the boards, without the old chapter line. The quest pays out through these.
        public static bool MapSolves(int[] path) => Same(path, MapSolution);
        public static bool CodeOpens(int[] message) => Same(message, Code);
        public static bool DeliveryFits(int task, int[] items) => task >= 0 && task < Deliveries.Length && Same(items, Deliveries[task]);

        /// <summary>
        /// Brings a state read from an older file to this version. A version 1 state keeps its
        /// chapter and its wave numbers and gets the new fields at their empty values with
        /// level 0, which tells <see cref="Quest.Adopt"/> to map it to a fixed level start.
        /// </summary>
        public static void Upgrade(Journey s)
        {
            if (s == null || s.version != 1) return;
            s.version = 2;
            s.level = s.steps = s.items = s.gates = s.answers = s.closed = s.seen = s.photos = 0;
            s.kandil = 3; s.lost = s.causes = s.levelCards = s.moment = s.anchor = s.draw = s.flags = 0;
            s.capped = s.oil = false;
            s.stars = new[] { 0, 0 };
        }

        /// <summary>
        /// Which witness note a finished route contradicts: 0 the fountain comes before the bridge,
        /// 1 the square follows the bridge and the dead end is avoided, 2 home follows the square.
        /// -1 when the route agrees with all three. The route itself is never revealed.
        /// </summary>
        public static int MapFault(System.Collections.Generic.IReadOnlyList<int> path)
        {
            int fountain = -1, bridge = -1, square = -1, home = -1, deadEnd = -1;
            for (int i = 0; i < path.Count; i++)
                switch (path[i])
                {
                    case 1: bridge = i; break;
                    case 2: fountain = i; break;
                    case 3: square = i; break;
                    case 4: deadEnd = i; break;
                    case 5: home = i; break;
                }
            if (fountain < 0 || bridge < 0 || fountain > bridge) return 0;
            if (deadEnd >= 0 || square != bridge + 1) return 1;
            if (home != square + 1) return 2;
            return -1;
        }

        /// <summary>True when the three kastel valves (inlet, side branch, outlet) send the full flow to the passage.</summary>
        public static bool WaterOpens(bool[] valves) =>
            valves?.Length == 3 && valves[0] == Valves[0] && valves[1] == Valves[1] && valves[2] == Valves[2];
        public bool SolveWater(bool[] valves) => WaterOpens(valves) && Move(Chapter.Water, Chapter.Telegram);
        public bool Send(int[] message)
        {
            if (!Same(message, Code) || !Move(Chapter.Telegram, Chapter.Supply)) return false;
            supplies = 40;
            return true;
        }
        public bool Deliver(int task, int[] items, int mistakes)
        {
            if (chapter != Chapter.Supply || task < 0 || task >= Deliveries.Length ||
                !Same(items, Deliveries[task]) || (supply & (1 << task)) != 0) return false;
            supply |= 1 << task;
            supplies += mistakes == 0 ? 30 : mistakes < 3 ? 25 : 20;
            if (supply == 7)
            {
                chapter = Chapter.Panorama;
                waveReserve = supplies;
            }
            return true;
        }
        public bool EndWave(int[] sectors, int reserve)
        {
            if (chapter != Chapter.Panorama || sectors?.Length != 4 || Array.Exists(sectors, n => n < 1 || n > 100) ||
                reserve < 0 || reserve > 130) return false;
            waveStart = (int[])sectors.Clone();
            waveRetries = 0;
            if (wave == 3)
            {
                waveReserve = reserve;
                chapter = Chapter.Farewell;
            }
            else
            {
                waveReserve = Mathf.Min(130, reserve + Resupply);
                wave++;
            }
            return true;
        }
        /// <summary>Records a lost wave. The wave restarts from its saved opening with a little more support.</summary>
        public bool RetryWave()
        {
            if (chapter != Chapter.Panorama) return false;
            waveRetries = Mathf.Min(RetryLimit, waveRetries + 1);
            return true;
        }
        public bool AidSector(int i)
        {
            if (chapter != Chapter.Panorama || wave < 2 || aid <= 0 || i < 0 || i > 3 || waveStart[i] == 100) return false;
            aid--;
            waveStart[i] = Mathf.Min(100, waveStart[i] + AidBox);
            return true;
        }
        public bool Finish()
        {
            if (!Move(Chapter.Farewell, Chapter.Complete)) return false;
            completedBefore = true;
            return true;
        }
        private bool Move(Chapter expected, Chapter next)
        {
            if (chapter != expected) return false;
            chapter = next;
            return true;
        }
        private static bool Same(int[] a, int[] b)
        {
            if (a?.Length != b.Length) return false;
            for (int i = 0; i < b.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }

    // Two slots. The latest valid generation is always read, even if termination
    // interrupts the write. The older complete slot remains independent.
    public sealed class JourneyStore
    {
        [Serializable] private sealed class Slot { public long serial; public string state; public uint checksum; }
        private readonly string directory;
        private long latest;
        public JourneyStore(string path) => directory = path;

        public Journey Read()
        {
            latest = 0;
            Journey state = null;
            for (int i = 0; i < 2; i++)
            {
                string path = FileName(i);
                try
                {
                    if (!File.Exists(path) || new FileInfo(path).Length > 32768) continue;
                    var slot = JsonUtility.FromJson<Slot>(File.ReadAllText(path));
                    if (slot == null || slot.serial <= latest || slot.state == null || Hash(slot.state, slot.serial) != slot.checksum) continue;
                    var candidate = JsonUtility.FromJson<Journey>(slot.state);
                    Journey.Upgrade(candidate);
                    if (!Valid(candidate)) continue;
                    state = candidate;
                    latest = slot.serial;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
            }
            return state;
        }

        public bool Write(Journey state)
        {
            if (!Valid(state)) return false;
            long next = latest + 1;
            string dest = FileName((int)(next & 1)), temp = dest + ".next";
            try
            {
                Directory.CreateDirectory(directory);
                string payload = JsonUtility.ToJson(state);
                using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var data = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Slot
                    {
                        serial = next, state = payload, checksum = Hash(payload, next)
                    }));
                    file.Write(data, 0, data.Length);
                    file.Flush(true);
                }
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(temp, dest);
                latest = next;
                return true;
            }
            catch (IOException e) { Debug.LogWarning("Story save failed: " + e.GetType().Name); }
            catch (UnauthorizedAccessException) { Debug.LogWarning("Story save directory is not writable."); }
            return false;
        }
        private string FileName(int index) => Path.Combine(directory, $"memory-{index}.json");
        private static bool Valid(Journey s) => s != null && s.version == 2 && Whole(s) && (int)s.chapter >= 0 && (int)s.chapter <= (int)Chapter.Complete &&
            s.checkpoint >= 0 && s.checkpoint < 10000 && s.clues >= 0 && s.clues <= 7 && s.supply >= 0 && s.supply <= 7 &&
            s.wave >= 1 && s.wave <= 3 && s.aid >= 0 && s.aid <= 2 && s.waveRetries >= 0 && s.waveRetries <= Journey.RetryLimit && s.supplies >= 0 && s.supplies <= 130 &&
            s.waveReserve >= 0 && s.waveReserve <= 130 && s.waveStart?.Length == 4 && Array.TrueForAll(s.waveStart, v => v > 0 && v <= 100);
        /// <summary>The version 2 fields, each inside its range. Checked on write as well as on read.</summary>
        private static bool Whole(Journey s) =>
            s.level >= 0 && s.level <= 2 && In(s.steps, Quest.StepCount) && In(s.items, Quest.ItemCount) && In(s.gates, Quest.GateCount) &&
            In(s.answers, Quest.QuestionCount) && In(s.closed, Quest.QuestionCount) && In(s.seen, Quest.SourceCount) && In(s.photos, Quest.SubjectCount) &&
            s.kandil >= 0 && s.kandil <= Quest.Kandil && s.lost >= 0 && s.lost <= 99 && s.causes >= 0 && s.causes < 512 &&
            In(s.levelCards, Quest.CardCount) && s.moment >= 0 && s.moment <= 4 && s.anchor >= 0 && s.anchor < 10000 &&
            In(s.draw, Quest.QuestionCount) && In(s.flags, Quest.FlagCount) &&
            s.stars?.Length == 2 && Array.TrueForAll(s.stars, v => v >= 0 && v <= 3);
        /// <summary>True when <paramref name="bits"/> uses only its lowest <paramref name="count"/> bits.</summary>
        private static bool In(int bits, int count) => bits >= 0 && (count >= 31 || bits < 1 << count);
        private static uint Hash(string text, long serial)
        {
            uint hash = 2166136261;
            unchecked
            {
                for (int i = 0; i < 8; i++) { hash ^= (byte)(serial >> (8 * i)); hash *= 16777619; }
                foreach (char c in text) { hash ^= c; hash *= 16777619; }
            }
            return hash;
        }
    }
}
