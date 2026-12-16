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
    /// Headless review of the strollers (25 Nov 2026, CampaignScenes.BuildStrollers and MuseumStroller). For every hall
    /// that has them it writes to Logs/strollers: each stroller in the middle of its line, mid-stride, seen from three
    /// metres (stroller_&lt;hall&gt;_&lt;n&gt;.jpg), and the hall from above with every line marked: yellow balls for
    /// the points, red for the stops, blue blocks for what is looked at (map_&lt;hall&gt;.jpg).
    ///
    /// bash Tools/unity_batch.sh stroller-probe AntepMuseum.Editor.StrollerProbe.Run
    /// </summary>
    internal static class StrollerProbe
    {
        public static void Run()
        {
            string folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "strollers");
            Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder, "*.jpg")) File.Delete(old);
            ShaderUtil.allowAsyncCompilation = false;
            for (int room = 0; room <= 8; room++)
            {
                var main = EditorSceneManager.OpenScene("Assets/Scenes/Campaign/Memory.unity", OpenSceneMode.Single);
                var hall = EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{room:00}.unity", OpenSceneMode.Additive);
                SceneManager.SetActiveScene(main);
                var strollers = hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumStroller>(true)).ToArray();
                if (strollers.Length == 0) continue;
                var rig = new GameObject("Stroller probe", typeof(Camera));
                var camera = rig.GetComponent<Camera>();
                camera.nearClipPlane = .06f; camera.farClipPlane = 460f;
                var extra = camera.GetUniversalAdditionalCameraData();
                extra.renderPostProcessing = true;
                extra.renderShadows = true;
                MuseumAtmosphere.Apply(room, RenderSettings.sun, camera);
                foreach (var other in main.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>(true)))
                    if (other != camera) other.enabled = false;
                var visitor = main.GetRootGameObjects().FirstOrDefault(o => o.name == "Museum visitor");
                if (visitor) foreach (var renderer in visitor.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
                foreach (var keeper in hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumKeeper>(true))) keeper.Set(true, true);

                var paint = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                Material Tint(Color colour) { var m = new Material(paint); m.SetColor("_BaseColor", colour); return m; }
                Material yellow = Tint(new Color(1f, .85f, 0f)), red = Tint(new Color(1f, .1f, .1f)), blue = Tint(new Color(.1f, .6f, 1f));
                var marks = new GameObject("Marks");

                for (int n = 0; n < strollers.Length; n++)
                {
                    var stroller = strollers[n];
                    var path = stroller.path;
                    int mid = path.Length / 2;
                    Vector3 ahead = Vector3.ProjectOnPlane(path[Mathf.Min(mid + 1, path.Length - 1)] - path[mid - 1], Vector3.up).normalized;
                    stroller.transform.SetPositionAndRotation(path[mid], Quaternion.LookRotation(ahead, Vector3.up));
                    var animator = stroller.figure.GetComponent<Animator>();
                    var clip = animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c.name == "Walk") ??
                               animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c.name.Contains("Walk"));
                    if (clip) clip.SampleAnimation(animator.gameObject, clip.length * (.2f + .3f * n));
                    foreach (var skin in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        skin.forceMatrixRecalculationPerRender = true;
                        skin.enabled = false; skin.enabled = true;
                    }
                    // From the side the route is on (the stroller walks beside it), three metres off, at eye height.
                    Vector3 side = Vector3.Cross(Vector3.up, ahead);
                    Vector3 chest = path[mid] + Vector3.up * 1.05f;
                    Vector3 eye = chest + ahead * 2.3f + side * 1.6f + Vector3.up * .5f;
                    if (Physics.Linecast(chest, eye, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) eye = chest + ahead * 2.3f - side * 1.6f + Vector3.up * .5f;
                    camera.orthographic = false; camera.fieldOfView = 50f;
                    camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(chest - eye, Vector3.up));
                    Save(camera, Path.Combine(folder, $"stroller_{room}_{n}.jpg"), 640, 480);
                    float length = 0f;
                    for (int i = 0; i + 1 < path.Length; i++) length += Vector3.Distance(path[i], path[i + 1]);
                    Debug.Log($"STROLLER PROBE hall {room} stroller {n} \"{stroller.name}\": {path.Length} points, {length:F1} m, {stroller.stops.Length} stops, pace {stroller.pace:F2} m/s, " +
                              $"material {stroller.figure.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial.name}, layer {LayerMask.LayerToName(stroller.figure.gameObject.layer)}, " +
                              $"collider {(stroller.figure.GetComponent<CapsuleCollider>() ? "capsule" : "NONE")}, height {stroller.figure.GetComponentInChildren<SkinnedMeshRenderer>().bounds.size.y:F2} m");
                    for (int i = 0; i < path.Length; i++)
                    {
                        bool stop = System.Array.IndexOf(stroller.stops, i) >= 0;
                        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        ball.transform.SetParent(marks.transform);
                        ball.transform.position = path[i] + Vector3.up * .15f;
                        ball.transform.localScale = Vector3.one * (stop ? .55f : .3f);
                        ball.GetComponent<Renderer>().sharedMaterial = stop ? red : yellow;
                        Object.DestroyImmediate(ball.GetComponent<Collider>());
                    }
                    foreach (var sight in stroller.sights)
                    {
                        var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        block.transform.SetParent(marks.transform);
                        block.transform.position = sight;
                        block.transform.localScale = Vector3.one * .4f;
                        block.GetComponent<Renderer>().sharedMaterial = blue;
                        Object.DestroyImmediate(block.GetComponent<Collider>());
                    }
                }
                // The hall from above, cut just over the heads so no ceiling hides the floor.
                var all = strollers.SelectMany(s => s.path).ToArray();
                var box = new Bounds(all[0], Vector3.zero);
                foreach (var p in all) box.Encapsulate(p);
                foreach (var level in strollers.GroupBy(s => Mathf.Round(s.path[0].y)))
                {
                    var here = level.SelectMany(s => s.path).ToArray();
                    var area = new Bounds(here[0], Vector3.zero);
                    foreach (var p in here) area.Encapsulate(p);
                    camera.orthographic = true;
                    camera.orthographicSize = Mathf.Max(area.size.x / (640f / 480f), area.size.z) * .5f + 5f;
                    camera.transform.SetPositionAndRotation(new Vector3(area.center.x, area.min.y + 2.3f, area.center.z), Quaternion.Euler(90f, 0f, 0f));
                    Save(camera, Path.Combine(folder, $"map_{room}_{level.Key:0}.jpg"), 640, 480);
                }
                Object.DestroyImmediate(marks);
                Object.DestroyImmediate(rig);
            }
            Debug.Log("STROLLER PROBE: pictures in " + folder);
        }

        /// <summary>
        /// Steps every stroller of every hall without playing the game (MuseumStroller.Step): two minutes alone, then
        /// forty seconds with a visitor standing on its line (at the far end from where it is) and half a minute after they have left.
        /// Logs what each did and fails if one leaves its line, never walks, walks into the visitor or does not go on.
        ///
        /// bash Tools/unity_batch.sh stroller-sim AntepMuseum.Editor.StrollerProbe.Simulate
        /// </summary>
        public static void Simulate()
        {
            int wrong = 0, count = 0;
            for (int room = 0; room <= 8; room++)
            {
                var hall = EditorSceneManager.OpenScene($"Assets/Scenes/Campaign/Museum{room:00}.unity", OpenSceneMode.Single);
                foreach (var stroller in hall.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MuseumStroller>(true)))
                {
                    count++;
                    var path = stroller.path;
                    float Off(Vector3 point)
                    {
                        float best = float.MaxValue;
                        for (int i = 0; i + 1 < path.Length; i++)
                        {
                            Vector2 a = new Vector2(path[i].x, path[i].z), b = new Vector2(path[i + 1].x, path[i + 1].z), p = new Vector2(point.x, point.z);
                            float t = Mathf.Clamp01(Vector2.Dot(p - a, b - a) / Mathf.Max(1e-6f, (b - a).sqrMagnitude));
                            best = Mathf.Min(best, (p - (a + (b - a) * t)).magnitude);
                        }
                        return best;
                    }
                    const float dt = 1f / 30f;
                    float now = 0f, walked = 0f, strayed = 0f, fastest = 0f;
                    var spent = new float[4];
                    bool first = false, lastPoint = false;
                    stroller.Begin(now);
                    Vector3 before = stroller.transform.position;
                    for (int frame = 0; frame < 120 * 30; frame++, now += dt)
                    {
                        stroller.Step(dt, now, null);
                        Vector3 at = stroller.transform.position;
                        walked += Vector3.Distance(at, before);
                        fastest = Mathf.Max(fastest, Vector3.Distance(at, before) / dt);
                        before = at;
                        strayed = Mathf.Max(strayed, Off(at));
                        spent[stroller.Doing] += dt;
                        first |= Vector3.Distance(at, path[0]) < .3f;
                        lastPoint |= Vector3.Distance(at, path[path.Length - 1]) < .3f;
                    }
                    // A visitor stands on the line, at the point farthest from where the stroller is now (nobody appears on top of it).
                    Vector3 visitor = path.OrderByDescending(p => Vector3.Distance(p, stroller.transform.position)).First();
                    // The stroller has to come this way for the meeting to happen: an end of the line is where it turns round.
                    float nearest = float.MaxValue, aside = 0f;
                    for (int frame = 0; frame < 60 * 30; frame++, now += dt)
                    {
                        stroller.Step(dt, now, visitor);
                        nearest = Mathf.Min(nearest, Vector3.Distance(stroller.transform.position, visitor));
                        if (stroller.Doing == 2) aside += dt;
                    }
                    Vector3 held = stroller.transform.position;
                    float after = 0f;
                    before = held;
                    for (int frame = 0; frame < 30 * 30; frame++, now += dt)
                    {
                        stroller.Step(dt, now, null);
                        after += Vector3.Distance(stroller.transform.position, before);
                        before = stroller.transform.position;
                    }
                    string fault = float.IsNaN(walked) ? "not a number" : strayed > .3f ? $"left its line by {strayed:F2} m" : walked < 20f ? $"walked only {walked:F1} m in two minutes" :
                        fastest > stroller.pace + .05f ? $"moved at {fastest:F2} m/s" : !(first && lastPoint) ? "did not reach both ends of its line" :
                        nearest < 1.05f ? $"came within {nearest:F2} m of a standing visitor" : aside < 1f ? "did not stand aside for the visitor" : after < 2f ? "did not go on after the visitor left" : null;
                    if (fault != null) wrong++;
                    Debug.Log($"STROLLER SIM hall {room} \"{stroller.name}\": walked {walked:F0} m in 120 s (on the way {spent[0]:F0} s, looking {spent[1]:F0} s, resting {spent[3]:F0} s), " +
                              $"fastest {fastest:F2} m/s, never more than {strayed:F2} m off its line, both ends {(first && lastPoint ? "reached" : "NOT reached")}; " +
                              $"stood aside {aside:F0} of 60 s, nearest {nearest:F2} m; then walked {after:F1} m in 30 s: {(fault ?? "ok")}");
                }
            }
            Debug.Log($"STROLLER SIM: {count} strollers, {wrong} wrong");
            if (wrong > 0) throw new InvalidDataException($"Stroller simulation: {wrong} of {count} strollers misbehave.");
        }

        private static void Save(Camera camera, string path, int width, int height)
        {
            foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                hall.Focus(camera.transform.position);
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
            File.WriteAllBytes(path, image.EncodeToJPG(88));
            Object.DestroyImmediate(image);
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
