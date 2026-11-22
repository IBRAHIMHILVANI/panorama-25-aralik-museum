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
    public sealed class VisitorGrounding
    {
        // The probe starts above knee height so a foot that is already inside a
        // step still finds the tread, and reaches only a little below the origin:
        // a floor further down than that is a drop, not something to stand on.
        // A foot is lifted at most one stair rise, and anything taller than a step
        // (a bench, a plinth, a low wall the stride reaches over) is not stood on.
        private const float Above = .55f, Below = .24f, Rise = .26f, Tallest = .42f;
        private const float FootSeconds = .07f, PelvisSeconds = .12f;
        private const float Slack = .001f;
        // Vertical travel a ramp or stair run explains per metre walked; the rest is a step.
        private const float SlopeShare = .75f, StepJump = .02f;

        private Transform hips, leftThigh, leftShin, leftFoot, rightThigh, rightShin, rightFoot;
        private float left, right, pelvis, leftRate, rightRate, pelvisRate;
        private Vector3 lastOrigin;
        private bool placed;

        /// <summary>Finds the leg bones of a humanoid. Without all of them the figure is left as animated.</summary>
        public void Bind(Animator animator)
        {
            hips = null;
            if (!animator || !animator.isHuman) return;
            leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            leftShin = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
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
            if (probe)
            {
                bool leftFloor = Floor(origin.y, leftAnkle, layers, out float l), rightFloor = Floor(origin.y, rightAnkle, layers, out float r);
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
                pelvis = Mathf.SmoothDamp(pelvis, Mathf.Min(l, r), ref pelvisRate, PelvisSeconds, Mathf.Infinity, seconds);
            }
            lastOrigin = origin;
            placed = true;
            bool leaning = Mathf.Abs(pitch) + Mathf.Abs(roll) >= .05f;
            bool level = Mathf.Abs(left) < Slack && Mathf.Abs(right) < Slack && Mathf.Abs(pelvis) < Slack;
            if (!leaning && level) return;

            Quaternion leftTurn = leftFoot.rotation, rightTurn = rightFoot.rotation;
            Vector3 lowered = hips.position + Vector3.up * pelvis;
            if (leaning)
            {
                Quaternion facing = figure.rotation;
                Quaternion tilt = facing * Quaternion.Euler(pitch, 0f, roll) * Quaternion.Inverse(facing);
                Vector3 stand = origin + Vector3.up * pelvis;
                hips.SetPositionAndRotation(stand + tilt * (lowered - stand), tilt * hips.rotation);
            }
            else hips.position = lowered;
            Vector3 ahead = figure.forward;
            Reach(leftThigh, leftShin, leftFoot, leftAnkle + Vector3.up * left, leftTurn, ahead);
            Reach(rightThigh, rightShin, rightFoot, rightAnkle + Vector3.up * right, rightTurn, ahead);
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
            float found = hit.point.y - origin;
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
