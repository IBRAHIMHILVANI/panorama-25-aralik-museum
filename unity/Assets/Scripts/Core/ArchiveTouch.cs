using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AntepMuseum
{
    /// <summary>
    /// Touch input for walking and looking. One component, two roles chosen with
    /// <see cref="SetMode"/>:
    /// a movement stick (fixed in its place, or starting wherever the thumb lands inside its zone),
    /// and a look pad that turns drags into degrees of camera rotation. Each instance follows exactly
    /// one finger from press to release, so a second finger on the screen can never jerk
    /// the stick or the view; the two roles together give independent thumbs.
    /// </summary>
    public sealed class ArchiveTouch : MonoBehaviour, IPointerDownHandler, IDragHandler,
        IPointerUpHandler, IInitializePotentialDragHandler
    {
        /// <summary>Thumb travel, in canvas units, from the stick centre to full speed (about 9 mm on a phone).</summary>
        public const float Travel = 64f;

        private const int NoPointer = int.MinValue;
        // Below this fraction of the travel the stick reads as centred, so a resting thumb does not creep.
        private const float DeadZone = .12f;
        // Full speed is reached slightly before the rim, so it does not need a stretched thumb.
        private const float FullAt = .95f;
        // Above 1 the response is gentler near the centre: fine control for slow walking, full speed at the rim.
        private const float Response = 1.4f;
        // Past this multiple of the travel the stick centre trails the thumb, so reversing direction stays quick.
        private const float Trail = 1.15f;
        // Within this slope of straight ahead or back the sideways part is dropped: walking straight is easy.
        private const float StraightSnap = .12f;

        // Degrees of turn per canvas unit of drag at sensitivity 1: half a turn fits a 70 mm swipe on a
        // phone, or about 45 mm when flicked.
        private const float YawPerUnit = .36f, PitchPerUnit = .25f;
        // Seconds of smoothing on the look: removes finger jitter and frame-rate stepping without visible lag.
        private const float LookSmoothing = .03f;
        private const string LookSetting = "antep-look", InvertSetting = "antep-invert";

        private int activePointer = NoPointer, passedPointer = NoPointer;
        private Vector2 origin, lastPosition;
        private Vector2 pendingLook;
        private float pressTime, pressTravel;
        private bool isLookArea;
        private Canvas canvas;
        private RectTransform knob, floatingBase;
        private Rect floatBounds;
        private Vector2 restPosition;
        private bool fixedBase;
        private Vector2 fixedCentre;
        private float travel = Travel;
        private float sensitivity = 1f;
        private bool invert;

        /// <summary>Stick deflection after dead zone and response curve: x right, y forward, length 0 to 1.</summary>
        public Vector2 Movement { get; private set; }

        /// <summary>True while a finger (or the mouse button) is holding this control.</summary>
        public bool Held => activePointer != NoPointer;

        /// <summary>
        /// Stick only: where the thumb is against the stick's centre, in units of the travel to full speed and not clamped,
        /// x right and y forward. Past 1 the thumb has gone beyond the rim (MuseumUI reads a push up there as a sprint).
        /// </summary>
        public Vector2 Thumb { get; private set; }

        /// <summary>
        /// Stick only: <see cref="Thumb"/> at the moment this finger came down. REPAIR 25 Nov 2026 (review): the run mark lies inside
        /// the stick's catch square, so MuseumUI holds a run only for a thumb that started inside the rim and slid there.
        /// </summary>
        public Vector2 Began { get; private set; }

        /// <summary>Look pad only: a short tap that did not turn the view, with its screen position.</summary>
        public Action<Vector2> Tapped;

        /// <summary>
        /// Optional second control (the look pad) that receives a finger this one cannot use
        /// because it is already following another.
        /// </summary>
        public ArchiveTouch Overflow;

        public void SetMode(Canvas sourceCanvas, bool lookArea, RectTransform joystickKnob)
        {
            canvas = sourceCanvas;
            isLookArea = lookArea;
            knob = joystickKnob;
            ReadSettings();
        }

        /// <summary>
        /// Makes the stick float: on press, <paramref name="stickBase"/> jumps under the thumb.
        /// The base must be anchored to the bottom-left corner of a rect that covers the whole
        /// canvas. <paramref name="bounds"/> (canvas units) keeps the drawn base clear of the
        /// screen edges; input is always measured from the thumb's own starting point.
        /// <paramref name="rest"/> is where the base waits between touches.
        /// </summary>
        public void Float(RectTransform stickBase, Rect bounds, Vector2 rest)
        {
            floatingBase = stickBase;
            floatBounds = bounds;
            restPosition = rest;
            fixedBase = false;
            if (floatingBase && !Held) floatingBase.anchoredPosition = rest;
        }

        /// <summary>
        /// Fixed-position mobile virtual joystick with predictable thumb reach. The stick
        /// stands at <paramref name="centre"/> (canvas units from the bottom-left corner of a rect that covers the whole
        /// canvas) and its input is measured from there wherever the thumb lands; <paramref name="reach"/> is the thumb's
        /// travel, in canvas units, from the centre to full speed.
        /// </summary>
        public void Fix(RectTransform stickBase, Vector2 centre, float reach)
        {
            floatingBase = null;
            fixedBase = true;
            fixedCentre = centre;
            travel = Mathf.Max(8f, reach);
            if (stickBase) stickBase.anchoredPosition = centre;
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left)
                return;
            if (activePointer != NoPointer)
            {
                if (Overflow && passedPointer == NoPointer && e.pointerId != activePointer && !Overflow.Held)
                {
                    passedPointer = e.pointerId;
                    Overflow.OnPointerDown(e);
                }
                return;
            }
            activePointer = e.pointerId;
            // A floating stick is centred exactly where the thumb lands, so a touch alone never moves the visitor;
            // a fixed one reads the thumb against its own centre at once.
            origin = lastPosition = fixedBase && !isLookArea ? fixedCentre * Scale : e.position;
            pressTime = Time.unscaledTime;
            pressTravel = 0f;
            if (!isLookArea && (floatingBase || fixedBase)) Deflect(e.position);
            Began = Thumb;
        }

        public void OnInitializePotentialDrag(PointerEventData e) => e.useDragThreshold = false;

        public void OnDrag(PointerEventData e)
        {
            if (e.pointerId == passedPointer && Overflow) { Overflow.OnDrag(e); return; }
            if (e.pointerId != activePointer)
                return;
            if (!isLookArea) { Deflect(e.position); return; }

            // Positions are differenced here rather than trusting the event delta, which also
            // reports movement that happened before this pad took the finger.
            Vector2 moved = (e.position - lastPosition) / Scale;
            lastPosition = e.position;
            pressTravel += moved.magnitude;
            // A quick flick turns further than a slow drag of the same length: precise aim and fast turns in one gesture.
            float speed = moved.magnitude / Mathf.Max(Time.unscaledDeltaTime, 1f / 240f);
            float gain = sensitivity * (1f + .55f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(450f, 1700f, speed)));
            pendingLook.x += moved.x * YawPerUnit * gain;
            pendingLook.y += moved.y * PitchPerUnit * gain * (invert ? -1f : 1f);
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.pointerId == passedPointer)
            {
                passedPointer = NoPointer;
                if (Overflow) Overflow.OnPointerUp(e);
                return;
            }
            if (e.pointerId != activePointer)
                return;
            bool tap = isLookArea && Time.unscaledTime - pressTime < .28f && pressTravel < 14f;
            Rest();
            if (tap) Tapped?.Invoke(e.position);
        }

        /// <summary>
        /// Degrees of look gathered since the last call: x turns right, y looks up. The drag is
        /// released over a few frames, so the total rotation is exact but frame-rate steps are smoothed.
        /// </summary>
        public Vector2 TakeLook()
        {
            if (pendingLook == Vector2.zero) return Vector2.zero;
            float share = 1f - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, .1f) / LookSmoothing);
            Vector2 step = pendingLook * share;
            pendingLook -= step;
            if (pendingLook.sqrMagnitude < .0004f) { step += pendingLook; pendingLook = Vector2.zero; }
            return step;
        }

        /// <summary>Lets go of the finger and clears pending input. Also picks up changed control settings.</summary>
        public void ResetInput()
        {
            Release();
            pendingLook = Vector2.zero;
            ReadSettings();
        }

        private float Scale => Mathf.Max(.01f, canvas ? canvas.scaleFactor : 1f);

        /// <summary>Converts the thumb position into stick output and moves the knob with it.</summary>
        private void Deflect(Vector2 position)
        {
            float scale = Scale;
            Vector2 offset = (position - origin) / scale;
            float length = offset.magnitude;
            if (floatingBase && length > travel * Trail)
            {
                Vector2 pull = offset / length * (length - travel * Trail);
                origin += pull * scale;
                offset -= pull;
                length = travel * Trail;
            }
            Thumb = offset / travel;
            float reach = Mathf.Clamp01(length / travel);
            float strength = reach <= DeadZone ? 0f : Mathf.Pow(Mathf.Clamp01((reach - DeadZone) / (FullAt - DeadZone)), Response);
            Vector2 direction = length > .001f ? offset / length : Vector2.zero;
            if (Mathf.Abs(direction.x) < StraightSnap * Mathf.Abs(direction.y)) direction = new Vector2(0f, Mathf.Sign(direction.y));
            Movement = direction * strength;
            Vector2 reachOut = Vector2.ClampMagnitude(offset, travel);
            if (fixedBase)
            {
                // The knob rides under the thumb as far as the rim.
                if (knob) knob.anchoredPosition = reachOut;
                return;
            }
            if (!floatingBase)
            {
                // A fixed pad shows the deflection at half scale.
                if (knob) knob.anchoredPosition = reachOut * .5f;
                return;
            }
            // The drawn base keeps clear of the screen edges even when the thumb starts right beside one;
            // the knob still sits under the thumb, so near an edge it simply rides off-centre in its ring.
            Vector2 centre = origin / scale, drawn = centre;
            drawn.x = Mathf.Clamp(drawn.x, floatBounds.xMin, Mathf.Max(floatBounds.xMin, floatBounds.xMax));
            drawn.y = Mathf.Clamp(drawn.y, floatBounds.yMin, Mathf.Max(floatBounds.yMin, floatBounds.yMax));
            floatingBase.anchoredPosition = drawn;
            if (knob) knob.anchoredPosition = centre + reachOut - drawn;
        }

        /// <summary>This control's own finger has gone: centre the stick and send the base home.</summary>
        private void Rest()
        {
            activePointer = NoPointer;
            Movement = Thumb = Began = Vector2.zero;
            if (knob) knob.anchoredPosition = Vector2.zero;
            if (floatingBase) floatingBase.anchoredPosition = restPosition;
        }

        /// <summary>Drops every finger, including one handed to the other control, which must not stay held there.</summary>
        private void Release()
        {
            if (passedPointer != NoPointer && Overflow && Overflow.activePointer == passedPointer) Overflow.Rest();
            passedPointer = NoPointer;
            Rest();
        }

        private void ReadSettings()
        {
            sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(LookSetting, 1f), .4f, 2.5f);
            invert = PlayerPrefs.GetInt(InvertSetting, 0) != 0;
        }

        private void OnDisable()
        {
            Release();
            pendingLook = Vector2.zero;
        }

        // A call, a notification or a switch to another app can swallow the finger's release;
        // without this the stick would stay deflected when the player comes back.
        private void OnApplicationFocus(bool focused)
        {
            if (!focused) OnDisable();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) OnDisable();
        }
    }
}
