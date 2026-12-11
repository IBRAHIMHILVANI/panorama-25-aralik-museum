using System;
using System.Collections;
using UnityEngine;

namespace AntepMuseum
{
    // Every talk with a person, the two three-question doors,
    // Hanife's choice, fetch and deliver, and who stands in a hall with a lit kandil.
    //
    // Where the words come from. Every line is read from StoryScript; this file holds none.
    // Steps[step].Lines is what a person says when the step is performed, .Wait what they say while
    // it cannot be done yet, .Button the label under their last line before they act. Five scenes
    // also speak AFTER the step's outcome (the closing lines of the two doors, Zeliha Hanım's
    // send-off, Arabacı Hasan's closing line, Gülsüm Ana's last words after the reply) and Kâtip
    // Sabri has an on-time and a late opener. They are read in exactly two places, KeepersAfterShape and
    // KeepersSabriOpener, which the build pipeline pointed at StoryScript.TextAfter, TextSabriLate and
    // TextSabriOnTime (made public on 22 November 2026; MERGE-LOG.md).
    public sealed partial class MuseumGame
    {
        /// <summary>
        /// The viewfinder lands in the last stage. Until it does, being asked for a picture also hands
        /// over the right one, so the story can be walked (story specification M3: "the stand-in photograph stays
        /// until then"). the build pipeline sets this to false in the merge that brings the module.
        /// </summary>
        private static readonly bool KeepersStandInPhoto = false;   // props B placed the subjects; the viewfinder takes the pictures

        private const int KeepersNone = 0, KeepersRight = 1, KeepersWrong = 2, KeepersFree = 3, KeepersOver = 4;
        private const int KeepersHanifeRight = 2;       // the third of Terzi Hanife's replies is the right one
        private const float KeepersDemoBeat = 1.1f;     // unattended playback answers after this long
        private const float KeepersNear = 8f;           // metres: the reply is staged with Gülsüm Ana only this close to her

        // People in the loaded halls and what they were last told (bits 0-15 present, 16-31 lit).
        private MuseumKeeper[] keepersLoaded;
        private int keepersShown = -1;
        private bool keepersWatching;

        // What this run has heard and what is still owed to it. Nothing here is saved: all of it is
        // dropped when another story object is played, when the level changes and when a step is undone.
        private Journey keepersFor;
        private int keepersLevel, keepersSteps;
        private int keepersMet;             // one bit per StepId whose opening lines were heard to the end
        private bool keepersRunOwed;        // the map board is solved: the run starts as soon as the player is free
        private bool keepersResultOwed;     // the correspondence board is solved: the Level 1 result is still to be shown
        private bool keepersReplyOwed;      // ... and the reply has not yet typed itself out to its end
        private int keepersOutcome;         // how the question in hand was answered (KeepersRight …)
        // integration step (session 3), rule K7: the story object the reply was read to its end in. A save that reaches Level 2
        // without it (the app killed during the board's celebration or the reply, then "Devam et") is owed the reply again:
        // it is the one place that tells of the seal and of Meryem. Not saved (no seam change): after a restart of the
        // app the reply is read once more before moment 1, which costs a tap and loses nothing.
        private Journey keepersReplyFor;

        /// <summary>
        /// integration step (session 3). True while the reply of the correspondence board is owed to the story in play:
        /// in the scene of the board itself, or level triggered in Level 2 before moment 1 when this process has not
        /// shown it to this story. Level select's scratch stories are not owed it (they open with the fiction card).
        /// </summary>
        internal bool KeepersReplyPending =>
            keepersReplyOwed || questOn && !tour && !replaying && story != null && story.level == 2 && story.moment == 0 &&
            !Quest.Done(story, StepId.Moment1) && !ReferenceEquals(keepersReplyFor, story);

        /// <summary>
        /// Unattended playback: the answer a question door takes, as an index of the question's own
        /// table (0 the right one, 1 to 3 the wrong ones, 4 the free answer). The showcase sets it to
        /// stage the deliberate loss at Nuri Hoca and back to 0 afterwards.
        /// </summary>
        private int keepersDemoAnswer;

        // ------------------------------------------------------------------ services of the seam

        /// <summary>
        /// The visitor chose a person's site. <paramref name="step"/> is the StepId the site is about
        /// (-1: nothing left); <paramref name="ready"/> false means it cannot be done yet and the
        /// keeper only says StoryScript.Steps[step].Wait.
        /// </summary>
        internal void OpenKeeper(MuseumSite site, int step, bool ready)
        {
            if (momentActive || !site || !questOn || tour || story == null) return;
            KeepersFresh();
            if (step < 0 || step >= Quest.StepCount)
            {
                // Nothing left to hand over: one line, if this is a person we know.
                if (site.keeper >= 0 && site.keeper < StoryScript.Keepers.Length) StartMoment(KeepersIdle(site));
                return;
            }
            var id = (StepId)step;
            // The correspondence board has no talk of its own; the two boards a person explains open
            // directly once their lines have been heard in this run.
            if (ready && (id == StepId.Telegram || (id == StepId.ZelihaMap || id == StepId.HasanCart) && KeepersHeard(id)))
            {
                KeepersBoard(site, id);
                return;
            }
            StartMoment(KeepersScene(site, id, ready));
        }

        /// <summary>
        /// A board step's reward banner has been shown: Zeliha's send-off and the run (StartRun), Hasan's
        /// closing words, and after the correspondence board the reply that types itself, which ends in
        /// LevelWon(1). The run and the result are owed from this call on and are paid by KeepersTick if
        /// the scene that precedes them is cut short; a reply cut short before its end is shown again first.
        /// </summary>
        internal void KeeperAfter(StepId id)
        {
            // Rule K3: only a story session of the approved story (a board finished in a tour pays nothing here).
            if (!questOn || tour || story == null) return;
            KeepersFresh();
            switch (id)
            {
                case StepId.ZelihaMap:
                    keepersRunOwed = true;
                    KeepersClose(id);
                    break;
                case StepId.HasanCart:
                    KeepersClose(id);
                    break;
                case StepId.Telegram:
                    keepersResultOwed = true;
                    keepersReplyOwed = true;
                    if (!momentActive) StartMoment(KeepersReply(KeepersReplySite()));
                    break;
            }
        }

        /// <summary>
        /// Shows a question with answer buttons inside the two-shot and waits for the choice.
        /// Usable from any moment coroutine: yield return MomentChoice(...). <paramref name="picked"/>
        /// runs inside the tap itself, so what an answer costs or earns cannot be dodged by a pause; it
        /// is not called at all if the answers are taken away without a choice (the scene was stopped).
        /// In unattended playback the question answers itself with <paramref name="demoPick"/>, an index
        /// of <paramref name="answers"/> as given, after about a second; a caller that shuffles maps the
        /// table index it wants (0, the right one) to its place on screen.
        /// </summary>
        internal IEnumerator MomentChoice(string speaker, string question, string[] answers, System.Action<int> picked, int demoPick = 0)
        {
            int count = answers == null ? 0 : Mathf.Min(answers.Length, 5);
            if (count == 0) yield break;
            int chosen = -1;
            talkLines = null;
            stageSpeech = true;
            ui.Dialogue(speaker, question ?? "", null, StoryScript.ResultButton);
            ui.DialogueChoices(answers, index =>
            {
                if (chosen >= 0) return;
                chosen = index;
                picked?.Invoke(index);
            });
            // The tap that brought the question up is not an answer.
            yield return null;
            float shown = Time.unscaledTime;
            while (chosen < 0)
            {
                // Taken away without a choice: nothing was picked and nothing is owed.
                if (!ui.ChoicesOpen) yield break;
                TendStage();
                if (demo && Time.unscaledTime > shown + KeepersDemoBeat)
                {
                    ui.KeepersChoose(Mathf.Clamp(demoPick, 0, count - 1));
                    break;
                }
                yield return null;
            }
        }

        // ------------------------------------------------------------------ presence and lamps

        partial void HallLoaded(int room)
        {
            // The hall is as generated: every figure standing, flames as built. Tell all of them what is true now.
            keepersLoaded = FindObjectsByType<MuseumKeeper>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            KeepersApply(true);
            // A tour started with halls left over from a story loads nothing and has no KeepersTick: the watch covers it.
            if (questOn && !keepersWatching && isActiveAndEnabled)
            {
                keepersWatching = true;
                StartCoroutine(KeepersWatch());
            }
        }

        partial void KeepersTick(float seconds, bool modalOpen, bool free)
        {
            KeepersFresh();
            KeepersApply(false);
            // "free" was worked out before the ticks that run ahead of this one; they may have opened something since.
            // With no kandil left the collapse is owed and nothing else may open (LivesTick shows it).
            if (!free || momentActive || busy || ui.Modal || story.kandil <= 0) return;
            // Owed things are paid as soon as the player is free, whatever cut their scene short. A reply
            // that was cut short before it had typed itself out to its end is shown again first: it is
            // the one place that tells of the seal and of Meryem, and nothing offers it a second time.
            if (keepersResultOwed)
            {
                if (keepersReplyOwed) StartMoment(KeepersReply(KeepersReplySite()));
                else KeepersResult();
                return;
            }
            // the reply decided from the Journey (rule K7), for a save that lost it to a kill.
            if (KeepersReplyPending)
            {
                keepersReplyOwed = true;
                StartMoment(KeepersReply(KeepersReplySite()));
                return;
            }
            if (keepersRunOwed)
            {
                keepersRunOwed = false;
                if (StepDone(StepId.ZelihaMap) && !StepDone(StepId.SabriGive) && !Quest.Is(story, Flag.RunLate)) StartRun();
            }
        }

        /// <summary>Every frame of every mode once a hall has loaded: the same comparison KeepersTick makes, for the sessions it does not reach.</summary>
        private IEnumerator KeepersWatch()
        {
            while (true)
            {
                try { KeepersApply(false); }
                catch (Exception e) { Debug.LogException(e); }
                yield return null;
            }
        }

        /// <summary>
        /// Who is present and whose flame is lit, from the Journey alone. Only a running story session
        /// of the approved story hides or lights anybody; a tour, the old story and the title screen
        /// show every figure with no flame.
        /// </summary>
        private int KeepersWanted()
        {
            bool playing = questOn && running && !tour && story != null && story.level >= 1;
            if (playing) return Quest.KeepersPresent(story) | Quest.KeepersLit(story) << 16;
            // the people of 1920 belong to the story, so only those who are in the
            // museum before the film (the attendant) stand in the halls; the visitors of today are not keepers and stay.
            if (MuseumEdition.TourOnly)
            {
                int staff = 0;
                for (int k = 0; k < Quest.Keepers.Length; k++) if (!Quest.Keepers[k].AfterFilm) staff |= 1 << k;
                return staff;
            }
            return (1 << Quest.KeeperCount) - 1;
        }

        private void KeepersApply(bool all)
        {
            int wanted = KeepersWanted();
            if (!all && wanted == keepersShown) return;
            keepersShown = wanted;
            if (keepersLoaded == null) return;
            for (int i = 0; i < keepersLoaded.Length; i++)
            {
                var person = keepersLoaded[i];
                // A hall that was unloaded took its people with it.
                if (!person) continue;
                // Somebody the generator did not number is never hidden and never lit.
                bool known = person.keeper >= 0 && person.keeper < Quest.KeeperCount;
                person.Set(!known || (wanted & 1 << person.keeper) != 0, known && (wanted & 0x10000 << person.keeper) != 0);
            }
        }

        // ------------------------------------------------------------------ the run's memory

        /// <summary>Forgets what was heard and what is owed when the story object, the level or the run is no longer the one they belong to.</summary>
        private void KeepersFresh()
        {
            bool same = story != null && ReferenceEquals(keepersFor, story) && story.level == keepersLevel && (story.steps & keepersSteps) == keepersSteps;
            if (!same) { keepersMet = 0; keepersRunOwed = false; keepersResultOwed = false; keepersReplyOwed = false; }
            keepersFor = story;
            keepersLevel = story != null ? story.level : 0;
            keepersSteps = story != null ? story.steps : 0;
        }

        private bool KeepersHeard(StepId id) => (keepersMet & Quest.Bit(id)) != 0;
        private void KeepersHear(StepId id) => keepersMet |= Quest.Bit(id);

        /// <summary>The Level 1 result, once: from the end of the reply scene, or from KeepersTick if that scene was cut short.</summary>
        private void KeepersResult()
        {
            if (!keepersResultOwed) return;
            keepersResultOwed = false;
            LevelWon(1);
        }

        // ------------------------------------------------------------------ the scenes

        private IEnumerator KeepersScene(MuseumSite site, StepId id, bool ready)
        {
            var text = StoryScript.Steps[(int)id];
            string speaker = KeepersName(site, id);
            yield return KeepersMeet(site);
            talkGesture = VisitorGesture.Show;
            if (!ready)
            {
                yield return KeepersSay(speaker, KeepersWaiting(id, text), StoryScript.ResultButton);
                yield break;
            }
            switch (id)
            {
                case StepId.Quiz1:
                case StepId.Quiz2:
                    yield return KeepersQuiz(id, speaker, text);
                    break;
                case StepId.HanifeAsk:
                    yield return KeepersHanife(speaker, text.Lines);
                    break;
                case StepId.Ticket:
                case StepId.BekirGive:
                case StepId.HanifeGive:
                case StepId.GulsumAsk:
                    yield return KeepersSay(speaker, text.Lines, text.Button);
                    yield return KeepersHandOver(false);
                    momentAfter = () => FinishStep(id);
                    break;
                case StepId.SabriGive:
                    // The register changes hands one way and the key the other.
                    yield return KeepersSay(speaker, KeepersSabriLines(text.Lines), text.Button);
                    yield return KeepersHandOver(true);
                    momentAfter = () => FinishStep(id);
                    break;
                case StepId.BekirAsk:
                    yield return KeepersSay(speaker, text.Lines, text.Button);
                    momentAfter = () => { if (FinishStep(id) && KeepersStandInPhoto) TakePhoto(SubjectId.Portrait); };
                    break;
                case StepId.ZelihaMap:
                    yield return KeepersSay(speaker, text.Lines, text.Button);
                    yield return KeepersLookDown(site);
                    // A board is a panel and cannot open inside a moment.
                    momentAfter = () => { KeepersHear(id); KeepersBoard(site, id); };
                    break;
                case StepId.HasanCart:
                    yield return KeepersSay(speaker, text.Lines, text.Button);
                    momentAfter = () => { KeepersHear(id); KeepersBoard(site, id); };
                    break;
                case StepId.YusufGive:
                    yield return KeepersSay(speaker, text.Lines, text.Button);
                    avatar.Play(VisitorGesture.Give);
                    if (stagedGuide) stagedGuide.Play(VisitorGesture.Celebrate);
                    MuseumSound.Play(Cue.Pickup);
                    yield return MomentHold(1.1f);
                    momentAfter = () => { if (FinishStep(StepId.YusufGive)) EndMoment(2); };
                    break;
                default:
                    // SabriAsk, YusufAsk, and any talk a later table adds: the lines, then the step.
                    yield return KeepersSay(speaker, text.Lines, text.Button);
                    momentAfter = () => FinishStep(id);
                    break;
            }
        }

        /// <summary>
        /// A question door. The opening lines once; then each question that is neither answered nor shut,
        /// with its four answers shuffled and the free answer last. What a pick does is done inside the
        /// pick (KeepersAnswer); this only stages what follows it.
        /// </summary>
        private IEnumerator KeepersQuiz(StepId id, string speaker, StoryScript.StepText text)
        {
            var keeper = (KeeperId)Quest.Steps[(int)id].Keeper;
            if (!KeepersHeard(id) && !Quest.KeepersBegun(story, keeper))
            {
                yield return KeepersSay(speaker, text.Lines, text.Button);
                KeepersHear(id);
            }
            var labels = new string[5];
            var order = new int[4];
            // Three questions at most; every pass either answers one or ends the talk.
            for (int round = 0; round < 3; round++)
            {
                int question = Quest.KeepersQuestion(story, keeper);
                if (question < 0) break;
                var words = StoryScript.Questions[question];
                KeepersShuffle(order);
                for (int i = 0; i < 4; i++) labels[i] = words.Answers != null && order[i] < words.Answers.Length ? words.Answers[order[i]] : "";
                labels[4] = StoryScript.FreeAnswer;
                // Unattended playback answers in table terms; on screen that answer sits wherever the shuffle put it.
                int alone = keepersDemoAnswer >= 4 ? 4 : Array.IndexOf(order, Mathf.Clamp(keepersDemoAnswer, 0, 3));
                keepersOutcome = KeepersNone;
                yield return MomentChoice(speaker, words.Ask, labels, shown => KeepersAnswer(id, keeper, question, shown >= 0 && shown < 4 ? order[shown] : 4), alone);
                if (keepersOutcome == KeepersRight) continue;
                if (keepersOutcome == KeepersWrong)
                    yield return KeepersSay(speaker, KeepersLine(StoryScript.WrongAnswer, keeper == KeeperId.Nuri ? 0 : 1), StoryScript.ResultButton);
                // Wrong, the free answer, the collapse, or a scene that lost its answers: the talk ends here.
                yield break;
            }
            // Level triggered: three answers on record open the door even if an earlier visit never got to say so.
            if (!StepDone(id) && Quest.Passed(story, keeper)) FinishStep(id);
            if (!StepDone(id))
            {
                // Nothing can be asked now: what is left is shut until its source has been seen.
                yield return KeepersSay(speaker, text.Wait, StoryScript.ResultButton);
                yield break;
            }
            yield return KeepersSay(speaker, KeepersAfterLines(id), StoryScript.ResultButton);
            // The archive rope is already open; let it be seen, with no question left standing in the speech box.
            KeepersHush();
            if (id == StepId.Quiz1) yield return GateGlance(GateId.ArchiveEntry);
        }

        /// <summary>
        /// One answer of a question door, called from inside the pick. <paramref name="choice"/> is an
        /// index of the question's own table: 0 right, 1 to 3 wrong, 4 the free answer.
        /// </summary>
        private void KeepersAnswer(StepId step, KeeperId keeper, int question, int choice)
        {
            keepersOutcome = KeepersFree;
            if (story == null || choice >= 4) return;
            if (choice == 0)
            {
                keepersOutcome = KeepersRight;
                Quest.Answer(story, question, true);
                // Finish first, then stage: with the third right answer the step is done here, before
                // the keeper says a word about it. FinishStep saves, sounds and shows the reward.
                if (Quest.Passed(story, keeper) && FinishStep(step)) return;
                MuseumSound.Play(Cue.Confirm);
                Save();
                RefreshObjective();
                return;
            }
            // A guess: the question shuts and a kandil goes out now, with no frame in between for a pause to slip into.
            Quest.Answer(story, question, false);
            MuseumSound.Play(Cue.Deny);
            MuseumSound.Haptic(1);
            keepersOutcome = LoseKandil(Cause.Guess) ? KeepersOver : KeepersWrong;
        }

        /// <summary>
        /// Terzi Hanife asks for the weapon. Three replies, no kandil at stake: the first two are refused
        /// with a line and the choice comes again; the third is the right one and is remembered at once
        /// (Flag.HanifeChose), so a visit cut short after it does not ask again.
        /// </summary>
        private IEnumerator KeepersHanife(string speaker, string[] lines)
        {
            var replies = StoryScript.HanifeReplies;
            var answers = StoryScript.HanifeAnswers;
            int right = replies == null ? -1 : Mathf.Min(KeepersHanifeRight, replies.Length - 1);
            if (right >= 0 && !Quest.Is(story, Flag.HanifeChose))
            {
                // Her last line is the demand the replies answer; anything before it is spoken first.
                lines = KeepersClean(lines);
                string demand = lines != null ? lines[lines.Length - 1] : "";
                if (lines != null && lines.Length > 1)
                {
                    var before = new string[lines.Length - 1];
                    Array.Copy(lines, before, before.Length);
                    yield return KeepersSay(speaker, before, StoryScript.ResultButton);
                }
                while (true)
                {
                    int reply = -1;
                    yield return MomentChoice(speaker, demand, replies, index =>
                    {
                        reply = index;
                        if (index != right || story == null) return;
                        Quest.Raise(story, Flag.HanifeChose);
                        MuseumSound.Play(Cue.Confirm);
                        Save();
                    }, right);
                    // The answers were taken away without a choice: the talk is over.
                    if (reply < 0) yield break;
                    if (reply == right) break;
                    yield return KeepersSay(speaker, KeepersLine(answers, reply), StoryScript.ResultButton);
                }
            }
            // What she wants photographed, said now or again on a later visit.
            yield return KeepersSay(speaker, KeepersLine(answers, KeepersHanifeRight), StoryScript.ResultButton);
            momentAfter = () => { if (FinishStep(StepId.HanifeAsk) && KeepersStandInPhoto) TakePhoto(SubjectId.Cannon); };
        }

        /// <summary>A person with nothing left for the visitor.</summary>
        private IEnumerator KeepersIdle(MuseumSite site)
        {
            var who = StoryScript.Keepers[site.keeper];
            yield return KeepersMeet(site);
            talkGesture = VisitorGesture.Show;
            yield return KeepersSay(who.Name, KeepersLine(new[] { who.Nothing }, 0), StoryScript.ResultButton);
        }

        /// <summary>After a board: the person's closing words, if there are any. What the board earned is already held.</summary>
        private void KeepersClose(StepId id)
        {
            var lines = KeepersClean(KeepersAfterLines(id));
            if (lines == null || momentActive) return;
            var row = Quest.Steps[(int)id];
            StartMoment(KeepersClosing(KeepersSite(row.Site, row.Number), id, lines));
        }

        private IEnumerator KeepersClosing(MuseumSite site, StepId id, string[] lines)
        {
            yield return KeepersMeet(site);
            talkGesture = VisitorGesture.Show;
            yield return KeepersSay(KeepersName(site, id), lines, StoryScript.ResultButton);
        }

        /// <summary>
        /// After the correspondence board: the message that was sent and the reply type themselves out,
        /// each under its writer's name, then Gülsüm Ana's last words, then the Level 1 result. The rules
        /// started Level 2 when the board was solved; nothing here completes a step.
        /// </summary>
        private IEnumerator KeepersReply(MuseumSite site)
        {
            yield return KeepersMeet(site);
            talkGesture = VisitorGesture.Show;
            string sent = StoryScript.Sent, reply = StoryScript.Reply;
            string mother = KeepersWriter(KeeperId.Gulsum), daughter = KeepersWriter(KeeperId.Meryem);
            if (!string.IsNullOrEmpty(sent) && !string.IsNullOrEmpty(reply))
                yield return MomentTalk(daughter, new[] { sent, reply }, StoryScript.ResultButton, mother ?? "");
            else if (!string.IsNullOrEmpty(sent)) yield return KeepersSay(mother, new[] { sent }, StoryScript.ResultButton);
            else if (!string.IsNullOrEmpty(reply)) yield return KeepersSay(daughter, new[] { reply }, StoryScript.ResultButton);
            // Read to its end: from here on a scene cut short only loses her last words (KeepersTick then shows the result).
            keepersReplyOwed = false;
            keepersReplyFor = story;
            yield return KeepersSay(KeepersName(site, StepId.Telegram), KeepersAfterLines(StepId.Telegram), StoryScript.ResultButton);
            momentAfter = KeepersResult;
        }

        // ------------------------------------------------------------------ staging

        /// <summary>The two-shot with whoever stands at the site; with no site, only the bars.</summary>
        private IEnumerator KeepersMeet(MuseumSite site)
        {
            if (site) { yield return MeetScene(site); yield break; }
            controlLocked = true;
            ui.Letterbox(true); stageBars = true;
            yield return MomentHold(.3f);
        }

        private IEnumerator KeepersSay(string speaker, string[] lines, string button)
        {
            lines = KeepersClean(lines);
            if (lines == null) yield break;
            yield return MomentTalk(speaker, lines, string.IsNullOrEmpty(button) ? StoryScript.ResultButton : button);
        }

        /// <summary>Closes the speech box when a question was the last thing in it and no line follows.</summary>
        private void KeepersHush()
        {
            if (ui.DialogueOpen) ui.HideDialogue();
            stageSpeech = false;
        }

        /// <summary>Something changes hands. Both give when the visitor brought something and takes something away.</summary>
        private IEnumerator KeepersHandOver(bool exchange)
        {
            if (stagedGuide) stagedGuide.Play(VisitorGesture.Give);
            avatar.Play(exchange ? VisitorGesture.Give : VisitorGesture.PickUp);
            MuseumSound.Play(Cue.Pickup);
            yield return MomentHold(.7f);
        }

        /// <summary>
        /// Zeliha Hanım's balcony: two seconds over the rail at the floor map below, from the site's
        /// own viewpoint (the "atrium" view, which frames the map), before her board opens. The look
        /// falls on Nuri Hoca's place on the map. Skipped when the site is not a storey above the map
        /// (scenes generated before she was moved to the rail).
        /// </summary>
        private IEnumerator KeepersLookDown(MuseumSite site)
        {
            if (!site) yield break;
            // Where Nuri Hoca stands on the floor map, at chest height.
            int below = Mathf.Clamp(Quest.Steps[(int)StepId.Quiz1].Sample, 0, route.samples.Length - 1);
            Vector3 map = route.samples[below].Eye - Vector3.up * (route.eyeHeight - 1.3f);
            // A little above eye level, so the visitor's own head is under the frame and not in it.
            Vector3 eye = site.transform.position + Vector3.up * (route.eyeHeight + .3f);
            if (eye.y - map.y < 2.5f) yield break;
            rig.Cinematic(eye, Quaternion.LookRotation(map - eye, Vector3.up), 54f, calm ? 0f : .8f);
            yield return MomentHold(2f, true);
        }

        /// <summary>Opens a board from a person's site; the person stays turned to the visitor while it is up.</summary>
        private void KeepersBoard(MuseumSite site, StepId id)
        {
            if (story == null) return;
            MuseumSound.Play(Cue.Open);
            engagedGuide = site ? site.guide : null;
            switch (id)
            {
                case StepId.ZelihaMap: path.Clear(); ShowMap(); break;
                // The cart board is task 1 of the supply boards, opened from site number 2.
                case StepId.HasanCart: delivery.Clear(); ShowSupply(1); break;
                case StepId.Telegram: telegram.Clear(); ShowTelegram(); break;
            }
        }

        // ------------------------------------------------------------------ words

        /// <summary>Who speaks: the step's own speaker, else the name of the person the step or the site belongs to.</summary>
        private static string KeepersName(MuseumSite site, StepId id)
        {
            string speaker = StoryScript.Steps[(int)id].Speaker;
            if (!string.IsNullOrEmpty(speaker)) return speaker;
            int person = Quest.Steps[(int)id].Keeper;
            if (person < 0 && site) person = site.keeper;
            return person >= 0 && person < StoryScript.Keepers.Length ? StoryScript.Keepers[person].Name : null;
        }

        /// <summary>The name a message is signed with on the speech box: the person's speaker name.</summary>
        private static string KeepersWriter(KeeperId person) =>
            (int)person < StoryScript.Keepers.Length ? StoryScript.Keepers[(int)person].Name : null;

        /// <summary>What a person says while their step cannot be done: the wrong-picture line when a picture was brought that is not the one asked for, else the step's Wait.</summary>
        private string[] KeepersWaiting(StepId id, StoryScript.StepText text)
        {
            string[] wrong = null;
            if (id == StepId.BekirGive && KeepersOtherPicture(SubjectId.Portrait)) wrong = KeepersLine(StoryScript.WrongPhoto, 0);
            else if (id == StepId.HanifeGive && KeepersOtherPicture(SubjectId.Cannon)) wrong = KeepersLine(StoryScript.WrongPhoto, 1);
            return wrong ?? text.Wait;
        }

        /// <summary>True when some picture is held but not the one this keeper asked for.</summary>
        private bool KeepersOtherPicture(SubjectId wanted) => story != null && story.photos != 0 && (story.photos & Quest.Bit(wanted)) == 0;

        /// <summary>
        /// What a person says after the outcome of <paramref name="id"/>: the doors' closing lines,
        /// Zeliha Hanım's send-off, Arabacı Hasan's closing line, Gülsüm Ana's last words after the
        /// reply. The text shape for them comes first (KeepersAfterShape). Without it, a person who now
        /// owes the visitor nothing closes with their own KeeperText.Nothing, which the module
        /// wrote to serve as that one-line closing; a person who still owes something says nothing more.
        /// </summary>
        private string[] KeepersAfterLines(StepId id)
        {
            var shaped = KeepersClean(KeepersAfterShape(id));
            if (shaped != null) return shaped;
            int person = Quest.Steps[(int)id].Keeper;
            if (story == null || person < 0 || person >= StoryScript.Keepers.Length || Quest.KeepersOwes(story, (KeeperId)person)) return null;
            return KeepersLine(new[] { StoryScript.Keepers[person].Nothing }, 0);
        }

        /// <summary>
        /// integration step: the closing lines of a step once StoryScript has a shape for them (the text
        /// modules wrote them as its private TextAfter: Quiz1, ZelihaMap, Telegram, Quiz2, HasanCart).
        /// Return that shape's lines for <paramref name="id"/> here, null for a step that has none.
        /// </summary>
        private static string[] KeepersAfterShape(StepId id) => StoryScript.TextAfter(id);   // integration step, 22 Nov: text's shape made public

        /// <summary>
        /// integration step: Kâtip Sabri's first words as the register arrives once StoryScript has them (the
        /// the module wrote them as its private TextSabriOnTime and TextSabriLate). Return the late
        /// one when <paramref name="late"/>, else the on-time one.
        /// </summary>
        private static string KeepersSabriOpener(bool late) => late ? StoryScript.TextSabriLate : StoryScript.TextSabriOnTime;   // integration step, 22 Nov

        /// <summary>
        /// Kâtip Sabri's lines: the late opener first when the run clock ran out (Flag.RunLate), else the
        /// on-time one, then his Lines. With no opener (no shape yet) his Lines alone, which the text
        /// modules wrote to fit both cases.
        /// </summary>
        private string[] KeepersSabriLines(string[] lines)
        {
            string opener = KeepersSabriOpener(Quest.Is(story, Flag.RunLate));
            lines = KeepersClean(lines);
            if (string.IsNullOrEmpty(opener)) return lines;
            if (lines == null) return new[] { opener };
            var all = new string[lines.Length + 1];
            all[0] = opener;
            Array.Copy(lines, 0, all, 1, lines.Length);
            return all;
        }

        /// <summary>The lines without empty entries (the speech box and the reading pace need real text), or null when none is left.</summary>
        private static string[] KeepersClean(string[] lines)
        {
            if (lines == null) return null;
            int kept = 0;
            foreach (string line in lines) if (!string.IsNullOrEmpty(line)) kept++;
            if (kept == 0) return null;
            if (kept == lines.Length) return lines;
            var clean = new string[kept];
            kept = 0;
            foreach (string line in lines) if (!string.IsNullOrEmpty(line)) clean[kept++] = line;
            return clean;
        }

        /// <summary>One entry of a table as a line of its own, or null when the table has no such entry.</summary>
        private static string[] KeepersLine(string[] table, int index) =>
            table != null && index >= 0 && index < table.Length && !string.IsNullOrEmpty(table[index]) ? new[] { table[index] } : null;

        private static void KeepersShuffle(int[] order)
        {
            for (int i = 0; i < order.Length; i++) order[i] = i;
            for (int i = order.Length - 1; i > 0; i--)
            {
                int other = UnityEngine.Random.Range(0, i + 1);
                (order[i], order[other]) = (order[other], order[i]);
            }
        }

        /// <summary>
        /// Gülsüm Ana's site for the reply scene, when the visitor stands by her desk. Away from it (a reply
        /// shown again after a pause and "Güvenli noktaya dön", or after "Devam et") a two-shot across the
        /// hall would aim through walls: the letter is then read under the bars alone.
        /// </summary>
        private MuseumSite KeepersReplySite()
        {
            var desk = Quest.Steps[(int)StepId.GulsumAsk];
            var site = KeepersSite(desk.Site, desk.Number);
            if (!site) return null;
            Vector3 gap = site.transform.position - transform.position;
            bool near = Mathf.Abs(gap.y) < 2.5f && gap.x * gap.x + gap.z * gap.z < KeepersNear * KeepersNear;
            return near ? site : null;
        }

        /// <summary>The loaded, active site with this action and number, or null.</summary>
        private MuseumSite KeepersSite(SiteAction action, int number)
        {
            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site && site.action == action && site.number == number) return site;
            }
            return null;
        }
    }
}
