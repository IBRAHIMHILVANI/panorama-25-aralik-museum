using System;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    // Answer buttons inside the dialogue layer, so a question never ends the two-shot.
    //
    // The block sits in the dialogue host (the safe area), between the same side edges as the speech
    // box and straight above it. In units from the bottom of the safe area: the speech box ends at 170,
    // its speaker plate at 187, the answers start at 199. Rows are 64 high with 12 between, so the
    // tallest block (two rows of two answers and the free answer alone in the third) is 216 high and
    // ends at 415. The top bar's lower edge is 50 below the top of the safe area: at 474 on a
    // 1135 x 524 unit phone with no inset, at 446 with a 28-unit home-indicator inset.
    internal sealed partial class MuseumUI
    {
        private const int KeepersMost = 5;                      // four answers and the free one
        private const float KeepersRow = 64f, KeepersGap = 12f;
        private const float KeepersSide = 86f;                  // the speech box's own side inset
        private const float KeepersFoot = 199f;                 // speech box top 170 + half the speaker plate 17 + 12 clear
        private const float KeepersGuard = .4f;                 // seconds before a fresh set of answers takes a tap

        private RectTransform keepersArea;
        private CanvasGroup keepersGroup;
        private readonly RectTransform[] keepersRects = new RectTransform[KeepersMost];
        private readonly Text[] keepersLabels = new Text[KeepersMost];
        private Action<int> keepersPicked;
        private bool keepersOn;
        private int keepersCount, keepersPickFrame = -1;
        private float keepersLiveAt, keepersTypedAt;

        /// <summary>True while answers are on screen.</summary>
        public bool ChoicesOpen => keepersOn;

        /// <summary>
        /// Builds the answer area once, hidden, as the last child of the dialogue host: drawn over the
        /// tap catcher and the speech box, so its buttons take their own touches first. Runs in every
        /// mode; nothing of it is shown until DialogueChoices is called.
        /// </summary>
        partial void BuildChoices()
        {
            keepersArea = MuseumKit.Box(dialogueHost, "Answers", Vector2.zero, new Vector2(1f, 0f),
                new Vector2(KeepersSide, KeepersFoot), new Vector2(-KeepersSide, KeepersFoot + KeepersRow));
            keepersGroup = MuseumKit.Group(keepersArea);
            for (int i = 0; i < KeepersMost; i++)
            {
                int index = i;
                var button = MuseumKit.Tap(keepersArea, "Answer " + (i + 1), " ", Vector2.zero, Vector2.zero, Vector2.zero,
                    new Vector2(240f, KeepersRow), () => KeepersTap(index));
                var rect = (RectTransform)button.transform;
                // Pressed, a button dips about its middle.
                rect.pivot = new Vector2(.5f, .5f);
                keepersRects[i] = rect;
                keepersLabels[i] = button.GetComponentInChildren<Text>();
                var edge = rect.Find("Outline");
                var outline = edge ? edge.GetComponent<Image>() : null;
                if (i < KeepersMost - 1)
                {
                    if (outline) outline.color = MuseumKit.Line;
                }
                else
                {
                    // The free answer costs nothing and must not look like one of the four: an outline, not a filled plate.
                    button.image.color = new Color(MuseumKit.Ink.r, MuseumKit.Ink.g, MuseumKit.Ink.b, .5f);
                    if (outline) { outline.color = MuseumKit.Brass; outline.sprite = MuseumSprites.Stroke(14f, 1.5f); }
                    if (keepersLabels[i]) keepersLabels[i].color = MuseumKit.Brass;
                }
                button.gameObject.SetActive(false);
            }
            keepersArea.gameObject.SetActive(false);
        }

        /// <summary>
        /// Shows up to five answers over the current dialogue line. Four or five: the first four in two
        /// columns and the fifth, the free one, alone in the bottom row and drawn as an outline. Three
        /// or fewer: one full-width row each (replies that are sentences; none is set apart). The line's
        /// own button is hidden; a tap elsewhere only finishes the typing, and so does a tap on an answer
        /// while the question is still being typed. <paramref name="picked"/> receives the index, in the
        /// same call as the tap, and the answers go away. The caller then shows another line or closes
        /// the dialogue. Ignored when no dialogue line is up.
        /// </summary>
        public void DialogueChoices(string[] labels, Action<int> picked)
        {
            if (!keepersArea) return;
            KeepersRemove(false);
            int count = labels == null ? 0 : Mathf.Min(labels.Length, KeepersMost);
            if (!dialogueOn || count == 0) return;
            bool columns = count > 3;
            int rows = columns ? (count + 1) / 2 : count;
            float pitch = KeepersRow + KeepersGap;
            keepersArea.offsetMin = new Vector2(KeepersSide, KeepersFoot);
            keepersArea.offsetMax = new Vector2(-KeepersSide, KeepersFoot + rows * pitch - KeepersGap);
            for (int i = 0; i < KeepersMost; i++)
            {
                var rect = keepersRects[i];
                bool used = i < count;
                if (used)
                {
                    // Row 0 is the top one. In columns the fifth answer has the third row to itself.
                    int row = columns ? i / 2 : i;
                    bool wide = !columns || i == KeepersMost - 1;
                    bool right = !wide && i % 2 == 1;
                    float y = (rows - 1 - row) * pitch;
                    rect.anchorMin = new Vector2(right ? .5f : 0f, 0f);
                    rect.anchorMax = new Vector2(wide || right ? 1f : .5f, 0f);
                    rect.offsetMin = new Vector2(right ? KeepersGap * .5f : 0f, y);
                    rect.offsetMax = new Vector2(wide || right ? 0f : -KeepersGap * .5f, y + KeepersRow);
                    if (keepersLabels[i]) keepersLabels[i].text = string.IsNullOrEmpty(labels[i]) ? " " : labels[i];
                }
                Show(rect, used);
            }
            keepersPicked = picked;
            keepersCount = count;
            keepersOn = true;
            keepersLiveAt = Time.unscaledTime + KeepersGuard;
            // When the question will have finished typing by itself (KeepersTap ignores a tap just after it).
            keepersTypedAt = Time.unscaledTime + Mathf.Max(0f, lineLength - typed) / TypingSpeed;
            Show(nextGroup, false);
            keepersArea.gameObject.SetActive(true);
            keepersGroup.alpha = 0f;
            MuseumMotion.Alpha(keepersGroup, 1f, .22f);
        }

        /// <summary>
        /// Takes an answer as if its button had been pressed, without the guards a finger needs: the
        /// path of unattended playback. Nothing happens when no answers are up or the index is not one of them.
        /// </summary>
        public void KeepersChoose(int index)
        {
            if (!keepersOn || index < 0 || index >= keepersCount) return;
            var picked = keepersPicked;
            // The answers go first: whatever the choice sets off (a new line, the collapse panel) finds them gone.
            KeepersRemove(false);
            keepersPickFrame = Time.frameCount;
            picked?.Invoke(index);
        }

        private void KeepersTap(int index)
        {
            if (!keepersOn) return;
            // A finger that was only hurrying the text along must not answer: while the question is still
            // being typed a tap on an answer finishes the typing, like a tap anywhere else, and the
            // answers take a tap only a moment after they could be read.
            if (!lineComplete)
            {
                AdvanceDialogue();
                keepersLiveAt = Time.unscaledTime + KeepersGuard;
                // This tap completed the line; it will not also finish typing by itself.
                keepersTypedAt = float.NegativeInfinity;
                return;
            }
            float now = Time.unscaledTime;
            if (now < keepersLiveAt) return;
            // The question has just finished typing by itself: a tap this soon after was meant to hurry it,
            // not to answer (a wrong answer costs a kandil). A tap a moment later answers.
            if (now >= keepersTypedAt && now < keepersTypedAt + KeepersGuard) return;
            KeepersChoose(index);
        }

        /// <summary>Takes the answers away. The line's own button comes back only with a new line or when the dialogue closes.</summary>
        private void KeepersRemove(bool lineButton)
        {
            keepersOn = false;
            keepersPicked = null;
            keepersCount = 0;
            if (keepersArea && keepersArea.gameObject.activeSelf) keepersArea.gameObject.SetActive(false);
            if (lineButton && nextGroup) Show(nextGroup, true);
        }

        partial void ClearChoices() => KeepersRemove(true);

        partial void ChoicesHold(ref bool hold)
        {
            // Held while answers are up, and for the rest of the frame in which one was picked: a second
            // finger landing in that frame must not close the line the scene is about to replace.
            if (keepersOn || keepersPickFrame == Time.frameCount) hold = true;
        }
    }
}
