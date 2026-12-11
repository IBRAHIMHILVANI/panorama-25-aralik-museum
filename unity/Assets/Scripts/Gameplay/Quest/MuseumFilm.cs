using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    // The grandfather's film in the Sinevizyon and the card that starts the
    // canlandırma. The picture layer (ui.Picture) is the hud's; ShowSeal is in MuseumGame.Quest.cs.
    //
    // One scripted moment in the framing of the old screen scene. Each line of StoryScript.Film is a
    // subtitle under its own still; the seal on the lid of the tin box is glimpsed for a second; the
    // lamp dies; the card says honestly who the visitor is about to meet. The step is finished in
    // momentAfter, so a film cut short (Escape, a panel, a jump, the menu) has simply not been watched
    // and the cinema offers it again. With no still at all it is a talk scene in front of the hall's
    // own screen.
    public sealed partial class MuseumGame
    {
        // The reviewed view of the old screen scene: from the back of the aisle, the lit screen and the rows before it.
        private static readonly Vector3 FilmSeat = new(-52.15f, -2.38f, -.11f), FilmAim = new(-44.6f, -2.5f, .14f);
        private const float FilmSealSeconds = 1f;       // the glimpse of the seal
        private const float FilmDarkSeconds = 2f;       // the projector's lamp is out
        private const float FilmCardSeconds = 6f;       // the card that starts the reenactment
        private const float FilmCardFirm = 2.5f;        // how much of that no tap can cut short

        private CinemaFilm filmScreen;      // the hall's screen, while the film runs on it
        private FilmReel filmReel;          // the film's clips, in which the grandfather says the lines himself
        private bool filmRolls;             // the clip of the line that is up now is running
        private FilmReel nextReel;
        private int warming = -1;
        private const float FilmRollWait = 5f;        // a clip that has not opened by then is passed over: the line keeps its still
        private const float FilmRollOn = .15f;          // a clip that has ended hands over to the next line after this long: the film runs on like a film
        private bool filmUp;                // a still or the seal may be on the picture layer and on the hall's screen
        private Coroutine filmWatch;
        private Coroutine filmMoment;       // the moment the film runs as, from the frame after it starts

        /// <summary>True while the film is the moment that runs.</summary>
        private bool FilmOn => filmMoment != null && momentRoutine == filmMoment;

        /// <summary>The cinema site was chosen with the film still to watch.</summary>
        internal void OpenFilm(MuseumSite site)
        {
            if (momentActive || !questOn || tour || story == null) return;
            // A film that ended in this very frame may not have been taken down yet.
            if (filmWatch != null) { StopCoroutine(filmWatch); filmWatch = null; }
            FilmDown();
            StartMoment(FilmFlat(FilmScene()));
            // A film that failed in its very first step has already ended, and the moment's handle is stale.
            filmMoment = momentActive ? momentRoutine : null;
            if (filmMoment != null) filmWatch = StartCoroutine(FilmWatch());
        }

        /// <summary>
        /// Whatever ends the film, the moment system hands back the controls, the camera, the bars, the
        /// speech box and the ink. It knows nothing of the picture layer or of the hall's screen: this
        /// looks every frame and takes both down as soon as the film is no longer the moment that runs.
        /// </summary>
        private IEnumerator FilmWatch()
        {
            while (FilmOn) yield return null;
            filmWatch = null;
            filmMoment = null;
            FilmDown();
        }

        /// <summary>
        /// Runs the film and every part it waits on (the holds, each line, the seal) inside this one
        /// coroutine, instead of handing each part to Unity as a coroutine of its own. Unity may keep a
        /// yielded part running after the moment that waited on it was stopped. A line left running that
        /// way wakes when the next scene's speech moves on, closes that scene's speech box, and lets the
        /// film go on over it: its stills, its lines, its card, and an outcome that scene would then hand
        /// out. Here a stopped film has nothing left running, and this coroutine itself ends the next
        /// frame if Unity keeps it. A part that throws ends the film without its outcome instead of
        /// leaving the visitor behind the bars, where on a phone no pause button can be reached.
        /// </summary>
        private IEnumerator FilmFlat(IEnumerator script)
        {
            var parts = new Stack<IEnumerator>();
            parts.Push(script);
            while (parts.Count > 0)
            {
                var part = parts.Peek();
                bool more;
                try { more = part.MoveNext(); }
                catch (Exception problem) { Debug.LogException(problem); break; }
                if (!more) { parts.Pop(); continue; }
                if (part.Current is IEnumerator nested) { parts.Push(nested); continue; }
                yield return part.Current;
                // From its second frame the film knows its moment: once that is over, nothing of it runs on.
                if (!FilmOn) yield break;
            }
        }

        private IEnumerator FilmScene()
        {
            controlLocked = true;
            ui.Letterbox(true); stageBars = true;
            ui.Hint(null, 0);
            rig.Cinematic(FilmSeat, Quaternion.LookRotation(FilmAim - FilmSeat, Vector3.up), 54f, calm ? 0f : .9f);
            MuseumSound.Play(Cue.Open);
            filmScreen = FindFirstObjectByType<CinemaFilm>();
            yield return MomentHold(.6f);

            string[] lines = StoryScript.Film;
            int total = lines != null ? lines.Length : 0;
            // A film already seen once (a restart to the prologue) plays its first line only. The seal and the card are never left out.
            int count = Quest.Is(story, Flag.FilmSeenOnce) ? Mathf.Min(total, 1) : total;
            // The seal is glimpsed just before the line that tells of the tin box; a shorter film shows it before its last line.
            int sealBefore = Mathf.Min(StoryScript.FilmSealLine, total - 1);
            string lastButton = StoryScript.Steps[(int)StepId.Film].Button;
            float beat = calm ? .15f : .35f;
            bool glimpsed = false;
            Texture2D still = null;
            for (int i = 0; i < count; i++)
            {
                bool cut = i == sealBefore;
                if (cut) { yield return FilmSeal(); glimpsed = true; }
                // a line that has its clip is shown moving and said by the clip itself.
                yield return FilmRoll(i);
                // One still per line. A line without its own keeps the one before it.
                var next = filmStills != null && i < filmStills.Length && filmStills[i] ? filmStills[i] : still;
                if (filmRolls)
                {
                    still = null;       // a still that follows a clip is laid afresh
                    filmUp = true;
                    FilmPicture(filmReel.Picture, StoryScript.FilmLabel);
                    FilmOnScreen(filmReel.Picture, calm ? 0f : .5f);
                    FilmRollStart();
                    yield return MomentHold(beat);
                    // Open one clip ahead while the current line is playing.
                    // A device with a single decoder can still use the normal load path.
                    if(i+1<count) WarmFilm(i+1);
                    if (demo)
                    {
                        // Unattended playback proves the clip: it lets it run for a moment, notes how far it got and films it.
                        yield return MomentHold(1.3f);
                        Debug.Log($"Antep film: line {i + 1} of {count} is shown by its clip, {(filmReel ? filmReel.Seconds : 0):F2} s played, rolling {(filmReel && filmReel.Rolling)}");
                        yield return ShowcaseCue("film_clip" + (i + 1), false);
                    }
                }
                else if (next && (cut || next != still))
                {
                    if (demo) Debug.Log($"Antep film: line {i + 1} of {count} is shown by its still (no clip was ready)");
                    still = next;
                    filmUp = true;
                    FilmPicture(still, StoryScript.FilmLabel);
                    FilmOnScreen(still, calm ? 0f : .5f);
                    // The picture first, then its words.
                    yield return MomentHold(beat);
                }
                else if (cut)
                {
                    // No still to come back to: the hall's screen takes its own picture again while the seal fades.
                    FilmOnScreen(null, 0f);
                    yield return MomentHold(beat);
                }
                // One line at a time, so that a still and its words stay together. The last button is the step's own.
                talkSingle[0] = lines[i] ?? "";
                // The film runs through by itself: a line moves on when its clip is over. Without a clip the line waits for the tap, as before.
                talkAuto = filmRolls ? FilmRolledOut : null;
                yield return MomentTalk(StoryScript.FilmSpeaker, talkSingle, i == count - 1 ? lastButton : null);
                talkAuto = null;
                FilmRollRest();
            }
            if (!glimpsed) yield return FilmSeal();

            // The projector's lamp dies: the picture goes, then the hall.
            FilmDown();
            ui.Fade(1, calm ? .25f : .6f); stageFaded = true;
            yield return MomentHold(FilmDarkSeconds);
            ui.Fade(0, calm ? .3f : 1.1f); stageFaded = false;
            MuseumSound.Play(Cue.Chapter);
            MuseumSound.Haptic(2);
            ui.Chapter(StoryScript.Fiction.Kicker, StoryScript.ReenactmentTitle, StoryScript.ReenactmentBody, FilmCardSeconds);
            // Time to read it. After the first seconds a tap moves on; the card itself stays for its own time.
            yield return MomentHold(FilmCardFirm);
            yield return MomentHold(FilmCardSeconds + .6f - FilmCardFirm, true);
            momentAfter = () =>
            {
                if (story == null) return;
                Quest.Raise(story, Flag.FilmSeenOnce);
                FinishStep(StepId.Film);
            };
        }

        /// <summary>The seal on the lid fills the screen for a second: the picture the visitor has to know again at the end.</summary>
        private IEnumerator FilmSeal()
        {
            FilmRollRest();
            filmUp = true;
            try { ShowSeal(FilmSealSeconds); } catch (Exception problem) { Debug.LogException(problem); }
            if (sealArt) FilmOnScreen(sealArt, calm ? 0f : .2f);
            yield return MomentHold(FilmSealSeconds);
        }

        // The pictures are dressing. Whatever goes wrong in the picture layer or on the hall's screen is
        // reported and passed over: a film that stopped half way would leave the visitor behind the bars
        // with no control on the screen.

        /// <summary>A still on the picture layer with the film's corner label; null takes the picture away.</summary>
        private void FilmPicture(Texture picture, string label)
        {
            try { ui.Picture(picture, 0f, label); } catch (Exception problem) { Debug.LogException(problem); }
        }

        /// <summary>The same picture on the hall's screen, if the hall has one; null gives the screen its own picture back.</summary>
        private void FilmOnScreen(Texture picture, float seconds)
        {
            if (!filmScreen) return;
            try { if (picture) filmScreen.Show(picture, seconds); else filmScreen.Clear(); }
            catch (Exception problem) { Debug.LogException(problem); }
        }

        private void WarmFilm(int line)
        {
            try
            {
                var next=FilmReel.ClipOf(line);
                if (!next) return;
                if (!nextReel) nextReel=new GameObject("Film preload").AddComponent<FilmReel>();
                nextReel.Load(next);
                warming=line;
            }
            catch(Exception error)
            {
                warming=-1;
                Debug.LogWarning("Cinema preload: "+error.Message);
            }
        }

        /// <summary>
        /// Opens the clip of a line and waits, briefly, until it can start. <see cref="filmRolls"/> says how it went:
        /// false leaves the line to its still and its recorded voice. Nothing here can end the film.
        /// </summary>
        private IEnumerator FilmRoll(int line)
        {
            filmRolls = false;
            if(nextReel && warming==line)
            {
                warming=-1;
                // A prepared target has not been shown or heard yet.
                if(nextReel.Ready)
                {
                    (filmReel,nextReel)=(nextReel,filmReel);
                    filmRolls=true;
                    yield break;
                }
                Destroy(nextReel.gameObject);
                nextReel=null;
            }
            try
            {
                var clip = FilmReel.ClipOf(line);
                if (!clip) yield break;
                if (!filmReel) filmReel = new GameObject("Film reel").AddComponent<FilmReel>();
                filmReel.Load(clip);
            }
            catch (Exception problem) { Debug.LogException(problem); yield break; }
            float until = Time.unscaledTime + FilmRollWait;
            while (filmReel && !filmReel.Ready && !filmReel.Broken && Time.unscaledTime < until) yield return null;
            filmRolls = filmReel && filmReel.Ready;
            if (!filmRolls) FilmRollRest();
        }

        private bool FilmRolledOut() => filmRolls && filmReel && filmReel.Ended(FilmRollOn);

        /// <summary>The clip starts: from here it says the line, so the speech box neither speaks it nor shows his portrait.</summary>
        private void FilmRollStart()
        {
            try { ui.FilmSpeaks = true; filmReel.Roll(); }
            catch (Exception problem) { Debug.LogException(problem); }
        }

        /// <summary>The clip of the line that was up stops, and the speech box speaks for itself again.</summary>
        private void FilmRollRest()
        {
            filmRolls = false;
            try { ui.FilmSpeaks = false; if (filmReel) filmReel.Rest(); }
            catch (Exception problem) { Debug.LogException(problem); }
        }

        /// <summary>Takes the film off the picture layer and off the hall's screen. Does nothing when nothing of it is up.</summary>
        private void FilmDown()
        {
            talkAuto = null;
            FilmRollRest();
            warming=-1;
            if(nextReel) Destroy(nextReel.gameObject);
            nextReel=null;
            if (!filmUp) return;
            filmUp = false;
            FilmPicture(null, null);
            FilmOnScreen(null, 0f);
            filmScreen = null;
        }
    }
}
