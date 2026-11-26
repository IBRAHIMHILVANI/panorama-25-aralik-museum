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
    internal static partial class PeopleCapture
    {
        // ------------------------------------------------------------------ every person at once (LOOK 25 Nov 2026)

        // The poses the game gives a standing person (the game's own controller and look-at, as Engine does it):
        // standing with nobody near, standing while the visitor comes near, talking, and the gestures of a scene (Show on a
        // talk's first line, Give and Interact, and Celebrate, which Yusuf Kalfa plays when moment 2 ends).
        // The look-at as VisitorWalk.Attend asks for it: a guide noticing the visitor (weight .7, torso VisitorWalk.NoticeBody),
        // and a person engaged in a conversation or a scene (weight 1, torso VisitorWalk.EngagedBody).
        private static float noticeBody = VisitorWalk.NoticeBody;
        private static readonly (string label, string state, float moment, float weight, float body)[] CheckPoses =
        {
            ("still", VisitorMotion.Locomotion, .13f, 0f, 0f),
            ("idle", VisitorMotion.Locomotion, .13f, .7f, VisitorWalk.NoticeBody),
            ("talk15", VisitorMotion.Talk, .15f, 1f, VisitorWalk.EngagedBody),
            ("talk45", VisitorMotion.Talk, .45f, 1f, VisitorWalk.EngagedBody),
            ("give", nameof(VisitorGesture.Give), .5f, 1f, VisitorWalk.EngagedBody),
            ("interact", nameof(VisitorGesture.Interact), .5f, 1f, VisitorWalk.EngagedBody),
            ("show", nameof(VisitorGesture.Show), .5f, 1f, VisitorWalk.EngagedBody),
            ("celebrate30", nameof(VisitorGesture.Celebrate), .3f, 1f, VisitorWalk.EngagedBody),
            ("celebrate60", nameof(VisitorGesture.Celebrate), .6f, 1f, VisitorWalk.EngagedBody),
        };

        /// <summary>
        /// Automated rig and skinning inspection across all generated visitor meshes. Every
        /// generated person in one editor run, as the game shows them: a copy of the cast figure on open floor of its own
        /// hall, posed by the game's own controller and look-at (<see cref="CheckPoses"/>), from the front, a quarter, the
        /// side and the back, in the hall's light and with the review fill; the face while talking; and, for the bodies that
        /// also walk the halls as strollers (the grandson and the attendant), the walk at a stroller's pace. Numbers per pose
        /// in Measures-check.txt: the soles against the floor, the head's tilt and turn against the shoulders, the elbows'
        /// bend and how far each hand sinks into the body (a hand through the body shows there), and the figure's height.
        ///   bash Tools/unity_batch.sh people-check AntepMuseum.Editor.PeopleCapture.Check [-peopleTag check] [-peopleIds torun,nermin] [-peopleNoticeBody 0.26]
        /// Pictures in Logs/look/people/&lt;tag&gt;/&lt;id&gt;_*.jpg.
        /// </summary>
        public static void Check()
        {
            ShaderUtil.allowAsyncCompilation = false;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "people", Arg("-peopleTag") ?? "check");
            Directory.CreateDirectory(folder);
            fillPower = .45f;
            written = 0;
            string[] asked = (Arg("-peopleIds") ?? "").Split(',').Where(s => s.Length > 0).ToArray();
            // -peopleNoticeBody 0.1 tries another torso share for the noticing look than VisitorWalk's.
            noticeBody = float.TryParse(Arg("-peopleNoticeBody"), NumberStyles.Float, CultureInfo.InvariantCulture, out float tried) ? tried : VisitorWalk.NoticeBody;
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var notes = new StringBuilder();
            foreach (var person in GeneratedPeople.Everyone())
            {
                if (asked.Length > 0 && !asked.Contains(person.id)) continue;
                try { CheckPerson(person, route, notes); }
                catch (System.Exception problem) { notes.AppendLine($"{person.id}: NOT CHECKED: {problem.Message}"); }
            }
            File.WriteAllText(Path.Combine(folder, "Measures-check.txt"), notes.ToString());
            Debug.Log($"PEOPLE CHECK: {written} images in {folder}\n{notes}");
        }

        private static void CheckPerson(GeneratedPeople.Person person, MuseumRoute route, StringBuilder notes)
        {
            stature = person.stature;
            string skullName = person.avatar.humanDescription.human.First(b => b.humanName == "Head").boneName;
            var skullAtRest = person.prefab.GetComponentsInChildren<Transform>(true).First(t => t.name == skullName);
            headRest = Quaternion.Inverse(person.prefab.transform.rotation) * skullAtRest.rotation;

            // The hall the cast put the person in (the visitor's own body is in Memory.unity and in the strollers).
            Scene main = default;
            Animator cast = null;
            int hallId = -1;
            foreach (int candidate in Enumerable.Range(0, 9))
            {
                string path = $"Assets/Scenes/Campaign/Museum{candidate:00}.unity";
                if (!File.Exists(path)) continue;
                main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                var hall = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                cast = hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Animator>(true))
                    .FirstOrDefault(a => a.GetComponent<VisitorWalk>() && a.avatar == person.avatar);
                if (cast) { hallId = candidate; break; }
            }
            if (!cast)
            {
                main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum02.unity", OpenSceneMode.Additive);
                cast = main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Animator>(true)).FirstOrDefault(a => a.GetComponent<VisitorWalk>() && a.avatar == person.avatar);
                hallId = 2;
            }
            if (!cast) { notes.AppendLine($"{person.id}: stands in no generated hall and is not the visitor"); return; }
            SceneManager.SetActiveScene(main);

            var rig = new GameObject("People check", typeof(Camera));
            camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .05f; camera.farClipPlane = 460f;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(hallId, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            foreach (var stroller in Object.FindObjectsByType<MuseumStroller>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var renderer in stroller.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            fill = new GameObject("Review fill", typeof(Light)).GetComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(1f, .97f, .92f);
            fill.shadows = LightShadows.None;
            fill.enabled = false;

            var figure = Object.Instantiate(cast.gameObject).GetComponent<Animator>();
            figure.name = "Check " + person.id;
            figure.gameObject.SetActive(true);
            foreach (var renderer in figure.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
            foreach (var body in figure.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(body);
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            bool castWasOn = cast.gameObject.activeSelf;
            cast.gameObject.SetActive(false);
            string controller = figure.runtimeAnimatorController ? AssetDatabase.GetAssetPath(figure.runtimeAnimatorController) : "none";
            try
            {
                var (spot, line, room) = OpenFloor(route, hallId, cast.transform.position);
                float far = Mathf.Min(room - .25f, 4.2f);
                figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up));
                Pose(figure, "Idle", .13f);
                float tall = Height(figure);
                notes.AppendLine($"\n{person.name} ({person.id}) in hall {hallId}: listed stature {person.stature:F2} m, top {person.top:F2} m; standing figure {tall:F2} m tall; " +
                    $"scale {figure.transform.lossyScale.y:F3}; controller {controller}; open floor {spot} with {room:F1} m clear");
                Vector3 eye = spot + line * far + Vector3.up * 1.05f;
                Vector3 aim = spot + Vector3.up * (tall * .5f);
                Vector3 talker = spot + line * 1.2f + Vector3.up * route.eyeHeight;
                foreach (var (label, state, moment, weight, body) in CheckPoses)
                {
                    figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up));
                    var views = label == "idle" ? new[] { ("front", 0f), ("quarter", -40f), ("side", -90f), ("back", 180f) }
                        : label == "still" ? new[] { ("side", -90f) }
                        : label == "talk45" ? new[] { ("front", 0f), ("quarter", -40f), ("side", -90f) }
                        : new[] { ("front", 0f), ("quarter", 40f) };
                    foreach (var (view, yaw) in views)
                    {
                        // The person turns, the camera and the visitor they talk to stay where they are.
                        figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, yaw, 0f));
                        Engine(figure, state, moment, talker, weight, label == "idle" ? noticeBody : body, new StringBuilder(), label);
                        camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(eye, aim)) * Mathf.Rad2Deg;
                        Shoot($"{person.id}_{label}_{view}", eye, aim, false, 720, 960);
                        Shoot($"{person.id}_{label}_{view}_fill", eye, aim, true, 720, 960);
                        if (view == "front" || view == "side") notes.AppendLine($"  {label} {view}: {Shape(figure, spot)}");
                    }
                    if (label == "talk45")
                    {
                        figure.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(line, Vector3.up));
                        Engine(figure, state, moment, talker, weight, body, new StringBuilder(), label);
                        Vector3 head = Bone(figure, HumanBodyBones.Head).position + Vector3.up * .04f;
                        camera.fieldOfView = 30f;
                        Shoot($"{person.id}_face_talk", talker, head, true, 800, 800);
                        Shoot($"{person.id}_bust_talk", talker + (talker - head).normalized * .7f, head + Vector3.down * .35f, false, 800, 800);
                    }
                }

                if (person.id == "torun") SiteLooks(figure, person.id, spot, line, far, route.eyeHeight, notes);

                // The two bodies that also stroll the halls, at a stroller's pace (MuseumStroller.pace, VisitorWalk.BlendFor).
                if (person.id == "torun" || person.id == "nermin")
                {
                    var walk = new SerializedObject(figure.GetComponent<VisitorWalk>());
                    float measured = walk.FindProperty("gait.measuredScale").floatValue;
                    float walkSpeed = walk.FindProperty("gait.walkSpeed").floatValue, jogSpeed = walk.FindProperty("gait.jogSpeed").floatValue;
                    float stride = Mathf.Max(.2f, figure.transform.lossyScale.y * (figure.isHuman ? figure.humanScale : measured) / Mathf.Max(.2f, measured));
                    float blend = Mathf.Min(VisitorWalk.BlendFor(.8f / stride, walkSpeed, jogSpeed), jogSpeed);
                    var ground = new VisitorGrounding();
                    // REPAIR 25 Nov 2026: the walk the strollers in this body really walk (their own controller, CharacterCast.Walker).
                    var strolling = Object.FindObjectsByType<MuseumStroller>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                        .Select(m => m.figure ? m.figure.GetComponent<Animator>() : null).FirstOrDefault(a => a && a.avatar == figure.avatar);
                    if (strolling) figure.runtimeAnimatorController = strolling.runtimeAnimatorController;
                    notes.AppendLine(string.Format(CultureInfo.InvariantCulture, "  walk at 0.8 m/s: blend {0:F2} (stride factor {1:F3}), controller {2}", blend, stride,
                        AssetDatabase.GetAssetPath(figure.runtimeAnimatorController)));
                    foreach (float moment in new[] { 0f, .25f, .5f, .75f })
                        foreach (var (view, yaw) in new[] { ("front", 0f), ("side", -90f), ("back", 180f) })
                        {
                            Act(figure, VisitorMotion.Locomotion, moment, blend, false, spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, yaw, 0f), 0f, 0f, ground);
                            camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(eye, aim)) * Mathf.Rad2Deg;
                            Shoot($"{person.id}_walk{Mathf.RoundToInt(moment * 100):00}_{view}_fill", eye, aim, true, 720, 960);
                            if (view == "side") notes.AppendLine($"  walk {moment:F2}: {Shape(figure, spot)}");
                        }
                }
            }
            finally
            {
                Object.DestroyImmediate(figure.gameObject);
                cast.gameObject.SetActive(castWasOn);
                Object.DestroyImmediate(rig);
                Object.DestroyImmediate(fill.gameObject);
            }
        }

        /// <summary>
        /// LOOK 26 Nov 2026: the visitor at a site, as the player sees them. A site hands the visitor a point 1.25 m over
        /// itself to look at (MuseumSite.Point) and the visitor stands right at it; the play run's frames showed the
        /// visitor with no head from the shoulder camera there. Each place is shot standing and turning a key, with the
        /// point as the site gives it ("before") and as <see cref="VisitorWalk.Within"/> hands it on ("after"), from the
        /// shoulder camera and from the side.
        /// </summary>
        private static void SiteLooks(Animator figure, string id, Vector3 spot, Vector3 line, float far, float eyeHeight, StringBuilder notes)
        {
            Quaternion facing = Quaternion.LookRotation(line, Vector3.up);
            Vector3 eyes = spot + Vector3.up * eyeHeight, aside = Vector3.Cross(Vector3.up, line).normalized;
            // How far ahead the site is, and how high the point: on the site, a step from it, a lock on a low bench, a stride off.
            var places = new[] { ("on", .12f, 1.25f), ("step", .45f, 1.25f), ("bench", .5f, .55f), ("stride", 1.2f, 1.25f) };
            var poses = new[] { ("stand", VisitorMotion.Locomotion, .13f), ("key", nameof(VisitorGesture.Interact), .5f) };
            VisitorCamera.Shoulder(false, out float boom, out float right, out float up, out float lens, out float pivotHeight, out float tilt);
            foreach (var (place, ahead, height) in places)
                foreach (var (pose, state, moment) in poses)
                    foreach (bool held in new[] { false, true })
                    {
                        figure.transform.SetPositionAndRotation(spot, facing);
                        Vector3 point = spot + line * ahead + Vector3.up * height;
                        Engine(figure, state, moment, held ? VisitorWalk.Within(eyes, line, point) : point, 1f, .18f, new StringBuilder(), place);
                        string name = $"{id}_site_{place}_{pose}_{(held ? "after" : "before")}";
                        Quaternion aim = facing * Quaternion.Euler(8f, 0f, 0f);
                        Vector3 pivot = spot + Vector3.up * pivotHeight;
                        camera.fieldOfView = lens;
                        ShootAt(name + "_behind", pivot + aim * new Vector3(right, up, 0f) + aim * Vector3.back * boom, aim * Quaternion.Euler(tilt, 0f, 0f), true, 640, 480);
                        camera.fieldOfView = 34f;
                        Shoot(name + "_side", spot + aside * Mathf.Min(far, 3.2f) + Vector3.up * 1.3f, spot + Vector3.up * 1.2f, true, 480, 480);
                        notes.AppendLine($"  site {place} {pose} {(held ? "after" : "before")}: {Shape(figure, spot)}");
                    }
        }

        /// <summary>What a player would see as broken, in numbers: soles, head against the shoulders, elbows, hands in the body.</summary>
        private static string Shape(Animator figure, Vector3 floor)
        {
            Transform head = Bone(figure, HumanBodyBones.Head), neck = Bone(figure, HumanBodyBones.Neck);
            Vector3 across = Bone(figure, HumanBodyBones.RightUpperArm).position - Bone(figure, HumanBodyBones.LeftUpperArm).position;
            Vector3 up = (neck.position - Bone(figure, HumanBodyBones.Hips).position).normalized;
            Vector3 forward = Vector3.Cross(across.normalized, up).normalized;
            Quaternion trunk = Quaternion.LookRotation(forward, up);
            Quaternion skull = head.rotation * Quaternion.Inverse(figure.transform.rotation * headRest);
            Vector3 gaze = Quaternion.Inverse(trunk) * (skull * figure.transform.forward);
            float tilt = Mathf.Asin(Mathf.Clamp(gaze.y, -1f, 1f)) * Mathf.Rad2Deg, turn = Mathf.Atan2(gaze.x, gaze.z) * Mathf.Rad2Deg;
            float Elbow(HumanBodyBones a, HumanBodyBones b, HumanBodyBones c) => Vector3.Angle(Bone(figure, b).position - Bone(figure, a).position, Bone(figure, c).position - Bone(figure, b).position);
            // A hand inside the trunk: its distance to the line from the hips to the neck, against the half width of the shoulders.
            float Inside(HumanBodyBones hand)
            {
                Vector3 h = Bone(figure, hand).position, a = Bone(figure, HumanBodyBones.Hips).position, b = neck.position;
                Vector3 ab = b - a;
                float t = Mathf.Clamp01(Vector3.Dot(h - a, ab) / ab.sqrMagnitude);
                return Vector3.Distance(h, a + ab * t);
            }
            float half = across.magnitude * .5f;
            // How far the trunk (hips to neck) leans back from upright, against the way the feet face, and to the side.
            Vector3 spine = neck.position - Bone(figure, HumanBodyBones.Hips).position;
            Vector3 facing = figure.transform.forward, right = figure.transform.right;
            float back = Mathf.Atan2(-Vector3.Dot(spine, facing), spine.y) * Mathf.Rad2Deg, aside = Mathf.Atan2(Vector3.Dot(spine, right), spine.y) * Mathf.Rad2Deg;
            return string.Format(CultureInfo.InvariantCulture,
                "head bone {10:F2} m up; soles {0:+0.000;-0.000} m; trunk {8:+0.0;-0.0} deg back, {9:+0.0;-0.0} deg right; head {1:+0;-0} deg up, {2:+0;-0} deg right of the chest; elbows bent {3:F0} / {4:F0} deg (L/R); hands {5:F2} / {6:F2} m from the spine line (shoulder half width {7:F2})",
                Soles(figure) - floor.y, tilt, turn, Elbow(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand), Elbow(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
                Inside(HumanBodyBones.LeftHand), Inside(HumanBodyBones.RightHand), half, back, aside, head.position.y - floor.y);
        }
    }
}
