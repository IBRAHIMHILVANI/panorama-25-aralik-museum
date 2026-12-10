namespace AntepMuseum
{
    // Pure gate rules; MuseumGates.cs applies them to the scene.
    //
    // The property these rules keep (story specification C and L.gates), for every mask of open gates and every
    // route sample s, with a = Allowed(mask, s):
    // 1. Behind(mask, a) is false;
    // 2. a is not strictly between Stand and Clear of any closed gate;
    // 3. a <= s (a visitor is never moved forward);
    // 4. a == s exactly when s is not strictly between Stand and Clear of any closed gate;
    // 5. Allowed(mask, a) == a.
    // It holds because the table is in route order: the Stand of a gate lies before the Stand of every
    // later gate, and the only range that ends before the route does (the cinema's) ends before the
    // next gate's Stand. A new row must keep both, or the property has to be proved again.
    public static partial class Quest
    {
        /// <summary>
        /// True when <paramref name="sample"/> lies in or beyond a gate that <paramref name="gates"/> has not opened.
        /// Only the gate bits of <paramref name="gates"/> are read. Called for every candidate of the
        /// nearest-sample search (MuseumGame.FindRoute), so it stays a plain loop over the table.
        /// </summary>
        public static bool Behind(int gates, int sample)
        {
            for (int i = 0; i < Gates.Length; i++)
                if ((gates & 1 << i) == 0 && sample >= Gates[i].BehindFrom && sample <= Gates[i].BehindTo) return true;
            return false;
        }

        /// <summary>
        /// The sample itself, or the landing sample (Stand) of the first closed gate that it lies in, lies
        /// beyond, or lies closer to than two metres of route on either side. The last case keeps a body
        /// that is set down by a jump or a session start from being switched on inside the rope: the
        /// samples between Stand and the opening, and at the cinema those between the door and Clear.
        /// Every path that places the visitor on a sample goes through this. It never moves a sample forward.
        /// </summary>
        public static int Allowed(int gates, int sample)
        {
            for (int i = 0; i < Gates.Length; i++)
            {
                if ((gates & 1 << i) != 0) continue;
                var gate = Gates[i];
                if (sample > gate.Stand && sample < gate.Clear) return gate.Stand;
            }
            return sample;
        }

        /// <summary>True when the visitor holds what the gate asks for. An id outside the table unlocks nothing.</summary>
        public static bool Unlocks(Journey j, GateId id)
        {
            if (j == null || !GatesKnown(id)) return false;
            var gate = Gates[(int)id];
            return (j.items & gate.NeedItems) == gate.NeedItems && (j.steps & gate.NeedSteps) == gate.NeedSteps;
        }

        /// <summary>
        /// Opens a gate: the bit is set, its far side becomes the anchor and one kandil is relit.
        /// False, changing nothing, if it was open already or the visitor does not hold what it asks for:
        /// no scene can drop a rope early by calling this. An id outside the table is refused the same way.
        /// </summary>
        public static bool OpenGate(Journey j, GateId id)
        {
            // The range comes first: a shift by an id beyond the table would wrap onto another gate's bit.
            if (j == null || !GatesKnown(id) || Open(j, id) || !Unlocks(j, id)) return false;
            j.gates |= Bit(id);
            j.anchor = Gates[(int)id].Resume;
            Relight(j);
            return true;
        }

        /// <summary>The first gate in route order that is still closed, or -1.</summary>
        public static int FirstClosed(int gates)
        {
            for (int i = 0; i < Gates.Length; i++) if ((gates & 1 << i) == 0) return i;
            return -1;
        }

        /// <summary>True for an id that names a row of <see cref="Gates"/>.</summary>
        private static bool GatesKnown(GateId id) => (int)id >= 0 && (int)id < Gates.Length;
    }
}
