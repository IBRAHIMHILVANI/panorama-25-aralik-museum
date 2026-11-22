using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The tram's last metres into the station: it rolls in already braking, rings its
    /// bell, settles on its springs, and opens its two door leaves. The coach carries its
    /// own rolling, brake and idle sound so the visitor hears where the tram is.
    /// </summary>
    public sealed class TramArrival : MonoBehaviour
    {
        [SerializeField] private Transform coach;
        [SerializeField] private Transform approach;
        [SerializeField] private Transform platformStop;
        [SerializeField] private Transform leftDoor, rightDoor;
        [SerializeField] private Collider passageGate;
        [SerializeField] private Vector3 leftOpenOffset = new(-.61f, 0, .04f);
        [SerializeField] private Vector3 rightOpenOffset = new(.61f, 0, .04f);
        [Min(.01f)] [SerializeField] private float approachTime = 5.2f;
        // Matches the door sound: air release, 1.2 s of travel, then the stop.
        [Min(.01f)] [SerializeField] private float doorTime = 1.37f;

        // Braking: the brake eases off towards the stop, so the tram arrives rather than halts.
        private const float BrakeCurve = 2.2f;
        private const float BellAt = .6f, BrakeSoundLead = 1.7f, Dwell = .55f;
        private const float SettleDistance = .03f, SettleTime = .9f;
        private const float RollLevel = .85f, IdleLevel = .4f, BrakeLevel = .75f;

        private enum State { Waiting, Braking, Settling, Opening, Boarding }
        private State state;
        private Vector3 leftClosed, rightClosed;
        private float t, settle = SettleTime;
        private bool ready, bellRung, brakeSounded, reduceMotion;
        private AudioSource roll, idle, brake;
        private float rollLevel, idleLevel, brakeLevel, rollTarget, idleTarget, brakeTarget;

        public bool CanBoard => state == State.Boarding;
        public event Action BoardingOpened;
        public Vector3 TravelOffset => coach && platformStop ? coach.position - platformStop.position : Vector3.zero;

        public void Configure(Transform body, Transform start, Transform stop, Transform left, Transform right, Collider gate)
        {
            coach = body; approach = start; platformStop = stop;
            leftDoor = left; rightDoor = right; passageGate = gate;
        }

        public void SkipArrival()
        {
            if (!ready) return;
            coach.SetPositionAndRotation(platformStop.position, platformStop.rotation);
            leftDoor.localPosition = leftClosed + leftOpenOffset;
            rightDoor.localPosition = rightClosed + rightOpenOffset;
            passageGate.enabled = false;
            state = State.Boarding;
            settle = SettleTime;
            // The moving sounds fade out over the next few frames instead of being cut.
            rollTarget = 0; brakeTarget = 0; idleTarget = IdleLevel;
        }

        public void RestartRide() { if (ready) ResetAtApproach(); }

        private void Awake()
        {
            ready = coach && approach && platformStop && leftDoor && rightDoor && passageGate;
            if (!ready)
            {
                Debug.LogError("Tram arrival is missing its route, gates, or independent door leaves.", this);
                enabled = false;
                return;
            }
            leftClosed = leftDoor.localPosition;
            rightClosed = rightDoor.localPosition;
            BuildSound();
            ResetAtApproach();
        }

        /// <summary>Three voices riding on the coach at the doorway, heard in space as the visitor walks away.</summary>
        private void BuildSound()
        {
            var holder = new GameObject("Tram sound").transform;
            holder.SetParent(coach, false);
            holder.position = (leftDoor.position + rightDoor.position) * .5f - Vector3.up;
            roll = Voice(holder, true); idle = Voice(holder, true); brake = Voice(holder, false);
            SoundBank.Request(SoundRecipes.TramRoll, 2);
            SoundBank.Request(SoundRecipes.TramIdle, 2);
            SoundBank.Request(SoundRecipes.TramBrake, 2);
        }

        private static AudioSource Voice(Transform holder, bool loop)
        {
            var source = holder.gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false; source.loop = loop; source.volume = 0;
            source.spatialBlend = 1; source.dopplerLevel = 0; source.spread = 70;
            source.rolloffMode = AudioRolloffMode.Linear; source.minDistance = 4; source.maxDistance = 18;
            source.priority = 100;
            return source;
        }

        private void ResetAtApproach()
        {
            t = 0f; settle = SettleTime;
            bellRung = brakeSounded = false;
            state = State.Waiting;
            passageGate.enabled = true;
            leftDoor.localPosition = leftClosed;
            rightDoor.localPosition = rightClosed;
            coach.SetPositionAndRotation(approach.position, approach.rotation);
            rollTarget = 0; brakeTarget = 0; idleTarget = 0;
        }

        public void PlayArrival()
        {
            if (!ready || state != State.Waiting)
                return;
            state = State.Braking;
            t = 0;
            rollTarget = RollLevel;
            // Read for every ride: the setting can change in the menu between two arrivals.
            reduceMotion = PlayerPrefs.GetInt("antep-reduce-motion", 0) != 0;
        }

        private void Update()
        {
            float seconds = Time.deltaTime;
            switch (state)
            {
                case State.Braking: Brake(seconds); break;
                case State.Settling:
                    t += seconds;
                    if (t >= Dwell)
                    {
                        state = State.Opening; t = 0;
                        MuseumSound.Play(Cue.Doors);
                    }
                    break;
                case State.Opening: OpenDoors(seconds); break;
            }
            Settle(seconds);
            MixSound();
        }

        private void Brake(float seconds)
        {
            t += seconds;
            float portion = Mathf.Clamp01(t / approachTime);
            float remaining = Mathf.Pow(1f - portion, BrakeCurve);
            coach.SetPositionAndRotation(Vector3.Lerp(platformStop.position, approach.position, remaining),
                Quaternion.Slerp(platformStop.rotation, approach.rotation, remaining));

            // Speed as a share of the entry speed: it drives the pitch and weight of the rolling sound.
            float speed = Mathf.Pow(1f - portion, BrakeCurve - 1f);
            roll.pitch = Mathf.Lerp(.55f, 1f, speed);
            rollTarget = RollLevel * Mathf.Lerp(.3f, 1f, speed);
            if (!bellRung && t >= BellAt)
            {
                bellRung = true;
                MuseumSound.Play(Cue.Bell);
            }
            if (!brakeSounded && t >= approachTime - BrakeSoundLead)
            {
                brakeSounded = true;
                var squeal = SoundBank.Get(SoundRecipes.TramBrake, 2);
                if (squeal) { brake.clip = squeal; brakeTarget = brakeLevel = BrakeLevel; brake.Play(); }
            }
            if (portion < 1f) return;

            state = State.Settling; t = 0;
            settle = reduceMotion ? SettleTime : 0f;
            rollTarget = 0; idleTarget = IdleLevel;
            MuseumSound.Haptic(1);
        }

        /// <summary>The coach rocks back a few centimetres on its springs after the wheels stop.</summary>
        private void Settle(float seconds)
        {
            if (settle >= SettleTime) return;
            settle += seconds;
            Vector3 along = platformStop.position - approach.position;
            if (settle >= SettleTime || along.sqrMagnitude < .0001f) { settle = SettleTime; coach.position = platformStop.position; return; }
            float swing = Mathf.Exp(-5f * settle) * Mathf.Sin(2f * Mathf.PI * 1.7f * settle) * (1f - settle / SettleTime);
            coach.position = platformStop.position - along.normalized * (SettleDistance * swing);
        }

        private void OpenDoors(float seconds)
        {
            t += seconds;
            float opening = Mathf.Clamp01(t / doorTime);
            leftDoor.localPosition = leftClosed + Leaf(leftOpenOffset, opening);
            // The second leaf follows a moment later, as two separate door engines do.
            rightDoor.localPosition = rightClosed + Leaf(rightOpenOffset, Mathf.Clamp01((t - .06f) / doorTime));
            if (opening < 1f)
                return;
            leftDoor.localPosition = leftClosed + leftOpenOffset;
            rightDoor.localPosition = rightClosed + rightOpenOffset;
            passageGate.enabled = false;
            state = State.Boarding;
            MuseumSound.Haptic(0);
            BoardingOpened?.Invoke();
        }

        /// <summary>
        /// One leaf's travel: it first pushes out of the body, then slides with a slow,
        /// heavy start, meets its stop and rebounds a hair before resting.
        /// </summary>
        private static Vector3 Leaf(Vector3 open, float opening)
        {
            float outward = Mathf.SmoothStep(0f, 1f, opening / .22f);
            float run = Mathf.Clamp01((opening - .1f) / .9f);
            float early = Mathf.Clamp01(run / .88f);
            float slide = early < .5f ? 4f * early * early * early : 1f - 4f * (1f - early) * (1f - early) * (1f - early);
            if (run > .88f) slide -= .015f * Mathf.Sin(Mathf.PI * (run - .88f) / .12f);
            return new Vector3(open.x * slide, open.y * slide, open.z * outward);
        }

        private void MixSound()
        {
            float step = Time.unscaledDeltaTime / .2f;
            rollLevel = Mathf.MoveTowards(rollLevel, rollTarget, step * RollLevel);
            idleLevel = Mathf.MoveTowards(idleLevel, idleTarget, step * IdleLevel);
            brakeLevel = Mathf.MoveTowards(brakeLevel, brakeTarget, step * BrakeLevel);
            // The tram is part of the world: it steps back with it behind a panel or under a stinger.
            float world = SoundRig.WorldGain;
            Drive(roll, SoundRecipes.TramRoll, ref rollLevel, world);
            Drive(idle, SoundRecipes.TramIdle, ref idleLevel, world);
            brake.volume = brakeLevel * world;
            if (brakeLevel <= 0f && brake.isPlaying) brake.Stop();
        }

        /// <summary>
        /// A loop plays only while it is audible. It starts as soon as its clip has been rendered,
        /// always from silence: the level is taken back to zero so the fade brings it in.
        /// </summary>
        private static void Drive(AudioSource source, int clipId, ref float level, float world)
        {
            if (level <= 0f)
            {
                if (source.isPlaying) source.Stop();
                return;
            }
            if (source.isPlaying) { source.volume = level * world; return; }
            if (!source.clip) source.clip = SoundBank.Get(clipId, 2);
            if (!source.clip) return;
            level = 0f;
            source.volume = 0f;
            source.Play();
        }

        private void OnDisable()
        {
            if (!ready) return;
            rollLevel = idleLevel = brakeLevel = 0;
            roll.Stop(); idle.Stop(); brake.Stop();
        }
    }
}
