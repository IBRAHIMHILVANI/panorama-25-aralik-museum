using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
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
    /// Offscreen luminance verification probe for 1920 memory transitions and the Panorama Dome under
    /// mobile High-tier lamp budgets. Captures outside Play Mode what the
    /// player sees where these two things happen, with the game's own camera rig, atmosphere and lamp rig under the iPhone's
    /// lamp budget, and MEASURES each picture, so a change to the light is judged by numbers as well as by eye:
    ///
    /// memory each 1920 moment from where the player stands when it starts (the shoulder camera behind the visitor),
    /// today (Memory 0) and in 1920 (Memory 1) with the lantern at the moment's own hearth; moment 3 also from
    /// the ring camera of the three looks; moment 4 from its scripted shot with its set shown
    /// panorama the panorama hall today: the stair coming up, the four neighbourhood places of the ring looking out at the
    /// painting, along the walkway and in across the platform, and the ring camera all the way round
    ///
    /// Per picture (Logs/look/light/&lt;tag&gt;/Measures.txt): the luma of the sRGB picture (Rec. 709 weights) as mean,
    /// median and 10th percentile, the share of pixels near black (luma under 0.06) and dark (under 0.12), the share burnt
    /// out (over 0.96), and the same for three parts of the frame found by a second, flat-coloured render: the painted
    /// panorama canvas, people (every skinned figure) and everything else.
    ///
    /// bash Tools/unity_batch.sh light-probe AntepMuseum.Editor.HallLightProbe.Run [-lightTag before] [-lightOnly memory,panorama] [-lightLamps 26]
    /// </summary>
    internal static class HallLightProbe
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private const int Width = 1280, Height = 720;
        private const float Step = 1f / 30f;
        private static string folder;
        private static StringBuilder notes;

        // The halls the game keeps open around the one the visitor is in (as MoveProbe.Course): the neighbours' lamps light the doorways.
        private static readonly int[] Course = { 0, 1, 2, 8, 2, 3, 4, 5, 6, 7 };

        private sealed class Stage
        {
            public GameObject owner;
            public Animator figure;
            public VisitorCamera rig;
            public Camera camera;
            public MuseumGame game;
            public MuseumRoute route;
            public int room;
        }

        public static void Run()
        {
            ShaderUtil.allowAsyncCompilation = false;
            string only = Arg("-lightOnly") ?? "memory,panorama";
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "light", Arg("-lightTag") ?? "light");
            Directory.CreateDirectory(folder);
            // Reference mobile hardware (iPhone) is the High tier of MuseumQuality: 26 lamps lit at once, four of them with shadows.
            MuseumLighting.LampBudget = int.TryParse(Arg("-lightLamps"), out int lamps) ? lamps : 26;
            MuseumLighting.ShadowBudget = 4;
            notes = new StringBuilder();
            notes.AppendLine($"HALL LIGHT PROBE, lamp budget {MuseumLighting.LampBudget}, shadow budget {MuseumLighting.ShadowBudget}, {Width}x{Height}");
            notes.AppendLine("columns: luma mean / median / p10, near-black share (<0.06), dark share (<0.12), burnt share (>0.96); then canvas, people, rest (mean luma, share of frame, near-black share)");
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            try
            {
                if (only.Contains("memory")) Memory(route);
                if (only.Contains("panorama")) Panorama(route);
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "Measures.txt"), notes.ToString());
                Debug.Log(notes.ToString());
            }
        }

        // ------------------------------------------------------------------ the four moments

        private static void Memory(MuseumRoute route)
        {
            // Moments 1 to 3: where the key is used (the step's own sample), toward the lantern, along the walk and back.
            var moments = new (int moment, StepId step, int[] extra)[]
            {
                (1, StepId.Moment1, new[] { Quest.StoneFoot, Quest.StoneRoom }),
                (2, StepId.Moment2, new[] { Quest.Steps[(int)StepId.YusufAsk].Sample, Quest.Steps[(int)StepId.HasanCart].Sample }),
                (3, StepId.Moment3, new int[0]),
            };
            foreach (var (moment, step, extra) in moments)
            {
                var stage = Open(Quest.Steps[(int)step].Hall, route);
                var past = Object.FindObjectsByType<MuseumPast>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(p => p.moment == moment);
                if (!past || !past.hearth) { notes.AppendLine($"moment {moment}: no MuseumPast with a hearth"); continue; }
                Vector3 hearth = past.hearth.position;
                int at = Quest.Steps[(int)step].Sample;
                notes.AppendLine($"\n== moment {moment} in hall {stage.room}: key used at #{at}, lantern at {hearth}");
                Pair(stage, $"m{moment}_key_lantern", at, Heading(route.samples[at].Eye, hearth), hearth);
                Pair(stage, $"m{moment}_key_ahead", at, Ahead(route, at), hearth);
                Pair(stage, $"m{moment}_key_back", at, Ahead(route, at) + 180f, hearth);
                foreach (int sample in extra)
                {
                    Pair(stage, $"m{moment}_at{sample}_ahead", sample, Ahead(route, sample), hearth);
                    Pair(stage, $"m{moment}_at{sample}_lantern", sample, Heading(route.samples[sample].Eye, hearth), hearth);
                }
                if (moment == 3)
                {
                    // The three looks are taken from the ring camera while the hall stands in 1920.
                    Ring(stage);
                    foreach (float look in new[] { 0f, 90f, 180f, 270f })
                        RingPair(stage, $"m3_ring{look:000}", look, hearth);
                }
            }
            // Moment 4: the set in the stone room from its own shot.
            {
                var stage = Open(Quest.Steps[(int)StepId.Seal].Hall, route);
                var past = Object.FindObjectsByType<MuseumPast>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(p => p.moment == 4);
                if (past && past.shot)
                {
                    notes.AppendLine($"\n== moment 4 in hall {stage.room}: the scripted shot");
                    past.Set(true);
                    var halil = past.set ? past.set.GetComponentInChildren<Animator>(true) : null;
                    if (halil) Pose(halil, "Interact", .5f);
                    Hide(stage.owner, true);
                    stage.camera.fieldOfView = 36f;      // MuseumMoments.MomentsSealLens
                    stage.camera.transform.SetPositionAndRotation(past.shot.position, past.shot.rotation);
                    Shoot(stage, "m4_shot_today");
                    MuseumAtmosphere.Remember(1f, past.hearth ? past.hearth.position : past.transform.position);
                    Shoot(stage, "m4_shot_1920");
                    MuseumAtmosphere.Remember(0f, past.transform.position);
                    past.Set(false);
                }
            }
        }

        // ------------------------------------------------------------------ the panorama hall today

        private static void Panorama(MuseumRoute route)
        {
            var stage = Open(7, route);
            notes.AppendLine("\n== panorama hall today");
            var canvases = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(Canvas).ToArray();
            notes.AppendLine($"canvas panels: {canvases.Length}; " + string.Join(", ", canvases.Select(c => c.sharedMaterial).Where(m => m).Distinct()
                .Select(m => $"{m.name} ({m.shader.name}, emission {(m.HasProperty("_EmissionColor") && m.IsKeywordEnabled("_EMISSION") ? m.GetColor("_EmissionColor").ToString("F2") : "off")})")));
            var rig = Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(l => l.Hall == 7);
            if (rig)
            {
                var lamps = (Light[])typeof(MuseumLighting).GetField("lamps", Any).GetValue(rig);
                notes.AppendLine($"hall 7 rig: {lamps.Length} lamps: " + string.Join("; ", lamps.Where(l => l).GroupBy(l => l.name.Split(' ')[0])
                    .Select(g => $"{g.Count()}x {g.Key} ({g.First().type}, {g.First().intensity:F1}, range {g.First().range:F0})")));
            }
            // Up the stair: the climb runs from about #7790 (hall floor) to #7916 (the ring's level).
            foreach (int sample in new[] { 7800, 7830, 7860, 7890, 7916 })
                Single(stage, $"p_stair{sample}", sample, Ahead(route, sample));
            Single(stage, "p_stair7916_back", 7916, Ahead(route, 7916) + 180f);
            var views = (int[])typeof(MuseumGame).GetField("PanoramaViews", Any).GetValue(null);
            Ring(stage);
            var centre = (Vector3)typeof(MuseumGame).GetField("ringCentre", Any).GetValue(stage.game);
            foreach (int sample in views)
            {
                Vector3 eye = route.samples[sample].Eye;
                float outward = Heading(centre, eye);
                Single(stage, $"p_ring{sample}_out", sample, outward);
                Single(stage, $"p_ring{sample}_along", sample, outward + 90f);
                Single(stage, $"p_ring{sample}_in", sample, outward + 180f);
            }
            for (float look = 0f; look < 360f; look += 45f) RingShot(stage, $"p_camera{look:000}", look);
        }

        // ------------------------------------------------------------------ staging

        private static Stage Open(int room, MuseumRoute route)
        {
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            int pos = Array.LastIndexOf(Course, room);
            var halls = new List<int>();
            for (int i = pos - 1; i <= pos + 1; i++) if (i >= 0 && i < Course.Length) halls.Add(Course[i]);
            foreach (int hall in halls.Distinct()) EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{hall:00}.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            Physics.SyncTransforms();
            var owner = main.GetRootGameObjects().First(o => o.name == "Museum visitor");
            var rig = main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<VisitorCamera>(true)).First();
            var camera = rig.GetComponent<Camera>();
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            rig.SetThirdPerson(true);
            rig.ForceEyeView(false);
            rig.SetOpenAir(room <= 1);
            rig.SetAisleFraming(room == 8);
            MuseumAtmosphere.Remember(0f, Vector3.zero);
            MuseumAtmosphere.Apply(room, RenderSettings.sun, camera);
            // Today's visitors leave in 1920 (MuseumStroller) and stand in their bind pose outside play: none are drawn here.
            foreach (var stroller in Object.FindObjectsByType<MuseumStroller>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Hide(stroller.gameObject, true);
            // The people of the halls stand as they do in the game.
            int stance = 0;
            foreach (var guide in Object.FindObjectsByType<VisitorWalk>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var animator = guide.GetComponent<Animator>();
                if (animator && !guide.transform.IsChildOf(owner.transform)) Pose(animator, "Idle", .13f + .21f * (stance++ % 4));
            }
            var figure = owner.GetComponentsInChildren<Animator>(true).First(a => a.GetComponent<VisitorWalk>());
            figure.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var game = Object.FindFirstObjectByType<MuseumGame>(FindObjectsInactive.Include);
            typeof(MuseumGame).GetField("route", Any).SetValue(game, route);
            return new Stage { owner = owner, figure = figure, rig = rig, camera = camera, game = game, route = route, room = room };
        }

        /// <summary>The visitor standing at a route sample, turned to <paramref name="heading"/>, seen by the shoulder camera.</summary>
        private static void Stand(Stage stage, int sample, float heading)
        {
            Vector3 eye = stage.route.samples[sample].Eye;
            Vector3 feet = eye - Vector3.up * stage.route.eyeHeight;
            if (Physics.Raycast(eye, Vector3.down, out var floor, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) feet = floor.point;
            stage.owner.transform.SetPositionAndRotation(feet, Quaternion.Euler(0f, heading, 0f));
            Physics.SyncTransforms();
            Hide(stage.owner, false);
            stage.figure.Rebind();
            stage.figure.SetFloat(VisitorMotion.Speed, 0f);
            for (int i = 0; i < 20; i++) stage.figure.Update(Step);
            stage.rig.SetGait(0f, 0f, false);
            stage.rig.Aim(heading, 8f, Step, true);
            for (int i = 0; i < 10; i++) stage.rig.Aim(heading, 8f, Step);
        }

        private static void Single(Stage stage, string name, int sample, float heading)
        {
            Stand(stage, sample, heading);
            Shoot(stage, name);
        }

        /// <summary>The same view today and in 1920, with the lantern where the game puts it.</summary>
        private static void Pair(Stage stage, string name, int sample, float heading, Vector3 hearth)
        {
            Stand(stage, sample, heading);
            Shoot(stage, name + "_today");
            MuseumAtmosphere.Remember(1f, hearth);
            Shoot(stage, name + "_1920");
            MuseumAtmosphere.Remember(0f, hearth);
        }

        private static void Ring(Stage stage) => typeof(MuseumGame).GetMethod("SurveyPanorama", Any).Invoke(stage.game, null);

        /// <summary>The ring camera (MuseumGame.RingPose) at a look value; the figure is not drawn from it.</summary>
        private static void RingShot(Stage stage, string name, float look)
        {
            object[] pose = { look, Vector3.zero, 0f, 0f };
            typeof(MuseumGame).GetMethod("RingPose", Any).Invoke(stage.game, pose);
            Hide(stage.owner, true);
            stage.camera.fieldOfView = (float)typeof(MuseumGame).GetField("PanoramaFov", Any).GetValue(null);
            stage.camera.transform.SetPositionAndRotation((Vector3)pose[1], Quaternion.Euler((float)pose[3], (float)pose[2], 0f));
            Shoot(stage, name);
        }

        private static void RingPair(Stage stage, string name, float look, Vector3 hearth)
        {
            RingShot(stage, name + "_today", look);
            MuseumAtmosphere.Remember(1f, hearth);
            RingShot(stage, name + "_1920", look);
            MuseumAtmosphere.Remember(0f, hearth);
        }

        private static float Ahead(MuseumRoute route, int sample)
        {
            Vector3 from = route.samples[Mathf.Max(0, sample - 6)].Eye, to = route.samples[Mathf.Min(route.samples.Length - 1, sample + 18)].Eye;
            return Heading(from, to);
        }

        private static float Heading(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from; d.y = 0f;
            return d.sqrMagnitude < 1e-4f ? 0f : Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        private static void Hide(GameObject root, bool hidden)
        {
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = hidden;
        }

        private static void Pose(Animator animator, string clipName, float moment)
        {
            if (!animator || !animator.runtimeAnimatorController) return;
            var clip = animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c && c.name.Equals(clipName, StringComparison.OrdinalIgnoreCase))
                       ?? animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c && c.name.IndexOf(clipName, StringComparison.OrdinalIgnoreCase) >= 0);
            if (clip) clip.SampleAnimation(animator.gameObject, clip.length * moment);
        }

        private static bool Canvas(Renderer r) => r.name.StartsWith("Panorama_", StringComparison.Ordinal) && r.name.Contains("_Canvas_");

        // ------------------------------------------------------------------ pictures and numbers

        private static void Shoot(Stage stage, string name)
        {
            var camera = stage.camera;
            foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                hall.Focus(camera.transform.position);
            foreach (var skin in Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                skin.forceMatrixRecalculationPerRender = true;
            var picture = Render(camera, true);
            File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), picture.EncodeToJPG(90));
            var parts = Parts(camera);
            notes.AppendLine($"{name,-34} {Measure(picture.GetPixels32(), parts)}");
            Object.DestroyImmediate(picture);
        }

        private static Texture2D Render(Camera camera, bool post)
        {
            var extra = camera.GetUniversalAdditionalCameraData();
            bool before = extra.renderPostProcessing;
            extra.renderPostProcessing = post;
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var active = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();
            RenderTexture.active = active;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            extra.renderPostProcessing = before;
            return image;
        }

        private static Material Flat(Color colour)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.DontSave };
            m.SetColor("_BaseColor", colour);
            return m;
        }

        /// <summary>
        /// Which part of the frame each pixel shows: 1 the painted canvas, 2 a person, 0 anything else. A second render with
        /// every opaque surface flat black, canvases red and people green; glass, dust and other see-through surfaces are left out.
        /// </summary>
        private static byte[] Parts(Camera camera)
        {
            var black = Flat(Color.black); var red = Flat(Color.red); var green = Flat(Color.green);
            var kept = new List<(Renderer r, Material[] m, bool off)>();
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var materials = r.sharedMaterials;
                kept.Add((r, materials, r.forceRenderingOff));
                bool clear = r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer || materials.Any(m => m && m.renderQueue >= 2900);
                if (clear) { r.forceRenderingOff = true; continue; }
                var flat = Canvas(r) ? red : r is SkinnedMeshRenderer ? green : black;
                r.sharedMaterials = Enumerable.Repeat(flat, materials.Length).ToArray();
            }
            bool fog = RenderSettings.fog;
            RenderSettings.fog = false;
            var flags = camera.clearFlags; var back = camera.backgroundColor;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
            var image = Render(camera, false);
            camera.clearFlags = flags; camera.backgroundColor = back;
            RenderSettings.fog = fog;
            foreach (var (r, m, off) in kept) { r.sharedMaterials = m; r.forceRenderingOff = off; }
            var pixels = image.GetPixels32();
            var parts = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) parts[i] = (byte)(pixels[i].r > 128 && pixels[i].g < 80 ? 1 : pixels[i].g > 128 && pixels[i].r < 80 ? 2 : 0);
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(black); Object.DestroyImmediate(red); Object.DestroyImmediate(green);
            return parts;
        }

        private static string Measure(Color32[] pixels, byte[] parts)
        {
            var luma = new float[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) luma[i] = (.2126f * pixels[i].r + .7152f * pixels[i].g + .0722f * pixels[i].b) / 255f;
            var all = (float[])luma.Clone();
            Array.Sort(all);
            float mean = all.Average(), median = all[all.Length / 2], p10 = all[all.Length / 10];
            float black = all.Count(v => v < .06f) / (float)all.Length, dark = all.Count(v => v < .12f) / (float)all.Length, burnt = all.Count(v => v > .96f) / (float)all.Length;
            string Part(byte which, string label)
            {
                var these = luma.Where((v, i) => parts[i] == which).ToArray();
                if (these.Length == 0) return $"{label} -";
                return $"{label} {these.Average():F3} ({these.Length / (float)luma.Length * 100f:F0}%, black {these.Count(v => v < .06f) / (float)these.Length * 100f:F0}%, burnt {these.Count(v => v > .96f) / (float)these.Length * 100f:F0}%)";
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:F3} / {1:F3} / {2:F3}  black {3:P0} dark {4:P0} burnt {5:P1} | {6} | {7} | {8}",
                mean, median, p10, black, dark, burnt, Part(1, "canvas"), Part(2, "people"), Part(0, "rest"));
        }

        private static string Arg(string name)
        {
            var all = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(all, name);
            return i >= 0 && i + 1 < all.Length ? all[i + 1] : null;
        }
    }
}
