using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// How a walking figure meets the floor. The animation is authored upright on a
    /// flat plane through the figure's origin. Two things differ in the halls: the
    /// real floor under each foot (ramps, stair runs, and the small gap a character
    /// controller keeps beneath it), and the lean a moving body takes in turns and
    /// when it speeds up or brakes.
    ///
    /// After the animator has posed the skeleton, the pelvis is tipped about the
    /// point the figure stands on and lowered to the deeper foot, each ankle is put
    /// back where the animation planted it plus the floor height found under it,
    /// and the knees are re-bent to fit. Feet keep the orientation the animation
    /// gave them, so soles stay flat while the body leans above them.
    ///
    /// A character controller climbs a kerb in a single frame while the ground under
    /// each foot stays where it was. That jump is taken out of the measured heights, so
    /// the legs absorb the step and the hips rise smoothly instead of popping with the capsule.
    ///
    /// It works on bones the animator rewrites every frame, so nothing accumulates,
    /// and an upright figure on a level floor at its origin is not touched at all.
    /// </summary>
    public sealed partial class VisitorGrounding
    {
        // The probe starts above knee height so a foot that is already inside a
        // step still finds the tread, and reaches only a little below the origin:
        // a floor further down than that is a drop, not something to stand on.
        // A foot is lifted at most one stair rise, and anything taller than a step
        // (a bench, a plinth, a low wall the stride reaches over) is not stood on.
        private const float Above = .55f, Below = .24f, Rise = .35f, Tallest = .42f;
        private const float FootSeconds = .07f, PelvisSeconds = .12f;
        private const float Slack = .001f;
        // Vertical travel a ramp or stair run explains per metre walked; the rest is a step.
        private const float SlopeShare = .75f, StepJump = .02f;

        private Transform hips, leftThigh, leftShin, leftFoot, rightThigh, rightShin, rightFoot;
        private float left, right, pelvis, leftRate, rightRate, pelvisRate;
        private Vector3 lastOrigin;
        private bool placed;
        private Transform leftToe, rightToe;
        private float stature;
        private Contact leftContact, rightContact;

        // The ankle and toe markers sit above the sole. These thresholds are in
        // metres on the 1.80 m visitor, rescaled for each retargeted avatar.
        // A foot carries weight only while both markers are low. Release on
        // toe-off, before the leg reaches its full extension.
        private struct Contact
        {
            private Vector3 planted, offset;
            private bool supports;

            public Vector3 Correct(Vector3 ankle, Transform toe, float origin, float size, float dt, float projectedToe)
            {
                float heel = (ankle.y - origin) / size;
                float forefoot = projectedToe > 0 ? projectedToe : toe ? (toe.position.y - origin) / size : heel - .10f;
                Vector3 shift = Vector3.ProjectOnPlane(planted - ankle, Vector3.up);
                if (supports && (heel > .177f || forefoot > .076f || shift.sqrMagnitude > .011f * size * size))
                    supports = false;
                if (!supports)
                {
                    offset *= Mathf.Exp(-dt / .046f);
                    if (heel < .158f && forefoot < .065f && offset.sqrMagnitude < .0001f)
                    {
                        planted = ankle + offset;
                        supports = true;
                    }
                }
                else offset = shift;
                return Vector3.ClampMagnitude(offset, .087f * size);
            }
        }

        /// <summary>Finds the leg bones of a humanoid. Without all of them the figure is left as animated.</summary>
        public void Bind(Animator animator)
        {
            hips = null;
            if (!animator || !animator.isHuman) return;
            BindStride(animator);
            leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            leftShin = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            leftToe = animator.GetBoneTransform(HumanBodyBones.LeftToes);
            rightToe = animator.GetBoneTransform(HumanBodyBones.RightToes);
            stature = Mathf.Clamp(animator.humanScale * animator.transform.lossyScale.y / 1.03f, .7f, 1.35f);
            rightThigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            rightShin = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (leftThigh && leftShin && leftFoot && rightThigh && rightShin && rightFoot)
                hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        }

        /// <summary>Forgets the surface under the feet, for teleports and seats.</summary>
        public void Reset()
        {
            left = right = pelvis = leftRate = rightRate = pelvisRate = 0f;
            placed = false;
            strideWeight = filteredPace = brakeWindow = 0;
            collecting = false;
            leftContact = rightContact = default;
        }

        /// <summary>
        /// Call from LateUpdate, after the animator posed the skeleton this frame.
        /// <paramref name="figure"/> is the root whose origin the animation treats as the floor.
        /// <paramref name="pitch"/> and <paramref name="roll"/> are the lean in degrees about the
        /// figure's own right and forward axes. With <paramref name="probe"/> the floor under each
        /// foot is measured; <paramref name="layers"/> must not include the figure's own colliders.
        /// </summary>
        public void Apply(Transform figure, float pitch, float roll, bool probe, int layers, float seconds)
        {
            if (!hips || seconds <= 0f) return;
            Vector3 origin = figure.position;
            Vector3 leftAnkle = leftFoot.position, rightAnkle = rightFoot.position;
            Quaternion leftTurn = leftFoot.rotation, rightTurn = rightFoot.rotation;
            PlanStride(figure, probe, seconds, ref leftAnkle, ref rightAnkle, ref leftTurn, ref rightTurn);
            bool balanced = Balance(figure,probe);
            Vector3 leftShift = Vector3.zero, rightShift = Vector3.zero;
            if (!probe || !placed || (origin-lastOrigin).sqrMagnitude > .16f)
                leftContact = rightContact = default;
            if (probe)
            {
                // Probe the actual stride, including the front of each shoe.
                // The controller rides a continuous ramp, the soles stand on treads.
                bool leftFloor = Support(origin, leftAnkle, leftFoot, leftToe, leftTurn, layers, out float l);
                bool rightFloor = Support(origin, rightAnkle, rightFoot, rightToe, rightTurn, layers, out float r);
                if (leftFloor) leftShift = leftContact.Correct(leftAnkle, leftToe, origin.y, stature, seconds, leftTip);
                else leftContact = default;
                if (rightFloor) rightShift = rightContact.Correct(rightAnkle, rightToe, origin.y, stature, seconds, rightTip);
                else rightContact = default;
                if (placed && (leftFloor || rightFloor))
                {
                    // Heights are kept relative to the origin. When the origin steps up or down
                    // a kerb they are shifted the other way, which leaves every foot and the
                    // hips where they were in the world; from there they ease to the new floor.
                    Vector3 moved = origin - lastOrigin;
                    float explained = SlopeShare * Mathf.Sqrt(moved.x * moved.x + moved.z * moved.z);
                    float step = Mathf.Sign(moved.y) * Mathf.Max(0f, Mathf.Abs(moved.y) - explained);
                    if (Mathf.Abs(step) > StepJump)
                    {
                        left = Mathf.Clamp(left - step, -Below, Rise);
                        right = Mathf.Clamp(right - step, -Below, Rise);
                        pelvis = Mathf.Clamp(pelvis - step, -Below, Rise);
                    }
                }
                left = Mathf.SmoothDamp(left, l, ref leftRate, FootSeconds, Mathf.Infinity, seconds);
                right = Mathf.SmoothDamp(right, r, ref rightRate, FootSeconds, Mathf.Infinity, seconds);
                // Smooth release to a lower surface, but never smooth *through*
                // a rising kerb. Let bent knees take the difference between feet.
                if (leftFloor && left<l) {left=l;leftRate=Mathf.Max(0,leftRate);}
                if (rightFloor && right<r) {right=r;rightRate=Mathf.Max(0,rightRate);}
                float baseLift=Mathf.Max(Mathf.Min(l,r),-.052f);
                pelvis = Mathf.SmoothDamp(pelvis,baseLift,ref pelvisRate,PelvisSeconds,Mathf.Infinity,seconds);
            }
            lastOrigin = origin;
            placed = true;
            bool leaning = Mathf.Abs(pitch) + Mathf.Abs(roll) >= .05f;
            bool level = Mathf.Abs(left) < Slack && Mathf.Abs(right) < Slack && Mathf.Abs(pelvis) < Slack;
            if (!balanced && strideWeight < .001f && !leaning && level && leftShift.sqrMagnitude + rightShift.sqrMagnitude < 1e-8f) return;

            var leftTarget=leftAnkle+leftShift+Vector3.up*left;
            var rightTarget=rightAnkle+rightShift+Vector3.up*right;
            float flight=probe?EntranceStairs.Weight(origin)*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.55f,.91f,Mathf.Abs(figure.forward.z))):0;
            if(flight>0 && leftToe && rightToe)
            {
                void Tread(int side,Transform joint,Transform toe,ref Vector3 dest,ref Quaternion rotation)
                {
                    var anchor=EntranceStairs.Place(origin,dest,side,Mathf.Sign(figure.forward.z),stature);
                    var toeDir=rotation*Quaternion.Inverse(joint.rotation)*(toe.position-joint.position);
                    var flat=Quaternion.AngleAxis(40f,figure.right)*figure.forward;
                    rotation=Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(toeDir,flat),flight)*rotation;
                    dest=Vector3.Lerp(dest,anchor,flight);
                }
                Tread(-1,leftFoot,leftToe,ref leftTarget,ref leftTurn);
                Tread(1,rightFoot,rightToe,ref rightTarget,ref rightTurn);
            }
            Vector3 lowered = hips.position + Vector3.up * Mathf.Lerp(pelvis,-.017f,flight);
            if (leaning)
            {
                Quaternion facing = figure.rotation;
                Quaternion tilt = facing * Quaternion.Euler(pitch, 0f, roll) * Quaternion.Inverse(facing);
                Vector3 stand = origin + Vector3.up * pelvis;
                hips.SetPositionAndRotation(stand + tilt * (lowered - stand), tilt * hips.rotation);
            }
            else hips.position = lowered;
            Vector3 ahead = figure.forward;
            if(flight>0)
            {
                // Leave enough knee travel to reach the lower tread without
                // dragging the heel back under the leading edge of the upper one.
                float Drop(Transform thigh,Transform shin,Transform foot,Vector3 target)
                {
                    float length=Vector3.Distance(thigh.position,shin.position)+Vector3.Distance(shin.position,foot.position)-.005f;
                    var gap=thigh.position-target;
                    return gap.y-Mathf.Sqrt(Mathf.Max(.01f,length*length-gap.x*gap.x-gap.z*gap.z));
                }
                float d=Mathf.Max(Drop(leftThigh,leftShin,leftFoot,leftTarget),Drop(rightThigh,rightShin,rightFoot,rightTarget));
                hips.position-=Vector3.up*(Mathf.Clamp(d,0,.09f)*flight);
            }
            Reach(leftThigh, leftShin, leftFoot, leftTarget, leftTurn, ahead);
            Reach(rightThigh, rightShin, rightFoot, rightTarget, rightTurn, ahead);
        }

        private static bool Support(Vector3 origin,Vector3 ankle,Transform joint,Transform toe,
            Quaternion rotation,int layers,out float height)
        {
            bool found=Floor(origin.y,ankle,layers,out height);
            if(toe)
            {
                var axis=rotation*Quaternion.Inverse(joint.rotation)*(toe.position-joint.position);
                axis.y=0;
                if(axis.sqrMagnitude>.00001f)
                {
                    axis.Normalize();
                    if(Floor(origin.y,ankle+axis*.192f,layers,out float front))
                    {height=found?Mathf.Max(height,front):front;found=true;}
                    if(Floor(origin.y,ankle-axis*.055f,layers,out float back))
                    {height=found?Mathf.Max(height,back):back;found=true;}
                }
            }
            if(found)height+=.004f;
            return found;
        }

        // Measured entrance ramp joins the two slabs exactly. Only its tread
        // region gets discrete shoe support. No change to the motor or other halls.
        public static float ContactHeight(Vector3 point)
        {
            if(Mathf.Abs(point.x)<=4.2f && point.z>=18f && point.z<=22f &&
               Mathf.Abs(point.y-(18f-point.z)*.4f)<.018f)
                return -.16f*Mathf.Floor((point.z-18f)/.4f)+.009f;
            if(Mathf.Abs(point.x)<4.2f && point.z> -11 && point.z<18 && Mathf.Abs(point.y)<.018f)
                return .024f;
            if(Mathf.Abs(point.x)<9 && point.z>=22f && point.z<=29f && Mathf.Abs(point.y+1.587f)<.018f)
                return -1.576f;
            return point.y;
        }

        /// <summary>
        /// Finds the floor under a foot. <paramref name="height"/> is relative to the figure's origin,
        /// and 0 where there is nothing to stand on, which leaves the foot as animated.
        /// </summary>
        private static bool Floor(float origin, Vector3 foot, int layers, out float height)
        {
            height = 0f;
            var from = new Vector3(foot.x, origin + Above, foot.z);
            if (!Physics.Raycast(from, Vector3.down, out var hit, Above + Below, layers, QueryTriggerInteraction.Ignore))
                return false;
            // Walls, railings and the sides of plinths are not floors, and neither is furniture.
            float found = ContactHeight(hit.point) - origin;
            if (hit.normal.y < .55f || found > Tallest) return false;
            height = Mathf.Min(found, Rise);
            return true;
        }

        /// <summary>
        /// Two-bone reach: bends hip and knee in the plane the leg already bends in until the
        /// ankle is the right distance from the hip, then swings the leg onto the target.
        /// </summary>
        private static void Reach(Transform thigh, Transform shin, Transform foot, Vector3 target, Quaternion footTurn, Vector3 ahead)
        {
            Vector3 hip = thigh.position, knee = shin.position, ankle = foot.position;
            float upper = Vector3.Distance(hip, knee), lower = Vector3.Distance(knee, ankle);
            if (upper < .01f || lower < .01f) return;
            float reach = Mathf.Clamp(Vector3.Distance(hip, target), .05f, upper + lower - .002f);
            Vector3 axis = Vector3.Cross(ankle - hip, knee - hip);
            // A perfectly straight leg has no bend plane yet: knees bend forward.
            if (axis.sqrMagnitude < 1e-8f) axis = Vector3.Cross(ankle - hip, ahead);
            if (axis.sqrMagnitude < 1e-8f) return;
            axis.Normalize();

            float hipNow = Vector3.Angle(ankle - hip, knee - hip), kneeNow = Vector3.Angle(hip - knee, ankle - knee);
            float hipThen = Mathf.Acos(Mathf.Clamp((upper * upper + reach * reach - lower * lower) / (2f * upper * reach), -1f, 1f)) * Mathf.Rad2Deg;
            float kneeThen = Mathf.Acos(Mathf.Clamp((upper * upper + lower * lower - reach * reach) / (2f * upper * lower), -1f, 1f)) * Mathf.Rad2Deg;
            thigh.rotation = Quaternion.AngleAxis(hipThen - hipNow, axis) * thigh.rotation;
            shin.rotation = Quaternion.AngleAxis(kneeThen - kneeNow, axis) * shin.rotation;
            thigh.rotation = Quaternion.FromToRotation(foot.position - hip, target - hip) * thigh.rotation;
            foot.rotation = footTurn;
        }
    }
}
