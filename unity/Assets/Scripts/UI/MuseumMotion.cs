using System;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The one clock behind all interface motion. A single hidden object advances every
    /// fade, slide, pop and shake on unscaled time, so motion keeps running while the game
    /// is paused. With "reduce motion" on, movement and scaling are dropped and only short
    /// fades remain.
    /// </summary>
    internal sealed class MuseumMotion : MonoBehaviour
    {
        private const string ReduceSetting = "antep-reduce-motion";
        private enum Kind { Alpha, Slide, Scale, Pulse, Shake }

        private struct Tween
        {
            public Kind kind;
            public RectTransform rect;
            public CanvasGroup group;
            public float time, duration, from, to;
            public Vector2 start, end;
            public bool overshoot, deactivate;
            public Action done;
        }

        private static MuseumMotion runner;
        private static bool reduced;
        private readonly List<Tween> tweens = new(48);
        private readonly List<Tween> finished = new(16);
        private float nextSettingCheck;

        /// <summary>True when the player asked for reduced motion.</summary>
        public static bool Reduced
        {
            get { Ensure(); return reduced; }
        }

        /// <summary>Fades a group. Optionally switches its object off at the end; <paramref name="done"/> runs once when it finishes.</summary>
        public static void Alpha(CanvasGroup group, float to, float seconds, bool deactivate = false, Action done = null)
        {
            if (!group) { done?.Invoke(); return; }
            if (!Ensure() || seconds <= 0f)
            {
                group.alpha = to;
                if (deactivate) group.gameObject.SetActive(false);
                done?.Invoke();
                return;
            }
            runner.Drop(Kind.Alpha, null, group);
            runner.tweens.Add(new Tween
            {
                kind = Kind.Alpha, group = group, from = group.alpha, to = to,
                duration = reduced ? Mathf.Min(seconds, .12f) : seconds, deactivate = deactivate, done = done
            });
        }

        /// <summary>Moves a rect between two anchored positions with a soft landing.</summary>
        public static void Slide(RectTransform rect, Vector2 from, Vector2 to, float seconds)
        {
            if (!rect) return;
            if (!Ensure() || reduced || seconds <= 0f) { if (runner) runner.Drop(Kind.Slide, rect, null); rect.anchoredPosition = to; return; }
            runner.Drop(Kind.Slide, rect, null);
            rect.anchoredPosition = from;
            runner.tweens.Add(new Tween { kind = Kind.Slide, rect = rect, start = from, end = to, duration = seconds });
        }

        /// <summary>Scales a rect uniformly. overshoot adds a small spring past the target.</summary>
        public static void Scale(RectTransform rect, float from, float to, float seconds, bool overshoot = false)
        {
            if (!rect) return;
            if (!Ensure() || reduced || seconds <= 0f) { if (runner) runner.Drop(Kind.Scale, rect, null); rect.localScale = new Vector3(to, to, 1f); return; }
            runner.Drop(Kind.Scale, rect, null);
            runner.Drop(Kind.Pulse, rect, null);
            rect.localScale = new Vector3(from, from, 1f);
            runner.tweens.Add(new Tween { kind = Kind.Scale, rect = rect, from = from, to = to, duration = seconds, overshoot = overshoot });
        }

        /// <summary>Brief pop that draws the eye.</summary>
        public static void Pulse(RectTransform rect)
        {
            if (!rect || !Ensure() || reduced) return;
            runner.Drop(Kind.Pulse, rect, null);
            runner.Drop(Kind.Scale, rect, null);
            runner.tweens.Add(new Tween { kind = Kind.Pulse, rect = rect, duration = .34f });
        }

        /// <summary>Short sideways shake that settles where it started. Reduced motion blinks the element instead.</summary>
        public static void Shake(RectTransform rect)
        {
            if (!rect || !Ensure()) return;
            if (reduced)
            {
                var group = MuseumKit.Group(rect);
                group.alpha = .45f;
                Alpha(group, 1f, .12f);
                return;
            }
            runner.Drop(Kind.Shake, rect, null);
            runner.Drop(Kind.Slide, rect, null);
            runner.tweens.Add(new Tween { kind = Kind.Shake, rect = rect, start = rect.anchoredPosition, duration = .32f });
        }

        /// <summary>Fades in while rising a few units into place.</summary>
        public static void Appear(RectTransform rect, float seconds)
        {
            if (!rect) return;
            var group = MuseumKit.Group(rect);
            if (!Ensure()) { group.alpha = 1f; return; }
            runner.Drop(Kind.Slide, rect, null);
            var home = rect.anchoredPosition;
            group.alpha = 0f;
            Alpha(group, 1f, seconds);
            Slide(rect, home + new Vector2(0, -14f), home, seconds * 1.35f);
        }

        /// <summary>Stops everything running on a rect and leaves it at rest.</summary>
        public static void Settle(RectTransform rect)
        {
            if (!rect || !runner) return;
            for (int kind = (int)Kind.Slide; kind <= (int)Kind.Shake; kind++) runner.Drop((Kind)kind, rect, null);
        }

        private static bool Ensure()
        {
            if (!Application.isPlaying) return false;
            if (runner) return true;
            // Hidden but not "don't save": the object must go away with the play session, not linger in the editor.
            var host = new GameObject("Museum interface motion") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(host);
            runner = host.AddComponent<MuseumMotion>();
            reduced = PlayerPrefs.GetInt(ReduceSetting, 0) != 0;
            return true;
        }

        /// <summary>Removes a running tween of one kind from a target, first resting the target at that tween's end.</summary>
        private void Drop(Kind kind, RectTransform rect, CanvasGroup group)
        {
            for (int i = tweens.Count - 1; i >= 0; i--)
            {
                var t = tweens[i];
                if (t.kind != kind || t.rect != rect || t.group != group) continue;
                tweens.RemoveAt(i);
                if (!t.rect) continue;
                if (kind == Kind.Slide) t.rect.anchoredPosition = t.end;
                else if (kind == Kind.Shake) t.rect.anchoredPosition = t.start;
                else if (kind == Kind.Scale) t.rect.localScale = new Vector3(t.to, t.to, 1f);
                else if (kind == Kind.Pulse) t.rect.localScale = Vector3.one;
            }
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextSettingCheck)
            {
                nextSettingCheck = Time.unscaledTime + .5f;
                reduced = PlayerPrefs.GetInt(ReduceSetting, 0) != 0;
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            for (int i = tweens.Count - 1; i >= 0; i--)
            {
                var t = tweens[i];
                bool alive = t.kind == Kind.Alpha ? t.group : t.rect;
                if (!alive) { tweens.RemoveAt(i); continue; }
                t.time += dt;
                float k = Mathf.Clamp01(t.time / t.duration);
                float ease = 1f - (1f - k) * (1f - k) * (1f - k);
                switch (t.kind)
                {
                    case Kind.Alpha:
                        t.group.alpha = Mathf.Lerp(t.from, t.to, ease);
                        break;
                    case Kind.Slide:
                        t.rect.anchoredPosition = Vector2.LerpUnclamped(t.start, t.end, ease);
                        break;
                    case Kind.Scale:
                    {
                        float shaped = t.overshoot ? Spring(k) : ease;
                        float s = Mathf.LerpUnclamped(t.from, t.to, shaped);
                        t.rect.localScale = new Vector3(s, s, 1f);
                        break;
                    }
                    case Kind.Pulse:
                    {
                        float s = 1f + .1f * Mathf.Sin(k * Mathf.PI) * (1f - k * .35f);
                        t.rect.localScale = new Vector3(s, s, 1f);
                        break;
                    }
                    case Kind.Shake:
                        t.rect.anchoredPosition = t.start + new Vector2(Mathf.Sin(k * Mathf.PI * 6f) * 9f * (1f - k), 0);
                        break;
                }
                if (k < 1f) { tweens[i] = t; continue; }
                tweens.RemoveAt(i);
                if (t.deactivate || t.done != null) finished.Add(t);
            }
            // Completion work can start or cancel other tweens, so it runs once the list is no longer being walked.
            for (int i = 0; i < finished.Count; i++)
            {
                var t = finished[i];
                // An earlier completion in this same pass may already have asked for the group back.
                if (t.deactivate && t.group && !Fading(t.group)) t.group.gameObject.SetActive(false);
                t.done?.Invoke();
            }
            finished.Clear();
        }

        private bool Fading(CanvasGroup group)
        {
            for (int i = 0; i < tweens.Count; i++)
                if (tweens[i].kind == Kind.Alpha && tweens[i].group == group) return true;
            return false;
        }

        /// <summary>Ease that passes the target by a few percent and settles back.</summary>
        private static float Spring(float k)
        {
            const float tension = 1.7f;
            float p = k - 1f;
            return 1f + p * p * ((tension + 1f) * p + tension);
        }
    }
}
