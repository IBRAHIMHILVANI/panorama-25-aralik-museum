using System;
using System.Collections.Generic;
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
    /// Checks the two tours outside
    /// play, with the game's own numbers and interface:
    /// route every hall open, every rope gate told "open" as a tour tells it (MuseumGate.Set(true), MuseumGame.GatesApply),
    /// and the visitor's capsule swept from the free tour's start (MuseumGame.TourStart) to the panorama
    /// ride how long the guided ride takes at each speed of its bar (MuseumGame.GuidePace, GuideSpeeds), whole and in the station
    /// hud the guided ride's bar with the stick beside it, and the free tour's HUD (the stops button shows a map), on a phone
    /// (2556 x 1179), a 16:9 screen and a 4:3 tablet, with every pair of controls that meet
    /// start what the free tour opens on: the courtyard from the start sample
    ///
    /// bash Tools/unity_batch.sh tour-probe AntepMuseum.Editor.TourProbe.Run [-tourTag after]
    /// Logs/tour-probe.txt and Logs/look/tour/&lt;tag&gt;/*.jpg.
    /// </summary>
    internal static partial class TourProbe
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static string folder;

        public static void Run()
        {
            ShaderUtil.allowAsyncCompilation = false;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "tour", Arg("-tourTag") ?? "tour");
            Directory.CreateDirectory(folder);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            int start = (int)typeof(MuseumGame).GetField("TourStart", Any).GetRawConstantValue();
            var report = new StringBuilder();
            report.AppendLine($"TOUR PROBE: free tour starts at route sample #{start} (hall {route.samples[start].room}), the route has {route.samples.Length} samples.");
            Ride(route, report);
            Route(route, start, report);
            Start(route, start);
            Hud(report);
            File.WriteAllText(Path.Combine("Logs", "tour-probe.txt"), report.ToString());
            Debug.Log(report.ToString());
        }

        private static void Ride(MuseumRoute route, StringBuilder report)
        {
            float pace = (float)typeof(MuseumGame).GetField("GuidePace", Any).GetRawConstantValue();
            var speeds = (float[])typeof(MuseumGame).GetField("GuideSpeeds", Any).GetValue(null);
            int museum = Array.FindIndex(route.samples, s => s.room != 0);
            float whole = route.samples[route.samples.Length - 1].t, station = route.samples[museum].t;
            foreach (float times in speeds)
                report.AppendLine($"ride at {times:0.#}x: the whole route {whole / (pace * times) / 60f:F1} min, of it the station {station / (pace * times) / 60f:F1} min " +
                                  $"({station / whole:P0}); {LengthTo(route, route.samples.Length - 1) / (whole / (pace * times)):F1} m/s on average");
        }

        private static float LengthTo(MuseumRoute route, int last)
        {
            float length = 0f;
            for (int i = 1; i <= last; i++) length += Vector3.Distance(route.samples[i - 1].Eye, route.samples[i].Eye);
            return length;
        }

        private static void Route(MuseumRoute route, int start, StringBuilder report)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            for (int i = 0; i < 9; i++) EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{i:00}.unity", OpenSceneMode.Additive);
            var gates = Object.FindObjectsByType<MuseumGate>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var gate in gates) gate.Set(true);
            int holding = gates.Count(g => g.Holds);
            int blocked = RouteProbe.Scan(start, int.MaxValue, "tour-route-probe.txt");
            var sites = Object.FindObjectsByType<MuseumSite>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int exhibits = sites.Count(s => s.action == SiteAction.Exhibit), ahead = sites.Count(s => s.action == SiteAction.Exhibit && s.sample >= start);
            report.AppendLine($"route from #{start} to #{route.samples.Length - 1} with all {gates.Length} gates told open ({holding} still holding): {blocked} blocked segments" +
                              (RouteProbe.LastBlockers.Length > 0 ? " by " + string.Join("; ", RouteProbe.LastBlockers) : "") +
                              $"; museum cards on the halls: {exhibits}, of them {ahead} at or after the start sample");
        }

        private static void Start(MuseumRoute route, int start)
        {
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            int hall = route.samples[start].room;
            foreach (int open in new[] { hall - 1, hall, hall + 1 }.Where(h => h >= 0 && h < 9))
                EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{open:00}.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            var camera = Camera(main, hall, 1600, 900);
            var sample = route.samples[start];
            Vector3 look = sample.Look - sample.Eye;
            look.y = 0f;
            camera.fieldOfView = 60f;
            camera.transform.SetPositionAndRotation(sample.Eye, Quaternion.LookRotation(look.normalized, Vector3.up));
            Save(camera, "start_eye.jpg", 1600, 900);
            Object.DestroyImmediate(camera.gameObject);
        }

        private static void Hud(StringBuilder report)
        {
            var uiType = typeof(MuseumGame).Assembly.GetType("AntepMuseum.MuseumUI");
            foreach (var (width, height) in new[] { (2556, 1179), (1920, 1080), (2048, 1536) })
            {
                uiType.GetField("ReviewScreen", Any).SetValue(null, new Vector2Int(width, height));
                var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum02.unity", OpenSceneMode.Additive);
                SceneManager.SetActiveScene(main);
                try
                {
                    var camera = Camera(main, 2, width, height);
                    var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
                    route.Prepare();
                    var sample = route.samples[3600];
                    camera.fieldOfView = 60f;
                    camera.transform.SetPositionAndRotation(sample.Eye, Quaternion.LookRotation(sample.Look - sample.Eye, Vector3.up));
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
                    Call("Objective", "Rehberli müze turu");
                    Call("TourMap", true);
                    foreach (bool guided in new[] { true, false })
                    {
                        Call("SetGuide", guided);
                        Call("GuideSpeed", 2f);
                        Call("Objective", guided ? "Rehberli müze turu" : "Salonları gez, müze kartlarını topla");
                        for (int i = 0; i < 12; i++) Call("TickControls", 0f, .1f);
                        string state = guided ? "guided" : "free";
                        Save(camera, $"hud_{width}x{height}_{state}.jpg", width, height);
                        report.AppendLine($"hud {width}x{height} {state}: " + Overlaps(camera, uiType, ui, width, height));
                    }
                    Object.DestroyImmediate(canvas.gameObject);
                    Object.DestroyImmediate(camera.gameObject);
                }
                finally { uiType.GetField("ReviewScreen", Any).SetValue(null, Vector2Int.zero); }
            }
        }

        /// <summary>Every pair of visible controls whose boxes meet on the screen, the guide bar's buttons counted one by one.</summary>
        private static string Overlaps(Camera camera, Type uiType, object ui, int width, int height)
        {
            var measure = RenderTexture.GetTemporary(width, height, 24);
            camera.targetTexture = measure;
            Rect Box(RectTransform r)
            {
                var corners = new Vector3[4];
                r.GetWorldCorners(corners);
                Vector2 a = camera.WorldToScreenPoint(corners[0]), b = camera.WorldToScreenPoint(corners[2]);
                return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            }
            var parts = new List<(string name, Rect box)>();
            var hud = (RectTransform)uiType.GetField("hud", Any).GetValue(ui);
            var guide = (RectTransform)uiType.GetField("guide", Any).GetValue(ui);
            foreach (Transform child in hud)
            {
                if (!child.gameObject.activeInHierarchy || child is not RectTransform r || !child.GetComponent<UnityEngine.UI.Graphic>()) continue;
                if (child == guide)
                    foreach (Transform part in guide)
                    {
                        if (part.gameObject.activeInHierarchy && part.GetComponent<UnityEngine.UI.Button>()) parts.Add(("Guide " + part.name, Box((RectTransform)part)));
                    }
                else parts.Add((child.name, Box(r)));
            }
            var stick = (RectTransform)uiType.GetField("stickBase", Any).GetValue(ui);
            if (stick.gameObject.activeInHierarchy) parts.Add(("Stick", Box(stick)));
            var meets = new List<string>();
            for (int a = 0; a < parts.Count; a++)
                for (int b = a + 1; b < parts.Count; b++)
                    if (parts[a].box.Overlaps(parts[b].box)) meets.Add($"{parts[a].name} and {parts[b].name}");
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(measure);
            string speed = parts.Any(p => p.name == "Guide Speed") ? ", speed button shown" : "";
            return $"{parts.Count} controls ({string.Join(", ", parts.Select(p => $"{p.name} {p.box.xMin:F0},{p.box.yMin:F0} {p.box.width:F0}x{p.box.height:F0}"))}){speed}; " +
                   (meets.Count == 0 ? "no two overlap." : "OVERLAP: " + string.Join("; ", meets));
        }

        private static Camera Camera(Scene main, int hall, int width, int height)
        {
            var rig = new GameObject("Tour probe", typeof(Camera));
            var camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .06f; camera.farClipPlane = 460f; camera.aspect = (float)width / height;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(hall, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            return camera;
        }

        private static void Save(Camera camera, string name, int width, int height)
        {
            foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                hall.Focus(camera.transform.position);
            Canvas.ForceUpdateCanvases();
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
            File.WriteAllBytes(Path.Combine(folder, name), image.EncodeToJPG(90));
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
