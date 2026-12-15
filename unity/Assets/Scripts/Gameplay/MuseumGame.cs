using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AntepMuseum
{
    /// <summary>
    /// The core loop: one session of story or tour, the halls streamed around the visitor,
    /// walking and looking, the tram ride in, the guided walk along the recorded route, the
    /// panorama viewpoint, and saving. Story presentation hangs off the hooks in
    /// MuseumGame.Hooks.cs; menus, puzzles and playback live in the other partial files.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed partial class MuseumGame : MonoBehaviour
    {
        [SerializeField] private Camera eyes;
        [SerializeField] private VisitorCamera rig;
        [SerializeField] private VisitorWalk avatar;
        [SerializeField] private Light sun;
        [SerializeField] private TextAsset routeFile;
        [SerializeField] private Texture2D diary;
        [SerializeField] private Texture2D[] frontispieces;
        private CharacterController body;
        private VisitorMotor motor;
        private MuseumRoute route;
        private JourneyStore journal;
        private Journey story, suspendedStory;
        private MuseumUI ui;
        private readonly Dictionary<int, Scene> rooms = new();
        private readonly HashSet<int> loading = new();
        private List<MuseumSite> sites = new();
        private MuseumSite chosen;
        private VisitorWalk engagedGuide;
        /// <summary>The visitor's measured velocity this frame; what the figure's animation follows.</summary>
        private Vector3 speed;
        private float yaw, pitch, scan, checkpointTimer;
        private float guideTime;
        private int currentRoom, stable, guideSample;
        private readonly Dictionary<(int x, int z), List<int>> routeGrid = new();
        private bool running, tour, guiding, guidePaused, mouseLook, busy, arrival, streaming;
        private bool replaying, demo;
        private int demoStep;
        private float demoWait = 1e10f;
        private TramArrival tram;
        private StationAccess[] entrances=Array.Empty<StationAccess>();
        private StationAccess offeredReader;
        private PanoramaGame wave;
        private Vector2 panoramaLook;
        private bool leaping;               // the figure has been told the body is in a jump
        private int sector;

        // Per-frame state of walking and looking.
        private float step;                 // this frame's time step, capped so one long frame cannot fling anything
        private float keyTurn, lookIdle, chosenSince, followRate;
        private float lookTurned;           // degrees the player has turned the view with the look controls (not the follow), for the coach
        private bool wasLocked, steerAssist = true, labelKnown, labelThird;

        // The ride in and the few steps off the tram.
        private bool alighting;
        private float rideTime, alightTime, alightYaw, alightPitch;

        // The guided walk: metres along the recorded route up to each sample, and where the
        // dolly is on that line. The recording starts and stops abruptly; the dolly eases after it.
        private float[] routeLength;
        private float guideShown, guideRate;
        private int guideTrail, guideSpeed;
        private bool guideHandOver;         // the stick took the ride over inside the carriage: the ride hurries on to the doors first
        private Vector2 guideLook;          // degrees the head is turned from the recorded look: x right, y down

        // A doorway counts as crossed once the hall beyond has been the nearest for a few scans in a row.
        private int votedRoom = -1, roomVotes;

        // The panorama viewing ring, surveyed from the recorded route.
        private const int RingBins = 72;
        private readonly float[] ringRadius = new float[RingBins];
        private readonly float[] ringAzimuth = new float[5], ringYaw = new float[5], ringTilt = new float[5];
        private Vector3 ringCentre;
        private Vector2 panoramaShown, panoramaRate;
        private bool watching, panoramaTick;

        private static readonly string[] RoomTitles = { "15 Temmuz İstasyonu", "Müze avlusu", "Harita salonu", "Arşiv", "Kastel", "Resim galerisi", "Dioramalar", "Panorama", "Sinevizyon" };
        private static readonly int[] Course = { 0, 1, 2, 8, 2, 3, 4, 5, 6, 7 };
        private static readonly int[] Stations = { 0, 322, 2840, 3530, 4140, 4620, 4950, 5340, 6250, 6730, 7020, 7430, 8080, 9090 };
        // Outward views from the reconstructed viewing ring, ordered by neighborhood.
        private static readonly int[] PanoramaViews = { 8419, 8042, 8929, 8791 };
        private const string CameraSetting = "antep-shoulder-view";
        private const string AssistSetting = "antep-camera-assist";

        // Route samples around the tram.
        private const int TramStand = 296;      // on the platform after looking up the path
        private const int TramDoor = MuseumRoute.Platform;       // on the platform, facing the way out
        private const int TramFloorEnd = 250;   // up to here the feet are on the tram floor
        private const int NoRunBefore = 265;    // nobody runs inside the carriage

        // Feel.
        private const float MaxStep = 1f / 15f;
        private const float MouseLook = 2.6f;           // degrees per mouse axis unit while the right button is held
        private const float KeyTurnRate = 120f;         // degrees per second on the left and right arrow keys
        private const float KeyTurnLag = .08f;
        // Gentle auto-follow camera steering during lateral movement so one-handed mobile navigation
        // keeps the visitor framed without constant manual camera panning. The shoulder view follows a sideways push of the stick at the rate that
        // walks the body round a curve of FollowRadius at the pace it really moves: a held sideways push walks a wide circle,
        // not a spin. It was 45 deg/s, only with the stick pushed forward and only 0.6 s after the look thumb rested, so a
        // push to the side walked the visitor out of the picture.
        private const float FollowRadius = 2.5f;        // metres: the curve a held sideways push walks (32 deg/s at a walk)
        private const float FollowMax = 50f;            // degrees per second at most: a run curves about 4.5 m wide (75 spun it round in 3.4 m)
        private const float FollowResume = .25f, FollowFade = .35f;  // after a look gesture the follow waits this long, then fades back in
        private const float FollowLag = .15f;           // seconds: the turn eases in and out with the push
        private const float RideSkipAfter = 1.2f;       // a tap skips an unstaged ride once it has run this long
        private const float StandSeconds = 1.55f, CrossSeconds = 2.75f;
        private const float GuidePace = 1.35f;          // guided tour: a brisk glide through the halls
        // The guided ride glided at one
        // pace for almost six minutes, 1.7 of them in the station, and only "Serbest gez" on its bar could leave it. Now its bar
        // has a speed button (and Up and Down), the stick or W A S D takes the walk over where the guide is, and the look thumb
        // turns the head during the ride; the free tour starts in the museum's courtyard instead of on the tram.
        private static readonly float[] GuideSpeeds = { 1f, 2f, 3f };     // times GuidePace: about 5.8, 2.9 and 1.9 minutes for the whole route
        private const float GuideTakeOver = .3f;        // a stick pushed this far during the guided ride takes the walk over
        private const float HandOverSpeed = 4f;         // times GuidePace: the ride to the tram's doors once the stick has taken it over inside
        private const int GuideLookAhead = 135;         // route samples (6.75 s of the recording) ahead whose hall the ride loads, per 1x of its speed
        private const float GuideLookYaw = 110f, GuideLookPitch = 35f;  // how far the head turns from the recorded look during the ride
        private const float GuideLookReturn = .9f;      // seconds: the head eases back to the recorded look once the thumb lets go
        /// <summary>Where a free tour begins: the stop "Müze avlusu", the courtyard in front of the museum's door (the station is 239 m of walking before it).</summary>
        private const int TourStart = 2840;
        private const float ShowcasePace = 1.0f;        // third-person playback: the route at walking speed
        private const float GuideAimLag = .20f;         // smooths the recorded look between samples
        private const float GuideGlideLag = .30f;       // eases the dolly into and out of the recording's sudden starts and stops
        private const float FigureTilt = 10f;           // third-person playback looks this far down when the recorded look is level
        private const int RoomScans = 3;                // scans in a row before the visitor is in another hall
        private const float JumpDip = .16f, JumpRise = .35f;       // into ink before a jump, and out of it afterwards
        private const float StreamPatience = 8f;        // longest a jump waits for halls that are still changing
        private const float ReachRange = 4f;            // an inspection point comes within reach here …
        private const float ReleaseRange = 4.6f;        // … and stays selected until this far away
        private const float HoldBonus = 2.5f;           // how much better another point must rank to take over
        private const float HoldSeconds = .45f;         // shortest time a selection is kept
        private const float PanoramaFov = 68f;
        private const float PanoramaLag = .14f;         // the ring view trails the look by this much …
        private const float PanoramaRate = 150f;        // … and travels between neighbourhoods at most this fast, look-degrees per second
        private const float PanoramaUp = -16f, PanoramaDown = 14f;

        public void Configure(Camera camera, VisitorCamera control, VisitorWalk player, Light daylight, TextAsset path, Texture2D illustration, Texture2D[] roomArt)
        { eyes = camera; rig = control; avatar = player; sun = daylight; routeFile = path; diary = illustration; frontispieces = roomArt; }

        private void Awake()
        {
            body = GetComponent<CharacterController>();
            body.enabled = false;
            MuseumQuality.Apply();
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            route = JsonUtility.FromJson<MuseumRoute>(routeFile.text);
            if (route?.samples == null || route.samples.Length < 9000) { enabled = false; Debug.LogError("Museum route missing."); return; }
            route.Prepare();
            routeLength = new float[route.samples.Length];
            for (int i = 1; i < routeLength.Length; i++)
                routeLength[i] = routeLength[i - 1] + Vector3.Distance(route.samples[i - 1].Eye, route.samples[i].Eye);
            for (int i=0;i<route.samples.Length;i+=3)
            {
                var p=route.samples[i].Eye; var k=(Mathf.FloorToInt(p.x/6f),Mathf.FloorToInt(p.z/6f));
                if (!routeGrid.TryGetValue(k, out var bin)) routeGrid.Add(k,bin=new List<int>(80));
                bin.Add(i);
            }
            motor = new VisitorMotor(body);
            avatar.Footfall += FigureStepped;
            SurveyPanorama();
            // Known before the interface is built: its story layers ask game.QuestOn while they are made.
            Quest.On = questOn = QuestChosen();
            ui = new MuseumUI(this);
            AudioListener.volume = PlayerPrefs.GetInt("antep-muted", 0) != 0 ? 0 : 1;
            journal = new JourneyStore(Path.Combine(Application.persistentDataPath, "story"));
            // no story is read there. A tour never writes one either (Save), so a
            // story saved by the whole game on the same device stays as it was.
            story = MuseumEdition.TourOnly ? null : journal.Read();
            demo = FilmVisit || Array.IndexOf(Environment.GetCommandLineArgs(), "-antep-preview") >= 0;
            if (FilmVisit) story = null;
            if (questOn) QuestLoaded();
            if (demo && Application.platform == RuntimePlatform.OSXPlayer) Application.runInBackground = true;
            // The visit is seen through the visitor's own eyes unless the player chooses the shoulder view.
            rig.SetThirdPerson(FilmVisit || PlayerPrefs.GetInt(CameraSetting, 1) != 0);
            ShowCameraLabel(rig.ThirdPerson);
            PrepareWalkTest();
            StoryAwake();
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
            if (demo) demoWait = Time.unscaledTime + 6;
        }

        private void Update()
        {
            MuseumQuality.UpdateResolution();
            ui.Resize();
            if (demo) DemoUpdate();
            if (walkTest) WalkTestUpdate();
            if (!running) { if (MuseumAtmosphere.Memory > 0f || Remembering) MemoryReset(); return; }
            step = Mathf.Min(Time.deltaTime, MaxStep);
            if (!busy) Advance();
            if (currentRoom==0 && !busy && !ui.Modal)
                foreach (var entrance in entrances)
                    if (entrance) entrance.Step(transform.position,step);
            StoryTick(Time.unscaledDeltaTime, ui.Modal);
            MemoryUpdate();
        }

        /// <summary>One frame of a running session: keys, then whichever of ride, guided walk, panorama or free walking is on.</summary>
        private void Advance()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                // The camera's viewfinder is lowered first (Escape and Android's back), as a panel would be closed (photo's request).
                if (ui.Modal) ui.Close(); else if (photoOpen) PhotoLower(); else ShowPause();
            }
            if (controlLocked != wasLocked)
            {
                wasLocked = controlLocked;
                // A scripted moment has no inspection target; when it ends, look for one again at once.
                // The moment directs the visitor's gaze itself, so that is left alone here.
                if (controlLocked) { chosen = null; ui.Interaction(null); ui.SetMarker(null, eyes); }
                else { scan = 0; avatar.LookAt(null); }
            }
            // the three looks of the approved story own the frame as a wave does (MuseumGaze).
            bool walking = wave == null && !gazing && !arrival && !guiding;
            if (walking && !ui.Modal && !controlLocked)
            {
                if (Input.GetKeyDown(KeyCode.V)) ToggleCamera();
                if (Input.GetKeyDown(KeyCode.E)) Interact();
                if (Input.GetKeyDown(KeyCode.Tab)) ShowNotebook();
            }
            if (guiding && !ui.Modal && !controlLocked && !demoPlaying)
            {
                if (Input.GetKeyDown(KeyCode.Space)) GuideToggle();
                if (Input.GetKeyDown(KeyCode.LeftArrow)) GuideAdvance(-1);
                if (Input.GetKeyDown(KeyCode.RightArrow)) GuideAdvance(1);
                if (Input.GetKeyDown(KeyCode.UpArrow)) GuideFaster(1);
                if (Input.GetKeyDown(KeyCode.DownArrow)) GuideFaster(-1);
                // The stick, or a walking key, takes the walk over at once, where the guide has got to.
                bool keys = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.D);
                if (tour && !busy && (keys || ui.Movement.sqrMagnitude > GuideTakeOver * GuideTakeOver)) TakeOverGuide();
            }
            // A key may just have started a jump to another hall; nothing moves until it lands.
            if (busy) return;
            bool modal = ui.Modal;
            bool free = !modal && !controlLocked;
            if (!free)
            {
                // Whatever the look thumb gathered while control was away is dropped, so the view never jumps on return,
                // and a run held hands-free on the stick's mark does not carry on by itself afterwards.
                ui.ReadLook();
                ui.EndHandsFree();
                mouseLook = false;
                keyTurn = 0;
                lookIdle = 0;
                followRate = 0;
            }
            // A guide stays turned to the visitor for as long as their board, their lines or their scene lasts.
            if (modal || ui.DialogueOpen || controlLocked)
            {
                if (engagedGuide) engagedGuide.Engage(true, transform.position);
            }
            else if (engagedGuide)
            {
                engagedGuide.Engage(false, transform.position);
                engagedGuide = null;
            }
            if (wave == null) { if (!gazing) watching = false; }
            else
            {
                if (!modal) UpdateWave();
                if (wave != null) WatchPanorama(free);
                return;
            }
            if (arrival) { RideTram(); return; }
            if (guiding) { UpdateGuide(modal); return; }
            // A mode of the approved story that takes the frame instead of walking (the viewfinder).
            if (questOn) { bool taken = false; QuestFrame(free, ref taken); if (taken) return; }
            Walk(free);
            if (modal) return;
            if (Time.unscaledTime >= scan)
            {
                scan = Time.unscaledTime + .13f;
                FindRoute();
                if (!controlLocked) SelectSite();
            }
            ui.SetMarker(chosen, eyes);
        }

        public void ToggleCamera()
        {
            if (ui.Modal || !running || guiding || arrival || wave != null || gazing || controlLocked) return;
            rig.Toggle();
            ShowCameraLabel(rig.ThirdPerson);
            PlayerPrefs.SetInt(CameraSetting, rig.ThirdPerson ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>Free walking. Without <paramref name="free"/> (a panel or a scripted moment) the body brakes and the view holds.</summary>
        private void Walk(bool free)
        {
            // Inside the carriage there is no room for a shoulder boom between the seats.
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
                lookTurned += Mathf.Abs(view.x);
                stick = ui.Movement;
                stick.x += (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0);
                stick.y += (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
                stick = Vector2.ClampMagnitude(stick, 1);
                // One-thumb steering: a sideways push brings the view round by itself; a look gesture (or a thumb resting on
                // the look pad, or the right mouse button held) takes over at once, and the follow fades back in once it has let go.
                // (review: it followed the touch stick only, so the Mac build and the play-through could not
                // feel it): A and D steer the view round in the shoulder view exactly as a sideways push of the stick does.
                bool looking = view.sqrMagnitude > 1e-6f || ui.Looking || mouseLook;
                lookIdle = looking ? 0f : lookIdle + step;
                float follow = steerAssist && third ? SteerFollow(stick, motor.PlanarSpeed) * Mathf.Clamp01((lookIdle - FollowResume) / FollowFade) : 0f;
                followRate = looking ? 0f : Damped.Toward(followRate, follow, FollowLag, step);
                yaw += followRate * step;
                run = (ui.RunHeld || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && (currentRoom != 0 || stable >= NoRunBefore);
                if (walkTest) WalkTestSteer(ref stick, ref run);
            }
            pitch = Mathf.Clamp(pitch, rig.PitchMin, rig.PitchMax);
            // Space, or the jump button of the play HUD. Not in the carriage.
            if (free && !aboard && (Input.GetKeyDown(KeyCode.Space) | ui.TakeJump())) motor.Jump();
            // Keep the shoulder view on the objective when backing away or
            // looking around while sidestepping. Free forward travel turns into the stick.
            bool strafe = third && (stick.y < -.42f || ((ui.Looking || mouseLook) && stick.y < .45f));
            if (free) motor.Tick(stick, run, yaw, !third || strafe, step);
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
        /// Degrees per second the shoulder view turns by itself for the stick, touch or W A S D (view space, x right, y ahead) while the body
        /// moves at <paramref name="pace"/> m/s: the sideways part of the push (a quarter more, so a push half way round to the
        /// side already counts almost whole) times the turn that walks a curve of FollowRadius, at most FollowMax. Nothing while
        /// the visitor stands, and it dies away as the stick is pulled back, so walking toward the camera never swings it round.
        /// </summary>
        public static float SteerFollow(Vector2 stick, float pace)
        {
            float side = Mathf.Clamp(stick.x * 1.25f, -1f, 1f), back = Mathf.InverseLerp(-.2f, -.7f, stick.y);
            return side * Mathf.Min(pace / FollowRadius * Mathf.Rad2Deg, FollowMax) * (1f - back);
        }

        /// <summary>The animated figure put a foot down. The eye-level guided glide stays silent.</summary>
        private void FigureStepped(int foot)
        {
            if (running && !busy && (!guiding || FigureWalk)) motor.Footfall();
        }

        /// <summary>Where the body is in its two-step cycle: from the figure's animation while it reports, else from distance walked.</summary>
        private float Stride => motor.FigureSteps ? avatar.StridePhase : motor.StridePhase;

        /// <summary>Look input for this frame in degrees: touch drag, right-button mouse drag, and the left and right arrow keys.</summary>
        private Vector2 ReadLook()
        {
            Vector2 view = ui.ReadLook();
            if (Input.GetMouseButtonDown(1)) mouseLook = true;
            if (!Input.GetMouseButton(1)) mouseLook = false;
            // A second finger must never be read as a mouse drag.
            if (mouseLook && Input.touchCount == 0)
                view += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * MouseLook;
            float turn = (Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            keyTurn = Damped.Toward(keyTurn, turn, KeyTurnLag, step);
            if (Mathf.Abs(keyTurn) > .001f) view.x += keyTurn * KeyTurnRate * step;
            return view;
        }

        /// <summary>
        /// The ride in: the visitor stands in the carriage as it brakes, then, once the doors
        /// are open, walks the few steps to them and is handed the controls. The play controls
        /// stay off the screen until then; a ride the story does not stage can be skipped with a tap.
        /// </summary>
        private void RideTram()
        {
            Vector3 displacement = tram ? tram.TravelOffset : Vector3.zero;
            Vector3 place = route.samples[0].Eye - Vector3.up * route.eyeHeight + displacement;
            if (!alighting)
            {
                rideTime += step;
                if (tram && !tram.CanBoard && rideTime > RideSkipAfter && !ui.Modal && !Staged() && Tapped()) tram.SkipArrival();
                Facing(route.samples[TramDoor].Eye + displacement - (place + Vector3.up * route.eyeHeight), out yaw, out pitch);
                motor.Carry(place, Vector3.zero, yaw, false, step);
                if (!tram || tram.CanBoard)
                {
                    alighting = true; alightTime = 0;
                    alightYaw = yaw; alightPitch = pitch;
                    avatar.SetSeated(false);
                }
            }
            else
            {
                // The walk to the door waits behind a panel, so control is never handed over unseen.
                bool held = ui.Modal;
                if (!held) alightTime += step;
                // Cross the threshold before facing the exit. The measured samples carry
                // the real floor drop. Keep the camera level as the feet cross the ramp.
                float rise = Mathf.SmoothStep(0f, 1f, alightTime / StandSeconds);
                float t = Mathf.Clamp01((alightTime - StandSeconds) / CrossSeconds);
                float distance = Mathf.SmoothStep(0, 1, t);
                const int door = MuseumRoute.Threshold, clear = 265;
                float index = Mathf.Lerp(door, clear, distance);
                int i = Mathf.FloorToInt(index);
                Vector3 point = Vector3.Lerp(route.samples[i].Eye, route.samples[i+1].Eye, index-i);
                Vector3 next = Vector3.Lerp(place, point - Vector3.up * route.eyeHeight, rise);
                Vector3 through = route.samples[TramDoor].Eye - route.samples[door].Eye;
                through.y = 0f;
                Facing(through, out float doorYaw, out _);
                Facing(route.PlatformForward, out float pathYaw, out _);
                float turn = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.56f, 1f, t));
                yaw = Mathf.LerpAngle(Mathf.LerpAngle(alightYaw, doorYaw, rise), pathYaw, turn);
                pitch = Mathf.Lerp(alightPitch, 3f, rise);
                Vector3 pace = held || step <= 0 ? Vector3.zero : (next - transform.position) / step;
                motor.Surface = SurfaceAt(0, i);
                motor.Carry(next, pace, yaw, t < .84f, step);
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
            stable = TramDoor;
            motor.Teleport(route.samples[stable].Eye - Vector3.up * (route.eyeHeight - .045f), yaw);
            motor.Surface = SurfaceAt(0, stable);
            body.enabled = true;
            ui.ShowHud(true);
            if (!Staged()) Banner("15 Temmuz", "Peron boyunca ilerle. Müze karşıda, giriş sağda.");
            RefreshObjective();
            StoryArrivalFinished();
        }

        /// <summary>
        /// Ends a ride that something else cut short (a jump to a station, the guided tour): the tram
        /// is put at its stop with the doors open, the visitor is on their feet and the controls return.
        /// </summary>
        private void EndRide()
        {
            arrival = alighting = false;
            if (tram) tram.SkipArrival();
            avatar.SetSeated(false);
            ui.ShowHud(true);
        }

        /// <summary>A fresh tap, click or confirm key this frame. Touches are read directly: they are not mirrored as mouse clicks.</summary>
        private static bool Tapped()
        {
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)) return true;
            for (int i = 0; i < Input.touchCount; i++)
                if (Input.GetTouch(i).phase == TouchPhase.Began) return true;
            return false;
        }

        /// <summary>True when story presentation stages the arrival itself, so the plain banners stay away.</summary>
        private bool Staged() => !tour && !replaying && story != null && story.chapter == Chapter.Arrival;

        private static void Facing(Vector3 direction, out float heading, out float tilt)
        {
            var look = Quaternion.LookRotation(direction.sqrMagnitude > 1e-6f ? direction : Vector3.forward).eulerAngles;
            heading = look.y;
            tilt = Mathf.DeltaAngle(0, look.x);
        }

        // ---- Panorama ----

        /// <summary>
        /// Measures the viewing ring once: its centre, its radius in every direction (from the
        /// samples the route recorded while walking round it) and, for each of the four
        /// neighbourhood views, where on the ring it stands and where it looks.
        /// </summary>
        private void SurveyPanorama()
        {
            var samples = route.samples;
            ringCentre = Vector3.zero;
            foreach (int index in PanoramaViews) ringCentre += samples[index].Eye;
            ringCentre /= PanoramaViews.Length;
            int hall = samples[PanoramaViews[0]].room;
            float inner = float.MaxValue, outer = 0;
            foreach (int index in PanoramaViews)
            {
                float r = Flat(samples[index].Eye - ringCentre).magnitude;
                inner = Mathf.Min(inner, r); outer = Mathf.Max(outer, r);
            }
            var total = new float[RingBins];
            var count = new int[RingBins];
            for (int i = 0; i < samples.Length; i++)
            {
                var sample = samples[i];
                if (sample.room != hall || Mathf.Abs(sample.Eye.y - ringCentre.y) > .05f) continue;
                Vector2 out2 = Flat(sample.Eye - ringCentre);
                float r = out2.magnitude;
                // Only the walkway itself: not the stairs up to it or the way across the middle.
                if (r < inner - .4f || r > outer + .4f) continue;
                int bin = Mathf.FloorToInt(Mathf.Repeat(Mathf.Atan2(out2.x, out2.y) * Mathf.Rad2Deg, 360f) / (360f / RingBins)) % RingBins;
                total[bin] += r; count[bin]++;
            }
            float fallback = (inner + outer) * .5f;
            for (int bin = 0; bin < RingBins; bin++)
            {
                if (count[bin] > 0) { ringRadius[bin] = total[bin] / count[bin]; continue; }
                // A direction the route never crossed takes the radius of its nearest measured neighbours.
                int before = bin, after = bin, reach = 0;
                while (reach < RingBins && count[before] == 0) { before = (before + RingBins - 1) % RingBins; reach++; }
                reach = 0;
                while (reach < RingBins && count[after] == 0) { after = (after + 1) % RingBins; reach++; }
                ringRadius[bin] = count[before] > 0 && count[after] > 0
                    ? (total[before] / count[before] + total[after] / count[after]) * .5f : fallback;
            }
            for (int i = 0; i <= PanoramaViews.Length; i++)
            {
                var view = samples[PanoramaViews[i % PanoramaViews.Length]];
                Vector2 out2 = Flat(view.Eye - ringCentre);
                float azimuth = Mathf.Atan2(out2.x, out2.y) * Mathf.Rad2Deg;
                Facing(view.Look - view.Eye, out float heading, out float tilt);
                // Unwrapped, so walking from one view to the next always takes the short way round.
                ringAzimuth[i] = i == 0 ? azimuth : ringAzimuth[i - 1] + Mathf.DeltaAngle(ringAzimuth[i - 1], azimuth);
                ringYaw[i] = i == 0 ? heading : ringYaw[i - 1] + Mathf.DeltaAngle(ringYaw[i - 1], heading);
                ringTilt[i] = tilt;
            }
        }

        private static Vector2 Flat(Vector3 v) => new(v.x, v.z);

        /// <summary>Where the ring camera stands and looks for a look value (90 per neighbourhood, 0 at the first).</summary>
        private void RingPose(float look, out Vector3 eye, out float heading, out float tilt)
        {
            float f = Mathf.Repeat(look, 360f) / 90f;
            int i = Mathf.Min(3, (int)f);
            float u = f - i;
            float azimuth = Mathf.Lerp(ringAzimuth[i], ringAzimuth[i + 1], u);
            heading = Mathf.Lerp(ringYaw[i], ringYaw[i + 1], u);
            tilt = Mathf.Lerp(ringTilt[i], ringTilt[i + 1], u);
            float slot = Mathf.Repeat(azimuth, 360f) / (360f / RingBins) - .5f;
            int a = Mathf.FloorToInt(slot);
            float radius = Mathf.Lerp(ringRadius[(a + RingBins) % RingBins], ringRadius[(a + 1) % RingBins], slot - a);
            float turn = azimuth * Mathf.Deg2Rad;
            eye = ringCentre + new Vector3(Mathf.Sin(turn), 0, Mathf.Cos(turn)) * radius;
        }

        /// <summary>The look value whose ring position is closest to a point in the hall.</summary>
        private float RingLook(Vector3 point)
        {
            Vector2 out2 = Flat(point - ringCentre);
            float azimuth = Mathf.Atan2(out2.x, out2.y) * Mathf.Rad2Deg;
            for (int i = 0; i < 4; i++)
            {
                float span = ringAzimuth[i + 1] - ringAzimuth[i];
                float along = Mathf.Repeat((azimuth - ringAzimuth[i]) * Mathf.Sign(span), 360f);
                if (along <= Mathf.Abs(span)) return (i + along / Mathf.Max(.01f, Mathf.Abs(span))) * 90f;
            }
            return 0;
        }

        private void WatchPanorama(bool free)
        {
            if (free)
            {
                Vector2 view = ReadLook();
                panoramaLook.x += view.x;
                panoramaLook.y = Mathf.Clamp(panoramaLook.y - view.y, PanoramaUp, PanoramaDown);
                int looked = PanoramaGame.SectorAt(panoramaLook.x);
                if (looked != sector)
                {
                    sector = looked;
                    ui.WaveData(wave, sector);
                }
            }
            motor.Ease(step);
            speed = motor.Velocity;
            avatar.FollowMovement(speed, step);
            panoramaTick = true;
            AimPanorama();
        }

        /// <summary>
        /// Shows the panorama from the viewing ring. <c>panoramaLook.x</c> is where the player wants to
        /// look (90 per neighbourhood); the camera walks round the ring toward it, so choosing another
        /// neighbourhood is a glide along the walkway and dragging pans the whole circle without a cut.
        /// </summary>
        private void AimPanorama()
        {
            bool first = !watching;
            if (first)
            {
                // Start beside the visitor, wherever on the ring the canvas was approached.
                watching = true;
                panoramaShown = new Vector2(RingLook(transform.position), 0);
                panoramaRate = Vector2.zero;
            }
            // Choosing a neighbourhood calls this too; time only passes on the frame loop's own call.
            float seconds = panoramaTick && !first ? step : 0;
            // With reduced motion a chosen neighbourhood is shown at once instead of being travelled to.
            if (rig.ReducedMotion && (first || !panoramaTick))
            {
                panoramaShown = new Vector2(Mathf.Repeat(panoramaLook.x, 360f), panoramaLook.y);
                panoramaRate = Vector2.zero;
            }
            panoramaTick = false;
            panoramaShown.x = Mathf.Repeat(Damped.SpringAngle(panoramaShown.x, panoramaLook.x, ref panoramaRate.x, PanoramaLag, PanoramaRate, seconds), 360f);
            panoramaShown.y = Damped.Spring(panoramaShown.y, panoramaLook.y, ref panoramaRate.y, PanoramaLag, seconds);
            RingPose(panoramaShown.x, out Vector3 eye, out float heading, out float tilt);
            rig.Frame(eye, Quaternion.Euler(tilt + panoramaShown.y, heading, 0), PanoramaFov, seconds);
        }

        /// <summary>Shows the world through the visitor's own eyes, whatever view the player chose.</summary>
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
            // A walking body is set down a little above the floor and settles onto it; a carried one rides the recorded line itself.
            bool carried = guiding || !running;
            motor.Teleport(sample.Eye - Vector3.up * (route.eyeHeight - (carried ? 0f : .045f)), yaw);
            motor.Surface = SurfaceAt(sample.room, stable);
            speed = Vector3.zero; ui.ResetTouch();
            keyTurn = 0; lookIdle = 0; followRate = 0;
            avatar.StopImmediately();
            body.enabled = !carried;
            // Arrive directly in the view this mode uses, so a teleport is never followed by a camera move.
            if (FigureWalk && !rig.ThirdPerson) rig.SetThirdPerson(true);
            rig.ForceEyeView(guiding && !FigureWalk);
            rig.SetGait(0, 0, false);
            rig.Aim(yaw, pitch, 0, true);
        }

        /// <summary>Footfall material by place: 0 stone, 1 carpet, 3 tram floor, 4 pavement.</summary>
        private static int SurfaceAt(int room, int sample) =>
            room == 0 ? (sample < TramFloorEnd ? 3 : 4) : room == 1 ? 4 : room == 8 ? 1 : 0;

        private IEnumerator SetRoom(int room, bool prune)
        {
            yield return LoadRoom(room);
            if (!rooms.ContainsKey(room)) yield break;
            if(room>0)ShowAtrium();
            int previous = currentRoom;
            currentRoom = room;
            rig.SetAisleFraming(room == 8);
            rig.SetOpenAir(room <= 1);
            MuseumAtmosphere.Apply(room, sun, eyes);
            MuseumSound.EnterRoom(room);
            motor.Surface = SurfaceAt(room, stable);
            ui.Location(RoomTitles[room]);
            if (room != previous) StoryRoomEntered(room);
            if (prune)
            {
                int pos = Array.IndexOf(Course, room);
                for (int i = pos - 1; i <= pos + 1; i++)
                    if (i >= 0 && i < Course.Length && !(room==1 && Course[i]==2 && !busy && !guiding))
                        yield return LoadRoom(Course[i]);
                if(room==0 && busy && !Application.isMobilePlatform)yield return LoadRoom(2);
                if(room==0)ParkAtrium();
                if (room == 2 || room == 8) yield return LoadRoom(8);
                bool removed=false;
                while (rooms.Count > 4)
                {
                    int key = -1, farthest = -1, curIdx = Array.LastIndexOf(Course, room);
                    foreach (int k in rooms.Keys)
                    {
                        if (k == room || loading.Contains(k)) continue;
                        int dist = Mathf.Abs(Array.LastIndexOf(Course, k) - curIdx);
                        if (dist > farthest) { farthest = dist; key = k; }
                    }
                    if (key < 0) break;
                    if(key==2)ShowAtrium();
                    var old = rooms[key]; rooms.Remove(key); removed=true;
                    yield return SceneManager.UnloadSceneAsync(old);
                }
                if(removed)sites.RemoveAll(site=>!site);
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
                    var accessList = new List<StationAccess>();
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (!tram) tram = root.GetComponentInChildren<TramArrival>();
                        accessList.AddRange(root.GetComponentsInChildren<StationAccess>());
                    }
                    if (tram) tram.SkipArrival();
                    entrances = accessList.ToArray();
                }
                sites.Clear();
                foreach (var loadedScene in rooms.Values)
                    foreach (var root in loadedScene.GetRootGameObjects())
                        sites.AddRange(root.GetComponentsInChildren<MuseumSite>(false));
                // A hall comes back in its serialized state: gates shut, keepers as generated. Tell it what is true now.
                ApplyGates();
                AnnounceHall(room);
            }
            loading.Remove(room);
        }

        private void Begin(bool isTour, bool automatic = false, bool resume = false, bool fromTram = false)
        {
            if (busy) return;
            if (!isTour && !resume && story != null && story.chapter != Chapter.Complete)
            {
                ui.Panel("YENİ HİKÂYE", "Yeni bir defter?", "Devam eden hikâyenin yerine yeni bir kayıt açılır.");
                ui.Action("Yeni hikâyeye başla", () => { story = null; Begin(false); }, true);
                ui.Action("Vazgeç", ShowMenu);
                return;
            }
            tour = isTour; guiding = automatic; guidePaused = false; wave = null;
            // The news of a wave won in an earlier session must not head the first briefing of this one (lives' seam request).
            waveNews = "";
            if (!isTour && (!resume || story == null))
            {
                story = Journey.New();
                stable = 0;
                if (questOn) QuestBegan();
                Save();
            }
            if (!isTour && resume && story.chapter == Chapter.Complete)
            {
                ShowCredits();
                return;
            }
            int start = resume && !isTour ? story.checkpoint : 0;
            // a free tour is the museum itself, so it starts at the courtyard and not with the tram ride.
            // the review walk (-antep-walk) still starts on the tram, so it proves the tram exit,
            // the station ramp and the canal edge too.
            if (isTour && !automatic && !walkTest && !fromTram) start = TourStart;
            if (questOn && !isTour) QuestResume(ref start);
            StartCoroutine(StartSession(start));
        }

        private IEnumerator StartSession(int index)
        {
            index = GateClamp(Mathf.Clamp(index, 0, route.samples.Length - 1));
            // A visit that begins at the very start begins on the tram, and the ride has no controls to show.
            bool ride = index == 0 && !guiding;
            running = true; busy = true; ui.Dismiss(); ui.ShowHud(!ride);
            // The title screen holds a framed view of the station; play takes the camera back.
            if (rig.InCinematic) rig.Release(0);
            arrival = alighting = watching = gazing = false;
            gazeAim = -1;
            roomVotes = 0;
            ui.Sprint(false);
            steerAssist = PlayerPrefs.GetInt(AssistSetting, 1) != 0;
            Choose(null);
            avatar.LookAt(null);
            ui.GuidePause(guidePaused);
            int room = route.samples[index].room;
            yield return StreamSettled();
            yield return SetRoom(room, true);
            // Story, tour and replay disagree about the gates; halls stay loaded between sessions.
            ApplyGates();
            // ... and about the lids of the stone room's boxes (finale's request: a tour after the finale shuts them).
            try { BoxesLoaded(room); } catch (Exception e) { Debug.LogException(e); }
            SetFromSample(index);
            SeekGuide(index);
            ui.SetGuide(guiding);
            ui.GuideSpeed(GuideSpeeds[guideSpeed]);
            ui.TourMap(tour);
            busy = false;
            if (ride && tram)
            {
                body.enabled = false; arrival = true; rideTime = 0;
                tram.RestartRide(); tram.PlayArrival();
                RideTram();
                // The ride begins inside the carriage, already through the visitor's eyes.
                rig.Aim(yaw, pitch, 0, true);
                if (!Staged()) Banner("15 Temmuz • Gaziantep", "Tramvay istasyona yaklaşıyor.");
            }
            else
            {
                if (ride) ui.ShowHud(true);
                if (!guiding) Banner(RoomTitles[room], tour ? "Serbest müze gezisine hoş geldin." : "Defterin hikâyesine dönüyorsun.");
            }
            RefreshObjective();
            StorySessionStarted(tour, stable);
        }

        /// <summary>Puts the guided walk's dolly at a route sample, at rest.</summary>
        private void SeekGuide(int index)
        {
            // The walk always needs a sample ahead of it.
            guideSample = guideTrail = Mathf.Clamp(index, 0, route.samples.Length - 2);
            guideTime = route.samples[guideSample].t;
            guideShown = routeLength[guideSample];
            guideRate = 0;
            guideLook = Vector2.zero;
            guideHandOver = false;
        }

        private void FindRoute()
        {
            Vector3 feet=transform.position;
            Vector3 eye = feet + Vector3.up * route.eyeHeight;
            float distance = 6f * 6f; int nearest = -1;
            bool held = GatesHold;
            int ix=Mathf.FloorToInt(eye.x/6f), iz=Mathf.FloorToInt(eye.z/6f);
            for (int x=ix-1; x<=ix+1; x++) for (int z=iz-1; z<=iz+1; z++)
            {
                if (!routeGrid.TryGetValue((x,z),out var bucket)) continue;
                foreach (int i in bucket)
                {
                    // The nearest sample is measured through walls: one beyond a closed gate must never be chosen.
                    var s=route.samples[i];
                    if(!AccessibleSample(currentRoom,feet,s.room,i))continue;
                    if(held && s.room>1 && Quest.Behind(story.gates,i))continue;
                    float d=(s.Eye-eye).sqrMagnitude;
                    if (d < distance) { distance=d; nearest=i; }
                }
            }
            if (nearest < 0) { roomVotes=0; votedRoom=-1; return; }
            stable = nearest;
            int room = route.samples[stable].room;
            motor.Surface = SurfaceAt(room, stable);
            // Standing in a doorway must not flip the hall, its light and its sound back and forth.
            if (room == currentRoom) roomVotes = 0;
            else if (room != votedRoom) { votedRoom = room; roomVotes = 1; }
            else if (roomVotes < RoomScans) roomVotes++;
            if (room != currentRoom && roomVotes >= RoomScans && !busy && !streaming && loading.Count == 0)
                StartCoroutine(ChangeRoom(room));
            int next = Mathf.Min(stable + (stable < 2900 ? 150 : 90), route.samples.Length - 1);
            int nearby = route.samples[next].room;
            bool onStreet=currentRoom==0 || currentRoom==1 && feet.z>12;
            if (currentRoom==1 && !onStreet && !rooms.ContainsKey(2) && !loading.Contains(2)) StartCoroutine(LoadRoom(2));
            if ((!onStreet || nearby<=1) && !rooms.ContainsKey(nearby) && !loading.Contains(nearby)) StartCoroutine(LoadRoom(nearby));
            // Do not write a gallery checkpoint just because its route runs below a plaza.
            if (!tour && room==currentRoom && motor.Grounded && distance < 4 && Time.unscaledTime > checkpointTimer)
            {
                checkpointTimer = Time.unscaledTime + 16;
                story.checkpoint = stable; Save();
            }
        }

        private IEnumerator ChangeRoom(int next)
        {
            streaming = true;
            yield return SetRoom(next,true);
            streaming = false;
        }

        /// <summary>
        /// Waits for a doorway change that is still opening and closing halls, so a jump never
        /// has the hall it lands in closed underneath it. The wait is bounded: a jump must always land.
        /// </summary>
        private IEnumerator StreamSettled()
        {
            for (float limit = Time.unscaledTime + StreamPatience; streaming && Time.unscaledTime < limit;) yield return null;
        }

        /// <summary>Playback that shows the figure walking the route, rather than the route through its eyes.</summary>
        private bool FigureWalk => guiding && demoPlaying && showcaseThird;

        /// <summary>
        /// The guided walk: the visitor is carried along the recorded route. Normally the view is the
        /// recorded eye; third-person playback walks the figure along the same line at walking pace.
        /// The recording jumps between standing and full speed, so the dolly follows its place on the
        /// line through a spring: it never leaves the recorded path, but it sets off and stops gently.
        /// </summary>
        private void UpdateGuide(bool held)
        {
            bool figure = FigureWalk;
            float pace = figure ? ShowcasePace : GuidePace * (guideHandOver ? HandOverSpeed : GuideSpeeds[guideSpeed]);
            if (FilmVisit && figure && currentRoom == 0)
            {
                // Show the transition into and out of the new running stride in
                // the long open middle stretch. The reference path is 1.8 m/s.
                float run = Mathf.SmoothStep(0,1,Mathf.InverseLerp(1175,1260,guideSample)) *
                            Mathf.SmoothStep(0,1,Mathf.InverseLerp(1790,1700,guideSample));
                pace = Mathf.Lerp(VisitorMotor.WalkSpeed, VisitorMotor.RunSpeed, run) / 1.8f;
            }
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
                    if (tour && !demoPlaying) Banner("Tur tamamlandı", "Salonları dilediğin gibi dolaşmak için “Serbest gez”e dokun.");
                }
            }
            while (guideSample < last - 1 && samples[guideSample + 1].t <= guideTime)
            {
                // The dolly has no body: in a story session it stops at the stand of a closed gate by rule.
                if (GatesHold && Quest.Allowed(story.gates, guideSample + 1) != guideSample + 1)
                {
                    guideTime = samples[guideSample].t;
                    if (!guidePaused) { guidePaused = true; ui.GuidePause(true); }
                    break;
                }
                guideSample++;
            }
            var a = samples[guideSample]; var b = samples[guideSample + 1];
            if (!rooms.ContainsKey(a.room)) { guideTime = a.t; if (!streaming && !loading.Contains(a.room)) StartCoroutine(ChangeRoom(a.room)); return; }
            if (a.room != currentRoom && !streaming && loading.Count == 0) StartCoroutine(ChangeRoom(a.room));
            // the halls ahead are asked for the same 6.75 s of the ride ahead at every speed (at 3x
            // a fixed 135 samples left 1.7 s for hall 3's 42 MiB, and the ride stood at the doorway until it had loaded).
            int ahead = Mathf.CeilToInt(GuideLookAhead * (figure ? 1f : pace / GuidePace));
            for (int reach = GuideLookAhead; reach < ahead + GuideLookAhead; reach += GuideLookAhead)
            {
                int next = samples[Mathf.Min(guideSample + Mathf.Min(reach, ahead), last)].room;
                if (!rooms.ContainsKey(next) && !loading.Contains(next)) StartCoroutine(LoadRoom(next));
            }
            float t = Mathf.InverseLerp(a.t, b.t, guideTime);
            stable = guideSample;

            // Where the recording is along the line, and where the dolly has got to behind it.
            float along = Mathf.Lerp(routeLength[guideSample], routeLength[guideSample + 1], t);
            guideShown = Damped.Spring(guideShown, along, ref guideRate, GuideGlideLag, step);
            while (guideTrail < last - 1 && routeLength[guideTrail + 1] <= guideShown) guideTrail++;
            while (guideTrail > 0 && routeLength[guideTrail] > guideShown) guideTrail--;
            var from = samples[guideTrail]; var to = samples[guideTrail + 1];
            float span = routeLength[guideTrail + 1] - routeLength[guideTrail];
            bool level = span < 1e-4f;
            // The eye sits exactly on the recorded line, so stairs and ramps are followed as they were measured.
            Vector3 eye = level ? from.Eye : Vector3.Lerp(from.Eye, to.Eye, Mathf.Clamp01((guideShown - routeLength[guideTrail]) / span));
            Vector3 travel = level ? Vector3.zero : (to.Eye - from.Eye) * (guideRate / span);

            Vector3 gaze = Vector3.Lerp(a.Look, b.Look, t) - Vector3.Lerp(a.Eye, b.Eye, t);
            if (gaze.sqrMagnitude > .001f)
            {
                // The recorded look changes in small steps from sample to sample; ease across them.
                Facing(gaze, out float heading, out float tilt);
                float share = Damped.Share(GuideAimLag, step);
                yaw = Mathf.LerpAngle(yaw, heading, share);
                pitch = Mathf.Lerp(pitch, tilt, share);
            }
            motor.Carry(eye - Vector3.up * route.eyeHeight, travel, yaw, figure, step);
            motor.Surface = SurfaceAt(from.room, guideTrail);
            speed = motor.Velocity;
            avatar.FollowMovement(speed, step);
            rig.SetGait(figure ? motor.PlanarSpeed : 0, Stride, figure && motor.PlanarSpeed > VisitorMotor.JogSpeed);
            if (figure)
            {
                if (!rig.ThirdPerson) rig.SetThirdPerson(true);
                bool platformLook = FilmVisit && guideTrail >= 393 && guideTrail < 747;
                rig.ForceEyeView(platformLook);
                // A level recorded look would hide the floor ahead of the figure: tip the camera down,
                // less and less as the recording itself looks up or down.
                float pan = 0f;
                if (FilmVisit && currentRoom == 0)
                {
                    // A smooth look across the tracks at the garden, then down the street.
                    float Glance(float start, float near, float far, float end) =>
                        Mathf.SmoothStep(0,1,Mathf.InverseLerp(start,near,guideTrail)) *
                        Mathf.SmoothStep(0,1,Mathf.InverseLerp(end,far,guideTrail));
                    pan = -74f * Glance(418,486,533,604) + 14f * Glance(604,632,654,692) - 15f * Glance(708,800,1045,1180)
                        + 18f * Glance(2050,2280,2520,2690);
                }
                rig.Aim(yaw + pan, Mathf.Lerp(FilmVisit ? 6f : FigureTilt, pitch, Mathf.InverseLerp(4f, 16f, Mathf.Abs(pitch))), step);
            }
            else
            {
                // The ride carries the body; the look thumb (or the right mouse button) turns the head, which eases back to the
                // recorded look once it lets go.
                if (!held && !demoPlaying) GuideHead();
                rig.ForceEyeView(true);
                rig.Aim(yaw + guideLook.x, Mathf.Clamp(pitch + guideLook.y, rig.PitchMin, rig.PitchMax), step);
            }
            if (demoPlaying) ShowCameraLabel(figure && !(FilmVisit && guideTrail >= 393 && guideTrail < 747));
            // The stick took the ride over inside the carriage: the walk is handed over once the dolly stands at the open doors.
            if (guideHandOver && guideSample >= TramStand && guideTrail >= 258) { StepOffGuide(true); return; }
            if (held) return;
            if (Time.unscaledTime > scan)
            {
                scan = Time.unscaledTime + .16f;
                if (!controlLocked) SelectSite();
            }
            ui.SetMarker(chosen, eyes);
        }

        public void GuideToggle() { guidePaused = !guidePaused; ui.GuidePause(guidePaused); }

        /// <summary>The guided ride's speed: the next of GuideSpeeds (the bar's button goes round them; Up and Down step).</summary>
        public void GuideFaster(int offset)
        {
            guideSpeed = offset == 0 ? (guideSpeed + 1) % GuideSpeeds.Length : Mathf.Clamp(guideSpeed + offset, 0, GuideSpeeds.Length - 1);
            ui.GuideSpeed(GuideSpeeds[guideSpeed]);
        }

        /// <summary>One frame of the head turn during the guided ride: the look gesture of this frame, or the ease back.</summary>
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
        /// <summary>Tour only: hands the walk to the guide, or takes it back.</summary>
        public void SwitchTour()
        {
            if (!tour || !running || busy || ui.Modal || wave != null) return;
            if (arrival) EndRide();
            guidePaused = false;
            ui.GuidePause(false);
            if (!guiding)
            {
                // The visitor may be standing well off the recorded route: joining it is a jump, made through ink.
                guiding = true;
                ui.SetGuide(true);
                Jump(stable);
                return;
            }
            if (guideSample < TramStand) { TakeOverGuide(); return; }
            StepOffGuide(false);
        }

        /// <summary>
        /// The stick or a walking key during the guided ride: the walk is the player's from where the guide has got to. REPAIR
        /// 25 Nov 2026 (review: taken over among the tram's seats, the visitor could stand stuck between them; from #120 the walk
        /// out stopped at #170): inside the carriage the ride first hurries on to the open doors, then hands the walk over with
        /// the thumb still on the stick.
        /// </summary>
        private void TakeOverGuide()
        {
            if (guideSample >= TramStand && guideTrail >= 258) { StepOffGuide(true); return; }
            guideHandOver = true;
            if (guidePaused) GuideToggle();
        }

        /// <summary>
        /// Stepping off the dolly moves nothing: the visitor stands where the guide left them, facing where the head was turned,
        /// and the view glides from the recorded eye to the one the player prefers. <paramref name="keepThumb"/>: the stick took
        /// the walk over, so the thumb on it keeps walking instead of being let go.
        /// </summary>
        private void StepOffGuide(bool keepThumb)
        {
            if (!guiding) return;
            guiding = false;
            guideHandOver = false;
            guidePaused = false;
            ui.GuidePause(false);
            ui.SetGuide(false);
            if (!keepThumb) ui.ResetTouch();
            if (guideSample >= TramStand && guideSample <= 370)
            {
                Facing(route.PlatformForward, out yaw, out _);
                pitch = 3f;
            }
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

        public void Restore()
        {
            int intended = Mathf.Clamp(stable, 0, route.samples.Length - 1);
            if (!tour && story != null && intended == 0) intended = story.checkpoint;
            Jump(intended);
        }

        public void Jump(int index)
        {
            if (busy) return;
            StartCoroutine(JumpRoutine(index));
        }

        private IEnumerator JumpRoutine(int index)
        {
            busy = true;
            if (arrival) EndRide();
            body.enabled = false; ui.ResetTouch();
            index = GateClamp(Mathf.Clamp(index, 0, route.samples.Length - 1));
            int prior = stable; int room = route.samples[index].room;
            ui.Dismiss();
            // A jump is a cut. It is made behind ink, which also covers the moment a hall takes to open.
            ui.Fade(1, JumpDip);
            for (float dark = Time.unscaledTime + JumpDip; Time.unscaledTime < dark;) yield return null;
            yield return StreamSettled();
            yield return SetRoom(room, true);
            if (!rooms.ContainsKey(room)) index = prior;
            ApplyGates();
            SetFromSample(index);
            SeekGuide(index);
            roomVotes = 0;
            busy = false;
            scan = 0;
            RefreshObjective();
            if (!tour && story != null) Save();
            ui.Fade(0, JumpRise);
        }

        /// <summary>
        /// Picks the inspection point the action button offers. The current choice is sticky: it keeps
        /// a wider reach, outranks close rivals and is held for a moment, so the button never flickers
        /// between two points or blinks at the edge of range.
        /// </summary>
        private void SelectSite()
        {
            if (currentRoom==0 && !guiding && !arrival && !controlLocked)
                foreach(var entrance in entrances)
                    if (entrance && entrance.CanTap(transform.position))
                    {
                        Choose(null);
                        offeredReader=entrance;
                        ui.Interaction("Kartını okut");
                        return;
                    }
            MuseumSite best = null; float bestRank = float.PositiveInfinity;
            bool kept = false;
            Vector3 eye = transform.position + Vector3.up * 1.55f;
            Vector3 gaze = Quaternion.Euler(pitch, yaw, 0) * Vector3.forward;
            for (int i = 0; i < sites.Count; i++)
            {
                var candidate = sites[i];
                if (!candidate || candidate.room != currentRoom || !Available(candidate)) continue;
                bool held = candidate == chosen;
                Vector3 d = candidate.Point - eye;
                // Vertical floor rejection: never target exhibits or keepers on an upper mezzanine
                // through a floor slab. Heights used to count for 40 % only, which put a site
                // 4.2 m overhead within reach; a site more than a body's height above or below the eyes is on another floor.
                if (Mathf.Abs(d.y) > 2.6f) continue;
                d.y *= .4f;
                float dist = d.sqrMagnitude;
                float reach = held ? ReleaseRange : ReachRange;
                if (dist > reach * reach) continue;
                float dot = Vector3.Dot(gaze, d.normalized);
                float rank = dist - (candidate.action != SiteAction.Exhibit ? 6 : 0) - Mathf.Max(0, dot) * 3;
                if (held) { rank -= HoldBonus; kept = true; }
                if (rank < bestRank) { best = candidate; bestRank = rank; }
            }
            if (kept && best != chosen && Time.unscaledTime < chosenSince + HoldSeconds) best = chosen;
            Choose(best);
        }

        private void Choose(MuseumSite site)
        {
            offeredReader=null;
            if (site != chosen)
            {
                chosen = site;
                chosenSince = Time.unscaledTime;
                // The visitor glances at what can be inspected.
                if (!controlLocked) avatar.LookAt(site ? site.Point : (Vector3?)null);
            }
            string label = chosen ? chosen.title : null;
            if (chosen && questOn) QuestSiteLabel(chosen, ref label);
            ui.Interaction(label);
            if (!chosen) ui.SetMarker(null, eyes);
        }

        private bool Available(MuseumSite s)
        {
            // Nothing is offered through a rope: a site whose standing point lies beyond a closed gate waits.
            if (GatesHold && s.sample >= 0 && Quest.Behind(story.gates, s.sample)) return false;
            if (s.action == SiteAction.Exhibit) return true;
            if (tour || story == null) return false;
            if (questOn) { bool open = false; QuestAvailable(s, ref open); return open; }
            return s.action switch
            {
                SiteAction.Diary => story.chapter == Chapter.Diary,
                SiteAction.Clue => story.chapter == Chapter.Voices && (story.clues & (1 << s.number)) == 0,
                SiteAction.Map => story.chapter == Chapter.Map,
                SiteAction.Water => story.chapter == Chapter.Water,
                SiteAction.Telegram => story.chapter == Chapter.Telegram,
                SiteAction.Supply => story.chapter == Chapter.Supply && (story.supply & (1 << s.number)) == 0,
                SiteAction.Panorama => story.chapter == Chapter.Panorama || story.chapter == Chapter.Farewell,
                _ => false
            };
        }

        public void Interact()
        {
            if (!running || ui.Modal || busy || arrival || wave != null || controlLocked) return;
            if (offeredReader && !guiding && currentRoom==0 && offeredReader.Tap(transform.position))
            {
                offeredReader=null;
                ui.Interaction(null);
                ui.Hint("Kart okundu. Geçebilirsin.",1.8f);
                return;
            }
            if (!chosen) return;
            engagedGuide = chosen.guide;
            OpenSite(chosen);
        }

        /// <summary>Keeps the camera button's label in step with the view actually shown.</summary>
        private void ShowCameraLabel(bool third)
        {
            if (labelKnown && labelThird == third) return;
            labelKnown = true; labelThird = third;
            ui.CameraLabel(third);
        }

        public void Banner(string title, string note) => ui.Banner(title, note);
        private void Save()
        {
            if (tour || story == null || demo || replaying) return;
            story.checkpoint = stable;
            if (!journal.Write(story)) Banner("Kayıt yapılamadı", "Önceki kayıt korunuyor.");
        }
        private void OnApplicationPause(bool stop)
        {
            if (!stop || !running) return;
            ui.ResetTouch();
            mouseLook = false; keyTurn = 0;
            Save();
            if (questOn) QuestBackground();
            // Nobody should come back to the middle of a wave with the clock already running.
            if (wave != null && !busy && !demo && !ui.Modal) ShowPause();
        }

        private void OnApplicationFocus(bool active)
        {
            if (active || !running) return;
            ui.ResetTouch(); mouseLook = false; keyTurn = 0;
            // on Android the notification shade or a call banner takes the focus without pausing the
            // app, so the 50 s and 45 s clocks would run on under it. QuestBackground stops a running clock behind the pause
            // panel (it does nothing with no clock, with a panel up or inside a scene, and waits for a jump to land).
            if (Application.isMobilePlatform && questOn) QuestBackground();
        }
        private void OnApplicationQuit() { if (running) Save(); }
        private void OnDestroy() { if (avatar) avatar.Footfall -= FigureStepped; }
    }
}
