using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Guided-tour transport bar, full-screen transition fade, top notification banner,
    /// bottom hint pill, and projected world-space exhibit pin.
    /// </summary>
    internal sealed partial class MuseumUI
    {
        private const float GuideWidth = 604f, GuideStickGap = 14f;

        private RectTransform guide, fade, toast, hint;
        private CanvasGroup fadeGroup;
        private Action fadeThen, fadeDone;
        private Image guideIcon;
        private Text guideState, guideSpeedText, bannerTitle, bannerNote, hintText;
        private float toastUntil, hintUntil;
        private bool toastOn, hintOn;

        // ------------------------------------------------------------------ guided tour bar

        public void SetGuide(bool on)
        {
            activeGuide = on;
            if (on) ResetTouch();
            RefreshHud();
        }

        public void GuidePause(bool paused)
        {
            guideIcon.sprite = MuseumIcons.Get(paused ? "play" : "pause");
            guideState.text = paused ? "Duraklatıldı" : "Rehber yürüyor";
        }

        public void GuideSpeed(float times) =>
            guideSpeedText.text = "Hız " + times.ToString("0.#", CultureInfo.InvariantCulture) + "×";

        public void TourMap(bool tour) => IconOf(notebookButton, "map").sprite = MuseumIcons.Get("map");

        private void BuildGuide()
        {
            var bottom = new Vector2(.5f, 0f);
            var left = new Vector2(0f, .5f);
            guide = Glass(MuseumKit.Place(hud, "Guided tour", bottom, bottom, new Vector2(0f, Edge), new Vector2(GuideWidth, 76f)), 38f);
            MuseumKit.Tap(guide, "Previous stop", null, left, left, new Vector2(10f, 0f), new Vector2(56f, 56f), () => game.GuideAdvance(-1), false, "back");
            var toggle = MuseumKit.Tap(guide, "Pause or resume", null, left, left, new Vector2(76f, 0f), new Vector2(60f, 60f), game.GuideToggle, true, "pause");
            guideIcon = IconOf(toggle, "pause");
            MuseumKit.Tap(guide, "Next stop", null, left, left, new Vector2(146f, 0f), new Vector2(56f, 56f), () => game.GuideAdvance(1), false, "next");
            MuseumKit.Kicker(MuseumKit.Place(guide, "Caption", left, left, new Vector2(214f, 11f), new Vector2(120f, 16f)), "Rehberli tur", MuseumKit.Brass);
            guideState = MuseumKit.Write(MuseumKit.Place(guide, "State", left, left, new Vector2(214f, -11f), new Vector2(120f, 22f)),
                "Rehber yürüyor", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            MuseumKit.Fit(guideState, 11);
            var speed = MuseumKit.Tap(guide, "Speed", "Hız 1×", left, left, new Vector2(344f, 0f), new Vector2(84f, 56f), () => game.GuideFaster(0), false);
            guideSpeedText = speed.GetComponentInChildren<Text>();
            var right = new Vector2(1f, .5f);
            MuseumKit.Tap(guide, "Walk freely", "Serbest gez", right, right, new Vector2(-10f, 0f), new Vector2(156f, 56f), game.SwitchTour, false, "walk");
            guide.gameObject.SetActive(false);
        }

        private void LayoutGuide()
        {
            float clear = StickAt.x + StickSize * .5f + GuideStickGap + GuideWidth * .5f - safeRect.width * .5f;
            float room = (safeRect.width - GuideWidth) * .5f - Edge;
            guide.anchoredPosition = clear <= room ? new Vector2(Mathf.Max(0f, clear), Edge) : new Vector2(0f, StickAt.y + StickSize * .5f + GuideStickGap);
        }

        // ------------------------------------------------------------------ fade, banners and hints

        public void Fade(float alpha, float seconds, Action then = null)
        {
            alpha = Mathf.Clamp01(alpha);
            for (int guard = 0; fadeThen != null && guard < 4; guard++) FadeFinished();
            fadeThen = then;
            fade.gameObject.SetActive(true);
            fadeGroup.blocksRaycasts = alpha > .01f;
            MuseumMotion.Alpha(fadeGroup, alpha, seconds, alpha <= .001f, fadeDone);
        }

        private void FadeFinished()
        {
            var then = fadeThen;
            fadeThen = null;
            then?.Invoke();
        }

        private void BuildFade()
        {
            fade = Full(root, "Fade");
            Picture(fade, null, Dark).raycastTarget = true;
            fadeGroup = MuseumKit.Group(fade);
            fadeGroup.alpha = 0f; fadeGroup.blocksRaycasts = false;
            fade.gameObject.SetActive(false);
            fadeDone = FadeFinished;
        }

        public void Banner(string title, string note)
        {
            bannerTitle.text = title ?? "";
            bannerNote.text = note ?? "";
            bool noted = !string.IsNullOrEmpty(note);
            const float chrome = 84f;
            float widest = Mathf.Min(540f, safeRect.width - 40f), room = widest - chrome;
            float noteWidth = noted ? bannerNote.preferredWidth : 0f;
            bool wrapped = noteWidth > room;
            float width = Mathf.Clamp(Mathf.Max(bannerTitle.preferredWidth, Mathf.Min(noteWidth, room)) + chrome + 12f, 280f, widest);
            float height = !noted ? 50f : wrapped ? 86f : 66f;
            toast.sizeDelta = new Vector2(width, height);
            var titleRect = (RectTransform)bannerTitle.transform;
            titleRect.offsetMin = new Vector2(66f, noted ? height - 32f : 6f);
            titleRect.offsetMax = new Vector2(-18f, noted ? -9f : -6f);
            Show(bannerNote, noted);

            MuseumMotion.Settle(toast);
            var home = new Vector2(0f, -104f);
            toast.gameObject.SetActive(true);
            toast.SetAsLastSibling();
            MuseumMotion.Alpha(MuseumKit.Group(toast), 1f, .2f);
            MuseumMotion.Slide(toast, home + new Vector2(0f, 18f), home, .32f);
            toastUntil = Time.unscaledTime + 3.7f;
            toastOn = true;
        }

        public void Hint(string text, float seconds = 4f)
        {
            if (string.IsNullOrEmpty(text))
            {
                if (hintOn) { hintOn = false; MuseumMotion.Alpha(MuseumKit.Group(hint), 0f, .2f, true); }
                return;
            }
            hintText.text = text;
            float limit = Mathf.Min(620f, safeRect.width - 60f);
            float wanted = hintText.preferredWidth + 78f;
            hint.sizeDelta = new Vector2(Mathf.Clamp(wanted, 200f, limit), wanted > limit ? 66f : 46f);
            PlaceHint();
            bool fresh = !hintOn;
            hint.gameObject.SetActive(true);
            MuseumMotion.Alpha(MuseumKit.Group(hint), 1f, .22f);
            if (fresh) MuseumKit.Pulse(hint);
            hintUntil = Time.unscaledTime + Mathf.Max(.5f, seconds);
            hintOn = true;
        }

        private void PlaceHint()
        {
            float y = hasInteraction ? 204f : 112f;
            if (!Mathf.Approximately(hint.anchoredPosition.y, y)) { MuseumMotion.Settle(hint); hint.anchoredPosition = new Vector2(0f, y); }
        }

        private void TickNotices(float now)
        {
            if (toastOn && now > toastUntil) { toastOn = false; MuseumMotion.Alpha(MuseumKit.Group(toast), 0f, .3f, true); }
            if (hintOn && now > hintUntil) { hintOn = false; MuseumMotion.Alpha(MuseumKit.Group(hint), 0f, .3f, true); }
        }

        private void BuildNotices()
        {
            var top = new Vector2(.5f, 1f);
            toast = Glass(MuseumKit.Place(safe, "Toast", top, top, new Vector2(0f, -104f), new Vector2(420f, 66f)), 20f);
            var toastGroup = MuseumKit.Group(toast);
            toastGroup.blocksRaycasts = false; toastGroup.alpha = 0f;
            var seal = MuseumKit.Place(toast, "Seal", new Vector2(0f, .5f), new Vector2(0f, .5f), new Vector2(14f, 0f), new Vector2(38f, 38f));
            MuseumKit.Fill(seal, MuseumKit.Brass, 19f);
            MuseumKit.Icon(seal, "rosette", 22f, MuseumKit.BrassInk);
            bannerTitle = MuseumKit.Write(MuseumKit.Box(toast, "Title", Vector2.zero, Vector2.one, new Vector2(66f, 34f), new Vector2(-18f, -9f)),
                "", MuseumKit.Type.Button, MuseumKit.Brass, TextAnchor.MiddleLeft, true);
            MuseumKit.Fit(bannerTitle, 12);
            bannerNote = MuseumKit.Write(MuseumKit.Box(toast, "Note", Vector2.zero, Vector2.one, new Vector2(66f, 9f), new Vector2(-18f, -34f)),
                "", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            bannerNote.lineSpacing = 1f;
            MuseumKit.Fit(bannerNote, 11);
            toast.gameObject.SetActive(false);

            var bottom = new Vector2(.5f, 0f);
            hint = Glass(MuseumKit.Place(safe, "Hint", bottom, bottom, new Vector2(0f, 112f), new Vector2(360f, 46f)), 23f);
            var hintGroup = MuseumKit.Group(hint);
            hintGroup.blocksRaycasts = false; hintGroup.alpha = 0f;
            var badge = MuseumKit.Place(hint, "Badge", new Vector2(0f, .5f), new Vector2(0f, .5f), new Vector2(12f, 0f), new Vector2(28f, 28f));
            MuseumKit.Fill(badge, MuseumKit.Raised, 14f);
            MuseumKit.Icon(badge, "compass", 16f, MuseumKit.Brass);
            hintText = MuseumKit.Write(MuseumKit.Box(hint, "Text", Vector2.zero, Vector2.one, new Vector2(48f, 4f), new Vector2(-18f, -4f)),
                "", MuseumKit.Type.Label, MuseumKit.Parchment, TextAnchor.MiddleLeft);
            MuseumKit.Fit(hintText, 11);
            hint.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ world-space exhibit pin

        private void PlaceMarker()
        {
            if (hudLive && markerSite && markerEyes)
            {
                Vector3 projected = markerEyes.WorldToScreenPoint(markerSite.Point);
                bool visible = projected.z > .1f && projected.x > 0f && projected.x < Screen.width && projected.y > 0f && projected.y < Screen.height;
                if (visible != markerOn) { markerOn = visible; Show(marker, visible); }
                if (visible)
                {
                    markerScreen = new Vector2(projected.x, projected.y);
                    marker.anchoredPosition = markerScreen / unit;
                }
            }
            else if (markerOn)
            {
                markerOn = false;
                Show(marker, false);
            }
        }
    }
}
