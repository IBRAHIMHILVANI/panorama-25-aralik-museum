using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    // A full-screen picture under the dialogue layer: film stills, the seal.
    //
    // The layer lies above the play HUD and the notices and under the speech box, the panels and the
    // fade, and it covers the cinematic bars. It never takes a touch. It is built hidden, shown only
    // by Picture, only in a story session of the approved story, and it lets go by itself in every
    // way a scene can be cut short:
    // - a timed picture fades when its seconds are over;
    // - an untimed one is dropped once no scripted scene is running and the play controls are live
    // again (the scene that put it up is gone: a pause, a jump or a restart ended it without its
    // last line, and nothing else would ever take the picture down);
    // - anything at all is dropped at once when no story session of the approved story is running
    // (the title screen, a tour, the old story), and when a session start or a jump outside a
    // scripted scene begins to place the visitor (RefreshQuestHud sees to that one).
    internal sealed partial class MuseumUI
    {
        private const float HudPictureFade = .4f;       // seconds of a cross-fade
        private const float HudPictureOrphan = .5f;     // an untimed picture over live play controls, with no scene running, for this long is a leftover

        private RectTransform hudPictureLayer, hudPictureArea, hudPictureTag;
        private CanvasGroup hudPictureGroup;
        private readonly RawImage[] hudPictureSlot = new RawImage[2];
        private readonly float[] hudPictureAlpha = new float[2];
        private Text hudPictureTagText;
        private int hudPictureFront;
        private bool hudPictureUp, hudPictureWanted, hudPictureTimed, hudPictureTogether;
        private float hudPictureLeft, hudPictureLive, hudPictureShade;

        /// <summary>True while a picture is on screen, its fade in and its fade out included.</summary>
        public bool PictureOpen => hudPictureUp;

        /// <summary>
        /// Cross-fades (about 0.4 s) to a picture that fills the screen, letterboxed to its own shape on
        /// black, with an optional small label in a corner (StoryScript.FilmLabel). With
        /// <paramref name="seconds"/> above zero it fades out by itself after that long; with zero it stays
        /// until it is replaced or until Picture(null, 0). It covers the cinematic bars and stays under
        /// spoken lines. A null picture fades the layer out. Outside a story session of the approved
        /// story nothing is shown.
        /// </summary>
        public void Picture(Texture picture, float seconds, string label = null)
        {
            if (!hudPictureLayer) return;
            if (!picture || !game.HudStory) { hudPictureWanted = false; return; }
            // The same picture asked for again only restarts its clock and its label; anything else comes in over the old one.
            if (!(hudPictureWanted && hudPictureSlot[hudPictureFront].texture == picture))
            {
                var old = hudPictureSlot[hudPictureFront];
                bool was = hudPictureUp && hudPictureAlpha[hudPictureFront] > .01f && old.texture;
                // Two pictures of one shape cover each other exactly: the old one waits underneath and the
                // screen never dips to black between them. Different shapes fade together.
                hudPictureTogether = !was || Mathf.Abs(HudPictureShape(old.texture) - HudPictureShape(picture)) > .01f;
                hudPictureFront = 1 - hudPictureFront;
                var front = hudPictureSlot[hudPictureFront];
                front.texture = picture;
                front.rectTransform.SetAsLastSibling();
                hudPictureAlpha[hudPictureFront] = 0f;
                front.color = new Color(1f, 1f, 1f, 0f);
                HudPictureFit(front);
            }
            hudPictureWanted = true;
            hudPictureTimed = seconds > 0f;
            hudPictureLeft = seconds;
            hudPictureLive = 0f;
            bool tagged = !string.IsNullOrEmpty(label);
            if (tagged && hudPictureTagText.text != label)
            {
                hudPictureTagText.text = label;
                hudPictureTag.sizeDelta = new Vector2(Mathf.Min(hudPictureTagText.preferredWidth + 24f, 520f), 26f);
            }
            Show(hudPictureTag, tagged);
            if (hudPictureUp) return;
            hudPictureUp = true;
            hudPictureShade = 0f;
            hudPictureGroup.alpha = 0f;
            hudPictureLayer.gameObject.SetActive(true);
        }

        partial void BuildPicture()
        {
            hudPictureLayer = Full(root, "Picture");
            hudPictureGroup = MuseumKit.Group(hudPictureLayer);
            hudPictureGroup.alpha = 0f; hudPictureGroup.blocksRaycasts = hudPictureGroup.interactable = false;
            Picture(Full(hudPictureLayer, "Black"), null, Color.black);
            var stills = Full(hudPictureLayer, "Stills");
            for (int i = 0; i < hudPictureSlot.Length; i++)
            {
                var slot = Centre(stills, "Still " + (i + 1), 100f);
                hudPictureSlot[i] = slot.gameObject.AddComponent<RawImage>();
                hudPictureSlot[i].raycastTarget = false;
                hudPictureSlot[i].color = new Color(1f, 1f, 1f, 0f);
            }
            // The corner label keeps to the safe area; the picture itself may run under the notch.
            hudPictureArea = Full(hudPictureLayer, "Label area");
            var corner = new Vector2(0f, 1f);
            hudPictureTag = MuseumKit.Place(hudPictureArea, "Label", corner, corner, new Vector2(Edge, -16f), new Vector2(220f, 26f));
            MuseumKit.Fill(hudPictureTag, new Color(0f, 0f, 0f, .55f), 13f);
            hudPictureTagText = MuseumKit.Write(MuseumKit.Box(hudPictureTag, "Text", Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-12f, 0f)),
                "", MuseumKit.Type.Caption, new Color(MuseumKit.Parchment.r, MuseumKit.Parchment.g, MuseumKit.Parchment.b, .92f), TextAnchor.MiddleLeft);
            MuseumKit.Fit(hudPictureTagText, 10);
            hudPictureTag.gameObject.SetActive(false);
            hudPictureLayer.gameObject.SetActive(false);
        }

        partial void TickPicture(float now, float dt)
        {
            if (!hudPictureUp) return;
            // No story session of the approved story: the title screen, a tour and the old story never show what a scene left behind.
            if (!game.HudStory) { HudPictureClear(); return; }
            if (hudPictureWanted)
            {
                if (hudPictureTimed) { if ((hudPictureLeft -= dt) <= 0f) hudPictureWanted = false; }
                else
                {
                    // An untimed picture belongs to a scripted scene. With none running and the play controls live, it has lost its scene.
                    hudPictureLive = hudLive && !game.HudStaged ? hudPictureLive + dt : 0f;
                    if (hudPictureLive > HudPictureOrphan) hudPictureWanted = false;
                }
            }
            float step = dt / (MuseumMotion.Reduced ? .12f : HudPictureFade);
            hudPictureShade = Mathf.MoveTowards(hudPictureShade, hudPictureWanted ? 1f : 0f, step);
            if (!Mathf.Approximately(hudPictureGroup.alpha, hudPictureShade)) hudPictureGroup.alpha = hudPictureShade;
            int back = 1 - hudPictureFront;
            hudPictureAlpha[hudPictureFront] = Mathf.MoveTowards(hudPictureAlpha[hudPictureFront], 1f, step);
            if (hudPictureTogether || hudPictureAlpha[hudPictureFront] >= 1f)
                hudPictureAlpha[back] = hudPictureTogether ? Mathf.MoveTowards(hudPictureAlpha[back], 0f, step) : 0f;
            for (int i = 0; i < hudPictureSlot.Length; i++)
            {
                var color = hudPictureSlot[i].color;
                if (Mathf.Approximately(color.a, hudPictureAlpha[i])) continue;
                color.a = hudPictureAlpha[i];
                hudPictureSlot[i].color = color;
                if (hudPictureAlpha[i] <= 0f && i == back) hudPictureSlot[i].texture = null;
            }
            if (!hudPictureWanted && hudPictureShade <= 0f) HudPictureClear();
        }

        partial void LayoutPicture()
        {
            if (!hudPictureLayer) return;
            FitSafe(hudPictureArea);
            for (int i = 0; i < hudPictureSlot.Length; i++) HudPictureFit(hudPictureSlot[i]);
        }

        /// <summary>Width over height of a picture.</summary>
        private static float HudPictureShape(Texture picture) => picture.width / (float)Mathf.Max(1, picture.height);

        /// <summary>Sizes a still to the largest rectangle of its own shape that fits the screen; black shows around it.</summary>
        private void HudPictureFit(RawImage still)
        {
            if (!still.texture) return;
            float shape = HudPictureShape(still.texture);
            float width = Mathf.Min(screen.x, screen.y * shape);
            still.rectTransform.sizeDelta = new Vector2(width, width / shape);
        }

        /// <summary>Takes the layer away at once and lets go of the pictures.</summary>
        private void HudPictureClear()
        {
            hudPictureUp = hudPictureWanted = hudPictureTimed = false;
            hudPictureShade = hudPictureLive = 0f;
            hudPictureGroup.alpha = 0f;
            for (int i = 0; i < hudPictureSlot.Length; i++)
            {
                hudPictureAlpha[i] = 0f;
                hudPictureSlot[i].texture = null;
                hudPictureSlot[i].color = new Color(1f, 1f, 1f, 0f);
            }
            hudPictureLayer.gameObject.SetActive(false);
        }
    }
}
