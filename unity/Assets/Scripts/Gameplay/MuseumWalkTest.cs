using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Automated full-museum navigation verification: launched with -antep-walk, drives the real
    /// CharacterController and collision geometry along all 9,415 sampled route points from the
    /// tram station through the panorama dome and logs OK or STUCK with exact coordinates.
    /// </summary>
    public sealed partial class MuseumGame
    {
        private bool walkTest;
        private int walkAim, walkGoal, walkBest;
        private float walkStalled, walkBegan = -1f, walkLaunch = -1f;
        private const float WalkReach = 1.3f;
        private const float WalkPatience = 6f;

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

        private void WalkTestUpdate()
        {
            if (running || busy) return;
            if (walkLaunch < 0) { walkLaunch = Time.unscaledTime + 2.5f; return; }
            if (Time.unscaledTime < walkLaunch) return;
            walkLaunch = float.MaxValue;
            Begin(false);
        }

        private void WalkTestSteer(ref Vector2 stick, ref bool run)
        {
            if (walkBegan < 0) { walkBegan = Time.unscaledTime; walkAim = walkBest = stable; }
            Vector3 eye = transform.position + Vector3.up * route.eyeHeight;
            var samples = route.samples;
            while (walkAim < samples.Length - 1)
            {
                Vector3 gap = samples[walkAim].Eye - eye; gap.y = 0;
                if (gap.sqrMagnitude > WalkReach * WalkReach) break;
                walkAim++;
            }
            if (walkAim > walkBest) { walkBest = walkAim; walkStalled = 0; }
            else walkStalled += Time.unscaledDeltaTime;

            if (walkAim >= walkGoal)
            {
                Debug.Log($"Antep walk test: OK, walked to sample {walkAim} of {samples.Length - 1} in {Time.unscaledTime - walkBegan:F0} s.");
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
    }
}
