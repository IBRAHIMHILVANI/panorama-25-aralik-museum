using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Headless review of the talking face of the speech box (MuseumUI.Face.cs). Builds the game's own
    /// interface outside play mode, opens the speech box on one line of each speaker in front of the hall
    /// they stand in, and writes to Logs/faces one picture per mouth shape asked for, one with the eyes shut,
    /// and one of the grandfather's face beside the hint line. What is checked by eye: the portrait sits in
    /// the box, the line starts beside it, each tile shows the right mouth, the blink lands on the eyes.
    ///
    /// bash Tools/unity_batch.sh face-probe AntepMuseum.Editor.FaceProbe.Run [-faceOnly katip_sabri] [-faceSize 1560x720]
    /// </summary>
    internal static class FaceProbe
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static int width = 1560, height = 720;

        public static void Run()
        {
            string folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "faces");
            Directory.CreateDirectory(folder);
            string size = Arg("-faceSize");
            if (size != null && size.Split('x') is { Length: 2 } parts && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int h)) { width = w; height = h; }
            string only = Arg("-faceOnly");
            ShaderUtil.allowAsyncCompilation = false;
            var people = GeneratedPeople.Everyone().ToArray();
            var uiType = typeof(MuseumGame).Assembly.GetType("AntepMuseum.MuseumUI");
            uiType.GetField("ReviewScreen", Any).SetValue(null, new Vector2Int(width, height));
            var lines = JsonUtility.FromJson<MuseumVoice.Manifest>(File.ReadAllText("Assets/Resources/Voice/Voices.json")).lines;
            int written = 0;
            try
            {
                // Every speaker of the voice manifest: the people who stand in a hall, and the grandfather, who is only heard.
                var speakers = lines.GroupBy(l => l.slug).Select(g => (id: g.Key, speaker: g.First().speaker)).ToArray();
                foreach (var (id, speaker) in speakers)
                {
                    if (only != null && id != only) continue;
                    var person = people.FirstOrDefault(p => p.id == id);

                    Scene main = default;
                    Animator cast = null;
                    int hallId = -1;
                    for (int candidate = 0; candidate < 9 && !cast && person != null; candidate++)
                    {
                        string path = $"Assets/Scenes/Campaign/Museum{candidate:00}.unity";
                        if (!File.Exists(path)) continue;
                        main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                        var hall = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                        cast = hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Animator>(true))
                            .FirstOrDefault(a => a.GetComponent<VisitorWalk>() && a.avatar == person.avatar);
                        hallId = candidate;
                    }
                    if (!cast)
                    {
                        // Nobody to stand in front of: the panorama ring, where the grandfather speaks his three lines.
                        main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                        EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum07.unity", OpenSceneMode.Additive);
                        hallId = 7;
                    }
                    SceneManager.SetActiveScene(main);

                    var rig = new GameObject("Face probe", typeof(Camera));
                    var camera = rig.GetComponent<Camera>();
                    camera.nearClipPlane = .06f; camera.farClipPlane = 460f; camera.fieldOfView = 40f; camera.aspect = (float)width / height;
                    var extra = camera.GetUniversalAdditionalCameraData();
                    extra.renderPostProcessing = true;
                    extra.renderShadows = true;
                    MuseumAtmosphere.Apply(hallId, RenderSettings.sun, camera);
                    foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                        if (other != camera) other.enabled = false;
                    var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
                    if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
                    if (cast)
                    {
                        Vector3 feet = cast.transform.position, ahead = cast.transform.forward;
                        Vector3 eye = feet + ahead * 2.7f + Vector3.Cross(Vector3.up, ahead) * .5f + Vector3.up * 1.6f;
                        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(feet + Vector3.up * 1.42f - eye, Vector3.up));
                    }
                    else
                    {
                        var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
                        route.Prepare();
                        var rail = route.samples[Quest.Steps[(int)StepId.Waves].Sample];
                        camera.fieldOfView = 62f;
                        camera.transform.SetPositionAndRotation(rail.Eye, Quaternion.LookRotation(rail.Look - rail.Eye, Vector3.up));
                    }

                    var game = UnityEngine.Object.FindFirstObjectByType<MuseumGame>(FindObjectsInactive.Include);
                    object ui = uiType.GetConstructors(Any).First().Invoke(new object[] { game });
                    var canvas = (Canvas)uiType.GetField("canvas", Any).GetValue(ui);
                    float unit = (float)uiType.GetField("unit", Any).GetValue(ui);
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = .5f;
                    var scaler = canvas.GetComponent<UnityEngine.UI.CanvasScaler>();
                    if (scaler) scaler.enabled = false;
                    canvas.scaleFactor = unit;

                    object Call(string name, params object[] args)
                    {
                        var method = uiType.GetMethods(Any).First(m => m.Name == name && m.GetParameters().Length == args.Length);
                        return method.Invoke(ui, args);
                    }
                    Call("Letterbox", true);
                    Call("Dialogue", speaker, Sample, null, "Devam");
                    Call("AdvanceDialogue");
                    object view = uiType.GetField("faceTalk", Any).GetValue(ui);
                    object face = view.GetType().GetField("who", Any).GetValue(view);
                    bool talks = face != null && (bool)face.GetType().GetField("talks", Any).GetValue(face);
                    bool blinks = face != null && (bool)face.GetType().GetField("blinks", Any).GetValue(face);
                    Debug.Log($"FACE PROBE {id} ({speaker}) hall {hallId}: face {(face != null ? "shown" : "NONE")}, talks {talks}, blinks {blinks}, unit {unit:F3}");
                    if (face != null)
                    {
                        // The eyes open for the mouth pictures: no blink is due.
                        view.GetType().GetField("blinkAt", Any).SetValue(view, float.MaxValue);
                        foreach (int mouth in talks ? new[] { 0, 3, 4 } : new[] { 0 })
                        {
                            Call("FaceDraw", view, mouth, 1000f);
                            Save(camera, Path.Combine(folder, $"{id}_mouth-{"ABCDEFG"[mouth]}.jpg"));
                            written++;
                        }
                        if (blinks)
                        {
                            // The eyes shut: the blink is due at once.
                            view.GetType().GetField("blinkAt", Any).SetValue(view, 0f);
                            Call("FaceDraw", view, 0, 1000f);
                            Save(camera, Path.Combine(folder, $"{id}_blink.jpg"));
                            written++;
                        }
                    }
                    else
                    {
                        Save(camera, Path.Combine(folder, $"{id}_no-face.jpg"));
                        written++;
                    }
                    if (!cast)
                    {
                        // His lines through the halls are on the hint line; his face stands beside it.
                        Call("HideDialogue");
                        Call("Letterbox", false);
                        Call("Hint", StoryScript.Looks[0].Line, 8f);
                        object hint = uiType.GetField("faceHint", Any).GetValue(ui);
                        Call("FaceSet", hint, Call("FaceOf", speaker), speaker);
                        hint.GetType().GetField("blinkAt", Any).SetValue(hint, float.MaxValue);
                        var pill = (RectTransform)uiType.GetField("hint", Any).GetValue(ui);
                        pill.gameObject.SetActive(true);
                        var group = pill.GetComponent<CanvasGroup>();
                        if (group) group.alpha = 1f;
                        Call("FaceDraw", hint, 2, 1000f);
                        Save(camera, Path.Combine(folder, "halil_dede_hint.jpg"));
                        written++;
                    }
                    UnityEngine.Object.DestroyImmediate(canvas.gameObject);
                    UnityEngine.Object.DestroyImmediate(rig);
                }
            }
            finally
            {
                uiType.GetField("ReviewScreen", Any).SetValue(null, Vector2Int.zero);
            }
            Debug.Log($"FACE PROBE: {written} pictures in {folder}");
        }

        private const string Sample = "Her şeyi yazdım; yazmadığım tek şey, o gece kimin ağladığıydı.";

        private static void Save(Camera camera, string path)
        {
            foreach (var hall in UnityEngine.Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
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
            File.WriteAllBytes(path, image.EncodeToJPG(90));
            UnityEngine.Object.DestroyImmediate(image);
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
