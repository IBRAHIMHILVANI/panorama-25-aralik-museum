using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AntepMuseum
{
    /// <summary>
    /// Core virtual museum runtime: manages free-roam and guided tour sessions, additive
    /// nine-hall scene streaming with spatial hysteresis, tram arrival choreography, damped
    /// spline playback with seamless manual hand-over, dual-perspective camera control, and
    /// contextual exhibit card discovery.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed partial class MuseumGame : MonoBehaviour
    {
        [SerializeField] private Camera eyes;
        [SerializeField] private VisitorCamera rig;
        [SerializeField] private VisitorWalk avatar;
        [SerializeField] private Light sun;
        [SerializeField] private TextAsset routeFile;
        [SerializeField] private Texture2D[] frontispieces;

        private CharacterController body;
        private VisitorMotor motor;
        private MuseumRoute route;
        private MuseumUI ui;
        private readonly Dictionary<int, Scene> rooms = new();
        private readonly HashSet<int> loading = new();
        private List<MuseumSite> sites = new();
        private MuseumSite chosen;
        private Vector3 speed;
        private float yaw, pitch, scan;
        private float guideTime;
        private int currentRoom, stable, guideSample;
        private readonly Dictionary<(int x, int z), List<int>> routeGrid = new();
        private bool running, guiding, guidePaused, mouseLook, busy, arrival, streaming, demo;
        private TramArrival tram;
        private bool leaping;
        private bool calm;

        // Per-frame movement and view state.
        private float step;
        private float keyTurn, lookIdle, chosenSince, followRate;
        private bool steerAssist = true, labelKnown, labelThird;

        // Tram arrival and disembarkation choreography.
        private bool alighting;
        private float rideTime, alightTime, alightYaw, alightPitch;

        // Guided tour spline dolly (arc-length parameterization with spring damping).
        private float[] routeLength;
        private float guideShown, guideRate;
        private int guideTrail, guideSpeed;
        private bool guideHandOver;
        private Vector2 guideLook;

        // Doorway hysteresis: requires consecutive scans in the neighboring hall before transitioning.
        private int votedRoom = -1, roomVotes;

        private static readonly string[] RoomTitles = TourScript.RoomTitles;
        private static readonly int[] Course = { 0, 1, 2, 8, 2, 3, 4, 5, 6, 7 };
        private static readonly int[] Stations = { 0, 322, 2840, 3530, 4140, 4620, 4950, 5340, 6250, 6730, 7020, 7430, 8080, 9090 };
        private const string CameraSetting = "antep-shoulder-view";
        private const string AssistSetting = "antep-camera-assist";

        // Key route sample indices around the tram station and courtyard.
        private const int TramStand = 219;
        private const int TramDoor = 322;
        private const int TramFloorEnd = 250;
        private const int NoRunBefore = 265;
        /// <summary>Free tour spawn sample: courtyard entrance facing the museum portal.</summary>
        private const int TourStart = 2840;

        // Locomotion, camera, and streaming tuning parameters.
        private const float MaxStep = 1f / 15f;
        private const float MouseLook = 2.6f;
        private const float KeyTurnRate = 120f;
        private const float KeyTurnLag = .08f;
        private const float FollowRadius = 2.5f;
        private const float FollowMax = 50f;
        private const float FollowResume = .25f, FollowFade = .35f;
        private const float FollowLag = .15f;
        private const float RideSkipAfter = 1.2f;
        private const float AlightSeconds = 2f;
        private const float GuidePace = 1.35f;
        private static readonly float[] GuideSpeeds = { 1f, 2f, 3f };
        private const float GuideTakeOver = .3f;
        private const float HandOverSpeed = 4f;
        private const int GuideLookAhead = 135;
        private const float GuideLookYaw = 110f, GuideLookPitch = 35f;
        private const float GuideLookReturn = .9f;
        private const float ShowcasePace = .85f;
        private const float GuideAimLag = .20f;
        private const float GuideGlideLag = .30f;
        private const float FigureTilt = 10f;
        private const int RoomScans = 3;
        private const float JumpDip = .16f, JumpRise = .35f;
        private const float StreamPatience = 8f;
        private const float ReachRange = 4f;
        private const float ReleaseRange = 4.6f;
        private const float HoldBonus = 2.5f;
        private const float HoldSeconds = .45f;

        public void Configure(Camera camera, VisitorCamera control, VisitorWalk player, Light daylight, TextAsset path, Texture2D[] roomArt)
        {
            eyes = camera;
            rig = control;
            avatar = player;
            sun = daylight;
            routeFile = path;
            frontispieces = roomArt;
        }

        private void Awake()
        {
            body = GetComponent<CharacterController>();
            body.enabled = false;
            MuseumQuality.Apply();
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            route = JsonUtility.FromJson<MuseumRoute>(routeFile.text);
            if (route?.samples == null || route.samples.Length < 9000)
            {
                enabled = false;
                Debug.LogError("Museum route asset is missing or incomplete.");
                return;
            }
            route.Prepare();
            routeLength = new float[route.samples.Length];
            for (int i = 1; i < routeLength.Length; i++)
                routeLength[i] = routeLength[i - 1] + Vector3.Distance(route.samples[i - 1].Eye, route.samples[i].Eye);

            // Uniform 6m spatial hash grid for O(1) nearest-route-sample lookup during free roam.
            for (int i = 0; i < route.samples.Length; i += 3)
            {
                var p = route.samples[i].Eye;
                var k = (Mathf.FloorToInt(p.x / 6f), Mathf.FloorToInt(p.z / 6f));
                if (!routeGrid.TryGetValue(k, out var bin)) routeGrid.Add(k, bin = new List<int>(80));
                bin.Add(i);
            }

            motor = new VisitorMotor(body);
            avatar.Footfall += FigureStepped;
            ui = new MuseumUI(this);
            AudioListener.volume = PlayerPrefs.GetInt("antep-muted", 0) != 0 ? 0 : 1;
            calm = PlayerPrefs.GetInt("antep-reduce-motion", 0) != 0;
            demo = Array.IndexOf(Environment.GetCommandLineArgs(), "-antep-preview") >= 0;
            if (demo && Application.platform == RuntimePlatform.OSXPlayer) Application.runInBackground = true;

            rig.SetThirdPerson(PlayerPrefs.GetInt(CameraSetting, 0) != 0);
            ShowCameraLabel(rig.ThirdPerson);
            PrepareWalkTest();
        }

        private IEnumerator Start()
        {
            eyes.enabled = false;
            ui.Panel("PANORAMA 25 ARALIK MÜZESİ", "Antep’in Hafızası", "Müze açılıyor…", TitlePicture);
            yield return SetRoom(0, false);
            SetFromSample(0);
            body.enabled = false;
            eyes.enabled = true;
            ShowMenu();
            if (demo) demoWait = Time.unscaledTime + 4f;
        }

        private void Update()
        {
            ui.Resize();
            if (demo) DemoUpdate();
            if (walkTest) WalkTestUpdate();
            if (!running) return;
            step = Mathf.Min(Time.deltaTime, MaxStep);
            if (!busy) Advance();
        }

        private void Advance()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (ui.Modal) ui.Close(); else ShowPause();
            }

            bool walking = !arrival && !guiding;
            if (walking && !ui.Modal)
            {
                if (Input.GetKeyDown(KeyCode.V)) ToggleCamera();
                if (Input.GetKeyDown(KeyCode.E)) Interact();
                if (Input.GetKeyDown(KeyCode.Tab)) ShowDirectory();
            }

            if (guiding && !ui.Modal && !demoPlaying)
            {
                if (Input.GetKeyDown(KeyCode.Space)) GuideToggle();
                if (Input.GetKeyDown(KeyCode.LeftArrow)) GuideAdvance(-1);
                if (Input.GetKeyDown(KeyCode.RightArrow)) GuideAdvance(1);
                if (Input.GetKeyDown(KeyCode.UpArrow)) GuideFaster(1);
                if (Input.GetKeyDown(KeyCode.DownArrow)) GuideFaster(-1);
                bool keys = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.D);
                if (!busy && (keys || ui.Movement.sqrMagnitude > GuideTakeOver * GuideTakeOver)) TakeOverGuide();
            }

            if (busy) return;
            bool modal = ui.Modal;
            bool free = !modal;
            if (!free)
            {
                ui.ReadLook();
                ui.EndHandsFree();
                mouseLook = false;
                keyTurn = 0;
                lookIdle = 0;
                followRate = 0;
            }

            if (arrival) { RideTram(); return; }
            if (guiding) { UpdateGuide(modal); return; }

            Walk(free);
            if (modal) return;
            if (Time.unscaledTime >= scan)
            {
                scan = Time.unscaledTime + .13f;
                FindRoute();
                SelectSite();
            }
            ui.SetMarker(chosen, eyes);
        }

        public void ToggleCamera()
        {
            if (ui.Modal || !running || guiding || arrival) return;
            rig.Toggle();
            ShowCameraLabel(rig.ThirdPerson);
            PlayerPrefs.SetInt(CameraSetting, rig.ThirdPerson ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void Walk(bool free)
        {
            // Inside the tram carriage the narrow seating aisle forces first-person framing.
            bool aboard = currentRoom == 0 && stable < NoRunBefore;
            rig.ForceEyeView(aboard);
            bool third = rig.ThirdPerson && !aboard;
            Vector2 stick = Vector2.zero;
            bool run = false;
            if (free)
            {
                Vector2 view = ReadLook();
                yaw += view.x;
                pitch -= view.y;
                stick = ui.Movement;
                stick.x += (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0);
                stick.y += (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
                stick = Vector2.ClampMagnitude(stick, 1);

                // Optional one-thumb camera steering follow in third-person view.
                bool looking = view.sqrMagnitude > 1e-6f || ui.Looking || mouseLook;
                lookIdle = looking ? 0f : lookIdle + step;
                float follow = steerAssist && third
                    ? SteerFollow(stick, motor.PlanarSpeed) * Mathf.Clamp01((lookIdle - FollowResume) / FollowFade)
                    : 0f;
                followRate = looking ? 0f : Damped.Toward(followRate, follow, FollowLag, step);
                yaw += followRate * step;

                run = (ui.RunHeld || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    && (currentRoom != 0 || stable >= NoRunBefore);
                if (walkTest) WalkTestSteer(ref stick, ref run);
            }
            pitch = Mathf.Clamp(pitch, rig.PitchMin, rig.PitchMax);
            if (free && !aboard && (Input.GetKeyDown(KeyCode.Space) | ui.TakeJump())) motor.Jump();
            if (free) motor.Tick(stick, run, yaw, !third, step);
            else motor.Ease(step);
            if (motor.InJump != leaping)
            {
                leaping = motor.InJump;
                if (leaping) avatar.Leap(); else avatar.Land();
            }
            speed = motor.Velocity;
            avatar.FollowMovement(speed, step);
            ui.Sprint(motor.Running);
            ShowCameraLabel(third);
            rig.SetGait(motor.PlanarSpeed, Stride, motor.Running);
            rig.Aim(yaw, pitch, step);
            if (!body.enabled) return;
            var floor = route.samples[stable].Eye.y - route.eyeHeight;
            if (transform.position.y < floor - 4.5f || Mathf.Abs(transform.position.x) > 600 || Mathf.Abs(transform.position.z) > 600 || motor.AirTime > 3f)
                Restore();
        }

        /// <summary>
        /// Computes shoulder-camera yaw follow velocity (deg/s) for lateral movement input
        /// while avoiding camera spin when walking backward toward the lens.
        /// </summary>
        public static float SteerFollow(Vector2 stick, float pace)
        {
            float side = Mathf.Clamp(stick.x * 1.25f, -1f, 1f), back = Mathf.InverseLerp(-.2f, -.7f, stick.y);
            return side * Mathf.Min(pace / FollowRadius * Mathf.Rad2Deg, FollowMax) * (1f - back);
        }

        private void FigureStepped(int foot)
        {
            if (running && !busy && (!guiding || FigureWalk)) motor.Footfall();
        }

        private float Stride => motor.FigureSteps ? avatar.StridePhase : motor.StridePhase;

        private Vector2 ReadLook()
        {
            Vector2 view = ui.ReadLook();
            if (Input.GetMouseButtonDown(1)) mouseLook = true;
            if (!Input.GetMouseButton(1)) mouseLook = false;
            if (mouseLook && Input.touchCount == 0)
                view += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * MouseLook;
            float turn = (Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            keyTurn = Damped.Toward(keyTurn, turn, KeyTurnLag, step);
            if (Mathf.Abs(keyTurn) > .001f) view.x += keyTurn * KeyTurnRate * step;
            return view;
        }

        // ---- Tram arrival ----

        private void RideTram()
        {
            Vector3 displacement = tram ? tram.TravelOffset : Vector3.zero;
            Vector3 place = route.samples[0].Eye - Vector3.up * route.eyeHeight + displacement;
            if (!alighting)
            {
                rideTime += step;
                if (tram && !tram.CanBoard && rideTime > RideSkipAfter && !ui.Modal && Tapped()) tram.SkipArrival();
                Facing(route.samples[TramDoor].Eye + displacement - (place + Vector3.up * route.eyeHeight), out yaw, out pitch);
                motor.Carry(place, Vector3.zero, yaw, false, step);
                if (!tram || tram.CanBoard)
                {
                    alighting = true;
                    alightTime = 0;
                    alightYaw = yaw;
                    alightPitch = pitch;
                    avatar.SetSeated(false);
                }
            }
            else
            {
                bool held = ui.Modal;
                if (!held) alightTime += step;
                float t = Mathf.Clamp01(alightTime / AlightSeconds), eased = t * t * (3 - 2 * t);
                Vector3 door = route.samples[TramStand].Eye - Vector3.up * (route.eyeHeight - .045f);
                Facing(route.samples[TramDoor].Eye - route.samples[TramStand].Eye, out float exitYaw, out float exitPitch);
                yaw = Mathf.LerpAngle(alightYaw, exitYaw, eased);
                pitch = Mathf.Lerp(alightPitch, exitPitch, eased);
                // Analytical derivative of the cubic smoothstep matches gait cadence to carriage glide.
                Vector3 pace = held ? Vector3.zero : (door - place) * (6 * t * (1 - t) / AlightSeconds);
                motor.Carry(Vector3.Lerp(place, door, eased), pace, yaw, true, step);
                if (t >= 1 && !held) FinishArrival();
            }
            speed = motor.Velocity;
            avatar.FollowMovement(speed, step);
            rig.SetGait(motor.PlanarSpeed, Stride, false);
            SetEyeView();
        }

        private void FinishArrival()
        {
            arrival = alighting = false;
            stable = TramStand;
            motor.Teleport(transform.position, yaw);
            motor.Surface = SurfaceAt(0, stable);
            body.enabled = true;
            ui.ShowHud(true);
            Banner("Kapı açıldı", "Tramvaydan in ve müzenin girişine doğru ilerle.");
            RefreshObjective();
        }

        private void EndRide()
        {
            arrival = alighting = false;
            if (tram) tram.SkipArrival();
            avatar.SetSeated(false);
            ui.ShowHud(true);
        }

        private static bool Tapped()
        {
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)) return true;
            for (int i = 0; i < Input.touchCount; i++)
                if (Input.GetTouch(i).phase == TouchPhase.Began) return true;
            return false;
        }

        private static void Facing(Vector3 direction, out float heading, out float tilt)
        {
            var look = Quaternion.LookRotation(direction.sqrMagnitude > 1e-6f ? direction : Vector3.forward).eulerAngles;
            heading = look.y;
            tilt = Mathf.DeltaAngle(0, look.x);
        }

        private void SetEyeView()
        {
            rig.ForceEyeView(true);
            rig.Aim(yaw, pitch, step);
        }

        private void SetFromSample(int index)
        {
            stable = Mathf.Clamp(index, 0, route.samples.Length - 1);
            var sample = route.samples[stable];
            body.enabled = false;
            Vector3 look = sample.Look - sample.Eye;
            if (look.sqrMagnitude < .01f) look = Vector3.forward;
            Facing(look, out yaw, out pitch);
            pitch = Mathf.Clamp(pitch, -20, 25);
            bool carried = guiding || !running;
            motor.Teleport(sample.Eye - Vector3.up * (route.eyeHeight - (carried ? 0f : .045f)), yaw);
            motor.Surface = SurfaceAt(sample.room, stable);
            speed = Vector3.zero;
            ui.ResetTouch();
            keyTurn = 0; lookIdle = 0; followRate = 0;
            avatar.StopImmediately();
            body.enabled = !carried;
            if (FigureWalk && !rig.ThirdPerson) rig.SetThirdPerson(true);
            rig.ForceEyeView(guiding && !FigureWalk);
            rig.SetGait(0, 0, false);
            rig.Aim(yaw, pitch, 0, true);
        }

        /// <summary>Acoustic footstep surface index: 0 stone, 1 carpet, 3 tram floor, 4 exterior pavement.</summary>
        private static int SurfaceAt(int room, int sample) =>
            room == 0 ? (sample < TramFloorEnd ? 3 : 4) : room == 1 ? 4 : room == 8 ? 1 : 0;

        // ---- Additive nine-hall scene streaming ----

        private void CollectSites()
        {
            sites.Clear();
            foreach (var scene in rooms.Values)
            {
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                    sites.AddRange(root.GetComponentsInChildren<MuseumSite>(false));
            }
        }

        private IEnumerator SetRoom(int room, bool prune)
        {
            yield return LoadRoom(room);
            if (!rooms.ContainsKey(room)) yield break;
            currentRoom = room;
            rig.SetAisleFraming(room == 8);
            rig.SetOpenAir(room <= 1);
            MuseumAtmosphere.Apply(room, sun, eyes);
            MuseumSound.EnterRoom(room);
            motor.Surface = SurfaceAt(room, stable);
            ui.Location(RoomTitles[room]);
            CollectSites();
            if (prune)
            {
                int pos = Array.IndexOf(Course, room);
                for (int i = pos - 1; i <= pos + 1; i++)
                    if (i >= 0 && i < Course.Length) yield return LoadRoom(Course[i]);
                if (room == 2 || room == 8) yield return LoadRoom(8);
                int currentIdx = Array.LastIndexOf(Course, room);
                while (rooms.Count > 4)
                {
                    int farthestKey = -1, farthestDist = -1;
                    foreach (int k in rooms.Keys)
                    {
                        if (k == room || loading.Contains(k)) continue;
                        int d = Mathf.Abs(Array.LastIndexOf(Course, k) - currentIdx);
                        if (d > farthestDist) { farthestDist = d; farthestKey = k; }
                    }
                    if (farthestKey < 0) break;
                    var old = rooms[farthestKey];
                    rooms.Remove(farthestKey);
                    yield return SceneManager.UnloadSceneAsync(old);
                }
                CollectSites();
            }
        }

        private IEnumerator LoadRoom(int room)
        {
            if (rooms.ContainsKey(room)) yield break;
            if (loading.Contains(room)) { while (loading.Contains(room)) yield return null; yield break; }
            loading.Add(room);
            string name = $"Museum{room:00}";
            AsyncOperation operation = null;
            try { operation = SceneManager.LoadSceneAsync(name, LoadSceneMode.Additive); }
            catch (Exception e) { Debug.LogError("Room load: " + e.Message); }
            if (operation == null)
            {
                loading.Remove(room);
                Banner("Bu salon açılamadı", "Son güvenli noktada kalıyorsun.");
                yield break;
            }
            yield return operation;
            var scene = SceneManager.GetSceneByName(name);
            if (scene.isLoaded)
            {
                rooms[room] = scene;
                if (room == 0)
                {
                    tram = null;
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        tram = root.GetComponentInChildren<TramArrival>();
                        if (tram) break;
                    }
                }
                if (tram && room == 0) tram.SkipArrival();
                CollectSites();
            }
            loading.Remove(room);
        }

        // ---- Session start and guided dolly ----

        private void Begin(bool automatic = false)
        {
            if (busy) return;
            guiding = automatic;
            guidePaused = false;
            int start = !automatic && !walkTest ? TourStart : 0;
            StartCoroutine(StartSession(start));
        }

        private IEnumerator StartSession(int index)
        {
            index = Mathf.Clamp(index, 0, route.samples.Length - 1);
            bool ride = index == 0 && !guiding;
            running = true; busy = true; ui.Dismiss(); ui.ShowHud(!ride);
            if (rig.InCinematic) rig.Release(0);
            arrival = alighting = false;
            roomVotes = 0;
            ui.Sprint(false);
            steerAssist = PlayerPrefs.GetInt(AssistSetting, 1) != 0;
            Choose(null);
            avatar.LookAt(null);
            ui.GuidePause(guidePaused);
            int room = route.samples[index].room;
            yield return StreamSettled();
            yield return SetRoom(room, true);
            SetFromSample(index);
            SeekGuide(index);
            ui.SetGuide(guiding);
            ui.GuideSpeed(GuideSpeeds[guideSpeed]);
            ui.TourMap(true);
            busy = false;
            if (ride && tram)
            {
                body.enabled = false; arrival = true; rideTime = 0;
                tram.RestartRide(); tram.PlayArrival();
                RideTram();
                rig.Aim(yaw, pitch, 0, true);
                Banner("15 Temmuz • Gaziantep", "Tramvay istasyona yaklaşıyor.");
            }
            else
            {
                if (ride) ui.ShowHud(true);
                if (!guiding)
                {
                    Banner(RoomTitles[room], "Serbest müze gezisine hoş geldin.");
                    if (!Application.isMobilePlatform) ui.Hint(TourScript.TourHint, 5f);
                }
            }
            RefreshObjective();
        }

        private void SeekGuide(int index)
        {
            guideSample = guideTrail = Mathf.Clamp(index, 0, route.samples.Length - 2);
            guideTime = route.samples[guideSample].t;
            guideShown = routeLength[guideSample];
            guideRate = 0;
            guideLook = Vector2.zero;
            guideHandOver = false;
        }

        private void FindRoute()
        {
            Vector3 eye = transform.position + Vector3.up * route.eyeHeight;
            float distance = 6f * 6f; int nearest = -1;
            int ix = Mathf.FloorToInt(eye.x / 6f), iz = Mathf.FloorToInt(eye.z / 6f);
            for (int x = ix - 1; x <= ix + 1; x++)
            for (int z = iz - 1; z <= iz + 1; z++)
            {
                if (!routeGrid.TryGetValue((x, z), out var bucket)) continue;
                foreach (int i in bucket)
                {
                    var s = route.samples[i];
                    float d = (s.Eye - eye).sqrMagnitude;
                    if (d < distance) { distance = d; nearest = i; }
                }
            }
            if (nearest < 0) return;
            stable = nearest;
            int room = route.samples[stable].room;
            motor.Surface = SurfaceAt(room, stable);
            if (room == currentRoom) roomVotes = 0;
            else if (room != votedRoom) { votedRoom = room; roomVotes = 1; }
            else if (roomVotes < RoomScans) roomVotes++;
            if (room != currentRoom && roomVotes >= RoomScans && !busy && !streaming && loading.Count == 0)
                StartCoroutine(ChangeRoom(room));
            int next = Mathf.Min(stable + (stable < 2900 ? 150 : 90), route.samples.Length - 1);
            int nearby = route.samples[next].room;
            if (!rooms.ContainsKey(nearby) && !loading.Contains(nearby)) StartCoroutine(LoadRoom(nearby));
        }

        private IEnumerator ChangeRoom(int next)
        {
            streaming = true;
            yield return SetRoom(next, true);
            streaming = false;
        }

        private IEnumerator StreamSettled()
        {
            for (float limit = Time.unscaledTime + StreamPatience; streaming && Time.unscaledTime < limit;) yield return null;
        }

        private bool FigureWalk => guiding && demoPlaying && showcaseThird;

        private void UpdateGuide(bool held)
        {
            bool figure = FigureWalk;
            float pace = figure ? ShowcasePace : GuidePace * (guideHandOver ? HandOverSpeed : GuideSpeeds[guideSpeed]);
            var samples = route.samples;
            int last = samples.Length - 1;
            if (!guidePaused && !held) guideTime += step * pace;
            if (guideTime >= samples[last].t)
            {
                guideTime = samples[last].t;
                if (!guidePaused)
                {
                    guidePaused = true;
                    ui.GuidePause(true);
                    if (!demoPlaying) Banner("Tur tamamlandı", "Salonları dilediğin gibi dolaşmak için “Serbest gez”e dokun.");
                }
            }
            while (guideSample < last - 1 && samples[guideSample + 1].t <= guideTime) guideSample++;
            var a = samples[guideSample]; var b = samples[guideSample + 1];
            if (!rooms.ContainsKey(a.room)) { guideTime = a.t; if (!streaming && !loading.Contains(a.room)) StartCoroutine(ChangeRoom(a.room)); return; }
            if (a.room != currentRoom && !streaming && loading.Count == 0) StartCoroutine(ChangeRoom(a.room));

            // Speed-scaled look-ahead preloading ensures adjacent halls finish streaming before arrival at 2x/3x speed.
            int ahead = Mathf.CeilToInt(GuideLookAhead * (figure ? 1f : pace / GuidePace));
            for (int reach = GuideLookAhead; reach < ahead + GuideLookAhead; reach += GuideLookAhead)
            {
                int next = samples[Mathf.Min(guideSample + Mathf.Min(reach, ahead), last)].room;
                if (!rooms.ContainsKey(next) && !loading.Contains(next)) StartCoroutine(LoadRoom(next));
            }

            float t = Mathf.InverseLerp(a.t, b.t, guideTime);
            stable = guideSample;

            float along = Mathf.Lerp(routeLength[guideSample], routeLength[guideSample + 1], t);
            guideShown = Damped.Spring(guideShown, along, ref guideRate, GuideGlideLag, step);
            while (guideTrail < last - 1 && routeLength[guideTrail + 1] <= guideShown) guideTrail++;
            while (guideTrail > 0 && routeLength[guideTrail] > guideShown) guideTrail--;
            var from = samples[guideTrail]; var to = samples[guideTrail + 1];
            float span = routeLength[guideTrail + 1] - routeLength[guideTrail];
            bool level = span < 1e-4f;
            Vector3 eye = level ? from.Eye : Vector3.Lerp(from.Eye, to.Eye, Mathf.Clamp01((guideShown - routeLength[guideTrail]) / span));
            Vector3 travel = level ? Vector3.zero : (to.Eye - from.Eye) * (guideRate / span);

            Vector3 gaze = Vector3.Lerp(a.Look, b.Look, t) - Vector3.Lerp(a.Eye, b.Eye, t);
            if (gaze.sqrMagnitude > .001f)
            {
                Facing(gaze, out float heading, out float tilt);
                float share = Damped.Share(GuideAimLag, step);
                yaw = Mathf.LerpAngle(yaw, heading, share);
                pitch = Mathf.Lerp(pitch, tilt, share);
            }
            motor.Carry(eye - Vector3.up * route.eyeHeight, travel, yaw, figure, step);
            motor.Surface = SurfaceAt(from.room, guideTrail);
            speed = motor.Velocity;
            avatar.FollowMovement(speed, step);
            rig.SetGait(figure ? motor.PlanarSpeed : 0, Stride, false);
            if (figure)
            {
                if (!rig.ThirdPerson) rig.SetThirdPerson(true);
                rig.ForceEyeView(false);
                rig.Aim(yaw, Mathf.Lerp(FigureTilt, pitch, Mathf.InverseLerp(4f, 16f, Mathf.Abs(pitch))), step);
            }
            else
            {
                if (!held && !demoPlaying) GuideHead();
                rig.ForceEyeView(true);
                rig.Aim(yaw + guideLook.x, Mathf.Clamp(pitch + guideLook.y, rig.PitchMin, rig.PitchMax), step);
            }
            if (demoPlaying) ShowCameraLabel(figure);
            if (guideHandOver && guideTrail >= TramStand) { StepOffGuide(true); return; }
            if (held) return;
            if (Time.unscaledTime > scan)
            {
                scan = Time.unscaledTime + .16f;
                SelectSite();
            }
            ui.SetMarker(chosen, eyes);
        }

        public void GuideToggle() { guidePaused = !guidePaused; ui.GuidePause(guidePaused); }

        public void GuideFaster(int offset)
        {
            guideSpeed = offset == 0 ? (guideSpeed + 1) % GuideSpeeds.Length : Mathf.Clamp(guideSpeed + offset, 0, GuideSpeeds.Length - 1);
            ui.GuideSpeed(GuideSpeeds[guideSpeed]);
        }

        private void GuideHead()
        {
            Vector2 view = ui.ReadLook();
            if (Input.GetMouseButtonDown(1)) mouseLook = true;
            if (!Input.GetMouseButton(1)) mouseLook = false;
            if (mouseLook && Input.touchCount == 0) view += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * MouseLook;
            if (view.sqrMagnitude > 1e-6f)
                guideLook = new Vector2(Mathf.Clamp(guideLook.x + view.x, -GuideLookYaw, GuideLookYaw), Mathf.Clamp(guideLook.y - view.y, -GuideLookPitch, GuideLookPitch));
            else if (!ui.Looking && !mouseLook)
                guideLook = new Vector2(Damped.Toward(guideLook.x, 0f, GuideLookReturn, step), Damped.Toward(guideLook.y, 0f, GuideLookReturn, step));
        }

        public void GuideAdvance(int offset)
        {
            int current = Array.FindLastIndex(Stations, n => n <= guideSample);
            Jump(Stations[Mathf.Clamp(current + offset, 0, Stations.Length - 1)]);
        }

        public void SwitchTour()
        {
            if (!running || busy || ui.Modal) return;
            if (arrival) EndRide();
            guidePaused = false;
            ui.GuidePause(false);
            if (!guiding)
            {
                guiding = true;
                ui.SetGuide(true);
                Jump(stable);
                return;
            }
            StepOffGuide(false);
        }

        /// <summary>
        /// Hands movement over to the visitor during a guided tour. If triggered inside the
        /// narrow tram carriage, the dolly accelerates cleanly to the open door before release.
        /// </summary>
        private void TakeOverGuide()
        {
            if (guideTrail >= TramStand) { StepOffGuide(true); return; }
            guideHandOver = true;
            if (guidePaused) GuideToggle();
        }

        private void StepOffGuide(bool keepThumb)
        {
            if (!guiding) return;
            guiding = false;
            guideHandOver = false;
            guidePaused = false;
            ui.GuidePause(false);
            ui.SetGuide(false);
            if (!keepThumb) ui.ResetTouch();
            yaw += guideLook.x;
            pitch = Mathf.Clamp(pitch + guideLook.y, rig.PitchMin, rig.PitchMax);
            guideLook = Vector2.zero;
            motor.Teleport(transform.position + Vector3.up * .045f, yaw);
            body.enabled = true;
            speed = Vector3.zero;
            keyTurn = 0; lookIdle = 0; followRate = 0;
            avatar.StopImmediately();
            scan = 0;
            RefreshObjective();
        }

        public void Restore() => Jump(Mathf.Clamp(stable, 0, route.samples.Length - 1));

        public void Jump(int index)
        {
            if (busy) return;
            StartCoroutine(JumpRoutine(index));
        }

        private IEnumerator JumpRoutine(int index)
        {
            busy = true;
            if (arrival) EndRide();
            body.enabled = false;
            ui.ResetTouch();
            index = Mathf.Clamp(index, 0, route.samples.Length - 1);
            int prior = stable;
            int room = route.samples[index].room;
            ui.Dismiss();
            ui.Fade(1, JumpDip);
            for (float dark = Time.unscaledTime + JumpDip; Time.unscaledTime < dark;) yield return null;
            yield return StreamSettled();
            yield return SetRoom(room, true);
            if (!rooms.ContainsKey(room)) index = prior;
            SetFromSample(index);
            SeekGuide(index);
            roomVotes = 0;
            busy = false;
            scan = 0;
            RefreshObjective();
            ui.Fade(0, JumpRise);
        }

        // ---- Exhibit selection ----

        /// <summary>
        /// Selects the nearest visible exhibit within reach using vertical floor rejection,
        /// gaze alignment scoring, and sticky hysteresis to prevent button flicker.
        /// </summary>
        private void SelectSite()
        {
            MuseumSite best = null;
            float bestRank = float.PositiveInfinity;
            bool kept = false;
            Vector3 eye = transform.position + Vector3.up * 1.55f;
            Vector3 gaze = Quaternion.Euler(pitch, yaw, 0) * Vector3.forward;
            for (int i = 0; i < sites.Count; i++)
            {
                var candidate = sites[i];
                if (!candidate || candidate.room != currentRoom || candidate.action != SiteAction.Exhibit) continue;
                bool held = candidate == chosen;
                Vector3 d = candidate.Point - eye;
                // Reject exhibits on another floor level (e.g. mezzanine balcony above the map atrium).
                if (Mathf.Abs(d.y) > 2.6f) continue;
                d.y *= .4f;
                float dist = d.sqrMagnitude;
                float reach = held ? ReleaseRange : ReachRange;
                if (dist > reach * reach) continue;
                float dot = Vector3.Dot(gaze, d.normalized);
                float rank = dist - Mathf.Max(0, dot) * 3f;
                if (held) { rank -= HoldBonus; kept = true; }
                if (rank < bestRank) { best = candidate; bestRank = rank; }
            }
            if (kept && best != chosen && Time.unscaledTime < chosenSince + HoldSeconds) best = chosen;
            Choose(best);
        }

        private void Choose(MuseumSite site)
        {
            if (site != chosen)
            {
                chosen = site;
                chosenSince = Time.unscaledTime;
                avatar.LookAt(site ? site.Point : (Vector3?)null);
            }
            ui.Interaction(chosen ? chosen.title : null);
            if (!chosen) ui.SetMarker(null, eyes);
        }

        public void Interact()
        {
            if (!running || !chosen || ui.Modal || busy || arrival) return;
            ShowExhibit(chosen);
        }

        private void ShowCameraLabel(bool third)
        {
            if (labelKnown && labelThird == third) return;
            labelKnown = true;
            labelThird = third;
            ui.CameraLabel(third);
        }

        public void Banner(string title, string note) => ui.Banner(title, note);

        private void OnApplicationPause(bool stop)
        {
            if (!stop || !running) return;
            ui.ResetTouch();
            mouseLook = false;
            keyTurn = 0;
        }

        private void OnApplicationFocus(bool active)
        {
            if (active || !running) return;
            ui.ResetTouch();
            mouseLook = false;
            keyTurn = 0;
        }

        private void OnDestroy()
        {
            if (avatar) avatar.Footfall -= FigureStepped;
        }
    }
}
