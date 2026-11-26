using System;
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
    /// Editor showcase utility: opens the persistent scene together with all nine additive museum
    /// halls and provides quick-jump hall framing and an automated Scene-view flythrough tour.
    /// Does not modify or save hall scenes.
    /// </summary>
    internal static class MuseumShowcaseMenu
    {
        private const string Scenes = "Assets/Scenes/Campaign";
        private const string Menu = "Gaziantep/Showcase/";
        // The recording script waits for Ready, starts the screen recorder, writes Go, and stops at Done.
        private const string Ready = "Logs/showcase-ready", Go = "Logs/showcase-go", Done = "Logs/showcase-done";

        [Serializable] private sealed class Layout { public Room[] rooms; }
        [Serializable] private sealed class Room { public int id; public string title, subtitle; public View[] views; }
        [Serializable] private sealed class View { public string id; public float[] position, target; }

        private sealed class Shot
        {
            public string caption;
            public int room = -1;   // the hall shown in Hierarchy and Inspector; -1 for the views from the air
            public int light = 1;   // the hall whose lighting the Scene view takes (1, the courtyard, for the air)
            public bool large;      // the Scene view fills the editor window for this shot
            public Vector3 eye0, eye1;
            public Quaternion look0, look1;
            public float seconds;
        }

        // Two views per hall in visiting order; each shot dollies a little forward along its own line of sight,
        // so no shot can pass through a wall.
        private static readonly (int room, string[] views)[] Route =
        {
            (0, new[] { "station", "museumstreet" }),
            (1, new[] { "arrival", "courtyard" }),
            (2, new[] { "atrium", "maphall" }),
            (3, new[] { "archives", "uniforms" }),
            (4, new[] { "portraits", "kastel" }),
            (5, new[] { "paintings", "history" }),
            (6, new[] { "dioramas", "ruin" }),
            (7, new[] { "panorama", "tank" }),
            (8, new[] { "cinema", "cinemaseats" }),
        };

        // ---------- Menu ----------

        [MenuItem(Menu + "Müzenin tamamını aç (9 salon)", false, 1)]
        private static void OpenMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            OpenAll();
            JumpAerial();
        }

        [MenuItem(Menu + "Otomatik tur (yaklaşık 1,5 dk)", false, 2)]
        private static void TourMenu()
        {
            if (!HallsOpen()) { if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return; OpenAll(); }
            Begin(false);
        }

        [MenuItem(Menu + "Turu durdur", false, 3)]
        private static void StopMenu() => Finish();

        [MenuItem(Menu + "Oyunu oynat (Play)", false, 20)]
        private static void PlayMenu()
        {
            // The game loads its halls itself: Play must start from the persistent scene alone.
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Finish();
            EditorSceneManager.OpenScene($"{Scenes}/Memory.unity", OpenSceneMode.Single);
            EditorApplication.EnterPlaymode();
        }

        [MenuItem(Menu + "Salonlar/0 · Tramvay ve çevresi", false, 40)] private static void Hall0() => Jump(0);
        [MenuItem(Menu + "Salonlar/1 · Müze avlusu", false, 41)] private static void Hall1() => Jump(1);
        [MenuItem(Menu + "Salonlar/2 · Harita salonu", false, 42)] private static void Hall2() => Jump(2);
        [MenuItem(Menu + "Salonlar/3 · Arşiv", false, 43)] private static void Hall3() => Jump(3);
        [MenuItem(Menu + "Salonlar/4 · Kastel ve yazışmalar", false, 44)] private static void Hall4() => Jump(4);
        [MenuItem(Menu + "Salonlar/5 · Resim galerisi", false, 45)] private static void Hall5() => Jump(5);
        [MenuItem(Menu + "Salonlar/6 · Dioramalar", false, 46)] private static void Hall6() => Jump(6);
        [MenuItem(Menu + "Salonlar/7 · Panorama", false, 47)] private static void Hall7() => Jump(7);
        [MenuItem(Menu + "Salonlar/8 · Sinevizyon", false, 48)] private static void Hall8() => Jump(8);
        [MenuItem(Menu + "Salonlar/Havadan bakış", false, 60)] private static void Above() => JumpAerial();

        private static void Jump(int room)
        {
            if (!HallsOpen()) { if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return; OpenAll(); }
            var sv = View3D();
            if (!sv) return;
            var info = Load().rooms.First(r => r.id == room);
            var shot = Walk(info, Route.First(x => x.room == room).views[0], null, 1f);
            Place(sv, shot.eye0, shot.look0);
            Enter(shot, false);
        }

        private static void JumpAerial()
        {
            if (!HallsOpen()) { if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return; OpenAll(); }
            var sv = View3D();
            if (!sv) return;
            var shot = Aerial(Load().rooms.First(r => r.id == 0), "surroundings", 0f, 1f, null);
            Place(sv, shot.eye0, shot.look0);
        }

        // ---------- Command line: -executeMethod AntepMuseum.Editor.MuseumShowcaseMenu.Record ----------

        public static void Record()
        {
            foreach (var file in new[] { Ready, Go, Done }) if (File.Exists(file)) File.Delete(file);
            // The editor's windows exist only after the first update.
            EditorApplication.delayCall += () =>
            {
                // A 16:9 editor window for the video; it stays wherever it is in the window order.
                EditorGUIUtility.SetMainWindowPosition(new Rect(0f, 40f, 1512f, 850f));
                OpenAll();
                Begin(true);
            };
        }

        // ---------- The tour ----------

        private static List<Shot> plan;
        private static int index, warm;
        private static double shotStart, warmStart;
        private static bool waiting, warming, noted;
        private static string caption;
        private static bool toolsWereHidden, asyncWas;

        private static void Begin(bool waitForGo)
        {
            Finish();
            var layout = Load();
            plan = Plan(layout);
            index = 0; warm = 0;
            waiting = waitForGo; warming = true; warmStart = Now;
            toolsWereHidden = Tools.hidden; Tools.hidden = true;
            // Every material of every hall is compiled while the camera passes once through the plan,
            // so the tour itself never shows a placeholder shader.
            asyncWas = ShaderUtil.allowAsyncCompilation; ShaderUtil.allowAsyncCompilation = false;
            var sv = View3D();
            if (sv) Prepare(sv);
            EditorApplication.update += Tick;
            SceneView.duringSceneGui += Overlay;
        }

        private static void Finish()
        {
            if (plan == null) return;
            EditorApplication.update -= Tick;
            SceneView.duringSceneGui -= Overlay;
            Tools.hidden = toolsWereHidden;
            ShaderUtil.allowAsyncCompilation = asyncWas;
            var sv = SceneView.lastActiveSceneView;
            if (sv && sv.maximized) sv.maximized = false;
            caption = null; plan = null;
            Debug.unityLogger.logEnabled = true;
            SceneView.RepaintAll();
        }

        private static double Now => EditorApplication.timeSinceStartup;

        // During the tour the console carries only the hall names, so the status bar shows them instead of URP's
        // notes on shadow-atlas sizes, which it repeats whenever the camera sees a different set of lamps.
        private static void Say(string text)
        {
            Debug.unityLogger.logEnabled = true;
            Debug.Log(text);
            Debug.unityLogger.logEnabled = plan == null;
        }

        private static void Tick()
        {
            var sv = View3D();
            if (!sv || plan == null) return;
            if (warming)
            {
                // Hold each shot's first frame long enough for its textures and shaders to arrive.
                if (Now - warmStart < .9) { sv.Repaint(); return; }
                warm++; warmStart = Now;
                if (warm < plan.Count) { var s = plan[warm]; Enter(s, false); Place(sv, s.eye0, s.look0); sv.Repaint(); return; }
                warming = false;
                Enter(plan[0], true);
                Place(sv, plan[0].eye0, plan[0].look0);
                caption = plan[0].caption;
                Debug.unityLogger.logEnabled = false;
                if (waiting) File.WriteAllText(Ready, DateTime.Now.ToString("O"));
                shotStart = Now;
                sv.Repaint();
                return;
            }
            if (waiting)
            {
                if (!File.Exists(Go)) { sv.Repaint(); return; }
                File.Delete(Go);
                waiting = false;
                shotStart = Now; noted = false;
            }
            var shot = plan[index];
            double t = Now - shotStart;
            if (t >= shot.seconds)
            {
                index++;
                if (index >= plan.Count)
                {
                    File.WriteAllText(Done, DateTime.Now.ToString("O"));
                    Finish();
                    return;
                }
                shot = plan[index];
                shotStart = Now; t = 0; noted = false;
                Enter(shot, true);
            }
            // The editor's status bar shows the last console line: the hall's name, once URP has said its piece about shadows.
            if (!noted && t > .3) { Say(shot.caption); noted = true; }
            float u = Mathf.SmoothStep(0f, 1f, (float)(t / shot.seconds));
            Place(sv, Vector3.Lerp(shot.eye0, shot.eye1, u), Quaternion.Slerp(shot.look0, shot.look1, u));
            sv.Repaint();
        }

        private static List<Shot> Plan(Layout layout)
        {
            var rooms = layout.rooms.ToDictionary(r => r.id);
            var shots = new List<Shot>
            {
                // Opening: the museum in its streets, from the air, coming closer.
                Aerial(rooms[0], "surroundings", 0f, .38f, "25 Aralık Panorama Müzesi · Unity 6 (URP) · 9 salon bir arada", 9f),
                Aerial(rooms[1], "above", 0f, .25f, "Müze yapısı ve avlu · üstten görünüm", 6f),
            };
            int n = 1;
            foreach (var (room, views) in Route)
            {
                var info = rooms[room];
                foreach (var view in views)
                {
                    var shot = Walk(info, view, $"{n} / 9 · {info.title} — {info.subtitle}", 4.6f);
                    // The first two halls keep the whole editor on screen (Hierarchy, Inspector); the rest are shown large.
                    shot.large = n >= 3;
                    shots.Add(shot);
                }
                n++;
            }
            // Closing: back up above the courtyard.
            shots.Add(Aerial(rooms[1], "above", .25f, -.15f, "25 Aralık Panorama Müzesi · Unity 6 (URP)", 6f));
            return shots;
        }

        private static Shot Walk(Room info, string id, string text, float seconds)
        {
            var v = info.views.First(x => x.id == id);
            Vector3 eye = MuseumRoute.Convert(v.position), target = MuseumRoute.Convert(v.target);
            Vector3 line = target - eye, flat = new Vector3(line.x, 0f, line.z);
            float step = Mathf.Min(1.3f, flat.magnitude * .35f);
            var look = Quaternion.LookRotation(line.normalized, Vector3.up);
            return new Shot
            {
                caption = text, room = info.id, light = info.id, seconds = seconds,
                eye0 = eye, eye1 = eye + (flat.sqrMagnitude > 1e-4f ? flat.normalized * step : Vector3.zero),
                look0 = Quaternion.AngleAxis(-7f, Vector3.up) * look,
                look1 = Quaternion.AngleAxis(7f, Vector3.up) * look,
            };
        }

        /// <summary>A high view; <paramref name="from"/> and <paramref name="to"/> are shares of the way toward the target (negative backs away).</summary>
        private static Shot Aerial(Room info, string id, float from, float to, string text, float seconds = 6f)
        {
            var v = info.views.First(x => x.id == id);
            Vector3 eye = MuseumRoute.Convert(v.position), target = MuseumRoute.Convert(v.target);
            var look = Quaternion.LookRotation((target - eye).normalized, Vector3.up);
            return new Shot
            {
                caption = text, room = -1, seconds = seconds,
                eye0 = Vector3.LerpUnclamped(eye, target, from), eye1 = Vector3.LerpUnclamped(eye, target, to),
                look0 = Quaternion.AngleAxis(-5f, Vector3.up) * look,
                look1 = Quaternion.AngleAxis(5f, Vector3.up) * look,
            };
        }

        /// <summary>Lights the hall as the game does, and shows the hall and one of its stations in the Hierarchy and Inspector.</summary>
        private static void Enter(Shot shot, bool show)
        {
            if (show) caption = shot.caption;
            var sv = View3D();
            if (sv)
            {
                // Haze is set for walking distances; from the air it would wash the city out.
                sv.sceneViewState.showFog = shot.room >= 0;
                if (show && sv.maximized != shot.large) sv.maximized = shot.large;
            }
            try { MuseumAtmosphere.Apply(shot.light, RenderSettings.sun, null); }
            catch (Exception e) { Debug.LogWarning("Showcase: hall lighting not applied: " + e.Message); }
            if (!show || shot.room < 0) return;
            var hall = SceneManager.GetSceneByPath($"{Scenes}/Museum{shot.room:00}.unity");
            if (!hall.IsValid()) return;
            var sites = UnityEngine.Object.FindObjectsByType<MuseumSite>(FindObjectsSortMode.None)
                .Where(s => s.room == shot.room && s.gameObject.scene == hall)
                .OrderBy(s => (s.transform.position - shot.eye0).sqrMagnitude).ToArray();
            var chosen = sites.Length > 0 ? sites[0].gameObject : hall.GetRootGameObjects().FirstOrDefault();
            if (!chosen) return;
            Selection.activeGameObject = chosen;
            EditorGUIUtility.PingObject(chosen);
        }

        // ---------- Scene view ----------

        private static SceneView View3D()
        {
            var sv = SceneView.lastActiveSceneView;
            if (!sv) sv = EditorWindow.GetWindow<SceneView>();
            return sv;
        }

        private static void Prepare(SceneView sv)
        {
            sv.in2DMode = false;
            sv.orthographic = false;
            sv.drawGizmos = false;
            sv.showGrid = false;
            sv.sceneLighting = true;
            sv.sceneViewState.alwaysRefresh = true;
            sv.sceneViewState.showFog = true;
            sv.sceneViewState.showSkybox = true;
            sv.sceneViewState.showImageEffects = true;
            var c = sv.cameraSettings;
            c.fieldOfView = 60f;
            c.dynamicClip = false;
            c.nearClip = .05f;
            c.farClip = 3000f;
            c.easingEnabled = false;
            sv.Focus();
        }

        /// <summary>Puts the Scene view's own camera at <paramref name="eye"/>, looking along <paramref name="look"/>.</summary>
        private static void Place(SceneView sv, Vector3 eye, Quaternion look)
        {
            const float size = .5f;
            sv.LookAtDirect(eye, look, size);
            float distance = sv.cameraDistance;
            sv.LookAtDirect(eye + look * Vector3.forward * distance, look, size);
        }

        private static void Overlay(SceneView sv)
        {
            if (string.IsNullOrEmpty(caption)) return;
            Handles.BeginGUI();
            var style = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 20,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(14, 14, 8, 8),
            };
            style.normal.textColor = Color.white;
            var content = new GUIContent(caption);
            var size = style.CalcSize(content);
            float height = sv.camera.pixelRect.height / EditorGUIUtility.pixelsPerPoint;
            var rect = new Rect(14f, height - size.y - 16f, size.x, size.y);
            EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, .62f));
            GUI.Label(rect, content, style);
            Handles.EndGUI();
        }

        // ---------- Scenes ----------

        private static bool HallsOpen() =>
            Enumerable.Range(0, 9).All(i => SceneManager.GetSceneByPath($"{Scenes}/Museum{i:00}.unity").isLoaded);

        private static void OpenAll()
        {
            var main = EditorSceneManager.OpenScene($"{Scenes}/Memory.unity", OpenSceneMode.Single);
            for (int i = 0; i < 9; i++)
                EditorSceneManager.OpenScene($"{Scenes}/Museum{i:00}.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
        }

        private static Layout Load()
        {
            var file = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Models/Campaign/Layout.json");
            if (!file) throw new FileNotFoundException("Assets/Models/Campaign/Layout.json is missing.");
            return JsonUtility.FromJson<Layout>(file.text);
        }
    }
}
