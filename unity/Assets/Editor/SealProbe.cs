using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    /// <summary>
    ///     /// Photographs, outside play, every place the three marks of Assets/Art/Story/Marks are seen, from the generated halls:
    /// box_&lt;spot&gt;_near / _stand each tin box of the stone room, close over the lid and from where a visitor stands
    /// moment4_today / _1920 the 1920 set of moment 4 from its own scripted shot (the lid Halil has just stamped)
    /// cinema_seal the cinema screen showing the seal, from the film's seat (the one-second glimpse)
    /// card_&lt;spot&gt; the finale's card of each box on a phone (2556 x 1179), the mark on its dark plate
    ///
    /// bash Tools/unity_batch.sh seal-probe AntepMuseum.Editor.SealProbe.Run [-sealTag after]
    /// Pictures in Logs/look/seal/&lt;tag&gt;/.
    /// </summary>
    internal static class SealProbe
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static string folder;

        public static void Run()
        {
            ShaderUtil.allowAsyncCompilation = false;
            folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "seal", Arg("-sealTag") ?? "seal");
            Directory.CreateDirectory(folder);
            int written = 0;

            // The stone room: the three boxes and the set of moment 4.
            int stone = Quest.Steps[(int)StepId.Box].Hall;
            var (main, camera) = Open(stone, 1600, 900);
            foreach (var box in Object.FindObjectsByType<MuseumBox>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(b => b.spot))
            {
                if (!box.mark) continue;
                string name = ((SpotId)box.spot).ToString();
                Vector3 lid = box.mark.bounds.center, front = box.transform.forward;
                camera.fieldOfView = 45f;
                Aim(camera, lid + front * .55f + Vector3.up * .5f, lid);
                Save(camera, $"box_{name}_near.jpg", 1600, 900); written++;
                camera.fieldOfView = 55f;
                Aim(camera, lid + front * 1.5f + Vector3.up * 1.05f, lid);
                Save(camera, $"box_{name}_stand.jpg", 1600, 900); written++;
                Debug.Log($"SEAL PROBE box {name}: mark {AssetDatabase.GetAssetPath(box.mark.sharedMaterial.mainTexture)} at {lid}");
            }
            var past = Object.FindObjectsByType<MuseumPast>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(p => p.moment == 4);
            if (past && past.shot)
            {
                past.Set(true);
                camera.fieldOfView = 36f;      // MuseumMoments.MomentsSealLens
                camera.transform.SetPositionAndRotation(past.shot.position, past.shot.rotation);
                Save(camera, "moment4_today.jpg", 1600, 900); written++;
                MuseumAtmosphere.Remember(1f, past.hearth ? past.hearth.position : past.transform.position);
                Save(camera, "moment4_1920.jpg", 1600, 900); written++;
                MuseumAtmosphere.Remember(0f, past.transform.position);
                past.Set(false);
            }
            else Debug.LogWarning("SEAL PROBE: no MuseumPast of moment 4 with a shot in the stone room.");
            Object.DestroyImmediate(camera.gameObject);

            // The cinema: the seal on the screen, from the film's seat (MuseumFilm.FilmSeat, FilmAim).
            var seal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Story/Marks/seal.png");
            (main, camera) = Open(8, 1600, 900);
            var screen = Object.FindFirstObjectByType<CinemaFilm>(FindObjectsInactive.Include);
            if (screen)
            {
                screen.Show(seal, 0f);
                camera.fieldOfView = 54f;
                Aim(camera, new Vector3(-52.15f, -2.38f, -.11f), new Vector3(-44.6f, -2.5f, .14f));
                Save(camera, "cinema_seal.jpg", 1600, 900); written++;
                screen.Show(null, 0f);
            }
            Object.DestroyImmediate(camera.gameObject);

            // The finale's card of each box, drawn by the game's own interface on a phone.
            written += Cards(stone);
            Debug.Log($"SEAL PROBE: {written} pictures in {folder}");
        }

        private static int Cards(int stone)
        {
            const int width = 2556, height = 1179;
            var uiType = typeof(MuseumGame).Assembly.GetType("AntepMuseum.MuseumUI");
            uiType.GetField("ReviewScreen", Any).SetValue(null, new Vector2Int(width, height));
            int written = 0;
            try
            {
                var (main, camera) = Open(stone, width, height);
                var box = Object.FindObjectsByType<MuseumBox>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                if (box) Aim(camera, box.transform.position + box.transform.forward * 2.2f + Vector3.up * 1.6f, box.transform.position + Vector3.up * .3f);
                var marks = new[] { "mark-left", "seal", "mark-right" }.Select(n => AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Art/Story/Marks/{n}.png")).ToArray();
                var draw = typeof(MuseumGame).GetMethod("FinaleDrawMark", Any);
                for (int i = 0; i < marks.Length; i++)
                {
                    var game = Object.FindFirstObjectByType<MuseumGame>(FindObjectsInactive.Include);
                    object ui = uiType.GetConstructors(Any).First().Invoke(new object[] { game });
                    object Call(string name, params object[] args) => uiType.GetMethods(Any).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ui, args);
                    var canvas = (Canvas)uiType.GetField("canvas", Any).GetValue(ui);
                    float unit = (float)uiType.GetField("unit", Any).GetValue(ui);
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = .5f;
                    var scaler = canvas.GetComponent<UnityEngine.UI.CanvasScaler>();
                    if (scaler) scaler.enabled = false;
                    canvas.scaleFactor = unit;
                    var text = StoryScript.Spots[(int)SpotId.BoxLeft + i];
                    Call("Card", StoryScript.BoxKicker, text.Title, text.Body, null, null);
                    var root = (RectTransform)uiType.GetProperty("Root", Any).GetValue(ui);
                    var stage = (RectTransform)Call("Stage", Mathf.Clamp(root.rect.height - 358f, 104f, 168f));
                    draw.Invoke(null, new object[] { stage, marks[i] });
                    // Panels fade in when they open; the picture is taken with them fully up.
                    foreach (var group in canvas.GetComponentsInChildren<CanvasGroup>(true)) if (group.alpha < 1f && group.gameObject.name != "Fade") group.alpha = 1f;
                    Save(camera, $"card_{(SpotId)((int)SpotId.BoxLeft + i)}.jpg", width, height); written++;
                    Object.DestroyImmediate(canvas.gameObject);
                }
                Object.DestroyImmediate(camera.gameObject);
            }
            finally { uiType.GetField("ReviewScreen", Any).SetValue(null, Vector2Int.zero); }
            return written;
        }

        private static (Scene main, Camera camera) Open(int hall, int width, int height)
        {
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{hall:00}.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            Physics.SyncTransforms();
            var rig = new GameObject("Seal probe", typeof(Camera));
            var camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .03f; camera.farClipPlane = 460f; camera.aspect = (float)width / height;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(hall, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            return (main, camera);
        }

        private static void Aim(Camera camera, Vector3 eye, Vector3 target) =>
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));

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
