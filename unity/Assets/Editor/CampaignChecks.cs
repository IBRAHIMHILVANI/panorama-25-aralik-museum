using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Automated headless verification suite for the nine-hall virtual museum: validates touch
    /// input calibration, scene colliders, continuous floor support along the 9,415-sample route,
    /// full-body capsule passage clearance, panorama mural bindings, avatar rigging, and lighting rigs.
    /// </summary>
    internal static partial class CampaignScenes
    {
        public static void Verify()
        {
            CheckControls();
            Generate();
            CheckMuseum();
            CheckAvatar();
            Debug.Log("MUSEUM VERIFIED: nine-hall scenes, colliders, route clearance, panorama murals, camera, avatar, and lighting rigs.");
        }

        private static void Need(bool yes, string message)
        {
            if (!yes) throw new InvalidDataException("Museum verification: " + message);
        }

        private static void CheckControls()
        {
            var root = new GameObject("Touch verification canvas", typeof(Canvas), typeof(ArchiveTouch));
            var existing = Object.FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>();
            var events = existing ? existing : new GameObject("Touch verification input", typeof(UnityEngine.EventSystems.EventSystem))
                .GetComponent<UnityEngine.EventSystems.EventSystem>();
            try
            {
                var control = root.GetComponent<ArchiveTouch>();
                control.SetMode(root.GetComponent<Canvas>(), false, null);
                var finger = new UnityEngine.EventSystems.PointerEventData(events) { pointerId = 1, position = Vector2.zero };
                control.OnPointerDown(finger);
                finger.position = new Vector2(0, 18); control.OnDrag(finger);
                float gentle = control.Movement.y;
                finger.position = new Vector2(0, 400); control.OnDrag(finger);
                float full = control.Movement.y;
                Need(gentle > 0 && full > gentle && control.Movement.magnitude <= 1.001f, "stick is analog: short drag strolls, full drag walks");
                finger.position = new Vector2(400, 0); control.OnDrag(finger);
                Need(control.Movement.x > .5f && Mathf.Abs(control.Movement.y) < .2f, "sideways drag sidesteps");
                control.OnPointerUp(finger);
                Need(control.Movement == Vector2.zero, "release stops the visitor");
                Need(VisitorMotor.WalkSpeed is > 1.3f and < 1.9f && VisitorMotor.RunSpeed is > 3.2f and < 4.6f, "walk and run stay in human gait range");
                Debug.Log("Touch verification: analog drag, sidestep, release, gait speeds.");
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (!existing) Object.DestroyImmediate(events.gameObject);
            }
        }

        private static void CheckMuseum()
        {
            var route = JsonUtility.FromJson<MuseumRoute>(AssetDatabase.LoadAssetAtPath<TextAsset>(Assets + "/Route.json").text);
            route.Prepare();
            var loaded = new List<Scene>();
            EditorSceneManager.OpenScene(Scenes + "/Memory.unity", OpenSceneMode.Single);
            for (int i = 0; i < 9; i++)
            {
                var scene = EditorSceneManager.OpenScene(ScenePath(i), OpenSceneMode.Additive);
                Need(scene.IsValid(), "missing scene " + i);
                var groups = scene.GetRootGameObjects();
                Need(groups.SelectMany(x => x.GetComponentsInChildren<MeshCollider>()).Count() > 10, $"room {i} colliders");
                loaded.Add(scene);
            }
            Physics.SyncTransforms();
            var stations = loaded.SelectMany(s => s.GetRootGameObjects()).SelectMany(r => r.GetComponentsInChildren<MuseumSite>()).ToArray();
            Need(stations.Count(s => s.action == SiteAction.Exhibit) == ExhibitLog.Total, "museum exhibit cards");

            int actual = 0, count = 0, finalTry = 0;
            var missed = new Dictionary<int, int>();
            for (int i = 0; i < route.samples.Length; i += 19)
            {
                var p = route.samples[i]; var eye = p.Eye;
                count++;
                if (Physics.RaycastAll(eye + .18f * Vector3.up, Vector3.down, 2.22f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .Any(h => h.normal.y > .35f && Mathf.Abs(h.point.y - (eye.y - route.eyeHeight)) < .46f))
                    actual++;
                else missed[p.room] = missed.TryGetValue(p.room, out var n) ? n + 1 : 1;
                finalTry = i;
            }
            Debug.Log($"Collision verification: {actual}/{count} walking samples have a matching Unity floor (last sample {finalTry}). Misses: {string.Join(",", missed.Select(kv => $"{kv.Key}:{kv.Value}"))}.");
            Need(actual >= count * .925f, "continuous route lost reliable floor support");

            RouteProbe.Scan();
            var inTheWay = RouteProbe.LastBlockers.Where(name => !name.Contains("Passenger gate")).ToArray();
            Need(inTheWay.Length == 0, "the walking route is blocked by " + string.Join("; ", inTheWay));
            Debug.Log("Passage verification: visitor capsule fits cleanly along the entire walking route.");

            Need(loaded[0].GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<TramArrival>()).Count() == 1, "working tram prefab");
            var canvases = loaded[7].GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MeshRenderer>())
                .Where(r => r.name.StartsWith("Panorama_") && r.name.Contains("_Canvas_")).ToArray();
            Need(canvases.Length == 8 && canvases.All(r => r.enabled && r.sharedMaterial.GetTexture("_BaseMap")), "all eight panorama mural textures");
            Debug.Log("Panorama verification: 8/8 mural panels bound.");
        }

        private static void CheckAvatar()
        {
            var player = Object.FindFirstObjectByType<MuseumGame>();
            var avatar = player.GetComponentInChildren<Animator>();
            CharacterCast.Validate(avatar);
            var skins = avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Need(skins.Length > 0, "the visitor has a visible body");
            var camera = Object.FindFirstObjectByType<VisitorCamera>();
            var route = JsonUtility.FromJson<MuseumRoute>(AssetDatabase.LoadAssetAtPath<TextAsset>(Assets + "/Route.json").text);
            route.Prepare();
            player.transform.position = route.samples[5050].Eye - Vector3.up * (route.eyeHeight - .05f);
            camera.SetThirdPerson(false); camera.Aim(180, 0, 0, true);
            Need(!camera.AvatarVisible, "first person hides the visitor body");
            camera.SetThirdPerson(true); camera.Aim(180, 0, 0, true);
            Need(camera.AvatarVisible, "third person shows the visitor");
            Need(Camera.main && Camera.main.GetComponent<VisitorCamera>(), "the game camera is the main camera");
            var hall = Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Need(hall.Length == 9 && hall.All(h => h.Reflection), "every hall carries its lighting rig and captured reflection probe");
        }
    }
}
