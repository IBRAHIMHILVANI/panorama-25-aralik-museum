using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace AntepMuseum
{
    /// <summary>
    /// The visitor's view. In third person it is a shoulder camera on a damped
    /// boom that slides in when something solid is behind the visitor and eases
    /// back out afterwards; when it comes too close the figure fades away rather
    /// than filling the screen. In first person it sits at eye height with a light
    /// walking sway. Switching between the two, borrowing the view for a staged
    /// viewpoint and framed story shots are all blends, never cuts.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class VisitorCamera : MonoBehaviour
    {
        [SerializeField] private Transform visitor;
        [SerializeField] private Renderer[] avatar;

        // ---- Heights and limits ----
        private const float EyeHeight = 1.65f;          // first-person eye above the soles; matches the recorded route
        // Over-the-shoulder third-person framing offsets calibrated for museum hall proportions.
        // camera numbers; what is known is that its third-person lens is locked and narrower than ours was (players
        // match it with 80 degrees across, which is 50.5 degrees of height on a 16:9 screen) and that the camera rides
        // over the right shoulder with the figure left of the middle and cut near the ankles. The framing below was
        // set from that and from review shots (Tools: PeopleCapture -peopleOnly visitor -peopleFramings …):
        // with the look 5 degrees down the figure fills 65% of the screen's height indoors (it was 56%) and 59% under
        // the sky (it was 43%), and stands at 40% of a phone's width (it was 43 to 44%).
        // Before: pivot 1.50, tilt 7, Hall (2.55, .40, .14, 58), OpenAir (3.20, .48, .18, 60).
        private const float PivotHeight = 1.55f;        // the boom swings around the shoulders
        private const float ThirdPitchMin = -30f, ThirdPitchMax = 58f;
        private const float ShoulderTilt = 5f;          // the shoulder camera looks this far below the aim, so the floor ahead stays in frame
        private const float FirstPitchMin = -72f, FirstPitchMax = 76f;
        private const float MaxStep = 1f / 15f;         // longest frame the dampers are asked to bridge

        // ---- Third-person framing: boom length, shoulder offset to the right and upward, field of view ----
        private static readonly Framing Hall = new(2.50f, .50f, .10f, 52f);
        private static readonly Framing OpenAir = new(2.70f, .54f, .12f, 53f);
        private static readonly Framing Aisle = new(1.90f, .06f, .42f, 62f);     // centred and higher between seat rows
        private const float FramingBlend = .6f;         // seconds to change from one framing to another

        // ---- Damping, seconds ----
        private const float AimLag = .02f;              // takes the grain out of mouse and key look; touch arrives already smoothed
        private const float FollowLag = .07f;           // the boom trails the visitor across the floor …
        private const float RiseLag = .16f;             // … and more softly up kerbs and stairs
        private const float FollowLimit = .6f;          // never further behind than this, metres
        private const float EyeRiseLag = .09f;          // first-person eye over kerbs and steps
        private const float ModeBlend = .40f;           // first person to third person and back
        private const float StageBlend = .50f;          // into and out of a borrowed viewpoint
        private const float KickLag = .30f;             // field of view widening when a run starts

        // ---- Boom against the scenery ----
        private const float ProbeRadius = .20f;         // wider than the near plane's corner, so walls never clip
        private const float MinDistance = .25f;
        private const float PullInLag = .05f;           // slides in this quickly …
        private const float PullInSlack = .08f;         // … and is never further than this past the clear length
        private const float EaseOutDelay = .25f;        // waits before backing out again
        private const float EaseOutLag = .40f;
        private const float SideEaseLag = .25f;         // the shoulder offset returning after a squeeze
        private const float HideBelow = .75f, ShowAbove = .95f;   // camera to body distance at which the figure goes and returns
        private const float FadeTime = .16f;
        private const float SlenderWidth = .4f;         // posts and poles narrower than this never pull the camera in
        // Hidden walk helpers the boom passes through: keep-out zones in front of paintings, the site's
        // boundary walls and tree trunks. Every other hidden shape stands in for something visible
        // (floors, ramps, seats, walls) and stops the camera like the real thing. Rails and poles pass too.
        private static readonly string[] PassThrough = { "NAV_Painting_Barrier", "NAV_Boundary_Site", "NAV_Tree_", "Handrail", "Pole" };

        // ---- Fields of view and walking sway ----
        private const float FirstFov = 66f;
        // Fields of view are vertical and tuned for 16:9. On a squarer screen (tablets) the view is
        // widened so the same breadth of hall stays in frame, up to a limit that keeps edges undistorted.
        private const float TunedAspect = 16f / 9f, WidestFov = 76f;
        private const float RunKickFirst = 4f, RunKickThird = 5f;
        private const float BobLag = .15f;
        private const float BobLiftWalk = .016f, BobLiftRun = .030f;      // metres, twice per stride
        private const float BobDriftWalk = .008f, BobDriftRun = .013f;    // metres, side to side once per stride
        private const float BobRollWalk = .35f, BobRollRun = .70f;        // degrees
        private const string ReduceMotion = "antep-reduce-motion";

        private readonly struct Framing
        {
            public readonly float distance, side, rise, fov;
            public Framing(float distance, float side, float rise, float fov)
            { this.distance = distance; this.side = side; this.rise = rise; this.fov = fov; }
            public static Framing Lerp(in Framing a, in Framing b, float t) =>
                new(Mathf.Lerp(a.distance, b.distance, t), Mathf.Lerp(a.side, b.side, t), Mathf.Lerp(a.rise, b.rise, t), Mathf.Lerp(a.fov, b.fov, t));
        }

        private Camera view;
        private bool thirdPerson, eyeOnly, narrowAisle, openAir, settled, reduceMotion;
        private float comfortCheck;

        // Gameplay rig
        private float mode, aisle, open, aimYaw, aimPitch, eyeRise, eyeRiseRate;
        private Vector3 follow, followRate;
        private float distance, distanceRate, sinceBlocked, side, kick, kickRate, bob;
        private float gaitSpeed, gaitPhase;
        private bool gaitRunning;
        private Vector3 rigPosition;
        private Quaternion rigRotation = Quaternion.identity;
        private float rigFov = FirstFov;

        // Borrowed viewpoint
        private Vector3 stagePosition;
        private Quaternion stageRotation = Quaternion.identity;
        private float stageFov, stage;

        // Story shot
        private Vector3 shotFromPosition, shotPosition;
        private Quaternion shotFromRotation = Quaternion.identity, shotRotation = Quaternion.identity;
        private float shotFromFov, shotFov, shotProgress, shotSeconds, shotWeight, releaseSeconds;

        // Impulse
        private float shakeStrength, shakeSeconds, shakeLeft;

        // Scenery probe
        // Room for every shape a sweep can touch in the densest hall: an overfull buffer would drop hits at random.
        private readonly RaycastHit[] hits = new RaycastHit[32];
        private readonly Dictionary<Collider, bool> seen = new();
        private int sceneryLayers;

        // Figure
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private bool figureWanted = true, fadePrepared, fadePossible;
        private float figureShown = 1f;
        private int figureState = Solid;
        private const int Hidden = 0, Fading = 1, Solid = 2;
        private ShadowCastingMode[] casting;
        private Material[][] solidSkins, fadeSkins;
        private Color[][] fadeColors;

        /// <summary>
        /// The shoulder framing in numbers, for the editor's review shots: boom length, the offset to the right and
        /// upward, the lens, the pivot's height above the soles and how far the camera looks below the aim.
        /// </summary>
        public static void Shoulder(bool underSky, out float boom, out float right, out float up, out float lens, out float pivot, out float tilt)
        {
            Framing framing = underSky ? OpenAir : Hall;
            boom = framing.distance; right = framing.side; up = framing.rise; lens = framing.fov;
            pivot = PivotHeight; tilt = ShoulderTilt;
        }

        /// <summary>The player's chosen view. A forced eye view or a story shot does not change it.</summary>
        public bool ThirdPerson => thirdPerson;
        /// <summary>Lowest and highest pitch the current view accepts, in degrees (negative looks up).</summary>
        public float PitchMin => thirdPerson && !eyeOnly ? ThirdPitchMin : FirstPitchMin;
        public float PitchMax => thirdPerson && !eyeOnly ? ThirdPitchMax : FirstPitchMax;
        /// <summary>False while the figure is hidden because the camera is inside or right beside it.</summary>
        public bool AvatarVisible => figureWanted;
        /// <summary>True when the player asked for reduced motion: no sway, kick or tremor, and borrowed viewpoints cut instead of gliding.</summary>
        public bool ReducedMotion => reduceMotion;

        public void Configure(Transform visitorRoot, Renderer[] appearance)
        {
            visitor = visitorRoot;
            avatar = appearance;
        }

        private void Awake()
        {
            view = GetComponent<Camera>();
            // The visitor and its figure live on Ignore Raycast, so the boom only meets the museum.
            sceneryLayers = Physics.DefaultRaycastLayers;
        }

        public void Toggle() => SetThirdPerson(!thirdPerson);

        /// <summary>Chooses the view; the camera glides between the eye and the shoulder.</summary>
        public void SetThirdPerson(bool enabled) => thirdPerson = enabled;

        /// <summary>Centred, higher and closer framing for walking between rows of seats.</summary>
        public void SetAisleFraming(bool enabled) => narrowAisle = enabled;

        /// <summary>Longer boom under the open sky.</summary>
        public void SetOpenAir(bool enabled) => openAir = enabled;

        /// <summary>
        /// Looks through the visitor's eyes whatever view the player chose (tram ride,
        /// guided walk). Turning it off glides back to the chosen view.
        /// </summary>
        public void ForceEyeView(bool enabled) => eyeOnly = enabled;

        /// <summary>
        /// How the body is moving this frame: ground speed in m/s, the position inside the
        /// two-step cycle (0 … 1, a foot lands at 0 and 0.5) and whether it is running.
        /// Drives the walking sway of the eye view and the wider field of view of a run.
        /// </summary>
        public void SetGait(float planarSpeed, float stridePhase, bool running)
        {
            gaitSpeed = planarSpeed;
            gaitPhase = stridePhase;
            gaitRunning = running;
        }

        /// <summary>
        /// One frame of the gameplay view. <paramref name="yaw"/> and <paramref name="pitch"/> are where the
        /// player is looking, <paramref name="seconds"/> the frame time; <paramref name="snap"/> places the
        /// camera at once (after a teleport) instead of easing.
        /// </summary>
        public void Aim(float yaw, float pitch, float seconds, bool snap = false)
        {
            if (!visitor)
                return;
            if (!view)
            {
                view = GetComponent<Camera>();
                sceneryLayers = Physics.DefaultRaycastLayers;
            }
            float dt = Mathf.Clamp(seconds, 0f, MaxStep);
            if (!settled) { snap = true; settled = true; }
            Comfort();

            bool third = thirdPerson && !eyeOnly;
            pitch = Mathf.Clamp(pitch, PitchMin, PitchMax);
            Vector3 feet = visitor.position;
            if (snap)
            {
                aimYaw = yaw; aimPitch = pitch;
                follow = feet; followRate = Vector3.zero;
                eyeRise = feet.y; eyeRiseRate = 0f;
                mode = third ? 1f : 0f;
                aisle = narrowAisle ? 1f : 0f;
                open = openAir ? 1f : 0f;
                kick = kickRate = 0f;
                bob = 0f;
            }
            else
            {
                float share = Damped.Share(AimLag, dt);
                aimYaw = Mathf.LerpAngle(aimYaw, yaw, share);
                aimPitch = Mathf.Lerp(aimPitch, pitch, share);
                follow.x = Damped.Spring(follow.x, feet.x, ref followRate.x, FollowLag, dt);
                follow.z = Damped.Spring(follow.z, feet.z, ref followRate.z, FollowLag, dt);
                follow.y = Damped.Spring(follow.y, feet.y, ref followRate.y, RiseLag, dt);
                Vector3 behind = follow - feet;
                if (behind.sqrMagnitude > FollowLimit * FollowLimit) follow = feet + behind.normalized * FollowLimit;
                eyeRise = Mathf.Clamp(Damped.Spring(eyeRise, feet.y, ref eyeRiseRate, EyeRiseLag, dt), feet.y - .4f, feet.y + .4f);
                mode = Mathf.MoveTowards(mode, third ? 1f : 0f, dt / ModeBlend);
                aisle = Mathf.MoveTowards(aisle, narrowAisle ? 1f : 0f, dt / FramingBlend);
                open = Mathf.MoveTowards(open, openAir ? 1f : 0f, dt / FramingBlend);
            }
            float shoulderView = Smooth(mode);
            Quaternion aim = Quaternion.Euler(aimPitch, aimYaw, 0f);
            Framing framing = Framing.Lerp(Framing.Lerp(Hall, OpenAir, Smooth(open)), Aisle, Smooth(aisle));

            // Eye view: exactly over the feet, so sidesteps never lag, with a soft rise over steps.
            float sway = reduceMotion ? 0f : Mathf.Clamp01(gaitSpeed / VisitorMotor.WalkSpeed) * (1f - shoulderView);
            bob = snap ? sway : Damped.Toward(bob, sway, BobLag, dt);
            float hurry = Mathf.InverseLerp(VisitorMotor.WalkSpeed, VisitorMotor.RunSpeed, gaitSpeed);
            float cycle = gaitPhase * Mathf.PI * 2f;
            // The head is lowest as each foot lands and drifts toward the standing leg.
            float lift = -Mathf.Cos(cycle * 2f) * Mathf.Lerp(BobLiftWalk, BobLiftRun, hurry) * bob;
            float drift = Mathf.Sin(cycle) * Mathf.Lerp(BobDriftWalk, BobDriftRun, hurry) * bob;
            float roll = Mathf.Sin(cycle) * Mathf.Lerp(BobRollWalk, BobRollRun, hurry) * bob;
            Vector3 eye = new Vector3(feet.x, eyeRise + EyeHeight + lift, feet.z) + Quaternion.Euler(0f, aimYaw, 0f) * Vector3.right * drift;

            Vector3 shoulderCamera = eye;
            if (shoulderView > 0f)
            {
                Vector3 pivot = follow + Vector3.up * PivotHeight;
                float clear = Boom(pivot, aim, framing, dt, snap, out Vector3 shoulder);
                if (snap)
                {
                    distance = clear;
                    distanceRate = 0f; sinceBlocked = EaseOutDelay;
                }
                else if (clear < distance)
                {
                    distance = Mathf.Min(Mathf.Lerp(distance, clear, Damped.Share(PullInLag, dt)), clear + PullInSlack);
                    distanceRate = 0f; sinceBlocked = 0f;
                }
                else
                {
                    sinceBlocked += dt;
                    if (sinceBlocked >= EaseOutDelay) distance = Mathf.Min(clear, Damped.Spring(distance, clear, ref distanceRate, EaseOutLag, dt));
                }
                shoulderCamera = shoulder + aim * Vector3.back * distance;
            }
            else
            {
                // Next time the shoulder view opens, the boom starts from the visitor and eases out.
                distance = MinDistance; distanceRate = 0f; sinceBlocked = EaseOutDelay; side = 0f;
            }

            float wanted = gaitRunning && !reduceMotion ? Mathf.Lerp(RunKickFirst, RunKickThird, shoulderView) : 0f;
            kick = Damped.Spring(kick, wanted, ref kickRate, KickLag, dt);
            rigPosition = Vector3.Lerp(eye, shoulderCamera, shoulderView);
            rigRotation = aim * Quaternion.Euler(ShoulderTilt * shoulderView, 0f, roll * (1f - shoulderView));
            rigFov = Mathf.Lerp(FirstFov, framing.fov, shoulderView) + kick;
            stage = snap || reduceMotion ? 0f : Mathf.MoveTowards(stage, 0f, dt / StageBlend);
            Compose(snap);
        }

        /// <summary>
        /// Borrows the view for a viewpoint the game computes itself (the panorama ring). Call it every
        /// frame instead of <see cref="Aim"/>; the camera glides there, and glides back once Aim resumes.
        /// The figure is not drawn from a borrowed viewpoint.
        /// </summary>
        public void Frame(Vector3 position, Quaternion rotation, float fieldOfView, float seconds, bool snap = false)
        {
            if (!view) view = GetComponent<Camera>();
            Comfort();
            stagePosition = position; stageRotation = rotation; stageFov = fieldOfView;
            if (!settled) { rigPosition = position; rigRotation = rotation; rigFov = fieldOfView; snap = true; }
            stage = snap || reduceMotion ? 1f : Mathf.MoveTowards(stage, 1f, Mathf.Clamp(seconds, 0f, MaxStep) / StageBlend);
            Compose(snap);
        }

        // ---- Cinematic contract (story presentation drives these) ----
        /// <summary>True while a framed shot owns the camera; Aim() must not move it.</summary>
        public bool InCinematic { get; private set; }

        /// <summary>Glide to a framed shot and hold it until <see cref="Release"/>.</summary>
        public void Cinematic(Vector3 position, Quaternion rotation, float fieldOfView, float blendSeconds)
        {
            if (!view) view = GetComponent<Camera>();
            // Start from what is on screen now, whether that is gameplay or an earlier shot.
            shotFromPosition = transform.position; shotFromRotation = transform.rotation; shotFromFov = view.fieldOfView;
            shotPosition = position; shotRotation = rotation; shotFov = fieldOfView;
            shotSeconds = blendSeconds; shotProgress = blendSeconds > 0f ? 0f : 1f;
            shotWeight = 1f;
            InCinematic = true;
            Compose(false);
        }

        /// <summary>Return to gameplay framing.</summary>
        public void Release(float blendSeconds)
        {
            if (!InCinematic) return;
            InCinematic = false;
            // Hold the shot where it is and let the gameplay view take over underneath it.
            float reached = Smooth(shotProgress);
            shotPosition = shotFromPosition = Vector3.Lerp(shotFromPosition, shotPosition, reached);
            shotRotation = shotFromRotation = Quaternion.Slerp(shotFromRotation, shotRotation, reached);
            shotFov = shotFromFov = Mathf.Lerp(shotFromFov, shotFov, reached);
            shotProgress = 1f;
            releaseSeconds = blendSeconds;
            if (blendSeconds <= 0f) { shotWeight = 0f; Compose(false); }
        }

        /// <summary>Small impulse (tram brake, wave impact). strength in degrees.</summary>
        public void Shake(float strength, float seconds)
        {
            if (seconds <= 0f || strength <= 0f) return;
            // A stronger tremor already under way is not cut short by a weaker one.
            float running = shakeLeft > 0f ? shakeStrength * (shakeLeft / shakeSeconds) * (shakeLeft / shakeSeconds) : 0f;
            if (strength < running) return;
            shakeStrength = strength; shakeSeconds = shakeLeft = seconds;
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            if (InCinematic) { if (shotProgress < 1f) shotProgress = Mathf.MoveTowards(shotProgress, 1f, dt / Mathf.Max(.01f, shotSeconds)); }
            else if (shotWeight > 0f) shotWeight = Mathf.MoveTowards(shotWeight, 0f, dt / Mathf.Max(.01f, releaseSeconds));
            if (shakeLeft > 0f) shakeLeft = Mathf.Max(0f, shakeLeft - dt);
            if (!settled && shotWeight <= 0f) return;
            Compose(false);
            float goal = figureWanted ? 1f : 0f;
            if (figureShown != goal)
            {
                figureShown = Mathf.MoveTowards(figureShown, goal, dt / FadeTime);
                ShowFigure();
            }
        }

        /// <summary>Layers the borrowed viewpoint, the story shot and any tremor over the gameplay view and applies the result.</summary>
        private void Compose(bool immediate)
        {
            Vector3 position = rigPosition;
            Quaternion rotation = rigRotation;
            float fov = rigFov;
            if (stage > 0f)
            {
                float w = Smooth(stage);
                position = Vector3.Lerp(position, stagePosition, w);
                rotation = Quaternion.Slerp(rotation, stageRotation, w);
                fov = Mathf.Lerp(fov, stageFov, w);
            }
            // Story shots are framed for height and keep the lens they ask for; the playing views keep their breadth.
            fov = Widened(fov);
            if (shotWeight > 0f)
            {
                float reached = Smooth(shotProgress), w = Smooth(shotWeight);
                position = Vector3.Lerp(position, Vector3.Lerp(shotFromPosition, shotPosition, reached), w);
                rotation = Quaternion.Slerp(rotation, Quaternion.Slerp(shotFromRotation, shotRotation, reached), w);
                fov = Mathf.Lerp(fov, Mathf.Lerp(shotFromFov, shotFov, reached), w);
            }
            if (shakeLeft > 0f && !reduceMotion)
            {
                float fade = shakeLeft / shakeSeconds;
                float strength = shakeStrength * fade * fade;
                float t = Time.unscaledTime * 17f;
                rotation *= Quaternion.Euler(
                    (Mathf.PerlinNoise(t, .37f) - .5f) * 2f * strength,
                    (Mathf.PerlinNoise(.71f, t) - .5f) * 2f * strength,
                    (Mathf.PerlinNoise(t, t + 5.3f) - .5f) * strength);
            }
            transform.SetPositionAndRotation(position, rotation);
            view.fieldOfView = fov;
            if (!visitor) return;

            bool visible;
            if (stage > .5f && shotWeight < .5f) visible = false;
            else
            {
                // Distance from the lens to the nearest point of the body's upright axis.
                Vector3 feet = visitor.position;
                var body = new Vector3(feet.x, feet.y + Mathf.Clamp(position.y - feet.y, .3f, 1.7f), feet.z);
                float gap = (position - body).sqrMagnitude;
                float edge = figureWanted ? HideBelow : ShowAbove;
                visible = gap > edge * edge;
            }
            figureWanted = visible;
            if (immediate || !Application.isPlaying)
            {
                figureShown = visible ? 1f : 0f;
                ShowFigure();
            }
        }

        /// <summary>
        /// Length the boom may take behind the shoulder, and where that shoulder is. Both the
        /// step out to the shoulder and the reach behind it are swept with a sphere.
        /// </summary>
        private float Boom(Vector3 pivot, Quaternion aim, in Framing framing, float dt, bool snap, out Vector3 shoulder)
        {
            Vector3 offset = aim * new Vector3(framing.side, framing.rise, 0f);
            float reach = offset.magnitude;
            shoulder = pivot;
            Vector3 from = pivot;
            if (reach > .001f)
            {
                Vector3 outward = offset / reach;
                float free = Clear(pivot, outward, reach, .03f);
                // A door frame brushing past would otherwise knock the camera sideways in one frame:
                // the offset shown gives way quickly but smoothly, and comes back at leisure.
                if (snap) side = free;
                else if (free < side) side = Mathf.Min(Mathf.Lerp(side, free, Damped.Share(PullInLag, dt)), free + PullInSlack);
                else side = Damped.Toward(side, free, SideEaseLag, dt);
                from = pivot + outward * free;
                shoulder = pivot + outward * side;
            }
            return Mathf.Max(MinDistance, Clear(from, aim * Vector3.back, framing.distance, .04f));
        }

        /// <summary>How far a probe sphere can travel before something that blocks the view.</summary>
        private float Clear(Vector3 origin, Vector3 direction, float length, float margin)
        {
            int count = Physics.SphereCastNonAlloc(origin, ProbeRadius, direction, hits, length, sceneryLayers, QueryTriggerInteraction.Ignore);
            float clear = length;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].distance - margin >= clear || !Blocks(hits[i].collider)) continue;
                clear = Mathf.Max(0f, hits[i].distance - margin);
            }
            return clear;
        }

        /// <summary>
        /// The boom is stopped by walls, floors, furniture and people, whether the collider is the
        /// drawn mesh itself or a hidden stand-in for it. It passes through the few shapes that
        /// only keep the visitor out of somewhere, and through anything as thin as a post.
        /// </summary>
        private bool Blocks(Collider solid)
        {
            if (seen.TryGetValue(solid, out bool blocks)) return blocks;
            // Halls are streamed in and out; colliders that have gone would otherwise pile up here.
            if (seen.Count >= 4096) seen.Clear();
            Vector3 size = solid.bounds.size;
            blocks = size.x >= SlenderWidth || size.z >= SlenderWidth;
            // A shape imported in several parts carries its name on the parent of each part.
            if (blocks) blocks = !Passable(solid.name) && !(solid.transform.parent && Passable(solid.transform.parent.name));
            seen.Add(solid, blocks);
            return blocks;
        }

        private static bool Passable(string shape)
        {
            for (int i = 0; i < PassThrough.Length; i++)
                if (shape.IndexOf(PassThrough[i], System.StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private void Comfort()
        {
            if (Time.unscaledTime < comfortCheck) return;
            comfortCheck = Time.unscaledTime + .5f;
            reduceMotion = PlayerPrefs.GetInt(ReduceMotion, 0) != 0;
        }

        private static float Smooth(float t) => t * t * (3f - 2f * t);

        /// <summary>The vertical field of view that shows, on this screen, the breadth the given one shows at 16:9.</summary>
        private float Widened(float fov)
        {
            float aspect = view.aspect;
            if (aspect >= TunedAspect || aspect <= .1f || fov >= WidestFov) return fov;
            float wide = 2f * Mathf.Atan(Mathf.Tan(fov * .5f * Mathf.Deg2Rad) * TunedAspect / aspect) * Mathf.Rad2Deg;
            return Mathf.Min(wide, WidestFov);
        }

        // ---- The figure: solid, fading, or shadow only ----
        private void ShowFigure()
        {
            if (avatar == null || avatar.Length == 0) return;
            int state = figureShown <= 0f ? Hidden : figureShown >= 1f ? Solid : Fading;
            if (!Application.isPlaying)
            {
                // Editor checks pose the camera in edit mode; only the unsaved flag is touched there.
                foreach (var part in avatar)
                    if (part) part.forceRenderingOff = state == Hidden;
                figureState = state;
                return;
            }
            if (state == Fading && !PrepareFade()) state = figureShown < .5f ? Hidden : Solid;
            if (state != figureState)
            {
                if (casting == null)
                {
                    casting = new ShadowCastingMode[avatar.Length];
                    for (int i = 0; i < avatar.Length; i++) casting[i] = avatar[i] ? avatar[i].shadowCastingMode : ShadowCastingMode.Off;
                }
                for (int i = 0; i < avatar.Length; i++)
                {
                    var part = avatar[i];
                    if (!part) continue;
                    // Hidden parts keep casting their shadow, so the visitor still has one in first person.
                    if (casting[i] == ShadowCastingMode.Off) part.forceRenderingOff = state == Hidden;
                    else part.shadowCastingMode = state == Hidden ? ShadowCastingMode.ShadowsOnly : casting[i];
                    if (fadePrepared && fadePossible) part.sharedMaterials = state == Fading ? fadeSkins[i] : solidSkins[i];
                }
                figureState = state;
            }
            if (state != Fading) return;
            for (int i = 0; i < fadeSkins.Length; i++)
            {
                var skins = fadeSkins[i];
                for (int j = 0; j < skins.Length; j++)
                {
                    if (!skins[j]) continue;
                    Color tint = fadeColors[i][j];
                    tint.a *= figureShown;
                    skins[j].SetColor(BaseColor, tint);
                }
            }
        }

        /// <summary>
        /// Builds see-through twins of the figure's materials the first time a fade is needed.
        /// Returns false when a material cannot blend; the figure then switches instead of fading.
        /// </summary>
        private bool PrepareFade()
        {
            if (fadePrepared) return fadePossible;
            fadePrepared = true;
            solidSkins = new Material[avatar.Length][];
            fadeSkins = new Material[avatar.Length][];
            fadeColors = new Color[avatar.Length][];
            fadePossible = true;
            for (int i = 0; i < avatar.Length; i++)
            {
                var originals = avatar[i] ? avatar[i].sharedMaterials : System.Array.Empty<Material>();
                solidSkins[i] = originals;
                fadeSkins[i] = new Material[originals.Length];
                fadeColors[i] = new Color[originals.Length];
                for (int j = 0; j < originals.Length; j++)
                {
                    var original = originals[j];
                    if (!original) continue;
                    if (!original.HasProperty("_Surface") || !original.HasProperty(BaseColor)) { fadePossible = false; continue; }
                    var twin = new Material(original) { name = original.name + " (fading)" };
                    twin.SetFloat("_Surface", 1f);
                    twin.SetFloat("_Blend", 0f);
                    twin.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    twin.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    twin.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                    twin.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                    // Depth is still written, so the far side of the body never shows through the near side.
                    twin.SetFloat("_ZWrite", 1f);
                    twin.SetOverrideTag("RenderType", "Transparent");
                    twin.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    twin.renderQueue = (int)RenderQueue.Transparent;
                    fadeSkins[i][j] = twin;
                    fadeColors[i][j] = original.GetColor(BaseColor);
                }
            }
            return fadePossible;
        }

        private void OnDestroy()
        {
            if (fadeSkins == null) return;
            foreach (var skins in fadeSkins)
                foreach (var twin in skins)
                    if (twin) Destroy(twin);
        }
    }
}
