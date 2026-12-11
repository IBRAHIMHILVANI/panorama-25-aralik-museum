using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    // The boxes, the seal, the three locks, the notebook, the hand-over.
    //
    // The end of the game in four parts, each kept apart below:
    // 1. the boxes OpenBox: a card with the box's mark and a confirm step; a wrong box says what is wrong with its mark
    // 2. the three locks FinaleShowLocks / FinaleTurnKey on a SealBoard; pays out through the quest like every board
    // nothing can be lost in the ending any more. A wrong box costs no
    // kandil, the seal box glows faintly once the seal has been seen, and the three keys turn by themselves.
    // 3. the notebook LocksOpened: one scripted moment; its outcome is FinishStep(Notebook), which wins Level 2
    // 4. the hand-over FinaleTick: the one, level-triggered owner of the closing chronology
    // Nothing here keeps a fact of the story: what is done is asked of the Journey every time, so a
    // pause, a jump, a restart, a quit or a kill can only ever cut a scene short, never lose its result.
    public sealed partial class MuseumGame
    {
        private const float FinaleDemoBeat = 1.6f;      // unattended playback: how long a box card is read before it answers itself
        private const float FinaleGuard = .6f;          // the card that names the fault ignores "Geri" this long: it appears under the finger that confirmed

        private readonly List<MuseumBox> finaleBoxes = new();   // the boxes of the loaded halls, refreshed whenever a hall loads
        private readonly string[] finalePages = new string[2];
        private SealBoard finaleBoard;
        private RectTransform finaleBoardPage;  // the panel page the lock board was built on
        private Journey finaleFor;         // the story the half-done lock board belongs to
        private int finaleKeys;             // keys already in their locks, kept while the board is closed
        private int finaleCard = -1;        // the box whose card is on screen, -1 none
        private bool finaleCardWrong;       // that card is the one that says what is wrong with the mark
        private float finaleCardAt;         // when it appeared
        private RectTransform finaleCardPage;   // the page of that card: any other panel in its place is not it

        /// <summary>A story session of the approved story. Everything of the finale except the lids of the boxes happens only there.</summary>
        private bool FinaleSession => questOn && !tour && story != null;

        // ------------------------------------------------------------------ 1. the boxes

        /// <summary>
        /// A box in the stone room was chosen (the dispatcher calls this for the three box Spots).
        /// Until the right one is known every box opens the same card: its mark, "Bu sandığı aç" and
        /// "Geri", so a stray tap never costs a kandil. Once it is known the seal box leads on: to the
        /// lock board while a lock is shut, to the notebook while that is unread.
        /// </summary>
        internal void OpenBox(MuseumSite site)
        {
            if (!FinaleSession || !site || momentActive || ui.Modal) return;
            int box = site.number - (int)SpotId.BoxLeft;
            if (box < 0 || box > (int)SpotId.BoxRight - (int)SpotId.BoxLeft) return;
            // A reward left waiting by a board that was dismissed inside its beat is settled first; it may start a scene of its own.
            ClaimReward();
            if (momentActive || ui.Modal) return;
            FinaleRecall();
            if (StepDone(StepId.Box))
            {
                if (site.number != (int)Quest.SealBox) return;
                if (StepDone(StepId.Notebook)) return;
                if (StepDone(StepId.Locks)) { LocksOpened(); return; }
                MuseumSound.Play(Cue.Open);
                FinaleShowLocks();
                return;
            }
            // The choice is offered only while it can be made: after the seal has been seen, with a kandil burning.
            if (!Quest.Ready(story, StepId.Box)) return;
            MuseumSound.Play(Cue.Open);
            FinaleShowCard(box, false);
        }

        /// <summary>
        /// The docked card of a box. Before the choice: what is seen on the lid, and the two buttons.
        /// After a wrong choice: the same card with what is wrong with that mark, and only "Geri".
        /// The mark is drawn whole on the card's stage: the card's own photo frame crops a picture to a
        /// wide band, which would cut the top and the bottom off a square mark, and the mark is the
        /// one thing the player has to compare.
        /// </summary>
        private void FinaleShowCard(int box, bool wrong)
        {
            var text = StoryScript.Spots[box + (int)SpotId.BoxLeft];
            string body = wrong ? (box < StoryScript.BoxWrong.Length ? StoryScript.BoxWrong[box] : "") : text.Body;
            ui.Card(StoryScript.BoxKicker, text.Title, body, null, ui.Dismiss);
            var mark = boxMarks != null && box < boxMarks.Length ? boxMarks[box] : null;
            if (mark) FinaleDrawMark(ui.Stage(Mathf.Clamp(ui.Root.rect.height - 358f, 104f, 168f)), mark);
            if (!wrong) ui.Action(StoryScript.BoxConfirm, () => FinaleConfirm(box), true);
            ui.Action(StoryScript.BoxLeave, FinaleLeave, wrong);
            finaleCard = box; finaleCardWrong = wrong; finaleCardAt = Time.unscaledTime; finaleCardPage = ui.Page;
        }

        /// <summary>True while the card of a box is the panel on screen (not a pause, a collapse or a board that replaced it).</summary>
        private bool FinaleCardShown => finaleCard >= 0 && finaleCardPage && ui.Page == finaleCardPage;

        /// <summary>The whole picture of a mark, fitted into the stage without cropping, on a dark plate with a brass edge.</summary>
        private static void FinaleDrawMark(RectTransform stage, Texture2D mark)
        {
            float room = Mathf.Min(stage.sizeDelta.x, stage.sizeDelta.y), aspect = (float)mark.width / Mathf.Max(1, mark.height);
            var size = aspect >= 1f ? new Vector2(room, room / aspect) : new Vector2(room * aspect, room);
            var middle = new Vector2(.5f, .5f);
            var plate = MuseumKit.Place(stage, "Mark", middle, middle, Vector2.zero, size);
            MuseumKit.Fill(plate, new Color(.012f, .022f, .02f, 1f), 10f);
            var picture = MuseumKit.Box(plate, "Picture", Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f)).gameObject.AddComponent<RawImage>();
            picture.texture = mark; picture.raycastTarget = false;
            MuseumKit.Outline(plate, new Color(MuseumKit.Brass.r, MuseumKit.Brass.g, MuseumKit.Brass.b, .42f), 10f, 1.5f);
        }

        /// <summary>"Bu sandığı aç" on the card of a box.</summary>
        private void FinaleConfirm(int box)
        {
            // Only the card that is on screen can be answered, and only once.
            if (!FinaleSession || finaleCard != box || finaleCardWrong || !FinaleCardShown) return;
            finaleCard = -1;
            if (!Quest.Ready(story, StepId.Box)) { ui.Dismiss(); return; }
            if (box + (int)SpotId.BoxLeft != (int)Quest.SealBox)
            {
                // a wrong box costs nothing. The card says what is wrong with this mark, and "Geri".
                Deny();
                FinaleShowCard(box, true);
                return;
            }
            // The right box. The step's own reward banner is the only one; the locks open under it at once.
            ui.Dismiss();
            if (FinishStep(StepId.Box)) FinaleShowLocks();
        }

        /// <summary>"Geri": leaves the card. It costs nothing.</summary>
        private void FinaleLeave()
        {
            if (finaleCardWrong && Time.unscaledTime < finaleCardAt + FinaleGuard) return;
            ui.Close();
        }

        // ------------------------------------------------------------------ 2. the three locks

        /// <summary>Forgets a half-done lock board when another story is being played.</summary>
        private void FinaleRecall()
        {
            if (ReferenceEquals(finaleFor, story)) return;
            finaleFor = story;
            finaleKeys = 0;
        }

        /// <summary>
        /// The lock board: three locks, each with the sign and the name of its key, in Quest.LockOrder.
        /// Opened under the reward banner of the box step, and again from the seal box's site while a
        /// lock is still shut. Keys already turned in this session are in their locks.
        /// </summary>
        private void FinaleShowLocks()
        {
            Recall();
            FinaleRecall();
            if (!FinaleSession || !Quest.Ready(story, StepId.Locks)) return;
            var text = StoryScript.Boards[(int)StoryBoard.Locks];
            ui.Panel(text.Kicker, text.Title, text.Brief, null, CloseBoard);
            int locks = Quest.LockOrder.Length;
            var icons = new string[locks];
            var names = new string[locks];
            for (int i = 0; i < locks; i++)
            {
                var key = StoryScript.Items[(int)Quest.LockOrder[i]];
                icons[i] = key.Icon; names[i] = key.Name;
            }
            finaleBoard = new SealBoard(ui.Stage(BoardHeight), icons, names, FinaleTurnKey);
            finaleBoardPage = ui.Page;
            finaleKeys = Mathf.Clamp(finaleKeys, 0, locks - 1);
            finaleBoard.Show(finaleKeys, false);
            // the keys turn by themselves, one after another, for every player (a tap only hurries one).
            finaleBoard.Motion.After(1f, FinaleTurnKey);
        }

        /// <summary>
        /// A tap on the lock board: the next key goes into its lock. Nothing can fail and nothing costs
        /// anything. With the third key the rule is run at once (Quest.Complete(Locks) through the quest)
        /// and saved; the board then celebrates for a beat before the banner and the notebook.
        /// </summary>
        private void FinaleTurnKey()
        {
            if (boardReward != null || finaleBoard == null || !Live(finaleBoard.Motion) || !FinaleSession) return;
            // Only the board on screen takes a key: a closed board fades out for a moment and its clock
            // still runs then, so a turn it had scheduled (unattended playback) must not land on it.
            if (!finaleBoardPage || ui.Page != finaleBoardPage) return;
            int locks = Quest.LockOrder.Length;
            finaleKeys = Mathf.Min(finaleKeys + 1, locks);
            finaleBoard.Show(finaleKeys, true);
            if (finaleKeys < locks)
            {
                MuseumSound.Play(Cue.Confirm);
                MuseumSound.Haptic(1);
                finaleBoard.Motion.After(.8f, FinaleTurnKey);
                return;
            }
            finaleKeys = 0;
            if (!QuestSolved(StoryBoard.Locks, 0))
            {
                // The rules did not take it (it cannot happen while the board is offered): the locks are simply shut again.
                Deny();
                finaleBoard.Show(0, false);
                return;
            }
            // The locks are open from this line on, whatever happens to the panel: kept at once, celebrated after.
            Save();
            var text = StoryScript.Boards[(int)StoryBoard.Locks];
            finaleBoard.Celebrate();
            finaleBoard.Say(text.Said, MuseumKit.Success);
            Reward(finaleBoard.Motion, .8f, text.Won, text.Gain);
        }

        // ------------------------------------------------------------------ 3. the notebook

        /// <summary>
        /// The three locks are open: the notebook scene. Called by the dispatcher after the reward banner
        /// of the lock board, and by the seal box's site whenever the locks are open and the notebook is
        /// still unread (the scene was cut short, or the game was left after the locks).
        /// </summary>
        internal void LocksOpened()
        {
            // Ready: the locks are open, the notebook unread, a kandil burns, Level 2, no moment. Anything else would play a scene that gains nothing.
            if (!FinaleSession || momentActive || busy || !Quest.Ready(story, StepId.Notebook)) return;
            StartMoment(FinaleNotebookScene());
        }

        /// <summary>
        /// The visitor turns to the box, the lid goes up, the notebook is lifted out and read: its first
        /// page, then the grandfather's last line, which is the last line of StoryScript.Closing itself.
        /// Nothing is shown as gained before the last line has been read, so the one outcome is the scene's
        /// last statement (momentAfter): cut short, the scene has not happened and the box offers it again.
        /// </summary>
        private IEnumerator FinaleNotebookScene()
        {
            controlLocked = true;
            ui.Letterbox(true); stageBars = true;
            var box = FinaleBox((int)Quest.SealBox);
            if (FinaleLid(box, out Vector3 lid))
            {
                FinaleShot(transform.position, lid, out var position, out var rotation, out float fieldOfView);
                rig.Cinematic(position, rotation, fieldOfView, calm ? 0f : .7f);
                avatar.LookAt(lid);
                yield return FinaleFace(lid, .55f);
            }
            else yield return MomentHold(.3f);
            MuseumSound.Play(Cue.Open);
            if (box) box.Open();
            yield return MomentHold(calm ? .3f : .75f);
            avatar.Play(VisitorGesture.PickUp);
            MuseumSound.Play(Cue.Pickup);
            yield return MomentHold(.8f);
            MuseumSound.Play(Cue.Page);
            var text = StoryScript.Steps[(int)StepId.Notebook];
            finalePages[0] = StoryScript.NotebookFirstPage;
            finalePages[1] = StoryScript.NotebookLastLine;
            yield return MomentTalk(text.Speaker, finalePages, text.Button);
            yield return MomentHold(.35f);
            momentAfter = FinaleNotebookRead;
        }

        /// <summary>The notebook is closed: Level 2 is won. The rules score it and set the chapter; FinaleTick starts the chronology once the result is closed.</summary>
        private void FinaleNotebookRead() => FinishStep(StepId.Notebook);

        /// <summary>
        /// The box with a spot number that stands switched on in a loaded hall, or null (the hall is not
        /// loaded, or the scenes hold no boxes yet). A switched-off box with the same number (a stored
        /// prop, such as the tin box of a 1920 set) is never framed or opened in place of the one on the bench.
        /// </summary>
        private MuseumBox FinaleBox(int spot)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < finaleBoxes.Count; i++)
                {
                    var box = finaleBoxes[i];
                    if (box && box.spot == spot && box.gameObject.activeInHierarchy) return box;
                }
                if (pass == 0) FinaleFindBoxes();
            }
            return null;
        }

        /// <summary>
        /// Where the lid of the seal box is: on the box if it is loaded, else on its bench when the visitor
        /// stands in that hall (scenes generated before the boxes existed). False when there is nothing to frame.
        /// </summary>
        private bool FinaleLid(MuseumBox box, out Vector3 lid)
        {
            if (box)
            {
                // A renderer that is switched off has empty bounds at the world origin: frame the lid itself then.
                lid = box.mark && box.mark.enabled && box.mark.gameObject.activeInHierarchy ? box.mark.bounds.center
                    : box.lid ? box.lid.position : box.transform.position + Vector3.up * .2f;
                return true;
            }
            lid = default;
            int index = (int)Quest.SealBox - (int)SpotId.BoxLeft;
            if (currentRoom != Quest.Steps[(int)StepId.Notebook].Hall || index < 0 || index >= Quest.BoxBenches.Length) return false;
            int bench = Quest.BoxBenches[index];
            if (bench < 0 || bench >= Quest.Benches.Length) return false;
            lid = Quest.Benches[bench] + Vector3.up * .2f;
            return true;
        }

        /// <summary>
        /// A camera for the visitor and a small thing on a bench. Standing at it: over one shoulder,
        /// whichever is clear, then from beside the bench. Called from across the room (the showcase
        /// opens the box from where the finale starts): close on the lid from the visitor's side.
        /// </summary>
        private void FinaleShot(Vector3 visitor, Vector3 thing, out Vector3 position, out Quaternion rotation, out float fieldOfView)
        {
            Vector3 away = visitor - thing;
            away.y = 0;
            float gap = away.magnitude;
            away = gap > .2f ? away / gap : -transform.forward;
            Vector3 side = Vector3.Cross(Vector3.up, away);
            // first choice, a steep look down at the lid from close above (about 57 degrees), so
            // the alcove's wall panels (real photographs, real names) stay out of the notebook's frame (story script: nothing
            // fictional beside real names). The old framings below remain the fallback when neither side is clear.
            for (int s = 1; s >= -1; s -= 2)
            {
                Vector3 above = thing + away * .45f + side * (.35f * s) + Vector3.up * .9f;
                if (!ClearShot(above, thing, visitor)) continue;
                position = above;
                rotation = Quaternion.LookRotation(thing - position, Vector3.up);
                fieldOfView = 40f;
                return;
            }
            position = thing + away * Mathf.Clamp(gap * .55f, .8f, 1.3f) + side * .45f + Vector3.up * .55f;
            float floor = visitor.y;
            for (int i = 0; i < 4 && gap < 3.2f; i++)
            {
                Vector3 candidate = i switch
                {
                    0 => new Vector3(visitor.x, floor + 1.62f, visitor.z) + away * .6f + side * .55f,
                    1 => new Vector3(visitor.x, floor + 1.62f, visitor.z) + away * .6f - side * .55f,
                    2 => thing + away * Mathf.Min(gap * .5f, 1.1f) + side * .8f + Vector3.up * .7f,
                    _ => thing + away * Mathf.Min(gap * .5f, 1.1f) - side * .8f + Vector3.up * .7f
                };
                if (!ClearShot(candidate, thing, visitor)) continue;
                position = candidate;
                break;
            }
            rotation = Quaternion.LookRotation(thing - position, Vector3.up);
            fieldOfView = Mathf.Clamp(2f * Mathf.Atan(.6f / Mathf.Max(.5f, (thing - position).magnitude)) * Mathf.Rad2Deg, 26f, 46f);
        }

        /// <summary>Turns the visitor's body toward a point for a moment, as an encounter turns it toward a speaker.</summary>
        private IEnumerator FinaleFace(Vector3 point, float seconds)
        {
            float end = Time.unscaledTime + seconds;
            yield return null;
            while (Time.unscaledTime < end)
            {
                Vector3 toward = point - transform.position;
                toward.y = 0;
                if (toward.sqrMagnitude > .04f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(toward), Time.unscaledDeltaTime * 300f);
                yield return null;
            }
        }

        // ------------------------------------------------------------------ the lids of the boxes

        /// <summary>
        /// A hall finished loading (called in both stories, in a tour and before any story exists): its
        /// boxes are shut as generated. In a story session whose locks are open the seal box is open
        /// again; everywhere else every box is shut. Every loaded box is set, not only this hall's:
        /// halls stay loaded between sessions.
        /// </summary>
        partial void BoxesLoaded(int room)
        {
            FinaleFindBoxes();
            FinaleSetBoxes();
        }

        private void FinaleFindBoxes()
        {
            finaleBoxes.Clear();
            finaleBoxes.AddRange(FindObjectsByType<MuseumBox>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        }

        private void FinaleSetBoxes()
        {
            bool opened = FinaleSession && Quest.Done(story, StepId.Locks);
            // from the seal scene until the notebook is read, the seal box glows faintly: the visitor knows it now.
            bool known = FinaleSession && Quest.Done(story, StepId.Seal) && !Quest.Done(story, StepId.Notebook);
            for (int i = 0; i < finaleBoxes.Count; i++)
            {
                var box = finaleBoxes[i];
                if (!box) continue;
                box.Set(opened && box.spot == (int)Quest.SealBox);
                box.Glow(known && box.spot == (int)Quest.SealBox);
            }
        }

        // ------------------------------------------------------------------ 4. the hand-over

        /// <summary>
        /// The one owner of the closing chronology in the approved story. Level triggered: whenever both
        /// levels are won (chapter Farewell, Notebook done) and the player is free, the chronology
        /// starts, also after a pause, a quit or a kill cut it short. Nothing else calls ShowFarewell.
        /// The same tick keeps what the finale shows in step with the Journey: the lids, the half-done
        /// lock board of a run that was restarted, and, in unattended playback, the card of a box.
        /// </summary>
        partial void FinaleTick(float seconds, bool modalOpen, bool free)
        {
            // The hand-over comes first, so nothing below can ever stand in its way.
            if (free && story.chapter == Chapter.Farewell && Quest.Done(story, StepId.Notebook)) ShowFarewell();
            FinaleRecall();
            // A restart keeps the Journey object: keys turned in a run that is over are not in the locks of the next.
            if (!Quest.Ready(story, StepId.Locks)) finaleKeys = 0;
            // The lids follow the story, except while the lock board celebrates and while the scene that lifts one is playing.
            if (!momentActive && !modalOpen) FinaleSetBoxes();
            // A card that is no longer the panel on screen (closed, or replaced by a pause or the collapse) is forgotten.
            if (!modalOpen || !FinaleCardShown) finaleCard = -1;
            else if (demo && Time.unscaledTime > finaleCardAt + (finaleCardWrong ? FinaleDemoBeat * 2f : FinaleDemoBeat))
            {
                // Unattended playback: the card of the seal box confirms itself, any other card is left. Neither costs anything.
                if (!finaleCardWrong && finaleCard + (int)SpotId.BoxLeft == (int)Quest.SealBox) FinaleConfirm(finaleCard);
                else { finaleCard = -1; ui.Close(); }
            }
        }

        /// <summary>The notebook's last line has been read in the finale, so the chronology ends on its last date.</summary>
        partial void QuestClosing(ref int entries) => entries = StoryScript.Closing.Length - 1;
    }
}
