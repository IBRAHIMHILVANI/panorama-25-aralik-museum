using System;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// A review aid: with -antep-walk the visitor walks the whole reviewed route by itself,
    /// through the real controller and collisions, exactly as a player pushing the stick would.
    /// It answers one question a screenshot cannot: can the museum actually be walked from
    /// the tram to the last hall without meeting a wall.
    ///
    /// "Antep Museum.app/Contents/MacOS/..." -antep-walk [-antep-walk-to 9400] -logFile walk.log
    ///
    /// The log ends with "Antep walk test: OK ..." or "Antep walk test: STUCK at sample N ...".
    ///
    /// The walk is a free tour, so every rope gate of the approved story stands open there. That is
    /// asserted: a MuseumGate whose blocker is still enabled half a second after it was first seen so
    /// ends the test with "Antep walk test: GATE SHUT ..." (a hall that has just loaded shuts its gates in
    /// Awake and GatesApply opens them in the same load, so a single frame does not count).
    /// </summary>
    public sealed partial class MuseumGame
    {
        private bool walkTest;
        private int walkAim, walkGoal, walkBest;
        private float walkStalled, walkBegan = -1f, walkLaunch = -1f;
        private const float WalkReach = 1.3f;       // metres of route kept ahead of the body
        private const float WalkPatience = 6f;      // seconds without progress before the walk is called blocked
        private float walkGateCheck;                // next time the rope gates are looked at
        private readonly HashSet<MuseumGate> walkGatesShut = new(), walkGatesSeen = new();

        private void PrepareWalkTest()
        {
            var arguments = Environment.GetCommandLineArgs();
            if (Array.IndexOf(arguments, "-antep-walk") < 0) return;
            walkTest = true;
            walkGoal = route.samples.Length - 8;
            int limit = Array.IndexOf(arguments, "-antep-walk-to");
            if (limit >= 0 && limit + 1 < arguments.Length && int.TryParse(arguments[limit + 1], out int until))
                walkGoal = Mathf.Clamp(until, 0, route.samples.Length - 1);
            Application.runInBackground = true;
        }

        /// <summary>Starts a free tour from the tram once the title screen is up.</summary>
        private void WalkTestUpdate()
        {
            if (running || busy) return;
            if (walkLaunch < 0) { walkLaunch = Time.unscaledTime + 2.5f; return; }
            if (Time.unscaledTime < walkLaunch) return;
            walkLaunch = float.MaxValue;
            Begin(true);
        }

        /// <summary>Replaces the stick for this frame: forward, toward the next stretch of the route.</summary>
        private void WalkTestSteer(ref Vector2 stick, ref bool run)
        {
            if (walkBegan < 0) { walkBegan = Time.unscaledTime; walkAim = walkBest = stable; }
            Vector3 eye = transform.position + Vector3.up * route.eyeHeight;
            var samples = route.samples;
            // The aim point only ever moves forward along the recording, so pauses and places the
            // route visits twice cannot turn the walk round.
            while (walkAim < samples.Length - 1)
            {
                Vector3 gap = samples[walkAim].Eye - eye; gap.y = 0;
                if (gap.sqrMagnitude > WalkReach * WalkReach) break;
                walkAim++;
            }
            if (walkAim > walkBest) { walkBest = walkAim; walkStalled = 0; }
            else walkStalled += Time.unscaledDeltaTime;

            if (!WalkGatesOpen()) return;
            if (walkAim >= walkGoal)
            {
                Debug.Log($"Antep walk test: OK, walked to sample {walkAim} of {samples.Length - 1} in {Time.unscaledTime - walkBegan:F0} s; " +
                          $"{walkGatesSeen.Count} rope gates met, none shut.");
                walkTest = false;
                Application.Quit();
                return;
            }
            if (walkStalled > WalkPatience)
            {
                Debug.LogError($"Antep walk test: STUCK at sample {walkAim} (hall {samples[walkAim].room}), body at {transform.position}, aiming for {samples[walkAim].Eye}.");
                walkTest = false;
                Application.Quit();
                return;
            }
            Vector3 ahead = samples[walkAim].Eye - eye; ahead.y = 0;
            if (ahead.sqrMagnitude < 1e-4f) return;
            yaw = Quaternion.LookRotation(ahead).eulerAngles.y;
            pitch = 8f;
            stick = Vector2.up;
            run = currentRoom != 0 || stable >= NoRunBefore;
        }

        /// <summary>
        /// Twice a second: every MuseumGate of the loaded halls must have its blocker disabled in a free tour.
        /// A blocker found enabled at two looks in a row ends the test. False when the test has ended.
        /// </summary>
        private bool WalkGatesOpen()
        {
            if (Time.unscaledTime < walkGateCheck) return true;
            walkGateCheck = Time.unscaledTime + .5f;
            var shut = new List<MuseumGate>();
            foreach (var gate in FindObjectsByType<MuseumGate>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                walkGatesSeen.Add(gate);
                if (gate.blocker && gate.blocker.enabled) shut.Add(gate);
            }
            foreach (var gate in shut)
            {
                if (!walkGatesShut.Contains(gate)) continue;
                Debug.LogError($"Antep walk test: GATE SHUT: the rope gate {gate.name} (id {gate.gate}) keeps its blocker enabled in a free tour, " +
                               $"visitor at sample {stable} (hall {currentRoom}).");
                walkTest = false;
                Application.Quit();
                return false;
            }
            walkGatesShut.Clear();
            walkGatesShut.UnionWith(shut);
            return true;
        }
    }
}
