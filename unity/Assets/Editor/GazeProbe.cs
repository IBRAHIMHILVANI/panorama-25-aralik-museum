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
    /// Headless review of the three looks at the panorama (the ending of 25 Nov 2026, MuseumGaze). For each
    /// place the grandfather asks for, it runs the game's own code (GazePlace, GazeSolve, RingPose) on the
    /// generated hall, puts the review camera where the ring camera would stand, and writes two pictures to
    /// Logs/gaze: the view as the player sees it, and the same view with a bright ball on the place. It also
    /// logs where on the screen the place lands, so a place that cannot be brought to the middle is caught
    /// without playing the game.
    ///
    /// bash Tools/unity_batch.sh gaze-probe AntepMuseum.Editor.GazeProbe.Run
    /// </summary>
    internal static class GazeProbe
    {
        private const int Width = 1280, Height = 720;
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static void Run()
        {
            string folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "gaze");
            Directory.CreateDirectory(folder);
            ShaderUtil.allowAsyncCompilation = false;
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum07.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);

            var game = UnityEngine.Object.FindFirstObjectByType<MuseumGame>(FindObjectsInactive.Include);
            if (!game) throw new InvalidDataException("Gaze probe: no MuseumGame in Memory.unity.");
            var type = typeof(MuseumGame);
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            type.GetField("route", Any).SetValue(game, route);
            type.GetMethod("SurveyPanorama", Any).Invoke(game, null);
            float up = (float)type.GetField("PanoramaUp", Any | BindingFlags.Static).GetValue(null);
            float down = (float)type.GetField("PanoramaDown", Any | BindingFlags.Static).GetValue(null);
            float fov = (float)type.GetField("PanoramaFov", Any | BindingFlags.Static).GetValue(null);
            float window = (float)type.GetField("GazeWindow", Any | BindingFlags.Static).GetValue(null);

            var rig = new GameObject("Gaze probe", typeof(Camera));
            var camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .06f; camera.farClipPlane = 460f; camera.fieldOfView = fov; camera.aspect = (float)Width / Height;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            typeof(MuseumGame).Assembly.GetType("AntepMuseum.MuseumAtmosphere")
                ?.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int), typeof(Light), typeof(Camera) }, null)
                ?.Invoke(null, new object[] { 7, RenderSettings.sun, camera });
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;

            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.transform.localScale = Vector3.one * .7f;
            var paint = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            paint.SetColor("_BaseColor", new Color(1f, 0f, .85f));
            ball.GetComponent<Renderer>().sharedMaterial = paint;

            // Where the looks begin: beside the visitor at the rail (the step's own route sample).
            int rail = Quest.Steps[(int)StepId.Waves].Sample;
            float start = (float)type.GetMethod("RingLook", Any).Invoke(game, new object[] { route.samples[rail].Eye });
            object[] first = { start, Vector3.zero, 0f, 0f };
            type.GetMethod("RingPose", Any).Invoke(game, first);
            camera.transform.SetPositionAndRotation((Vector3)first[1], Quaternion.Euler((float)first[3], (float)first[2], 0f));
            ball.SetActive(false);
            Save(camera, Path.Combine(folder, "look0_start.jpg"));
            Debug.Log($"GAZE PROBE start: rail sample {rail}, look value {start:F1}, eye {(Vector3)first[1]:F2}, heading {(float)first[2]:F1}");

            int looks = StoryScript.Looks.Length, bad = 0;
            for (int look = 0; look < looks; look++)
            {
                var point = (Vector3)type.GetMethod("GazePlace", Any).Invoke(game, new object[] { look });
                object[] solve = { point, 0f, 0f };
                type.GetMethod("GazeSolve", Any).Invoke(game, solve);
                float value = (float)solve[1], tilt = (float)solve[2];
                object[] pose = { value, Vector3.zero, 0f, 0f };
                type.GetMethod("RingPose", Any).Invoke(game, pose);
                var eye = (Vector3)pose[1];
                float heading = (float)pose[2], lean = (float)pose[3];
                camera.transform.SetPositionAndRotation(eye, Quaternion.Euler(lean + tilt, heading, 0f));
                Vector3 seen = camera.WorldToViewportPoint(point);
                bool centred = seen.z > .5f && Mathf.Abs(seen.x - .5f) < window && seen.y > .06f && seen.y < .94f;
                if (!centred) bad++;
                {
                    // Where this place is on screen from the start view: does the first look need a turn?
                    var keep = camera.transform.position; var turn = camera.transform.rotation;
                    camera.transform.SetPositionAndRotation((Vector3)first[1], Quaternion.Euler((float)first[3], (float)first[2], 0f));
                    Vector3 early = camera.WorldToViewportPoint(point);
                    Debug.Log($"GAZE PROBE look {look} from the start view: on screen at ({early.x:F2}, {early.y:F2}), depth {early.z:F1}");
                    camera.transform.SetPositionAndRotation(keep, turn);
                }
                Debug.Log($"GAZE PROBE look {look} \"{StoryScript.Looks[look].Pin}\": place {point:F2}, look value {value:F1}, tilt {tilt:F1} (limits {up:F0}..{down:F0}), " +
                          $"eye {eye:F2}, heading {heading:F1}, {(point - eye).magnitude:F1} m away, on screen at ({seen.x:F2}, {seen.y:F2}) {(centred ? "centred" : "NOT CENTRED")}");
                ball.SetActive(false);
                Save(camera, Path.Combine(folder, $"look{look + 1}_view.jpg"));
                // The same view as moment 3 shows it: the hall slipped into its 1920 night, the lantern beside the visitor.
                MuseumAtmosphere.Remember(1f, eye - (point - eye).normalized * .8f);
                Save(camera, Path.Combine(folder, $"look{look + 1}_1920.jpg"));
                MuseumAtmosphere.Remember(0f, eye);
                // The ball stands a little in front of the canvas so it is never half inside it.
                ball.transform.position = point + (eye - point).normalized * .6f;
                ball.SetActive(true);
                Save(camera, Path.Combine(folder, $"look{look + 1}_pin.jpg"));
                // And the same place from a quarter turn away, as the player first meets it: is the pin's side right?
                object[] aside = { value - 35f, Vector3.zero, 0f, 0f };
                type.GetMethod("RingPose", Any).Invoke(game, aside);
                camera.transform.SetPositionAndRotation((Vector3)aside[1], Quaternion.Euler((float)aside[3], (float)aside[2], 0f));
                Save(camera, Path.Combine(folder, $"look{look + 1}_from_left.jpg"));
            }
            UnityEngine.Object.DestroyImmediate(ball);
            UnityEngine.Object.DestroyImmediate(rig);
            Debug.Log($"GAZE PROBE: {looks} looks, {bad} not centred; pictures in {folder}");
            if (bad > 0) throw new InvalidDataException($"Gaze probe: {bad} of {looks} places cannot be brought to the middle of the screen.");
        }

        private static void Save(Camera camera, string path)
        {
            foreach (var hall in UnityEngine.Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                hall.Focus(camera.transform.position);
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();
            RenderTexture.active = before;
            camera.targetTexture = null;
            File.WriteAllBytes(path, image.EncodeToJPG(88));
            UnityEngine.Object.DestroyImmediate(image);
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
