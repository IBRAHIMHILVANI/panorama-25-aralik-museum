using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Headless review of the courtyard flags in the breeze (25 Nov 2026, CampaignScenes.BuildFlags and the shader
    /// "Antep Museum/Flag Cloth"). It reports how the generated flag meshes are set up, then films a few seconds of
    /// the breeze from two places by stepping the breeze clock the way CourtyardBreeze does in play, and writes the
    /// frames to Logs/flags (view_a_NN.jpg, view_b_NN.jpg).
    ///
    ///   bash Tools/unity_batch.sh flag-probe AntepMuseum.Editor.FlagProbe.Run [-flagFrames 72]
    /// </summary>
    internal static class FlagProbe
    {
        private const int Width = 960, Height = 540;

        public static void Run()
        {
            string folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "flags");
            Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder, "view_*.jpg")) File.Delete(old);
            ShaderUtil.allowAsyncCompilation = false;
            var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
            var hall = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Museum01.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);

            Bounds? flags = null;
            foreach (var filter in hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MeshFilter>(true)))
            {
                if (!filter.name.Contains("Flag_")) continue;
                var mesh = filter.sharedMesh;
                var renderer = filter.GetComponent<MeshRenderer>();
                Debug.Log($"FLAG PROBE {filter.name}: {mesh.vertexCount} vertices, shader {renderer.sharedMaterial.shader.name}, " +
                          $"hang channel {mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1)}, facing channel {mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord2)}, " +
                          $"bounds {renderer.bounds.center:F2} size {renderer.bounds.size:F2}, shadows {renderer.shadowCastingMode}");
                if (!filter.name.Contains("Flag_Cloth")) continue;
                if (flags == null) flags = renderer.bounds; else { var b = flags.Value; b.Encapsulate(renderer.bounds); flags = b; }
            }
            if (flags == null) throw new InvalidDataException("Flag probe: Museum01 has no flag cloth.");
            var breeze = hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<CourtyardBreeze>(true)).FirstOrDefault();
            Debug.Log($"FLAG PROBE breeze component: {(breeze ? "present on " + breeze.name : "MISSING")}");

            var rig = new GameObject("Flag probe", typeof(Camera));
            var camera = rig.GetComponent<Camera>();
            camera.nearClipPlane = .06f; camera.farClipPlane = 460f; camera.fieldOfView = 53f;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = true;
            extra.renderShadows = true;
            MuseumAtmosphere.Apply(1, RenderSettings.sun, camera);
            foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                if (other != camera) other.enabled = false;
            var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
            if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;

            // The visitor's own walk under the lines of flags: the route's eyes in this hall, nearest to their two ends.
            var route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText("Assets/Models/Campaign/Route.json"));
            route.Prepare();
            var box = flags.Value;
            var eyes = route.samples.Where(s => s.room == 1).Select(s => s.Eye).ToArray();
            Vector3 Nearest(Vector3 to) => eyes.OrderBy(e => (new Vector3(e.x, 0f, e.z) - new Vector3(to.x, 0f, to.z)).sqrMagnitude).First();
            bool alongZ = box.size.z >= box.size.x;
            Vector3 lengthwise = alongZ ? Vector3.forward : Vector3.right;
            float half = (alongZ ? box.size.z : box.size.x) * .5f;
            Vector3 endA = Nearest(box.center - lengthwise * (half + 5f)), endB = Nearest(box.center - lengthwise * (half * .35f));
            var views = new[]
            {
                ("a", endA, box.center - lengthwise * (half * .2f)),
                ("b", endB, box.center + lengthwise * (half * .15f) + Vector3.up * .1f),
            };
            foreach (var (tag, eye, at) in views) Debug.Log($"FLAG PROBE view {tag}: eye {eye:F2} looks at {at:F2}; flags {box.center:F2} size {box.size:F2}");

            int frames = int.TryParse(Arg("-flagFrames"), out int asked) ? Mathf.Clamp(asked, 2, 240) : 72;
            const float rate = 24f, strength = .65f;
            var heading = new Vector2(.83f, .56f).normalized;
            foreach (var (tag, eye, at) in views)
            {
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
                for (int frame = 0; frame < frames; frame++)
                {
                    float now = 40f + frame / rate;
                    // CourtyardBreeze's own rhythm when no wind is sounding.
                    float gust = .68f + .23f * Mathf.Sin(now * .64f) + .09f * Mathf.Sin(now * 1.23f + .7f);
                    Shader.SetGlobalVector("_AntepBreeze", new Vector4(heading.x, heading.y, strength * gust, 0f));
                    Shader.SetGlobalFloat("_AntepBreezeTime", now);
                    Save(camera, Path.Combine(folder, $"view_{tag}_{frame:00}.jpg"), frame == 0);
                }
            }
            Shader.SetGlobalVector("_AntepBreeze", Vector4.zero);
            Object.DestroyImmediate(rig);
            Debug.Log($"FLAG PROBE: {frames} frames from each of {views.Length} places in {folder}");
        }

        private static void Save(Camera camera, string path, bool settle)
        {
            foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                hall.Focus(camera.transform.position);
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            camera.targetTexture = target;
            if (settle) camera.Render();
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();
            RenderTexture.active = before;
            camera.targetTexture = null;
            File.WriteAllBytes(path, image.EncodeToJPG(88));
            Object.DestroyImmediate(image);
            RenderTexture.ReleaseTemporary(target);
        }

        private static string Arg(string name)
        {
            var all = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(all, name);
            return i >= 0 && i + 1 < all.Length ? all[i + 1] : null;
        }
    }
}
