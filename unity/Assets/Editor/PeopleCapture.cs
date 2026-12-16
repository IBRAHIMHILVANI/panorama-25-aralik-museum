using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Headless review of how a generated person STANDS and MOVES with the game's own controller,
    /// under the lighting of the hall the cast put them in. Opens the generated scenes as
    /// <see cref="LookCapture"/> does and writes to Logs/look/people/&lt;tag&gt;:
    ///
    /// place_* the person where the cast put them: from the visitor's eye on the walking route,
    /// and from 1.2 m as in a conversation (standing, talking, giving), the head turned to
    /// the visitor by the ENGINE's own look-at (the IK pass VisitorWalk drives)
    /// stance_* on open floor in the same hall: the standing motion of generated people against the
    /// game's own Idle, talking and the gestures, front and side; ankles, soles and face in Measures
    /// &lt;clip&gt;_&lt;moment&gt;_&lt;view&gt; (part "motion") every clip, whole figure and close views of the joints
    /// pair_* (part "pair") beside the library mannequin in the same pose
    /// Try* (part "try") posed by clips of the motion library that the game does not bake
    /// Measures.txt the numbers behind the pictures
    ///
    /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.PeopleCapture.Run
    /// [-peopleId katip_sabri] [-peopleTag sabri] [-peopleOnly place,stance,motion,pair,try] [-peopleHall 3] [-peopleFill 0.5]
    ///
    /// Run without -nographics. Regenerate the scenes first (CampaignScenes.Verify) so the person is cast.
    /// Default parts: place and stance.
    /// </summary>
    internal static partial class PeopleCapture
    {
        // clip, moments (share of the clip's length)
        private static readonly (string clip, float[] moments)[] Study =
        {
            ("Idle", new[] { .13f, .6f }),
            ("Walk", new[] { 0f, .25f, .5f, .75f }),
            ("WalkFormal", new[] { 0f, .25f }),
            ("Talk", new[] { .15f, .45f, .8f }),
            ("Give", new[] { .3f, .5f, .7f }),
            ("Show", new[] { .5f }),
            ("Interact", new[] { .5f }),
            ("TurnLeft", new[] { .35f, .7f }),
            ("Sit", new[] { .3f }),
            ("SitTalk", new[] { .45f }),
        };
        // Clips of the motion library that the game does not bake, tried on the person as they are.
        private static readonly (string clip, float[] moments)[] Trials =
        {
            ("Counter_Idle_Loop", new[] { .2f, .6f }),
            ("Idle_LookAround_Loop", new[] { .3f, .7f }),
            ("Sitting_Idle02_Loop", new[] { .3f }),
        };
        private static readonly (string clip, float moment)[] Pairs =
        {
            ("Idle", .13f), ("Walk", .25f), ("Walk", .5f), ("Talk", .45f), ("Give", .5f), ("Sit", .3f)
        };
        private static readonly (string human, HumanBodyBones bone, HumanBodyBones child)[] Limbs =
        {
            ("L upper arm", HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), ("L forearm", HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            ("R upper arm", HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), ("R forearm", HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            ("L thigh", HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg), ("L shin", HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            ("R thigh", HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg), ("R shin", HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
            ("spine", HumanBodyBones.Hips, HumanBodyBones.Neck)
        };

        private static string folder;
        // The head bone's turn in the person's resting figure, from the figure's own axes: the face as delivered looks along forward.
        private static Quaternion headRest = Quaternion.identity;
        private static float stature = 1.7f;
        private static Camera camera;
        private static Light fill;
        private static float fillPower;
        private static int written;

        public static void Run()
        {
            ShaderUtil.allowAsyncCompilation = false;
            // The player's own figure, whoever plays it (a generated person or the mannequin).
            if ((Arg("-peopleOnly") ?? "").Split(',').Contains("visitor")) { Visitor(); return; }
            var people = GeneratedPeople.Everyone().ToArray();
            string id = Arg("-peopleId") ?? people.FirstOrDefault()?.id;
            var person = people.FirstOrDefault(p => p.id == id);
            if (person == null) throw new InvalidDataException($"People capture: '{id}' is not listed in {GeneratedPeople.Listing}.");
            string[] only = (Arg("-peopleOnly") ?? "place,stance").Split(',');
            bool Wanted(string part) => only.Contains(part);
            fillPower = float.TryParse(Arg("-peopleFill"), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : .45f;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "people", Arg("-peopleTag") ?? id);
            Directory.CreateDirectory(folder);
            written = 0;
            stature = person.stature;

            string skullName = person.avatar.humanDescription.human.First(b => b.humanName == "Head").boneName;
            var skullAtRest = person.prefab.GetComponentsInChildren<Transform>(true).First(t => t.name == skullName);
            headRest = Quaternion.Inverse(person.prefab.transform.rotation) * skullAtRest.rotation;

            // The hall the cast put the person in: the scene whose guide carries their avatar.
            Scene main = default, hall = default;
            Animator cast = null;
            int hallId = -1;
            var halls = int.TryParse(Arg("-peopleHall"), out int asked) ? new[] { asked } : Enumerable.Range(0, 9).ToArray();
            foreach (int candidate in halls)
            {
                string path = $"Assets/Scenes/Campaign/Museum{candidate:00}.unity";
                if (!File.Exists(path)) continue;
                main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                hall = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                cast = hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Animator>(true))
                    .FirstOrDefault(a => a.GetComponent<VisitorWalk>() && a.avatar == person.avatar);
                if (cast) { hallId = candidate; break; }
            }
            if (!cast) throw new InvalidDataException($"People capture: {person.name} stands in none of the generated halls. Regenerate the scenes (CampaignScenes.Verify) after listing the role.");
            SceneManager.SetActiveScene(main);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();

            // Other guides stand naturally; the person's own lamp burns as it does while they still hold something.
            var guides = hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Animator>(true)).Where(a => a.GetComponent<VisitorWalk>()).ToArray();
            int stance = 0;
            foreach (var guide in guides) Pose(guide, "Idle", .13f + .21f * (stance++ % 4));
            foreach (var keeper in hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumKeeper>(true)))
                keeper.Set(true, true);

            var rig = new GameObject("People capture", typeof(Camera));
            camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .05f; camera.farClipPlane = 460f;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(hallId, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            var mannequin = visitor ? visitor.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.GetComponent<VisitorWalk>()) : null;
            if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;

            // A soft light that travels with the camera, used only for the frames named "_fill":
            // dark wool under gallery spots hides the very folds this review is looking for.
            fill = new GameObject("Review fill", typeof(Light)).GetComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(1f, .97f, .92f);
            fill.shadows = LightShadows.None;
            fill.enabled = false;

            var notes = new StringBuilder();
            notes.AppendLine($"{person.name} ({person.id}) in hall {hallId}; figure scale {cast.transform.lossyScale.y:F4}, humanoid scale {cast.humanScale:F4}; " +
                $"motion {(cast.runtimeAnimatorController ? AssetDatabase.GetAssetPath(cast.runtimeAnimatorController) : "none")}; mannequin humanoid scale {(mannequin ? mannequin.humanScale : 0f):F4}");

            try
            {
                if (Wanted("place")) Place(cast, route, hallId, notes);
                if (Wanted("talk")) Talk(cast, visitor, mannequin, hall, route, hallId, notes);
                Vector3 spot = default, line = default;
                float room = 0f;
                if (Wanted("stance") || Wanted("motion") || Wanted("pair") || Wanted("try"))
                {
                    (spot, line, room) = OpenFloor(route, hallId, cast.transform.position);
                    notes.AppendLine($"study spot {spot} looking along {line}, {room:F2} m clear toward the camera");
                }
                if (Wanted("stance")) StanceStudy(cast, spot, line, room, notes);
                if (Wanted("motion")) Motion(cast, spot, line, room, notes);
                if (Wanted("pair") && mannequin) Pair(cast, mannequin, spot, line, room, notes);
                if (Wanted("try")) Try(cast, spot, line, room, notes);
            }
            finally
            {
                // A partial run keeps the other runs' measures beside its own.
                File.WriteAllText(Path.Combine(folder, $"Measures-{string.Join("-", only)}.txt"), notes.ToString());
                Object.DestroyImmediate(rig);
                Object.DestroyImmediate(fill.gameObject);
            }
            Debug.Log($"PEOPLE CAPTURE: {written} images in {folder}\n{notes}");
        }

        // ------------------------------------------------------------------ the visitor

        // Everything the visitor's figure plays in the game: Locomotion at the motor's own speeds (m/s), the lean
        // VisitorWalk gives a turn (roll) or a start (pitch), the tram seat, the glance and every gesture the story gives it.
        private static readonly (string label, string state, float speed, float pitch, float roll, bool seated, float[] moments)[] VisitorClips =
        {
            ("idle", VisitorMotion.Locomotion, 0f, 0f, 0f, false, new[] { .13f, .6f }),
            ("glance", VisitorMotion.IdleLook, 0f, 0f, 0f, false, new[] { .3f, .65f }),
            ("stroll", VisitorMotion.Locomotion, VisitorMotor.StrollSpeed, 0f, 0f, false, new[] { 0f, .5f }),
            ("walk", VisitorMotion.Locomotion, VisitorMotor.WalkSpeed, 0f, 0f, false, new[] { 0f, .25f, .5f, .75f }),
            ("run", VisitorMotion.Locomotion, VisitorMotor.JogSpeed, 0f, 0f, false, new[] { 0f, .25f, .5f, .75f }),
            ("sprint", VisitorMotion.Locomotion, VisitorMotor.RunSpeed, 0f, 0f, false, new[] { .25f, .75f }),
            ("turn-walk", VisitorMotion.Locomotion, VisitorMotor.WalkSpeed, 0f, 3f, false, new[] { .25f, .75f }),
            ("turn-run", VisitorMotion.Locomotion, VisitorMotor.RunSpeed, 0f, 6f, false, new[] { .25f, .75f }),
            ("set-off", VisitorMotion.Locomotion, VisitorMotor.WalkSpeed, 4f, 0f, false, new[] { .3f }),
            ("sit", VisitorMotion.Sit, 0f, 0f, 0f, true, new[] { .3f, .7f }),
            ("interact", nameof(VisitorGesture.Interact), 0f, 0f, 0f, false, new[] { .3f, .5f, .7f }),
            ("pickup", nameof(VisitorGesture.PickUp), 0f, 0f, 0f, false, new[] { .3f, .45f, .6f }),
            ("give", nameof(VisitorGesture.Give), 0f, 0f, 0f, false, new[] { .3f, .5f, .7f }),
            ("show", nameof(VisitorGesture.Show), 0f, 0f, 0f, false, new[] { .5f }),
            ("celebrate", nameof(VisitorGesture.Celebrate), 0f, 0f, 0f, false, new[] { .3f, .6f }),
            ("kneel", nameof(VisitorGesture.Kneel), 0f, 0f, 0f, false, new[] { .3f, .5f, .7f }),
            ("tired", nameof(VisitorGesture.Tired), 0f, 0f, 0f, false, new[] { .3f, .5f, .7f }),
        };

        /// <summary>
        /// The player's own figure, whoever plays it (a generated person or the mannequin), in every clip it plays, with
        /// the game's controller and the visitor's own foot grounding and lean (<see cref="VisitorGrounding"/>):
        /// visitor_&lt;clip&gt;_&lt;moment&gt;_behind from the third-person shoulder camera, as the player sees it (hall light)
        /// ..._side_fill, ..._front_fill the whole figure, with the review fill
        /// ..._head-back the back of the head from 0.9 m (hall light)
        /// ..._hip-back_fill the back of the hips and thighs from behind on the right, where a bag rides
        /// Measures-visitor.txt the motor's capsule and the figure's set-up, then soles and hips per pose
        /// On open floor in -peopleHall (default 2); with -peopleHall 0 the seated pose is taken where the tram ride seats the visitor.
        /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.PeopleCapture.Run -peopleOnly visitor [-peopleHall 2] [-peopleTag t] [-peopleClips walk,sit]
        /// </summary>
        public static void Visitor()
        {
            ShaderUtil.allowAsyncCompilation = false;
            int hallId = int.TryParse(Arg("-peopleHall"), out int asked) ? asked : 2;
            string[] clips = (Arg("-peopleClips") ?? "").Split(',').Where(s => s.Length > 0).ToArray();
            fillPower = float.TryParse(Arg("-peopleFill"), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : .45f;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "people", Arg("-peopleTag") ?? "visitor");
            Directory.CreateDirectory(folder);
            written = 0;
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            var hall = EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{hallId:00}.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var owner = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            var cast = owner ? owner.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.GetComponent<VisitorWalk>()) : null;
            if (!cast) throw new InvalidDataException("People capture: Memory.unity has no 'Museum visitor' with an animated figure.");
            var notes = new StringBuilder();
            notes.AppendLine(VisitorFacts(owner, cast));

            foreach (var guide in hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Animator>(true)).Where(a => a.GetComponent<VisitorWalk>()))
                Pose(guide, "Idle", .13f);
            foreach (var keeper in hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumKeeper>(true)))
                keeper.Set(true, true);
            var rig = new GameObject("People capture", typeof(Camera));
            camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .05f; camera.farClipPlane = 460f;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(hallId, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            foreach (var renderer in owner.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            fill = new GameObject("Review fill", typeof(Light)).GetComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(1f, .97f, .92f);
            fill.shadows = LightShadows.None;
            fill.enabled = false;

            var figure = Object.Instantiate(cast.gameObject).GetComponent<Animator>();
            figure.name = "Visitor study";
            foreach (var renderer in figure.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
            foreach (var body in figure.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(body);
            var walk = new SerializedObject(cast.GetComponent<VisitorWalk>());
            float measured = walk.FindProperty("gait.measuredScale").floatValue, jog = walk.FindProperty("gait.jogSpeed").floatValue;
            // VisitorWalk: the blend position is the ground pace over the figure's stride (its scale and humanoid scale against the measured rig).
            float stride = Mathf.Max(.2f, figure.transform.lossyScale.y * (figure.isHuman ? figure.humanScale : measured) / Mathf.Max(.2f, measured));
            var first = route.samples.FirstOrDefault(s => s.room == hallId);
            var (spot, line, room) = OpenFloor(route, hallId, first != null ? first.Eye : cast.transform.position);
            var (walkAt, walkAhead) = WalkingSpot(route, hallId);
            notes.AppendLine($"study spot {spot} with {room:F2} m clear along {line}; walking spot {walkAt} heading {walkAhead}; stride factor {stride:F4} (blend position = speed / stride, capped at {jog:F2})");
            var ground = new VisitorGrounding();
            float tall = Height(figure);
            try
            {
                foreach (var (label, state, speed, pitch, roll, seated, moments) in VisitorClips)
                {
                    if (clips.Length > 0 && !clips.Contains(label)) continue;
                    // As the player meets it: on the walking route of the hall, heading along it.
                    Vector3 at = walkAt;
                    Vector3 away = walkAhead;
                    bool tram = seated && hallId == 0 && route.samples.Length > 322;
                    if (tram)
                    {
                        // Where MuseumGame.RideTram seats the visitor: route sample 0 on the tram floor, facing the door (sample 322).
                        at = route.samples[0].Eye - Vector3.up * route.eyeHeight;
                        away = Flat(route.samples[322].Eye - route.samples[0].Eye).normalized;
                    }
                    float blend = Mathf.Min(speed / stride, jog);
                    foreach (float moment in moments)
                    {
                        string name = $"visitor_{label}_{Mathf.RoundToInt(moment * 100):00}";
                        float floor = Floor(figure, at);
                        Act(figure, state, moment, blend, seated, at, Quaternion.LookRotation(away, Vector3.up), pitch, roll, ground);
                        notes.AppendLine($"  {name}: {state} at blend {blend:F2} ({speed:F2} m/s), lean {pitch:F0}/{roll:F0} deg; lowest point of the skin {Soles(figure) - floor:+0.000;-0.000} m above the floor, " +
                            $"hips {Bone(figure, HumanBodyBones.Hips).position.y - floor:F3} m, left / right foot bones {Bone(figure, HumanBodyBones.LeftFoot).position.y - floor:F3} / {Bone(figure, HumanBodyBones.RightFoot).position.y - floor:F3} m");
                        // As the player sees it: VisitorCamera's own shoulder framing for this hall (open air in halls 0 and 1),
                        // with the look -peoplePitch degrees down (default 8). -peopleFramings "tag:boom,right,up,lens,tilt,pivot;…"
                        // shoots other framings beside it for comparison, each also on a phone-shaped screen; with it only these
                        // shots are taken.
                        VisitorCamera.Shoulder(hallId <= 1, out float boom, out float right0, out float up0, out float lens, out float pivotHeight, out float tilt);
                        var framings = new List<(string tag, float[] v)> { ("", new[] { boom, right0, up0, lens, tilt, pivotHeight }) };
                        string asked2 = Arg("-peopleFramings");
                        if (!string.IsNullOrEmpty(asked2))
                            foreach (string part in asked2.Split(';'))
                            {
                                int colon = part.IndexOf(':');
                                if (colon <= 0) continue;
                                float[] v = part.Substring(colon + 1).Split(',').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                                if (v.Length == 6) framings.Add(("_" + part.Substring(0, colon), v));
                            }
                        float lookDown = float.TryParse(Arg("-peoplePitch"), NumberStyles.Float, CultureInfo.InvariantCulture, out float down) ? down : 8f;
                        foreach (var (tag, v) in framings)
                        {
                            Quaternion aim = Quaternion.LookRotation(away, Vector3.up) * Quaternion.Euler(lookDown, 0f, 0f);
                            Vector3 pivot = at + Vector3.up * v[5];
                            Vector3 eye = pivot + aim * new Vector3(v[1], v[2], 0f) + aim * Vector3.back * v[0];
                            camera.fieldOfView = v[3];
                            ShootAt($"{name}_behind{tag}", eye, aim * Quaternion.Euler(v[4], 0f, 0f), false, 1280, 720);
                            if (asked2 != null) ShootAt($"{name}_behind{tag}_phone", eye, aim * Quaternion.Euler(v[4], 0f, 0f), false, 1560, 720);
                        }
                        if (asked2 != null) continue;
                        Transform head = Bone(figure, HumanBodyBones.Head);
                        camera.fieldOfView = 34f;
                        Shoot($"{name}_head-back", head.position + Vector3.up * .06f - away * .9f + Vector3.up * .08f, head.position + Vector3.up * .06f, false, 800, 800);
                        Vector3 hips = Bone(figure, HumanBodyBones.Hips).position;
                        Vector3 right = Vector3.Cross(Vector3.up, away);
                        camera.fieldOfView = 40f;
                        Shoot($"{name}_hip-back_fill", hips - away * 1.15f + right * .45f + Vector3.up * .05f, hips + right * .08f + Vector3.down * .12f, true, 800, 800);
                        if (tram)
                        {
                            // Inside the coach: from the aisle in front of the seat and from beside it (the ride itself is seen from the eyes).
                            camera.fieldOfView = 50f;
                            Shoot($"{name}_tram-front_fill", at + away * 1.35f + Vector3.up * 1.25f, hips + Vector3.up * .15f, true, 800, 800);
                            Shoot($"{name}_tram-side_fill", at + right * .95f + away * .25f + Vector3.up * 1.2f, hips + Vector3.up * .1f, true, 800, 800);
                            continue;
                        }
                        // The whole figure on the clear line, turned toward it (front) and sideways.
                        float far = Mathf.Min(room - .25f, 4.6f);
                        Vector3 view = spot + line * far + Vector3.up * 1.05f, middle = spot + Vector3.up * (tall * .5f);
                        camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(view, middle)) * Mathf.Rad2Deg;
                        foreach (var (side, yaw) in new[] { ("front", 0f), ("side", -90f) })
                        {
                            Act(figure, state, moment, blend, seated, spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, yaw, 0f), pitch, roll, ground);
                            Shoot($"{name}_{side}_fill", view, middle, true, 720, 960);
                        }
                    }
                }
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, $"Measures-visitor{(clips.Length > 0 ? "-" + string.Join("-", clips) : "")}-h{hallId}.txt"), notes.ToString());
                Object.DestroyImmediate(figure.gameObject);
                Object.DestroyImmediate(rig);
                Object.DestroyImmediate(fill.gameObject);
            }
            Debug.Log($"PEOPLE CAPTURE (visitor): {written} images in {folder}\n{notes}");
        }

        // ------------------------------------------------------------------ the walk, filmed and measured

        /// <summary>
        /// The player's walk as a film and as numbers . For each gait the motor can ask for (stroll, walk,
        /// jog, run) the figure is carried along a straight piece of the hall's route at that speed while its own controller
        /// plays one whole cycle in -peopleFrames steps (default 24), posed and grounded as the game does it. Written to
        /// Logs/look/people/&lt;tag&gt;: film_&lt;gait&gt;_behind_NN.jpg (the shoulder camera) and film_&lt;gait&gt;_side_NN.jpg, ready
        /// for ffmpeg, and Measures-film.txt: step length, steps a minute, how far the standing foot slides on the floor,
        /// how much the hips rise and fall, how far the hands swing, how much the shoulders turn against the hips.
        ///
        /// bash Tools/unity_batch.sh walk-film AntepMuseum.Editor.PeopleCapture.WalkFilm [-peopleHall 2] [-peopleTag walk-film] [-peopleFrames 24]
        /// </summary>
        public static void WalkFilm()
        {
            ShaderUtil.allowAsyncCompilation = false;
            int hallId = int.TryParse(Arg("-peopleHall"), out int asked) ? asked : 2;
            int frames = int.TryParse(Arg("-peopleFrames"), out int wanted) ? Mathf.Clamp(wanted, 8, 60) : 24;
            fillPower = .45f;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "people", Arg("-peopleTag") ?? "walk-film");
            Directory.CreateDirectory(folder);
            written = 0;
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{hallId:00}.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var owner = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            var cast = owner ? owner.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.GetComponent<VisitorWalk>()) : null;
            if (!cast) throw new InvalidDataException("Walk film: Memory.unity has no 'Museum visitor' with an animated figure.");
            var rig = new GameObject("People capture", typeof(Camera));
            camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .05f; camera.farClipPlane = 460f;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(hallId, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            foreach (var renderer in owner.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            fill = new GameObject("Review fill", typeof(Light)).GetComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(1f, .97f, .92f);
            fill.shadows = LightShadows.None;
            fill.enabled = false;

            var figure = Object.Instantiate(cast.gameObject).GetComponent<Animator>();
            figure.name = "Visitor study";
            foreach (var renderer in figure.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
            foreach (var body in figure.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(body);
            var walk = new SerializedObject(cast.GetComponent<VisitorWalk>());
            float G(string name) => walk.FindProperty("gait." + name).floatValue;
            float walkSpeed = G("walkSpeed"), jogSpeed = G("jogSpeed"), idleLength = G("idleLength"), walkLength = G("walkLength"), jogLength = G("jogLength");
            // the ground the walk's feet cover at unit playback, as VisitorWalk.Natural takes it.
            float cover = G("walkCover") > .2f ? G("walkCover") : walkSpeed;
            // -peopleEvening films the evening's first calm walk instead (short steps, not set down on its feet, played by the
            // root's travel), for a before and after on the same measures.
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-peopleEvening") >= 0)
            {
                var baked = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/Walk.anim");
                var evening = MotionForge.Calm(baked, Evening, "WalkCalm", AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/WalkFormal.anim"));
                var original = figure.runtimeAnimatorController;
                var kept = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                if (original is AnimatorOverrideController given) given.GetOverrides(kept);
                var trial = new AnimatorOverrideController(original is AnimatorOverrideController over ? over.runtimeAnimatorController : original);
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                trial.GetOverrides(pairs);
                for (int i = 0; i < pairs.Count; i++)
                {
                    var key = pairs[i].Key;
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, key && key.name == "Walk" ? evening : kept.FirstOrDefault(p => p.Key == key).Value);
                }
                trial.ApplyOverrides(pairs);
                figure.runtimeAnimatorController = trial;
                cover = walkSpeed;
            }
            float stride = Mathf.Max(.2f, figure.transform.lossyScale.y * (figure.isHuman ? figure.humanScale : G("measuredScale")) / Mathf.Max(.2f, G("measuredScale")));
            var (start, ahead) = WalkingSpot(route, hallId);
            var firstSample = route.samples.FirstOrDefault(sample => sample.room == hallId);
            var (spot, line, room) = OpenFloor(route, hallId, firstSample != null ? firstSample.Eye : cast.transform.position);
            float tall = Height(figure);
            var ground = new VisitorGrounding();
            var notes = new StringBuilder();
            notes.AppendLine($"walk film in hall {hallId}: {frames} frames a cycle; clips walk {walkSpeed:F3} m/s (feet cover {cover:F3}) over {walkLength:F3} s, jog {jogSpeed:F3} m/s over {jogLength:F3} s; stride factor {stride:F3}");
            try
            {
                // First, what the clips themselves cover: the figure stands on the spot while the controller plays a cycle at a
                // blend position; the foot that stands travels backwards under the body at the speed the body should travel
                // forwards. Compared with the speed the forge measured from the root's motion.
                foreach (float share in new[] { -.5f, 0f, .02f, .04f, .06f, .08f, .10f, .13f, .20f, .30f, .46f, .66f, 1f })
                {
                    const int steps = 96;
                    float position = share < 0f ? walkSpeed * (1f + share) : Mathf.Lerp(walkSpeed, jogSpeed, share);
                    float length = position <= walkSpeed ? Mathf.Lerp(idleLength, walkLength, position / walkSpeed)
                        : Mathf.Lerp(walkLength, jogLength, (position - walkSpeed) / (jogSpeed - walkSpeed));
                    var place = new Vector3[steps, 2];
                    float hipLow = float.MaxValue, hipHigh = float.MinValue;
                    for (int i = 0; i < steps; i++)
                    {
                        Act(figure, VisitorMotion.Locomotion, (float)i / steps, position, false, start, Quaternion.LookRotation(ahead, Vector3.up), 0f, 0f, ground);
                        place[i, 0] = Bone(figure, HumanBodyBones.LeftToes) ? Bone(figure, HumanBodyBones.LeftToes).position : Bone(figure, HumanBodyBones.LeftFoot).position;
                        place[i, 1] = Bone(figure, HumanBodyBones.RightToes) ? Bone(figure, HumanBodyBones.RightToes).position : Bone(figure, HumanBodyBones.RightFoot).position;
                        float hip = Bone(figure, HumanBodyBones.Hips).position.y;
                        hipLow = Mathf.Min(hipLow, hip); hipHigh = Mathf.Max(hipHigh, hip);
                    }
                    // A foot stands while it is within 1.5 cm of the lowest it ever gets; its backward travel then is ground covered.
                    float covered = 0f, low0 = float.MaxValue, low1 = float.MaxValue, reach = 0f;
                    for (int i = 0; i < steps; i++) { low0 = Mathf.Min(low0, place[i, 0].y); low1 = Mathf.Min(low1, place[i, 1].y); }
                    int standing = 0;
                    for (int i = 0; i < steps; i++)
                    {
                        int next = (i + 1) % steps;
                        bool any = false;
                        for (int foot = 0; foot < 2; foot++)
                        {
                            float low = foot == 0 ? low0 : low1;
                            if (place[i, foot].y > low + .015f || place[next, foot].y > low + .015f) continue;
                            float back = -Vector3.Dot(place[next, foot] - place[i, foot], ahead);
                            if (back > 0f && !any) { covered += back; any = true; }
                        }
                        if (any) standing++;
                        reach = Mathf.Max(reach, Mathf.Abs(Vector3.Dot(place[i, 0] - place[i, 1], ahead)));
                    }
                    float perFrame = standing > 0 ? covered / standing : 0f;
                    notes.AppendLine($"clip check at blend {position:F2} ({Mathf.Max(0f, share) * 100f:F0}% jog): cycle {length:F3} s; a standing foot travels back {perFrame * steps / length:F2} m/s under the body while it stands " +
                        $"({standing * 100 / steps}% of the cycle has a foot down); hips bob {(hipHigh - hipLow) * 100f:F1} cm; the feet are at most {reach:F2} m apart; the game takes this blend to cover {NaturalAt(position, walkSpeed, cover, jogSpeed, idleLength, walkLength, jogLength):F2} m/s");
                }
                // -peopleOld films the walk as it was before 25 Nov 2026 (walking at 1.55 m/s, the blend following the pace), for comparison.
                bool old = Array.IndexOf(Environment.GetCommandLineArgs(), "-peopleOld") >= 0;
                foreach (var (label, speed) in new[] { ("stroll", VisitorMotor.StrollSpeed), ("walk", old ? 1.55f : VisitorMotor.WalkSpeed), ("jog", VisitorMotor.JogSpeed), ("run", VisitorMotor.RunSpeed) })
                {
                    // What VisitorWalk.Drive settles on at a steady speed: the blend position, and the playback that makes the feet cover the ground.
                    float pace = speed / stride, blend = old ? Mathf.Min(pace, jogSpeed) : VisitorWalk.BlendFor(pace, walkSpeed, jogSpeed);
                    float length, natural;
                    if (blend <= walkSpeed)
                    {
                        float w = Mathf.Clamp01(blend / Mathf.Max(.01f, walkSpeed));
                        length = Mathf.Lerp(idleLength, walkLength, w);
                        natural = cover * walkLength * w / length;
                    }
                    else
                    {
                        float u = Mathf.Clamp01((blend - walkSpeed) / Mathf.Max(.01f, jogSpeed - walkSpeed));
                        length = Mathf.Lerp(walkLength, jogLength, u);
                        natural = Mathf.Lerp(cover * walkLength, jogSpeed * jogLength, u) / length;
                    }
                    float cadence = Mathf.Lerp(1f, Mathf.Clamp(pace / Mathf.Max(.0001f, natural), .25f, 1.9f), Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.04f, .22f, blend)));
                    float cycle = length / cadence;
                    var feet = new Vector3[frames, 2];
                    var toes = new Vector3[frames, 2];
                    var hands = new float[frames, 2];
                    var hips = new float[frames];
                    var twist = new float[frames];
                    var poses = new GaitPose[frames];
                    Quaternion facing = Quaternion.LookRotation(ahead, Vector3.up);
                    for (int i = 0; i < frames; i++)
                    {
                        float moment = (float)i / frames;
                        Vector3 at = start + ahead * (speed * cycle * moment);
                        Act(figure, VisitorMotion.Locomotion, moment, blend, false, at, facing, 0f, 0f, ground);
                        Transform left = Bone(figure, HumanBodyBones.LeftFoot), right = Bone(figure, HumanBodyBones.RightFoot);
                        feet[i, 0] = left.position; feet[i, 1] = right.position;
                        Transform leftToes = Bone(figure, HumanBodyBones.LeftToes), rightToes = Bone(figure, HumanBodyBones.RightToes);
                        toes[i, 0] = leftToes ? leftToes.position : left.position; toes[i, 1] = rightToes ? rightToes.position : right.position;
                        Vector3 pelvis = Bone(figure, HumanBodyBones.Hips).position;
                        hips[i] = pelvis.y - at.y;
                        hands[i, 0] = Vector3.Dot(Bone(figure, HumanBodyBones.LeftHand).position - pelvis, ahead);
                        hands[i, 1] = Vector3.Dot(Bone(figure, HumanBodyBones.RightHand).position - pelvis, ahead);
                        Vector3 shoulders = Flat(Bone(figure, HumanBodyBones.RightUpperArm).position - Bone(figure, HumanBodyBones.LeftUpperArm).position);
                        Vector3 thighs = Flat(Bone(figure, HumanBodyBones.RightUpperLeg).position - Bone(figure, HumanBodyBones.LeftUpperLeg).position);
                        twist[i] = Vector3.SignedAngle(thighs, shoulders, Vector3.up);
                        poses[i] = ReadGait(figure, at, ahead);

                        // The shoulder camera as the game frames it indoors (VisitorCamera,), looking 8 degrees down.
                        VisitorCamera.Shoulder(false, out float boom, out float aside, out float up, out float lens, out float pivotHeight, out float tilt);
                        Quaternion aim = facing * Quaternion.Euler(8f, 0f, 0f);
                        Vector3 pivot = at + Vector3.up * pivotHeight;
                        camera.fieldOfView = lens;
                        ShootAt($"film_{label}_behind_{i:00}", pivot + aim * new Vector3(aside, up, 0f) + aim * Vector3.back * boom, aim * Quaternion.Euler(tilt, 0f, 0f), false, 960, 540);
                        // From the side, on the spot (a treadmill view) on the hall's open floor, where a camera has room to stand back.
                        float far = Mathf.Min(room - .25f, 4.6f);
                        Vector3 view = spot + line * far + Vector3.up * 1.05f, middle = spot + Vector3.up * (tall * .5f);
                        Act(figure, VisitorMotion.Locomotion, moment, blend, false, spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, -90f, 0f), 0f, 0f, ground);
                        camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(view, middle)) * Mathf.Rad2Deg;
                        Shoot($"film_{label}_side_{i:00}", view, middle, true, 540, 720);
                    }
                    // The standing foot is the lower ankle; between two frames in which the same foot stands, it should not have moved.
                    float slid = 0f, stood = 0f, lowest = float.MaxValue, highest = float.MinValue;
                    for (int i = 0; i < frames; i++)
                    {
                        int next = (i + 1) % frames;
                        int foot = feet[i, 0].y <= feet[i, 1].y ? 0 : 1, footNext = feet[next, 0].y <= feet[next, 1].y ? 0 : 1;
                        lowest = Mathf.Min(lowest, hips[i]); highest = Mathf.Max(highest, hips[i]);
                        if (foot != footNext || next == 0) continue;
                        slid += Flat(feet[next, foot] - feet[i, foot]).magnitude;
                        stood += cycle / frames;
                    }
                    // the lower ankle also counts a foot rolling over its toes. A foot that stands flat (ankle and
                    // toes both within 1.5 cm of the lowest they get) must not move at all: that is the slide the eye sees.
                    float flatSlid = 0f, flatStood = 0f;
                    for (int foot = 0; foot < 2; foot++)
                    {
                        float ankleLow = float.MaxValue, toesLow = float.MaxValue;
                        for (int i = 0; i < frames; i++) { ankleLow = Mathf.Min(ankleLow, feet[i, foot].y); toesLow = Mathf.Min(toesLow, toes[i, foot].y); }
                        bool Flat(int i) => feet[i, foot].y < ankleLow + .015f && toes[i, foot].y < toesLow + .015f;
                        for (int i = 0; i + 1 < frames; i++)
                        {
                            if (!Flat(i) || !Flat(i + 1)) continue;
                            flatSlid += Flat3(feet[i + 1, foot] - feet[i, foot]).magnitude;
                            flatStood += cycle / frames;
                        }
                    }
                    float Range(float[,] values, int column)
                    {
                        float low = float.MaxValue, high = float.MinValue;
                        for (int i = 0; i < frames; i++) { low = Mathf.Min(low, values[i, column]); high = Mathf.Max(high, values[i, column]); }
                        return high - low;
                    }
                    notes.AppendLine($"{label} {speed:F2} m/s: blend {blend:F2} ({(blend > walkSpeed ? (blend - walkSpeed) / (jogSpeed - walkSpeed) * 100f : 0f):F0}% of the jog in the pose), playback {cadence:F2}x, " +
                        $"cycle {cycle:F2} s = {120f / cycle:F0} steps a minute, step {speed * cycle * .5f:F2} m; standing foot slides {(stood > 0f ? slid / stood : 0f) * 100f:F0} cm/s (a flat foot {(flatStood > 0f ? flatSlid / flatStood : 0f) * 100f:F0} cm/s over {flatStood / cycle * 100f:F0}% of the cycle); " +
                        $"hips bob {(highest - lowest) * 100f:F1} cm; hands swing {Range(hands, 0) * 100f:F0} / {Range(hands, 1) * 100f:F0} cm; shoulders turn {twist.Max() - twist.Min():F0} deg against the hips\n    {GaitSummary(poses)}");
                }
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "Measures-film.txt"), notes.ToString());
                Object.DestroyImmediate(figure.gameObject);
                Object.DestroyImmediate(rig);
                Object.DestroyImmediate(fill.gameObject);
            }
            Debug.Log($"WALK FILM: {written} images in {folder}\n{notes}");
        }

        private static Vector3 Flat3(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>VisitorWalk.Natural: the ground speed the game believes a blend position covers at unit playback.</summary>
        private static float NaturalAt(float position, float walkSpeed, float cover, float jogSpeed, float idleLength, float walkLength, float jogLength)
        {
            float walkStride = cover * walkLength;
            if (position <= walkSpeed)
            {
                float w = Mathf.Clamp01(position / Mathf.Max(.01f, walkSpeed));
                return walkStride * w / Mathf.Lerp(idleLength, walkLength, w);
            }
            float u = Mathf.Clamp01((position - walkSpeed) / Mathf.Max(.01f, jogSpeed - walkSpeed));
            return Mathf.Lerp(walkStride, jogSpeed * jogLength, u) / Mathf.Lerp(walkLength, jogLength, u);
        }

        /// <summary>
        /// A route point of the hall to watch the visitor walk from the shoulder camera: clear 3.2 m behind (the boom) and as far as
        /// possible ahead along the route's own heading, nearest the middle of the hall's stretch of route when several are as open.
        /// </summary>
        private static (Vector3 at, Vector3 ahead) WalkingSpot(MuseumRoute route, int hallId)
        {
            var hall = Enumerable.Range(0, route.samples.Length).Where(i => route.samples[i].room == hallId).ToArray();
            if (hall.Length < 12) throw new InvalidDataException($"People capture: hall {hallId} has too short a walking route.");
            int middle = hall[hall.Length / 2];
            Vector3 bestAt = default, bestAhead = Vector3.forward;
            float best = float.NegativeInfinity;
            foreach (int i in hall.Where((_, k) => k % 6 == 0))
            {
                int next = Mathf.Min(route.samples.Length - 1, i + 10);
                Vector3 ahead = Flat(route.samples[next].Eye - route.samples[i].Eye);
                if (ahead.sqrMagnitude < .09f || route.samples[next].room != hallId) continue;
                ahead.Normalize();
                if (!Physics.Raycast(route.samples[i].Eye, Vector3.down, out var floor, 4f) || floor.normal.y < .95f) continue;
                Vector3 feet = floor.point;
                if (Physics.CheckCapsule(feet + Vector3.up * .5f, feet + Vector3.up * 1.6f, .4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                float front = 8f, behind = 3.2f;
                foreach (float height in new[] { .4f, 1.1f, 1.7f })
                {
                    if (Physics.SphereCast(feet + Vector3.up * height, .25f, ahead, out var hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) front = Mathf.Min(front, hit.distance);
                    if (Physics.SphereCast(feet + Vector3.up * height, .25f, -ahead, out var back, 3.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) behind = Mathf.Min(behind, back.distance);
                }
                if (behind < 3.1f) continue;
                float score = front - .002f * Mathf.Abs(i - middle);
                if (score > best) { best = score; bestAt = feet; bestAhead = ahead; }
            }
            if (float.IsNegativeInfinity(best)) throw new InvalidDataException($"People capture: no route point of hall {hallId} leaves room for the shoulder camera.");
            return (bestAt, bestAhead);
        }

        /// <summary>Poses the visitor's figure as the game does: its controller in a state at a moment and blend position, then the visitor's grounding and lean.</summary>
        private static void Act(Animator figure, string state, float moment, float blend, bool seated, Vector3 at, Quaternion facing, float pitch, float roll, VisitorGrounding ground)
        {
            figure.transform.SetPositionAndRotation(at, facing);
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            figure.Rebind();
            figure.SetFloat(VisitorMotion.Speed, blend);
            figure.SetFloat(VisitorMotion.Cadence, 1f);
            figure.SetBool(VisitorMotion.Seated, seated);
            figure.Play(Animator.StringToHash(state), 0, moment);
            figure.Update(0f);
            figure.Update(1f / 240f);
            figure.transform.SetPositionAndRotation(at, facing);
            // VisitorWalk.LateUpdate: the floor under each foot (not on a seat) and the lean of a turn or a start.
            ground.Bind(figure);
            ground.Reset();
            ground.Apply(figure.transform, pitch, roll, !seated, Physics.DefaultRaycastLayers, 1f / 30f);
            Refresh(figure);
        }

        /// <summary>The motor's capsule, the figure's place, scale, avatar, controller and walk settings: what adding a person must leave alone, and what it changes.</summary>
        private static string VisitorFacts(GameObject owner, Animator figure)
        {
            var text = new StringBuilder();
            var body = owner.GetComponent<CharacterController>();
            string V(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";
            text.AppendLine($"visitor owner '{owner.name}' layer {LayerMask.LayerToName(owner.layer)}, at {V(owner.transform.position)}, scale {V(owner.transform.localScale)}; " +
                (body ? $"capsule height {body.height:F4}, radius {body.radius:F4}, centre {V(body.center)}, skin {body.skinWidth:F4}, step {body.stepOffset:F4}, slope {body.slopeLimit:F2}, min move {body.minMoveDistance:F4}" : "NO CharacterController"));
            text.AppendLine($"motor speeds (VisitorMotor): stroll {VisitorMotor.StrollSpeed:F2}, walk {VisitorMotor.WalkSpeed:F2}, jog {VisitorMotor.JogSpeed:F2}, run {VisitorMotor.RunSpeed:F2} m/s");
            var skins = figure.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var controller = figure.runtimeAnimatorController;
            string shared = controller is AnimatorOverrideController replaced ? AssetDatabase.GetAssetPath(replaced.runtimeAnimatorController) + " (overridden by " + AssetDatabase.GetAssetPath(controller) + ")" : AssetDatabase.GetAssetPath(controller);
            text.AppendLine($"figure '{figure.name}' local position {V(figure.transform.localPosition)}, rotation {V(figure.transform.localEulerAngles)}, scale {figure.transform.localScale.y:F4} (lossy {figure.transform.lossyScale.y:F4}), " +
                $"avatar {AssetDatabase.GetAssetPath(figure.avatar)}, humanoid scale {figure.humanScale:F4}, controller {shared}, root motion {figure.applyRootMotion}, culling {figure.cullingMode}");
            text.AppendLine("skins: " + string.Join("; ", skins.Select(s => $"{s.name} mesh {(s.sharedMesh ? s.sharedMesh.name : "none")} {(s.sharedMesh ? s.sharedMesh.vertexCount : 0):N0} vertices, {(s.sharedMesh ? s.sharedMesh.GetIndexCount(0) / 3 : 0):N0} triangles (first level), " +
                $"materials {string.Join("/", s.sharedMaterials.Select(m => m ? m.name : "none"))}, quality {s.quality}, update off screen {s.updateWhenOffscreen}, shadows {s.shadowCastingMode}")));
            var walk = new SerializedObject(figure.GetComponent<VisitorWalk>());
            string P(string path) { var p = walk.FindProperty(path); return p == null ? "?" : p.propertyType == SerializedPropertyType.Float ? p.floatValue.ToString("F4", CultureInfo.InvariantCulture) : p.propertyType == SerializedPropertyType.Boolean ? p.boolValue.ToString() : p.propertyType == SerializedPropertyType.Integer ? p.intValue.ToString() : p.propertyType.ToString(); }
            text.AppendLine($"VisitorWalk: guide {P("guide")}, groundFeet {P("groundFeet")}, eyeHeight {P("eyeHeight")}, variation {P("variation")}; gait walk {P("gait.walkSpeed")}, jog {P("gait.jogSpeed")}, idle {P("gait.idleLength")} s, walk {P("gait.walkLength")} s, " +
                $"jog {P("gait.jogLength")} s, measured scale {P("gait.measuredScale")}");
            var rig = Object.FindObjectsByType<VisitorCamera>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (rig)
            {
                var boom = new SerializedObject(rig);
                var shown = boom.FindProperty("avatar");
                var follows = boom.FindProperty("visitor")?.objectReferenceValue;
                text.Append($"VisitorCamera: follows '{(follows ? follows.name : "none")}', fades {shown?.arraySize ?? 0} renderer(s)");
            }
            return text.ToString();
        }

        /// <summary>
        /// Numbers behind a lean or a sunk foot: for the person and for the library mannequin, the
        /// body frame Unity reads from each avatar's own T-pose, and where pelvis, spine and limbs
        /// point in the standing clip. Writes to the log only.
        ///
        /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.PeopleCapture.Frames
        /// </summary>
        public static void Frames()
        {
            var people = GeneratedPeople.Everyone().ToArray();
            string id = Arg("-peopleId") ?? people.FirstOrDefault()?.id;
            var person = people.FirstOrDefault(p => p.id == id);
            if (person == null) throw new InvalidDataException($"People capture: '{id}' is not listed in {GeneratedPeople.Listing}.");
            var notes = new StringBuilder();
            var cases = new[]
            {
                (person.name, person.prefab, person.avatar, person.motion ? person.motion : CharacterCast.Controller()),
                ("mannequin", AssetDatabase.LoadAssetAtPath<GameObject>(MotionForge.Source), AssetDatabase.LoadAssetAtPath<Avatar>(MotionForge.AvatarPath), (RuntimeAnimatorController)CharacterCast.Controller())
            };
            foreach (var (name, prefab, avatar, controller) in cases)
            {
                var actor = Object.Instantiate(prefab);
                actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                foreach (var other in actor.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(other);
                var animator = actor.AddComponent<Animator>();
                animator.avatar = avatar;
                animator.runtimeAnimatorController = controller;
                var byName = actor.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                // The avatar's own reference pose.
                foreach (var bone in avatar.humanDescription.skeleton)
                    if (byName.TryGetValue(bone.name, out var t) && t != actor.transform) t.SetLocalPositionAndRotation(bone.position, bone.rotation);
                Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
                string V(Vector3 v) => $"({v.x:+0.000;-0.000}, {v.y:+0.000;-0.000}, {v.z:+0.000;-0.000})";
                string Limbs()
                {
                    Vector3 hips = (B(HumanBodyBones.LeftUpperLeg).position + B(HumanBodyBones.RightUpperLeg).position) * .5f;
                    Vector3 arms = (B(HumanBodyBones.LeftUpperArm).position + B(HumanBodyBones.RightUpperArm).position) * .5f;
                    Vector3 D(HumanBodyBones a, HumanBodyBones b) => (B(b).position - B(a).position).normalized;
                    return $"hip joints {V(hips)}, shoulder joints {V(arms)}, trunk lean back {Mathf.Atan2(hips.z - arms.z, arms.y - hips.y) * Mathf.Rad2Deg:F1} deg; " +
                        $"thigh L {V(D(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg))}, shin L {V(D(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot))}, " +
                        $"upper arm L {V(D(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm))}, forearm L {V(D(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand))}, " +
                        $"hips to neck {V(D(HumanBodyBones.Hips, HumanBodyBones.Neck))}, foot L {V(D(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes))}, " +
                        $"hips bone at {V(B(HumanBodyBones.Hips).position)}, ankle L {V(B(HumanBodyBones.LeftFoot).position)}";
                }
                var pose = new HumanPose();
                using (var handler = new HumanPoseHandler(avatar, actor.transform))
                {
                    handler.GetHumanPose(ref pose);
                    Quaternion pelvis = B(HumanBodyBones.Hips).rotation;
                    notes.AppendLine($"{name}: humanoid scale {animator.humanScale:F4}");
                    notes.AppendLine($"  T-pose: body position {V(pose.bodyPosition)}, body rotation {V(pose.bodyRotation.eulerAngles)}; {Limbs()}");
                    foreach (var (clipName, moment) in new[] { ("Idle", .13f), ("Walk", 0f), ("Talk", .45f) })
                    {
                        var clip = Clip(animator, clipName);
                        clip.SampleAnimation(actor, clip.length * moment);
                        handler.GetHumanPose(ref pose);
                        Vector3 turned = (B(HumanBodyBones.Hips).rotation * Quaternion.Inverse(pelvis)).eulerAngles;
                        turned = new Vector3(Mathf.DeltaAngle(0, turned.x), Mathf.DeltaAngle(0, turned.y), Mathf.DeltaAngle(0, turned.z));
                        notes.AppendLine($"  {clipName} {moment:F2}: body position {V(pose.bodyPosition)}, body rotation {V(pose.bodyRotation.eulerAngles)}, pelvis turned from its T-pose by {V(turned)} deg; {Limbs()}");
                    }
                }
                Object.DestroyImmediate(actor);
            }
            Debug.Log("PEOPLE FRAMES\n" + notes);
        }

        // ------------------------------------------------------------------ at their place in the hall

        private static void Place(Animator cast, MuseumRoute route, int hallId, StringBuilder notes)
        {
            Vector3 feet = cast.transform.position;
            float tall = Height(cast);
            Vector3 face = feet + Vector3.up * (tall * .9f);
            cast.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Pose(cast, "Idle", .13f);
            float floor = Floor(cast, feet);
            notes.AppendLine($"place: stands at {feet}, facing {cast.transform.forward}, figure top {tall:F3} m above the anchor; " +
                $"the figure's origin is {feet.y - floor:+0.000;-0.000} m above the floor under it (its anchor {(cast.transform.parent ? cast.transform.parent.position.y - floor : 0f):+0.000;-0.000} m), " +
                $"the soles {Soles(cast) - floor:+0.000;-0.000} m above that floor (standing)");

            // The visitor's eye on the walking route: the nearest clear sample at each of three distances.
            foreach (float wanted in new[] { 6f, 3.5f, 2.2f })
            {
                MuseumRoute.Sample best = null;
                float error = float.MaxValue;
                foreach (var sample in route.samples)
                {
                    if (sample.room != hallId) continue;
                    Vector3 flat = sample.Eye - face; flat.y = 0f;
                    float off = Mathf.Abs(flat.magnitude - wanted);
                    // Seen from the side the person faces, as a visitor walking up would.
                    if (off >= error || Vector3.Angle(cast.transform.forward, flat) > 75f) continue;
                    if (Physics.Linecast(sample.Eye, face, out var hit) && !hit.transform.IsChildOf(cast.transform)) continue;
                    error = off; best = sample;
                }
                if (best == null) { notes.AppendLine($"place: no clear route sample about {wanted} m in front of the person"); continue; }
                // Seen from afar he is alone (standing); from 2.2 m he has noticed the visitor and looks at them.
                if (wanted > 3f) Pose(cast, "Idle", .13f);
                else Engine(cast, VisitorMotion.Locomotion, .13f, best.Eye, .7f, .18f, notes, $"route {wanted:F1} m, noticing");
                camera.fieldOfView = 62f;
                Shoot($"place_route_{wanted:F1}m", best.Eye, feet + Vector3.up * (tall * .62f), false);
            }

            // A conversation: the visitor 1.2 m away; the person standing (noticing), talking and giving, the head on the visitor.
            Vector3 ahead = cast.transform.forward;
            foreach (float turn in new[] { 0f, 40f, -40f })
            {
                Vector3 toward = Quaternion.Euler(0f, turn, 0f) * ahead;
                Vector3 eye = feet + toward * 1.2f + Vector3.up * route.eyeHeight;
                if (Physics.Linecast(face, eye, out var wall) && !wall.transform.IsChildOf(cast.transform))
                {
                    notes.AppendLine($"place: something stands 1.2 m from the person at {turn:F0} degrees ({wall.transform.name}); that view is skipped");
                    continue;
                }
                var moments = turn == 0f
                    ? new[] { ("standing", VisitorMotion.Locomotion, .13f, .7f), ("talking", VisitorMotion.Talk, .15f, 1f), ("talking", VisitorMotion.Talk, .45f, 1f), ("giving", nameof(VisitorGesture.Give), .5f, 1f) }
                    : new[] { ("talking", VisitorMotion.Talk, .45f, 1f) };
                foreach (var (what, state, moment, weight) in moments)
                {
                    string name = $"{Sign(turn)}_{what}{Mathf.RoundToInt(moment * 100):00}";
                    Engine(cast, state, moment, eye, weight, .18f, notes, $"1.2 m {Sign(turn)}, {what} {moment:F2}");
                    camera.fieldOfView = 62f;
                    Shoot($"place_1.2m_{name}", eye, feet + Vector3.up * (tall * .66f), false);
                    camera.fieldOfView = 24f;
                    Shoot($"place_face_{name}", eye, feet + Vector3.up * (tall * .88f), false);
                }
            }
            // The whole figure at his mark, as the visitor walks up (a step further back, so the feet show).
            {
                Vector3 eye = feet + ahead * 2.4f + Vector3.up * route.eyeHeight;
                if (!(Physics.Linecast(face, eye, out var wall) && !wall.transform.IsChildOf(cast.transform)))
                {
                    Engine(cast, VisitorMotion.Locomotion, .13f, eye, .7f, .18f, notes, "2.4 m front, standing");
                    camera.fieldOfView = 50f;
                    Shoot("place_2.4m_front_standing", eye, feet + Vector3.up * (tall * .5f), false);
                    Shoot("place_2.4m_front_standing_fill", eye, feet + Vector3.up * (tall * .5f), true);
                }
            }
            Pose(cast, "Idle", .13f);
        }

        // ------------------------------------------------------------------ the conversation as the game frames it

        /// <summary>
        /// (part "talk") The conversation as the game stages it (MuseumGame.MeetScene). The visitor's own figure stands in
        /// front of the person at each distance of -peopleGaps (metres between the two origins; default 0.56, as close as
        /// the two capsules allow today, then 1.2 and 1.6) and is turned to them; the person is posed by the engine,
        /// talking, with the look-at VisitorWalk asks for while engaged (-peopleBody, -peopleHead override its body and
        /// head shares); the camera is the two-shot the game's own FrameShot chooses for that pair.
        /// talk_&lt;gap&gt;_two-shot the game's own shot
        /// talk_&lt;gap&gt;_eye through the visitor's eyes (a board or a panel leaves the walking view up)
        /// talk_&lt;gap&gt;_side_fill both figures from the side: how far apart they stand, how far the person leans
        /// </summary>
        private static void Talk(Animator cast, GameObject visitor, Animator player, Scene hall, MuseumRoute route, int hallId, StringBuilder notes)
        {
            if (!visitor || !player) { notes.AppendLine("talk: no visitor figure in Memory.unity"); return; }
            var game = Object.FindFirstObjectByType<MuseumGame>(FindObjectsInactive.Include);
            var frame = typeof(MuseumGame).GetMethod("FrameShot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (!game || frame == null) { notes.AppendLine("talk: MuseumGame.FrameShot was not found"); return; }
            float Number(string name, float otherwise) =>
                float.TryParse(Arg(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : otherwise;
            float body = Number("-peopleBody", VisitorWalk.EngagedBody), head = Number("-peopleHead", VisitorWalk.LookHead);
            float[] gaps = (Arg("-peopleGaps") ?? "0.56,1.2,1.6").Split(',')
                .Select(g => float.Parse(g, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();

            Vector3 feet = cast.transform.position;
            Quaternion home = cast.transform.rotation;
            Vector3 ahead = cast.transform.forward; ahead.y = 0f; ahead.Normalize();
            float tall = Height(cast);
            var site = hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumSite>(true))
                .FirstOrDefault(s => s.guide && s.guide.gameObject == cast.gameObject);
            Vector3 stand = site ? site.transform.position : feet + ahead * 1.2f;
            // How near the walking route comes to the person: the room there is for a personal space round them.
            float routeGap = float.MaxValue;
            foreach (var sample in route.samples)
            {
                if (sample.room != hallId) continue;
                Vector3 flat = sample.Eye - feet; flat.y = 0f;
                if (Mathf.Abs(sample.Eye.y - route.eyeHeight - feet.y) < 1f) routeGap = Mathf.Min(routeGap, flat.magnitude);
            }
            var capsule = cast.GetComponent<CapsuleCollider>();
            notes.AppendLine($"talk: person at {feet}, top {tall:F2} m, capsule radius {(capsule ? capsule.radius * cast.transform.lossyScale.y : 0f):F2} m; " +
                $"the walking route passes {routeGap:F2} m from them; site {(site ? site.title : "none")}; look-at body {body:F2}, head {head:F2}");

            foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
            Vector3 visitorHome = visitor.transform.position;
            Quaternion visitorFacing = visitor.transform.rotation;

            // One conversation: the visitor at a place, both turned to each other, shot as the game shoots it.
            void Shots(string name, Vector3 place, string label)
            {
                Vector3 toward = feet - place; toward.y = 0f; toward.Normalize();
                visitor.transform.SetPositionAndRotation(place, Quaternion.LookRotation(toward, Vector3.up));
                Physics.SyncTransforms();
                // The visitor looks at the speaker (MeetScene: avatar.LookAt(speaker + 1.55)); the speaker turns to the visitor
                // (VisitorWalk.Face) and looks at them (Attend: partner + 1.58).
                Posed(player, VisitorMotion.Locomotion, .13f, feet + Vector3.up * 1.55f, 1f, .18f, VisitorWalk.LookHead);
                cast.transform.rotation = Quaternion.LookRotation(-toward, Vector3.up);
                Posed(cast, VisitorMotion.Talk, .45f, place + Vector3.up * 1.58f, 1f, body, head);

                object[] shot = { place, feet, stand, Vector3.zero, Quaternion.identity, 0f };
                frame.Invoke(game, shot);
                var from = (Vector3)shot[3];
                var turn = (Quaternion)shot[4];
                float lens = (float)shot[5];
                Transform skull = Bone(cast, HumanBodyBones.Head), chest = Bone(cast, HumanBodyBones.Chest) ?? Bone(cast, HumanBodyBones.Spine);
                Transform other = Bone(player, HumanBodyBones.Head);
                Vector3 between = skull.position - other.position; between.y = 0f;
                Vector3 lean = skull.position - feet; lean.y = 0f;
                notes.AppendLine($"talk {label}: two-shot camera {(from - skull.position).magnitude:F2} m from the face, lens {lens:F0} deg; " +
                    $"the two heads are {between.magnitude:F2} m apart; the person's head is {Vector3.Dot(lean, -toward):+0.00;-0.00} m in front of their feet" +
                    (chest ? $", the chest {Vector3.Dot(chest.position - feet, -toward):+0.00;-0.00} m" : ""));
                camera.fieldOfView = lens;
                ShootAt(name + "_two-shot", from, turn, false);
                // Through the visitor's eyes; the figure itself is not drawn in that view.
                foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
                camera.fieldOfView = 60f;
                Shoot(name + "_eye", place + Vector3.up * route.eyeHeight, feet + Vector3.up * (tall * .84f), false);
                foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
                Vector3 middle = (feet + place) * .5f + Vector3.up * 1.05f, aside = Vector3.Cross(Vector3.up, toward);
                foreach (float reach in new[] { 3.1f, -3.1f, 2.2f, -2.2f })
                {
                    Vector3 eye = middle + aside * reach;
                    if (Physics.Linecast(middle, eye, out var wall) && !wall.transform.IsChildOf(cast.transform) && !wall.transform.IsChildOf(visitor.transform)) continue;
                    camera.fieldOfView = Mathf.Abs(reach) > 3f ? 34f : 46f;
                    Shoot(name + "_side_fill", eye, middle, true);
                    break;
                }
            }

            Vector3 OnFloor(Vector3 place)
            {
                if (Physics.Raycast(place + Vector3.up * .6f, Vector3.down, out var ground, 1.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    && !ground.transform.IsChildOf(cast.transform) && !ground.transform.IsChildOf(visitor.transform)) place.y = ground.point.y;
                return place;
            }

            try
            {
                foreach (float gap in gaps) Shots($"talk_{gap:F2}m", OnFloor(feet + ahead * gap), $"{gap:F2} m");

                // A visitor who walked right up, from the front, either side and behind, as the game now stages them:
                // stood back by MuseumGame.TalkPlace (the game's own search, run on this hall's colliders).
                var standBack = typeof(MuseumGame).GetMethod("TalkPlace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var capsuleField = typeof(MuseumGame).GetField("body", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var walker = visitor.GetComponent<CharacterController>();
                if (standBack != null && capsuleField != null && walker && game.gameObject == visitor)
                {
                    capsuleField.SetValue(game, walker);
                    bool was = walker.enabled;
                    walker.enabled = true;
                    foreach (float turn in new[] { 0f, 75f, -75f, 180f })
                    {
                        Vector3 near = OnFloor(feet + Quaternion.Euler(0f, turn, 0f) * ahead * .56f);
                        visitor.transform.SetPositionAndRotation(near, Quaternion.LookRotation(feet - near, Vector3.up));
                        Physics.SyncTransforms();
                        object[] found = { cast.transform, Vector3.zero, 0f };
                        bool stood = (bool)standBack.Invoke(game, found);
                        if (!stood) { notes.AppendLine($"talk from {Sign(turn)}: TalkPlace found NO free place; the scene would play at 0.56 m"); continue; }
                        var place = (Vector3)found[1];
                        Vector3 flat = place - feet; flat.y = 0f;
                        notes.AppendLine($"talk from {Sign(turn)}: stood back to {flat.magnitude:F2} m, {Vector3.SignedAngle(ahead, flat, Vector3.up):+0;-0} deg from the person's front");
                        Shots($"talk_stood_{Sign(turn)}", place, $"stood back from {Sign(turn)}");
                    }
                    walker.enabled = was;
                }
                else notes.AppendLine("talk: MuseumGame.TalkPlace could not be run here");
            }
            finally
            {
                visitor.transform.SetPositionAndRotation(visitorHome, visitorFacing);
                foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
                cast.transform.rotation = home;
                Pose(cast, "Idle", .13f);
                Physics.SyncTransforms();
            }
        }

        /// <summary>
        /// Poses a figure as the game does, without the measuring <see cref="Engine"/> adds: its own controller in
        /// <paramref name="state"/> at <paramref name="moment"/>, and the IK pass with the look-at asked for.
        /// </summary>
        private static void Posed(Animator figure, string state, float moment, Vector3 target, float weight, float body, float head)
        {
            Vector3 place = figure.transform.position;
            Quaternion facing = figure.transform.rotation;
            var probe = figure.gameObject.AddComponent<LookProbe>();
            probe.target = target; probe.weight = weight; probe.body = body; probe.head = head;
            probe.eyes = VisitorWalk.LookEyes; probe.clamp = VisitorWalk.LookClamp;
            var culling = figure.cullingMode;
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            figure.Rebind();
            figure.SetFloat(VisitorMotion.Speed, 0f);
            figure.SetFloat(VisitorMotion.Cadence, 1f);
            figure.Play(Animator.StringToHash(state), 0, moment);
            figure.Update(0f);
            figure.Update(1f / 240f);
            Object.DestroyImmediate(probe);
            figure.cullingMode = culling;
            figure.transform.SetPositionAndRotation(place, facing);
            Refresh(figure);
        }

        private static string Sign(float turn) => turn == 0f ? "front" : turn > 0f ? "right" + Mathf.RoundToInt(turn) : "left" + Mathf.RoundToInt(-turn);

        // ------------------------------------------------------------------ how they stand

        /// <summary>
        /// The standing motion of generated people next to the game's own clips, on open floor: whole
        /// figure front and side, and the numbers that decide whether it reads as a calm person: how far
        /// apart the ankles are, how far each clip's feet are from the standing feet (a foot slides that
        /// far when the clip begins), soles against the floor, the face's pitch when nobody is near.
        /// </summary>
        private static void StanceStudy(Animator cast, Vector3 spot, Vector3 line, float room, StringBuilder notes)
        {
            var figure = Object.Instantiate(cast.gameObject).GetComponent<Animator>();
            figure.name = "Stance";
            foreach (var body in figure.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(body);
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            cast.gameObject.SetActive(false);
            float tall = Height(cast);
            float far = Mathf.Min(room - .25f, 4.6f);
            Quaternion facing = Quaternion.LookRotation(line, Vector3.up);
            var game = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/Idle.anim");
            var gameTalk = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/Talk.anim");
            var cases = new (string label, AnimationClip clip, float moment)[]
            {
                ("standing", Clip(figure, "Idle"), .1f), ("standing", Clip(figure, "Idle"), .55f),
                ("talking", Clip(figure, "Talk"), .15f), ("talking", Clip(figure, "Talk"), .45f),
                ("giving", Clip(figure, "Give"), .5f), ("interact", Clip(figure, "Interact"), .5f), ("showing", Clip(figure, "Show"), .5f),
                ("game-idle", game, .13f), ("game-talk", gameTalk, .45f)
            };
            notes.AppendLine("stance: ankles apart side to side / front to back (cm), soles above the floor (m), face pitch with nobody near (deg, + up from as delivered), " +
                "and how far each foot is from where the standing clip keeps it (cm: the slide when that clip begins)");
            try
            {
                // Where the standing clip keeps the feet, averaged over its cycle.
                Vector3 Ankle(HumanBodyBones bone) => figure.transform.InverseTransformPoint(Bone(figure, bone).position);
                var stand = Clip(figure, "Idle");
                Vector3 homeLeft = Vector3.zero, homeRight = Vector3.zero;
                for (int i = 0; i < 12; i++)
                {
                    Sample(figure, stand, i / 12f, spot, facing);
                    homeLeft += Ankle(HumanBodyBones.LeftFoot) / 12f; homeRight += Ankle(HumanBodyBones.RightFoot) / 12f;
                }
                foreach (var (label, clip, moment) in cases)
                {
                    if (!clip) { notes.AppendLine($"  {label}: no clip"); continue; }
                    // Feet over the whole clip: how far they ever are from the standing feet.
                    float slide = 0f;
                    for (int i = 0; i < 12; i++)
                    {
                        Sample(figure, clip, i / 12f, spot, facing);
                        slide = Mathf.Max(slide, Vector3.Distance(Flat(Ankle(HumanBodyBones.LeftFoot)), Flat(homeLeft)), Vector3.Distance(Flat(Ankle(HumanBodyBones.RightFoot)), Flat(homeRight)));
                    }
                    Sample(figure, clip, moment, spot, facing);
                    Vector3 apart = Ankle(HumanBodyBones.LeftFoot) - Ankle(HumanBodyBones.RightFoot);
                    string name = $"stance_{label}{Mathf.RoundToInt(moment * 100):00}";
                    notes.AppendLine($"  {name} ({AssetDatabase.GetAssetPath(clip)}): ankles {Mathf.Abs(apart.x) * 100f:F0} / {apart.z * 100f:+0;-0} cm, " +
                        $"soles {Soles(figure) - spot.y:+0.000;-0.000} m, face {FacePitch(figure):+0.0;-0.0} deg, feet up to {slide * 100f:F0} cm from the standing feet");
                    Vector3 eye = spot + line * far + Vector3.up * 1.05f;
                    Vector3 aim = spot + Vector3.up * (tall * .5f);
                    camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(eye, aim)) * Mathf.Rad2Deg;
                    foreach (var (view, yaw) in new[] { ("front", 0f), ("side", -90f) })
                    {
                        Sample(figure, clip, moment, spot, facing * Quaternion.Euler(0f, yaw, 0f));
                        Shoot($"{name}_{view}_fill", eye, aim, true, 720, 960);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(figure.gameObject);
                cast.gameObject.SetActive(true);
            }
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static void Sample(Animator figure, AnimationClip clip, float moment, Vector3 at, Quaternion facing)
        {
            figure.transform.SetPositionAndRotation(at, facing);
            clip.SampleAnimation(figure.gameObject, clip.length * moment);
            figure.transform.SetPositionAndRotation(at, facing);
            Refresh(figure);
        }

        /// <summary>Pitch of the face against the face as delivered, in degrees, + up.</summary>
        private static float FacePitch(Animator figure)
        {
            Transform skull = Bone(figure, HumanBodyBones.Head);
            Quaternion turn = skull.rotation * Quaternion.Inverse(figure.transform.rotation * headRest);
            Vector3 gaze = figure.transform.InverseTransformDirection(turn * figure.transform.forward);
            return Mathf.Asin(Mathf.Clamp(gaze.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        // ------------------------------------------------------------------ motion study

        /// <summary>
        /// Open floor in the hall for the study: the walking-route point with the longest clear
        /// line toward a camera and room for a figure to turn. Returns the point on the floor,
        /// the direction from it to the camera, and how far that line is clear.
        /// </summary>
        private static (Vector3 spot, Vector3 line, float room) OpenFloor(MuseumRoute route, int hallId, Vector3 near)
        {
            Vector3 bestSpot = default, bestLine = default;
            float best = 0f;
            for (int i = 0; i < route.samples.Length; i += 12)
            {
                var sample = route.samples[i];
                if (sample.room != hallId) continue;
                if (!Physics.Raycast(sample.Eye, Vector3.down, out var floor, 4f) || floor.normal.y < .95f) continue;
                Vector3 feet = floor.point;
                // Room for a figure with a raised arm to turn on the spot.
                if (Physics.CheckCapsule(feet + Vector3.up * .5f, feet + Vector3.up * 1.6f, .45f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                for (int step = 0; step < 24; step++)
                {
                    Vector3 direction = Quaternion.Euler(0f, step * 15f, 0f) * Vector3.forward;
                    float clear = 9f;
                    foreach (float height in new[] { .25f, 1f, 1.75f })
                        if (Physics.SphereCast(feet + Vector3.up * height, .2f, direction, out var hit, 9f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) clear = Mathf.Min(clear, hit.distance);
                    // Prefer the spot nearest the person's own place when several are as open.
                    float score = Mathf.Min(clear, 5.2f) - .02f * Vector3.Distance(feet, near);
                    if (score > best) { best = score; bestSpot = feet; bestLine = direction; }
                }
            }
            if (best <= 0f) throw new InvalidDataException("People capture: no open floor found on the walking route of this hall.");
            float room = 9f;
            foreach (float height in new[] { .25f, 1f, 1.75f })
                if (Physics.SphereCast(bestSpot + Vector3.up * height, .2f, bestLine, out var hit, 9f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) room = Mathf.Min(room, hit.distance);
            return (bestSpot, bestLine, room);
        }

        private static void Motion(Animator cast, Vector3 spot, Vector3 line, float room, StringBuilder notes)
        {
            var figure = Object.Instantiate(cast.gameObject).GetComponent<Animator>();
            figure.name = "Study";
            foreach (var body in figure.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(body);
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            cast.gameObject.SetActive(false);
            float tall = Height(cast);
            float far = Mathf.Min(room - .25f, 4.6f);
            notes.AppendLine("motion: lowest point of the mesh above the floor in each pose (soles should read 0.000)");
            try
            {
                foreach (var (clip, moments) in Study)
                {
                    if (!Clip(figure, clip)) { notes.AppendLine($"motion: the motion set has no clip {clip}"); continue; }
                    foreach (float moment in moments)
                    {
                        string name = $"{clip}_{Mathf.RoundToInt(moment * 100):00}";
                        void Stand(float yaw)
                        {
                            figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, yaw, 0f));
                            Pose(figure, clip, moment);
                            figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, yaw, 0f));
                        }
                        Stand(0f);
                        notes.AppendLine($"  {name}: lowest point {Soles(figure) - spot.y:+0.000;-0.000} m, hips {Bone(figure, HumanBodyBones.Hips).position.y - spot.y:F3} m");

                        // Whole figure. yaw turns the person, the camera stays on the clear line.
                        Vector3 eye = spot + line * far + Vector3.up * 1.05f;
                        Vector3 aim = spot + Vector3.up * (tall * .5f);
                        camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(eye, aim)) * Mathf.Rad2Deg;
                        foreach (var (view, yaw) in new[] { ("front", 0f), ("quarter", -40f), ("side", -90f), ("back", 180f) })
                        {
                            Stand(yaw);
                            Shoot($"{name}_{view}", eye, aim, false, 720, 960);
                            Shoot($"{name}_{view}_fill", eye, aim, true, 720, 960);
                        }

                        // Close views, with the fill light: this is where deformation shows.
                        void Close(string view, float yaw, Func<Vector3> at, float distance, float rise, float lens)
                        {
                            Stand(yaw);
                            Vector3 target = at();
                            camera.fieldOfView = lens;
                            Shoot($"{name}_{view}", target + line * distance + Vector3.up * rise, target, true, 800, 800);
                        }
                        Vector3 Mid(HumanBodyBones a, HumanBodyBones b) => (Bone(figure, a).position + Bone(figure, b).position) * .5f;
                        Close("shoulders-front", 0f, () => Mid(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm), 1.25f, .05f, 34f);
                        Close("shoulders-back", 180f, () => Mid(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm), 1.25f, .05f, 34f);
                        Close("armpit-left", 35f, () => Bone(figure, HumanBodyBones.LeftUpperArm).position + Vector3.down * .08f, .8f, -.12f, 34f);
                        Close("elbow-left", 90f, () => Bone(figure, HumanBodyBones.LeftLowerArm).position, .75f, .05f, 34f);
                        Close("elbow-right", -90f, () => Bone(figure, HumanBodyBones.RightLowerArm).position, .75f, .05f, 34f);
                        Close("hand-left", 60f, () => Bone(figure, HumanBodyBones.LeftHand).position, .5f, .05f, 34f);
                        Close("hand-right", -60f, () => Bone(figure, HumanBodyBones.RightHand).position, .5f, .05f, 34f);
                        Close("knees", 0f, () => Mid(HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg), 1.3f, .1f, 34f);
                        Close("feet", -25f, () => Mid(HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot), 1.1f, .22f, 34f);
                        Close("skirt-front", 0f, () => Mid(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg) + Vector3.down * .22f, 1.7f, .1f, 34f);
                        Close("skirt-side", -90f, () => Mid(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg) + Vector3.down * .22f, 1.7f, .1f, 34f);
                        Close("skirt-back", 180f, () => Mid(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg) + Vector3.down * .22f, 1.7f, .1f, 34f);
                        // From the floor, looking up under the hem: a single shell shows holes here.
                        Close("skirt-below-front", 0f, () => Mid(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg) + Vector3.down * .25f, 1.05f, -.5f, 40f);
                        Close("skirt-below-back", 180f, () => Mid(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg) + Vector3.down * .25f, 1.05f, -.5f, 40f);
                        Close("head", -20f, () => Bone(figure, HumanBodyBones.Head).position + Vector3.up * .07f, .75f, .02f, 34f);
                    }
                }

                // The head following a visitor who walks round the standing person: the engine's own look-at.
                foreach (float turn in new[] { -70f, -35f, 35f, 70f })
                {
                    figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up));
                    Vector3 visitor = spot + Quaternion.Euler(0f, turn, 0f) * line * 1.5f + Vector3.up * 1.6f;
                    Engine(figure, VisitorMotion.Talk, .45f, visitor, 1f, .18f, notes, $"look {Sign(turn)}");
                    Vector3 head = Bone(figure, HumanBodyBones.Head).position + Vector3.up * .05f;
                    camera.fieldOfView = 34f;
                    Shoot($"Look_{Sign(turn)}_front", head + line * 1.1f, head + Vector3.down * .1f, true, 800, 800);
                    Shoot($"Look_{Sign(turn)}_from-visitor", visitor, head + Vector3.down * .1f, true, 800, 800);
                }
            }
            finally
            {
                Object.DestroyImmediate(figure.gameObject);
                cast.gameObject.SetActive(true);
            }
        }

        private static void Pair(Animator cast, Animator mannequin, Vector3 spot, Vector3 line, float room, StringBuilder notes)
        {
            var person = Object.Instantiate(cast.gameObject).GetComponent<Animator>();
            var dummy = Object.Instantiate(mannequin.gameObject).GetComponent<Animator>();
            foreach (var renderer in dummy.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
            foreach (var body in person.GetComponentsInChildren<Collider>().Concat(dummy.GetComponentsInChildren<Collider>())) Object.DestroyImmediate(body);
            cast.gameObject.SetActive(false);
            Vector3 across = Vector3.Cross(Vector3.up, line).normalized;
            float far = Mathf.Min(room - .25f, 4.6f);
            notes.AppendLine("pair: angle in degrees between each of the person's limbs and the mannequin's in the same pose (0 = retargeting reproduces the clip exactly)");
            try
            {
                foreach (var (clip, moment) in Pairs)
                {
                    if (!Clip(person, clip)) continue;
                    string name = $"pair_{clip}_{Mathf.RoundToInt(moment * 100):00}";
                    foreach (var (view, yaw) in new[] { ("front", 0f), ("side", -90f), ("back", 180f) })
                    {
                        var facing = Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, yaw, 0f);
                        foreach (var (who, offset) in new[] { (person, -.55f), (dummy, .55f) })
                        {
                            who.transform.SetPositionAndRotation(spot + across * offset, facing);
                            // Both in the same clip: the person's own (the standing motion of generated people when it replaces this clip).
                            var used = Clip(person, clip);
                            used.SampleAnimation(who.gameObject, used.length * moment);
                            Refresh(who);
                            who.transform.SetPositionAndRotation(spot + across * offset, facing);
                        }
                        if (view == "front")
                        {
                            var line_ = new List<string>();
                            foreach (var (label, bone, child) in Limbs)
                            {
                                Vector3 a = person.transform.InverseTransformDirection(Bone(person, child).position - Bone(person, bone).position);
                                Vector3 b = dummy.transform.InverseTransformDirection(Bone(dummy, child).position - Bone(dummy, bone).position);
                                line_.Add($"{label} {Vector3.Angle(a, b):F1}");
                            }
                            notes.AppendLine($"  {clip} {moment:F2}: {string.Join(", ", line_)}; soles person {Soles(person) - spot.y:+0.000;-0.000} m, mannequin {Soles(dummy) - spot.y:+0.000;-0.000} m");
                        }
                        Vector3 eye = spot + line * far + Vector3.up * 1.05f;
                        Vector3 aim = spot + Vector3.up * .92f;
                        camera.fieldOfView = 2f * Mathf.Atan(1.12f / Vector3.Distance(eye, aim)) * Mathf.Rad2Deg;
                        Shoot($"{name}_{view}", eye, aim, false, 1100, 960);
                        Shoot($"{name}_{view}_fill", eye, aim, true, 1100, 960);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(person.gameObject);
                Object.DestroyImmediate(dummy.gameObject);
                cast.gameObject.SetActive(true);
            }
        }

        /// <summary>
        /// Poses the person by library clips that have no baked Humanoid clip: the library
        /// mannequin plays the clip, its pose is read as muscles and given to the person, which is
        /// what <see cref="MotionForge"/> would bake.
        /// </summary>
        private static void Try(Animator cast, Vector3 spot, Vector3 line, float room, StringBuilder notes)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(MotionForge.Source);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(MotionForge.AvatarPath);
            var library = AssetDatabase.LoadAllAssetsAtPath(MotionForge.Source).OfType<AnimationClip>().GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());
            var source = Object.Instantiate(model);
            var figure = Object.Instantiate(cast.gameObject).GetComponent<Animator>();
            foreach (var body in figure.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(body);
            foreach (var renderer in source.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            cast.gameObject.SetActive(false);
            float tall = Height(cast);
            float far = Mathf.Min(room - .25f, 4.6f);
            try
            {
                // A pose is handed over in world axes: both figures stand on the world's origin for
                // the hand-over and the person is carried to the study spot afterwards.
                source.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var root = source.GetComponentsInChildren<Transform>(true).First(t => t.name == "root");
                if (library.TryGetValue("A_TPose", out var rest)) rest.SampleAnimation(source, 0f);
                Vector3 rootPosition = root.localPosition;
                Quaternion rootRotation = root.localRotation;
                var pose = new HumanPose();
                using var from = new HumanPoseHandler(avatar, source.transform);
                using var to = new HumanPoseHandler(cast.avatar, figure.transform);
                foreach (var (clipName, moments) in Trials)
                {
                    if (!library.TryGetValue(clipName, out var clip)) { notes.AppendLine($"try: the library has no clip {clipName}"); continue; }
                    foreach (float moment in moments)
                    {
                        clip.SampleAnimation(source, clip.length * moment);
                        // Clips stay in place, as the forge bakes them.
                        root.localPosition = rootPosition; root.localRotation = rootRotation;
                        from.GetHumanPose(ref pose);
                        string name = $"Try{clipName.Replace("_", "")}_{Mathf.RoundToInt(moment * 100):00}";
                        Vector3 eye = spot + line * far + Vector3.up * 1.05f;
                        Vector3 aim = spot + Vector3.up * (tall * .5f);
                        camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(eye, aim)) * Mathf.Rad2Deg;
                        foreach (var (view, yaw) in new[] { ("front", 0f), ("quarter", -40f), ("side", -90f), ("back", 180f) })
                        {
                            figure.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                            to.SetHumanPose(ref pose);
                            figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, yaw, 0f));
                            Refresh(figure);
                            if (view == "front") notes.AppendLine($"  {name}: lowest point {Soles(figure) - spot.y:+0.000;-0.000} m");
                            Shoot($"{name}_{view}", eye, aim, false, 720, 960);
                            Shoot($"{name}_{view}_fill", eye, aim, true, 720, 960);
                        }
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(figure.gameObject);
                Object.DestroyImmediate(source);
                cast.gameObject.SetActive(true);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static Transform Bone(Animator figure, HumanBodyBones bone) => figure.GetBoneTransform(bone);

        /// <summary>A clip of the figure's controller (its own, when a clip is replaced), or one the motion set bakes without a state (the turns).</summary>
        private static AnimationClip Clip(Animator figure, string name)
        {
            var clip = figure.runtimeAnimatorController.animationClips.FirstOrDefault(c => c && c.name == name);
            return clip ? clip : AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/{name}.anim");
        }

        private static void Pose(Animator figure, string clipName, float normalized)
        {
            var clip = Clip(figure, clipName);
            if (clip) clip.SampleAnimation(figure.gameObject, clip.length * normalized);
            Refresh(figure);
        }

        /// <summary>Outside play mode nothing tells a skin its bones moved after its first frame.</summary>
        private static void Refresh(Animator figure)
        {
            foreach (var skin in figure.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                skin.forceMatrixRecalculationPerRender = true;
                skin.enabled = false;
                skin.enabled = true;
            }
        }

        /// <summary>
        /// Poses <paramref name="figure"/> as the game does: its own controller in <paramref name="state"/> at
        /// <paramref name="moment"/>, and the IK pass with the look-at VisitorWalk asks for (head .85, eyes .6,
        /// clamp .55). Logs where the face then points against the target.
        /// </summary>
        private static void Engine(Animator figure, string state, float moment, Vector3 target, float weight, float body, StringBuilder notes, string label)
        {
            Vector3 place = figure.transform.position;
            Quaternion facing = figure.transform.rotation;
            var probe = figure.gameObject.AddComponent<LookProbe>();
            probe.target = target; probe.weight = weight; probe.body = body;
            var culling = figure.cullingMode;
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            figure.Rebind();
            figure.SetFloat(VisitorMotion.Speed, 0f);
            figure.SetFloat(VisitorMotion.Cadence, 1f);
            figure.Play(Animator.StringToHash(state), 0, moment);
            figure.Update(0f);
            figure.Update(1f / 240f);
            int calls = probe.calls;
            Object.DestroyImmediate(probe);
            figure.cullingMode = culling;
            figure.transform.SetPositionAndRotation(place, facing);
            Refresh(figure);
            // Where the face points against the line from the eyes to the target, in the figure's axes.
            Transform skull = Bone(figure, HumanBodyBones.Head);
            Quaternion turn = skull.rotation * Quaternion.Inverse(facing * headRest);
            Vector3 gaze = figure.transform.InverseTransformDirection(turn * figure.transform.forward);
            Vector3 eye = skull.position + turn * (facing * new Vector3(0f, .10f, .14f)) * (stature / 1.7f);
            Vector3 want = figure.transform.InverseTransformDirection((target - eye).normalized);
            float pitch = Mathf.Asin(Mathf.Clamp(gaze.y, -1f, 1f)) * Mathf.Rad2Deg, yaw = Mathf.Atan2(gaze.x, gaze.z) * Mathf.Rad2Deg;
            float wantPitch = Mathf.Asin(Mathf.Clamp(want.y, -1f, 1f)) * Mathf.Rad2Deg, wantYaw = Mathf.Atan2(want.x, want.z) * Mathf.Rad2Deg;
            notes.AppendLine($"look ({label}): engine IK passes {calls}, weight {weight:F2}; face {pitch - wantPitch:+0.0;-0.0} deg above and {yaw - wantYaw:+0.0;-0.0} deg right of the target");
        }

        /// <summary>The floor under the figure: the first surface below its origin that is not the figure itself.</summary>
        private static float Floor(Animator figure, Vector3 at)
        {
            var hits = Physics.RaycastAll(at + Vector3.up * .5f, Vector3.down, 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Where(h => !h.transform.IsChildOf(figure.transform)).OrderBy(h => h.distance).ToArray();
            return hits.Length > 0 ? hits[0].point.y : at.y;
        }

        private static readonly List<Vector3> Points = new List<Vector3>();

        /// <summary>Lowest world point of the posed skin: where the soles really are.</summary>
        private static float Soles(Animator figure) => Extent(figure, false);
        private static float Height(Animator figure) => Extent(figure, true, true) - figure.transform.position.y;

        private static float Extent(Animator figure, bool top, bool rest = false)
        {
            float found = top ? float.NegativeInfinity : float.PositiveInfinity;
            foreach (var skin in figure.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (rest)
                {
                    // The stored box is exact at rest for generated people and good enough here.
                    var box = skin.sharedMesh.bounds;
                    found = Mathf.Max(found, figure.transform.position.y + box.max.y * figure.transform.lossyScale.y);
                    continue;
                }
                var baked = new Mesh();
                skin.BakeMesh(baked, true);
                baked.GetVertices(Points);
                var place = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
                foreach (var point in Points)
                {
                    float y = place.MultiplyPoint3x4(point).y;
                    found = top ? Mathf.Max(found, y) : Mathf.Min(found, y);
                }
                Object.DestroyImmediate(baked);
            }
            return found;
        }

        private static void Shoot(string name, Vector3 from, Vector3 at, bool lit, int width = 1280, int height = 720) =>
            ShootAt(name, from, Quaternion.LookRotation(at - from, Vector3.up), lit, width, height);

        private static void ShootAt(string name, Vector3 from, Quaternion rotation, bool lit, int width = 1280, int height = 720)
        {
            camera.transform.SetPositionAndRotation(from, rotation);
            foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                hall.Focus(camera.transform.position);
            fill.enabled = lit;
            fill.intensity = fillPower;
            fill.transform.rotation = rotation * Quaternion.Euler(18f, -22f, 0f);
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();    // settles shadow atlases and volume state
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            image.Apply();
            RenderTexture.active = before;
            camera.targetTexture = null;
            fill.enabled = false;
            File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), image.EncodeToJPG(90));
            Object.DestroyImmediate(image);
            RenderTexture.ReleaseTemporary(target);
            written++;
        }

        private static string Arg(string name)
        {
            var all = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(all, name);
            return i >= 0 && i + 1 < all.Length ? all[i + 1] : null;
        }
    }
}
