using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Converts the CC0 Universal Animation Library clips into Unity Humanoid
    /// clips. Every character with a Humanoid avatar then shares one motion set
    /// with engine retargeting, which replaces the hand-made offline transfer.
    ///
    ///   Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.MotionForge.Run
    /// </summary>
    internal static class MotionForge
    {
        internal const string Source = "Assets/Art/Motion/UAL1_RM.glb";
        internal const string Folder = "Assets/Art/Motion";
        internal const string Clips = Folder + "/Clips";
        internal const string AvatarPath = Folder + "/MannequinAvatar.asset";
        internal const string Index = Folder + "/Motion.json";
        private const int Rate = 30;

        [Serializable] internal sealed class Catalog { public Entry[] clips; }
        [Serializable] internal sealed class Entry { public string name, source; public float length, speed; public bool loop; }

        // name in the game, clip in the library, loops, keep its travel as measured speed
        private static readonly (string name, string source, bool loop)[] Wanted =
        {
            ("Idle", "Idle_Loop", true), ("IdleLook", "Idle_LookAround_Loop", true),
            ("Walk", "Walk_Loop", true), ("WalkFormal", "Walk_Formal_Loop", true),
            ("Jog", "Jog_Fwd_Loop", true), ("Sprint", "Sprint_Loop", true),
            ("WalkBack", "Jog_Bwd_Loop", true), ("StrafeLeft", "Jog_Left_Loop", true), ("StrafeRight", "Jog_Right_Loop", true),
            ("Talk", "Idle_Talking_Loop", true), ("Interact", "Interact", false), ("PickUp", "PickUp_Table", false),
            ("Give", "Counter_Give", false), ("Show", "Counter_Show", false), ("Kneel", "Fixing_Kneeling", false),
            ("TurnLeft", "Turn90_L", false), ("TurnRight", "Turn90_R", false),
            ("Sit", "Sitting_Idle_Loop", true), ("SitTalk", "Sitting_Talking_Loop", true), ("SitNod", "Sitting_Nodding_Loop", true),
            ("Celebrate", "Celebration", false), ("Tired", "Idle_Tired_Loop", true), ("Drive", "Driving_Loop", true),
            // Bakes jump clip when missing without altering existing locomotion clips.
            ("JumpStart", "Jump_Start", false), ("JumpLoop", "Jump_Loop", true), ("JumpLand", "Jump_Land", false)
        };

        private static readonly (string human, string bone)[] Body =
        {
            ("Hips", "pelvis"), ("Spine", "spine_01"), ("Chest", "spine_02"), ("UpperChest", "spine_03"),
            ("Neck", "neck_01"), ("Head", "Head"),
            ("LeftShoulder", "clavicle_l"), ("LeftUpperArm", "upperarm_l"), ("LeftLowerArm", "lowerarm_l"), ("LeftHand", "hand_l"),
            ("RightShoulder", "clavicle_r"), ("RightUpperArm", "upperarm_r"), ("RightLowerArm", "lowerarm_r"), ("RightHand", "hand_r"),
            ("LeftUpperLeg", "thigh_l"), ("LeftLowerLeg", "calf_l"), ("LeftFoot", "foot_l"), ("LeftToes", "ball_l"),
            ("RightUpperLeg", "thigh_r"), ("RightLowerLeg", "calf_r"), ("RightFoot", "foot_r"), ("RightToes", "ball_r")
        };

        public static void Run()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
            if (!model) throw new FileNotFoundException("Universal Animation Library is missing: " + Source);
            var library = AssetDatabase.LoadAllAssetsAtPath(Source).OfType<AnimationClip>()
                .GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());
            if (library.Count < 100) throw new InvalidDataException($"Only {library.Count} library clips imported.");
            if (!AssetDatabase.IsValidFolder(Clips)) AssetDatabase.CreateFolder(Folder, "Clips");

            var actor = Object.Instantiate(model);
            actor.name = "Mannequin";
            try
            {
                var bones = actor.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                var root = bones["root"];
                if (library.TryGetValue("A_TPose", out var rest)) rest.SampleAnimation(actor, 0);
                EnforceTPose(bones);
                Vector3 rootPosition = root.localPosition; Quaternion rootRotation = root.localRotation;

                var avatar = BuildAvatar(actor, bones);
                var existing = AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
                if (existing) AssetDatabase.DeleteAsset(AvatarPath);
                avatar.name = "MannequinAvatar";
                AssetDatabase.CreateAsset(avatar, AvatarPath);

                var entries = new List<Entry>();
                using var handler = new HumanPoseHandler(avatar, actor.transform);
                foreach (var item in Wanted)
                {
                    if (!library.TryGetValue(item.source, out var clip)) { Debug.LogWarning("Motion forge: no clip " + item.source); continue; }
                    float speed = Bake(actor, handler, root, rootPosition, rootRotation, clip, item.name, item.loop);
                    entries.Add(new Entry { name = item.name, source = item.source, length = clip.length, speed = speed, loop = item.loop });
                }
                File.WriteAllText(Index, JsonUtility.ToJson(new Catalog { clips = entries.ToArray() }, true));
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("MOTION FORGE: " + entries.Count + " humanoid clips. " +
                    string.Join(", ", entries.Select(e => $"{e.name} {e.length:F2}s {e.speed:F2}m/s")));
            }
            finally { Object.DestroyImmediate(actor); }
        }

        /// <summary>
        /// Bakes only the clips of <see cref="Wanted"/> that are not in the index yet, on the avatar that already exists,
        /// and adds them to the index. Nothing baked earlier is rewritten and the avatar keeps its identity, so scenes,
        /// people and the override controllers that point at them stay valid.
        ///   bash Tools/unity_batch.sh motion-add AntepMuseum.Editor.MotionForge.AddMissing
        /// </summary>
        public static void AddMissing()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
            if (!model || !avatar || !File.Exists(Index)) throw new FileNotFoundException("Motion forge: the library, the mannequin avatar or the index is missing; run MotionForge.Run first.");
            var library = AssetDatabase.LoadAllAssetsAtPath(Source).OfType<AnimationClip>().GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());
            var entries = JsonUtility.FromJson<Catalog>(File.ReadAllText(Index)).clips.ToList();
            var actor = Object.Instantiate(model);
            actor.name = "Mannequin";
            var added = new List<string>();
            try
            {
                var bones = actor.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                var root = bones["root"];
                if (library.TryGetValue("A_TPose", out var rest)) rest.SampleAnimation(actor, 0);
                EnforceTPose(bones);
                Vector3 rootPosition = root.localPosition; Quaternion rootRotation = root.localRotation;
                using var handler = new HumanPoseHandler(avatar, actor.transform);
                foreach (var item in Wanted)
                {
                    if (entries.Any(e => e.name == item.name) && File.Exists($"{Clips}/{item.name}.anim")) continue;
                    if (!library.TryGetValue(item.source, out var clip)) throw new FileNotFoundException("Motion forge: the library has no clip " + item.source);
                    float speed = Bake(actor, handler, root, rootPosition, rootRotation, clip, item.name, item.loop);
                    entries.RemoveAll(e => e.name == item.name);
                    entries.Add(new Entry { name = item.name, source = item.source, length = clip.length, speed = speed, loop = item.loop });
                    added.Add($"{item.name} {clip.length:F2}s");
                }
                File.WriteAllText(Index, JsonUtility.ToJson(new Catalog { clips = entries.ToArray() }, true));
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("MOTION FORGE: added " + (added.Count == 0 ? "nothing (all clips are baked)" : string.Join(", ", added)));
            }
            finally { Object.DestroyImmediate(actor); }
        }

        /// <summary>Renders library pose (left) against the baked humanoid pose (right) for review.</summary>
        public static void Preview()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
            var library = AssetDatabase.LoadAllAssetsAtPath(Source).OfType<AnimationClip>().GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var sun = new GameObject("Key", typeof(Light)).GetComponent<Light>();
            sun.type = LightType.Directional; sun.intensity = 1.3f; sun.transform.rotation = Quaternion.Euler(38, 150, 0);
            RenderSettings.ambientLight = new Color(.45f, .45f, .5f);
            var camera = new GameObject("Preview", typeof(Camera)).GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.16f, .17f, .19f); camera.fieldOfView = 32;
            string folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "forge");
            Directory.CreateDirectory(folder);
            var pairs = new[] { ("Walk", "Walk_Loop", .30f), ("Jog", "Jog_Fwd_Loop", .30f), ("Idle", "Idle_Loop", .5f), ("Talk", "Idle_Talking_Loop", .4f), ("Interact", "Interact", .5f), ("Sit", "Sitting_Idle_Loop", .5f) };
            foreach (var pair in pairs)
            {
                var a = Object.Instantiate(model); var b = Object.Instantiate(model);
                a.transform.position = new Vector3(-.75f, 0, 0); b.transform.position = new Vector3(.75f, 0, 0);
                var source = library[pair.Item2];
                source.SampleAnimation(a, source.length * pair.Item3);
                var rootA = a.GetComponentsInChildren<Transform>(true).First(t => t.name == "root");
                rootA.localPosition = Vector3.zero;
                var animator = b.GetComponent<Animator>() ? b.GetComponent<Animator>() : b.AddComponent<Animator>();
                animator.avatar = avatar;
                var baked = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Clips}/{pair.Item1}.anim");
                baked.SampleAnimation(b, baked.length * pair.Item3);
                foreach (var view in new[] { ("front", new Vector3(0, 1.0f, 6.2f)), ("side", new Vector3(6.2f, 1.0f, .0f)) })
                {
                    if (view.Item1 == "side") { a.transform.position = new Vector3(0, 0, -.9f); b.transform.position = new Vector3(0, 0, .9f); }
                    camera.transform.position = view.Item2; camera.transform.LookAt(new Vector3(0, .95f, 0));
                    var target = RenderTexture.GetTemporary(960, 540, 24);
                    camera.targetTexture = target; camera.Render();
                    RenderTexture.active = target;
                    var image = new Texture2D(960, 540, TextureFormat.RGB24, false);
                    image.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); image.Apply();
                    RenderTexture.active = null; camera.targetTexture = null;
                    File.WriteAllBytes(Path.Combine(folder, $"{pair.Item1}_{view.Item1}.jpg"), image.EncodeToJPG(88));
                    Object.DestroyImmediate(image); RenderTexture.ReleaseTemporary(target);
                }
                Object.DestroyImmediate(a); Object.DestroyImmediate(b);
            }
            Debug.Log("MOTION FORGE PREVIEW written to " + folder);
        }

        private static float Bake(GameObject actor, HumanPoseHandler handler, Transform root, Vector3 restPosition,
            Quaternion restRotation, AnimationClip clip, string name, bool loop)
        {
            int frames = Mathf.Max(2, Mathf.RoundToInt(clip.length * Rate));
            var pose = new HumanPose();
            int muscles = HumanTrait.MuscleCount;
            var curves = new AnimationCurve[7 + muscles];
            for (int i = 0; i < curves.Length; i++) curves[i] = new AnimationCurve();

            clip.SampleAnimation(actor, 0);
            Vector3 first = root.position;
            clip.SampleAnimation(actor, clip.length);
            Vector3 travelled = root.position - first; travelled.y = 0;
            float speed = loop ? travelled.magnitude / Mathf.Max(.01f, clip.length) : 0;

            Quaternion previous = Quaternion.identity;
            for (int f = 0; f <= frames; f++)
            {
                float t = clip.length * f / frames;
                // The final key of a loop repeats the first pose exactly.
                clip.SampleAnimation(actor, loop && f == frames ? 0 : t);
                // Travel is supplied by the character controller; clips stay in place.
                root.localPosition = restPosition; root.localRotation = restRotation;
                handler.GetHumanPose(ref pose);
                Quaternion q = pose.bodyRotation;
                if (f > 0 && Quaternion.Dot(previous, q) < 0) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                previous = q;
                Key(curves[0], t, pose.bodyPosition.x); Key(curves[1], t, pose.bodyPosition.y); Key(curves[2], t, pose.bodyPosition.z);
                Key(curves[3], t, q.x); Key(curves[4], t, q.y); Key(curves[5], t, q.z); Key(curves[6], t, q.w);
                for (int m = 0; m < muscles; m++) Key(curves[7 + m], t, pose.muscles[m]);
            }

            string path = $"{Clips}/{name}.anim";
            var output = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (!output) { output = new AnimationClip { name = name }; AssetDatabase.CreateAsset(output, path); }
            output.ClearCurves();
            output.frameRate = Rate;
            string[] rootNames = { "RootT.x", "RootT.y", "RootT.z", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            for (int i = 0; i < 7; i++) Write(output, rootNames[i], curves[i]);
            for (int m = 0; m < muscles; m++) Write(output, MuscleProperty(HumanTrait.MuscleName[m]), curves[7 + m]);
            var settings = AnimationUtility.GetAnimationClipSettings(output);
            settings.loopTime = loop; settings.loopBlend = false;
            // "Bake into pose": the clip supplies no root motion of its own.
            settings.loopBlendOrientation = true; settings.loopBlendPositionY = true; settings.loopBlendPositionXZ = true;
            settings.keepOriginalOrientation = true; settings.keepOriginalPositionY = true; settings.keepOriginalPositionXZ = true;
            settings.stopTime = clip.length;
            AnimationUtility.SetAnimationClipSettings(output, settings);
            EditorUtility.SetDirty(output);
            return speed;
        }

        /// <summary>
        /// Generates a calmer walking cycle from baked locomotion keyframes. How a calmer walk is made from a baked
        /// one, in the humanoid's own space, so it fits every figure the same way: what share of each side-to-side movement
        /// of the pelvis and spine is kept, and how far the legs and arms are set out from the body.
        /// </summary>
        [Serializable]
        internal struct Calming
        {
            /// <summary>Share kept of the body's travel from side to side.</summary>
            public float sway;
            /// <summary>Share kept of the pelvis' roll (one hip dropping as the other leg swings) and of its turn about the spine.</summary>
            public float roll, turn;
            /// <summary>Share kept of the spine's sideways bend and of its twist.</summary>
            public float bend, twist;
            /// <summary>Added to both thighs' In-Out muscle: plus sets the feet further apart.</summary>
            public float stance;
            /// <summary>Added to both upper arms' Down-Up muscle: plus lets the arms hang a little away from the body.</summary>
            public float arms;
            /// <summary>Added to the three Front-Back muscles of the spine.</summary>
            public float lean;
            /// <summary>Added to both elbows' Stretch muscle and to both wrists' Down-Up muscle.</summary>
            public float elbows, wrists;
            /// <summary>Share of the spine, head and arms taken from <c>upperFrom</c> (a walk of the same timing).</summary>
            public float upper;
            /// <summary>
            /// REPAIR 25 Nov 2026. Added share of the legs' and arms' swing about their average (the hips' and shoulders'
            /// Front-Back muscles; the knees and ankles take half of it): .3 makes every step about 30 % longer at the same
            /// timing. The body is then set down so that the lowest foot meets the floor as in the walk it was made from (Plant).
            /// </summary>
            public float stride;
            /// <summary>REPAIR 25 Nov 2026. Added to the neck's and the head's Nod Down-Up muscles: plus lifts the face (.25 is about 10 degrees each).</summary>
            public float head;
        }

        /// <summary>
        /// WALK 25 Nov 2026 (evening). The grandson's walk, chosen with PeopleCapture.GaitStudy on his own figure. The library
        /// walk rocks the upper body from side to side (shoulders roll 6 deg, the trunk leans 3.3 deg each way, the head
        /// travels 6 cm) and carries the hands in front of the hips with the elbows bent; the formal walk of the same library,
        /// which keeps the same time, holds the trunk still and lets the arms hang but swings them only 8 to 13 cm. Half of
        /// the formal walk's upper body on the library walk's legs, the pelvis and spine calmed, the feet and arms set a little
        /// out and the trunk tipped a little forward reads as a young man walking.
        /// </summary>
        ///
        /// Smooths start/stop foot placement across locomotion transitions.
        /// Measured with StrideStudy: the calm walk kept the library's short quick steps (0.65 m, 127 a minute at 1.38 m/s)
        /// and, never set back on the floor after its pelvis and legs were changed, its lowest sole rose and sank 5.6 cm in
        /// every cycle while the standing foot slid. Now the steps are longer (0.74 m, 112 a minute; WalkFilm), the pelvis keeps
        /// its whole turn (part of a long step), the body is set down onto the feet (Plant), the head is lifted from looking
        /// 20 degrees down at the chest, and the playback follows the ground the feet really cover (VisitorGait.walkCover).
        /// </summary>
        internal static readonly Calming GrandsonWalk = new Calming
        {
            sway = .7f, roll = .6f, turn = 1f, bend = .5f, twist = 1f, stance = .03f, arms = .03f, lean = -.15f, elbows = .05f, upper = .5f,
            stride = .25f, head = .25f
        };

        /// <summary>
        /// Applies normalized retargeted gait clips across stroller rigs. The strollers in Nermin's body walk the library walk with
        /// the head lifted: as baked it looks 20 degrees down at the chest the whole way (PeopleCapture.Check).
        /// </summary>
        internal static readonly Calming VisitorsWalk = new Calming { sway = 1f, roll = 1f, turn = 1f, bend = 1f, twist = 1f, head = .25f };

        internal const string CalmWalkPath = Clips + "/WalkCalm.anim";
        internal const string UprightWalkPath = Clips + "/WalkUpright.anim";

        /// <summary>
        /// Writes <see cref="CalmWalkPath"/>: the baked Walk calmed by <see cref="GrandsonWalk"/> with WalkFormal's upper body,
        /// set down onto its feet. An existing asset is overwritten in place, so whatever refers to it keeps its reference.
        /// </summary>
        internal static AnimationClip CalmWalk()
        {
            var walk = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Clips}/Walk.anim");
            var formal = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Clips}/WalkFormal.anim");
            if (!walk || !formal) throw new FileNotFoundException($"Motion forge: the calm walk is made from {Clips}/Walk.anim and WalkFormal.anim; run MotionForge.Run.");
            var made = Calm(walk, GrandsonWalk, "WalkCalm", formal);
            Plant(made, walk);
            return Store(made, CalmWalkPath);
        }

        /// <summary>Writes <see cref="UprightWalkPath"/>: the baked Walk with <see cref="VisitorsWalk"/>, set down onto its feet.</summary>
        internal static AnimationClip UprightWalk()
        {
            var walk = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Clips}/Walk.anim");
            if (!walk) throw new FileNotFoundException($"Motion forge: the upright walk is made from {Clips}/Walk.anim; run MotionForge.Run.");
            var made = Calm(walk, VisitorsWalk, "WalkUpright");
            Plant(made, walk);
            return Store(made, UprightWalkPath);
        }

        /// <summary>Stores a clip made in memory at <paramref name="path"/>, over an existing asset in place so its references hold.</summary>
        private static AnimationClip Store(AnimationClip made, string path)
        {
            var stored = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (!stored) { AssetDatabase.CreateAsset(made, path); return made; }
            string name = made.name;
            EditorUtility.CopySerialized(made, stored);
            stored.name = name;
            EditorUtility.SetDirty(stored);
            Object.DestroyImmediate(made);
            return stored;
        }

        /// <summary>
        /// A copy of a baked humanoid clip with its sideways motion calmed (<see cref="Calming"/>). Every movement is scaled
        /// about its own average over the clip, so a loop stays a loop and the forward motion, the steps and their timing are
        /// untouched. The result is a clip in memory; the caller stores it.
        /// </summary>
        internal static AnimationClip Calm(AnimationClip source, Calming calming, string name, AnimationClip upperFrom = null)
        {
            var bindings = AnimationUtility.GetCurveBindings(source);
            var curves = bindings.ToDictionary(b => b.propertyName, b => AnimationUtility.GetEditorCurve(source, b));
            if (upperFrom && calming.upper > 0f)
            {
                // The upper body of the other walk, keyed at this clip's own moments: both walks set the same foot down together.
                if (Mathf.Abs(upperFrom.length - source.length) > .01f)
                    throw new InvalidDataException($"Motion forge: {upperFrom.name} ({upperFrom.length:F3} s) and {source.name} ({source.length:F3} s) do not keep the same time.");
                var other = AnimationUtility.GetCurveBindings(upperFrom).ToDictionary(b => b.propertyName, b => AnimationUtility.GetEditorCurve(upperFrom, b));
                foreach (string property in curves.Keys.ToArray())
                {
                    if (!Upper(property) || !other.TryGetValue(property, out var theirs)) continue;
                    var ours = curves[property];
                    var mixed = new AnimationCurve();
                    foreach (var key in ours.keys) Key(mixed, key.time, Mathf.Lerp(key.value, theirs.Evaluate(key.time), calming.upper));
                    curves[property] = mixed;
                }
            }
            foreach (string need in new[] { "RootT.x", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" })
                if (!curves.ContainsKey(need)) throw new InvalidDataException($"Motion forge: {source.name} has no {need} curve to calm.");
            float[] times = curves["RootQ.x"].keys.Select(k => k.time).ToArray();
            int count = times.Length, cycle = Mathf.Max(1, count - 1);   // the last key of a loop repeats the first

            // The body's average turn over the cycle, and each moment's turn away from it.
            var turns = new Quaternion[count];
            var sum = Vector4.zero;
            for (int i = 0; i < count; i++)
            {
                var q = new Quaternion(curves["RootQ.x"].Evaluate(times[i]), curves["RootQ.y"].Evaluate(times[i]), curves["RootQ.z"].Evaluate(times[i]), curves["RootQ.w"].Evaluate(times[i]));
                if (i > 0 && Quaternion.Dot(turns[0], q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                turns[i] = q;
                if (i < cycle) sum += new Vector4(q.x, q.y, q.z, q.w);
            }
            sum.Normalize();
            var mean = new Quaternion(sum.x, sum.y, sum.z, sum.w);
            var calmed = new AnimationCurve[4];
            for (int c = 0; c < 4; c++) calmed[c] = new AnimationCurve();
            Quaternion previous = Quaternion.identity;
            for (int i = 0; i < count; i++)
            {
                // Humanoid body space: x right, y up, z ahead. Roll is about z, the turn about y; the forward pitch stays.
                Vector3 away = (Quaternion.Inverse(mean) * turns[i]).eulerAngles;
                float pitch = Mathf.DeltaAngle(0f, away.x), yaw = Mathf.DeltaAngle(0f, away.y), roll = Mathf.DeltaAngle(0f, away.z);
                var q = mean * Quaternion.Euler(pitch, yaw * calming.turn, roll * calming.roll);
                if (i > 0 && Quaternion.Dot(previous, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                previous = q;
                Key(calmed[0], times[i], q.x); Key(calmed[1], times[i], q.y); Key(calmed[2], times[i], q.z); Key(calmed[3], times[i], q.w);
            }
            curves["RootQ.x"] = calmed[0]; curves["RootQ.y"] = calmed[1]; curves["RootQ.z"] = calmed[2]; curves["RootQ.w"] = calmed[3];

            void Scale(string property, float share, float add = 0f)
            {
                if (!curves.TryGetValue(property, out var curve)) throw new InvalidDataException($"Motion forge: {source.name} has no {property} curve to calm.");
                float average = 0f;
                for (int i = 0; i < cycle; i++) average += curve.Evaluate(times[i]);
                average /= cycle;
                var result = new AnimationCurve();
                for (int i = 0; i < count; i++) Key(result, times[i], average + (curve.Evaluate(times[i]) - average) * share + add);
                curves[property] = result;
            }
            Scale("RootT.x", calming.sway);
            foreach (string part in new[] { "Spine", "Chest", "UpperChest" })
            {
                Scale(part + " Left-Right", calming.bend);
                Scale(part + " Twist Left-Right", calming.twist);
                Scale(part + " Front-Back", 1f, calming.lean);
            }
            foreach (string side in new[] { "Left", "Right" })
            {
                Scale(side + " Upper Leg In-Out", 1f, calming.stance);
                Scale(side + " Arm Down-Up", 1f, calming.arms);
                Scale(side + " Forearm Stretch", 1f, calming.elbows);
                Scale(side + " Hand Down-Up", 1f, calming.wrists);
                Scale(side + " Upper Leg Front-Back", 1f + calming.stride);
                Scale(side + " Lower Leg Stretch", 1f + calming.stride * .5f);
                Scale(side + " Foot Up-Down", 1f + calming.stride * .5f);
                Scale(side + " Arm Front-Back", 1f + calming.stride);
            }
            Scale("Neck Nod Down-Up", 1f, calming.head);
            Scale("Head Nod Down-Up", 1f, calming.head);

            var clip = new AnimationClip { name = name, frameRate = source.frameRate };
            foreach (var binding in bindings) Write(clip, binding.propertyName, curves[binding.propertyName]);
            AnimationUtility.SetAnimationClipSettings(clip, AnimationUtility.GetAnimationClipSettings(source));
            return clip;
        }

        /// <summary>
        /// REPAIR 25 Nov 2026. The mannequin the clip speeds were measured on (<see cref="Source"/> with <see cref="AvatarPath"/>),
        /// at the origin facing +Z, posed by a humanoid clip at a moment: where its ankles and toes are, in metres.
        /// </summary>
        private sealed class Mannequin : IDisposable
        {
            private readonly GameObject actor;
            private readonly Transform[] points;
            public readonly float scale;

            public Mannequin()
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
                var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
                if (!model || !avatar) throw new FileNotFoundException("Motion forge: the library or the mannequin avatar is missing; run MotionForge.Run.");
                actor = Object.Instantiate(model);
                actor.hideFlags = HideFlags.HideAndDontSave;
                actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var animator = actor.GetComponent<Animator>() ? actor.GetComponent<Animator>() : actor.AddComponent<Animator>();
                animator.avatar = avatar;
                animator.Rebind();
                points = new[] { HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightFoot, HumanBodyBones.RightToes }.Select(animator.GetBoneTransform).ToArray();
                if (points.Any(p => !p)) throw new InvalidDataException("Motion forge: the mannequin has no ankle or toe bones.");
                scale = animator.humanScale;
            }

            /// <summary>Left ankle, left toes, right ankle, right toes.</summary>
            public Vector3[] Pose(AnimationClip clip, float time)
            {
                clip.SampleAnimation(actor, time);
                return points.Select(p => p.position).ToArray();
            }

            public void Dispose() => Object.DestroyImmediate(actor);
        }

        private const int Moments = 120;     // poses a cycle for Plant and Cover

        /// <summary>
        /// How high each foot's sole is in every pose of a clip, from its ankle and its toes against the lowest each of them
        /// gets in <paramref name="reference"/>'s poses (a sole is at 0 where that walk stands flat on it).
        /// </summary>
        private static (float left, float right)[] Soles(Vector3[][] poses, Vector3[][] reference)
        {
            var low = new float[4];
            for (int k = 0; k < 4; k++) low[k] = reference.Min(p => p[k].y);
            return poses.Select(p => (Mathf.Min(p[0].y - low[0], p[1].y - low[1]), Mathf.Min(p[2].y - low[2], p[3].y - low[3]))).ToArray();
        }

        private static Vector3[][] Poses(Mannequin mannequin, AnimationClip clip, int moments = Moments) =>
            Enumerable.Range(0, moments).Select(i => mannequin.Pose(clip, clip.length * i / moments)).ToArray();

        /// <summary>
        /// REPAIR 25 Nov 2026. Sets <paramref name="made"/> (a walk made from <paramref name="from"/> with wider steps) down so that
        /// in every pose its lowest sole is as high as the lowest sole of <paramref name="from"/>: a longer leg swing at the same
        /// hip height would otherwise lift the feet off the floor at each heel strike and push them into it in between.
        /// </summary>
        internal static void Plant(AnimationClip made, AnimationClip from)
        {
            var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y");
            var height = AnimationUtility.GetEditorCurve(made, binding);
            if (height == null) throw new InvalidDataException($"Motion forge: {made.name} has no RootT.y curve to set down.");
            using var mannequin = new Mannequin();
            var reference = Poses(mannequin, from);
            var theirs = Soles(reference, reference);
            var planted = new AnimationCurve();
            foreach (var key in height.keys)
            {
                var ours = Soles(new[] { mannequin.Pose(made, key.time) }, reference)[0];
                var then = Soles(new[] { mannequin.Pose(from, key.time) }, reference)[0];
                float gap = Mathf.Min(ours.left, ours.right) - Mathf.Min(then.left, then.right);
                planted.AddKey(new Keyframe(key.time, key.value - gap / Mathf.Max(.1f, mannequin.scale)));
            }
            Write(made, "RootT.y", planted);
        }

        /// <summary>
        /// REPAIR 25 Nov 2026. The ground a walk's feet really cover at unit playback, in metres a second on the mannequin: how
        /// fast a foot that stands flat (ankle and toes both within 1.5 cm of the floor) travels backward under the body. A
        /// figure that moves at this pace times its playback keeps its standing foot still on the floor (VisitorGait.walkCover).
        /// </summary>
        internal static float Cover(AnimationClip clip)
        {
            using var mannequin = new Mannequin();
            var poses = Poses(mannequin, clip);
            var low = new float[4];
            for (int k = 0; k < 4; k++) low[k] = poses.Min(p => p[k].y);
            bool Flat(Vector3[] p, int foot) => p[foot * 2].y - low[foot * 2] < .015f && p[foot * 2 + 1].y - low[foot * 2 + 1] < .015f;
            float back = 0f, time = 0f, moment = clip.length / poses.Length;
            for (int i = 0; i < poses.Length; i++)
            {
                var now = poses[i]; var next = poses[(i + 1) % poses.Length];
                for (int foot = 0; foot < 2; foot++)
                {
                    if (!Flat(now, foot) || !Flat(next, foot)) continue;
                    back += now[foot * 2].z - next[foot * 2].z;
                    time += moment;
                }
            }
            return time > 0f ? back / time : 0f;
        }

        /// <summary>
        /// REPAIR 25 Nov 2026. Numbers for choosing the grandson's stride: for the baked walk, the calm walk as shipped and calm
        /// walks with wider steps, the ground the feet cover at unit playback (Cover), the step that gives at the motor's walking
        /// pace and how many steps a minute, the hips' Front-Back range, and how far the lowest sole strays from the floor.
        ///   bash Tools/unity_batch.sh stride-study AntepMuseum.Editor.MotionForge.StrideStudy
        /// </summary>
        public static void StrideStudy()
        {
            var walk = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Clips}/Walk.anim");
            var formal = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Clips}/WalkFormal.anim");
            var lines = new List<string>();
            var trials = new List<(string name, AnimationClip clip)> { ("walk as baked", walk) };
            var shipped = GrandsonWalk;
            foreach (float widen in new[] { 0f, .15f, .25f, .35f, .45f })
            {
                var trial = shipped; trial.stride = widen;
                var made = Calm(walk, trial, $"stride {widen:F2}", formal);
                if (widen > 0f) Plant(made, walk);
                trials.Add(($"calm, stride +{widen:F2}", made));
            }
            using (var mannequin = new Mannequin())
            {
                var reference = Poses(mannequin, walk);
                foreach (var (name, clip) in trials)
                {
                    float cover = Cover(clip);
                    var poses = Poses(mannequin, clip);
                    var soles = Soles(poses, reference);
                    float lowest = soles.Min(p => Mathf.Min(p.left, p.right)), highest = soles.Max(p => Mathf.Min(p.left, p.right));
                    var hip = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "Left Upper Leg Front-Back"));
                    float hipRange = hip.keys.Max(k => k.value) - hip.keys.Min(k => k.value);
                    float playback = VisitorMotor.WalkSpeed / Mathf.Max(.01f, cover);
                    lines.Add($"{name}: feet cover {cover:F3} m/s at unit playback; at {VisitorMotor.WalkSpeed:F2} m/s that is playback {playback:F2}x, " +
                              $"{120f * playback / clip.length:F0} steps a minute, a step of {VisitorMotor.WalkSpeed * clip.length / playback * .5f:F2} m; " +
                              $"hip Front-Back muscle range {hipRange:F2}; lowest sole from {lowest * 100f:+0.0;-0.0} to {highest * 100f:+0.0;-0.0} cm");
                }
            }
            foreach (var (_, clip) in trials) if (clip != walk) Object.DestroyImmediate(clip);
            string text = "STRIDE STUDY\n" + string.Join("\n", lines);
            File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "Logs", "stride-study.txt"), text);
            Debug.Log(text);
        }

        /// <summary>Muscles above the pelvis: the spine, the head and the arms with their fingers.</summary>
        private static bool Upper(string property) =>
            new[] { "Spine", "Chest", "Neck", "Head", "Jaw", "Eye", "Shoulder", "Arm", "Hand" }.Any(part => property.Contains(part, StringComparison.Ordinal));

        private static void Key(AnimationCurve curve, float time, float value) => curve.AddKey(new Keyframe(time, value));

        private static void Write(AnimationClip clip, string property, AnimationCurve curve)
        {
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), property), curve);
        }

        /// <summary>Finger muscles are stored as "LeftHand.Index.1 Stretched" inside clips.</summary>
        private static string MuscleProperty(string muscle)
        {
            foreach (string side in new[] { "Left", "Right" })
            foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            {
                string prefix = side + " " + finger + " ";
                if (muscle.StartsWith(prefix, StringComparison.Ordinal))
                    return side + "Hand." + finger + "." + muscle.Substring(prefix.Length);
            }
            return muscle;
        }

        private static Avatar BuildAvatar(GameObject actor, Dictionary<string, Transform> bones)
        {
            var human = new List<HumanBone>();
            void Map(string humanName, string bone)
            {
                if (!bones.ContainsKey(bone)) throw new InvalidDataException("Library skeleton has no bone " + bone);
                human.Add(new HumanBone { humanName = humanName, boneName = bone, limit = new HumanLimit { useDefaultValues = true } });
            }
            foreach (var pair in Body) Map(pair.human, pair.bone);
            foreach (var side in new[] { ("Left", "l"), ("Right", "r") })
            foreach (var finger in new[] { ("Thumb", "thumb"), ("Index", "index"), ("Middle", "middle"), ("Ring", "ring"), ("Little", "pinky") })
            {
                Map($"{side.Item1} {finger.Item1} Proximal", $"{finger.Item2}_01_{side.Item2}");
                Map($"{side.Item1} {finger.Item1} Intermediate", $"{finger.Item2}_02_{side.Item2}");
                Map($"{side.Item1} {finger.Item1} Distal", $"{finger.Item2}_03_{side.Item2}");
            }
            var skeleton = actor.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).Select(g => g.First())
                .Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();
            var description = new HumanDescription
            {
                human = human.ToArray(), skeleton = skeleton,
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                armStretch = .05f, legStretch = .05f, feetSpacing = 0, hasTranslationDoF = false
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(actor, description);
            if (!avatar || !avatar.isValid || !avatar.isHuman)
                throw new InvalidDataException("The library skeleton did not produce a valid humanoid avatar.");
            return avatar;
        }

        /// <summary>Humanoid retargeting measures every muscle from a T-pose.</summary>
        private static void EnforceTPose(Dictionary<string, Transform> bones)
        {
            Vector3 left = (bones["upperarm_l"].position - bones["upperarm_r"].position).normalized;
            void Aim(string bone, string child, Vector3 direction)
            {
                var b = bones[bone]; var c = bones[child];
                Vector3 current = (c.position - b.position).normalized;
                b.rotation = Quaternion.FromToRotation(current, direction) * b.rotation;
            }
            Aim("upperarm_l", "lowerarm_l", left); Aim("lowerarm_l", "hand_l", left); Aim("hand_l", "middle_01_l", left);
            Aim("upperarm_r", "lowerarm_r", -left); Aim("lowerarm_r", "hand_r", -left); Aim("hand_r", "middle_01_r", -left);
            Aim("thigh_l", "calf_l", Vector3.down); Aim("calf_l", "foot_l", Vector3.down);
            Aim("thigh_r", "calf_r", Vector3.down); Aim("calf_r", "foot_r", Vector3.down);
        }
    }
}
