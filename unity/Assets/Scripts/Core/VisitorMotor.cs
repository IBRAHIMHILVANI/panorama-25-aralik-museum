using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Frame-rate independent easing shared by the motor and the camera. Every
    /// function is the exact solution of its differential equation for a fixed
    /// target, so two half steps land where one full step does and the game feels
    /// the same at 30, 60 and 120 frames per second.
    /// </summary>
    internal static class Damped
    {
        private const float TurnSlice = 1f / 240f;   // longest slice of a limited turn
        private const int MaxSlices = 16;

        /// <summary>
        /// Critically damped spring: reaches the target without overshoot in roughly
        /// 2.5 × <paramref name="time"/> seconds. <paramref name="rate"/> carries the speed between calls.
        /// </summary>
        public static float Spring(float current, float target, ref float rate, float time, float seconds)
        {
            if (time <= 1e-4f) { rate = 0f; return target; }
            float omega = 2f / time;
            float decay = Mathf.Exp(-omega * seconds);
            float offset = current - target;
            float push = (rate + omega * offset) * seconds;
            rate = (rate - omega * push) * decay;
            return target + (offset + push) * decay;
        }

        public static Vector3 Spring(Vector3 current, Vector3 target, ref Vector3 rate, float time, float seconds) =>
            new(Spring(current.x, target.x, ref rate.x, time, seconds),
                Spring(current.y, target.y, ref rate.y, time, seconds),
                Spring(current.z, target.z, ref rate.z, time, seconds));

        /// <summary>
        /// Spring on a heading in degrees that takes the short way round. A large
        /// turn settles at <paramref name="maxRate"/> degrees per second and eases in and out of it.
        /// </summary>
        public static float SpringAngle(float current, float target, ref float rate, float time, float maxRate, float seconds)
        {
            if (seconds <= 0f) return current;
            // During a large turn the spring chases a point a fixed reach ahead of the heading, so its
            // target moves within the frame. Equal short slices keep every frame rate on the same curve.
            int slices = Mathf.Clamp(Mathf.CeilToInt(seconds / TurnSlice - .001f), 1, MaxSlices);
            float slice = seconds / slices, reach = maxRate * time;
            for (int i = 0; i < slices; i++)
            {
                float error = Mathf.Clamp(Mathf.DeltaAngle(current, target), -reach, reach);
                current = Spring(current, current + error, ref rate, time, slice);
            }
            return current;
        }

        /// <summary>Plain exponential approach with time constant <paramref name="time"/>.</summary>
        public static float Toward(float current, float target, float time, float seconds) =>
            time <= 1e-4f ? target : Mathf.Lerp(target, current, Mathf.Exp(-seconds / time));

        /// <summary>Share of the remaining distance an exponential approach covers in <paramref name="seconds"/>.</summary>
        public static float Share(float time, float seconds) =>
            time <= 1e-4f ? 1f : 1f - Mathf.Exp(-seconds / time);
    }

    /// <summary>
    /// How the visitor's body moves: analog walking and running, weighty starts and
    /// stops, turning into the direction of travel, staying on ramps and kerbs, and
    /// footfalls (taken from the animated figure when it reports them, otherwise spaced
    /// by stride length). It owns the CharacterController; the game
    /// feeds it a stick, a run request and the view heading once per frame, then
    /// hands <see cref="Velocity"/> to the animation driver.
    /// </summary>
    public sealed class VisitorMotor
    {
        // ---- Speeds, metres per second ----
        /// <summary>Slowest steady walk, at the lightest stick push that moves at all.</summary>
        public const float StrollSpeed = .60f;
        /// <summary>Walk at full stick.</summary>
        public const float WalkSpeed = 1.83f;
        /// <summary>Run at the smallest stick deflection that still runs.</summary>
        public const float JogSpeed = 3.15f;
        /// <summary>Run at full stick.</summary>
        public const float RunSpeed = 4.45f;

        // ---- Stick ----
        // The stick arrives already shaped (dead zone and response curve belong to the touch control),
        // so its length is used as the throttle directly.
        private const float StickNoise = .02f;      // anything smaller is a released stick
        private const float RunStick = .35f;        // deflection needed before a run request takes effect
        private const float SideShare = .85f;       // first-person sidestep speed as a share of forward speed
        private const float BackShare = .70f;       // first-person backward speed as a share of forward speed

        // ---- Starting and stopping: spring times in seconds (about 90 % of the change after 2 × the value) ----
        private const float StartTime = .105f;       // rest to walk
        private const float RunUpTime = .18f;       // walk to run
        private const float StopTime = .09f;        // walk to rest: about 0.17 m of travel
        private const float RunStopTime = .17f;     // run to rest: about 0.65 m of travel
        private const float FastAbove = 2.2f;       // above this speed the body handles like a runner

        // ---- Turning (third person, the body faces where it travels) ----
        private const float TurnTime = .085f, TurnRate = 465f;          // walking: spring time, settled degrees per second
        private const float RunTurnTime = .112f, RunTurnRate = 390f;    // running: wider, slower arcs
        private const float PivotTime = .07f;                          // nearly at rest: turn on the spot before stepping off
        private const float TurnSlow = .12f;                           // speed share kept while facing the wrong way …
        private const float SlowFrom = 28f, SlowUntil = 118f;          // … blended in across this heading error, degrees
        private const float SettleTime = .04f;                         // how fast a turn dies once the stick is released
        private const float ViewLockTime = .05f;                       // first person: the body follows the view this closely
        private const float PathTurnTime = .18f, PathTurnRate = 300f;  // guided walk along the recorded route

        // ---- Ground ----
        private const float SkinWidth = .03f;       // collision skin; the capsule sits this far above the floor
        private const float StepHeight = .25f;      // kerbs and sills climbed without a ramp
        private const float SlopeLimit = 46f;
        private const float GroundHold = 1.5f;      // steady downward push that keeps the capsule pressed to the floor …
        private const float SlopeHold = .85f;       // … plus this much per m/s, enough to follow a 40° descent at full run
        private const float Gravity = 22f;
        private const float FallLimit = 25f;
        private const float StepDown = .32f;        // ledges up to this height are stepped off, not fallen from
        private const float AirGrace = .12f;        // a shorter loss of contact still counts as standing
        private const float HardLanding = .25f;     // air time after which touching down makes a sound
        private const float JumpHeight = .42f;      // how high a jump lifts the soles; too low to climb a case or a rail
        // Measured by Assets/Editor/MoveProbe.cs
        // with this motor, running and jumping beside the whole route: the visitor could walk or jump off the map hall's
        // upper floor (1.6 m down) and over the station canal's edge (a fall of 15 to 35 m that only the restore caught), and
        // jump onto case plinths, benches, a display pedestal and the panorama ring's parapet above the painting's foreground.
        // The visitor now stops at an edge deeper than this instead of stepping off it …
        private const float LedgeDrop = .5f;
        // … and a jump comes down only on ground that runs on from the floor it left, with no step up taller than a kerb.
        private static readonly float[] EdgeTurns = { 35f, -35f, 70f, -70f };   // ways round an edge tried in turn, degrees from the push

        // ---- Stride ----
        // Metres per step. A walking stride keeps its length and only quickens;
        // from there the stride lengthens toward the running stride with speed.
        // Fallback for a hidden figure. The visible walk uses the retargeted gait phase.
        private const float WalkStep = .575f, WalkStepSpeed = 1.22f;
        private const float RunStep = 1.367f, RunStepSpeed = 4.45f;
        private const float FirstStep = .60f;       // share of a step already taken when setting off from rest
        private const float LastStep = .35f;        // share of a step after which stopping still plants a foot
        private const float StepSpeed = .15f;       // slower than this, the feet are not stepping
        private const float Patience = 1.6f;        // step intervals the figure may stay silent before the stride count takes over
        private const float StepGap = .16f;         // seconds; no two footsteps sound closer together than this

        private readonly CharacterController body;
        private readonly Transform root;
        private readonly int groundLayers;
        private Vector3 planar, planarRate;
        private float forward, forwardRate, heading, turnRate, vertical, airTime, stride;
        private float unheard, lastStepSound = -1f;
        private bool grounded = true, viewLocked, leftFoot, stepping, figureHeard;

        /// <summary>Measured world velocity of the last step; zero against a wall even with the stick held.</summary>
        public Vector3 Velocity { get; private set; }
        /// <summary>Measured ground speed in metres per second.</summary>
        public float PlanarSpeed { get; private set; }
        /// <summary>0 at a slow walk … 1 at a full run.</summary>
        public float Speed01 => Mathf.InverseLerp(StrollSpeed, RunSpeed, PlanarSpeed);
        /// <summary>True while a run request is actually being followed.</summary>
        public bool Running { get; private set; }
        /// <summary>Standing on something, allowing for a moment of lost contact on kerbs.</summary>
        public bool Grounded => airTime < AirGrace;
        /// <summary>Seconds since the feet last touched the ground.</summary>
        public float AirTime => airTime;
        /// <summary>Body heading in degrees.</summary>
        public float Heading => heading;
        /// <summary>Position inside the two-step cycle, 0 … 1; a foot lands at 0 and at 0.5.</summary>
        public float StridePhase => (leftFoot ? 0f : .5f) + .5f * Mathf.Clamp01(stride / StepLength(PlanarSpeed));
        /// <summary>Footfall material: 0 stone, 1 carpet, 2 wood, 3 tram floor, 4 pavement.</summary>
        public int Surface { get; set; }
        /// <summary>
        /// True while the animated figure is reporting its own footfalls through <see cref="Footfall"/>.
        /// Then the steps heard are the steps seen; the stride count only fills in when no figure reports.
        /// </summary>
        public bool FigureSteps
        {
            get
            {
                float pace = Mathf.Max(PlanarSpeed, StrollSpeed);
                return figureHeard && unheard < Patience * StepLength(pace) / pace;
            }
        }

        public VisitorMotor(CharacterController controller)
        {
            body = controller;
            root = controller.transform;
            // The model's origin is its soles. A character controller rests one skin
            // width above the floor, so the capsule is raised by exactly that much.
            body.skinWidth = SkinWidth;
            body.center = new Vector3(0f, body.height * .5f + SkinWidth, 0f);
            body.stepOffset = StepHeight;
            body.slopeLimit = SlopeLimit;
            body.minMoveDistance = 0f;
            groundLayers = Physics.DefaultRaycastLayers & ~(1 << root.gameObject.layer);
            heading = root.eulerAngles.y;
            airFloor = root.position.y;
        }

        /// <summary>A foot of the animated figure has just landed: sound it on the surface underfoot.</summary>
        public void Footfall()
        {
            figureHeard = true;
            unheard = 0f;
            if (Grounded && PlanarSpeed>.29f) Sound(Speed01);
        }

        /// <summary>
        /// One footstep sound. The figure and the stride count can both claim the same step in
        /// the moment one takes over from the other; two sounds closer than a running step are one step.
        /// </summary>
        private void Sound(float speed01)
        {
            float now = Time.unscaledTime;
            // A controller brushing a wall or rotating over a bevel is not
            // a new stride. Keep the two possible sound sources on one clock.
            if (now-lastStepSound<Mathf.Max(StepGap,Mathf.Lerp(.24f,.16f,speed01)))return;
            lastStepSound = now;
            MuseumSound.Footstep(Surface, speed01);
        }

        /// <summary>Length of one step at a ground speed, in metres.</summary>
        public static float StepLength(float speed) =>
            Mathf.Lerp(WalkStep, RunStep, Mathf.InverseLerp(WalkStepSpeed, RunStepSpeed, speed));

        /// <summary>
        /// One frame of player-driven movement. <paramref name="stick"/> is in view space (x right, y ahead).
        /// With <paramref name="lockToView"/> the body keeps the view heading and sidesteps (first person);
        /// otherwise it turns into the stick direction and always travels the way it faces (third person).
        /// </summary>
        public void Tick(Vector2 stick, bool run, float viewYaw, bool lockToView, float seconds)
        {
            if (seconds <= 0f) return;
            if (!body.enabled) { Still(); jumpAsked = false; InJump = false; return; }
            float push = stick.magnitude;
            bool moving = push > StickNoise;
            pushing=moving;
            float throttle = moving ? Mathf.Min(push, 1f) : 0f;
            Vector2 aim = moving ? stick / push : Vector2.zero;
            viewLocked = lockToView;
            Vector3 travel;
            if (lockToView)
            {
                // Running is a forward gait: sideways and backward stay at walking pace.
                Running = moving && run && throttle >= RunStick && aim.y > .5f;
                float top = Gait(throttle);
                var local = new Vector3(aim.x * SideShare, 0f, aim.y >= 0f ? aim.y : aim.y * BackShare);
                Vector3 wanted = Quaternion.Euler(0f, viewYaw, 0f) * local * top;
                Vector3 before = planar;
                planar = Damped.Spring(planar, wanted, ref planarRate, Response(wanted.magnitude, planar.magnitude), seconds);
                if (!moving && planar.sqrMagnitude < .0009f) planar = planarRate = Vector3.zero;
                travel = (before + planar) * .5f;
                heading = Damped.SpringAngle(heading, viewYaw, ref turnRate, ViewLockTime, 1440f, seconds);
                forward = Mathf.Max(0f, Vector3.Dot(planar, Facing()));
                forwardRate = 0f;
            }
            else
            {
                Running = moving && run && throttle >= RunStick;
                float target = Gait(throttle);
                if (moving)
                {
                    float wanted = viewYaw + Mathf.Atan2(aim.x, aim.y) * Mathf.Rad2Deg;
                    // Still facing the wrong way: slow down and come round in an arc instead of sliding sideways.
                    float error = Mathf.Abs(Mathf.DeltaAngle(heading, wanted));
                    target *= Mathf.Lerp(1f, TurnSlow, Mathf.InverseLerp(SlowFrom, SlowUntil, error));
                    bool fast = forward > FastAbove;
                    float time = Mathf.Lerp(PivotTime, fast ? RunTurnTime : TurnTime, Mathf.InverseLerp(.2f, .9f, forward));
                    heading = Damped.SpringAngle(heading, wanted, ref turnRate, time, fast ? RunTurnRate : TurnRate, seconds);
                }
                else
                {
                    // Let the turn die away instead of freezing mid-rotation.
                    float fade = Mathf.Exp(-seconds / SettleTime);
                    heading += turnRate * SettleTime * (1f - fade);
                    turnRate *= fade;
                }
                float before = forward;
                forward = Mathf.Max(0f, Damped.Spring(forward, target, ref forwardRate, Response(target, forward), seconds));
                if (!moving && forward < .03f) forward = forwardRate = 0f;
                // Average of the old and new speed: distance covered is then independent of the frame rate.
                travel = Facing() * ((before + forward) * .5f);
                planar = Facing() * forward;
                planarRate = Vector3.zero;
            }
            heading = Mathf.Repeat(heading, 360f);
            root.rotation = Quaternion.Euler(0f, heading, 0f);
            // Limit vertical cadence on the entrance flight. The speed
            // transitions before the first riser and after the last one.
            float stairs=EntranceStairs.Weight(root.position);
            if(stairs>0 && !InJump)
                travel=Vector3.Lerp(travel,Vector3.ClampMagnitude(travel,Running?1.83f:1.13f),stairs);
            Step(travel, seconds);
            // Speed held against a wall is not stored up for the moment the way clears.
            float limit = PlanarSpeed + .5f;
            if (forward > limit) forward = limit;
            if (planar.sqrMagnitude > limit * limit) planar = planar.normalized * limit;
            Footfalls(seconds);
        }

        /// <summary>
        /// Lets go of the controls: the body brakes to a stop on its own. A scripted moment may
        /// turn the body itself meanwhile, so the heading is read back rather than imposed.
        /// </summary>
        public void Ease(float seconds)
        {
            float facing = root.eulerAngles.y;
            if (Mathf.Abs(Mathf.DeltaAngle(heading, facing)) > .01f) { heading = facing; turnRate = 0f; }
            Tick(Vector2.zero, false, heading, viewLocked, seconds);
        }

        /// <summary>
        /// Moves the body along a prepared path with collisions off (guided tour, tram ride).
        /// <paramref name="walking"/> turns it into the direction of travel and sounds its steps;
        /// otherwise it simply faces <paramref name="facing"/>.
        /// </summary>
        public void Carry(Vector3 position, Vector3 velocity, float facing, bool walking, float seconds)
        {
            // Runs even on a frame of no time: the body must be where it is put before the camera is placed.
            seconds = Mathf.Max(0f, seconds);
            Vector3 flat = new(velocity.x, 0f, velocity.z);
            float pace = flat.magnitude;
            if (walking && pace > .2f)
                heading = Damped.SpringAngle(heading, Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg, ref turnRate, PathTurnTime, PathTurnRate, seconds);
            else if (!walking) { heading = facing; turnRate = 0f; }
            heading = Mathf.Repeat(heading, 360f);
            root.SetPositionAndRotation(position, Quaternion.Euler(0f, heading, 0f));
            Velocity = velocity;
            PlanarSpeed = pace;
            Running = false;
            planar = flat; planarRate = Vector3.zero;
            forward = pace; forwardRate = 0f;
            vertical = 0f; airTime = 0f; grounded = true;
            InJump = false; jumpAsked = false;
            if (walking) Footfalls(seconds);
            else { stride = 0f; stepping = false; }
        }

        /// <summary>Places the body somewhere else, at rest.</summary>
        public void Teleport(Vector3 position, float yaw)
        {
            bool live = body.enabled;
            body.enabled = false;
            heading = Mathf.Repeat(yaw, 360f);
            root.SetPositionAndRotation(position, Quaternion.Euler(0f, heading, 0f));
            body.enabled = live;
            Still();
            vertical = 0f; airTime = 0f; grounded = true;
            InJump = false; jumpAsked = false;
            airFloor = position.y;
        }

        private void Still()
        {
            planar = planarRate = Vector3.zero;
            forward = forwardRate = turnRate = 0f;
            Velocity = Vector3.zero;
            PlanarSpeed = 0f;
            Running = false;
            stride = 0f; stepping = false;
        }

        private Vector3 Facing() => Quaternion.Euler(0f, heading, 0f) * Vector3.forward;

        /// <summary>Speed asked for by a shaped stick deflection, honouring the current gait.</summary>
        private float Gait(float throttle) =>
            throttle <= 0f ? 0f :
            Running ? Mathf.Lerp(JogSpeed, RunSpeed, Mathf.InverseLerp(RunStick, 1f, throttle)) :
            Mathf.Lerp(StrollSpeed, WalkSpeed, throttle);

        /// <summary>Spring time for a speed change: quick to walk, longer to wind up a run, firm brakes.</summary>
        private static float Response(float target, float current) =>
            target > current ? (target > FastAbove ? RunUpTime : StartTime) : (current > FastAbove ? RunStopTime : StopTime);

        private bool jumpAsked, pushing;

        /// <summary>Asks for a jump. It is taken on the next step if the body stands on the floor, and forgotten otherwise.</summary>
        public void Jump() => jumpAsked = true;

        /// <summary>True from the step a jump leaves the floor until the body is down again.</summary>
        public bool InJump { get; private set; }

        // (review: a running jump at the head or the foot of a stair stopped dead in mid-air, because only
        // the very collider the jump left could rise or fall with a stair, and the stair flights are colliders of their own).
        // In the air the ground under the body is followed from the floor it left, step by step: a stair, a ramp or the
        // floor beyond them runs on with no step taller than a kerb, while a bench, a plinth or a rail rises at once and a
        // ledge falls away at once.
        private float airFloor;             // the ground under the body: where it stands, or in the air the last ground it passed over
        private float footed;               // the ground the last passed Footing check found
        private Vector3 leftAt;

        private void Step(Vector3 travel, float seconds)
        {
            float fallBefore = vertical;
            bool leap = jumpAsked && grounded && !InJump;
            jumpAsked = false;
            if (leap)
            {
                // Up at the speed that carries the soles JumpHeight high under this gravity.
                vertical = fallBefore = Mathf.Sqrt(2f * Gravity * JumpHeight);
                grounded = false;
                InJump = true;
                airTime = AirGrace;
                airFloor = root.position.y;
                leftAt = root.position;
            }
            else if (grounded) vertical = -(GroundHold + travel.magnitude * SlopeHold);
            else vertical = Mathf.Max(vertical - Gravity * seconds, -FallLimit);
            float drop = grounded ? vertical : (fallBefore + vertical) * .5f;
            Vector3 from = root.position;
            // In the air nothing is stepped onto: the controller's kerb climb would otherwise lift a jumping body onto a bench.
            float offset=InJump?0f:StepHeight;
            if(!Mathf.Approximately(body.stepOffset,offset))body.stepOffset=offset;
            body.Move((KeepFooting(travel * seconds) + Vector3.up * drop * seconds));
            bool landed = body.isGrounded && !(InJump && vertical > 0f);
            // A ceiling or the underside of a stair ends the rise at once.
            if (!landed && vertical > 0f && (body.collisionFlags & CollisionFlags.Above) != 0) vertical = 0f;
            if (!landed && grounded)
            {
                // Walking off a kerb or over the lip of a ramp: step down onto what is just below.
                // The probe starts with its underside 0.13 m above the soles, clear of the lip just left.
                Vector3 chest = root.position + Vector3.up * (body.radius + .1f);
                if (Physics.SphereCast(chest, body.radius * .9f, Vector3.down, out var floor, StepDown + .13f, groundLayers, QueryTriggerInteraction.Ignore)
                    && floor.normal.y > .69f)
                {
                    body.Move(Vector3.down * floor.distance);
                    landed = body.isGrounded;
                }
                if (!landed) vertical = -.5f;
            }
            if (landed)
            {
                if (airTime > HardLanding) Sound(Mathf.InverseLerp(2f, 9f, -fallBefore));
                // A jump that still came down on top of something (the edge of a rail or a sill the look down missed)
                // is undone: the body is put back where it took off.
                if (InJump && root.position.y > airFloor + StepHeight + .05f)
                {
                    body.enabled = false;
                    root.position = from = leftAt;
                    body.enabled = true;
                }
                airTime = 0f;
                InJump = false;
                airFloor = root.position.y;
            }
            else airTime += seconds;
            grounded = landed;
            Velocity = (root.position - from) / seconds;
            PlanarSpeed = new Vector2(Velocity.x, Velocity.z).magnitude;
        }

        /// <summary>
        /// The part of this step's travel that keeps the visitor on ground meant for walking: never over an
        /// edge deeper than <see cref="LedgeDrop"/>, and in a jump never onto anything taller than a kerb above the ground it
        /// is passing over. Against an edge the push is turned along it, so the visitor slides beside a drop instead of sticking.
        /// </summary>
        private Vector3 KeepFooting(Vector3 move)
        {
            move.y = 0f;
            if (move.sqrMagnitude < 1e-8f || !body.enabled) return move;
            if (Footing(move)) return Passed(move);
            foreach (float turn in EdgeTurns)
            {
                Vector3 along = Quaternion.Euler(0f, turn, 0f) * move * Mathf.Cos(turn * Mathf.Deg2Rad);
                if (Footing(along)) return Passed(along);
            }
            return Vector3.zero;
        }

        /// <summary>A move that passed: in the air, the ground it found becomes the ground the next step is measured from.</summary>
        private Vector3 Passed(Vector3 move)
        {
            if (!grounded) airFloor = footed;
            return move;
        }

        /// <summary>
        /// True when the body may move by <paramref name="move"/>: looking down under its next place from a step's height above
        /// the soles (in a jump, above the soles or the ground below them, whichever is higher), there is a floor no deeper than
        /// <see cref="LedgeDrop"/> below the floor it stands on; in a jump that floor is also no taller than a kerb above the
        /// ground the body is passing over, so a stair or a ramp carries the jump on and a bench, a plinth or a rail does not.
        /// </summary>
        private bool Footing(Vector3 move)
        {
            Vector3 next = root.position + move;
            bool airborne = !grounded;
            float floor = airborne ? airFloor : root.position.y;
            float from = (airborne ? Mathf.Max(root.position.y, floor) : root.position.y) + StepHeight + body.radius + .05f;
            float reach = from - body.radius - (floor - LedgeDrop);
            // In a jump the look is as wide as the body, so it also finds the top of a rail the body would come down on.
            if (!Physics.SphereCast(new Vector3(next.x, from, next.z), body.radius * (airborne ? 1f : .9f), Vector3.down, out var ground, reach, groundLayers, QueryTriggerInteraction.Ignore))
                return false;
            footed = ground.point.y;
            return ground.point.y >= floor - LedgeDrop && (!airborne || ground.point.y <= floor + StepHeight);
        }

        private void Footfalls(float seconds)
        {
            if (Grounded && PlanarSpeed > StepSpeed)
            {
                unheard += seconds;
                if (!stepping)
                {
                    // Setting off: the leading foot is already part of the way through its step.
                    stepping = true;
                    stride = FirstStep * StepLength(PlanarSpeed);
                }
                stride += PlanarSpeed * seconds;
                float length = StepLength(PlanarSpeed);
                if (stride < length) return;
                stride = Mathf.Min(stride - length, length * .5f);
                leftFoot = !leftFoot;
                if (!FigureSteps) Sound(Speed01);
            }
            else if (stepping && PlanarSpeed <= StepSpeed)
            {
                // Coming to rest: the trailing foot closes up beside the other one.
                if (Grounded && !FigureSteps && stride > LastStep * StepLength(StrollSpeed) && !pushing) Sound(0f);
                stepping = false;
                stride = 0f;
                leftFoot = !leftFoot;
            }
        }
    }
}
