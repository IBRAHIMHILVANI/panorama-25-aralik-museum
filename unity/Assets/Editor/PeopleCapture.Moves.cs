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
        // ------------------------------------------------------------------ starts, stops and turns 

        /// <summary>
        /// Automated locomotion smoothness probe covering starts, stops, turns, and running decelerations.
        /// Steps the player rig on open hall floor via VisitorMotor and the real
        /// CharacterController) and animated by its own VisitorWalk and controller, stepped at 60 Hz through a start and a stop,
        /// a quarter turn, a turn back and a run that stops. For each part: how far a foot that stands flat slides on the floor
        /// (cm/s, on average and at worst over a tenth of a second), how often neither foot is near the floor while walking, and
        /// a strip of side views (moves_&lt;part&gt;_NN.jpg). -peopleEvening plays the evening's first calm walk instead.
        /// bash Tools/unity_batch.sh walk-moves AntepMuseum.Editor.PeopleCapture.WalkMoves [-peopleTag walk-moves] [-peopleEvening]
        /// </summary>
        public static void WalkMoves()
        {
            ShaderUtil.allowAsyncCompilation = false;
            const int hallId = 1;   // the courtyard: open on every side, so a turn meets nothing
            const float step = 1f / 60f;
            fillPower = .45f;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "people", Arg("-peopleTag") ?? "walk-moves");
            Directory.CreateDirectory(folder);
            written = 0;
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{hallId:00}.unity", OpenSceneMode.Additive);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum00.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var owner = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            var figure = owner ? owner.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.GetComponent<VisitorWalk>()) : null;
            if (!figure) throw new InvalidDataException("Walk moves: Memory.unity has no 'Museum visitor' with an animated figure.");
            var body = owner.GetComponent<CharacterController>();
            body.enabled = true;
            var motor = new VisitorMotor(body);
            var walk = figure.GetComponent<VisitorWalk>();
            bool evening = Array.IndexOf(Environment.GetCommandLineArgs(), "-peopleEvening") >= 0;
            if (evening)
            {
                var baked = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/Walk.anim");
                var made = MotionForge.Calm(baked, Evening, "WalkCalm", AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/WalkFormal.anim"));
                var original = figure.runtimeAnimatorController;
                var kept = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                if (original is AnimatorOverrideController given) given.GetOverrides(kept);
                var trial = new AnimatorOverrideController(original is AnimatorOverrideController over ? over.runtimeAnimatorController : original);
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                trial.GetOverrides(pairs);
                for (int i = 0; i < pairs.Count; i++)
                {
                    var key = pairs[i].Key;
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, key && key.name == "Walk" ? made : kept.FirstOrDefault(p => p.Key == key).Value);
                }
                trial.ApplyOverrides(pairs);
                figure.runtimeAnimatorController = trial;
                var settings = new SerializedObject(walk);
                settings.FindProperty("gait.walkCover").floatValue = 0f;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            // Outside play VisitorWalk has not woken: its Awake finds the animator it drives.
            typeof(VisitorWalk).GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(walk, null);
            var rig = new GameObject("People capture", typeof(Camera));
            camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .05f; camera.farClipPlane = 460f;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(hallId, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            fill = new GameObject("Review fill", typeof(Light)).GetComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(1f, .97f, .92f);
            fill.shadows = LightShadows.None;
            fill.enabled = false;
            var firstSample = route.samples.FirstOrDefault(sample => sample.room == hallId);
            var (spot, line, room) = OpenFloor(route, hallId, firstSample != null ? firstSample.Eye : owner.transform.position);
            var ground = new VisitorGrounding();
            Transform BoneOf(HumanBodyBones bone) => figure.GetBoneTransform(bone);
            var points = new[] { BoneOf(HumanBodyBones.LeftFoot), BoneOf(HumanBodyBones.LeftToes) ?? BoneOf(HumanBodyBones.LeftFoot), BoneOf(HumanBodyBones.RightFoot), BoneOf(HumanBodyBones.RightToes) ?? BoneOf(HumanBodyBones.RightFoot) };
            float facing = Mathf.Atan2(line.x, line.z) * Mathf.Rad2Deg;
            var notes = new StringBuilder();
            var trace = new StringBuilder("action,t,speed,ankleL,toeL,ankleR,toeR,ankleLx,ankleLz,ankleRx,ankleRz,phase,rootY,floorY,toeLY,toeRY\n");
            notes.AppendLine($"walk moves in hall {hallId} on open floor {spot} ({room:F1} m clear along {line}); {(evening ? "the evening's first calm walk, played by the root's travel" : "the walk as generated")}; " +
                             "a foot is flat while its ankle and toes are both within 1.5 cm of the lowest they get in the part");

            // (name, seconds, the stick in view space and the run request at a moment, which moments to photograph)
            var parts = new (string name, float seconds, Func<float, (Vector2 stick, bool run)> drive, float from, float to)[]
            {
                ("start-stop", 3.6f, t => (t >= .3f && t < 2.3f ? Vector2.up : Vector2.zero, false), .2f, 3.0f),
                ("quarter-turn", 3.2f, t => (t < 1.4f ? Vector2.up : Vector2.right, false), 1.1f, 2.4f),
                ("turn-back", 3.2f, t => (t < 1.4f ? Vector2.up : Vector2.down, false), 1.1f, 2.6f),
                // The long run reaches the seam with the outdoor scene. Exercise both
                // that edge and a full sprint stopping on the continuous paving.
                ("run-brake-flat", 2.9f, t => (t >= .2f && t < 1.29f ? Vector2.up : Vector2.zero, t < 1.29f), .89f, 2.09f),
                ("run-stop", 3.0f, t => (t >= .2f && t < 1.60f ? Vector2.up : Vector2.zero, t < 1.60f), 1.2f, 2.4f),
            };
            try
            {
                foreach (var (name, seconds, drive, from, to) in parts)
                {
                    // Start each part from rest at the open floor's spot, heading along its clear line.
                    Vector3 start = spot + Vector3.up * .045f;
                    motor.Teleport(start, facing);
                    figure.Rebind();
                    // Outside play an animator stands in its bind pose until a state is entered and stepped once.
                    figure.Play(Animator.StringToHash(VisitorMotion.Locomotion), 0, 0f);
                    figure.Update(0f);
                    walk.StopImmediately();
                    ground.Bind(figure);
                    ground.Reset();
                    Physics.SyncTransforms();
                    int frames = Mathf.CeilToInt(seconds / step);
                    var feet = new Vector3[frames, 4];
                    var speed = new float[frames];
                    int shots = 0;
                    for (int f = 0; f < frames; f++)
                    {
                        float t = f * step;
                        var (stick, run) = drive(t);
                        motor.Tick(stick, run, facing, false, step);
                        walk.FollowMovement(motor.Velocity, step);
                        figure.Update(step);
                        ground.Apply(figure.transform, 0f, 0f, true, Physics.DefaultRaycastLayers, step);
                        for (int k = 0; k < 4; k++) feet[f, k] = points[k].position;
                        speed[f] = motor.PlanarSpeed;
                        bool hitFloor=Physics.Raycast(owner.transform.position + Vector3.up*.29f,Vector3.down,out var under,.89f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                        trace.AppendLine(FormattableString.Invariant($"{name},{t:F4},{speed[f]:F3},{feet[f,0].y-owner.transform.position.y:F4},{feet[f,1].y-owner.transform.position.y:F4},{feet[f,2].y-owner.transform.position.y:F4},{feet[f,3].y-owner.transform.position.y:F4},{feet[f,0].x:F4},{feet[f,0].z:F4},{feet[f,2].x:F4},{feet[f,2].z:F4},{Mathf.Repeat(figure.GetCurrentAnimatorStateInfo(0).normalizedTime,1):F4},{owner.transform.position.y:F4},{(hitFloor?under.point.y:float.NaN):F4},{feet[f,1].y:F4},{feet[f,3].y:F4}"));
                        if (t >= from && t <= to && f % 6 == 0)
                        {
                            Refresh(figure);
                            Vector3 middle = owner.transform.position + Vector3.up * .9f;
                            Vector3 side = Quaternion.Euler(0f, facing - 90f, 0f) * Vector3.forward;
                            camera.fieldOfView = 34f;
                            Shoot($"moves_{name}_{shots++:00}", middle + side * 4.2f + Vector3.up * .15f, middle, true, 540, 720);
                        }
                    }
                    // Flat-foot slide, and moments with no foot near the floor while the body moves at a walk.
                    float slid = 0f, stood = 0f, worst = 0f, hover = 0f, moving = 0f;
                    var low = new float[4];
                    for (int k = 0; k < 4; k++) { low[k] = float.MaxValue; for (int f = 0; f < frames; f++) low[k] = Mathf.Min(low[k], feet[f, k].y); }
                    bool Flat(int f, int foot) => feet[f, foot * 2].y < low[foot * 2] + .015f && feet[f, foot * 2 + 1].y < low[foot * 2 + 1] + .015f;
                    const int window = 6;
                    for (int foot = 0; foot < 2; foot++)
                        for (int f = 0; f + window < frames; f++)
                        {
                            bool flat = true;
                            for (int w = 0; w <= window && flat; w++) flat = Flat(f + w, foot);
                            if (Flat(f, foot) && Flat(f + 1, foot))
                            {
                                slid += Flat3(feet[f + 1, foot * 2] - feet[f, foot * 2]).magnitude;
                                stood += step;
                            }
                            if (flat) worst = Mathf.Max(worst, Flat3(feet[f + window, foot * 2] - feet[f, foot * 2]).magnitude / (window * step));
                        }
                    for (int f = 0; f < frames; f++)
                    {
                        if (speed[f] < .3f || speed[f] > 2f) continue;
                        moving += step;
                        float near = Mathf.Min(Mathf.Min(feet[f, 0].y - low[0], feet[f, 1].y - low[1]), Mathf.Min(feet[f, 2].y - low[2], feet[f, 3].y - low[3]));
                        if (near > .03f) hover += step;
                    }
                    notes.AppendLine($"{name}: a flat foot slides {(stood > 0f ? slid / stood : 0f) * 100f:F0} cm/s on average over {stood:F1} s of standing, " +
                                     $"at worst {worst * 100f:F0} cm/s over 0.1 s; at a walk no foot within 3 cm of the floor for {(moving > 0f ? hover / moving : 0f) * 100f:F0}% of {moving:F1} s; {shots} pictures");
                }
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "poses.csv"), trace.ToString());
                File.WriteAllText(Path.Combine(folder, "Measures-moves.txt"), notes.ToString());
                Object.DestroyImmediate(rig);
                Object.DestroyImmediate(fill.gameObject);
            }
            Debug.Log($"WALK MOVES: {written} images in {folder}\n{notes}");
        }
    }
}
