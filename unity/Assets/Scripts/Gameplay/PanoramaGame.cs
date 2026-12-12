using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The panorama finale as pure rules: four neighbourhoods, a scripted run of threats per
    /// wave and three orders paid from one aid reserve. It touches no scene or interface, so
    /// the same class runs in play, in the editor checks and in an offline balance run.
    ///
    /// A threat is announced, burns down its fuse, then lands on its neighbourhood:
    /// Sığınak (8) prevention: ordered at least <see cref="Lead"/> seconds before impact, the hit is mostly absorbed.
    /// Onarım (10) recovery: restores a neighbourhood that is not under threat.
    /// Yardım (12) emergency: stops the threat outright, even at the last instant.
    /// A neighbourhood that reaches zero ends the wave. Strength and reserve carry into the next wave.
    /// </summary>
    public sealed class PanoramaGame
    {
        public static readonly string[] Names = { "Kuzey", "Doğu", "Güney", "Batı" };

        /// <summary>Order numbers, in the order the wave panel lists them.</summary>
        public const int Shelter = 0, Mend = 1, Relief = 2;
        public const int ShelterCost = 8, RepairCost = 10, AidCost = 12;

        /// <summary>Why the last order was turned down.</summary>
        public enum Refusal { None, WaveOver, NoThreat, AlreadySheltered, TooLate, UnderThreat, Intact, NoSupply }

        /// <summary>Something the presentation should react to: a threat was sighted, or one landed.</summary>
        public readonly struct Report
        {
            public readonly bool Impact;
            public readonly int Sector, Damage;
            public readonly bool Sheltered;
            public Report(bool impact, int sector, int damage, bool sheltered)
            { Impact = impact; Sector = sector; Damage = damage; Sheltered = sheltered; }
        }

        // When each threat is sighted (seconds into the wave) and where it is heading.
        // Wave 1 leans on the north, so doing nothing loses that neighbourhood before the wave ends;
        // wave 2 opens two fronts at a time; wave 3 comes from three sides with a shorter fuse.
        // Over the three waves every neighbourhood is struck six times.
        private static readonly float[][] Sighted =
        {
            new[] { 4f, 13f, 21f, 30f, 32f, 41f },
            new[] { 4f, 6f, 15f, 23f, 25f, 34f, 36f, 45f },
            new[] { 4f, 6f, 8f, 18f, 20f, 29f, 31f, 33f, 43f, 45f }
        };
        private static readonly int[][] Heading =
        {
            new[] { 0, 1, 0, 2, 3, 0 },
            new[] { 1, 3, 2, 3, 1, 2, 0, 3 },
            new[] { 2, 1, 0, 3, 2, 1, 0, 3, 2, 1 }
        };
        private static readonly float[] FuseByWave = { 7f, 6f, 5f };
        private const float Calm = 4f;

        public readonly int[] Health;
        /// <summary>Wave time at which the threat on each neighbourhood lands; negative when none is coming.</summary>
        public readonly float[] Deadline = { -1, -1, -1, -1 };
        private readonly bool[] prepared = new bool[4];
        private readonly float[] sighted;
        private readonly int[] heading;
        private readonly bool[] launched;
        private readonly Report[] reports = new Report[8];
        private int firstReport, reportCount;
        private readonly int hit, shelteredHit, heal;

        public float Time { get; private set; }
        public float Duration { get; }
        public int Reserve { get; private set; }
        public bool Failed { get; private set; }
        public bool Passed { get; private set; }
        public int Wave { get; }
        /// <summary>Seconds between sighting and impact in this wave.</summary>
        public float Fuse { get; }
        /// <summary>A shelter must be ordered at least this long before impact.</summary>
        public float Lead { get; }
        public Refusal Refused { get; private set; }
        /// <summary>Threats that landed without a shelter in this wave.</summary>
        public int Breaches { get; private set; }
        /// <summary>Orders accepted in this wave.</summary>
        public int Orders { get; private set; }

        public PanoramaGame(Journey progress)
        {
            Wave = Mathf.Clamp(progress.wave, 1, 3);
            // Story help: longer fuses, lighter hits, stronger repairs. The orders are still the player's to give.
            bool assist = progress.help;
            // Each failed attempt at this wave brings a little more outside support, so no start is hopeless.
            Health = (int[])progress.waveStart.Clone();
            for (int i = 0; i < 4; i++) Health[i] = Mathf.Min(100, Health[i] + Journey.RetryStrength * progress.waveRetries);
            Reserve = Mathf.Min(130, progress.waveReserve + Journey.RetrySupply * progress.waveRetries);
            hit = assist ? 26 : 34;
            shelteredHit = assist ? 4 : 8;
            heal = assist ? 26 : 20;
            Fuse = FuseByWave[Wave - 1] + (assist ? 3f : 0f);
            Lead = assist ? 1f : 2f;
            sighted = (float[])Sighted[Wave - 1].Clone();
            heading = Heading[Wave - 1];
            launched = new bool[sighted.Length];
            // One threat per neighbourhood at a time: a strike aimed at a busy one waits until it is clear.
            var clear = new float[4];
            float last = 0;
            for (int k = 0; k < sighted.Length; k++)
            {
                sighted[k] = Mathf.Max(sighted[k], clear[heading[k]]);
                clear[heading[k]] = sighted[k] + Fuse + .5f;
                last = Mathf.Max(last, sighted[k]);
            }
            Duration = last + Fuse + Calm;
        }

        /// <summary>Advances the wave. Any step length gives the same outcome: events are resolved in time order.</summary>
        public void Tick(float dt)
        {
            if (Passed || Failed) return;
            float until = Time + Mathf.Max(0, dt);
            while (true)
            {
                float moment = NextMoment();
                if (moment > until) break;
                Time = moment;
                Land();
                if (Failed) return;
                Launch();
                if (Time >= Duration) { Passed = true; return; }
            }
            Time = until;
        }

        private float NextMoment()
        {
            float moment = Duration;
            for (int i = 0; i < 4; i++) if (Deadline[i] >= 0 && Deadline[i] < moment) moment = Deadline[i];
            for (int k = 0; k < sighted.Length; k++) if (!launched[k] && sighted[k] < moment) moment = sighted[k];
            return moment;
        }

        private void Land()
        {
            for (int i = 0; i < 4; i++)
            {
                if (Deadline[i] < 0 || Time < Deadline[i]) continue;
                bool sheltered = prepared[i];
                int damage = sheltered ? shelteredHit : hit;
                Health[i] = Mathf.Max(0, Health[i] - damage);
                Deadline[i] = -1;
                prepared[i] = false;
                if (!sheltered) Breaches++;
                Tell(new Report(true, i, damage, sheltered));
                if (Health[i] == 0) { Failed = true; return; }
            }
        }

        private void Launch()
        {
            for (int k = 0; k < sighted.Length; k++)
            {
                if (launched[k] || sighted[k] > Time) continue;
                launched[k] = true;
                Deadline[heading[k]] = sighted[k] + Fuse;
                Tell(new Report(false, heading[k], 0, false));
            }
        }

        private void Tell(Report report)
        {
            if (reportCount == reports.Length) { firstReport = (firstReport + 1) % reports.Length; reportCount--; }
            reports[(firstReport + reportCount++) % reports.Length] = report;
        }

        /// <summary>Takes the oldest unread sighting or impact. False when there is nothing new.</summary>
        public bool Next(out Report report)
        {
            if (reportCount == 0) { report = default; return false; }
            report = reports[firstReport];
            firstReport = (firstReport + 1) % reports.Length;
            reportCount--;
            return true;
        }

        /// <summary>Sığınak: the coming hit is mostly absorbed. Needs <see cref="Lead"/> seconds before impact.</summary>
        public bool Protect(int i)
        {
            if (!Open(i)) return false;
            if (Deadline[i] < 0) return Refuse(Refusal.NoThreat);
            if (prepared[i]) return Refuse(Refusal.AlreadySheltered);
            if (Deadline[i] - Time < Lead) return Refuse(Refusal.TooLate);
            if (Reserve < ShelterCost) return Refuse(Refusal.NoSupply);
            Reserve -= ShelterCost;
            prepared[i] = true;
            Orders++;
            return true;
        }

        /// <summary>Onarım: restores strength. Crews cannot work while a threat is on its way to the neighbourhood.</summary>
        public bool Repair(int i)
        {
            if (!Open(i)) return false;
            if (Deadline[i] >= 0) return Refuse(Refusal.UnderThreat);
            if (Health[i] >= 100) return Refuse(Refusal.Intact);
            if (Reserve < RepairCost) return Refuse(Refusal.NoSupply);
            Reserve -= RepairCost;
            Health[i] = Mathf.Min(100, Health[i] + heal);
            Orders++;
            return true;
        }

        /// <summary>Yardım: the threat is stopped at once, whatever is left on its fuse.</summary>
        public bool MoveAid(int i)
        {
            if (!Open(i)) return false;
            if (Deadline[i] < 0) return Refuse(Refusal.NoThreat);
            if (Reserve < AidCost) return Refuse(Refusal.NoSupply);
            Reserve -= AidCost;
            Deadline[i] = -1;
            prepared[i] = false;
            Orders++;
            return true;
        }

        /// <summary>Gives one order by number (<see cref="Shelter"/>, <see cref="Mend"/>, <see cref="Relief"/>).</summary>
        public bool Order(int order, int sector) => order switch
        {
            Shelter => Protect(sector),
            Mend => Repair(sector),
            Relief => MoveAid(sector),
            _ => false
        };

        public bool Prepared(int i) => prepared[i];

        /// <summary>How many threats this wave holds.</summary>
        public int Threats => sighted.Length;

        /// <summary>True when an order would be accepted for a neighbourhood right now. Changes nothing.</summary>
        public bool Can(int order, int i)
        {
            if (i < 0 || i > 3 || Passed || Failed) return false;
            return order switch
            {
                Shelter => Deadline[i] >= 0 && !prepared[i] && Deadline[i] - Time >= Lead && Reserve >= ShelterCost,
                Mend => Deadline[i] < 0 && Health[i] < 100 && Reserve >= RepairCost,
                Relief => Deadline[i] >= 0 && Reserve >= AidCost,
                _ => false
            };
        }

        /// <summary>
        /// How hard the city is pressed, 0 calm … 1 desperate: unanswered threats, the weakest
        /// neighbourhood and the wave number. Drives the sound bed.
        /// </summary>
        public float Pressure
        {
            get
            {
                if (Passed || Failed) return 0;
                int open = 0, weakest = 100;
                for (int i = 0; i < 4; i++)
                {
                    if (Deadline[i] >= 0 && !prepared[i]) open++;
                    if (Health[i] < weakest) weakest = Health[i];
                }
                return Mathf.Clamp01(.12f * (Wave - 1) + .2f * open + .5f * (1f - weakest / 100f));
            }
        }

        /// <summary>
        /// The careful defender's next order, if any: shelter the most urgent open threat, send aid
        /// when a shelter can no longer save the neighbourhood, and repair the weakest one in a lull.
        /// Used for unattended capture and as the reference strategy the balance is checked against.
        /// </summary>
        public bool Advise(out int sector, out int order)
        {
            sector = -1; order = Shelter;
            if (Passed || Failed) return false;
            for (int i = 0; i < 4; i++)
                if (Deadline[i] >= 0 && !prepared[i] && (sector < 0 || Deadline[i] < Deadline[sector])) sector = i;
            if (sector >= 0)
            {
                bool shelterSaves = Health[sector] > shelteredHit;
                if (shelterSaves && Can(Shelter, sector)) return true;
                // Aid is the last resort: no shelter can help any more and the hit would all but finish the neighbourhood.
                bool tooLate = Deadline[sector] - Time < Lead;
                if ((tooLate || !shelterSaves) && Health[sector] <= hit + shelteredHit && Can(Relief, sector))
                { order = Relief; return true; }
            }
            int weakest = -1, coming = 0;
            for (int i = 0; i < 4; i++)
            {
                if (Deadline[i] >= 0 && !prepared[i]) coming++;
                if (Deadline[i] < 0 && Health[i] <= 100 - heal && (weakest < 0 || Health[i] < Health[weakest])) weakest = i;
            }
            for (int k = 0; k < launched.Length; k++) if (!launched[k]) coming++;
            // Repairs come out of what is left after every threat still due in this wave can be sheltered.
            if (weakest >= 0 && Health[weakest] <= 60 && Reserve >= RepairCost + coming * ShelterCost)
            { sector = weakest; order = Mend; return true; }
            sector = -1;
            return false;
        }

        public static int SectorAt(float yaw) => Mathf.FloorToInt((Mathf.Repeat(yaw, 360) + 45) / 90f) % 4;

        private bool Open(int i)
        {
            Refused = Refusal.None;
            if (i >= 0 && i < 4 && !Failed && !Passed) return true;
            Refused = Refusal.WaveOver;
            return false;
        }

        private bool Refuse(Refusal reason) { Refused = reason; return false; }
    }
}
