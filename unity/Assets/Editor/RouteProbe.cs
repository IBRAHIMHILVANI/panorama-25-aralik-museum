using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Sweeps the visitor's own capsule along the reviewed walking route and reports every
    /// place where solid geometry stands in the way, where the floor is missing, or where a
    /// step is taller than the visitor can climb. A floor under each sample is not enough:
    /// the body must also fit through.
    ///
    /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.RouteProbe.Run
    /// [-probeFrom 0] [-probeTo 9414]
    ///
    /// The approved story's five rope gates are saved with their blockers DISABLED, so the scan above never
    /// meets them. <see cref="ProveGates"/> is the inverse (the module): with all five blockers
    /// switched on, the capsule must be stopped at each gate's opening, by that gate's blocker, and nowhere
    /// else; the blockers are switched off again and nothing is saved.
    ///
    /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.RouteProbe.RunGates
    /// </summary>
    internal static class RouteProbe
    {
        private const float Radius = .28f, Height = 1.77f, Skin = .03f, Step = .25f;

        /// <summary>Colliders that stood in the way during the last scan, as "Type parent/…/name".</summary>
        internal static string[] LastBlockers = Array.Empty<string>();

        /// <summary>Every blocked segment of the last scan: the sample it starts at and the collider that stopped the capsule.</summary>
        internal static readonly List<(int sample, Collider collider)> LastStops = new();

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            for (int i = 0; i < 9; i++) EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{i:00}.unity", OpenSceneMode.Additive);
            Scan(Arg("-probeFrom", 0), Arg("-probeTo", int.MaxValue));
        }

        /// <summary>The inverse gate proof alone, on the scenes as generated (nothing is saved).</summary>
        public static void RunGates()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            for (int i = 0; i < 9; i++) EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{i:00}.unity", OpenSceneMode.Additive);
            Debug.Log(ProveGates());
        }

        /// <summary>Scans the scenes that are open now. Returns the number of blocked route segments. The report goes to Logs/<paramref name="reportFile"/>.</summary>
        internal static int Scan(int from = 0, int to = int.MaxValue, string reportFile = "route-probe.txt")
        {
            LastStops.Clear();
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            to = Mathf.Min(to, route.samples.Length - 1);
            Physics.SyncTransforms();
            // The visitor's own capsule and the guides are not obstacles of the building.
            int mask = Physics.DefaultRaycastLayers;
            var report = new StringBuilder();
            var blockers = new Dictionary<string, (int count, int first, int last)>();
            int blocked = 0, gaps = 0, tall = 0;
            float lastFloor = float.NaN;
            for (int i = from; i + 2 <= to; i += 2)
            {
                Vector3 a = route.samples[i].Eye, b = route.samples[i + 2].Eye;
                Vector3 feetA = a - Vector3.up * route.eyeHeight, feetB = b - Vector3.up * route.eyeHeight;
                if (!Physics.Raycast(a, Vector3.down, out var ground, route.eyeHeight + 1.2f, mask, QueryTriggerInteraction.Ignore))
                {
                    gaps++;
                    if (gaps <= 40) report.AppendLine($"NO FLOOR  sample {i} room {route.samples[i].room} at {a}");
                }
                else
                {
                    if (!float.IsNaN(lastFloor) && ground.point.y - lastFloor > Step + .02f)
                    {
                        tall++;
                        if (tall <= 40) report.AppendLine($"TALL STEP sample {i} room {route.samples[i].room}: +{ground.point.y - lastFloor:F2} m onto {Path(ground.collider)}");
                    }
                    lastFloor = ground.point.y;
                }
                Vector3 move = feetB - feetA;
                float length = move.magnitude;
                if (length < .01f) continue;
                // The lower sphere rides one step height above the floor, as the controller's does.
                Vector3 low = feetA + Vector3.up * (Radius + Step + Skin), high = feetA + Vector3.up * (Height - Radius);
                if (Physics.CapsuleCast(low, high, Radius, move / length, out var hit, length, mask, QueryTriggerInteraction.Ignore))
                {
                    blocked++;
                    string name = Path(hit.collider);
                    LastStops.Add((i, hit.collider));
                    blockers[name] = blockers.TryGetValue(name, out var seen) ? (seen.count + 1, seen.first, i) : (1, i, i);
                    if (blocked <= 60)
                        report.AppendLine($"BLOCKED   sample {i} room {route.samples[i].room} after {hit.distance:F2}/{length:F2} m by {name} (normal {hit.normal:F2}, enabled renderer {Shown(hit.collider)})");
                }
                else
                {
                    var inside = Physics.OverlapCapsule(low, high, Radius - .02f, mask, QueryTriggerInteraction.Ignore);
                    if (inside.Length > 0)
                    {
                        blocked++;
                        string name = Path(inside[0]);
                        LastStops.Add((i, inside[0]));
                        blockers[name] = blockers.TryGetValue(name, out var seen) ? (seen.count + 1, seen.first, i) : (1, i, i);
                        if (blocked <= 60) report.AppendLine($"INSIDE    sample {i} room {route.samples[i].room}: standing capsule overlaps {name} (enabled renderer {Shown(inside[0])})");
                    }
                }
            }
            LastBlockers = blockers.Keys.ToArray();
            report.AppendLine("--- obstacles by collider");
            foreach (var entry in blockers.OrderBy(e => e.Value.first))
                report.AppendLine($"{entry.Value.count,4}x samples {entry.Value.first}-{entry.Value.last}: {entry.Key}");
            report.AppendLine($"ROUTE PROBE {from}-{to}: {blocked} blocked segments, {gaps} samples without floor, {tall} steps taller than {Step} m.");
            string file = System.IO.Path.Combine(Directory.GetCurrentDirectory(), "Logs", reportFile);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
            File.WriteAllText(file, report.ToString());
            Debug.Log(report.ToString());
            return blocked;
        }

        /// <summary>How far along the route a stop may lie from a gate's opening samples: the capsule's radius,
        /// half the blocker's 0.25 m and one probed segment (0.18 m) reach that far, with a little to spare.</summary>
        private const float GateReach = .7f;

        /// <summary>
        /// THE INVERSE GATE PROOF, on the scenes that are open now (the nine halls). The five MuseumGate objects
        /// must exist once each (ids 0 to 4) with a blocker that is saved disabled. With all five blockers
        /// enabled the whole route is probed again: every stop must be made by one of the five blockers (the
        /// tram's passenger gate is excused, as in the passage check), within <see cref="GateReach"/> of that
        /// gate's opening samples (First to Last; the cinema door is crossed a second time on the way out,
        /// at the last samples of its range), and every opening must stop the capsule: six places, the cinema
        /// door twice and each other gate once. The blockers are disabled again in any case; nothing is saved.
        /// Throws InvalidDataException naming what failed; returns a summary.
        /// </summary>
        internal static string ProveGates()
        {
            var byId = new MuseumGate[Quest.GateCount];
            foreach (var gate in UnityEngine.Object.FindObjectsByType<MuseumGate>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Fail(gate.gate < 0 || gate.gate >= Quest.GateCount, $"a MuseumGate with id {gate.gate} ({Path(gate.transform)})");
                Fail(byId[gate.gate] != null, $"gate {(GateId)gate.gate} exists twice ({Path(byId[gate.gate] ? byId[gate.gate].transform : null)} and {Path(gate.transform)})");
                byId[gate.gate] = gate;
            }
            for (int g = 0; g < Quest.GateCount; g++)
            {
                Fail(!byId[g], $"gate {(GateId)g} is missing");
                Fail(!byId[g].blocker, $"gate {(GateId)g} has no blocker");
                Fail(byId[g].blocker.enabled, $"gate {(GateId)g}'s blocker is saved enabled: the passage check cannot see past it");
                Fail(!byId[g].blocker.gameObject.activeInHierarchy, $"gate {(GateId)g}'s blocker is on an inactive object: enabling it stops nothing");
            }

            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var along = new float[route.samples.Length];
            for (int i = 1; i < along.Length; i++) along[i] = along[i - 1] + Vector3.Distance(route.samples[i - 1].Eye, route.samples[i].Eye);

            var stops = new List<(int sample, Collider collider)>();
            try
            {
                for (int g = 0; g < Quest.GateCount; g++) byId[g].blocker.enabled = true;
                Physics.SyncTransforms();
                Scan(0, int.MaxValue, "route-probe-gates.txt");
                stops.AddRange(LastStops);
            }
            finally
            {
                for (int g = 0; g < Quest.GateCount; g++) if (byId[g] && byId[g].blocker) byId[g].blocker.enabled = false;
                Physics.SyncTransforms();
            }

            // Each stop belongs to one gate's opening and is made by that gate's own blocker.
            var places = new List<(int gate, int first, int last)>();
            foreach (var (sample, collider) in stops)
            {
                int owner = Array.FindIndex(byId, gate => gate.blocker == collider);
                if (owner < 0)
                {
                    Fail(!Path(collider).Contains("Passenger gate"), $"with the five blockers enabled the capsule is stopped at #{sample} by {Path(collider)}, which is not a gate");
                    continue;
                }
                var row = Quest.Gates[owner];
                float gap = Gap(along, sample, sample + 2, row.First, row.Last);
                if (row.Clear <= Quest.RouteEnd) gap = Mathf.Min(gap, Gap(along, sample, sample + 2, row.BehindTo - (row.Last - row.First), row.BehindTo));
                Fail(gap > GateReach, $"gate {row.Id}'s blocker stops the capsule at #{sample}, {gap:F2} m of route from its opening #{row.First}-#{row.Last}");
                if (places.Count > 0 && places[places.Count - 1].gate == owner && sample - places[places.Count - 1].last <= 6)
                    places[places.Count - 1] = (owner, places[places.Count - 1].first, sample);
                else places.Add((owner, sample, sample));
            }
            var text = new StringBuilder("Inverse gate proof: with the five blockers enabled the capsule is stopped at");
            for (int g = 0; g < Quest.GateCount; g++)
            {
                var row = Quest.Gates[g];
                int expected = row.Clear <= Quest.RouteEnd ? 2 : 1;
                int found = places.Count(p => p.gate == g);
                Fail(found != expected, $"gate {row.Id}'s blocker stops the capsule at {found} places of the route, not {expected}");
                foreach (var p in places.Where(p => p.gate == g)) text.Append($" #{p.first}-#{p.last + 2} ({row.Id})");
            }
            return text.Append($": {places.Count} places, each at its own gate's opening; the blockers are disabled again and nothing was saved.").ToString();
        }

        /// <summary>Metres of route between the probed segment from <paramref name="a"/> to <paramref name="b"/> and the samples <paramref name="from"/> to <paramref name="to"/> (0 when they overlap).</summary>
        private static float Gap(float[] along, int a, int b, int from, int to)
        {
            int last = along.Length - 1;
            a = Mathf.Clamp(a, 0, last); b = Mathf.Clamp(b, 0, last); from = Mathf.Clamp(from, 0, last); to = Mathf.Clamp(to, 0, last);
            if (b < from) return along[from] - along[b];
            if (a > to) return along[a] - along[to];
            return 0f;
        }

        private static void Fail(bool failed, string message)
        {
            if (failed) throw new InvalidDataException("Campaign verification: inverse gate proof: " + message);
        }

        private static string Path(Transform transform)
        {
            if (!transform) return "(none)";
            var parts = new List<string>();
            for (var t = transform; t; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return transform.gameObject.scene.name + ":" + string.Join("/", parts);
        }

        private static string Shown(Collider collider)
        {
            var renderer = collider.GetComponent<Renderer>();
            return renderer ? (renderer.enabled ? "yes" : "no (invisible)") : "none";
        }

        private static string Path(Collider collider)
        {
            var parts = new List<string>();
            for (var t = collider.transform; t; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return collider.GetType().Name + " " + string.Join("/", parts.Skip(Mathf.Max(0, parts.Count - 3)));
        }

        private static int Arg(string name, int fallback)
        {
            var all = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(all, name);
            return i >= 0 && i + 1 < all.Length && int.TryParse(all[i + 1], out int value) ? value : fallback;
        }
    }
}
