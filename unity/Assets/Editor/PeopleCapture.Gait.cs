using System;
using System.Collections.Generic;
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
        // ------------------------------------------------------------------ how a walk reads (WALK 25 Nov 2026, evening)

        /// <summary>One posed moment of a walk in the walker's own frame: x to its right, y up, z ahead, metres from its origin.</summary>
        private struct GaitPose
        {
            public Vector3 left, right, hips, head, leftHand, rightHand;
            public float pelvisRoll, pelvisTurn, chestRoll, chestTurn, sideLean, lean, elbow, wrist;
        }

        private static GaitPose ReadGait(Animator figure, Vector3 at, Vector3 ahead)
        {
            Vector3 side = Vector3.Cross(Vector3.up, ahead);
            Vector3 Local(HumanBodyBones bone)
            {
                Vector3 d = Bone(figure, bone).position - at;
                return new Vector3(Vector3.Dot(d, side), d.y, Vector3.Dot(d, ahead));
            }
            // A line across the body (thighs or shoulders): how far its right end is above and ahead of its left end, in degrees.
            static float Rise(Vector3 across) => Mathf.Atan2(across.y, across.x) * Mathf.Rad2Deg;
            static float Ahead(Vector3 across) => Mathf.Atan2(across.z, across.x) * Mathf.Rad2Deg;
            Vector3 thighs = Local(HumanBodyBones.RightUpperLeg) - Local(HumanBodyBones.LeftUpperLeg);
            Vector3 shoulders = Local(HumanBodyBones.RightUpperArm) - Local(HumanBodyBones.LeftUpperArm);
            Vector3 trunk = Local(HumanBodyBones.Neck) - Local(HumanBodyBones.Hips);
            // How far a joint bends away from straight, in degrees, averaged over both sides.
            float Bend(HumanBodyBones a, HumanBodyBones b, HumanBodyBones c, HumanBodyBones d, HumanBodyBones e, HumanBodyBones f)
            {
                float One(HumanBodyBones from, HumanBodyBones at, HumanBodyBones to) =>
                    Bone(figure, from) && Bone(figure, at) && Bone(figure, to) ? Vector3.Angle(Bone(figure, at).position - Bone(figure, from).position, Bone(figure, to).position - Bone(figure, at).position) : 0f;
                return (One(a, b, c) + One(d, e, f)) * .5f;
            }
            return new GaitPose
            {
                left = Local(HumanBodyBones.LeftFoot), right = Local(HumanBodyBones.RightFoot), hips = Local(HumanBodyBones.Hips),
                head = Local(HumanBodyBones.Head), leftHand = Local(HumanBodyBones.LeftHand), rightHand = Local(HumanBodyBones.RightHand),
                pelvisRoll = Rise(thighs), pelvisTurn = Ahead(thighs), chestRoll = Rise(shoulders), chestTurn = Ahead(shoulders),
                sideLean = Mathf.Atan2(trunk.x, trunk.y) * Mathf.Rad2Deg, lean = Mathf.Atan2(trunk.z, trunk.y) * Mathf.Rad2Deg,
                elbow = Bend(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
                wrist = Bend(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal)
            };
        }

        /// <summary>
        /// The numbers that make a walk read as calm or as swaying, over one whole cycle of poses: how far apart the feet are
        /// set while each one stands (and whether a foot crosses the line under the body), how far the hips travel from side
        /// to side, how much the pelvis rolls and turns, the shoulders, the head, the sideways lean, the hands.
        /// </summary>
        private static string GaitSummary(GaitPose[] poses)
        {
            float Range(Func<GaitPose, float> value) => poses.Max(value) - poses.Min(value);
            var leftStands = poses.Where(p => p.left.y <= p.right.y).ToArray();
            var rightStands = poses.Where(p => p.right.y < p.left.y).ToArray();
            float leftAt = leftStands.Length > 0 ? leftStands.Average(p => p.left.x) : 0f, rightAt = rightStands.Length > 0 ? rightStands.Average(p => p.right.x) : 0f;
            float inmost = Mathf.Min(leftStands.Length > 0 ? leftStands.Min(p => -p.left.x) : 0f, rightStands.Length > 0 ? rightStands.Min(p => p.right.x) : 0f);
            return $"feet set {(rightAt - leftAt) * 100f:F1} cm apart (a standing foot at least {inmost * 100f:+0.0;-0.0} cm outside the middle line); " +
                   $"hips sway {Range(p => p.hips.x) * 100f:F1} cm, bob {Range(p => p.hips.y) * 100f:F1} cm; pelvis rolls {Range(p => p.pelvisRoll):F1} deg, turns {Range(p => p.pelvisTurn):F1} deg; " +
                   $"shoulders roll {Range(p => p.chestRoll):F1} deg, turn {Range(p => p.chestTurn):F1} deg ({Range(p => p.chestTurn - p.pelvisTurn):F1} against the hips); " +
                   $"head sways {Range(p => p.head.x) * 100f:F1} cm; trunk leans {poses.Average(p => p.lean):+0.0;-0.0} deg forward and {Range(p => p.sideLean):F1} deg from side to side; " +
                   $"hands {poses.Average(p => -p.leftHand.x) * 100f:F0} / {poses.Average(p => p.rightHand.x) * 100f:F0} cm out from the middle, swing {Range(p => p.leftHand.z) * 100f:F0} / {Range(p => p.rightHand.z) * 100f:F0} cm, " +
                   $"on average {poses.Average(p => p.leftHand.z + p.rightHand.z) * 50f:+0;-0} cm ahead of the origin; elbows bent {poses.Average(p => p.elbow):F0} deg, wrists {poses.Average(p => p.wrist):F0} deg";
        }

        /// <summary>
        /// The player's walk next to candidate walks made from it (MotionForge.Calm), on the player's own figure in hall 2:
        /// for each, the numbers of <see cref="GaitSummary"/> over 48 moments of one cycle, and pictures at 8 moments from the
        /// shoulder camera (gait_&lt;name&gt;_behind_N), from straight behind at hip height (_back_N) and from the side (_side_N).
        /// Logs/look/people/&lt;tag&gt;/Measures-gait.txt.
        ///   bash Tools/unity_batch.sh gait-study AntepMuseum.Editor.PeopleCapture.GaitStudy [-peopleTag gait-study]
        /// </summary>
        public static void GaitStudy()
        {
            ShaderUtil.allowAsyncCompilation = false;
            const int hallId = 2, moments = 48, shown = 8;
            fillPower = .45f;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "people", Arg("-peopleTag") ?? "gait-study");
            Directory.CreateDirectory(folder);
            written = 0;
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{hallId:00}.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var owner = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            var cast = owner ? owner.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.GetComponent<VisitorWalk>()) : null;
            if (!cast) throw new InvalidDataException("Gait study: Memory.unity has no 'Museum visitor' with an animated figure.");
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
            figure.name = "Gait study";
            foreach (var renderer in figure.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
            foreach (var body in figure.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(body);
            var walk = new SerializedObject(cast.GetComponent<VisitorWalk>());
            float walkSpeed = walk.FindProperty("gait.walkSpeed").floatValue;
            var (start, ahead) = WalkingSpot(route, hallId);
            var (spot, line, room) = OpenFloor(route, hallId, start);
            float tall = Height(figure);
            var ground = new VisitorGrounding();
            var original = figure.runtimeAnimatorController;
            var shared = original is AnimatorOverrideController replaced ? replaced.runtimeAnimatorController : original;
            var standing = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            if (original is AnimatorOverrideController stand) stand.GetOverrides(standing);
            var walkClip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/Walk.anim");
            var formalClip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/WalkFormal.anim");

            var candidates = new List<(string name, AnimationClip clip, string recipe)>
            {
                ("walk", walkClip, "the game's walk (Walk_Loop) as baked"),
                ("formal", formalClip, "Walk_Formal_Loop as baked"),
            };
            foreach (var (name, from, calming, planted) in StudyRecipes(walkClip, formalClip))
            {
                var made = MotionForge.Calm(from, calming, from.name, formalClip);
                if (planted) MotionForge.Plant(made, from);
                candidates.Add((name, made, $"{from.name} calmed{(planted ? " and set down on its feet" : "")}: {JsonUtility.ToJson(calming)}"));
            }

            var notes = new StringBuilder();
            notes.AppendLine($"gait study in hall {hallId} on '{cast.name}': {moments} moments a cycle, pictures at {shown}");
            try
            {
                foreach (var (name, clip, recipe) in candidates)
                {
                    // The figure's own controller with only its walk replaced: the game's path from blend to pose.
                    var trial = new AnimatorOverrideController(shared);
                    var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                    trial.GetOverrides(pairs);
                    for (int i = 0; i < pairs.Count; i++)
                    {
                        var key = pairs[i].Key;
                        var kept = standing.FirstOrDefault(p => p.Key == key).Value;
                        pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, key && key.name == "Walk" ? clip : kept);
                    }
                    trial.ApplyOverrides(pairs);
                    figure.runtimeAnimatorController = trial;
                    var poses = new GaitPose[moments];
                    Quaternion facing = Quaternion.LookRotation(ahead, Vector3.up);
                    for (int i = 0; i < moments; i++)
                    {
                        Act(figure, VisitorMotion.Locomotion, (float)i / moments, walkSpeed, false, start, facing, 0f, 0f, ground);
                        poses[i] = ReadGait(figure, start, ahead);
                    }
                    notes.AppendLine($"{name}: {recipe}\n    {GaitSummary(poses)}");
                    float cycle = clip.length / (VisitorMotor.WalkSpeed / walkSpeed);
                    for (int i = 0; i < shown; i++)
                    {
                        float moment = (float)i / shown;
                        Vector3 at = start + ahead * (VisitorMotor.WalkSpeed * cycle * moment);
                        Act(figure, VisitorMotion.Locomotion, moment, walkSpeed, false, at, facing, 0f, 0f, ground);
                        VisitorCamera.Shoulder(false, out float boom, out float right, out float up, out float lens, out float pivot, out float tilt);
                        Quaternion aim = facing * Quaternion.Euler(8f, 0f, 0f);
                        camera.fieldOfView = lens;
                        ShootAt($"gait_{name}_behind_{i}", at + Vector3.up * pivot + aim * new Vector3(right, up, 0f) + aim * Vector3.back * boom, aim * Quaternion.Euler(tilt, 0f, 0f), false, 960, 540);
                        camera.fieldOfView = 30f;
                        Shoot($"gait_{name}_back_{i}", at - ahead * 4.2f + Vector3.up * 1.0f, at + Vector3.up * .95f, true, 540, 720);
                        float far = Mathf.Min(room - .25f, 4.6f);
                        Vector3 view = spot + line * far + Vector3.up * 1.05f, middle = spot + Vector3.up * (tall * .5f);
                        Act(figure, VisitorMotion.Locomotion, moment, walkSpeed, false, spot, Quaternion.LookRotation(line, Vector3.up) * Quaternion.Euler(0f, -90f, 0f), 0f, 0f, ground);
                        camera.fieldOfView = 2f * Mathf.Atan((tall * .5f + .16f) / Vector3.Distance(view, middle)) * Mathf.Rad2Deg;
                        Shoot($"gait_{name}_side_{i}", view, middle, true, 540, 720);
                    }
                    Object.DestroyImmediate(trial);
                }
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "Measures-gait.txt"), notes.ToString());
                Object.DestroyImmediate(figure.gameObject);
                Object.DestroyImmediate(rig);
                Object.DestroyImmediate(fill.gameObject);
            }
            Debug.Log($"GAIT STUDY: {written} images in {folder}\n{notes}");
        }

        /// <summary>REPAIR 25 Nov 2026: the evening's first calm walk (before the stride, the head and Plant), for comparison.</summary>
        internal static MotionForge.Calming Evening
        {
            get { var evening = MotionForge.GrandsonWalk; evening.turn = .7f; evening.stride = 0f; evening.head = 0f; return evening; }
        }

        /// <summary>
        /// The calmed walks the study compares with the walk as baked: the grandson's walk as shipped, the evening's first calm
        /// walk (REPAIR 25 Nov 2026: short steps, not set down on its feet) and a shorter and a longer step than the shipped one.
        /// </summary>
        private static IEnumerable<(string name, AnimationClip from, MotionForge.Calming calming, bool planted)> StudyRecipes(AnimationClip walk, AnimationClip formal)
        {
            var shipped = MotionForge.GrandsonWalk;
            yield return ("grandson", walk, shipped, true);
            yield return ("grandson-evening", walk, Evening, false);
            var shorter = shipped; shorter.stride = .15f;
            yield return ("grandson-shorter", walk, shorter, true);
            var longer = shipped; longer.stride = .35f;
            yield return ("grandson-longer", walk, longer, true);
        }
    }
}
