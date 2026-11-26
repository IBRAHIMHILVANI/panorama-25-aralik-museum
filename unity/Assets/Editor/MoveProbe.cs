using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// MOVE 25 Nov 2026 (the team, after playing on the iPhone: the stairs up to the panorama "broke" and he ended up off
    /// the path). Steps the game's own motor (VisitorMotor, the real CharacterController) and the game's own camera
    /// (VisitorCamera) with a fixed time step outside play mode, in the generated halls, and writes what happened:
    ///
    ///   climbs     every stair and ramp of the recorded route, found from the route itself: the colliders around it, then
    ///              the capsule driven up and down it at walking and running pace, on the line and beside it, with and
    ///              without jumping; how far above or below the route's floor it ever stood, what it stood on, whether
    ///              it got through
    ///   view       the shoulder camera following a walk up each climb: pictures, and every moment the line from the
    ///              figure to the lens crossed something drawn (a wall or ceiling the boom does not know about)
    ///   jumps      the whole route: at sample after sample, beside the line, a run toward each side and ahead, once walking
    ///              and once jumping; every place the capsule ended up standing higher than a kerb above the route's floor (and
    ///              on what), or fell off an edge, with a picture of the first case of each
    ///   route      the shoulder camera along the whole route: every drawn mesh without a collider that came between the
    ///              figure and the lens
    ///
    ///   edges      every climb of the route, at its head and at its foot, both ways: a walking and a running jump taken 0.3 m and
    ///              0.9 m before the edge; the least ground speed in the air (a jump the guard stops dead shows 0), the time in
    ///              the air, how far from the take-off and how much higher or lower it came down, and whether the drive then got
    ///              through (REPAIR 25 Nov 2026, after the review found running jumps stopping dead at stair edges)
    ///   stair      the panorama stair from above with the tracks of runs that once left it (stair_map_*.jpg)
    ///   steer      the one-thumb steering on flat ground: how the view follows a sideways push (steer.png)
    ///   hud        the play HUD drawn outside play on a phone (2556 x 1179) and a 16:9 screen, the stick at rest, walking,
    ///              running past its rim and holding the run on its mark (hud_*.jpg), and every overlap of two controls
    ///
    ///   bash Tools/unity_batch.sh move-probe AntepMuseum.Editor.MoveProbe.Run [-moveOnly climbs,view,jumps,route,edges,stair,steer,hud] [-moveTag move]
    /// Logs/move-probe.txt and Logs/look/move/&lt;tag&gt;/*.jpg.
    /// </summary>
    internal static class MoveProbe
    {
        private const float Step = 1f / 60f;
        private const float Kerb = .30f;            // standing higher than this above the route's floor is standing on something
        private const float Sunk = .50f;            // lower than this below it is under the floor or off a ledge
        private static string folder;

        private sealed class Climb { public int from, to, room; public float rise, run; public string name; }

        // The halls the game keeps open around the one the visitor is in (MuseumGame.SetRoom: the neighbours along the visit,
        // and the cinema beside the map hall). Every check runs with exactly those open: the halls share one world, and a hall
        // that is far away in the visit may reach under another (the station's ground plane runs under the panorama stair).
        private static readonly int[] Course = { 0, 1, 2, 8, 2, 3, 4, 5, 6, 7 };

        private sealed class Stage
        {
            public GameObject owner;
            public CharacterController body;
            public VisitorMotor motor;
            public VisitorCamera rig;
        }

        private static Stage Open(int room)
        {
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            int pos = Array.IndexOf(Course, room);
            var halls = new List<int>();
            for (int i = pos - 1; i <= pos + 1; i++) if (i >= 0 && i < Course.Length) halls.Add(Course[i]);
            if (room == 2 || room == 8) halls.Add(8);
            foreach (int hall in halls.Distinct()) EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{hall:00}.unity", OpenSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(main);
            // The tram stands at its stop with the doors open, as the game leaves it whenever the station is loaded (TramArrival.SkipArrival).
            foreach (var tram in Object.FindObjectsByType<TramArrival>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                T Field<T>(string name) => (T)typeof(TramArrival).GetField(name, Any).GetValue(tram);
                Field<Transform>("leftDoor").localPosition += Field<Vector3>("leftOpenOffset");
                Field<Transform>("rightDoor").localPosition += Field<Vector3>("rightOpenOffset");
                Field<Collider>("passageGate").enabled = false;
            }
            Physics.SyncTransforms();
            var owner = main.GetRootGameObjects().First(o => o.name == "Museum visitor");
            var body = owner.GetComponent<CharacterController>();
            body.enabled = true;
            return new Stage { owner = owner, body = body, motor = new VisitorMotor(body), rig = main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<VisitorCamera>(true)).First() };
        }

        public static void Run()
        {
            ShaderUtil.allowAsyncCompilation = false;
            string only = Arg("-moveOnly") ?? "climbs,view,jumps,route,edges,stair,steer,hud";
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "move", Arg("-moveTag") ?? "move");
            Directory.CreateDirectory(folder);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var report = new StringBuilder();
            var climbs = Climbs(route);
            report.AppendLine($"MOVE PROBE: {climbs.Count} climbs on the route: " + string.Join("; ", climbs.Select(c => $"{c.name} #{c.from}-#{c.to} hall {c.room}, {c.rise:+0.00;-0.00} m over {c.run:F1} m")));
            var jumps = new Dictionary<string, List<(string text, Vector3 from, Vector3 to, int room)>>();
            int tried = 0, onto = 0, under = 0, shot = 0;
            var crossed = new Dictionary<string, List<int>>();
            int moments = 0;
            try
            {
                bool halls = new[] { "climbs", "view", "jumps", "route", "edges", "stair" }.Any(only.Contains);
                for (int room = 0; room < 9 && halls; room++)
                {
                    var stage = Open(room);
                    foreach (var climb in climbs.Where(c => c.room == room))
                    {
                        if (only.Contains("climbs")) Drive(route, climb, stage.body, stage.motor, report);
                        if (only.Contains("view")) View(route, climb, stage.owner, stage.body, stage.motor, stage.rig, report);
                        if (only.Contains("edges")) Edges(route, climb, stage.body, stage.motor, report);
                    }
                    if (only.Contains("jumps")) Jumps(route, room, stage.body, stage.motor, jumps, ref tried, ref onto, ref under);
                    if (only.Contains("jumps")) Pictures(jumps, room, stage, ref shot);
                    if (only.Contains("route")) moments += RouteView(route, room, stage.owner, stage.body, stage.motor, stage.rig, crossed);
                    if (only.Contains("stair") && room == 7) StairMap(route, stage, report);
                }
                if (only.Contains("steer")) Steer(report);
                if (only.Contains("hud")) Hud(report);
                if (only.Contains("jumps"))
                {
                    report.AppendLine($"\n== jumps: {tried} runs of 1.6 s beside the route, half of them jumping every 0.55 s, each hall with the halls the game keeps open around it; " +
                        $"{onto} ended standing more than {Kerb:F2} m above the floor, {under} more than {Sunk:F2} m below it");
                    foreach (var (what, list) in jumps.OrderByDescending(p => p.Value.Count))
                        report.AppendLine($"  {list.Count,3}x {what}: " + string.Join(" | ", list.Take(10).Select(e => e.text)) + (list.Count > 10 ? $" | ... {list.Count - 10} more" : ""));
                }
                if (only.Contains("route"))
                    report.AppendLine($"\n== route view: {moments} moments of the shoulder camera along the route; drawn meshes without a collider between the figure and the lens: " +
                        (crossed.Count == 0 ? "none" : string.Join("; ", crossed.OrderByDescending(p => p.Value.Count).Select(p => $"{p.Key} {p.Value.Count}x near #{string.Join(",", p.Value.Distinct().Take(6))}"))));
            }
            finally
            {
                string file = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "move-probe.txt");
                File.WriteAllText(file, report.ToString());
                Debug.Log(report.ToString());
            }
        }

        /// <summary>Every stretch of the route that rises or falls more than 15 cm, with a short name.</summary>
        private static List<Climb> Climbs(MuseumRoute route)
        {
            var found = new List<Climb>();
            var s = route.samples;
            for (int i = 0; i < s.Length - 1;)
            {
                if (Mathf.Abs(s[i + 1].Eye.y - s[i].Eye.y) <= .005f) { i++; continue; }
                int j = i;
                while (j < s.Length - 1 && Mathf.Abs(s[j + 1].Eye.y - s[j].Eye.y) > .002f) j++;
                if (Mathf.Abs(s[j].Eye.y - s[i].Eye.y) > .15f)
                {
                    float run = 0f;
                    for (int k = i; k < j; k++) run += Flat(s[k + 1].Eye - s[k].Eye).magnitude;
                    found.Add(new Climb { from = i, to = j, room = s[i].room, rise = s[j].Eye.y - s[i].Eye.y, run = run, name = $"climb{found.Count}" });
                }
                i = j + 1;
            }
            return found;
        }

        // ------------------------------------------------------------------ driving the capsule

        /// <summary>One drive along the route: where the capsule went and what it stood on.</summary>
        private struct Outcome
        {
            public int reached;
            public float above, below, aside;
            public string stoodOn, worst;
            public bool stuck;
        }

        /// <summary>
        /// Drives the capsule along the route from <paramref name="from"/> toward <paramref name="to"/> (either direction), aiming
        /// <paramref name="offset"/> metres beside the line, as the game's walk test steers: forward stick toward a point 1.3 m ahead.
        /// </summary>
        private static Outcome Follow(MuseumRoute route, int from, int to, float offset, bool run, bool jump, CharacterController body, VisitorMotor motor, Action<float, float> frame = null)
        {
            var s = route.samples;
            int direction = to >= from ? 1 : -1;
            Vector3 Beside(int i)
            {
                int a = Mathf.Clamp(i - 6, 0, s.Length - 1), b = Mathf.Clamp(i + 6, 0, s.Length - 1);
                Vector3 along = Flat(s[b].Eye - s[a].Eye).normalized * direction;
                return s[i].Eye - Vector3.up * route.eyeHeight + Vector3.Cross(Vector3.up, along) * offset;
            }
            Vector3 start = Beside(from) + Vector3.up * .045f;
            Vector3 first = Flat(Beside(from + direction * 12) - start);
            motor.Teleport(start, Mathf.Atan2(first.x, first.z) * Mathf.Rad2Deg);
            Physics.SyncTransforms();
            var outcome = new Outcome { reached = from, stoodOn = "" };
            var stood = new HashSet<string>();
            int aim = from, best = from;
            float still = 0f, worstAbove = 0f;
            for (float t = 0f; t < 60f; t += Step)
            {
                Vector3 feet = body.transform.position;
                while (aim != to && Flat(Beside(aim) - feet).magnitude < 1.3f) aim += direction;
                if ((aim - best) * direction > 0) { best = aim; still = 0f; } else still += Step;
                if (aim == to && Flat(Beside(to) - feet).magnitude < .6f) break;
                if (still > 4f) { outcome.stuck = true; break; }
                Vector3 ahead = Flat(Beside(aim) - feet);
                float yaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
                if (jump && Mathf.Repeat(t, .7f) < Step) motor.Jump();
                motor.Tick(Vector2.up, run, yaw, false, Step);
                frame?.Invoke(t, yaw);
                feet = body.transform.position;
                // The route's floor nearest the feet, in three dimensions, among the samples of this drive and a little beyond.
                int lo = Mathf.Max(0, Mathf.Min(from, to) - 40), hi = Mathf.Min(s.Length - 1, Mathf.Max(from, to) + 40), near = lo;
                float nearest = float.MaxValue;
                for (int i = lo; i <= hi; i++)
                {
                    Vector3 d = s[i].Eye - Vector3.up * route.eyeHeight - feet;
                    float score = d.x * d.x + d.z * d.z + 4f * d.y * d.y;
                    if (score < nearest) { nearest = score; near = i; }
                }
                float floor = s[near].Eye.y - route.eyeHeight;
                float above = feet.y - floor, aside = Flat(s[near].Eye - feet).magnitude;
                if (motor.Grounded && above > outcome.above)
                {
                    outcome.above = above;
                    if (above > Kerb && above > worstAbove) { worstAbove = above; outcome.worst = $"{above:F2} m above #{near} at {feet:F2}"; }
                }
                outcome.below = Mathf.Min(outcome.below, above);
                outcome.aside = Mathf.Max(outcome.aside, aside);
                if (motor.Grounded && Physics.SphereCast(feet + Vector3.up * .4f, .2f, Vector3.down, out var ground, .6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    stood.Add(ground.collider.name);
            }
            outcome.reached = best;
            outcome.stoodOn = string.Join(", ", stood.OrderBy(n => n));
            return outcome;
        }

        private static void Drive(MuseumRoute route, Climb climb, CharacterController body, VisitorMotor motor, StringBuilder report)
        {
            report.AppendLine($"\n== {climb.name}: route #{climb.from}-#{climb.to}, hall {climb.room}, {climb.rise:+0.00;-0.00} m over {climb.run:F1} m");
            // What stands around it: every collider within 2 m of the climb's samples.
            var near = new Dictionary<Collider, int>();
            for (int i = climb.from; i <= climb.to; i += 3)
                foreach (var c in Physics.OverlapSphere(route.samples[i].Eye - Vector3.up * .8f, 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    near[c] = near.TryGetValue(c, out int n) ? n + 1 : 1;
            foreach (var (collider, _) in near.OrderBy(p => p.Key.name))
            {
                var r = collider.GetComponent<Renderer>();
                report.AppendLine($"  collider {collider.GetType().Name} {collider.name} ({collider.gameObject.scene.name}) bounds {collider.bounds.min:F2}..{collider.bounds.max:F2}{(r ? r.enabled ? ", drawn" : ", hidden" : ", no renderer")}");
            }
            int before = Mathf.Max(0, climb.from - 70), after = Mathf.Min(route.samples.Length - 1, climb.to + 50);
            foreach (bool up in new[] { true, false })
            foreach (bool run in new[] { false, true })
            foreach (bool jump in new[] { false, true })
            foreach (float offset in new[] { 0f, -.4f, .4f, -.8f, .8f })
            {
                var o = Follow(route, up ? before : after, up ? after : before, offset, run, jump, body, motor);
                bool through = o.reached == (up ? after : before);
                bool bad = !through || o.above > Kerb || o.below < -Sunk;
                report.AppendLine($"  {(bad ? "PROBLEM" : "ok     ")} {(up ? "along" : "back ")} {(run ? "run " : "walk")}{(jump ? "+jump" : "     ")} {offset:+0.0;-0.0;+0.0} m: " +
                    $"{(through ? "through" : o.stuck ? $"STUCK at #{o.reached}" : $"stopped at #{o.reached}")}, highest {o.above:F2} m and lowest {o.below:+0.00;-0.00} m against the route's floor, " +
                    $"at most {o.aside:F2} m from the line{(o.worst != null ? $" (worst: {o.worst})" : "")}; stood on {o.stoodOn}");
            }
        }

        /// <summary>
        /// Jumps at the two ends of a climb (see "edges" above). The drive comes 4 m along the route toward the edge, steering as
        /// the walk test steers, jumps once when it is <c>before</c> metres from the edge's route sample, and goes on 3 s more.
        /// </summary>
        private static void Edges(MuseumRoute route, Climb climb, CharacterController body, VisitorMotor motor, StringBuilder report)
        {
            var s = route.samples;
            report.AppendLine($"\n== {climb.name} edges: route #{climb.from}-#{climb.to}, hall {climb.room}, {climb.rise:+0.00;-0.00} m");
            foreach (bool head in new[] { true, false })
            foreach (bool run in new[] { false, true })
            foreach (float before in new[] { .3f, .9f })
            {
                // head: toward the climb's first sample along the route; otherwise back toward its last sample.
                int edge = head ? climb.from : climb.to, toward = head ? 1 : -1, start = edge;
                while (start - toward >= 0 && start - toward < s.Length && Flat(s[start - toward].Eye - s[edge].Eye).magnitude < 4f) start -= toward;
                int goal = Mathf.Clamp(edge + toward * 60, 0, s.Length - 1);
                Vector3 Floor(int i) => s[i].Eye - Vector3.up * route.eyeHeight;
                Vector3 first = Flat(Floor(start + toward * 6) - Floor(start));
                motor.Teleport(Floor(start) + Vector3.up * .045f, Mathf.Atan2(first.x, first.z) * Mathf.Rad2Deg);
                Physics.SyncTransforms();
                int aim = start, best = start;
                bool jumped = false, flying = false, landed = false, wall = false;
                float speedBefore = 0f, least = float.MaxValue, air = 0f, after = 0f, still = 0f;
                Vector3 takeOff = Vector3.zero, down = Vector3.zero;
                string end = "";
                for (float t = 0f; t < 20f; t += Step)
                {
                    Vector3 feet = body.transform.position;
                    while (aim != goal && Flat(Floor(aim) - feet).magnitude < 1.3f) aim += toward;
                    if ((aim - best) * toward > 0) { best = aim; still = 0f; } else still += Step;
                    if (still > 4f) { end = $"STUCK at #{best}"; break; }
                    if (aim == goal && Flat(Floor(goal) - feet).magnitude < .6f) { end = "through"; break; }
                    Vector3 ahead = Flat(Floor(aim) - feet);
                    float yaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
                    if (!jumped && Flat(Floor(edge) - feet).magnitude <= before && motor.Grounded)
                    {
                        motor.Jump();
                        jumped = true;
                        speedBefore = motor.PlanarSpeed;
                        takeOff = feet;
                    }
                    motor.Tick(Vector2.up, run, yaw, false, Step);
                    if (motor.InJump) { flying = true; air += Step; least = Mathf.Min(least, motor.PlanarSpeed); wall |= (body.collisionFlags & CollisionFlags.Sides) != 0; }
                    else if (flying && !landed) { landed = true; down = body.transform.position; }
                    if (landed && (after += Step) > 3f) { end = $"went on to #{best}"; break; }
                }
                if (end == "") end = $"timed out at #{best}";
                string jump = !flying ? "never jumped" :
                    $"speed before {speedBefore:F2} m/s, least in the air {least:F2} m/s, {air:F2} s in the air, came down {Flat(down - takeOff).magnitude:F2} m from the take-off, {down.y - takeOff.y:+0.00;-0.00} m{(wall ? ", touched a wall in the air" : "")}";
                bool bad = flying && (least < .5f * speedBefore || !landed) || end.StartsWith("STUCK");
                report.AppendLine($"  {(bad ? "PROBLEM" : "ok     ")} {(head ? "start, along" : "end, back  ")} {(run ? "run " : "walk")} jump {before:F1} m before: {jump}; then {end}");
            }
        }

        // ------------------------------------------------------------------ the camera on the climbs

        private static void View(MuseumRoute route, Climb climb, GameObject owner, CharacterController body, VisitorMotor motor, VisitorCamera rig, StringBuilder report)
        {
            var camera = rig.GetComponent<Camera>();
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(climb.room, RenderSettings.sun, camera);
            rig.SetThirdPerson(true);
            rig.ForceEyeView(false);
            rig.SetOpenAir(climb.room <= 1);
            rig.SetAisleFraming(climb.room == 8);
            var figure = owner.GetComponentsInChildren<Animator>(true).First(a => a.GetComponent<VisitorWalk>());
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            figure.Rebind();
            var walk = new SerializedObject(figure.GetComponent<VisitorWalk>());
            float walkSpeed = walk.FindProperty("gait.walkSpeed").floatValue, jogSpeed = walk.FindProperty("gait.jogSpeed").floatValue;
            var shots = new List<(Vector3 lens, Vector3 chest, float t)>();
            int before = Mathf.Max(0, climb.from - 70), after = Mathf.Min(route.samples.Length - 1, climb.to + 50);
            float nextShot = 0f;
            int pictures = 0;
            bool snapped = false;
            Follow(route, before, after, 0f, false, false, body, motor, (t, yaw) =>
            {
                rig.SetGait(motor.PlanarSpeed, 0f, motor.Running);
                rig.Aim(yaw, 8f, Step, !snapped);
                snapped = true;
                figure.SetFloat(VisitorMotion.Speed, VisitorWalk.BlendFor(motor.PlanarSpeed, walkSpeed, jogSpeed));
                figure.SetFloat(VisitorMotion.Cadence, 1.3f);
                figure.Update(Step);
                shots.Add((camera.transform.position, owner.transform.position + Vector3.up * 1.45f, t));
                if (t < nextShot) return;
                nextShot = t + .5f;
                foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) hall.Focus(camera.transform.position);
                foreach (var skin in figure.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { skin.forceMatrixRecalculationPerRender = true; skin.enabled = false; skin.enabled = true; }
                Save(camera, Path.Combine(folder, $"{climb.name}_view_{pictures++:00}.jpg"));
            });
            // Then every drawn mesh near the climb gets a temporary collider, and each recorded line from the chest to the lens
            // is tested against them: a hit is a wall, ceiling or tread between the player and the camera.
            var temporary = new List<Collider>();
            Bounds area = new Bounds(route.samples[climb.from].Eye, Vector3.one);
            for (int i = before; i <= after; i++) area.Encapsulate(route.samples[i].Eye);
            area.Expand(8f);
            foreach (var mesh in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!mesh.enabled || !mesh.bounds.Intersects(area) || mesh.GetComponent<Collider>()) continue;
                var filter = mesh.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                var added = mesh.gameObject.AddComponent<MeshCollider>();
                added.sharedMesh = filter.sharedMesh;
                temporary.Add(added);
            }
            Physics.SyncTransforms();
            // From either side: a wall whose faces look away from the stair still hides the figure.
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            var crossed = new Dictionary<string, (int count, float first)>();
            foreach (var (lens, chest, t) in shots)
            {
                var hits = Physics.RaycastAll(chest, (lens - chest).normalized, Vector3.Distance(chest, lens), Physics.AllLayers, QueryTriggerInteraction.Ignore)
                    .Where(h => !h.transform.IsChildOf(owner.transform)).ToArray();
                foreach (var hit in hits)
                {
                    var drawn = hit.collider.GetComponent<Renderer>();
                    if (!drawn || !drawn.enabled) continue;
                    string key = hit.collider.name + (temporary.Contains(hit.collider) ? " (drawn, no collider)" : " (drawn, has a collider)");
                    crossed[key] = crossed.TryGetValue(key, out var seen) ? (seen.count + 1, seen.first) : (1, t);
                }
            }
            Physics.queriesHitBackfaces = backfaces;
            foreach (var added in temporary) Object.DestroyImmediate(added);
            Physics.SyncTransforms();
            report.AppendLine($"\n== {climb.name} view: {shots.Count} frames of the shoulder camera walking it, {pictures} pictures; " +
                (crossed.Count == 0 ? "nothing drawn ever stood between the figure and the lens." :
                    "drawn geometry between the figure and the lens: " + string.Join("; ", crossed.OrderByDescending(p => p.Value.count).Select(p => $"{p.Key} in {p.Value.count} frames from {p.Value.first:F1} s"))));
        }

        // ------------------------------------------------------------------ jumping everywhere

        private static void Jumps(MuseumRoute route, int room, CharacterController body, VisitorMotor motor,
            Dictionary<string, List<(string text, Vector3 from, Vector3 to, int room)>> places, ref int tried, ref int onto, ref int under)
        {
            var s = route.samples;
            void Note(string what, string text, Vector3 from, Vector3 to, int hall)
            {
                if (!places.TryGetValue(what, out var list)) places[what] = list = new List<(string, Vector3, Vector3, int)>();
                list.Add((text, from, to, hall));
            }
            foreach (bool leap in new[] { false, true })
            for (int i = 20; i < s.Length - 20; i += 25)
            {
                if (s[i].room != room) continue;
                Vector3 along = Flat(s[i + 6].Eye - s[i - 6].Eye);
                if (along.sqrMagnitude < .01f) continue;
                along.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, along);
                Vector3 floor = s[i].Eye - Vector3.up * route.eyeHeight;
                foreach (float offset in new[] { -1.2f, -.6f, .6f, 1.2f })
                foreach (float turn in new[] { -90f, -45f, 45f, 90f, 0f })
                {
                    Vector3 start = floor + side * offset + Vector3.up * .045f;
                    if (Physics.CheckCapsule(start + Vector3.up * .33f, start + Vector3.up * 1.5f, .28f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                    if (!Physics.Raycast(start + Vector3.up * .3f, Vector3.down, out var ground, .7f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                    // Only starts on the route's own floor: a start beside a stair, a storey below or above it, is another walk.
                    if (Mathf.Abs(ground.point.y - floor.y) > .2f) continue;
                    float yaw = Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg + turn;
                    Vector3 from = ground.point + Vector3.up * .045f;
                    motor.Teleport(from, yaw);
                    Physics.SyncTransforms();
                    tried++;
                    float baseY = ground.point.y;
                    for (float t = 0f; t < 1.6f; t += Step)
                    {
                        if (leap && Mathf.Repeat(t, .55f) < Step) motor.Jump();
                        motor.Tick(Vector2.up, true, yaw, false, Step);
                    }
                    for (float t = 0f; t < .6f; t += Step) motor.Tick(Vector2.zero, false, yaw, false, Step);
                    Vector3 feet = body.transform.position;
                    float above = feet.y - baseY;
                    string how = $"#{i} hall {s[i].room} {offset:+0.0;-0.0} m turn {turn:+0;-0;0}";
                    // A run that ends on a ramp or a stair the route itself takes is a walk, not an escape.
                    bool onRoute = false;
                    for (int k = Mathf.Max(0, i - 160); k < Mathf.Min(s.Length, i + 160) && !onRoute; k += 2)
                        onRoute = Flat(s[k].Eye - feet).magnitude < 1.1f && Mathf.Abs(s[k].Eye.y - route.eyeHeight - feet.y) < .3f;
                    if (onRoute) continue;
                    if (above > Kerb && motor.Grounded)
                    {
                        onto++;
                        string on = Physics.SphereCast(feet + Vector3.up * .4f, .27f, Vector3.down, out var top, .7f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? top.collider.name : "nothing";
                        Note($"{(leap ? "jumping" : "walking")} ONTO {on}", $"{how}: {above:F2} m up at {feet:F1}", from, feet, s[i].room);
                    }
                    else if (feet.y < baseY - Sunk)
                    {
                        under++;
                        Note($"{(leap ? "jumping" : "walking")} OFF an edge in hall {s[i].room}", $"{how}: {feet.y - baseY:F1} m down at {feet:F1}", from, feet, s[i].room);
                    }
                }
            }
        }

        /// <summary>One picture of the first case of each kind found in this hall: from behind the start, looking at where the capsule ended up.</summary>
        private static void Pictures(Dictionary<string, List<(string text, Vector3 from, Vector3 to, int room)>> places, int room, Stage stage, ref int shot)
        {
            var camera = stage.rig.GetComponent<Camera>();
            foreach (var (what, list) in places)
            {
                var first = list.FirstOrDefault(e => e.room == room);
                if (first.text == null || list.IndexOf(first) != list.FindIndex(e => e.room == room) || list.Any(e => e.room < room)) continue;
                var (_, from, to, _) = first;
                Vector3 look = to - from; look.y = 0f;
                if (look.sqrMagnitude < .01f) look = Vector3.forward;
                Vector3 eye = from - look.normalized * 2.5f + Vector3.up * 2.2f;
                MuseumAtmosphere.Apply(room, RenderSettings.sun, camera);
                camera.fieldOfView = 70f;
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation((to.y < from.y - 2f ? from + look.normalized * 2f : to) - eye, Vector3.up));
                foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) hall.Focus(eye);
                stage.motor.Teleport(to.y < from.y - 2f ? from : to, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                Save(camera, Path.Combine(folder, $"jump_{shot:00}.jpg"));
                Debug.Log($"MOVE PROBE picture jump_{shot:00}.jpg: {what}, {first.text}");
                shot++;
            }
        }

        /// <summary>
        /// The shoulder camera along the whole route at walking pace: every drawn mesh without a collider that ever stands between
        /// the figure's chest and the lens, with the samples where it happens.
        /// </summary>
        private static int RouteView(MuseumRoute route, int room, GameObject owner, CharacterController body, VisitorMotor motor, VisitorCamera rig, Dictionary<string, List<int>> crossed)
        {
            rig.SetThirdPerson(true);
            rig.ForceEyeView(false);
            rig.SetOpenAir(room <= 1);
            rig.SetAisleFraming(room == 8);
            var s = route.samples;
            var lines = new List<(Vector3 chest, Vector3 lens, int sample)>();
            // The hall's own stretches of the route, driven in pieces (the tram ride is carried in the game, so the drive starts after it).
            for (int from = 300; from < s.Length - 60; from += 300)
            {
                if (s[from].room != room) continue;
                int to = from;
                while (to < Mathf.Min(s.Length - 30, from + 300) && s[to].room == room) to++;
                if (to - from < 20) continue;
                bool snapped = false;
                int near = from;
                Follow(route, from, to, 0f, false, false, body, motor, (t, yaw) =>
                {
                    rig.Aim(yaw, 8f, Step, !snapped);
                    snapped = true;
                    Vector3 feet = body.transform.position;
                    while (near < to && (s[near + 1].Eye - feet).sqrMagnitude < (s[near].Eye - feet).sqrMagnitude) near++;
                    if (Mathf.Repeat(t, .1f) < Step) lines.Add((feet + Vector3.up * 1.45f, rig.transform.position, near));
                });
            }
            var temporary = new List<Collider>();
            foreach (var mesh in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!mesh.enabled || mesh.GetComponent<Collider>()) continue;
                var filter = mesh.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh || filter.sharedMesh.vertexCount < 3) continue;
                var size = mesh.bounds.size;
                // Posts, rails and lamps thinner than the camera's own probe never stop it, and do not break the view either.
                if (size.x < .4f && size.z < .4f) continue;
                var added = mesh.gameObject.AddComponent<MeshCollider>();
                added.sharedMesh = filter.sharedMesh;
                temporary.Add(added);
            }
            Physics.SyncTransforms();
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            foreach (var (chest, lens, sample) in lines)
                foreach (var hit in Physics.RaycastAll(chest, (lens - chest).normalized, Vector3.Distance(chest, lens), Physics.AllLayers, QueryTriggerInteraction.Ignore))
                {
                    // Anything drawn: a mesh with no collider, or one whose collider the boom met only from behind.
                    var drawn = hit.collider.GetComponent<Renderer>();
                    if (hit.transform.IsChildOf(owner.transform) || !drawn || !drawn.enabled) continue;
                    string key = hit.collider.name + (temporary.Contains(hit.collider) ? "" : " (has a collider)");
                    if (!crossed.TryGetValue(key, out var at)) crossed[key] = at = new List<int>();
                    at.Add(sample);
                }
            Physics.queriesHitBackfaces = backfaces;
            foreach (var added in temporary) Object.DestroyImmediate(added);
            Physics.SyncTransforms();
            return lines.Count;
        }

        /// <summary>
        /// The panorama stair from above (orthographic, everything higher than 1 m above the stair's foot left out), with the
        /// route in blue and the capsule's track in red for the runs that left the stair; and the track's last moment from beside it.
        /// </summary>
        private static void StairMap(MuseumRoute route, Stage stage, StringBuilder report)
        {
            var s = route.samples;
            var marks = new List<GameObject>();
            GameObject Mark(Vector3 at, Color colour, float size)
            {
                var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(dot.GetComponent<Collider>());
                dot.transform.position = at; dot.transform.localScale = Vector3.one * size;
                var paint = new Material(Shader.Find("Universal Render Pipeline/Unlit")); paint.color = colour;
                dot.GetComponent<MeshRenderer>().sharedMaterial = paint;
                marks.Add(dot);
                return dot;
            }
            for (int i = 7700; i < 7960; i += 3) Mark(s[i].Eye - Vector3.up * route.eyeHeight + Vector3.up * .05f, Color.blue, .12f);
            var tracks = new List<List<Vector3>>();
            foreach (var (sample, offset, turn) in new[] { (7820, -.6f, -45f), (7820, -.6f, 0f), (7820, -.6f, 45f), (7820, -.6f, 90f), (7845, -.6f, -45f), (7870, -.6f, 0f) })
            {
                Vector3 along = Flat(s[sample + 6].Eye - s[sample - 6].Eye).normalized;
                Vector3 start = s[sample].Eye - Vector3.up * route.eyeHeight + Vector3.Cross(Vector3.up, along) * offset + Vector3.up * .045f;
                float yaw = Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg + turn;
                stage.motor.Teleport(start, yaw);
                Physics.SyncTransforms();
                var track = new List<Vector3>();
                for (float t = 0f; t < 2.2f; t += Step)
                {
                    stage.motor.Tick(t < 1.6f ? Vector2.up : Vector2.zero, true, yaw, false, Step);
                    track.Add(stage.body.transform.position);
                }
                tracks.Add(track);
                Vector3 end = track[track.Count - 1];
                report.AppendLine($"stair map: from #{sample} {offset:+0.0;-0.0} m turn {turn:+0;-0;0}: start {start:F2}, end {end:F2}, lowest {track.Min(p => p.y):F2}" +
                    (Physics.Raycast(end + Vector3.up * .3f, Vector3.down, out var under, 1f) ? $", standing on {under.collider.name}" : ", nothing under"));
                for (int k = 0; k < track.Count; k += 4) Mark(track[k] + Vector3.up * .06f, Color.Lerp(Color.yellow, Color.red, (float)k / track.Count), .1f);
            }
            var camera = stage.rig.GetComponent<Camera>();
            MuseumAtmosphere.Apply(7, RenderSettings.sun, camera);
            var hidden = new List<Renderer>();
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (r.enabled && r.bounds.min.y > -3.2f && !marks.Contains(r.gameObject)) { r.enabled = false; hidden.Add(r); }
            camera.orthographic = true; camera.orthographicSize = 6f;
            camera.transform.SetPositionAndRotation(new Vector3(29.5f, 20f, -15.5f), Quaternion.Euler(90f, 0f, 0f));
            Save(camera, Path.Combine(folder, "stair_map_low.jpg"), 900, 900);
            foreach (var r in hidden) r.enabled = true;
            hidden.Clear();
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (r.enabled && r.bounds.min.y > -1.2f && !marks.Contains(r.gameObject)) { r.enabled = false; hidden.Add(r); }
            Save(camera, Path.Combine(folder, "stair_map_mid.jpg"), 900, 900);
            foreach (var r in hidden) r.enabled = true;
            camera.orthographic = false;
            camera.fieldOfView = 75f;
            Vector3 last = tracks[0][tracks[0].Count - 1];
            camera.transform.SetPositionAndRotation(last + new Vector3(0f, 1.2f, 0f) - Flat(last - new Vector3(29.5f, 0f, -15.5f)).normalized * 1.5f, Quaternion.LookRotation(new Vector3(29.5f, last.y, -15.5f) - last + Vector3.down * .5f));
            Save(camera, Path.Combine(folder, "stair_exit.jpg"));
            foreach (var mark in marks) Object.DestroyImmediate(mark);
        }

        /// <summary>
        /// The one-thumb steering on open, flat ground: the game's motor, its turn of the view for a sideways push
        /// (MuseumGame.SteerFollow, eased as Walk eases it) and, for comparison, the rule it replaced (45 deg/s times the
        /// forward push from 0.2 to 0.6, after the look thumb rested 0.6 s and over 0.4 s more). For each push: how far the
        /// view turned, the steady turn and the curve the body walks, the largest change of turn in a frame; and a picture
        /// from above (Logs/look/move/tag/steer.png): the body's track, with the view's direction every half second.
        /// </summary>
        private static void Steer(StringBuilder report)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(20f, 1f, 20f);
            var owner = new GameObject("Steer probe", typeof(CharacterController));
            owner.layer = LayerMask.NameToLayer("Ignore Raycast");
            var body = owner.GetComponent<CharacterController>();
            body.height = 1.77f; body.radius = .28f;
            var motor = new VisitorMotor(body);
            Physics.SyncTransforms();
            const int size = 900; const float across = 36f;
            var map = new Texture2D(size, size, TextureFormat.RGB24, false);
            var paper = new Color32[size * size];
            for (int i = 0; i < paper.Length; i++) paper[i] = new Color32(28, 30, 32, 255);
            map.SetPixels32(paper);
            void Dot(Vector3 at, Color colour, int r)
            {
                int cx = Mathf.RoundToInt((at.x / across + .5f) * size), cy = Mathf.RoundToInt((at.z / across + .5f) * size);
                for (int x = -r; x <= r; x++) for (int y = -r; y <= r; y++)
                    if (x * x + y * y <= r * r && cx + x >= 0 && cx + x < size && cy + y >= 0 && cy + y < size) map.SetPixel(cx + x, cy + y, colour);
            }
            var pushes = new (string name, Func<float, Vector2> stick, bool run, Vector3 start)[]
            {
                ("full left, walking", t => new Vector2(-1f, 0f), false, new Vector3(-9f, 0f, -12f)),
                ("forward-left, walking", t => new Vector2(-.7f, .7f), false, new Vector3(-9f, 0f, 2f)),
                ("forward-left, running", t => new Vector2(-.7f, .7f), true, new Vector3(9f, 0f, -12f)),
                ("round a corner: forward-left 1.5 s, then ahead", t => t < 1.5f ? new Vector2(-.7f, .7f) : new Vector2(0f, 1f), false, new Vector3(9f, 0f, 4f)),
            };
            foreach (bool replaced in new[] { false, true })
            foreach (var (name, stick, run, start) in pushes)
            {
                motor.Teleport(start, 0f);
                Physics.SyncTransforms();
                float yaw = 0f, rate = 0f, idle = 0f, jerk = 0f, turned = 0f, steadyTurn = 0f, steadyPace = 0f;
                int steady = 0;
                for (float t = 0f; t < 6f; t += Step)
                {
                    Vector2 push = stick(t);
                    idle += Step;
                    float wanted = replaced
                        ? push.x * 45f * Mathf.InverseLerp(.2f, .6f, push.y) * Mathf.Clamp01((idle - .6f) / .4f) * (push.y > .2f ? 1f : 0f)
                        : MuseumGame.SteerFollow(push, motor.PlanarSpeed) * Mathf.Clamp01((idle - .25f) / .35f);
                    float before = rate;
                    rate = replaced ? wanted : Mathf.Lerp(wanted, rate, Mathf.Exp(-Step / .15f));   // Damped.Toward, as Walk eases it
                    jerk = Mathf.Max(jerk, Mathf.Abs(rate - before) / Step);
                    yaw += rate * Step;
                    turned += rate * Step;
                    motor.Tick(push, run, yaw, false, Step);
                    if (t > 3f) { steadyTurn += Mathf.Abs(rate); steadyPace += motor.PlanarSpeed; steady++; }
                    if (Mathf.Repeat(t, .05f) < Step) Dot(owner.transform.position, replaced ? new Color(.55f, .55f, .6f) : new Color(.95f, .7f, .25f), replaced ? 2 : 3);
                    if (!replaced && Mathf.Repeat(t, .5f) < Step)
                        for (float k = .2f; k < 1.6f; k += .06f) Dot(owner.transform.position + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * k, new Color(.35f, .75f, 1f), 1);
                }
                float turn = steady > 0 ? steadyTurn / steady : 0f, pace = steady > 0 ? steadyPace / steady : 0f;
                report.AppendLine($"steer {(replaced ? "before" : "now   ")} {name}: the view turned {turned:F0} deg in 6 s; after 3 s it turns {turn:F0} deg/s at {pace:F2} m/s" +
                    (turn > 1f ? $", a curve {pace / (turn * Mathf.Deg2Rad):F1} m across the radius" : ", a straight line") + $"; largest change of turn {jerk:F0} deg/s in a second");
            }
            map.Apply();
            File.WriteAllBytes(Path.Combine(folder, "steer.png"), map.EncodeToPNG());
            Object.DestroyImmediate(map);
        }

        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        private static void Hud(StringBuilder report)
        {
            var uiType = typeof(MuseumGame).Assembly.GetType("AntepMuseum.MuseumUI");
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            foreach (var (width, height) in new[] { (2556, 1179), (1920, 1080) })
            {
                uiType.GetField("ReviewScreen", Any).SetValue(null, new Vector2Int(width, height));
                var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum02.unity", OpenSceneMode.Additive);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(main);
                try
                {
                    var rig = new GameObject("HUD probe", typeof(Camera));
                    var camera = rig.GetComponent<Camera>();
                    camera.nearClipPlane = .06f; camera.farClipPlane = 460f; camera.fieldOfView = 52f; camera.aspect = (float)width / height;
                    var extra = camera.GetUniversalAdditionalCameraData();
                    extra.renderPostProcessing = true; extra.renderShadows = true;
                    MuseumAtmosphere.Apply(2, RenderSettings.sun, camera);
                    foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true))) if (other != camera) other.enabled = false;
                    var sample = route.samples[3600];
                    camera.transform.SetPositionAndRotation(sample.Eye + Vector3.up * .3f, Quaternion.LookRotation(sample.Look - sample.Eye, Vector3.up) * Quaternion.Euler(6f, 0f, 0f));
                    foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) hall.Focus(camera.transform.position);

                    var game = Object.FindFirstObjectByType<MuseumGame>(FindObjectsInactive.Include);
                    object ui = uiType.GetConstructors(Any).First().Invoke(new object[] { game });
                    object Get(string name) => uiType.GetField(name, Any).GetValue(ui);
                    object Call(string name, params object[] args) => uiType.GetMethods(Any).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ui, args);
                    var canvas = (Canvas)Get("canvas");
                    float unit = (float)Get("unit");
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = .5f;
                    var scaler = canvas.GetComponent<UnityEngine.UI.CanvasScaler>();
                    if (scaler) scaler.enabled = false;
                    canvas.scaleFactor = unit;
                    uiType.GetField("touchSeen", Any).SetValue(ui, true);
                    Call("ShowHud", true);
                    ((CanvasGroup)Get("hudGroup")).alpha = 1f;
                    ((CanvasGroup)Get("scrimGroup")).alpha = 1f;
                    Call("Location", "Harita salonu");
                    Call("Objective", "Haritadaki dört kapıyı bul");
                    Call("Interaction", "Haritayı incele");
                    var move = (ArchiveTouch)Get("move");
                    var events = Object.FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>();
                    var safe = (Rect)Get("safeRect");
                    Vector2 centre = new Vector2(safe.xMin + 126f, safe.yMin + 118f);
                    var finger = new UnityEngine.EventSystems.PointerEventData(events) { pointerId = 7, button = UnityEngine.EventSystems.PointerEventData.InputButton.Left };
                    void Settle()
                    {
                        for (int i = 0; i < 12; i++) Call("TickControls", 0f, .1f);
                    }
                    void Shoot(string state)
                    {
                        Settle();
                        Canvas.ForceUpdateCanvases();
                        Save(camera, Path.Combine(folder, $"hud_{width}x{height}_{state}.jpg"), width, height);
                        bool run = (bool)uiType.GetProperty("RunHeld", Any).GetValue(ui);
                        var output = (Vector2)uiType.GetProperty("Movement", Any).GetValue(ui);
                        report.AppendLine($"hud {width}x{height} {state}: stick {output.x:+0.00;-0.00} / {output.y:+0.00;-0.00}, thumb {move.Thumb.y:F2} travels up, runs {run}, " +
                            $"run mark shown {((CanvasGroup)Get("sprintGroup")).alpha:F2}, held {((RectTransform)Get("sprintLock")).gameObject.activeSelf}");
                    }
                    Shoot("rest");
                    void Thumb(Vector2 travels, bool down)
                    {
                        finger.position = (centre + travels * 50f) * unit;
                        if (down) move.OnPointerDown(finger); else move.OnDrag(finger);
                    }
                    Thumb(new Vector2(0f, .1f), true);
                    Thumb(new Vector2(.25f, .7f), false);
                    Shoot("walk");
                    Thumb(new Vector2(0f, 1.5f), false);
                    Call("Sprint", true);
                    Shoot("run");
                    Thumb(new Vector2(0f, 2.3f), false);
                    Shoot("run-held");
                    Thumb(new Vector2(-.6f, .4f), false);
                    Shoot("run-held-steering");
                    // REPAIR 25 Nov 2026: a held run goes on hands-free once the thumb lifts, and a new touch on the stick ends it.
                    move.OnPointerUp(finger);
                    Shoot("run-held-hands-free");
                    Thumb(new Vector2(0f, .1f), true);
                    Call("Sprint", false);
                    Shoot("touched-again");
                    Thumb(new Vector2(0f, 2.3f), false);
                    Call("Sprint", true);
                    Shoot("run-held-again");
                    Thumb(new Vector2(0f, -.5f), false);
                    Call("Sprint", false);
                    Shoot("pulled-back");
                    move.OnPointerUp(finger);
                    Shoot("released");
                    // A touch that lands on the mark itself runs while it stays there but holds nothing.
                    Thumb(new Vector2(0f, 2.35f), true);
                    Call("Sprint", true);
                    Shoot("landed-on-mark");
                    move.OnPointerUp(finger);
                    Call("Sprint", false);
                    Shoot("landed-on-mark-released");

                    // Every pair of visible controls whose boxes meet on the screen, in the screen's own pixels.
                    var measure = RenderTexture.GetTemporary(width, height, 24);
                    camera.targetTexture = measure;
                    var parts = new List<(string name, Rect box)>();
                    Rect Box(RectTransform r)
                    {
                        var corners = new Vector3[4];
                        r.GetWorldCorners(corners);
                        Vector2 a = camera.WorldToScreenPoint(corners[0]), b = camera.WorldToScreenPoint(corners[2]);
                        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
                    }
                    var hud = (RectTransform)Get("hud");
                    foreach (Transform child in hud)
                        if (child.gameObject.activeInHierarchy && child is RectTransform r && child.GetComponent<UnityEngine.UI.Graphic>()) parts.Add((child.name, Box(r)));
                    var stick = (RectTransform)Get("stickBase");
                    parts.Add(("Stick", Box(stick)));
                    parts.Add(("Run mark", Box((RectTransform)Get("sprintMark"))));
                    var meets = new List<string>();
                    for (int a = 0; a < parts.Count; a++)
                        for (int b = a + 1; b < parts.Count; b++)
                            if (parts[a].box.Overlaps(parts[b].box) && !(parts[a].name == "Stick" && parts[b].name == "Run mark") && !(parts[a].name == "Run mark" && parts[b].name == "Stick"))
                                meets.Add($"{parts[a].name} and {parts[b].name}");
                    report.AppendLine($"hud {width}x{height}: {parts.Count} controls on screen ({string.Join(", ", parts.Select(p => $"{p.name} {p.box.xMin:F0},{p.box.yMin:F0} {p.box.width:F0}x{p.box.height:F0}"))}); " +
                        (meets.Count == 0 ? "no two overlap." : "OVERLAP: " + string.Join("; ", meets)));
                    camera.targetTexture = null;
                    RenderTexture.ReleaseTemporary(measure);
                    Object.DestroyImmediate(canvas.gameObject);
                    Object.DestroyImmediate(rig);
                }
                finally { uiType.GetField("ReviewScreen", Any).SetValue(null, Vector2Int.zero); }
            }
        }

        // ------------------------------------------------------------------ helpers

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static void Save(Camera camera, string path, int width = 960, int height = 540)
        {
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            image.Apply();
            RenderTexture.active = before;
            camera.targetTexture = null;
            File.WriteAllBytes(path, image.EncodeToJPG(88));
            Object.DestroyImmediate(image);
            RenderTexture.ReleaseTemporary(target);
        }

        private static string Arg(string name)
        {
            var all = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(all, name);
            return i >= 0 && i + 1 < all.Length ? all[i + 1] : null;
        }
    }
}
