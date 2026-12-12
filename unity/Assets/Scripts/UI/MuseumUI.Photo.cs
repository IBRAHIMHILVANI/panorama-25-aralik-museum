using System;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    // The camera button, the viewfinder and the white flash.
    //
    // Three pieces, all built hidden in every mode:
    // the camera button on the play HUD's top row, left of the notebook; it hides with the HUD;
    // the viewfinder a layer of its own above the HUD notices: four corner brackets and a caption
    // around the middle of the screen, a shutter where the action button sits, and
    // a close button where the camera button was. Nothing in it takes a touch
    // except the two buttons, so the look pad underneath stays live;
    // the flash one white sheet above the fade.
    // The viewfinder shows only between Viewfinder(true, …) and Viewfinder(false, …), which only the
    // game's BeginPhoto makes, and only while the play HUD is live and walking. TickPhoto lowers it the
    // frame anything else is true.
    internal sealed partial class MuseumUI
    {
        // Canvas units. Touch targets: the shutter at least 80, everything else at least 56.
        private const float PhotoButtonSize = 56f, PhotoCloseSize = 56f, PhotoShutterSize = 88f;
        private const float PhotoArm = 26f, PhotoStroke = 3f;           // one bracket arm
        private const float PhotoCaptionHeight = 38f, PhotoCaptionGap = 14f;
        private const float PhotoSmallest = 48f, PhotoMargin = 120f;    // bracket half-size limits

        private Button photoButton, photoShutter, photoClose;
        private RectTransform photoLayer, photoControls, photoBrackets, photoCaption, photoFlash;
        private readonly RectTransform[] photoCorners = new RectTransform[4];
        private readonly Image[] photoArms = new Image[8];
        private readonly RectTransform[] photoCaps = new RectTransform[3];
        private Image photoDot;
        private Text photoText;
        private CanvasGroup photoFlashGroup;
        private Action photoOnShutter, photoOnClose;
        private bool photoOn, photoShown, photoLocked;
        private float photoCone = .27f, photoHalf = -1f;

        /// <summary>True while the viewfinder is up.</summary>
        public bool ViewfinderOpen => photoOn;

        /// <summary>
        /// Raises or lowers the viewfinder: brackets, a caption, a shutter button and a close button. The look pad stays live.
        /// Called again while it is up, it changes the caption (and the two actions). Raising is refused
        /// wherever the game says the camera cannot be used (game.PhotoReady), so it cannot appear in the old
        /// story, in a tour or on the title screen, and wherever the play HUD is not live free walking.
        /// </summary>
        public void Viewfinder(bool on, string caption, Action shutter, Action close)
        {
            if (!on)
            {
                if (!photoOn) return;
                photoOn = photoLocked = false;
                photoOnShutter = photoOnClose = null;
                RefreshHud();
                return;
            }
            // Only over live free walking: never under a panel, a dialogue line, the letterbox, the tour bar or a wave.
            if (photoLayer == null || !game.PhotoReady || !hudLive || activeGuide || activeWave) return;
            photoOnShutter = shutter; photoOnClose = close;
            PhotoWrite(caption);
            if (photoOn) return;
            photoOn = true;
            photoLocked = false;
            PhotoPaint();
            RefreshHud();
            // The frame snaps in around the middle of the picture.
            if (photoShown) MuseumMotion.Scale(photoBrackets, 1.16f, 1f, .2f);
        }

        /// <summary>
        /// One white flash over everything. It fires in a story session of the approved story only
        /// (game.PhotoSession), never in the old story, in a tour or on the title screen; inside such a
        /// session it is a service like any other (the shutter, the showcase on the dolly, the fallback button).
        /// </summary>
        public void Flash()
        {
            if (photoFlash == null || !game.PhotoSession) return;
            photoFlash.gameObject.SetActive(true);
            // Softer for a player who asked for reduced motion; the fade is shortened for them as well.
            photoFlashGroup.alpha = MuseumMotion.Reduced ? .45f : .92f;
            MuseumMotion.Alpha(photoFlashGroup, 0f, .32f, true);
        }

        /// <summary>
        /// The game's word on this frame of the viewfinder: whether a subject is in frame (the brackets
        /// turn brass), and how much of the picture the subject test covers, as a fraction of half the
        /// screen height (the brackets are drawn around exactly that).
        /// </summary>
        internal void PhotoFocus(bool locked, float cone)
        {
            if (!photoOn) return;
            if (Mathf.Abs(cone - photoCone) > .002f) { photoCone = cone; PhotoPlace(); }
            if (locked == photoLocked) return;
            photoLocked = locked;
            PhotoPaint();
            if (!locked || !photoShown) return;
            MuseumKit.Pulse(photoBrackets);
            MuseumSound.Haptic(0);
        }

        // ------------------------------------------------------------------ hooks (they run in every mode)

        partial void BuildPhoto()
        {
            var middle = new Vector2(.5f, .5f);

            // The camera button: top row of the play HUD, left of the notebook. A child of the HUD, so it
            // fades and stops taking touches with it. Shown by PhotoOffer only.
            photoButton = HudButton(hud, "Photograph", "camera", Vector2.one, Vector2.one, new Vector2(-Edge - 132f, -14f), PhotoButtonSize, game.BeginPhoto);
            photoCaps[0] = PhotoKey(photoButton.transform, "F");
            photoButton.gameObject.SetActive(false);

            photoLayer = Full(root, "Viewfinder");
            // Leaving the app lowers it; the watch only hears that while the layer is on screen. This runs in
            // MuseumGame.Awake in every mode: a component that could not be added must not stop the game.
            var watch = photoLayer.gameObject.AddComponent<MuseumPhotoWatch>();
            if (watch) watch.Left = PhotoLowered;
            else Debug.LogWarning("Viewfinder: MuseumPhotoWatch could not be added; leaving the app will not lower it.");

            // The brackets and the caption are centred on the screen, where the lens points, not on the safe area.
            var lens = Centre(photoLayer, "Lens", 0f);
            photoBrackets = Centre(lens, "Brackets", 0f);
            for (int i = 0; i < 4; i++)
            {
                bool left = i % 2 == 0, top = i < 2;
                // Both arms start at the corner and reach inward.
                var pivot = new Vector2(left ? 0f : 1f, top ? 1f : 0f);
                photoCorners[i] = MuseumKit.Place(photoBrackets, "Corner", middle, middle, Vector2.zero, Vector2.zero);
                photoArms[i * 2] = PhotoLine(MuseumKit.Place(photoCorners[i], "Across", middle, pivot, Vector2.zero, new Vector2(PhotoArm, PhotoStroke)), null);
                photoArms[i * 2 + 1] = PhotoLine(MuseumKit.Place(photoCorners[i], "Along", middle, pivot, Vector2.zero, new Vector2(PhotoStroke, PhotoArm)), null);
            }
            photoDot = PhotoLine(Centre(photoBrackets, "Centre", 6f), MuseumSprites.Disc);

            photoCaption = Glass(MuseumKit.Place(lens, "Caption", middle, new Vector2(.5f, 0f), Vector2.zero, new Vector2(300f, PhotoCaptionHeight)), PhotoCaptionHeight * .5f);
            var mark = MuseumKit.Icon(photoCaption, "camera", 20f, MuseumKit.Brass).rectTransform;
            mark.anchorMin = mark.anchorMax = new Vector2(0f, .5f); mark.anchoredPosition = new Vector2(26f, 0f);
            photoText = MuseumKit.Write(MuseumKit.Box(photoCaption, "Text", Vector2.zero, Vector2.one, new Vector2(46f, 3f), new Vector2(-20f, -3f)),
                "", MuseumKit.Type.Button, MuseumKit.Parchment, TextAnchor.MiddleLeft, true);
            photoText.lineSpacing = 1f;
            MuseumKit.Fit(photoText, 12);

            // The two buttons keep to the safe area, like the HUD they stand in for.
            photoControls = Full(photoLayer, "Controls");
            // The shutter sits where the action button sits: under the right thumb.
            photoShutter = MuseumKit.Tap(photoControls, "Shutter", null, new Vector2(1f, 0f), new Vector2(1f, .5f), new Vector2(-Edge, Edge + 132f),
                new Vector2(PhotoShutterSize, PhotoShutterSize), null, true, "camera");
            // The game sounds the click together with the flash; the button itself stays silent so the two never double.
            photoShutter.onClick.RemoveAllListeners();
            photoShutter.onClick.AddListener(PhotoPressed);
            Picture(Centre(photoShutter.transform, "Ring", PhotoShutterSize + 14f), MuseumSprites.Ring(.045f),
                new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .85f));
            photoCaps[1] = PhotoKey(photoShutter.transform, "E");
            // Close stands exactly where the camera button was: the same spot raises and lowers.
            photoClose = HudButton(photoControls, "Close viewfinder", "close", Vector2.one, Vector2.one, new Vector2(-Edge - 132f, -14f), PhotoCloseSize, PhotoLowered);
            photoCaps[2] = PhotoKey(photoClose.transform, "F");

            photoLayer.gameObject.SetActive(false);
        }

        partial void BuildFlash()
        {
            photoFlash = Full(root, "Flash");
            Picture(photoFlash, null, Color.white);
            photoFlashGroup = MuseumKit.Group(photoFlash);
            photoFlashGroup.alpha = 0f; photoFlashGroup.blocksRaycasts = photoFlashGroup.interactable = false;
            photoFlash.gameObject.SetActive(false);
        }

        /// <summary>
        /// The end of RefreshHud. Down: only the camera button is decided here. Up: the viewfinder is all
        /// there is to see. Status, action, notebook, view button, key reminders, stick (with its run mark), site pin and
        /// beacon go; the look pad and the pause button stay.
        /// </summary>
        partial void RefreshPhoto(bool live, bool walking)
        {
            if (photoLayer == null) return;
            bool up = photoOn && walking;
            photoShown = up;
            Show(photoLayer, up);
            PhotoOffer();
            // Key legends are for a desk; they go for good at the first touch, like the HUD's own.
            for (int i = 0; i < photoCaps.Length; i++) Show(photoCaps[i], !touchSeen);
            if (!up) return;
            Show(status, false);
            Show(directionChip, false);
            Show(interact, false);
            Show(cameraButton, false);
            Show(notebookButton, false);
            Show(keys, false);
            // The visitor stands: with no stick, a thumb anywhere on the screen turns the view.
            Show(move, false);
            Show(stickBase, false);
            markerOn = false;
            Show(marker, false);
            Show(waypoint, false);
            PhotoPlace();
            PhotoFit();
        }

        partial void TickPhoto(float now, float dt)
        {
            if (photoLayer == null) return;
            // A flash still fading when the session ends (the menu, a tour) is put out, not left over the title.
            if (photoFlash.gameObject.activeSelf && !game.PhotoSession) { photoFlashGroup.alpha = 0f; photoFlash.gameObject.SetActive(false); }
            if (!photoOn)
            {
                // Level triggered: the button follows the story (the camera handed over, a 1920 moment, a wave).
                PhotoOffer();
                if (hudLive && photoButton.gameObject.activeSelf && Input.GetKeyDown(KeyCode.F)) game.BeginPhoto();
                return;
            }
            // Whatever took the play HUD, the walk or the camera away lowers the viewfinder: a panel, a
            // dialogue line, the letterbox, the menu, a jump, a wave, the dolly, a moment, the last kandil.
            if (!hudLive || activeGuide || activeWave || !game.PhotoReady) { PhotoLowered(); return; }
            // The beacon may be switched on again by the story while the viewfinder is up, and Direction
            // shows its chip without going through RefreshHud.
            if (waypoint.gameObject.activeSelf) Show(waypoint, false);
            if (directionChip.gameObject.activeSelf) Show(directionChip, false);
            if (Input.GetKeyDown(KeyCode.F)) { PhotoLowered(); return; }
            if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                photoOnShutter?.Invoke();
        }

        partial void LayoutPhoto()
        {
            if (photoLayer == null) return;
            FitSafe(photoControls);
            photoHalf = -1f;
            PhotoPlace();
            PhotoFit();
        }

        // ------------------------------------------------------------------ parts

        /// <summary>The camera button is on the HUD exactly while the game says the camera can be used and the viewfinder is down.</summary>
        private void PhotoOffer() => Show(photoButton, !photoOn && game.PhotoHeld);

        /// <summary>The shutter was pressed on the screen.</summary>
        private void PhotoPressed()
        {
            MuseumSound.Haptic(1);
            photoOnShutter?.Invoke();
        }

        /// <summary>Asks whoever raised the viewfinder to lower it: the close button, the F key, the level-triggered guard, the app leaving the foreground.</summary>
        private void PhotoLowered()
        {
            var close = photoOnClose;
            close?.Invoke();
            // Raised without a way to close it, it is still never left standing.
            if (photoOn) Viewfinder(false, null, null, null);
        }

        private void PhotoWrite(string caption)
        {
            caption ??= "";
            Show(photoCaption, caption.Length > 0);
            if (photoText.text == caption) return;
            photoText.text = caption;
            PhotoFit();
        }

        /// <summary>The caption is as wide as its line, within the safe area.</summary>
        private void PhotoFit()
        {
            float limit = Mathf.Max(150f, Mathf.Min(620f, safeRect.width - 40f));
            photoCaption.sizeDelta = new Vector2(Mathf.Clamp(photoText.preferredWidth + 70f, 150f, limit), PhotoCaptionHeight);
        }

        /// <summary>Puts the four corners around the part of the picture the subject test covers, and the caption above them.</summary>
        private void PhotoPlace()
        {
            float half = Mathf.Clamp(screen.y * .5f * photoCone, PhotoSmallest, Mathf.Max(PhotoSmallest, screen.y * .5f - PhotoMargin));
            if (Mathf.Abs(half - photoHalf) < .25f) return;
            photoHalf = half;
            for (int i = 0; i < 4; i++)
                photoCorners[i].anchoredPosition = new Vector2(i % 2 == 0 ? -half : half, i < 2 ? half : -half);
            photoCaption.anchoredPosition = new Vector2(0f, half + PhotoCaptionGap);
        }

        /// <summary>Parchment while searching, brass with a subject in frame.</summary>
        private void PhotoPaint()
        {
            Color ink = photoLocked ? MuseumKit.Brass : MuseumKit.Parchment;
            for (int i = 0; i < photoArms.Length; i++) photoArms[i].color = ink;
            photoDot.color = ink;
            photoText.color = ink;
        }

        /// <summary>A light stroke with a dark edge, readable over a white wall and over a dark case alike.</summary>
        private static Image PhotoLine(RectTransform rect, Sprite sprite)
        {
            var image = Picture(rect, sprite, MuseumKit.Parchment);
            var edge = rect.gameObject.AddComponent<Outline>();
            edge.effectColor = new Color(0f, 0f, 0f, .55f);
            edge.effectDistance = new Vector2(1f, -1f);
            return image;
        }

        /// <summary>A key legend hanging under a button, in the style of the HUD's key reminders.</summary>
        private static RectTransform PhotoKey(Transform button, string key)
        {
            var cap = MuseumKit.Place(button, "Key " + key, new Vector2(.5f, 0f), new Vector2(.5f, 1f), new Vector2(0f, -3f), new Vector2(24f, 20f));
            MuseumKit.Fill(cap, MuseumKit.Night, 7f);
            MuseumKit.Outline(cap, MuseumKit.Line, 7f, 1f);
            MuseumKit.Label(cap, key, MuseumKit.Type.Kicker, MuseumKit.Parchment, TextAnchor.MiddleCenter, true);
            return cap;
        }
    }

    /// <summary>
    /// Tells the viewfinder that the app is leaving the foreground (a phone going to the background, a
    /// desktop window losing focus). It lives on the viewfinder layer, which is active only while the
    /// viewfinder is on screen, and is added at run time only (never serialized into a scene).
    /// </summary>
    internal sealed class MuseumPhotoWatch : MonoBehaviour
    {
        public Action Left;

        private void OnApplicationPause(bool paused)
        {
            if (paused) Left?.Invoke();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) Left?.Invoke();
        }
    }
}
