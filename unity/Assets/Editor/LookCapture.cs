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
    /// Headless look review. Renders the reviewed viewpoints of every hall to
    /// Logs/look/&lt;tag&gt; so lighting, materials and the visitor can be compared
    /// before and after a change without opening the editor.
    ///
    ///   Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.LookCapture.Run
    ///         -lookTag after [-lookRooms 0,3,7] [-lookViews 4]
    ///
    /// Run without -nographics: the cameras need a graphics device.
    /// </summary>
    internal static class LookCapture
    {
        [Serializable] private sealed class Layout { public Room[] rooms; }
        [Serializable] private sealed class Room { public int id; public string anchor; public View[] views; }
        [Serializable] private sealed class View { public string id; public float[] position, target; }

        private static int Width = 1280, Height = 640;
        // One reviewed route sample inside each hall, used for the shoulder view.
        private static readonly int[] VisitorSamples = { 345, 2925, 3570, 5010, 6270, 7045, 7445, 8110, 4165 };

        public static void Run()
        {
            string tag = Arg("-lookTag") ?? "shot";
            string only = Arg("-lookRooms");
            int perRoom = int.TryParse(Arg("-lookViews"), out int n) ? n : 4;
            string[] named = Arg("-lookOnly")?.Split(',');
            // -lookScale 2 doubles the picture; -lookZoom 28 narrows the lens to inspect a picture on a wall.
            int size = int.TryParse(Arg("-lookScale"), out int times) ? Mathf.Clamp(times, 1, 4) : 1;
            Width = 1280 * size; Height = 640 * size;
            float zoom = float.TryParse(Arg("-lookZoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float lens) ? lens : 62f;
            string folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", tag);
            Directory.CreateDirectory(folder);
            var layout = JsonUtility.FromJson<Layout>(File.ReadAllText("Assets/Models/Campaign/Layout.json"));
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route?.Prepare();
            int written = 0;
            // -lookDress applies the current look rig in memory, so a lighting
            // change can be reviewed without regenerating the scenes.
            bool dress = Array.IndexOf(Environment.GetCommandLineArgs(), "-lookDress") >= 0;
            // -lookMemory also renders every indoor view as its 1920 memory, for comparison.
            bool memory = Array.IndexOf(Environment.GetCommandLineArgs(), "-lookMemory") >= 0;
            // Review frames must use the final shaders, never a compile placeholder.
            ShaderUtil.allowAsyncCompilation = false;
            if (dress) LookRig.ConfigurePipeline();
            foreach (var room in layout.rooms)
            {
                if (only != null && !only.Split(',').Contains(room.id.ToString())) continue;
                var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                var hall = EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{room.id:00}.unity", OpenSceneMode.Additive);
                SceneManager.SetActiveScene(main);
                if (dress)
                {
                    LookRig.DressMain();
                    foreach (var top in hall.GetRootGameObjects())
                        if (top.GetComponentInChildren<MeshRenderer>(true))
                        {
                            LookRig.DressRoom(top.transform, room.id);
                            MuseumScenery.Dress(top.transform, room.id);
                            LookRig.CaptureReflection(top.transform, room.id);
                        }
                }

                // Guides hold a natural stance in review frames instead of their bind pose.
                int stance = 0;
                foreach (var top in hall.GetRootGameObjects())
                    foreach (var guide in top.GetComponentsInChildren<Animator>(true))
                        Pose(guide.gameObject, "Idle", .13f + .21f * (stance++ % 4));

                var rig = new GameObject("Look capture", typeof(Camera));
                var camera = rig.GetComponent<Camera>();
                camera.nearClipPlane = .06f; camera.farClipPlane = 460f; camera.fieldOfView = zoom;
                var extra = camera.GetUniversalAdditionalCameraData();
                extra.renderPostProcessing = true;
                extra.renderShadows = true;
                ApplyAtmosphere(room.id, camera);

                var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
                foreach (var gameCamera in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                    if (gameCamera != camera) gameCamera.enabled = false;
                SetVisible(visitor, false);

                // -lookOnly documents,kastel renders just the named viewpoints.
                var ordered = named != null
                    ? room.views.Where(v => named.Contains(v.id)).ToArray()
                    : room.views.OrderBy(v => v.id == room.anchor ? 0 : 1).Take(perRoom).ToArray();
                foreach (var view in ordered)
                {
                    Vector3 eye = MuseumRoute.Convert(view.position), target = MuseumRoute.Convert(view.target);
                    if ((target - eye).sqrMagnitude < .01f) continue;
                    camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
                    Save(camera, Path.Combine(folder, $"room{room.id:00}_{view.id}.jpg"));
                    written++;
                    if (memory && room.id > 1)
                    {
                        // The same view with the hall slipped into 1920: the lantern stands a few steps ahead.
                        Vector3 ahead = (target - eye).normalized;
                        Vector3 aside = Vector3.Cross(Vector3.up, ahead).normalized;
                        Vector3 hearth = eye + ahead * Mathf.Min(2.1f, (target - eye).magnitude * .5f) - aside * 1.05f + Vector3.up * -.15f;
                        // Never inside a wall or a showcase: pull the lantern back toward the viewer if something is in the way.
                        if (Physics.Linecast(eye, hearth, out var solid)) hearth = Vector3.Lerp(eye, solid.point, .7f);
                        MuseumAtmosphere.Remember(1f, hearth);
                        Save(camera, Path.Combine(folder, $"room{room.id:00}_{view.id}__1920.jpg"));
                        MuseumAtmosphere.Remember(0f, hearth);
                        written++;
                    }
                }

                // Shoulder view of the visitor on the reviewed walking route, mid-stride.
                // The route behind the visitor is known to be clear of walls.
                if (visitor && route != null)
                {
                    int index = Mathf.Clamp(VisitorSamples[room.id], 30, route.samples.Length - 1);
                    Vector3 eye = route.samples[index].Eye;
                    Vector3 forward = eye - route.samples[index - 24].Eye; forward.y = 0;
                    if (forward.sqrMagnitude < .01f) forward = route.samples[index].Look - eye;
                    forward.y = 0; forward.Normalize();
                    Vector3 floor = eye - Vector3.up * route.eyeHeight;
                    if (Physics.Raycast(eye, Vector3.down, out var hit, 4f)) floor = hit.point;
                    visitor.transform.SetPositionAndRotation(floor, Quaternion.LookRotation(forward, Vector3.up));
                    SetVisible(visitor, true);
                    Pose(visitor, "Walk", .31f);
                    Quaternion aim = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(9, 0, 0);
                    Vector3 pivot = floor + Vector3.up * 1.43f;
                    Vector3 boom = aim * new Vector3(.56f, .37f, -3f);
                    if (Physics.SphereCast(pivot, .2f, boom.normalized, out var wall, boom.magnitude))
                        boom = boom.normalized * Mathf.Max(1.2f, wall.distance - .1f);
                    Vector3 position = pivot + boom;
                    camera.fieldOfView = 60;
                    camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(pivot + aim * new Vector3(.11f, -.94f, 8f) - position, Vector3.up));
                    Save(camera, Path.Combine(folder, $"room{room.id:00}__visitor.jpg"));
                    written++;
                    if (room.id == 3)
                    {
                        // Close portrait for character review.
                        Pose(visitor, "Idle", .2f);
                        Vector3 face = floor + Vector3.up * 1.18f;
                        Vector3 from = face + Quaternion.LookRotation(forward, Vector3.up) * new Vector3(.9f, .25f, 2.3f);
                        camera.fieldOfView = 38;
                        camera.transform.SetPositionAndRotation(from, Quaternion.LookRotation(face - from, Vector3.up));
                        Save(camera, Path.Combine(folder, "visitor_portrait.jpg"));
                        written++;
                    }
                }
                UnityEngine.Object.DestroyImmediate(rig);
            }
            Debug.Log($"LOOK CAPTURE: {written} images in {folder}");
        }

        /// <summary>Uses the game's own room atmosphere when the runtime exposes one.</summary>
        private static void ApplyAtmosphere(int room, Camera camera)
        {
            var type = typeof(MuseumGame).Assembly.GetType("AntepMuseum.MuseumAtmosphere");
            var method = type?.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(int), typeof(Light), typeof(Camera) }, null);
            if (method != null)
            {
                method.Invoke(null, new object[] { room, RenderSettings.sun, camera });
                return;
            }
            bool outside = room <= 1;
            if (RenderSettings.sun) RenderSettings.sun.enabled = outside;
            camera.clearFlags = outside && RenderSettings.skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            camera.backgroundColor = outside ? new Color(.59f, .71f, .77f) : new Color(.13f, .15f, .15f);
            RenderSettings.ambientLight = outside ? new Color(.56f, .58f, .60f) : new Color(.49f, .46f, .40f);
            RenderSettings.fog = outside;
        }

        private static void SetVisible(GameObject visitor, bool on)
        {
            if (!visitor) return;
            foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = !on;
        }

        private static void Pose(GameObject visitor, string clipName, float normalized)
        {
            var animator = visitor.GetComponentInChildren<Animator>(true);
            if (!animator || !animator.runtimeAnimatorController) return;
            var clip = animator.runtimeAnimatorController.animationClips
                .FirstOrDefault(c => c && c.name.IndexOf(clipName, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!clip) return;
            clip.SampleAnimation(animator.gameObject, clip.length * normalized);
        }

        private static void Save(Camera camera, string path)
        {
            foreach (var hall in UnityEngine.Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                hall.Focus(camera.transform.position);
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();    // settles shadow atlases and volume state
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

        private static string Arg(string name)
        {
            var all = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(all, name);
            return i >= 0 && i + 1 < all.Length ? all[i + 1] : null;
        }
    }
}
