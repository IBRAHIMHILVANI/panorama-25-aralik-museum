using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AntepMuseum.Editor
{
    // The strollers of every hall: who they are, and the
    // line each one strolls. A line is found, not drawn by hand: beside the visitor's own recorded route, on level
    // floor, where a body has room, clear of the people of the story, their sites and the rope gates, and away from the
    // other strollers. The points where there is something to look at within a few metres become the stops.
    //
    // The project has two people of today, the grandson and the attendant. Until visitors of their own are modelled the
    // strollers wear these two bodies in other clothes and hair (Tools/People/stroller_looks.py).
    internal static partial class CampaignScenes
    {
        private const string StrollerLooks = "Assets/Art/People/strollers";
        // (look, the role whose body it wears, height against that body)
        private static readonly (string look, int role, float tall)[] StrollerCast =
        {
            ("torun_a", 0, 1.00f), ("nermin_a", 7, 1.00f), ("torun_b", 0, .96f), ("nermin_b", 7, 1.03f), ("torun_c", 0, 1.03f), ("nermin_c", 7, .97f)
        };
        // How many stroll in each hall: none in the small diorama hall and none between the cinema's seat rows.
        private static readonly int[] StrollersIn = { 2, 2, 2, 2, 2, 1, 0, 2, 0 };
        private const float StrollStep = .8f;               // metres between two points of a line
        private const int StrollShortest = 9, StrollLongest = 20;      // points
        private const float StrollClear = 1.9f;             // metres kept from people, sites and gates
        private const float StrollApart = 3.2f;             // metres kept between two strollers' lines
        private const int StationAfter = 345;               // in hall 0 the route before this sample is the tram ride
        private const int StationDoor = 322;                // the route sample at the tram's door (MuseumGame.TramDoor)
        private const float StationNear = 45f;              // strollers at the stop keep within this of the door: nobody strolls out on the road junction

        private sealed class StrollLine
        {
            public List<Vector3> points = new List<Vector3>();
            public List<(int at, Vector3 sight, int worth)> looks = new List<(int, Vector3, int)>();
            public List<Vector3> outward = new List<Vector3>();     // for each point, the side away from the route
        }

        private static void BuildStrollers(Scene scene, int room)
        {
            int wanted = room >= 0 && room < StrollersIn.Length ? StrollersIn[room] : 0;
            if (wanted <= 0) return;
            Physics.SyncTransforms();
            var route = Walk();
            // The route's floor in this hall, strand by strand (a strand ends where the recording jumps), a point every StrollStep.
            var strands = new List<List<Vector3>>();
            List<Vector3> strand = null;
            Vector3 last = default;
            for (int i = 0; i < route.samples.Length; i++)
            {
                var sample = route.samples[i];
                if (sample.room != room || (room == 0 && i < StationAfter)) { strand = null; continue; }
                Vector3 floor = sample.Eye - Vector3.up * route.eyeHeight;
                if (strand == null || (floor - last).magnitude > 2.5f) { strand = new List<Vector3> { floor }; strands.Add(strand); last = floor; continue; }
                if ((floor - strand[strand.Count - 1]).magnitude >= StrollStep) strand.Add(floor);
                last = floor;
            }
            // Where nobody strolls: the people of the story, their sites, the gates.
            var keepOff = new List<Vector3>();
            foreach (var rootObject in scene.GetRootGameObjects())
            {
                foreach (var site in rootObject.GetComponentsInChildren<MuseumSite>(true))
                {
                    keepOff.Add(site.transform.position);
                    if (site.guide) keepOff.Add(site.guide.transform.position);
                }
                foreach (var gate in rootObject.GetComponentsInChildren<MuseumGate>(true)) keepOff.Add(gate.transform.position);
                foreach (var keeper in rootObject.GetComponentsInChildren<MuseumKeeper>(true)) keepOff.Add(keeper.figure ? keeper.figure.transform.position : keeper.transform.position);
            }
            bool Off(Vector3 point) => keepOff.Any(k => Mathf.Abs(k.y - point.y) < 2.2f && new Vector2(k.x - point.x, k.z - point.z).sqrMagnitude < StrollClear * StrollClear);

            var lines = new List<StrollLine>();
            foreach (var floor in strands)
            {
                if (floor.Count < StrollShortest) continue;
                foreach (float side in new[] { 1f, -1f })
                {
                    StrollLine line = null;
                    for (int i = 0; i + 1 < floor.Count; i++)
                    {
                        Vector3 along = floor[i + 1] - floor[i];
                        bool level = Mathf.Abs(along.y) < .05f;
                        along.y = 0f;
                        Vector3 right = Vector3.Cross(Vector3.up, along.normalized) * side;
                        Vector3? found = null;
                        if (level)
                            foreach (float aside in new[] { 1.15f, .85f })
                            {
                                Vector3 point = floor[i] + right * aside;
                                if (!Physics.Raycast(point + Vector3.up * .5f, Vector3.down, out var ground, 1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                                if (ground.normal.y < .93f || Mathf.Abs(ground.point.y - floor[i].y) > .07f) continue;
                                point = ground.point;
                                if (Physics.CheckCapsule(point + Vector3.up * .4f, point + Vector3.up * 1.6f, .36f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                                if (Off(point)) continue;
                                if (room == 0 && (point - (route.samples[StationDoor].Eye - Vector3.up * route.eyeHeight)).magnitude > StationNear) continue;
                                found = point;
                                break;
                            }
                        // A point joins the line only if a body can walk to it from the point before.
                        if (found is Vector3 next && line != null && line.points.Count > 0)
                        {
                            Vector3 from = line.points[line.points.Count - 1], way = next - from;
                            if (way.magnitude > StrollStep * 2.2f || Mathf.Abs(way.y) > .06f ||
                                Physics.CapsuleCast(from + Vector3.up * .4f, from + Vector3.up * 1.6f, .3f, way.normalized, way.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                                found = null;
                        }
                        if (found is Vector3 good)
                        {
                            if (line == null) { line = new StrollLine(); lines.Add(line); }
                            // Something to look at on the far side from the route: a wall, a case, a picture within a few metres.
                            if (Physics.Raycast(good + Vector3.up * 1.5f, right, out var seen, 4.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && seen.distance > .9f)
                            {
                                string name = seen.collider.name + " " + (seen.collider.transform.parent ? seen.collider.transform.parent.name : "");
                                int worth = new[] { "Photo", "Exhibit", "Painting", "Panorama", "Picture", "Showcase", "Vitrine", "Case", "Board", "Panel", "Map", "Relief", "Diorama" }.Any(name.Contains) ? 2 : 1;
                                Vector3 sight = seen.point;
                                sight.y = Mathf.Clamp(sight.y, good.y + 1.15f, good.y + 1.75f);
                                line.looks.Add((line.points.Count, sight, worth));
                            }
                            line.points.Add(good);
                            line.outward.Add(right);
                        }
                        else line = null;
                    }
                }
            }
            // The longest lines first, each well apart from the ones already taken.
            var taken = new List<StrollLine>();
            foreach (var line in lines.Where(l => l.points.Count >= StrollShortest).OrderByDescending(l => l.points.Count + 4 * l.looks.Count(k => k.worth > 1)))
            {
                if (taken.Count >= wanted) break;
                var kept = line;
                if (line.points.Count > StrollLongest)
                {
                    // The stretch with most to look at.
                    int best = 0, bestWorth = -1;
                    for (int from = 0; from + StrollLongest <= line.points.Count; from++)
                    {
                        int worth = line.looks.Where(k => k.at > from && k.at < from + StrollLongest - 1).Sum(k => k.worth);
                        if (worth > bestWorth) { bestWorth = worth; best = from; }
                    }
                    kept = new StrollLine { points = line.points.GetRange(best, StrollLongest), outward = line.outward.GetRange(best, StrollLongest),
                                            looks = line.looks.Where(k => k.at >= best && k.at < best + StrollLongest).Select(k => (k.at - best, k.sight, k.worth)).ToList() };
                }
                if (taken.Any(other => other.points.Any(a => kept.points.Any(b => Mathf.Abs(a.y - b.y) < 2f && new Vector2(a.x - b.x, a.z - b.z).sqrMagnitude < StrollApart * StrollApart)))) continue;
                taken.Add(kept);
            }

            var report = new List<string>();
            for (int k = 0; k < taken.Count; k++)
            {
                var line = taken[k];
                // The two bodies take turns (a hall of two has one of each), and the hall next door wears other clothes.
                bool first = (room + k) % 2 == 0;
                var wearers = StrollerCast.Where(c => c.role == (first ? StrollerCast[0].role : StrollerCast[1].role)).ToArray();
                var (look, role, tall) = wearers[(room + k / 2) % wearers.Length];
                var picture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{StrollerLooks}/{look}_color.jpg");
                if (!picture) { Debug.LogWarning($"Museum {room}: no picture for the stroller look {look}; that stroller is left out."); continue; }
                // Up to three stops, the best to look at first, at least three points apart, never at an end of the line.
                var stops = new List<(int at, Vector3 sight)>();
                foreach (var candidate in line.looks.Where(c => c.at > 0 && c.at < line.points.Count - 1).OrderByDescending(c => c.worth).ThenBy(c => Mathf.Abs(c.at - line.points.Count / 2)))
                {
                    if (stops.Count >= 3) break;
                    if (stops.Any(s => Mathf.Abs(s.at - candidate.at) < 3)) continue;
                    stops.Add((candidate.at, candidate.sight));
                }
                // Nothing near enough to look at (the open stop, the rail of the panorama): two pauses to look out, away from the route.
                if (stops.Count == 0)
                    foreach (int at in new[] { line.points.Count / 3, line.points.Count * 2 / 3 })
                        stops.Add((at, line.points[at] + line.outward[at] * 7f + Vector3.up * 1.45f));
                stops.Sort((a, b) => a.at.CompareTo(b.at));

                var holder = new GameObject($"Stroller {room}-{k} ({look})") { layer = LayerMask.NameToLayer("Ignore Raycast") };
                SceneManager.MoveGameObjectToScene(holder, scene);
                holder.transform.SetPositionAndRotation(line.points[0], Quaternion.LookRotation(Vector3.ProjectOnPlane(line.points[1] - line.points[0], Vector3.up), Vector3.up));
                var walk = CharacterCast.Add(holder.transform, role, true, 100 + room * 10 + k, walks: true);
                walk.transform.localScale *= tall;
                foreach (var skin in walk.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    string path = $"{Generated}/Stroller_{look}.mat";
                    var cloth = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (!cloth) { cloth = new Material(skin.sharedMaterial); AssetDatabase.CreateAsset(cloth, path); }
                    cloth.CopyPropertiesFromMaterial(skin.sharedMaterial);
                    if (cloth.HasProperty("_BaseMap")) cloth.SetTexture("_BaseMap", picture);
                    if (cloth.HasProperty("_MainTex")) cloth.SetTexture("_MainTex", picture);
                    EditorUtility.SetDirty(cloth);
                    skin.sharedMaterial = cloth;
                }
                // A body that moves: the visitor walks round it; the camera's boom and the game's probes pass it (its layer).
                var body = holder.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                var stroller = holder.AddComponent<MuseumStroller>();
                stroller.figure = walk;
                stroller.path = line.points.ToArray();
                stroller.stops = stops.Select(s => s.at).ToArray();
                stroller.sights = stops.Select(s => s.sight).ToArray();
                stroller.pace = .74f + .05f * ((room + k * 2) % 4);
                stroller.seed = room * 10 + k + 1;
                report.Add($"{look} {line.points.Count} points ({(line.points.Count - 1) * StrollStep:F0} m), {stops.Count} stops, from {line.points[0]:F1}");
            }
            Debug.Log($"Museum {room}: {report.Count} of {wanted} strollers" + (report.Count > 0 ? ": " + string.Join("; ", report) : "") +
                      $" ({lines.Count} free lines found beside the route, the longest {(lines.Count > 0 ? lines.Max(l => l.points.Count) : 0)} points).");
        }
    }
}
