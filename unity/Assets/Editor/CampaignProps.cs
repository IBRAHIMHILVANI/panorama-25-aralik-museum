using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    // Everything the approved story adds to a hall that is not a person:
    // the five rope gates, the three boxes and the dry alcoves of the stone room, blank plaques and
    // name plates (their words are written at run time: MuseumPlate), kandil flames, the 1920 sets
    // with young Halil, photo subjects, the CinemaFilm on the cinema screen, and the pictures handed
    // to the game. Sites are scene roots, not children of the hall root; a site created here gets its
    // route sample from StampSites, which runs right after this.
    //
    // PART A (first playable build): the gates (PropsGates, FitStoryProps, PropsFitGate, PropsSide,
    // PropsWallEdge, PropsJamb, PropsGateShape, PropsRope, PropsGatePlaque, PropsCrossings), the three
    // boxes (PropsBoxes, PropsBench, PropsTinBox) and the placeholder pictures (ConfigureStoryArt,
    // PropsArt, PropsPicture, PropsStill, PropsMarkPicture, PropsSeal, PropsCanvas).
    // PART B: kandil flames and name plates (PropsKeepers), the stone plaque (PropsStonePlaque), the dry
    // alcoves (PropsAlcoves), the four MuseumPast (PropsMoments, PropsHearth, PropsSealScene), the photo
    // subjects (PropsSubjects) and the CinemaFilm (PropsCinema).
    // Developer aid: PropsRun / PropsCheck / PropsProbe, run unattended through Tools/unity_queue.sh.
    //
    // Measured jambs (22 Nov, both halls open): cinema 0.96 m between the colliders that bound the door
    // (the jamb meshes have none: the right jamb is the edge of the front wall's door cut), archive entry
    // 3.96 m straight across the route (it crosses the mouth at about 18 degrees), archive exit 3.74 m,
    // diorama neck 1.73 m (a glass balustrade on its right, open above 1 m), tunnel 2.18 m.
    //
    // No words are baked into a scene here: every plate is blank brass whose forward axis points at
    // its reader. No Light is created: flames and lanterns are emissive renderers. The only colliders
    // are the gate blockers (saved disabled) and the capsule CharacterCast gives young Halil, who
    // stands in a set that is saved inactive.
    internal static partial class CampaignScenes
    {
        // =====================================================================================
        // The three entry points the generator calls.
        // =====================================================================================

        /// <summary>
        /// Called for every hall after its sites and guides exist and before the hall is lit and
        /// captured. Colliders created here must be clear of the walked route; a gate's blocker is
        /// saved disabled.
        /// </summary>
        private static void BuildStoryProps(Transform root, Room info)
        {
            // The guides PlaceGuide just stood up carry colliders the queries below must see.
            Physics.SyncTransforms();
            // Part A
            PropsGates(root, info);
            if (info.id == PropsStoneHall) PropsBoxes(root);
            // Part B
            PropsKeepers(root, info);
            if (info.id == PropsStoneHall)
            {
                PropsAlcoves(root);
                PropsStonePlaque(root);
            }
            PropsMoments(root, info);
            if (info.id == PropsPhotoHall) PropsSubjects(root);
            if (info.id == PropsCinemaHall) PropsCinema(root);
        }

        /// <summary>
        /// Called once after all nine hall scenes have been saved and before Memory.unity is built: work
        /// that needs two halls at once. A gate's opening is bounded by walls of the hall that holds the
        /// gate and of the next hall, so its blocker is measured and sized here, with both scenes open.
        /// Open the scenes additively, change, save the scene that holds the gate, close.
        /// </summary>
        private static void FitStoryProps()
        {
            // An empty scene stays open underneath, so both halls can be closed again.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (int hall in Quest.Gates.Select(g => g.Hall).Distinct())
            {
                int at = Array.IndexOf(PropsCourse, hall);
                if (at < 0 || at + 1 >= PropsCourse.Length) throw new InvalidDataException($"Story gates: hall {hall} has no next hall on the course.");
                int next = PropsCourse[at + 1];
                var own = EditorSceneManager.OpenScene(ScenePath(hall), OpenSceneMode.Additive);
                var beside = EditorSceneManager.OpenScene(ScenePath(next), OpenSceneMode.Additive);
                SceneManager.SetActiveScene(own);
                Physics.SyncTransforms();
                var gates = own.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumGate>(true)).ToArray();
                for (int g = 0; g < Quest.Gates.Length; g++)
                {
                    var row = Quest.Gates[g];
                    if (row.Hall != hall) continue;
                    var found = gates.Where(x => x.gate == g).ToArray();
                    if (found.Length != 1) throw new InvalidDataException($"Story gate {row.Id}: {found.Length} MuseumGate objects in hall {hall}, expected one.");
                    PropsFitGate(found[0], row);
                }
                EditorSceneManager.MarkSceneDirty(own);
                if (!EditorSceneManager.SaveScene(own)) throw new IOException("Story gates: could not save " + ScenePath(hall));
                EditorSceneManager.CloseScene(beside, true);
                EditorSceneManager.CloseScene(own, true);
            }
        }

        /// <summary>Called once while Memory.unity is built: load the stills, the seal and the box marks and pass them to MuseumGame.ConfigureStory.</summary>
        private static void ConfigureStoryArt(MuseumGame game)
        {
            var art = PropsArt();
            if (StoryScript.Film != null && StoryScript.Film.Length != art.Stills.Length)
                Debug.Log($"Story art: {art.Stills.Length} film stills for {StoryScript.Film.Length} film lines (the film shows a still only where one exists).");
            // Marks in box order: BoxLeft, BoxSeal, BoxRight. The seal box's mark is the seal itself.
            game.ConfigureStory(art.Stills, art.Seal, art.Marks);
            Debug.Log($"Story art: {art.Stills.Length} film stills, the seal and {art.Marks.Length} box marks handed to the game (" +
                      string.Join(", ", art.Marks.Select(AssetDatabase.GetAssetPath)) + ").");
        }

        // =====================================================================================
        // Shared numbers.
        // =====================================================================================

        private static int PropsStoneHall => Quest.Steps[(int)StepId.Box].Hall;           // 4: the Kastel floor
        private static int PropsPhotoHall => Quest.Steps[(int)StepId.BekirGive].Hall;     // 3: the archive
        private static int PropsCinemaHall => Quest.Steps[(int)StepId.Film].Hall;         // 8: the Sinevizyon
        /// <summary>The halls in the order the route walks them (MuseumGame.Course): a gate's next hall follows its own.</summary>
        private static readonly int[] PropsCourse = { 0, 1, 2, 8, 2, 3, 4, 5, 6, 7 };
        /// <summary>Width between the jambs used until FitStoryProps has measured both halls: cinema and archive entry as measured by the maps.</summary>
        private static readonly float[] PropsProvisionalWidth = { .74f, 3.83f, 3.7f, 3.7f, 3.7f };
        private static readonly float[] PropsJambHeights = { .3f, 1f, 1.7f };
        private const float PropsJambReach = 4f;            // how far a jamb ray looks to each side
        private const float PropsIntoWall = .15f;           // how far the blocker reaches into each wall beyond the farthest hit
        private const float PropsBlockerHeight = 1.9f, PropsBlockerSink = .05f, PropsBlockerThickness = .25f;
        /// <summary>The 1920 set of moment 4 stands within 2.5 m of this route sample (the foot of the five steps).</summary>
        private const int PropsSetSample = 6160;
        private const float PropsSetReach = 2.5f, PropsSetFromBoxes = 5f;
        private const float PropsCrateHeight = .44f;
        private const string PropsFilmFolder = "Assets/Art/Story/Film", PropsMarksFolder = "Assets/Art/Story/Marks";
        private const int PropsStillCount = 7;
        /// <summary>Mark files in box order: BoxLeft, BoxSeal, BoxRight.</summary>
        private static readonly string[] PropsMarkFiles = { "mark-left", "seal", "mark-right" };
        private const string PropsPlaqueName = "Plaque post", PropsRopePiece = "Rope piece", PropsStonePlaqueName = "Stone plaque";
        private const int PropsMask = Physics.DefaultRaycastLayers;
        private const QueryTriggerInteraction PropsSolid = QueryTriggerInteraction.Ignore;

        // =====================================================================================
        // PART A. The five gates.
        // =====================================================================================

        /// <summary>One MuseumGate per row of Quest.Gates whose hall is this one, with a provisional blocker.</summary>
        private static void PropsGates(Transform root, Room info)
        {
            for (int g = 0; g < Quest.Gates.Length; g++)
            {
                var row = Quest.Gates[g];
                if (row.Hall != info.id) continue;
                PropsOpening(row, out var centre, out var forward);
                var holder = new GameObject($"{row.Id} gate", typeof(MuseumGate));
                holder.transform.SetParent(root, false);
                holder.transform.SetPositionAndRotation(centre, Quaternion.LookRotation(forward, Vector3.up));
                var gate = holder.GetComponent<MuseumGate>();
                gate.gate = g;
                var blocker = new GameObject("Blocker", typeof(BoxCollider)).GetComponent<BoxCollider>();
                blocker.transform.SetParent(holder.transform, false);
                // Serialized DISABLED: the editor's passage check never meets it; the gate shuts itself in Awake.
                blocker.enabled = false;
                gate.blocker = blocker;
                var rope = new GameObject("Rope");
                rope.transform.SetParent(holder.transform, false);
                gate.rope = rope;
                float half = PropsProvisionalWidth[g] * .5f;
                PropsGateShape(gate, row, half, half, half, half, 0f, false);
            }
        }

        /// <summary>The middle of a gate's opening on the floor, and the direction the route crosses it.</summary>
        private static void PropsOpening(Quest.Gate row, out Vector3 centre, out Vector3 forward)
        {
            var route = Walk();
            Vector3 first = route.samples[row.First].Eye, last = route.samples[row.Last].Eye;
            centre = (first + last) * .5f - Vector3.up * route.eyeHeight;
            forward = last - first;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) { forward = route.samples[row.First].Look - first; forward.y = 0f; }
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            forward.Normalize();
        }

        /// <summary>
        /// Measures one gate with its hall and the next hall open: from the middle of the opening, rays to the
        /// left and to the right at 0.3, 1.0 and 1.7 m (PropsSide). The jamb of a side is the farthest of its
        /// hits; the blocker runs from jamb to jamb and 0.15 m into each wall. The rays first run straight
        /// across the route; only when that does not close both sides is the line turned, up to 45 degrees,
        /// and the narrowest line that closes both sides is taken (an opening crossed at a slant: the archive
        /// entry). A gate no line can close stops the generation. Then the blocker is proved to cut the route
        /// at its opening only.
        /// </summary>
        private static void PropsFitGate(MuseumGate gate, Quest.Gate row)
        {
            Transform holder = gate.transform;
            Vector3 centre = holder.position;
            float bestTurn = 0f, bestWidth = float.PositiveInfinity;
            PropsJambSide bestLeft = null, bestRight = null;
            string straight = null;
            foreach (float turn in PropsJambTurns)
            {
                var q = Quaternion.Euler(0f, turn, 0f);
                Vector3 across = q * holder.right, normal = q * holder.forward;
                var right = PropsSide(centre, across, normal);
                var left = PropsSide(centre, -across, normal);
                if (turn == 0f && !(left.Ok && right.Ok))
                    straight = string.Join(", ", left.Missing.Select(m => "left " + m).Concat(right.Missing.Select(m => "right " + m)));
                if (!left.Ok || !right.Ok) continue;
                float width = left.Far + right.Far;
                if (bestLeft != null && width >= bestWidth - .01f) continue;
                bestTurn = turn;
                bestWidth = width;
                bestLeft = left;
                bestRight = right;
                if (turn == 0f) break;      // straight across the route closes it: the line the specification asks for
            }
            if (bestLeft == null)
                throw new InvalidDataException($"Story gate {row.Id} (hall {row.Hall}, samples #{row.First}-#{row.Last}): no jamb within {PropsJambReach:F0} m " +
                                               $"{straight} straight across the route, and no line turned up to {PropsJambTurns.Max():F0} degrees closes both sides. " +
                                               "A gate that cannot be proved shut must not ship.");
            if (bestTurn != 0f)
                Debug.LogWarning($"Story gate {row.Id}: straight across the route there is no jamb ({straight}); the blocker is turned {bestTurn:+0;-0} degrees, " +
                                 "where both sides close.");
            foreach (var (side, name) in new[] { (bestLeft, "left"), (bestRight, "right") })
                if (side.OpenTop)
                    Debug.LogWarning($"Story gate {row.Id}: the {name} side is open above 1.0 m (a barrier hit at 0.3 and 1.0 m, none at 1.7 m: a balustrade). " +
                                     $"The visitor cannot climb it (step {PropsStep:F2} m, no jump); the blocker reaches its farthest hit plus {PropsIntoWall:F2} m.");
            PropsGateShape(gate, row, bestLeft.Far, bestRight.Far, bestLeft.Post, bestRight.Post, bestTurn, true);
            var box = (BoxCollider)gate.blocker;
            Debug.Log($"Story gate {row.Id}: {bestLeft.Far + bestRight.Far:F2} m between jambs (left {bestLeft.Far:F2}, right {bestRight.Far:F2}, turned {bestTurn:+0;-0} degrees); " +
                      $"blocker {box.size.x:F2} x {box.size.y:F2} x {box.size.z:F2} m, saved disabled in hall {row.Hall}. " +
                      $"Left: {string.Join("; ", bestLeft.Seen)}. Right: {string.Join("; ", bestRight.Seen)}.");
            PropsCrossings(gate, row);
        }

        /// <summary>What closes one side of an opening.</summary>
        private sealed class PropsJambSide
        {
            public float Far, Post;
            public bool Ok, OpenTop;
            public readonly List<string> Seen = new(), Missing = new();
        }

        /// <summary>Turns of the jamb line tried in order: straight across the route first, then 3, -3, 6, -6 ... 45, -45 degrees.</summary>
        private static readonly float[] PropsJambTurns = Enumerable.Range(0, 31).Select(i => (i + 1) / 2 * 3f * (i % 2 == 1 ? 1f : -1f)).ToArray();
        private const float PropsWallBand = .5f;     // how far either side of the gate line a wall edge is looked for
        private const float PropsStep = .25f;        // VisitorMotor.StepHeight: the visitor climbs nothing higher and never jumps

        /// <summary>
        /// One side of an opening along <paramref name="across"/>. First the specified ray at each of the three
        /// heights. A thin wall with a door cut in it and no jamb faces (the cinema: the jamb meshes carry no
        /// collider) gives a ray that runs inside the wall and meets nothing; when a side is missed at every
        /// height, its jamb is instead the first point along the line where the wall stands in the gate line
        /// (PropsWallEdge), and then all three heights must be found. A side whose rays hit at 0.3 and 1.0 m but
        /// not at 1.7 m is a balustrade (open above it): it closes the side, because the visitor cannot climb it.
        /// </summary>
        private static PropsJambSide PropsSide(Vector3 centre, Vector3 across, Vector3 normal)
        {
            var side = new PropsJambSide();
            var found = new float?[PropsJambHeights.Length];
            float post = float.PositiveInfinity;
            for (int k = 0; k < PropsJambHeights.Length; k++)
                if (PropsJamb(centre + Vector3.up * PropsJambHeights[k], across, out float d, out string name))
                {
                    found[k] = d;
                    side.Seen.Add($"{PropsJambHeights[k]:F1} m {d:F2} {name}");
                }
            bool wall = found.All(f => !f.HasValue);
            for (int k = 0; k < PropsJambHeights.Length; k++)
            {
                // The wall edge is the jamb only on a side the rays miss entirely; at 1.0 m it also places the posts.
                if (wall || k == 1)
                {
                    bool edge = PropsWallEdge(centre + Vector3.up * PropsJambHeights[k], across, normal, out float e, out string name);
                    if (wall && edge)
                    {
                        found[k] = e;
                        side.Seen.Add($"{PropsJambHeights[k]:F1} m {e:F2} {name} (wall edge)");
                    }
                    // The posts stand inside the nearest thing that bounds the opening, a door leaf included.
                    if (edge) post = Mathf.Min(post, e);
                }
                if (found[k].HasValue) post = Mathf.Min(post, found[k].Value);
            }
            for (int k = 0; k < PropsJambHeights.Length; k++)
                if (!found[k].HasValue) side.Missing.Add($"at {PropsJambHeights[k]:F1} m");
            side.OpenTop = !wall && found[0].HasValue && found[1].HasValue && !found[2].HasValue;
            side.Ok = found.All(f => f.HasValue) || side.OpenTop;
            side.Far = found.Where(f => f.HasValue).Select(f => f.Value).DefaultIfEmpty(0f).Max();
            side.Post = float.IsPositiveInfinity(post) ? side.Far : post;
            return side;
        }

        /// <summary>
        /// Walks out along <paramref name="across"/> from <paramref name="origin"/> in 2 cm steps and at each
        /// point looks along the route (<paramref name="normal"/>) through a band of 0.5 m either side of the gate
        /// line: the first point where something of the building stands in that band is the wall's edge.
        /// </summary>
        private static bool PropsWallEdge(Vector3 origin, Vector3 across, Vector3 normal, out float distance, out string name)
        {
            for (float s = .04f; s <= PropsJambReach; s += .02f)
            {
                Vector3 from = origin + across * s - normal * PropsWallBand;
                foreach (var hit in Physics.RaycastAll(from, normal, 2f * PropsWallBand, PropsMask, PropsSolid))
                {
                    if (PropsNotBuilding(hit.collider)) continue;
                    distance = s;
                    name = hit.collider.name;
                    return true;
                }
            }
            distance = 0f;
            name = null;
            return false;
        }

        /// <summary>The nearest solid surface along a ray, ignoring people, sites and the gates themselves.</summary>
        private static bool PropsJamb(Vector3 origin, Vector3 direction, out float distance, out string name)
        {
            distance = float.PositiveInfinity;
            name = null;
            foreach (var hit in Physics.RaycastAll(origin, direction, PropsJambReach, PropsMask, PropsSolid))
            {
                if (PropsNotBuilding(hit.collider) || hit.distance >= distance) continue;
                distance = hit.distance;
                name = hit.collider.name;
            }
            return name != null;
        }

        /// <summary>Colliders that are not part of the building: guides and figures, sites, gates.</summary>
        private static bool PropsNotBuilding(Collider collider) =>
            collider.GetComponentInParent<VisitorWalk>(true) || collider.GetComponentInParent<MuseumSite>(true) || collider.GetComponentInParent<MuseumGate>(true);

        /// <summary>
        /// Sizes the blocker along the jamb line (turned <paramref name="turn"/> degrees from straight across the
        /// route), stands the two rope posts just inside the jambs with the rope between them, and puts the
        /// plaque on its post beside the opening on the approach side. Parts that exist are moved, never
        /// replaced: the hall's lighting rig already holds the plaque lamp in its list of glows.
        /// <paramref name="final"/>: both halls are open (FitStoryProps), so a poor plaque place is worth a warning.
        /// </summary>
        private static void PropsGateShape(MuseumGate gate, Quest.Gate row, float farL, float farR, float nearL, float nearR, float turn, bool final)
        {
            Transform holder = gate.transform;
            var line = Quaternion.Euler(0f, turn, 0f);
            var blocker = gate.blocker as BoxCollider;
            if (!blocker)
            {
                blocker = new GameObject("Blocker", typeof(BoxCollider)).GetComponent<BoxCollider>();
                blocker.transform.SetParent(holder, false);
                gate.blocker = blocker;
            }
            blocker.enabled = false;
            blocker.isTrigger = false;
            blocker.transform.localPosition = line * new Vector3((farR - farL) * .5f, 0f, 0f);
            blocker.transform.localRotation = line;
            blocker.transform.localScale = Vector3.one;
            blocker.center = new Vector3(0f, (PropsBlockerHeight - PropsBlockerSink) * .5f, 0f);
            blocker.size = new Vector3(farL + farR + 2f * PropsIntoWall, PropsBlockerHeight + PropsBlockerSink, PropsBlockerThickness);

            if (!gate.rope)
            {
                var made = new GameObject("Rope");
                made.transform.SetParent(holder, false);
                gate.rope = made;
            }
            PropsRope(gate.rope.transform, nearL, nearR, line);
            PropsGatePlaque(gate, row, farL, farR, line, final);
        }

        /// <summary>Two brass stanchions just inside the jambs and a sagging velvet rope between them. No colliders.</summary>
        private static void PropsRope(Transform rope, float nearL, float nearR, Quaternion line)
        {
            rope.localPosition = Vector3.zero;
            rope.localRotation = line;
            var brass = PropsBrass();
            var velvet = PropsMaterial("Story_Velvet_Rope", new Color(.46f, .06f, .07f), .25f, 0f, true);
            float postL = nearL - Mathf.Min(.17f, nearL * .45f), postR = nearR - Mathf.Min(.17f, nearR * .45f);
            Transform Stanchion(string name, float lateral)
            {
                var post = rope.Find(name);
                if (!post)
                {
                    post = new GameObject(name).transform;
                    post.SetParent(rope, false);
                    PropsCylinder("Base", post, Vector3.zero, .12f, .03f, brass, false);
                    PropsCylinder("Shaft", post, Vector3.zero, .026f, .9f, brass, true);
                    PropsBall("Top", post, Vector3.up * .93f, Vector3.one * .075f, brass);
                }
                post.localPosition = new Vector3(lateral, 0f, 0f);
                post.localRotation = Quaternion.identity;
                return post;
            }
            var left = Stanchion("Post left", -postL);
            var right = Stanchion("Post right", postR);
            for (int i = rope.childCount - 1; i >= 0; i--)
                if (rope.GetChild(i).name == PropsRopePiece) Object.DestroyImmediate(rope.GetChild(i).gameObject);
            Vector3 a = left.position + Vector3.up * .86f + rope.right * .03f, b = right.position + Vector3.up * .86f - rope.right * .03f;
            float span = Vector3.Distance(a, b);
            if (span < .05f) return;
            float sag = Mathf.Min(.2f, .05f + .04f * span);
            int pieces = Mathf.Clamp(Mathf.CeilToInt(span / .3f), 3, 14);
            Vector3 previous = a;
            for (int k = 1; k <= pieces; k++)
            {
                float t = k / (float)pieces;
                Vector3 point = Vector3.Lerp(a, b, t) - Vector3.up * (sag * 4f * t * (1f - t));
                PropsRod(PropsRopePiece, rope, previous, point, .017f, velvet);
                previous = point;
            }
        }

        /// <summary>
        /// The plaque: a blank brass plate at 1.2 m on a post standing on the approach side of the opening,
        /// beside a jamb, off the walked line, its forward axis toward the gate's Stand sample. The lamp
        /// (red while shut, brass when open; MuseumGate paints it) sits on top of the post.
        /// </summary>
        private static void PropsGatePlaque(MuseumGate gate, Quest.Gate row, float farL, float farR, Quaternion line, bool final)
        {
            Transform holder = gate.transform;
            Vector3 centre = holder.position, forward = holder.rotation * line * Vector3.forward, right = holder.rotation * line * Vector3.right;
            Vector3 stand = PropsFeet(row.Stand);
            var tries = new List<Vector3>();
            foreach (float back in new[] { .55f, .8f, 1.1f })
                foreach (float side in new[] { farR + .35f, -(farL + .35f), farR + .6f, -(farL + .6f) })
                    tries.Add(centre - forward * back + right * side);
            // A wide opening may hold its plaque just inside a jamb, still out of the walked line.
            foreach (float back in new[] { .6f, .9f })
            {
                if (farR > .8f) tries.Add(centre - forward * back + right * (farR - .3f));
                if (farL > .8f) tries.Add(centre - forward * back - right * (farL - .3f));
            }
            Vector3 chosen = new Vector3(tries[0].x, centre.y, tries[0].z);
            int quality = -1;
            foreach (var spot in tries)
            {
                if (!PropsFloor(spot, centre.y, .3f, out var floor)) continue;
                int q = 1;
                if (!Physics.CheckBox(floor + Vector3.up * .72f, new Vector3(.25f, .64f, .09f), PropsFacing(floor, stand), PropsMask, PropsSolid)) q++;
                if (!OnWalk(floor, .7f)) q++;
                if (q > quality) { quality = q; chosen = floor; }
                if (q == 3) break;
            }
            // Before FitStoryProps only one hall is open, so the floor on the far side of a hall boundary is missing.
            if (quality < 3 && final)
                Debug.LogWarning($"Story gate {row.Id}: no plaque place is both clear and off the walked line (best {quality} of 3); the plaque stands at {chosen}.");

            var post = holder.Find(PropsPlaqueName);
            if (!post)
            {
                var brass = PropsBrass();
                post = new GameObject(PropsPlaqueName).transform;
                post.SetParent(holder, false);
                PropsCylinder("Base", post, Vector3.zero, .11f, .025f, brass, false);
                PropsCylinder("Post", post, Vector3.zero, .022f, 1.3f, brass, true);
                var plaque = PropsPlate("Plaque", post, new Vector3(0f, 1.2f, .034f), Quaternion.identity, new Vector2(.44f, .15f), .012f, brass, true);
                var lampMaterial = PropsMaterial($"Story_Gate_{row.Id}_Lamp_Glass", new Color(.78f, .16f, .12f), .6f, 0f, false, new Color(.78f, .16f, .12f) * 2.2f);
                var lamp = PropsBall("Lamp", post, Vector3.up * 1.335f, Vector3.one * .06f, lampMaterial);
                gate.plaque = plaque;
                gate.lamp = lamp.GetComponent<Renderer>();
            }
            post.SetPositionAndRotation(chosen, PropsFacing(chosen, stand));
            // The lettered area of the 0.44 x 0.15 m plate.
            gate.plaqueSize = new Vector2(.40f, .12f);
        }

        /// <summary>
        /// The route may meet a gate's blocker only where it walks through the opening (the cinema door twice:
        /// in and out). A meeting in front of the gate, outside the stretch the gate closes, would shut a part
        /// of the route the visitor must reach: the generation stops. One beyond the gate is harmless in play
        /// (nobody stands there while it is shut) but is reported, because the inverse passage proof counts
        /// it. A body set down at the gate's Stand or Resume sample must not touch the blocker either.
        /// </summary>
        private static void PropsCrossings(MuseumGate gate, Quest.Gate row)
        {
            var route = Walk();
            var box = (BoxCollider)gate.blocker;
            Vector3 middle = box.transform.TransformPoint(box.center);
            Quaternion inverse = Quaternion.Inverse(box.transform.rotation);
            Vector3 half = box.size * .5f;
            bool Touches(int sample)
            {
                Vector3 feet = PropsFeet(sample);
                for (int k = 0; k <= 8; k++)
                {
                    Vector3 local = inverse * (feet + Vector3.up * Mathf.Lerp(.56f, 1.49f, k / 8f) - middle);
                    var outside = new Vector3(Mathf.Max(0f, Mathf.Abs(local.x) - half.x), Mathf.Max(0f, Mathf.Abs(local.y) - half.y), Mathf.Max(0f, Mathf.Abs(local.z) - half.z));
                    if (outside.magnitude < .28f) return true;
                }
                return false;
            }
            var runs = new List<(int from, int to)>();
            int start = -1, last = -10;
            for (int i = 0; i < route.samples.Length; i++)
            {
                Vector3 feet = PropsFeet(i);
                bool near = Mathf.Abs(feet.y - middle.y) < 3f && new Vector2(feet.x - middle.x, feet.z - middle.z).sqrMagnitude < 64f;
                if (!near || !Touches(i)) continue;
                if (i - last > 3)
                {
                    if (start >= 0) runs.Add((start, last));
                    start = i;
                }
                last = i;
            }
            if (start >= 0) runs.Add((start, last));
            int width = row.Last - row.First;
            bool InPass((int from, int to) r) => r.to >= row.First - 12 && r.from <= row.Last + 12;
            bool OutPass((int from, int to) r) => row.Clear <= Quest.RouteEnd && r.to >= row.BehindTo - width - 12 && r.from <= row.BehindTo + 12;
            bool Beyond((int from, int to) r) => r.from >= row.BehindFrom && r.to <= row.BehindTo;
            if (!runs.Any(r => r.from <= row.Last && r.to >= row.First))
                throw new InvalidDataException($"Story gate {row.Id}: its blocker does not cross the route between #{row.First} and #{row.Last}.");
            var stray = runs.Where(r => !InPass(r) && !OutPass(r)).ToArray();
            var harmful = stray.Where(r => !Beyond(r)).ToArray();
            if (harmful.Length > 0)
                throw new InvalidDataException($"Story gate {row.Id}: its blocker would also close the route at " +
                                               string.Join(", ", harmful.Select(r => $"#{r.from}-#{r.to}")) + ".");
            if (stray.Length > 0)
                Debug.LogWarning($"Story gate {row.Id}: the shut blocker also meets the route beyond the gate at " + string.Join(", ", stray.Select(r => $"#{r.from}-#{r.to}")) +
                                 " (harmless in play; the inverse passage proof will count it).");
            if (Touches(row.Stand) || row.Resume < route.samples.Length && Touches(row.Resume))
                throw new InvalidDataException($"Story gate {row.Id}: a visitor set down at #{row.Stand} or #{row.Resume} would stand in the blocker.");
            Debug.Log($"Story gate {row.Id}: the shut blocker meets the route at " + string.Join(", ", runs.Select(r => $"#{r.from}-#{r.to}")) + ".");
        }

        // =====================================================================================
        // PART A. The three boxes of the stone room.
        // =====================================================================================

        /// <summary>
        /// BoxLeft, BoxSeal and BoxRight on the benches Quest.BoxBenches names (alcoves 2, 3 and 4): alike in
        /// everything but the mark on the lid. Each carries a MuseumBox and, on the same object, its Spot site.
        /// Nothing stands on the first bench (the alcove with the photograph of real children).
        /// </summary>
        private static void PropsBoxes(Transform root)
        {
            var art = PropsArt();
            var tin = PropsTin();
            for (int i = 0; i < 3; i++)
            {
                var spot = (SpotId)((int)SpotId.BoxLeft + i);
                var bench = PropsBench(root, Quest.Benches[Quest.BoxBenches[i]]);
                var mark = PropsMaterial($"Story_Mark_{spot}", new Color(.82f, .82f, .82f), .25f, 0f, false, Color.white * .3f, art.Marks[i]);
                // two boxes share the second alcove's bench (Quest.BoxBenches), each to one side of its middle.
                float shift = i < Quest.BoxShift.Length ? Quest.BoxShift[i] : 0f;
                Vector3 foot = bench.top + Vector3.Cross(Vector3.up, -bench.front) * shift;
                var made = PropsTinBox($"Tin box · {spot}", root, foot, bench.front, tin, mark);
                var site = made.box.AddComponent<MuseumSite>();
                site.room = PropsStoneHall;
                site.action = SiteAction.Spot;
                site.number = (int)spot;
                site.title = StoryScript.Spots[(int)spot].Label;
                var component = made.box.AddComponent<MuseumBox>();
                component.spot = (int)spot;
                component.lid = made.lid;
                component.mark = made.mark;
                Debug.Log($"Story box {spot}: on bench {Quest.BoxBenches[i] + 1} at {foot}, facing {bench.front}, mark {AssetDatabase.GetAssetPath(art.Marks[i])}.");
            }
        }

        /// <summary>A bench of Quest.Benches as the model has it: the middle of its top, the way it faces the room, half its depth.</summary>
        private static (Vector3 top, Vector3 front, float halfDepth) PropsBench(Transform root, Vector3 near)
        {
            Bounds? best = null;
            float bestDistance = float.PositiveInfinity;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.name.StartsWith("Kastel_Bench", StringComparison.Ordinal)) continue;
                var b = renderer.bounds;
                float d = new Vector2(b.center.x - near.x, b.center.z - near.z).magnitude;
                if (d < bestDistance && d < 1.2f && b.size.sqrMagnitude > .01f) { bestDistance = d; best = b; }
            }
            if (!best.HasValue) Debug.LogWarning($"Story props: no Kastel bench found near {near}; using the measured numbers.");
            var bounds = best ?? new Bounds(near - Vector3.up * .23f, new Vector3(1.6f, .46f, .5f));
            // The bench's short side faces the room: the side toward the nearest walked sample on the stone floor.
            Vector3 toward = PropsNearestFeet(bounds.center, near.y - .46f) - bounds.center;
            bool alongX = bounds.size.x >= bounds.size.z;
            Vector3 front = alongX ? new Vector3(0f, 0f, toward.z >= 0f ? 1f : -1f) : new Vector3(toward.x >= 0f ? 1f : -1f, 0f, 0f);
            float halfDepth = (alongX ? bounds.size.z : bounds.size.x) * .5f;
            return (new Vector3(bounds.center.x, bounds.max.y, bounds.center.z), front, halfDepth);
        }

        /// <summary>
        /// A closed tin box of 0.34 x 0.20 x 0.24 m standing on <paramref name="foot"/>, its front toward
        /// <paramref name="front"/>: a body with three small lock plates, and a lid pivoted on its back edge
        /// carrying the mark (a picture on a quad, read upright from the front). No colliders.
        /// </summary>
        private static (GameObject box, Transform lid, Renderer mark) PropsTinBox(string name, Transform parent, Vector3 foot, Vector3 front, Material tin, Material mark)
        {
            const float width = .34f, height = .20f, depth = .24f, lidHeight = .035f;
            const float body = height - lidHeight;
            var box = new GameObject(name);
            box.transform.SetParent(parent, false);
            box.transform.SetPositionAndRotation(foot + Vector3.up * .002f, Quaternion.LookRotation(front, Vector3.up));
            var iron = PropsIron();
            var brass = PropsBrass();
            PropsBlock("Body", box.transform, new Vector3(0f, body * .5f, 0f), Quaternion.identity, new Vector3(width, body, depth), tin, false);
            // Three locks across the front: the three keys go in one after another.
            for (int k = -1; k <= 1; k++)
            {
                PropsBlock("Lock plate", box.transform, new Vector3(k * .085f, body * .55f, depth * .5f + .003f), Quaternion.identity, new Vector3(.038f, .05f, .006f), brass, false);
                PropsBlock("Keyhole", box.transform, new Vector3(k * .085f, body * .5f, depth * .5f + .0065f), Quaternion.identity, new Vector3(.007f, .018f, .002f), iron, false);
            }
            var lid = new GameObject("Lid").transform;
            lid.SetParent(box.transform, false);
            lid.localPosition = new Vector3(0f, body, -depth * .5f);    // the hinge: the back edge of the body
            lid.localRotation = Quaternion.identity;
            PropsBlock("Lid plate", lid, new Vector3(0f, lidHeight * .5f, depth * .5f), Quaternion.identity, new Vector3(width + .012f, lidHeight, depth + .012f), tin, false);
            // The quad faces up; the top of the picture points to the back of the box, so it reads upright from the front.
            var picture = PropsPart(PrimitiveType.Quad, "Mark", lid, new Vector3(0f, lidHeight + .0015f, depth * .5f), Quaternion.LookRotation(Vector3.down, Vector3.back),
                new Vector3(.17f, .17f, 1f), mark, false, false);
            return (box, lid, picture.GetComponent<Renderer>());
        }

        // =====================================================================================
        // PART A. Placeholder pictures.
        // =====================================================================================

        private sealed class PropsPictures
        {
            public Texture2D[] Stills;
            public Texture2D Seal;
            public Texture2D[] Marks;
            public bool Whole => Seal && Stills.All(s => s) && Marks.All(m => m);
        }

        private static PropsPictures propsPictures;

        /// <summary>
        /// The film stills (Assets/Art/Story/Film/still01.png to still07.png, one per film line) and the marks
        /// (Assets/Art/Story/Marks/seal.png, mark-left.png, mark-right.png). A missing file is drawn here as a
        /// clearly temporary picture; an existing one is never written over, so replacing a picture is
        /// dropping a file of the same name.
        /// </summary>
        private static PropsPictures PropsArt()
        {
            if (propsPictures != null && propsPictures.Whole) return propsPictures;
            PropsFolder("Assets/Art/Story", "Film");
            PropsFolder("Assets/Art/Story", "Marks");
            var stills = new Texture2D[PropsStillCount];
            for (int i = 0; i < stills.Length; i++)
            {
                int index = i;
                stills[i] = PropsPicture($"{PropsFilmFolder}/still{i + 1:00}.png", 2048, () => PropsStill(index));
            }
            var marks = new Texture2D[PropsMarkFiles.Length];
            for (int i = 0; i < marks.Length; i++)
            {
                int index = i;
                marks[i] = PropsPicture($"{PropsMarksFolder}/{PropsMarkFiles[i]}.png", 1024, () => PropsMarkPicture(index));
            }
            int seal = (int)Quest.SealBox - (int)SpotId.BoxLeft;
            return propsPictures = new PropsPictures { Stills = stills, Marks = marks, Seal = marks[seal] };
        }

        private static void PropsFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{child}")) AssetDatabase.CreateFolder(parent, child);
        }

        /// <summary>Loads a picture, drawing it first if the file is missing; keeps the import settings a 16:9 still needs.</summary>
        private static Texture2D PropsPicture(string path, int maxSize, Func<PropsCanvas> draw)
        {
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path, draw().Png());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                Debug.Log("Story art: wrote the temporary picture " + path);
            }
            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                bool dirty = false;
                if (importer.textureType != TextureImporterType.Default) { importer.textureType = TextureImporterType.Default; dirty = true; }
                // A 1024 x 576 still must not be stretched to a power of two.
                if (importer.npotScale != TextureImporterNPOTScale.None) { importer.npotScale = TextureImporterNPOTScale.None; dirty = true; }
                if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                if (importer.maxTextureSize < maxSize) { importer.maxTextureSize = maxSize; dirty = true; }
                if (dirty) importer.SaveAndReimport();
            }
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!texture) throw new InvalidDataException("Story art: cannot load " + path);
            return texture;
        }

        private static readonly Color PropsAmber = new(.95f, .72f, .10f), PropsTape = new(.10f, .09f, .08f);
        private static readonly Color PropsInk = new(.17f, .13f, .10f), PropsPaper = new(.92f, .87f, .74f), PropsRed = new(.48f, .13f, .09f);
        private static readonly Color PropsSealInk = new(.42f, .09f, .07f);

        /// <summary>
        /// A temporary film still, 1024 x 576: a flat tone, one simple figure for its line of the film, a
        /// striped border and the still's number. Index 3 (StoryScript.FilmSealLine) is the tin box with the seal.
        /// </summary>
        private static PropsCanvas PropsStill(int index)
        {
            PropsCanvas c;
            switch (index)
            {
                case 0:     // the boy who carried messages
                    c = new PropsCanvas(1024, 576, new Color(.63f, .55f, .43f));
                    c.Box(0, 0, 1024, 150, new Color(.52f, .45f, .35f));
                    c.Line(494, 150, 502, 255, 24, PropsInk);
                    c.Line(530, 150, 522, 255, 24, PropsInk);
                    c.Polygon(PropsInk, new Vector2(470, 250), new Vector2(554, 250), new Vector2(544, 385), new Vector2(480, 385));
                    c.Line(482, 372, 444, 292, 18, PropsInk);
                    c.Line(542, 372, 588, 300, 18, PropsInk);
                    c.Disc(512, 425, 42, PropsInk);
                    c.Box(466, 452, 558, 470, PropsInk);
                    c.Line(546, 378, 612, 296, 7, PropsRed);
                    c.Box(590, 246, 648, 298, PropsRed);
                    c.Box(574, 298, 622, 330, PropsPaper);
                    break;
                case 1:     // the route: fountain, bridge, square, house
                    c = new PropsCanvas(1024, 576, new Color(.55f, .58f, .50f));
                    c.Dots(PropsInk, 26f, 6f, new Vector2(140, 190), new Vector2(320, 300), new Vector2(520, 250), new Vector2(700, 370), new Vector2(880, 250));
                    c.Disc(140, 190, 16, PropsRed);
                    c.Box(290, 300, 350, 322, PropsInk);
                    c.Line(320, 322, 320, 372, 8, PropsInk);
                    c.Arc(320, 340, 34, 6, 30, 150, PropsInk);
                    c.Line(448, 270, 592, 270, 10, PropsInk);
                    c.Arc(520, 200, 60, 12, 0, 180, PropsInk);
                    c.Line(460, 170, 460, 200, 12, PropsInk);
                    c.Line(580, 170, 580, 200, 12, PropsInk);
                    c.Frame(660, 330, 740, 410, 10, PropsInk);
                    c.Box(846, 212, 914, 272, PropsInk);
                    c.Polygon(PropsInk, new Vector2(834, 272), new Vector2(926, 272), new Vector2(880, 318));
                    break;
                case 2:     // the open notebook
                    c = new PropsCanvas(1024, 576, new Color(.66f, .60f, .47f));
                    var cover = new Color(.36f, .13f, .09f);
                    var faded = new Color(.45f, .38f, .30f);
                    c.Polygon(cover, new Vector2(288, 156), new Vector2(512, 176), new Vector2(512, 444), new Vector2(288, 424));
                    c.Polygon(cover, new Vector2(512, 176), new Vector2(736, 156), new Vector2(736, 424), new Vector2(512, 444));
                    c.Polygon(PropsPaper, new Vector2(302, 172), new Vector2(508, 190), new Vector2(508, 430), new Vector2(302, 410));
                    c.Polygon(PropsPaper, new Vector2(516, 190), new Vector2(722, 172), new Vector2(722, 410), new Vector2(516, 430));
                    c.Line(512, 182, 512, 440, 5, PropsInk);
                    for (int k = 0; k < 8; k++)
                    {
                        float y = 384 - k * 26;
                        c.Line(326, y, 486, y + 14, 4, faded);
                        c.Line(538, y + 14, 698, y, 4, faded);
                    }
                    break;
                case 3:     // the tin box with the seal pressed on its lid (StoryScript.FilmSealLine)
                    c = new PropsCanvas(1024, 576, new Color(.30f, .28f, .30f));
                    c.Box(0, 0, 1024, 170, new Color(.24f, .19f, .15f));
                    c.Disc(820, 300, 70, new Color(1f, .78f, .42f, .30f));
                    c.Disc(820, 300, 24, new Color(1f, .86f, .58f));
                    c.Box(360, 150, 664, 300, new Color(.62f, .62f, .58f));
                    c.Polygon(new Color(.74f, .74f, .70f), new Vector2(360, 300), new Vector2(664, 300), new Vector2(712, 384), new Vector2(408, 384));
                    for (int k = -1; k <= 1; k++) c.Box(499 + k * 74, 196, 525 + k * 74, 232, PropsInk);
                    c.Squash(342, .42f);
                    PropsSeal(c, 536, 342, .26f, true, true, PropsSealInk);
                    c.Squash(0, 1);
                    break;
                case 4:     // the depot after the bombardment, with its niche
                    c = new PropsCanvas(1024, 576, new Color(.56f, .49f, .42f));
                    var smoke = new Color(.70f, .66f, .62f, .35f);
                    c.Disc(300, 470, 140, smoke);
                    c.Disc(430, 500, 110, smoke);
                    c.Disc(700, 480, 120, smoke);
                    c.Box(0, 0, 1024, 150, new Color(.45f, .39f, .32f));
                    var stone = new Color(.38f, .33f, .28f);
                    var dark = new Color(.13f, .11f, .10f);
                    c.Box(240, 150, 370, 300, stone);
                    c.Polygon(stone, new Vector2(240, 300), new Vector2(300, 300), new Vector2(262, 360));
                    c.Polygon(stone, new Vector2(300, 300), new Vector2(370, 300), new Vector2(338, 382));
                    c.Box(380, 150, 530, 290, stone);
                    c.Polygon(stone, new Vector2(380, 290), new Vector2(530, 290), new Vector2(470, 330));
                    c.Box(540, 150, 650, 330, stone);
                    c.Polygon(stone, new Vector2(540, 330), new Vector2(650, 330), new Vector2(590, 372));
                    c.Box(660, 150, 790, 235, stone);
                    c.Box(425, 150, 485, 235, dark);
                    c.Disc(455, 235, 30, dark);
                    foreach (var (x, y, r) in new[] { (220f, 150f, 18f), (395f, 145f, 14f), (610f, 148f, 20f), (820f, 150f, 26f), (860f, 140f, 12f) }) c.Disc(x, y, r, stone);
                    break;
                case 5:     // an eye: first see what he saw
                    c = new PropsCanvas(1024, 576, new Color(.50f, .52f, .56f));
                    c.Fill(352, 230, 672, 346, (x, y) => Mathf.Max(PropsLength(x - 512, y - 82.8f) - 260.2f, PropsLength(x - 512, y - 493.2f) - 260.2f), PropsPaper);
                    c.Arc(512, 82.8f, 260.2f, 8, 52, 128, PropsInk);
                    c.Arc(512, 493.2f, 260.2f, 8, 232, 308, PropsInk);
                    c.Disc(512, 288, 50, new Color(.36f, .25f, .16f));
                    c.Disc(512, 288, 24, PropsInk);
                    c.Disc(528, 304, 8, PropsPaper);
                    break;
                default:    // the question the film ends on
                    c = new PropsCanvas(1024, 576, new Color(.38f, .33f, .30f));
                    float ex = 512 + 72 * Mathf.Cos(-40 * Mathf.Deg2Rad), ey = 370 + 72 * Mathf.Sin(-40 * Mathf.Deg2Rad);
                    c.Arc(512, 370, 72, 34, -40, 180, PropsPaper);
                    c.Line(ex, ey, 512, 280, 34, PropsPaper);
                    c.Line(512, 280, 512, 245, 34, PropsPaper);
                    c.Disc(512, 188, 22, PropsPaper);
                    break;
            }
            // Clearly temporary: a striped border and the still's number.
            c.Hatch(22, 20, PropsAmber, PropsTape);
            c.Box(40, 455, 163, 542, PropsTape);
            c.Digits($"{index + 1:00}", 52, 530, 9, new Color(.96f, .94f, .88f));
            return c;
        }

        /// <summary>
        /// A temporary box mark, 512 x 512, on tin with striped corners. The seal (box 1): a ring, an arch,
        /// three waves under the arch. BoxLeft (0): the same without the waves. BoxRight (2): the same
        /// without the arch. Each differs from the seal in one nameable way (StoryScript.BoxWrong says which).
        /// </summary>
        private static PropsCanvas PropsMarkPicture(int box)
        {
            var c = new PropsCanvas(512, 512, new Color(.73f, .72f, .68f));
            PropsSeal(c, 256, 256, 1f, box != 2, box != 0, PropsSealInk);
            c.Corners(72, 14, PropsAmber, PropsTape);
            return c;
        }

        /// <summary>The seal's figure on a 512 grid centred at (256, 256), scaled and placed at (cx, cy).</summary>
        private static void PropsSeal(PropsCanvas c, float cx, float cy, float scale, bool arch, bool waves, Color ink)
        {
            float X(float u) => cx + (u - 256f) * scale;
            float Y(float v) => cy + (v - 256f) * scale;
            float W(float w) => Mathf.Max(1.5f, w * scale);
            c.Ring(X(256), Y(256), 196 * scale, W(26), ink);
            c.Ring(X(256), Y(256), 166 * scale, W(7), ink);
            if (arch)
            {
                c.Line(X(178), Y(140), X(178), Y(282), W(26), ink);
                c.Line(X(334), Y(140), X(334), Y(282), W(26), ink);
                c.Arc(X(256), Y(282), 78 * scale, W(26), 0, 180, ink);
            }
            if (waves)
                for (int k = 0; k < 3; k++)
                    PropsWave(c, X(206), X(306), Y(250 - k * 40), 9 * scale, 34 * scale, W(14), ink);
        }

        private static void PropsWave(PropsCanvas c, float x0, float x1, float y, float amplitude, float length, float width, Color ink)
        {
            int steps = Mathf.Max(8, Mathf.CeilToInt((x1 - x0) / 4f));
            var previous = new Vector2(x0, y);
            for (int i = 1; i <= steps; i++)
            {
                float x = Mathf.Lerp(x0, x1, i / (float)steps);
                var point = new Vector2(x, y + amplitude * Mathf.Sin((x - x0) / length * 2f * Mathf.PI));
                c.Line(previous.x, previous.y, point.x, point.y, width, ink);
                previous = point;
            }
        }

        private static float PropsLength(float x, float y) => Mathf.Sqrt(x * x + y * y);

        /// <summary>A small painter for placeholder pictures: anti-aliased shapes from distance functions, y up.</summary>
        private sealed class PropsCanvas
        {
            public readonly int Width, Height;
            private readonly Color32[] pixels;
            private float squashCentre, squash = 1f;

            public PropsCanvas(int width, int height, Color background)
            {
                Width = width;
                Height = height;
                pixels = new Color32[width * height];
                Color32 fill = background;
                for (int i = 0; i < pixels.Length; i++) pixels[i] = fill;
            }

            public byte[] Png()
            {
                var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                texture.SetPixels32(pixels);
                texture.Apply();
                var data = texture.EncodeToPNG();
                Object.DestroyImmediate(texture);
                return data;
            }

            /// <summary>Draws what follows flattened toward the line y = centre by <paramref name="factor"/> (a figure lying on a tilted surface).</summary>
            public void Squash(float centre, float factor)
            {
                squashCentre = centre;
                squash = Mathf.Max(.05f, factor);
            }

            /// <summary>Paints the set where <paramref name="distance"/> is below zero, with one pixel of soft edge; the colour's alpha is its opacity.</summary>
            public void Fill(float x0, float y0, float x1, float y1, Func<float, float, float> distance, Color colour)
            {
                float lowY = squashCentre + (Mathf.Min(y0, y1) - squashCentre) * squash, highY = squashCentre + (Mathf.Max(y0, y1) - squashCentre) * squash;
                int ax = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(x0, x1)) - 2, 0, Width - 1), bx = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(x0, x1)) + 2, 0, Width - 1);
                int ay = Mathf.Clamp(Mathf.FloorToInt(lowY) - 2, 0, Height - 1), by = Mathf.Clamp(Mathf.CeilToInt(highY) + 2, 0, Height - 1);
                Color32 paint = new Color(colour.r, colour.g, colour.b, 1f);
                for (int y = ay; y <= by; y++)
                {
                    float sy = squashCentre + (y + .5f - squashCentre) / squash;
                    for (int x = ax; x <= bx; x++)
                    {
                        float cover = Mathf.Clamp01(.5f - distance(x + .5f, sy) * squash) * colour.a;
                        if (cover <= 0f) continue;
                        int i = y * Width + x;
                        pixels[i] = Color32.Lerp(pixels[i], paint, cover);
                    }
                }
            }

            public void Disc(float cx, float cy, float r, Color c) =>
                Fill(cx - r, cy - r, cx + r, cy + r, (x, y) => PropsLength(x - cx, y - cy) - r, c);

            public void Ring(float cx, float cy, float r, float w, Color c) =>
                Fill(cx - r - w, cy - r - w, cx + r + w, cy + r + w, (x, y) => Mathf.Abs(PropsLength(x - cx, y - cy) - r) - w * .5f, c);

            public void Box(float x0, float y0, float x1, float y1, Color c) =>
                Fill(x0, y0, x1, y1, (x, y) => Mathf.Max(Mathf.Max(x0 - x, x - x1), Mathf.Max(y0 - y, y - y1)), c);

            public void Frame(float x0, float y0, float x1, float y1, float w, Color c)
            {
                Box(x0, y0, x1, y0 + w, c);
                Box(x0, y1 - w, x1, y1, c);
                Box(x0, y0, x0 + w, y1, c);
                Box(x1 - w, y0, x1, y1, c);
            }

            public void Line(float ax, float ay, float bx, float by, float w, Color c) =>
                Fill(Mathf.Min(ax, bx) - w, Mathf.Min(ay, by) - w, Mathf.Max(ax, bx) + w, Mathf.Max(ay, by) + w, (x, y) => Segment(x, y, ax, ay, bx, by) - w * .5f, c);

            /// <summary>An arc of a circle, counter-clockwise from <paramref name="from"/> to <paramref name="to"/> degrees.</summary>
            public void Arc(float cx, float cy, float r, float w, float from, float to, Color c)
            {
                float ax = cx + r * Mathf.Cos(from * Mathf.Deg2Rad), ay = cy + r * Mathf.Sin(from * Mathf.Deg2Rad);
                float bx = cx + r * Mathf.Cos(to * Mathf.Deg2Rad), by = cy + r * Mathf.Sin(to * Mathf.Deg2Rad);
                Fill(cx - r - w, cy - r - w, cx + r + w, cy + r + w, (x, y) =>
                {
                    float angle = Mathf.Atan2(y - cy, x - cx) * Mathf.Rad2Deg;
                    if (Mathf.Repeat(angle - from, 360f) <= to - from) return Mathf.Abs(PropsLength(x - cx, y - cy) - r) - w * .5f;
                    return Mathf.Min(PropsLength(x - ax, y - ay), PropsLength(x - bx, y - by)) - w * .5f;
                }, c);
            }

            /// <summary>A convex polygon, corners counter-clockwise.</summary>
            public void Polygon(Color c, params Vector2[] p)
            {
                float x0 = p.Min(v => v.x), x1 = p.Max(v => v.x), y0 = p.Min(v => v.y), y1 = p.Max(v => v.y);
                Fill(x0, y0, x1, y1, (x, y) =>
                {
                    float d = float.NegativeInfinity;
                    for (int i = 0; i < p.Length; i++)
                    {
                        Vector2 a = p[i], e = p[(i + 1) % p.Length] - a;
                        var outward = new Vector2(e.y, -e.x).normalized;
                        d = Mathf.Max(d, Vector2.Dot(new Vector2(x, y) - a, outward));
                    }
                    return d;
                }, c);
            }

            /// <summary>Round dots every <paramref name="spacing"/> pixels along a path.</summary>
            public void Dots(Color c, float spacing, float radius, params Vector2[] path)
            {
                float carry = 0f;
                for (int i = 0; i + 1 < path.Length; i++)
                {
                    Vector2 a = path[i], b = path[i + 1];
                    float length = Vector2.Distance(a, b);
                    float s = carry;
                    for (; s <= length; s += spacing)
                    {
                        var p = Vector2.Lerp(a, b, s / length);
                        Disc(p.x, p.y, radius, c);
                    }
                    carry = s - length;
                }
            }

            /// <summary>Diagonal stripes in a band along all four edges.</summary>
            public void Hatch(int band, int stripe, Color a, Color b)
            {
                Color32 first = a, second = b;
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                    {
                        if (x >= band && y >= band && x < Width - band && y < Height - band) continue;
                        pixels[y * Width + x] = (x + y) / stripe % 2 == 0 ? first : second;
                    }
            }

            /// <summary>Striped triangles in the four corners.</summary>
            public void Corners(int leg, int stripe, Color a, Color b)
            {
                Color32 first = a, second = b;
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                    {
                        int fromLeft = x, fromRight = Width - 1 - x, fromBottom = y, fromTop = Height - 1 - y;
                        bool corner = fromLeft + fromBottom < leg || fromRight + fromBottom < leg || fromLeft + fromTop < leg || fromRight + fromTop < leg;
                        if (corner) pixels[y * Width + x] = (x + y) / stripe % 2 == 0 ? first : second;
                    }
            }

            /// <summary>Digits from a 5 x 7 grid, <paramref name="cell"/> pixels per grid step, hanging from <paramref name="top"/>.</summary>
            public void Digits(string text, float left, float top, float cell, Color c)
            {
                foreach (char ch in text)
                {
                    if (ch >= '0' && ch <= '9')
                    {
                        var rows = PropsDigitRows[ch - '0'];
                        for (int r = 0; r < 7; r++)
                            for (int k = 0; k < 5; k++)
                                if (rows[r][k] == '1') Box(left + k * cell, top - (r + 1) * cell, left + (k + 1) * cell, top - r * cell, c);
                    }
                    left += 6 * cell;
                }
            }

            private static float Segment(float px, float py, float ax, float ay, float bx, float by)
            {
                float dx = bx - ax, dy = by - ay, length = dx * dx + dy * dy;
                float t = length > 0f ? Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / length) : 0f;
                return PropsLength(ax + t * dx - px, ay + t * dy - py);
            }
        }

        private static readonly string[][] PropsDigitRows =
        {
            new[] { "01110", "10001", "10011", "10101", "11001", "10001", "01110" },
            new[] { "00100", "01100", "00100", "00100", "00100", "00100", "01110" },
            new[] { "01110", "10001", "00001", "00010", "00100", "01000", "11111" },
            new[] { "11110", "00001", "00001", "01110", "00001", "00001", "11110" },
            new[] { "00010", "00110", "01010", "10010", "11111", "00010", "00010" },
            new[] { "11111", "10000", "11110", "00001", "00001", "10001", "01110" },
            new[] { "00110", "01000", "10000", "11110", "10001", "10001", "01110" },
            new[] { "11111", "00001", "00010", "00100", "01000", "01000", "01000" },
            new[] { "01110", "10001", "10001", "01110", "10001", "10001", "01110" },
            new[] { "01110", "10001", "10001", "01111", "00001", "00010", "01100" }
        };

        // =====================================================================================
        // PART B. Kandil flames and name plates.
        // =====================================================================================

        /// <summary>
        /// For every MuseumKeeper in the hall (cast puts one on each person's site): a small brass kandil with
        /// an emissive flame at the figure's feet, beside it and off the walked line, and a blank name plate on
        /// a short stand facing the visitor's side of the site. The kandil hangs under the plate's object, so
        /// a person who is not there leaves nothing behind. A hall without keepers is left as it is.
        /// </summary>
        private static void PropsKeepers(Transform root, Room info)
        {
            var keepers = root.gameObject.scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumKeeper>(true)).ToArray();
            int built = 0;
            foreach (var keeper in keepers)
                if (PropsKeeper(keeper)) built++;
            if (keepers.Length > 0) Debug.Log($"Museum {info.id}: kandil and name plate for {built} of {keepers.Length} keepers.");
        }

        private static bool PropsKeeper(MuseumKeeper keeper)
        {
            // Young Halil stands only in the 1920 set: no plate, no kandil.
            if (keeper.keeper == (int)KeeperId.Halil || keeper.GetComponentInParent<MuseumPast>(true)) return false;
            var site = keeper.GetComponent<MuseumSite>();
            Transform figure = keeper.figure ? keeper.figure.transform : site && site.guide ? site.guide.transform : null;
            if (!figure)
            {
                Debug.LogWarning($"Story props: keeper {keeper.keeper} on {keeper.name} has no figure, so no kandil and no name plate.");
                return false;
            }
            Vector3 feet = figure.position;
            Vector3 seat = site ? site.transform.position : feet + figure.forward;
            Vector3 toward = seat - feet;
            toward.y = 0f;
            if (toward.sqrMagnitude < .04f)
            {
                toward = figure.forward;
                toward.y = 0f;
            }
            toward.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, toward);
            float level = feet.y;

            // The plate: beside the figure, toward the visitor.
            var plateTries = new[]
            {
                (feet + side * .62f + toward * .30f, 1), (feet - side * .62f + toward * .30f, -1),
                (feet + side * .72f - toward * .05f, 1), (feet - side * .72f - toward * .05f, -1),
                (feet + side * .48f + toward * .62f, 1), (feet - side * .48f + toward * .62f, -1),
                (feet + toward * .80f, 1)
            };
            Vector3 plateAt = new Vector3(plateTries[0].Item1.x, level, plateTries[0].Item1.z);
            int plateSide = 1, plateQuality = -1;
            foreach (var (spot, sign) in plateTries)
            {
                if (!PropsFloor(spot, level, .2f, out var floor)) continue;
                int q = 1;
                if (!Physics.CheckBox(floor + Vector3.up * .55f, new Vector3(.2f, .45f, .08f), PropsFacing(floor, seat), PropsMask, PropsSolid)) q++;
                if (!OnWalk(floor, .55f)) q++;
                if (q > plateQuality)
                {
                    plateQuality = q;
                    plateAt = floor;
                    plateSide = sign;
                }
                if (q == 3) break;
            }

            // The kandil: at the feet, on the other side first.
            var kandilTries = new[]
            {
                feet - side * plateSide * .36f + toward * .22f, feet - side * plateSide * .42f - toward * .12f,
                feet + side * plateSide * .34f - toward * .22f, feet - side * plateSide * .30f + toward * .40f,
                feet + toward * .42f, feet - toward * .40f
            };
            Vector3 kandilAt = new Vector3(kandilTries[0].x, level, kandilTries[0].z);
            int kandilQuality = -1;
            foreach (var spot in kandilTries)
            {
                if (!PropsFloor(spot, level, .2f, out var floor)) continue;
                if (Vector3.Distance(floor, plateAt) < .3f) continue;
                int q = 1;
                if (!Physics.CheckCapsule(floor + Vector3.up * .1f, floor + Vector3.up * .4f, .08f, PropsMask, PropsSolid)) q++;
                if (!OnWalk(floor, .5f)) q++;
                if (q > kandilQuality)
                {
                    kandilQuality = q;
                    kandilAt = floor;
                }
                if (q == 3) break;
            }
            if (plateQuality < 3 || kandilQuality < 3)
                Debug.LogWarning($"Story props: keeper {keeper.keeper} on {keeper.name}: plate place {plateQuality}, kandil place {kandilQuality} of 3 (floor, clear, off the walked line).");

            var brass = PropsBrass();
            // The plate's own object: its origin is the face of the plate, forward toward the reader, tilted back.
            Vector3 reader = seat - plateAt;
            reader.y = 0f;
            if (reader.sqrMagnitude < .01f) reader = toward;
            reader.Normalize();
            var tilt = Quaternion.LookRotation(reader * Mathf.Cos(30f * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(30f * Mathf.Deg2Rad), Vector3.up);
            var plate = PropsPlate("Name plate", keeper.transform, plateAt + Vector3.up * .96f, tilt, new Vector2(.36f, .12f), .012f, brass, false);
            PropsCylinder("Stand base", plate, plateAt, .1f, .02f, brass, false, true);
            PropsCylinder("Stand", plate, plateAt, .018f, .9f, brass, false, true);

            var kandil = new GameObject("Kandil").transform;
            kandil.SetParent(plate, false);
            kandil.SetPositionAndRotation(kandilAt, Quaternion.LookRotation(toward, Vector3.up));
            PropsCylinder("Foot", kandil, kandilAt, .06f, .015f, brass, false, true);
            PropsCylinder("Stem", kandil, kandilAt, .012f, .26f, brass, false, true);
            PropsBall("Dish", kandil, kandilAt + Vector3.up * .275f, new Vector3(.12f, .04f, .085f), brass, true);
            var flameMaterial = PropsMaterial("Story_Kandil_Flame", new Color(1f, .72f, .35f), .1f, 0f, false, new Color(1f, .55f, .2f) * 4f);
            var flame = PropsBall("Flame", kandil, kandilAt + Vector3.up * .32f + toward * .03f, new Vector3(.028f, .062f, .028f), flameMaterial, true);
            flame.GetComponent<Renderer>().receiveShadows = false;

            keeper.plate = plate.gameObject;
            keeper.plateSize = new Vector2(.32f, .09f);
            keeper.flame = flame.GetComponent<Renderer>();
            keeper.lamp = null;
            // PEOPLE REST 22 Nov: the keeper's own lamp, only for a generated person whose listing asks for one
            // (Assets/Art/People/People.json "lamp"): today Kâtip Sabri, whose mark no gallery lamp reaches.
            float power = keeper.keeper >= 0 && keeper.keeper < Quest.Keepers.Length ? GeneratedPeople.LampFor(Quest.Keepers[keeper.keeper].Role) : 0f;
            if (power > 0f) keeper.lamp = PropsFaceLamp(plate, figure, toward, power);
            return true;
        }

        /// <summary>
        /// PEOPLE REST 22 Nov: a soft, shadowless warm spot above and in front of a person, aimed at the face and narrow enough
        /// to leave the case beside them as it was. It hangs under the plate, so it goes with the person, and MuseumKeeper.Set
        /// lights it with the kandil (while they still hold something for the visitor).
        /// </summary>
        private static Light PropsFaceLamp(Transform plate, Transform figure, Vector3 toward, float power)
        {
            Vector3 face = PropsPosedFace(figure);
            Vector3 at = face + toward * .95f + Vector3.up * .75f;
            var lamp = new GameObject("Face lamp", typeof(Light)).GetComponent<Light>();
            lamp.transform.SetParent(plate, true);
            lamp.transform.SetPositionAndRotation(at, Quaternion.LookRotation(face - at, Vector3.up));
            lamp.type = LightType.Spot;
            lamp.color = new Color(1f, .86f, .70f);
            lamp.intensity = power;
            lamp.range = 3f;
            lamp.spotAngle = 40f;
            lamp.innerSpotAngle = 18f;
            lamp.shadows = LightShadows.None;
            return lamp;
        }

        /// <summary>
        /// Where the face is while the person stands and talks (their own controller's Idle and Talk, three moments each), read
        /// from a throw-away copy so the figure in the scene keeps its rest pose. The rest pose itself is no guide: a generated
        /// person rests as delivered, and standing brings the head about 0.2 m forward of it.
        /// </summary>
        private static Vector3 PropsPosedFace(Transform figure)
        {
            var copy = Object.Instantiate(figure.gameObject, figure.position, figure.rotation);
            try
            {
                var animator = copy.GetComponent<Animator>();
                var head = animator && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
                if (!head) return figure.position + Vector3.up * 1.55f;
                var clips = animator.runtimeAnimatorController ? animator.runtimeAnimatorController.animationClips : Array.Empty<AnimationClip>();
                Vector3 sum = Vector3.zero;
                int count = 0;
                foreach (string name in new[] { "Idle", "Talk" })
                {
                    var clip = clips.FirstOrDefault(c => c && c.name == name);
                    if (!clip) continue;
                    foreach (float moment in new[] { .2f, .5f, .8f })
                    {
                        clip.SampleAnimation(copy, clip.length * moment);
                        copy.transform.SetPositionAndRotation(figure.position, figure.rotation);
                        sum += head.position;
                        count++;
                    }
                }
                return (count > 0 ? sum / count : head.position) + Vector3.up * .08f;
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }

        // =====================================================================================
        // PART B. The stone plaque of moment 1 and the dry alcoves.
        // =====================================================================================

        /// <summary>
        /// A brass plate on a post beside the Spot StonePlaque at the top of the five steps, off the walked line,
        /// facing the visitor there. It carries a keyhole (the key is used here) and no words.
        /// </summary>
        private static void PropsStonePlaque(Transform root)
        {
            var site = PropsSite(root, SiteAction.Spot, (int)SpotId.StonePlaque);
            var step = Quest.Steps[(int)StepId.Moment1];
            var sample = Walk().samples[step.Sample];
            Vector3 at = site ? site.transform.position : PropsFeet(step.Sample);
            if (!site) Debug.Log($"Story props: no Spot StonePlaque in hall {step.Hall} yet (cast); its plaque stands by route sample #{step.Sample}.");
            Vector3 look = sample.Look - sample.Eye;
            look.y = 0f;
            if (look.sqrMagnitude < .01f) look = Vector3.forward;
            look.Normalize();
            var tries = new List<(Vector3 spot, float score)>();
            foreach (float radius in new[] { .9f, 1.2f, 1.5f })
                for (int k = 0; k < 16; k++)
                {
                    var direction = Quaternion.Euler(0f, k * 22.5f, 0f) * look;
                    tries.Add((at + direction * radius, Vector3.Angle(look, direction) + radius * 10f));
                }
            Vector3 chosen = at + look * 1.2f;
            int quality = -1;
            foreach (var (spot, _) in tries.OrderBy(t => t.score))
            {
                if (!PropsFloor(spot, at.y, .25f, out var floor)) continue;
                if (PropsHallAt(floor) != step.Hall) continue;
                int q = 1;
                if (!Physics.CheckBox(floor + Vector3.up * .7f, new Vector3(.2f, .62f, .09f), PropsFacing(floor, at), PropsMask, PropsSolid)) q++;
                if (!OnWalk(floor, .7f)) q++;
                if (q == 3 && Physics.Linecast(at + Vector3.up * 1.45f, floor + Vector3.up * 1.15f, PropsMask, PropsSolid)) q = 2;
                if (q > quality)
                {
                    quality = q;
                    chosen = floor;
                }
                if (q == 3) break;
            }
            if (quality < 3) Debug.LogWarning($"Story props: the stone plaque found no place both clear, in sight and off the walked line (best {quality} of 3); it stands at {chosen}.");
            var brass = PropsBrass();
            var iron = PropsIron();
            var post = new GameObject(PropsStonePlaqueName).transform;
            post.SetParent(root, false);
            post.SetPositionAndRotation(chosen, PropsFacing(chosen, at));
            PropsCylinder("Base", post, Vector3.zero, .11f, .025f, brass, false);
            PropsCylinder("Post", post, Vector3.zero, .025f, 1.25f, brass, true);
            var plate = PropsPlate("Plate", post, new Vector3(0f, 1.15f, .037f), Quaternion.identity, new Vector2(.30f, .20f), .012f, brass, true);
            PropsPart(PrimitiveType.Cylinder, "Keyhole", plate, new Vector3(0f, .012f, .001f), Quaternion.Euler(90f, 0f, 0f), new Vector3(.034f, .002f, .034f), iron, false, false);
            PropsBlock("Keyhole slot", plate, new Vector3(0f, -.012f, .001f), Quaternion.identity, new Vector3(.012f, .032f, .003f), iron, false);
            Debug.Log($"Story props: stone plaque at {chosen} beside {(site ? "the Spot StonePlaque" : "route sample #" + step.Sample)}.");
        }

        /// <summary>
        /// The two dry alcoves of moment 1: Spot sites AlcoveThird and AlcoveFourth at the alcoves of benches 3
        /// and 4, standing 0.9 m in front of the bench. They share their alcove with a box site; the game never
        /// offers both at once. The first alcove takes nothing.
        /// </summary>
        private static void PropsAlcoves(Transform root)
        {
            foreach (var (spot, bench) in new[] { (SpotId.AlcoveThird, 2), (SpotId.AlcoveFourth, 3) })
            {
                var seat = PropsBench(root, Quest.Benches[bench]);
                Vector3 point = seat.top + seat.front * (seat.halfDepth + .9f);
                float level = Quest.Benches[bench].y - .46f;
                if (PropsFloor(point, level, .2f, out var floor)) point = floor;
                else
                {
                    point.y = level;
                    Debug.LogWarning($"Story props: no floor found in front of bench {bench + 1}; {spot} stands at {point}.");
                }
                var obj = new GameObject($"Alcove · {spot}", typeof(MuseumSite));
                obj.transform.SetParent(root, false);
                obj.transform.SetPositionAndRotation(point, Quaternion.LookRotation(-seat.front, Vector3.up));
                var site = obj.GetComponent<MuseumSite>();
                site.room = PropsStoneHall;
                site.action = SiteAction.Spot;
                site.number = (int)spot;
                site.title = StoryScript.Spots[(int)spot].Label;
            }
        }

        // =====================================================================================
        // PART B. The four 1920 moments.
        // =====================================================================================

        /// <summary>
        /// One MuseumPast per moment, in its hall: 1 on the Kastel floor between the stair foot and the second
        /// alcove, 2 between Yusuf Kalfa and Arabaci Hasan, 3 on the ring beside the panorama site, each with the
        /// lantern about 1 m above the floor and off the walked line; 4 with the set of the seal.
        /// </summary>
        private static void PropsMoments(Transform root, Room info)
        {
            var route = Walk();
            if (info.id == Quest.Steps[(int)StepId.Moment1].Hall)
            {
                // The foot of the five steps: the first sample after the plaque that stands on the stone floor.
                float stone = Quest.Benches[1].y - .46f;
                int foot = Quest.Steps[(int)StepId.Moment1].Sample;
                while (foot < route.samples.Length - 1 && PropsFeet(foot).y > stone + .05f) foot++;
                Vector3 a = PropsFeet(foot);
                var alcove = PropsBench(root, Quest.Benches[1]);
                Vector3 b = alcove.top + alcove.front * (alcove.halfDepth + .9f);
                b.y = a.y;
                PropsPast(root, 1, PropsHearth(1, info.id, a.y, PropsAlong(a, b, new[] { 0f, .7f, -.7f, 1.4f, -1.4f }), (a + b) * .5f));
            }
            if (info.id == Quest.Steps[(int)StepId.Moment2].Hall)
            {
                var yusuf = Quest.Keepers[(int)KeeperId.Yusuf];
                var hasan = Quest.Keepers[(int)KeeperId.Hasan];
                var first = PropsSite(root, yusuf.Site, yusuf.Number);
                var second = PropsSite(root, hasan.Site, hasan.Number);
                if (!first || !second) Debug.LogWarning($"Story props: hall {info.id} lacks the site of Yusuf Kalfa or Arabaci Hasan; the lantern of moment 2 stands by their steps' samples.");
                Vector3 a = first ? PropsStandPoint(first) : PropsFeet(Quest.Steps[(int)StepId.YusufAsk].Sample);
                Vector3 b = second ? PropsStandPoint(second) : PropsFeet(Quest.Steps[(int)StepId.HasanCart].Sample);
                PropsPast(root, 2, PropsHearth(2, info.id, (a.y + b.y) * .5f, PropsAlong(a, b, new[] { 0f, .6f, -.6f, 1.2f, -1.2f }), (a + b) * .5f));
            }
            if (info.id == Quest.Steps[(int)StepId.Moment3].Hall)
            {
                var step = Quest.Steps[(int)StepId.Moment3];
                var site = PropsSite(root, step.Site, step.Number);
                Vector3 at = site ? site.transform.position : PropsFeet(step.Sample);
                var spots = new List<Vector3>();
                foreach (float radius in new[] { 1.2f, 1.8f, 2.4f, 3f })
                    for (int k = 0; k < 16; k++)
                        spots.Add(at + Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward * radius);
                PropsPast(root, 3, PropsHearth(3, info.id, at.y, spots, at));
            }
            if (info.id == Quest.Steps[(int)StepId.Seal].Hall) PropsSealScene(root);
        }

        /// <summary>Points along a line from a to b, middle first, each also moved sideways by the given amounts.</summary>
        private static IEnumerable<Vector3> PropsAlong(Vector3 a, Vector3 b, float[] sideways)
        {
            Vector3 across = Vector3.Cross(Vector3.up, b - a);
            across.y = 0f;
            across = across.sqrMagnitude > 1e-4f ? across.normalized : Vector3.right;
            foreach (float t in new[] { .5f, .4f, .6f, .3f, .7f, .2f, .8f })
                foreach (float s in sideways)
                    yield return Vector3.Lerp(a, b, t) + across * s;
        }

        /// <summary>Where a person of a site stands: the guide's feet, else the site.</summary>
        private static Vector3 PropsStandPoint(MuseumSite site) => site.guide ? site.guide.transform.position : site.transform.position;

        /// <summary>
        /// The first candidate that has floor at the right level, lies in the moment's hall, leaves room for the
        /// lantern and is off the walked line; the lantern stands 1 m above that floor.
        /// </summary>
        private static Vector3 PropsHearth(int moment, int hall, float level, IEnumerable<Vector3> spots, Vector3 fallback)
        {
            Vector3? onTheLine = null;
            foreach (var spot in spots)
            {
                if (!PropsFloor(spot, level, .3f, out var floor)) continue;
                if (PropsHallAt(floor) != hall) continue;
                if (Physics.CheckCapsule(floor + Vector3.up * .3f, floor + Vector3.up * 1.25f, .18f, PropsMask, PropsSolid)) continue;
                if (OnWalk(floor, .95f))
                {
                    onTheLine ??= floor;
                    continue;
                }
                return floor + Vector3.up;
            }
            if (onTheLine.HasValue)
            {
                Debug.LogWarning($"Story props: the lantern of moment {moment} found no place off the walked line; it stands on it at {onTheLine.Value}.");
                return onTheLine.Value + Vector3.up;
            }
            Debug.LogWarning($"Story props: the lantern of moment {moment} found no clear floor; it stands at {fallback}.");
            return new Vector3(fallback.x, level + 1f, fallback.z);
        }

        /// <summary>A MuseumPast of moments 1 to 3 under the hall root: the hearth only, no set.</summary>
        private static void PropsPast(Transform root, int moment, Vector3 hearth)
        {
            var obj = new GameObject($"1920 moment {moment}", typeof(MuseumPast));
            obj.transform.SetParent(root, false);
            obj.transform.position = hearth;
            var mark = new GameObject("Hearth").transform;
            mark.SetParent(obj.transform, false);
            var past = obj.GetComponent<MuseumPast>();
            past.moment = moment;
            past.hearth = mark;
            past.set = null;
            past.shot = null;
            Debug.Log($"Story props: lantern of moment {moment} at {hearth} (hall {PropsHallAt(hearth - Vector3.up)}).");
        }

        /// <summary>
        /// Moment 4, "the seal": a set saved inactive on the Kastel floor within 2.5 m of route sample #6160 and at
        /// least 5 m from benches 2, 3 and 4, in no alcove: young Halil behind a crate with a tin box like the
        /// three (its lid carrying the seal), the stamp beside it and a hand lantern (emissive, no Light). The
        /// shot stands 1.2 m from the box looking down at the lid and away from the alcoves, so the frame shows no
        /// alcove and not the visitor at #6185; the hearth is the hand lantern.
        /// The MuseumPast is a scene root, not a child of the hall root: the lighting rig dims every glowing
        /// surface under the root to about a third in 1920, and this lantern must burn in full in 1920.
        /// </summary>
        private static void PropsSealScene(Transform root)
        {
            Vector3 mark = PropsFeet(PropsSetSample);
            float level = mark.y;
            Vector3 visitor = PropsFeet(Quest.StoneFoot) + Vector3.up * 1.2f;
            var benches = Quest.Benches;
            Vector3 middle = benches.Aggregate(Vector3.zero, (s, b) => s + b) / benches.Length;
            // What the shot must not show: every bench, the corners of every alcove opening, the visitor.
            var unseen = new List<Vector3>(benches);
            foreach (var wall in root.GetComponentsInChildren<Collider>(true))
                if (wall.name.StartsWith("NAV_Kastel_Alcove_Opening", StringComparison.Ordinal))
                {
                    var b = wall.bounds;
                    unseen.Add(new Vector3(b.min.x, b.center.y, b.min.z));
                    unseen.Add(new Vector3(b.min.x, b.center.y, b.max.z));
                    unseen.Add(new Vector3(b.max.x, b.center.y, b.min.z));
                    unseen.Add(new Vector3(b.max.x, b.center.y, b.max.z));
                }
            unseen.Add(visitor);
            float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

            bool found = false;
            float bestScore = float.NegativeInfinity, bestMargin = 0f;
            Vector3 boxAt = mark, dirAt = Vector3.forward, halilAt = mark;
            for (float radius = 0f; radius <= PropsSetReach + .01f; radius += .5f)
                for (int k = 0; k < (radius == 0f ? 1 : 12); k++)
                {
                    var spot = mark + Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward * radius;
                    if (!PropsFloor(spot, level, .12f, out var box)) continue;
                    if (Flat(box - mark) > PropsSetReach || PropsHallAt(box) != PropsStoneHall) continue;
                    Vector3 away = box - middle;
                    away.y = 0f;
                    away.Normalize();
                    foreach (float turn in new[] { 0f, -20f, 20f, -40f, 40f, -60f, 60f })
                    {
                        Vector3 dir = Quaternion.Euler(0f, turn, 0f) * away;
                        if (!PropsFloor(box + dir * .55f, level, .12f, out var halil)) continue;
                        bool farFromBoxes = true;
                        for (int i = 1; i < benches.Length; i++)
                            if (Flat(benches[i] - box) < PropsSetFromBoxes || Flat(benches[i] - halil) < PropsSetFromBoxes) farFromBoxes = false;
                        if (!farFromBoxes) continue;
                        if (Physics.CheckCapsule(halil + Vector3.up * .35f, halil + Vector3.up * 1.3f, .25f, PropsMask, PropsSolid)) continue;
                        if (Physics.CheckBox(box + Vector3.up * .26f, new Vector3(.37f, .24f, .22f), Quaternion.LookRotation(-dir, Vector3.up), PropsMask, PropsSolid)) continue;
                        Vector3 lid = box + Vector3.up * (PropsCrateHeight + .2f);
                        Vector3 shot = lid - dir * 1.04f + Vector3.up * .6f;
                        if (Physics.CheckSphere(shot, .18f, PropsMask, PropsSolid) || Physics.Linecast(shot, lid + Vector3.up * .03f, PropsMask, PropsSolid)) continue;
                        Vector3 look = lid - shot;
                        look.y = 0f;
                        float margin = unseen.Min(p =>
                        {
                            var v = p - shot;
                            v.y = 0f;
                            return Vector3.Angle(look, v);
                        });
                        float score = (margin >= 50f ? 10f : margin / 5f)
                                      + (OnWalk(halil, .95f) ? 0f : 4f) + (OnWalk(box, .95f) ? 0f : 2f)
                                      + (Flat(halil - visitor) > 1.6f && Flat(box - visitor) > 1.6f ? 2f : 0f)
                                      - radius * .3f - Mathf.Abs(turn) * .01f;
                        if (score <= bestScore) continue;
                        found = true;
                        bestScore = score;
                        bestMargin = margin;
                        boxAt = box;
                        dirAt = dir;
                        halilAt = halil;
                    }
                }
            if (!found) throw new InvalidDataException($"Story props: no clear floor for the 1920 set within {PropsSetReach} m of route sample #{PropsSetSample} in hall {PropsStoneHall}.");
            if (bestMargin < 50f) Debug.LogWarning($"Story props: the shot of moment 4 keeps the alcoves and the visitor only {bestMargin:F0} degrees off its axis.");

            var tin = PropsTin();
            var brass = PropsBrass();
            var wood = PropsMaterial("Story_Crate_Wood", new Color(.42f, .30f, .19f), .3f, 0f, true);
            var stamp = PropsMaterial("Story_Stamp_Wood", new Color(.30f, .18f, .10f), .35f, 0f, true);
            var glass = PropsMaterial("Story_Lantern_Glass", new Color(1f, .82f, .55f), .6f, 0f, false, new Color(1f, .62f, .3f) * 2.6f);
            var seal = PropsMaterial("Story_Mark_Set", new Color(.82f, .82f, .82f), .25f, 0f, false, Color.white * .3f, PropsArt().Seal);

            var facing = Quaternion.LookRotation(-dirAt, Vector3.up);       // the box's front, toward the shot
            Vector3 across = facing * Vector3.right;
            var past = new GameObject("1920 moment 4 · seal", typeof(MuseumPast));
            past.transform.SetPositionAndRotation(boxAt, facing);
            var set = new GameObject("Set");
            set.transform.SetParent(past.transform, false);

            PropsBlock("Crate", set.transform, boxAt + Vector3.up * (PropsCrateHeight * .5f), facing, new Vector3(.70f, PropsCrateHeight, .40f), wood, true, true);
            PropsBlock("Crate band", set.transform, boxAt + Vector3.up * (PropsCrateHeight * .72f), facing, new Vector3(.71f, .04f, .41f), stamp, false, true);
            Vector3 top = boxAt + Vector3.up * PropsCrateHeight;
            PropsTinBox("Tin box", set.transform, top - across * .1f, -dirAt, tin, seal);
            // The stamp he has just pressed on the lid.
            Vector3 stampAt = top + across * .14f - dirAt * .1f;
            PropsCylinder("Stamp base", set.transform, stampAt, .028f, .016f, brass, false, true);
            PropsCylinder("Stamp handle", set.transform, stampAt + Vector3.up * .016f, .016f, .07f, stamp, false, true);
            // The hand lantern: brass foot and cap, a glowing glass between them.
            Vector3 lanternAt = top + across * .25f + dirAt * .06f;
            PropsCylinder("Lantern foot", set.transform, lanternAt, .068f, .025f, brass, false, true);
            var lanternGlass = PropsCylinder("Lantern glass", set.transform, lanternAt + Vector3.up * .025f, .054f, .13f, glass, false, true);
            lanternGlass.GetComponent<Renderer>().receiveShadows = false;
            PropsCylinder("Lantern cap", set.transform, lanternAt + Vector3.up * .155f, .062f, .025f, brass, false, true);
            PropsBall("Lantern knob", set.transform, lanternAt + Vector3.up * .19f, Vector3.one * .03f, brass, true);
            PropsRod("Lantern handle", set.transform, lanternAt + Vector3.up * .18f - across * .05f, lanternAt + Vector3.up * .24f, .005f, brass);
            PropsRod("Lantern handle", set.transform, lanternAt + Vector3.up * .24f, lanternAt + Vector3.up * .18f + across * .05f, .005f, brass);

            // Young Halil behind the crate, facing the box and the shot.
            var anchor = new GameObject("Young Halil").transform;
            anchor.SetParent(set.transform, false);
            anchor.SetPositionAndRotation(halilAt + Vector3.up * .015f, facing);
            var figure = VisitorSetup.AddFigure(anchor, Quest.Keepers[(int)KeeperId.Halil].Role);
            if (OnWalk(halilAt, .95f))
            {
                // He never needs to stop anybody: a collider of the props stays clear of the walked route.
                foreach (var body in figure.GetComponentsInChildren<Collider>(true)) body.enabled = false;
                Debug.Log("Story props: young Halil stands within 0.95 m of the walked route; his body collider is switched off.");
            }

            var hearth = new GameObject("Hearth").transform;
            hearth.SetParent(past.transform, false);
            hearth.position = lanternAt + Vector3.up * .09f;
            var camera = new GameObject("Shot").transform;
            camera.SetParent(past.transform, false);
            Vector3 lidAt = top + Vector3.up * .2f - across * .1f;
            Vector3 eye = lidAt - dirAt * 1.04f + Vector3.up * .6f;
            camera.SetPositionAndRotation(eye, Quaternion.LookRotation(lidAt - eye, Vector3.up));

            // Saved INACTIVE: nothing of 1920 may show in today's hall or in its reflection capture.
            set.SetActive(false);
            var component = past.GetComponent<MuseumPast>();
            component.moment = 4;
            component.hearth = hearth;
            component.set = set;
            component.shot = camera;
            Debug.Log($"Story props: the 1920 set of moment 4 at {boxAt}, {Flat(boxAt - mark):F2} m from #{PropsSetSample}, " +
                      $"{Enumerable.Range(1, 3).Min(i => Flat(benches[i] - boxAt)):F2} m from the nearest box bench; the shot keeps the alcoves {bestMargin:F0} degrees off its axis.");
        }

        // =====================================================================================
        // PART B. Photo subjects and the cinema screen.
        // =====================================================================================

        /// <summary>The three subjects that are sure to exist: the two gold-framed paintings and the cannon in its glass case.</summary>
        private static void PropsSubjects(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            PropsSubject(root, renderers, SubjectId.Portrait, "Ozdemir_Bey_Portrait", .6f, false);
            PropsSubject(root, renderers, SubjectId.Defender, "Traditional_Defender_Portrait", .6f, false);
            PropsSubject(root, renderers, SubjectId.Cannon, "Artillery_Museum_Cannon_", 1.6f, true);
        }

        private static void PropsSubject(Transform root, Renderer[] all, SubjectId id, string node, float radius, bool glass)
        {
            var parts = all.Where(r => r.name.StartsWith(node, StringComparison.Ordinal)).ToArray();
            if (parts.Length == 0) throw new InvalidDataException($"Photo subject {id}: no model part named {node}* in hall {PropsPhotoHall}; its photograph could never be taken.");
            var bounds = parts[0].bounds;
            foreach (var part in parts.Skip(1)) bounds.Encapsulate(part.bounds);
            if (glass) radius = PropsGlassReach(bounds.center, radius);
            var obj = new GameObject($"Photo subject · {id}", typeof(MuseumSubject));
            obj.transform.SetParent(root, false);
            obj.transform.position = bounds.center;
            var subject = obj.GetComponent<MuseumSubject>();
            subject.subject = (int)id;
            subject.radius = radius;
            Debug.Log($"Photo subject {id}: centre {bounds.center} from {parts.Length} part(s), radius {radius:F2} m.");
        }

        /// <summary>
        /// How far from the cannon's centre a line of sight from the route first meets its case: the subject's
        /// radius must reach the glass. At least <paramref name="least"/>, at most 2.4 m.
        /// </summary>
        private static float PropsGlassReach(Vector3 centre, float least)
        {
            var route = Walk();
            float reach = 0f;
            for (int i = 0; i < route.samples.Length; i += 3)
            {
                Vector3 eye = route.samples[i].Eye;
                float distance = Vector3.Distance(eye, centre);
                if (distance > 9f || distance < .1f || Mathf.Abs(eye.y - centre.y) > 3f) continue;
                if (!Physics.Raycast(eye, (centre - eye) / distance, out var hit, distance, PropsMask, PropsSolid)) continue;
                string name = hit.collider.name;
                if (name.IndexOf("Cannon", StringComparison.Ordinal) < 0 && name.IndexOf("Artillery", StringComparison.Ordinal) < 0) continue;
                reach = Mathf.Max(reach, Vector3.Distance(hit.point, centre));
            }
            return Mathf.Clamp(reach + .15f, least, 2.4f);
        }

        /// <summary>CinemaFilm on the renderer that carries the cinema screen's material (08_Photo_Cinema_Screen).</summary>
        private static void PropsCinema(Transform root)
        {
            var screen = root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.sharedMaterials.Any(m => m &&
                (AssetDatabase.GetAssetPath(m).EndsWith("/08_Photo_Cinema_Screen.mat", StringComparison.Ordinal) || m.name == "Photo_Cinema_Screen")));
            if (!screen)
            {
                Debug.LogWarning("Story props: no renderer with the cinema screen material in hall 8; the film plays without the screen.");
                return;
            }
            var film = screen.GetComponent<CinemaFilm>();
            if (!film) film = screen.gameObject.AddComponent<CinemaFilm>();
            film.screen = screen;
            Debug.Log($"Story props: CinemaFilm on {screen.name}.");
        }

        // =====================================================================================
        // Shared helpers.
        // =====================================================================================

        private static Vector3 PropsFeet(int sample)
        {
            var route = Walk();
            return route.samples[sample].Eye - Vector3.up * route.eyeHeight;
        }

        /// <summary>The hall of the route sample nearest to a floor point, on the same storey; -1 if none.</summary>
        private static int PropsHallAt(Vector3 floor)
        {
            var route = Walk();
            int hall = -1;
            float best = float.PositiveInfinity;
            foreach (var sample in route.samples)
            {
                if (Mathf.Abs(sample.Eye.y - route.eyeHeight - floor.y) > 1.2f) continue;
                float dx = sample.Eye.x - floor.x, dz = sample.Eye.z - floor.z, d = dx * dx + dz * dz;
                if (d < best)
                {
                    best = d;
                    hall = sample.room;
                }
            }
            return hall;
        }

        /// <summary>The feet of the route sample nearest to a point among those near a floor height.</summary>
        private static Vector3 PropsNearestFeet(Vector3 point, float level)
        {
            var route = Walk();
            Vector3 best = point;
            float bestDistance = float.PositiveInfinity;
            foreach (var sample in route.samples)
            {
                Vector3 feet = sample.Eye - Vector3.up * route.eyeHeight;
                if (Mathf.Abs(feet.y - level) > .3f) continue;
                float d = new Vector2(feet.x - point.x, feet.z - point.z).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = feet;
                }
            }
            return best;
        }

        /// <summary>Solid, level floor under a point at about <paramref name="level"/>.</summary>
        private static bool PropsFloor(Vector3 near, float level, float tolerance, out Vector3 floor)
        {
            floor = new Vector3(near.x, level, near.z);
            var start = new Vector3(near.x, level + .6f, near.z);
            if (!Physics.Raycast(start, Vector3.down, out var hit, .6f + tolerance + .3f, PropsMask, PropsSolid)) return false;
            if (hit.normal.y < .8f || Mathf.Abs(hit.point.y - level) > tolerance || PropsNotBuilding(hit.collider)) return false;
            floor = hit.point;
            return true;
        }

        private static Quaternion PropsFacing(Vector3 from, Vector3 toward)
        {
            Vector3 d = toward - from;
            d.y = 0f;
            return Quaternion.LookRotation(d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward, Vector3.up);
        }

        private static MuseumSite PropsSite(Transform root, SiteAction action, int number) =>
            root.gameObject.scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumSite>(true))
                .FirstOrDefault(s => s.action == action && s.number == number);

        // ---- materials: assets under Assets/CampaignStage/Story, configured once per run.

        private static readonly Dictionary<string, Material> propsMaterials = new();

        private static Material PropsBrass() => PropsMaterial("Story_Brass", new Color(.78f, .60f, .30f), .62f, .9f, true);
        private static Material PropsTin() => PropsMaterial("Story_Tin_Metal", new Color(.66f, .66f, .62f), .5f, .8f, true);
        private static Material PropsIron() => PropsMaterial("Story_Iron_Lock", new Color(.07f, .07f, .07f), .4f, .6f, true);

        /// <summary>
        /// A URP Lit material kept as an asset (loaded by path, so scene references survive regeneration).
        /// <paramref name="finish"/>: given the museum's projected surface finish by its name, as the hall's
        /// look pass gives every untextured material (brass, rope, wood, metal), so that parts outside the hall
        /// root look the same as parts inside it. Glowing and textured ones keep URP Lit.
        /// </summary>
        private static Material PropsMaterial(string name, Color colour, float smooth, float metal, bool finish, Color glow = default, Texture2D map = null)
        {
            if (propsMaterials.TryGetValue(name, out var known) && known) return known;
            string folder = Generated + "/Story";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Generated, "Story");
            string path = $"{folder}/{name}.mat";
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", colour);
            material.SetTexture("_BaseMap", map);
            material.SetFloat("_Smoothness", smooth);
            material.SetFloat("_Metallic", metal);
            if (glow.maxColorComponent > 0f)
            {
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                material.SetColor("_EmissionColor", glow);
                material.SetTexture("_EmissionMap", map);
            }
            else
            {
                material.DisableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                material.SetColor("_EmissionColor", Color.black);
            }
            if (finish && !map && glow.maxColorComponent <= 0f) LookRig.Finish(material, name, PropsStoneHall, null);
            EditorUtility.SetDirty(material);
            propsMaterials[name] = material;
            return material;
        }

        // ---- shapes: Unity primitives with their colliders removed.

        /// <summary>
        /// A primitive without a collider. <paramref name="world"/>: position and rotation are world values,
        /// else local to <paramref name="parent"/>. Small parts cast no shadow.
        /// </summary>
        private static GameObject PropsPart(PrimitiveType type, string name, Transform parent, Vector3 position, Quaternion rotation, Vector3 scale, Material material, bool world, bool shadow)
        {
            var part = GameObject.CreatePrimitive(type);
            part.name = name;
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            if (world) part.transform.SetPositionAndRotation(position, rotation);
            else
            {
                part.transform.localPosition = position;
                part.transform.localRotation = rotation;
            }
            part.transform.localScale = scale;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            return part;
        }

        /// <summary>An upright cylinder standing on <paramref name="foot"/> (local to the parent unless <paramref name="world"/>).</summary>
        private static GameObject PropsCylinder(string name, Transform parent, Vector3 foot, float radius, float height, Material material, bool shadow, bool world = false) =>
            PropsPart(PrimitiveType.Cylinder, name, parent, foot + Vector3.up * (height * .5f), Quaternion.identity, new Vector3(radius * 2f, height * .5f, radius * 2f), material, world, shadow);

        private static GameObject PropsBall(string name, Transform parent, Vector3 centre, Vector3 size, Material material, bool world = false) =>
            PropsPart(PrimitiveType.Sphere, name, parent, centre, Quaternion.identity, size, material, world, false);

        private static GameObject PropsBlock(string name, Transform parent, Vector3 centre, Quaternion rotation, Vector3 size, Material material, bool shadow, bool world = false) =>
            PropsPart(PrimitiveType.Cube, name, parent, centre, rotation, size, material, world, shadow);

        /// <summary>A thin cylinder from a to b (world points), a little longer so the joints of a rope close.</summary>
        private static GameObject PropsRod(string name, Transform parent, Vector3 a, Vector3 b, float radius, Material material)
        {
            Vector3 along = b - a;
            float length = along.magnitude + .012f;
            return PropsPart(PrimitiveType.Cylinder, name, parent, (a + b) * .5f, Quaternion.FromToRotation(Vector3.up, along.normalized),
                new Vector3(radius * 2f, length * .5f, radius * 2f), material, true, false);
        }

        /// <summary>
        /// A blank brass plate. The returned transform is unscaled and lies on the plate's front face, its
        /// forward axis out of the face toward the reader (MuseumPlate letters it there); the metal is a child
        /// behind it. <paramref name="local"/>: position and rotation are local to the parent.
        /// </summary>
        private static Transform PropsPlate(string name, Transform parent, Vector3 face, Quaternion rotation, Vector2 size, float thickness, Material material, bool local)
        {
            var plate = new GameObject(name).transform;
            plate.SetParent(parent, false);
            if (local)
            {
                plate.localPosition = face;
                plate.localRotation = rotation;
            }
            else plate.SetPositionAndRotation(face, rotation);
            PropsBlock("Plate", plate, new Vector3(0f, 0f, -thickness * .5f), Quaternion.identity, new Vector3(size.x, size.y, thickness), material, false);
            return plate;
        }

        // =====================================================================================
        // Developer aid: an unattended check of what the props put into the generated scenes.
        // ANTEP_TARGET=StandaloneOSX bash Tools/unity_queue.sh props-run AntepMuseum.Editor.CampaignScenes.PropsRun
        // ANTEP_TARGET=StandaloneOSX bash Tools/unity_queue.sh props-check AntepMuseum.Editor.CampaignScenes.PropsCheck
        // =====================================================================================

        /// <summary>
        /// Opens each gate's hall with the next hall of the course (scenes as last generated) and logs what
        /// bounds its opening: the colliders within 4 m, and the jamb rays at offsets along the route.
        /// Nothing is saved.
        /// ANTEP_TARGET=StandaloneOSX bash Tools/unity_queue.sh props-probe AntepMuseum.Editor.CampaignScenes.PropsProbe
        /// </summary>
        public static void PropsProbe()
        {
            var route = Walk();
            for (int g = 0; g < Quest.Gates.Length; g++)
            {
                var row = Quest.Gates[g];
                int next = PropsCourse[Array.IndexOf(PropsCourse, row.Hall) + 1];
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var own = EditorSceneManager.OpenScene(ScenePath(row.Hall), OpenSceneMode.Additive);
                var beside = EditorSceneManager.OpenScene(ScenePath(next), OpenSceneMode.Additive);
                Physics.SyncTransforms();
                PropsOpening(row, out var centre, out var forward);
                Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
                var lines = new List<string> { $"PROBE gate {row.Id} hall {row.Hall}+{next}: centre {centre:F2} forward {forward:F2} right {right:F2}; " +
                    $"#{row.First} {route.samples[row.First].Eye:F2} #{row.Last} {route.samples[row.Last].Eye:F2} stand #{row.Stand} {PropsFeet(row.Stand):F2} resume #{row.Resume} {PropsFeet(row.Resume):F2}" };
                for (int k = -12; k <= 12; k++)
                {
                    float along = k * .1f;
                    var text = new List<string>();
                    foreach (float height in PropsJambHeights)
                    {
                        Vector3 origin = centre + forward * along + Vector3.up * height;
                        string l = PropsJamb(origin, -right, out float dl, out string nl) ? $"{dl:F2} {nl}" : "-";
                        string r = PropsJamb(origin, right, out float dr, out string nr) ? $"{dr:F2} {nr}" : "-";
                        text.Add($"{height:F1}: L {l} | R {r}");
                    }
                    lines.Add($"  along {along:+0.0;-0.0}: " + string.Join("  ;  ", text));
                }
                foreach (var scene in new[] { own, beside })
                    foreach (var collider in scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Collider>(true)))
                    {
                        var b = collider.bounds;
                        if (b.size == Vector3.zero) b = new Bounds(collider.transform.position, Vector3.zero);
                        var nearest = b.ClosestPoint(centre + Vector3.up);
                        if (Vector3.Distance(nearest, centre + Vector3.up) > 4f) continue;
                        lines.Add($"  collider [{scene.name}] {collider.GetType().Name} '{collider.name}' parent '{(collider.transform.parent ? collider.transform.parent.name : "-")}' " +
                                  $"enabled {collider.enabled} active {collider.gameObject.activeInHierarchy} trigger {collider.isTrigger} layer {collider.gameObject.layer} min {b.min:F2} max {b.max:F2}");
                    }
                foreach (var scene in new[] { own, beside })
                    foreach (var renderer in scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Renderer>(true)))
                    {
                        string n = renderer.name;
                        if (n.IndexOf("Jamb", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("Door", StringComparison.OrdinalIgnoreCase) < 0 &&
                            n.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("Boundary", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var b = renderer.bounds;
                        if (Vector3.Distance(b.ClosestPoint(centre + Vector3.up), centre + Vector3.up) > 3f) continue;
                        lines.Add($"  renderer [{scene.name}] '{n}' collider {(renderer.GetComponent<Collider>() ? "yes" : "no")} min {b.min:F2} max {b.max:F2}");
                    }
                Debug.Log(string.Join("\n", lines));
                // The fitting itself, as FitStoryProps runs it, without saving.
                var found = own.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumGate>(true)).FirstOrDefault(x => x.gate == g);
                try
                {
                    if (!found) throw new InvalidDataException("no MuseumGate in the saved scene");
                    PropsFitGate(found, row);
                    Debug.Log($"PROBE FIT {row.Id}: ok");
                }
                catch (Exception e)
                {
                    Debug.Log($"PROBE FIT {row.Id}: FAILED {e.Message}");
                }
                EditorSceneManager.CloseScene(beside, true);
                EditorSceneManager.CloseScene(own, true);
            }
        }

        /// <summary>Generates every scene, then checks the props in them.</summary>
        public static void PropsRun()
        {
            Generate();
            PropsCheck();
        }

        /// <summary>
        /// Opens Memory.unity and the nine halls and checks: five gates in their halls with disabled blockers;
        /// the walking route passes with the blockers as saved; with all five enabled the route is stopped only
        /// at the openings, each by its own blocker; three boxes, the alcoves, the stone plaque; four
        /// MuseumPast with the set of 4 inactive and far from the boxes; flames and plates; subjects; the
        /// CinemaFilm; the pictures in Memory.unity; no Light and no stray collider. Nothing is saved.
        /// </summary>
        public static void PropsCheck()
        {
            var problems = new List<string>();
            void Need(bool yes, string what)
            {
                if (!yes) problems.Add(what);
            }
            var route = Walk();
            EditorSceneManager.OpenScene(Scenes + "/Memory.unity", OpenSceneMode.Single);
            var halls = new Scene[9];
            for (int i = 0; i < 9; i++) halls[i] = EditorSceneManager.OpenScene(ScenePath(i), OpenSceneMode.Additive);
            Physics.SyncTransforms();
            T[] In<T>(Scene scene) where T : Component => scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<T>(true)).ToArray();
            T[] All<T>() where T : Component => halls.SelectMany(s => In<T>(s)).ToArray();

            // Gates.
            var gates = new MuseumGate[Quest.GateCount];
            for (int g = 0; g < Quest.GateCount; g++)
            {
                int id = g;
                var found = Enumerable.Range(0, 9).SelectMany(h => In<MuseumGate>(halls[h]).Where(x => x.gate == id).Select(x => (gate: x, hall: h))).ToArray();
                Need(found.Length == 1, $"gate {(GateId)g}: {found.Length} objects");
                if (found.Length != 1) continue;
                gates[g] = found[0].gate;
                Need(found[0].hall == Quest.Gates[g].Hall, $"gate {(GateId)g} in hall {found[0].hall}, expected {Quest.Gates[g].Hall}");
                var box = gates[g].blocker as BoxCollider;
                Need(box && !box.enabled && !box.isTrigger, $"gate {(GateId)g}: blocker missing, enabled or a trigger");
                Need(gates[g].rope && gates[g].lamp && gates[g].plaque, $"gate {(GateId)g}: rope, lamp or plaque missing");
                if (box) Debug.Log($"Props check: gate {(GateId)g} blocker {box.size.x:F2} m wide, jamb to jamb {box.size.x - 2f * PropsIntoWall:F2} m.");
            }
            Need(All<MuseumGate>().Length == Quest.GateCount, $"{All<MuseumGate>().Length} MuseumGate objects in the halls");

            // The passage check as the project runs it: blockers as saved.
            RouteProbe.Scan();
            var inTheWay = RouteProbe.LastBlockers.Where(n => !n.Contains("Passenger gate")).ToArray();
            Need(inTheWay.Length == 0, "the walking route is blocked by " + string.Join("; ", inTheWay));
            Debug.Log($"Props check: passage with the blockers as saved: {(inTheWay.Length == 0 ? "clear" : string.Join("; ", inTheWay))}.");

            // The inverse: every blocker on, the route must be stopped at the openings only, each by its own blocker.
            var blockers = new Dictionary<Collider, int>();
            for (int g = 0; g < Quest.GateCount; g++)
                if (gates[g] && gates[g].blocker) blockers[gates[g].blocker] = g;
            foreach (var b in blockers.Keys) b.enabled = true;
            Physics.SyncTransforms();
            var stops = new List<(int sample, Collider by)>();
            const float radius = .28f, height = 1.77f, skin = .03f, step = .25f;
            for (int i = 0; i + 2 < route.samples.Length; i += 2)
            {
                Vector3 a = PropsFeet(i), b = PropsFeet(i + 2), move = b - a;
                float length = move.magnitude;
                if (length < .01f) continue;
                Vector3 low = a + Vector3.up * (radius + step + skin), high = a + Vector3.up * (height - radius);
                if (Physics.CapsuleCast(low, high, radius, move / length, out var hit, length, PropsMask, PropsSolid)) stops.Add((i, hit.collider));
                else
                {
                    var inside = Physics.OverlapCapsule(low, high, radius - .02f, PropsMask, PropsSolid);
                    if (inside.Length > 0) stops.Add((i, inside[0]));
                }
            }
            foreach (var b in blockers.Keys) b.enabled = false;
            var places = new List<string>();
            foreach (var group in stops.Where(s => !(s.by.name.Contains("Passenger gate") || s.by.transform.parent && s.by.transform.parent.name.Contains("Passenger gate")))
                         .GroupBy(s => s.by))
            {
                var runs = new List<(int from, int to)>();
                foreach (int s in group.Select(x => x.sample).OrderBy(x => x))
                    if (runs.Count > 0 && s - runs[runs.Count - 1].to <= 6) runs[runs.Count - 1] = (runs[runs.Count - 1].from, s);
                    else runs.Add((s, s));
                if (!blockers.TryGetValue(group.Key, out int g))
                {
                    Need(false, $"with the blockers on, the route is also stopped by {group.Key.name} at " + string.Join(", ", runs.Select(r => $"#{r.from}-#{r.to}")));
                    continue;
                }
                var row = Quest.Gates[g];
                int width = row.Last - row.First;
                foreach (var (from, to) in runs)
                {
                    bool atOpening = to >= row.First - 12 && from <= row.Last + 12 ||
                                     row.Clear <= Quest.RouteEnd && to >= row.BehindTo - width - 12 && from <= row.BehindTo + 12;
                    Need(atOpening, $"gate {row.Id} stops the route away from its opening at #{from}-#{to}");
                    places.Add($"{row.Id} #{from}-#{to}");
                }
            }
            for (int g = 0; g < Quest.GateCount; g++)
            {
                var gate = gates[g];
                Need(gate && stops.Any(s => s.by == gate.blocker), $"gate {(GateId)g}: its blocker stops nothing when enabled");
            }
            Debug.Log($"Props check: with all five blockers on, the route is stopped at {places.Count} place(s): {string.Join("; ", places)}.");

            // The stone room.
            var stoneHall = halls[PropsStoneHall];
            var boxes = In<MuseumBox>(stoneHall);
            Need(boxes.Length == 3 && All<MuseumBox>().Length == 3, $"{All<MuseumBox>().Length} MuseumBox objects");
            for (int i = 0; i < 3; i++)
            {
                int spot = (int)SpotId.BoxLeft + i;
                var box = boxes.FirstOrDefault(x => x.spot == spot);
                Need(box, $"no box {(SpotId)spot}");
                if (!box) continue;
                Vector3 bench = Quest.Benches[Quest.BoxBenches[i]];
                Need(new Vector2(box.transform.position.x - bench.x, box.transform.position.z - bench.z).magnitude < .4f, $"box {(SpotId)spot} is not on bench {Quest.BoxBenches[i] + 1}");
                var site = box.GetComponent<MuseumSite>();
                Need(site && site.action == SiteAction.Spot && site.number == spot && site.room == PropsStoneHall, $"box {(SpotId)spot}: its site is wrong");
                Need(box.lid && box.mark && box.mark.sharedMaterial && box.mark.sharedMaterial.GetTexture("_BaseMap"), $"box {(SpotId)spot}: lid or mark missing");
            }
            var sealBox = boxes.OrderBy(x => Vector3.Distance(x.transform.position, Quest.Benches[2])).FirstOrDefault();
            Need(sealBox && sealBox.spot == (int)SpotId.BoxSeal, "the box nearest bench 3 is not BoxSeal");
            var ownParts = stoneHall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Renderer>(true))
                .Where(r => r.GetComponentInParent<MuseumBox>(true) || r.GetComponentInParent<MuseumPast>(true)).ToArray();
            Need(ownParts.All(r => new Vector2(r.transform.position.x - Quest.Benches[0].x, r.transform.position.z - Quest.Benches[0].z).magnitude > 1.5f),
                "something of the props stands on the first bench");
            // the fourth alcove's "Askerler" panel names real people (Kılıç Ali, Özdemir Bey): no box there.
            Need(boxes.All(b => new Vector2(b.transform.position.x - Quest.Benches[3].x, b.transform.position.z - Quest.Benches[3].z).magnitude > 1.5f),
                "a box stands on the fourth bench, under the panel that names real people");
            Need(boxes.All(b => boxes.All(o => o == b || Vector3.Distance(o.transform.position, b.transform.position) > .45f)), "two boxes overlap on one bench");
            var spots = In<MuseumSite>(stoneHall).Where(s => s.action == SiteAction.Spot).Select(s => s.number).ToArray();
            foreach (var spot in new[] { SpotId.AlcoveThird, SpotId.AlcoveFourth, SpotId.BoxLeft, SpotId.BoxSeal, SpotId.BoxRight })
                Need(spots.Count(n => n == (int)spot) == 1, $"site {spot}: {spots.Count(n => n == (int)spot)}");
            Need(!spots.Contains((int)SpotId.AlcoveFirst), "AlcoveFirst was generated");
            // The cast's StampSites stops the generation when a story site is counted in another hall than its room.
            foreach (var site in In<MuseumSite>(stoneHall).Where(s => s.action == SiteAction.Spot && s.number >= (int)SpotId.AlcoveThird && s.number <= (int)SpotId.BoxRight))
            {
                int hall = PropsHallAt(site.transform.position);
                Need(hall == site.room, $"site {(SpotId)site.number}: room {site.room} but counted in hall {hall} by the route");
                Debug.Log($"Props check: site {(SpotId)site.number} at {site.transform.position}: room {site.room}, the nearest route sample on its storey is in hall {hall}.");
            }
            Need(stoneHall.GetRootGameObjects().Any(o => o.transform.Find(PropsStonePlaqueName)), "no stone plaque");

            // The four moments.
            var pasts = All<MuseumPast>();
            for (int m = 1; m <= 4; m++)
            {
                int moment = m;
                var found = pasts.Where(p => p.moment == moment).ToArray();
                Need(found.Length == 1 && found[0].hearth, $"moment {m}: {found.Length} MuseumPast");
                if (found.Length == 1) Debug.Log($"Props check: moment {m} in {found[0].gameObject.scene.name}, lantern at {(found[0].hearth ? found[0].hearth.position.ToString() : "-")}.");
            }
            var four = pasts.FirstOrDefault(p => p.moment == 4);
            if (four)
            {
                Need(four.set && !four.set.activeSelf && four.shot, "moment 4: set missing or active, or no shot");
                Need(four.gameObject.scene == stoneHall, "moment 4 is not in the stone room's scene");
                if (four.set)
                {
                    var parts = four.set.GetComponentsInChildren<Transform>(true).Where(t => t.parent == four.set.transform).Select(t => t.position).ToArray();
                    float nearest = parts.Min(p => Enumerable.Range(1, 3).Min(i => new Vector2(p.x - Quest.Benches[i].x, p.z - Quest.Benches[i].z).magnitude));
                    Vector3 mark = PropsFeet(PropsSetSample);
                    Need(nearest >= PropsSetFromBoxes, $"moment 4: the set is {nearest:F2} m from a box bench");
                    Need(new Vector2(four.transform.position.x - mark.x, four.transform.position.z - mark.z).magnitude <= PropsSetReach + .01f, "moment 4: the set is more than 2.5 m from #6160");
                    Need(four.set.GetComponentInChildren<VisitorWalk>(true), "moment 4: no young Halil");
                    Debug.Log($"Props check: moment 4 set saved inactive, {nearest:F2} m from the nearest box bench.");
                }
            }

            // Keepers, subjects, cinema.
            var keepers = All<MuseumKeeper>().Where(k => k.keeper != (int)KeeperId.Halil && !k.GetComponentInParent<MuseumPast>(true)).ToArray();
            foreach (var keeper in keepers)
                Need(keeper.flame && keeper.plate && !keeper.lamp, $"keeper {keeper.keeper}: flame or plate missing, or a Light set");
            Debug.Log($"Props check: {keepers.Length} keeper(s) with a kandil and a name plate.");
            // Trial while the cast's MuseumKeeper components are not in these scenes: give every guide who already
            // stands at a keeper's site a temporary MuseumKeeper and build the kandil and the plate (nothing is saved).
            int tried = 0;
            foreach (var site in All<MuseumSite>().Where(s => s.guide && !s.GetComponent<MuseumKeeper>()).ToArray())
            {
                int id = Array.FindIndex(Quest.Keepers, k => k.Site == site.action && k.Number == site.number);
                if (id < 0 || id == (int)KeeperId.Halil) continue;
                var trial = site.gameObject.AddComponent<MuseumKeeper>();
                trial.keeper = id;
                trial.figure = site.guide.gameObject;
                tried++;
                bool built = PropsKeeper(trial);
                Need(built && trial.flame && trial.plate && !trial.lamp, $"keeper trial {(KeeperId)id}: no kandil or plate built");
                if (!built || !trial.flame || !trial.plate) continue;
                Need(trial.flame.sharedMaterial && trial.flame.sharedMaterial.IsKeywordEnabled("_EMISSION"), $"keeper trial {(KeeperId)id}: the flame does not glow");
                Need(trial.plate.GetComponentsInChildren<Collider>(true).Length == 0 && trial.plate.GetComponentsInChildren<Light>(true).Length == 0,
                    $"keeper trial {(KeeperId)id}: a collider or a Light under the plate");
                Vector3 kandil = trial.flame.transform.parent.position, plate = trial.plate.transform.position, feet = trial.figure.transform.position;
                Debug.Log($"Props check: keeper trial {(KeeperId)id} at {site.name}: plate {plate} ({Vector3.Distance(plate, feet):F2} m from the feet, " +
                          $"{(OnWalk(new Vector3(plate.x, feet.y, plate.z), .55f) ? "ON" : "off")} the walked line), kandil {kandil} " +
                          $"({Vector3.Distance(kandil, feet):F2} m, {(OnWalk(kandil, .5f) ? "ON" : "off")} the walked line), plate faces the site: " +
                          $"{Vector3.Dot(trial.plate.transform.forward, (site.transform.position - plate).normalized) > .3f}.");
            }
            Debug.Log($"Props check: keeper trial on {tried} guide(s) standing at keepers' sites.");
            var subjects = In<MuseumSubject>(halls[PropsPhotoHall]);
            foreach (var id in new[] { SubjectId.Portrait, SubjectId.Defender, SubjectId.Cannon })
                Need(subjects.Count(s => s.subject == (int)id) == 1, $"photo subject {id}");
            var films = In<CinemaFilm>(halls[PropsCinemaHall]);
            Need(films.Length == 1 && films[0].screen, "CinemaFilm on the cinema screen");

            // No Light, and no collider of the props near the route but the blockers.
            var mine = new List<GameObject>();
            mine.AddRange(All<MuseumGate>().Select(x => x.gameObject));
            mine.AddRange(All<MuseumBox>().Select(x => x.gameObject));
            mine.AddRange(pasts.Select(x => x.gameObject));
            mine.AddRange(All<MuseumSubject>().Select(x => x.gameObject));
            mine.AddRange(keepers.Where(k => k.plate).Select(k => k.plate));
            mine.AddRange(halls.SelectMany(h => h.GetRootGameObjects()).Select(o => o.transform.Find(PropsStonePlaqueName)).Where(t => t).Select(t => t.gameObject));
            foreach (var obj in mine)
            {
                Need(obj.GetComponentsInChildren<Light>(true).Length == 0, $"a Light under {obj.name}");
                foreach (var collider in obj.GetComponentsInChildren<Collider>(true))
                {
                    var gate = collider.GetComponentInParent<MuseumGate>(true);
                    if (gate && gate.blocker == collider) continue;
                    Need(!collider.enabled || !OnWalk(collider.transform.position, .95f), $"collider {collider.name} under {obj.name} within 0.95 m of the route");
                }
            }

            // Pictures in Memory.unity.
            var game = Object.FindFirstObjectByType<MuseumGame>();
            Need(game, "no MuseumGame in Memory.unity");
            if (game)
            {
                var data = new SerializedObject(game);
                var stills = data.FindProperty("filmStills");
                var seal = data.FindProperty("sealArt");
                var marks = data.FindProperty("boxMarks");
                Need(stills != null && stills.arraySize == PropsStillCount, "film stills");
                if (stills != null)
                    for (int i = 0; i < stills.arraySize; i++)
                        Need(AssetDatabase.GetAssetPath(stills.GetArrayElementAtIndex(i).objectReferenceValue) == $"{PropsFilmFolder}/still{i + 1:00}.png", $"film still {i + 1}");
                Need(seal != null && AssetDatabase.GetAssetPath(seal.objectReferenceValue) == $"{PropsMarksFolder}/seal.png", "seal picture");
                Need(marks != null && marks.arraySize == 3, "three box marks");
                if (marks != null)
                    for (int i = 0; i < marks.arraySize; i++)
                        Need(AssetDatabase.GetAssetPath(marks.GetArrayElementAtIndex(i).objectReferenceValue) == $"{PropsMarksFolder}/{PropsMarkFiles[i]}.png", $"box mark {i} ({PropsMarkFiles[i]})");
            }

            if (problems.Count > 0) throw new InvalidDataException("Props check failed: " + string.Join(" | ", problems));
            Debug.Log("PROPS CHECK OK: five gates (blockers saved disabled and the route passes; enabled, they stop it only at their openings), three boxes, " +
                      "two dry alcoves, the stone plaque, four moments (the set of 4 inactive), keepers, three photo subjects, the cinema screen, the pictures in Memory.unity.");
        }
    }
}
