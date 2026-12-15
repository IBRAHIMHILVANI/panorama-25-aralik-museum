using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>One-shot body language for the visitor and the guides.</summary>
    public enum VisitorGesture { Interact, PickUp, Give, Show, Celebrate, Kneel, Tired }

    /// <summary>
    /// State and parameter names of the generated animator controller. The editor
    /// builds the controller from these and <see cref="VisitorWalk"/> drives it by them.
    /// One-shot gesture states are named after <see cref="VisitorGesture"/> values.
    /// </summary>
    public static class VisitorMotion
    {
        public const string Locomotion = "Locomotion", IdleLook = "IdleLook", Talk = "Talk";
        public const string Sit = "Sit", SitTalk = "SitTalk", SitNod = "SitNod";
        public const string JumpStart = "JumpStart", JumpLoop = "JumpLoop", JumpLand = "JumpLand";
        public const string Speed = "Speed", Cadence = "Cadence", Talking = "Talking", Seated = "Seated", Glance = "Glance";
    }

    /// <summary>
    /// What the editor measured about the motion clips when it cast this character.
    /// Speeds are the ground speeds the clips cover at unit playback on the rig they
    /// were recorded for; lengths are seconds per cycle.
    /// </summary>
    [Serializable]
    public struct VisitorGait
    {
        public float walkSpeed, jogSpeed;
        /// <summary>
        /// Ground displacement covered per second by this walk clip at unit playback speed, measured from
        /// standing-foot travel under the body (MotionForge.Cover) to prevent foot sliding:
        /// foot travels back under the body (MotionForge.Cover). The playback follows it, so the foot stays put on the floor.
        /// 0 takes <see cref="walkSpeed"/>, the clip's root travel, which is also where the walk sits in the blend.
        /// </summary>
        public float walkCover;
        public float idleLength, walkLength, jogLength;
        /// <summary>Humanoid scale of the rig the speeds were measured on.</summary>
        public float measuredScale;
        /// <summary>Seconds each gesture holds the body, indexed by <see cref="VisitorGesture"/>.</summary>
        public float[] gestureLengths;
    }

    /// <summary>
    /// Drives one humanoid figure: the visitor, whose legs follow the velocity the
    /// motor reports, and the guides, who idle, notice the visitor and talk.
    ///
    /// The locomotion blend holds idle, walk and jog at the ground speeds measured
    /// from the clips. A blend tree stretches every child to a common cycle length,
    /// which alone would let the feet slide, so playback speed is corrected every
    /// frame until the distance the feet cover equals the distance the body travels.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Animator))]
    public sealed class VisitorWalk : MonoBehaviour
    {
        // Both gaits plant the left foot at the start of the cycle and the right foot half way.
        private const float ContactPhase = .078f;
        // A walk from rest begins here: the right foot is 0.4 of a step from landing,
        // which is also when the motor sounds the first footfall after setting off.
        private const float SetOffPhase = .19f, SetOffBlend = .20f;
        // A walker banks gently and a runner more: the limit grows between these two speeds.
        private const float WalkRoll = 3f, MaxRoll = 6f, WalkPace = 1.6f, RunPace = 3.6f;
        private const float LeanShare = .32f, PitchPerAcceleration = .45f;
        private const float GestureBlend = .22f;
        private const float StepAngle = 24f, TurnSeconds = .28f, MaxTurn = 260f, HomeDelay = 1.4f;
        // A guide notices the visitor inside this range, fully once a stride closer.
        private const float NoticeRange = 5.5f, NoticeFade = 1.2f;
        // Nobody keeps their eyes on a point this far away; it fades out over the last three metres.
        private const float LookRange = 12f;
        /// <summary>The look-at the IK pass asks for: the head's and the eyes' share, and how far the turn may go (PeopleCapture reads these).</summary>
        public const float LookHead = .85f, LookEyes = .6f, LookClamp = .55f;
        /// <summary>How much of the turn to a conversation partner the torso takes.</summary>
        public const float EngagedBody = .3f;
        /// <summary>
        /// Fraction of the proximity look-at turn applied to the torso. Higher values (.26) over-twisted
        /// the upper chest during side passes; at .1
        /// leaned back (5 to 6 degrees, the shoulders thrown back; PeopleCapture.Check, Logs/look/people/check-nb*); at .1
        /// the head and neck take the look and the body stays as it stood.
        /// </summary>
        public const float NoticeBody = .1f;
        /// <summary>
        /// Minimum look-at distance and vertical pitch clamps (degrees) to prevent downward head clipping
        /// when standing directly beside an interactable site. A site hands the visitor a point
        /// 1.25 m over itself to look at (MuseumSite.Point) and the visitor stands right at it: the look-at then aimed
        /// almost straight down and hung the head on the chest, out of the camera's sight. Nothing nearer than
        /// <see cref="LookNearest"/> is looked at, and the head is lowered or raised only this far (degrees).
        /// </summary>
        public const float LookNearest = .9f, LookDown = 28f, LookUp = 38f;

        /// <summary>
        /// What a neck can look at in place of <paramref name="target"/>: the same way over the floor (straight ahead for
        /// something right under the head), no nearer than <see cref="LookNearest"/> and no steeper than
        /// <see cref="LookDown"/> or <see cref="LookUp"/>. (PeopleCapture.Check photographs both.)
        /// </summary>
        public static Vector3 Within(Vector3 eyes, Vector3 forward, Vector3 target)
        {
            Vector3 to = target - eyes;
            var flat = new Vector3(to.x, 0f, to.z);
            float reach = flat.magnitude;
            forward.y = 0f;
            Vector3 way = reach > .12f ? flat / reach : forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
            float far = Mathf.Max(reach, LookNearest);
            float rise = Mathf.Clamp(to.y, -far * Mathf.Tan(LookDown * Mathf.Deg2Rad), far * Mathf.Tan(LookUp * Mathf.Deg2Rad));
            return eyes + way * far + Vector3.up * rise;
        }
        // Eye height on a seat as a share of standing eye height.
        private const float SeatedEyes = .73f;
        // A seated figure reported to travel this fast for this long has been walked off its seat.
        private const float SeatLeftSpeed = .6f, SeatLeftSeconds = .25f;
        private const string ReduceMotion = "antep-reduce-motion";

        private static readonly int SpeedId = Animator.StringToHash(VisitorMotion.Speed);
        private static readonly int CadenceId = Animator.StringToHash(VisitorMotion.Cadence);
        private static readonly int TalkingId = Animator.StringToHash(VisitorMotion.Talking);
        private static readonly int SeatedId = Animator.StringToHash(VisitorMotion.Seated);
        private static readonly int GlanceId = Animator.StringToHash(VisitorMotion.Glance);
        private static readonly int LocomotionId = Animator.StringToHash(VisitorMotion.Locomotion);
        private static readonly int JumpLoopId = Animator.StringToHash(VisitorMotion.JumpLoop);
        private static readonly int JumpLandId = Animator.StringToHash(VisitorMotion.JumpLand);

        // The blend used to be the ground pace itself, so an
        // ordinary walk of 1.55 m/s already carried 13 % of the jog: with only 4 % of it a foot is off the floor for a
        // third of the cycle, and at 13 % the walker was in the air two thirds of the time and the hips rose and fell
        // 7.5 cm. A walk now stays the walk clip alone, only quicker, up to WalkTop; a run takes a smaller share of the
        // bounding jog than before and plays it faster, which brings 120 long floating steps a minute to about 160.
        public const float WalkTop = 1.86f;              // paces up to this are walked: the walk clip alone, played quicker
        public const float RunTop = VisitorMotor.RunSpeed;               // the motor's full run …
        public const float RunShare = .42f;             // … shows this share of the jog clip
        // Seconds the legs take to come to rest when the body
        // stops. At .06 a full stride closed in a tenth of a second, a visible snap from the step to standing
        // (PeopleCapture.WalkMoves, moves_start-stop_22-23); the motor still brakes as quickly as before.
        private const float StopBlend = .15f;
        // The jump: how fast the air pose comes in, where the landing clip is joined, and how long the knees give.
        private const float JumpBlend = .09f, LandFrom = .06f, LandMoving = .16f, LandStill = .40f;
        private static readonly int[] GestureIds =
        {
            Animator.StringToHash(nameof(VisitorGesture.Interact)), Animator.StringToHash(nameof(VisitorGesture.PickUp)),
            Animator.StringToHash(nameof(VisitorGesture.Give)), Animator.StringToHash(nameof(VisitorGesture.Show)),
            Animator.StringToHash(nameof(VisitorGesture.Celebrate)), Animator.StringToHash(nameof(VisitorGesture.Kneel)),
            Animator.StringToHash(nameof(VisitorGesture.Tired))
        };

        // The figure a player is steering. Guides turn their heads toward it.
        private static VisitorWalk walker;

        [SerializeField] private VisitorGait gait = new VisitorGait
        {
            walkSpeed = .975f, jogSpeed = 5.357f, idleLength = 2.5f, walkLength = 1.3333f, jogLength = .9333f, measuredScale = 1.026f
        };
        [SerializeField] private bool guide;
        [SerializeField] private bool waitingOnBench;
        public bool WaitingOnBench => waitingOnBench;
        public void WaitOnBench() => waitingOnBench = true;
        [SerializeField] private int variation;
        [SerializeField] private bool groundFeet;
        [SerializeField] private float eyeHeight = 1.62f;

        private Animator animator;
        private Renderer visibility;
        private readonly VisitorGrounding grounding = new VisitorGrounding();
        private bool fresh;

        // Locomotion
        private float stride = 1f, blend, blendRate, cadence = 1f, worldSpeed;
        internal bool CanBalance => !seated && !airborne && !landing && !Performing;
        internal float TravelSpeed => airborne || landing || seated || Performing || guide ? 0f : worldSpeed;
        internal Vector3 TravelVelocity => lastVelocity;
        internal static float Cycle(float speed) => Mathf.Lerp(1.14f,.79f,Mathf.InverseLerp(.62f,1.83f,speed))
            - .166f * Mathf.InverseLerp(1.83f,4.45f,speed);
        private Vector3 lastVelocity;
        private int drivenFrame = -1;
        private float roll, pitch, rollRate, pitchRate;
        private bool reduceMotion;
        private float nextSettingsRead;
        private int lastFoot = -1;
        private float lastFootfall;

        // Performance
        private bool talking, seated, engaged, returning, turning;
        private Vector3 partner;
        private Quaternion home;
        private float turnRate, releasedAt;
        private Vector3? lookRequest;
        private Vector3 lookPoint;
        private float lookWeight, lookBody = .18f;
        private float gestureStarted = -100f, gestureEnds = -100f;
        private float nextGlance, seatLeft;
        // A guide's hands
        // talk only while their own voice is heard; left alone, their eyes wander over the hall; and they greet a
        // visitor who comes up to them with a nod.
        private float spokenAt = -10f, wanderNext, wanderUntil, nodAt = -10f;
        private bool spoken, greeted, wandering;
        private Vector3 wanderPoint;
        private const float GreetRange = 3.2f, NodSeconds = .75f, NodDip = .5f;
        private const float WanderWeight = .5f, WanderReach = 4.5f, WanderTurn = 55f;
        private bool airborne, landing;
        private float landedAt = -100f;

        /// <summary>
        /// Raised when a foot lands while walking or running: 0 left, 1 right. Read from the
        /// animation itself, so sound and camera bob stay on the visible step at every speed.
        /// </summary>
        public event Action<int> Footfall;

        /// <summary>Position in the two-step cycle, 0..1. The left foot lands at 0, the right at 0.5.</summary>
        public float StridePhase { get; private set; }

        /// <summary>True while a one-shot gesture still holds the body.</summary>
        public bool Performing => Time.time < gestureEnds;

        /// <summary>World point between this figure's eyes, for anyone who wants to look at it.</summary>
        public Vector3 Eyes => transform.position + Vector3.up * (seated ? eyeHeight * SeatedEyes : eyeHeight);

        private bool Ready => animator && animator.isActiveAndEnabled && animator.runtimeAnimatorController;

        // A body that is not drawn at all, not even as a shadow, needs no correcting.
        private bool Seen => !visibility || !visibility.forceRenderingOff;

        /// <summary>
        /// Editor setup when a character is cast. Guides stand in place, vary their idle by
        /// <paramref name="seed"/> and watch the visitor; the visitor walks and keeps its feet on the floor.
        /// <paramref name="eyes"/> is the eye height above the ground in world metres.
        /// </summary>
        public void Configure(bool isGuide, int seed, VisitorGait measured, float eyes)
        {
            guide = isGuide;
            variation = seed;
            gait = measured;
            groundFeet = !isGuide;
            eyeHeight = eyes;
        }

        // ---- Performance contract (motor and story drive these) ----

        /// <summary>Plays a one-shot gesture, then returns to locomotion.</summary>
        public void Play(VisitorGesture gesture)
        {
            // Gestures are standing performances; a seated figure keeps its seat.
            if (!Ready || seated) return;
            int index = (int)gesture;
            animator.ResetTrigger(GlanceId);
            animator.CrossFadeInFixedTime(GestureIds[index], GestureBlend, 0, 0f);
            gestureStarted = Time.time;
            float length = gait.gestureLengths != null && index < gait.gestureLengths.Length ? gait.gestureLengths[index] : 2f;
            gestureEnds = gestureStarted + length;
        }

        /// <summary>Seated pose (tram ride, cinema). false stands up.</summary>
        public void SetSeated(bool seated)
        {
            if (this.seated == seated) return;
            this.seated = seated;
            seatLeft = 0f;
            grounding.Reset();
            if (!Ready) return;
            animator.ResetTrigger(GlanceId);
            animator.SetBool(SeatedId, seated);
        }

        /// <summary>Head and eyes follow a world point; null looks ahead.</summary>
        public void LookAt(Vector3? point) => lookRequest = point;

        /// <summary>The body has left the floor in a jump: the legs gather under it until <see cref="Land"/>.</summary>
        public void Leap()
        {
            if (!Ready || seated || airborne) return;
            airborne = true; landing = false;
            gestureEnds = Time.time;
            animator.ResetTrigger(GlanceId);
            animator.CrossFadeInFixedTime(JumpLoopId, JumpBlend, 0, 0f);
        }

        /// <summary>The body is back on the floor: the knees give for a moment, then the legs go on with what they were doing.</summary>
        public void Land()
        {
            if (!airborne) return;
            airborne = false; landing = true;
            landedAt = Time.time;
            if (Ready) animator.CrossFadeInFixedTime(JumpLandId, .06f, 0, LandFrom);
        }

        /// <summary>
        /// The blend position (metres a second on the tree's own scale) that shows a ground pace: idle to walk below the
        /// walk clip's own speed, the walk alone up to <see cref="WalkTop"/>, then a growing share of the jog.
        /// </summary>
        public static float BlendFor(float pace, float walkSpeed, float jogSpeed)
        {
            if (pace <= walkSpeed) return Mathf.Max(0f, pace);
            if (pace <= WalkTop) return walkSpeed;
            return Mathf.Lerp(walkSpeed, jogSpeed, RunShare * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(WalkTop, RunTop, pace)));
        }

        /// <summary>Drops all momentum at once, for teleports and cuts.</summary>
        public void StopImmediately()
        {
            blend = blendRate = worldSpeed = 0f;
            cadence = 1f;
            airborne = landing = false;
            lastVelocity = Vector3.zero;
            roll = pitch = rollRate = pitchRate = 0f;
            lastFoot = -1;
            // After a cut the head starts level; whatever it was following is somewhere else now.
            lookWeight = 0f;
            grounding.Reset();
            drivenFrame = Time.frameCount;
            if (!Ready) return;
            animator.ResetTrigger(GlanceId);
            animator.SetFloat(SpeedId, 0f);
            animator.SetFloat(CadenceId, 1f);
        }

        /// <summary>
        /// Tells a guide in conversation, every frame, whether it is saying something right now. The
        /// talking hands follow it; between its lines, and while the visitor chooses an answer, it stands and listens.
        /// A conversation nobody reports on (the plain panels) talks throughout, as before.
        /// </summary>
        public void Speak(bool saying)
        {
            spokenAt = Time.time;
            spoken = saying;
        }

        /// <summary>
        /// Conversation. While on, the figure turns to <paramref name="visitor"/> (a ground
        /// position), talks and keeps eye contact; off returns it to where it was facing.
        /// Safe to call every frame.
        /// </summary>
        public void Engage(bool on, Vector3 visitor)
        {
            if (on) partner = visitor;
            if (on == engaged) return;
            engaged = talking = on;
            turning = false;
            turnRate = 0f;
            returning = !on;
            releasedAt = Time.time;
            if (!Ready) return;
            animator.ResetTrigger(GlanceId);
            animator.SetBool(TalkingId, talking);
        }

        /// <summary>
        /// Reports the velocity the body really moved with this frame, in world metres per
        /// second. Call it every frame while steering; a figure nobody reports for settles to rest.
        /// </summary>
        public void FollowMovement(Vector3 velocity, float seconds)
        {
            if (!guide) walker = this;
            drivenFrame = Time.frameCount;
            Drive(velocity, seconds);
        }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            visibility = GetComponentInChildren<Renderer>(true);
            home = transform.localRotation;
            // The figures are skinned with four weights per vertex. The phone quality levels
            // allow two, which collapses shoulders, elbows and knees; people are the only
            // skinned meshes in the game, so the limit is lifted where they wake.
            if (QualitySettings.skinWeights < SkinWeights.FourBones) QualitySettings.skinWeights = SkinWeights.FourBones;
        }

        private void OnEnable() => fresh = true;

        private void OnDisable()
        {
            if (walker == this) walker = null;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || !Ready) return;
            if (fresh) Settle();
            if (Time.frameCount - drivenFrame > 1) Drive(Vector3.zero, dt);
            if (!guide && Time.unscaledTime >= nextSettingsRead)
            {
                nextSettingsRead = Time.unscaledTime + 1f;
                reduceMotion = PlayerPrefs.GetInt(ReduceMotion, 0) == 1;
            }
            if (guide && engaged)
            {
                bool saying = Time.time - spokenAt > .3f || spoken;
                if (saying != talking)
                {
                    talking = saying;
                    animator.ResetTrigger(GlanceId);
                    animator.SetBool(TalkingId, talking);
                }
            }
            Face(dt);
            Attend(dt);
            Vary();
            Footfalls();
        }

        /// <summary>
        /// An animator forgets its state whenever its object is switched off, so the pose is
        /// restored on the first frame back. Guides also start at their own point of the idle
        /// and breathe at their own rate: six of them never move in unison.
        /// </summary>
        private void Settle()
        {
            fresh = false;
            if (guide && waitingOnBench) seated = true;
            float human = animator.isHuman ? animator.humanScale : gait.measuredScale;
            stride = Mathf.Max(.2f, transform.lossyScale.y * human / Mathf.Max(.2f, gait.measuredScale));
            grounding.Bind(animator);
            animator.SetBool(TalkingId, talking);
            animator.SetBool(SeatedId, seated);
            animator.SetFloat(SpeedId, blend);
            animator.SetFloat(CadenceId, cadence);
            if (guide)
            {
                animator.speed = Mathf.Lerp(.93f, 1.07f, Fraction(variation * 3 + 1));
                animator.Play(waitingOnBench ? Animator.StringToHash(VisitorMotion.Sit) : LocomotionId, 0, Fraction(variation));
            }
            nextGlance = Time.time + Mathf.Lerp(4f, 16f, Fraction(variation * 7 + 2));
            wanderNext = Time.time + Mathf.Lerp(1.5f, 7f, Fraction(variation * 5 + 3));
        }

        private static float Fraction(int n) => Mathf.Repeat(n * .618034f, 1f);

        private void Drive(Vector3 velocity, float seconds)
        {
            if (seconds <= 0f) return;
            velocity.y = 0f;
            if (seated)
            {
                // A seat does not travel: the ride carries the figure, the legs stay still.
                // A figure that is walked away without being stood up stands by itself
                // instead of gliding through the hall in a sitting pose.
                seatLeft = velocity.sqrMagnitude > SeatLeftSpeed * SeatLeftSpeed ? seatLeft + seconds : 0f;
                if (seatLeft > SeatLeftSeconds) SetSeated(false);
                else velocity = Vector3.zero;
            }
            worldSpeed = velocity.magnitude;
            float pace = worldSpeed / stride;

            // Lean follows the forces a body would feel: sideways acceleration in a
            // turn tips it into the curve, speeding up tips it forward, braking back.
            Vector3 acceleration = Vector3.ClampMagnitude((velocity - lastVelocity) / seconds, 14f);
            lastVelocity = velocity;
            float wantedRoll = 0f, wantedPitch = 0f;
            if (!reduceMotion && !seated)
            {
                if (worldSpeed > .25f)
                {
                    float limit = Mathf.Lerp(WalkRoll, MaxRoll, Mathf.InverseLerp(WalkPace, RunPace, worldSpeed));
                    wantedRoll = Mathf.Clamp(-Mathf.Atan(Vector3.Dot(acceleration, transform.right) / 9.81f) * Mathf.Rad2Deg * LeanShare, -limit, limit);
                }
                wantedPitch = Mathf.Clamp(Vector3.Dot(acceleration, transform.forward) * PitchPerAcceleration, -2.5f, 4f);
            }
            roll = Mathf.SmoothDamp(roll, wantedRoll, ref rollRate, .16f, Mathf.Infinity, seconds);
            pitch = Mathf.SmoothDamp(pitch, wantedPitch, ref pitchRate, .16f, Mathf.Infinity, seconds);

            // The blend position is the ground pace itself. It follows a touch behind the body.
            bool settingOff = blend <= 0f && pace > .05f;
            float target = BlendFor(pace, gait.walkSpeed, gait.jogSpeed);
            blend = Mathf.SmoothDamp(blend, target, ref blendRate, target > blend ? .09f : StopBlend, Mathf.Infinity, seconds);
            if (target <= 0f && blend < .01f) blend = blendRate = 0f;

            // Whatever the blend shows, the feet must cover exactly the ground the body
            // covers. Near rest the idle owns the pose and plays at its own pace.
            // Backing away plays the same steps in reverse: there is no backward gait.
            float wanted = 1f;
            float natural = Natural(blend);
            if (natural > .0001f)
            {
                float direction = Vector3.Dot(velocity, transform.forward) < -.35f * worldSpeed ? -1f : 1f;
                wanted = Mathf.Lerp(1f, direction * Mathf.Clamp(pace / natural, .25f, 1.9f), Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.04f, .22f, blend)));
            }
            // Drive the torso and the foot planner from the same clock. Sideways
            // travel and backing up use the measured travel vector, never a reversed clip.
            if (!guide && worldSpeed > .08f)
            {
                float duration = blend <= gait.walkSpeed
                    ? Mathf.Lerp(gait.idleLength, gait.walkLength, blend / Mathf.Max(.01f,gait.walkSpeed))
                    : Mathf.Lerp(gait.walkLength, gait.jogLength, Mathf.InverseLerp(gait.walkSpeed, gait.jogSpeed, blend));
                wanted = Mathf.Clamp(duration / Cycle(pace), .65f, 2.18f);
            }
            cadence = Mathf.Lerp(cadence, wanted, 1f - Mathf.Exp(-seconds / .04f));

            if (!Ready) return;
            if (airborne || landing)
            {
                // In the air the legs wait; on landing the knees give, a little longer for someone who stands still,
                // and then the walk (or the standing pose) takes the body back.
                animator.SetFloat(SpeedId, blend);
                animator.SetFloat(CadenceId, cadence);
                if (landing && Time.time - landedAt > (worldSpeed > .5f ? LandMoving : LandStill))
                {
                    landing = false;
                    animator.CrossFadeInFixedTime(LocomotionId, .22f, 0);
                }
                return;
            }
            // Every walk from rest starts on the same short first step. The pose is still all
            // idle, but the idle shifts its weight enough for a cut to another point of the
            // cycle to show, so the cycle is blended to the set-off point instead.
            if (settingOff && !animator.IsInTransition(0))
            {
                var standing = animator.GetCurrentAnimatorStateInfo(0);
                if (standing.shortNameHash == LocomotionId)
                    animator.CrossFade(LocomotionId, SetOffBlend / Mathf.Max(.2f, standing.length), 0, SetOffPhase);
            }
            animator.SetFloat(SpeedId, blend);
            animator.SetFloat(CadenceId, cadence);
            // Someone who starts walking is no longer performing.
            if (Performing && worldSpeed > .7f && Time.time - gestureStarted > .3f)
            {
                gestureEnds = Time.time;
                animator.CrossFadeInFixedTime(LocomotionId, .2f, 0);
            }
        }

        /// <summary>
        /// Ground speed the feet cover at a blend position with unit playback. A child's
        /// stride is its speed times its length; the tree plays the weighted stride over the
        /// weighted length. Idle contributes length but no stride.
        /// </summary>
        private float Natural(float position)
        {
            float walkStride = (gait.walkCover > .2f ? gait.walkCover : gait.walkSpeed) * gait.walkLength;
            if (position <= gait.walkSpeed)
            {
                float w = Mathf.Clamp01(position / Mathf.Max(.01f, gait.walkSpeed));
                return walkStride * w / Mathf.Lerp(gait.idleLength, gait.walkLength, w);
            }
            float u = Mathf.Clamp01((position - gait.walkSpeed) / Mathf.Max(.01f, gait.jogSpeed - gait.walkSpeed));
            return Mathf.Lerp(walkStride, gait.jogSpeed * gait.jogLength, u) / Mathf.Lerp(gait.walkLength, gait.jogLength, u);
        }

        /// <summary>Turns the body toward a conversation partner, and back afterwards.</summary>
        private void Face(float dt)
        {
            if (!engaged && !returning) return;
            float current = transform.eulerAngles.y, wanted;
            if (engaged)
            {
                Vector3 toward = partner - transform.position;
                toward.y = 0f;
                if (toward.sqrMagnitude < .09f) return;
                wanted = Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg;
            }
            else
            {
                if (Time.time - releasedAt < HomeDelay) return;
                wanted = (transform.parent ? transform.parent.rotation * home : home).eulerAngles.y;
            }
            if (!turning)
            {
                // Head and chest cover a small angle; the feet only come round for a real turn.
                if (Mathf.Abs(Mathf.DeltaAngle(current, wanted)) < (engaged ? StepAngle : 2f))
                {
                    returning = false;
                    return;
                }
                turning = true;
            }
            float next = Mathf.SmoothDampAngle(current, wanted, ref turnRate, TurnSeconds, MaxTurn, dt);
            transform.Rotate(0f, Mathf.DeltaAngle(current, next), 0f, Space.World);
            if (Mathf.Abs(Mathf.DeltaAngle(next, wanted)) < 1f && Mathf.Abs(turnRate) < 8f)
            {
                turning = returning = false;
                turnRate = 0f;
            }
        }

        /// <summary>Chooses what the head looks at and eases toward it.</summary>
        private void Attend(float dt)
        {
            Vector3 target = default;
            float weight = 0f, body = .18f;
            if (lookRequest.HasValue)
            {
                target = lookRequest.Value;
                float moving = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.12f, 1.3f, worldSpeed));
                // A walking glance should never pull the shoulders round to a case
                // at the side of the path. Leave full engagement for a stopped visitor.
                weight = Mathf.Lerp(1f, .3f, moving) * (1f - Mathf.InverseLerp(1.5f, 2.6f, worldSpeed));
                body = Mathf.Lerp(.15f, .025f, moving);
            }
            else if (engaged) { target = partner + Vector3.up * 1.58f; weight = 1f; body = EngagedBody; }
            else if (guide && walker)
            {
                // A guide notices a visitor who comes close, before any conversation starts.
                // Interest grows over the last stride so it never flickers at the edge of the range.
                Vector3 away = walker.transform.position - transform.position;
                if (away.sqrMagnitude < NoticeRange * NoticeRange)
                {
                    target = walker.Eyes;
                    weight = .7f * (1f - Mathf.InverseLerp(NoticeRange - NoticeFade, NoticeRange, away.magnitude));
                    body = NoticeBody;
                    // A visitor who walks up is greeted once with a nod; again only after they have gone away.
                    if (!greeted && away.sqrMagnitude < GreetRange * GreetRange) { greeted = true; nodAt = Time.time; }
                    float nod = (Time.time - nodAt) / NodSeconds;
                    if (nod > 0f && nod < 1f) target.y -= NodDip * Mathf.Sin(nod * Mathf.PI);
                }
                else greeted = false;
            }
            // Nobody near and nothing to do: the eyes wander over the hall for a few seconds at a time.
            wandering = false;
            if (weight <= 0f && guide && !seated && !talking && !Performing && blend < .02f)
            {
                float now = Time.time;
                if (now >= wanderNext)
                {
                    float turn = UnityEngine.Random.Range(-WanderTurn, WanderTurn);
                    wanderPoint = Eyes + Quaternion.Euler(0f, turn, 0f) * transform.forward * WanderReach + Vector3.up * UnityEngine.Random.Range(-.7f, .25f);
                    wanderUntil = now + UnityEngine.Random.Range(2.4f, 5.2f);
                    wanderNext = wanderUntil + UnityEngine.Random.Range(1.8f, 6.5f);
                }
                if (now < wanderUntil) { target = wanderPoint; weight = WanderWeight; body = .14f; wandering = true; }
            }
            if (weight > 0f)
            {
                // Something at the feet or under the nose is looked at with the head lowered, not hung on the chest.
                target = Within(Eyes, transform.forward, target);
                Vector3 flat = target - transform.position;
                flat.y = 0f;
                // Nobody cranes their neck over their shoulder: let go of targets behind the body,
                // and of anything left far behind by a jump to another hall.
                float side = Vector3.Angle(transform.forward, flat);
                weight *= worldSpeed > .3f ? 1f - Mathf.InverseLerp(32f, 67f, side)
                    : 1f - Mathf.InverseLerp(70f, 106f, side);
                weight *= 1f - Mathf.InverseLerp(LookRange - 3f, LookRange, flat.magnitude);
                lookPoint = lookWeight < .02f ? target : Vector3.Lerp(lookPoint, target, 1f - Mathf.Exp(-9f * dt));
            }
            lookWeight = Mathf.MoveTowards(lookWeight, weight, dt * 2.6f);
            lookBody = Mathf.MoveTowards(lookBody, body, dt);
        }

        /// <summary>Breaks a long stand (or a long sit) with a look around now and then.</summary>
        private void Vary()
        {
            // Not while walking, talking, performing, or with the eyes held on something.
            if (blend > .02f || talking || Performing || (lookWeight > .3f && !wandering))
            {
                nextGlance = Time.time + 8f + 5f * Fraction(variation);
                return;
            }
            // Eyes that only wander do not put the look-around off: it waits for the pause between two wanderings.
            if (wandering) return;
            if (Time.time < nextGlance) return;
            nextGlance = Time.time + UnityEngine.Random.Range(9f, 17f);
            animator.SetTrigger(GlanceId);
        }

        private void Footfalls()
        {
            if (blend < .12f) { lastFoot = -1; return; }
            var state = animator.GetCurrentAnimatorStateInfo(0);
            if (animator.IsInTransition(0))
            {
                // The cycle being blended in is the one the feet are about to follow.
                var next = animator.GetNextAnimatorStateInfo(0);
                if (next.shortNameHash == LocomotionId) state = next;
            }
            if (state.shortNameHash != LocomotionId) { lastFoot = -1; return; }
            StridePhase = Mathf.Repeat(state.normalizedTime - ContactPhase, 1f);
            int foot = StridePhase < .5f ? 0 : 1;
            if (foot == lastFoot) return;
            bool first = lastFoot < 0;
            lastFoot = foot;
            if (first || worldSpeed < .3f || Time.time - lastFootfall < .15f) return;
            lastFootfall = Time.time;
            Footfall?.Invoke(foot);
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (layerIndex != 0) return;
            animator.SetLookAtWeight(lookWeight, lookBody, LookHead, LookEyes, LookClamp);
            if (lookWeight > .001f) animator.SetLookAtPosition(lookPoint);
        }

        private void LateUpdate()
        {
            // The animator has posed the skeleton by now; a paused game poses nothing new.
            if (!Ready || Time.deltaTime <= 0f) return;
            if (!Seen || (guide && visibility && !visibility.isVisible)) { grounding.Reset(); return; }
            if (guide && (seated || worldSpeed > .05f)) { grounding.Reset(); return; }
            grounding.Apply(transform, pitch, roll, groundFeet && !seated && !airborne, Physics.DefaultRaycastLayers, Time.deltaTime);
        }
    }
}
