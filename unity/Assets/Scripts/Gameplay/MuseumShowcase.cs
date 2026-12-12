using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Unattended playback of the real game from title to credits (launch flag -antep-preview).
    /// Sessions, scenes, boards and waves run through the same code as normal play; the walking
    /// is done by the guided-tour dolly and by jumps, and spoken lines advance at reading pace.
    ///
    /// In the approved story (<see cref="questOn"/>) the playback is driven from the step table
    /// (<see cref="Quest.Next"/>), not from a list of places: it opens the gate before a step, stands
    /// at the step's sample, opens the step's site and waits, every wait with a time limit that fails
    /// the run naming the step. Three things fail the run at any moment: the camera on a stand of the
    /// closing chronology while the panorama hall is not loaded; the visitor's route sample behind a
    /// closed gate; a step done while a gate before its sample is closed. It ends with one line,
    /// "Antep showcase: OK, …" or "Antep showcase: FAILED at …". The old story keeps its script.
    ///
    /// Review aid: with "-antep-shots &lt;directory&gt;" every cue is also saved there as
    /// cueNN_name.png; the application quits after the credits (also in a batch-mode player).
    /// </summary>
    public sealed partial class MuseumGame
    {
        private bool demoPlaying;       // the tour dolly is walking the visitor for the showcase
        private bool showcaseThird;     // and that walk is filmed over the shoulder
        private int demoSeek = -1;      // route sample at which the walk ends
        private const int PlatformStart = 322;   // on the platform, clear of the tram doors
        private readonly List<float> showcaseMs = new(60000);
        private Coroutine showcase;
        private bool showcaseTiming;
        private int showcaseUntimed;    // frames left out of the timing because a screenshot was being written
        private string shotFolder, lastShot;
        private readonly WaitForEndOfFrame frameDrawn = new();

        // The approved story's playback (the module).
        /// <summary>Part B of the proofs: one deliberate loss at Nuri Hoca, and a level select after the credits. False plays the thin part A.</summary>
        private static readonly bool FilmVisit = Array.IndexOf(Environment.GetCommandLineArgs(), "-antep-film") >= 0;
        private static readonly bool ShowcasePartB = !FilmVisit;
        private bool showcaseQuest;             // the approved story is being played back: the watch is on
        private string showcaseFailure;         // the step the run failed at and why; the run ends
        private string showcaseStep = "the title";   // what the playback is busy with, for a failure message
        private int showcaseSteps = -1, showcaseGates = -1;   // what the watch last checked
        private float showcaseBehind = -1f;     // since when the visitor's sample has lain behind a closed gate
        private float showcaseBegan;
        private int showcaseLosses;             // kandil that went out while the playback did not ask for it
        private Journey showcaseStory;          // the story the watch last saw (a level select plays a scratch one)
        private int showcaseKandil;
        private bool ShowcaseFailed => showcaseFailure != null;

        /// <summary>Reads the review flags. Asking for screenshots implies the playback itself.</summary>
        private void PrepareShowcase()
        {
            var arguments = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(arguments, "-antep-shots");
            if (flag < 0 || flag + 1 >= arguments.Length) return;
            try
            {
                shotFolder = Path.GetFullPath(arguments[flag + 1]);
                System.IO.Directory.CreateDirectory(shotFolder);
            }
            catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException || problem is ArgumentException)
            {
                Debug.LogWarning("Antep showcase: the screenshot folder cannot be used. " + problem.Message);
                shotFolder = null;
                return;
            }
            demo = true;
            Application.runInBackground = true;
        }

        private void DemoUpdate()
        {
            if (showcaseUntimed > 0) showcaseUntimed--;
            else if (showcaseTiming) showcaseMs.Add(Time.unscaledDeltaTime * 1000);
            if (showcase == null && Time.unscaledTime >= demoWait && !busy) showcase = StartCoroutine(questOn ? ShowcaseQuest() : Showcase());
            if (showcaseQuest) ShowcaseWatch();
        }

        private IEnumerator Showcase()
        {
            yield return ShowcaseCue("title");
            showcaseTiming = true;
            // Through the menu's own exit, so the fade out of the title is part of what is reviewed.
            Launch(() => { story = null; Begin(false); });
            yield return ShowcaseUntil(() => running && !busy && !launching, 30f);
            yield return ShowcaseWait(2.4f);
            yield return ShowcaseCue("tram");
            yield return ShowcaseUntil(() => !arrival && !opening && !busy, 40f);
            yield return ShowcaseWait(FilmVisit ? 3.2f : 1.6f);
            yield return ShowcaseCue("platform");

            // Walk off the platform, filmed over the shoulder. The story itself cuts from there to the museum steps.
            ShowcaseWalk(PlatformStart, StationEnd, true);
            yield return ShowcaseWait(7f);
            yield return ShowcaseCue("walk");
            yield return ShowcaseUntil(() => currentRoom == 1 && !momentActive && !busy, 90f);
            ShowcaseStand();
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("museum");
            yield return ShowcaseStroll(MuseumFoot + 4, 2965, true);
            yield return ShowcaseCue("courtyard");
            yield return ShowcaseStroll(3115, 3200, false);
            yield return ShowcaseStroll(3540, 3610, true);
            yield return ShowcaseCue("atrium");

            yield return ShowcaseVisit(SiteAction.Diary, 0, CinemaView);
            yield return ShowcaseWait(2.2f);
            yield return ShowcaseCue("diary");
            yield return ShowcaseUntil(() => !momentActive, 60f);
            yield return ShowcaseChapter("chapter_witnesses");

            for (int witness = 0; witness < WitnessViews.Length; witness++)
            {
                yield return ShowcaseVisit(SiteAction.Clue, witness, WitnessViews[witness]);
                yield return ShowcaseWait(2.2f);
                yield return ShowcaseCue("witness" + (witness + 1));
                yield return ShowcaseUntil(() => !momentActive, 60f);
                yield return ShowcaseWait(1.4f);
            }
            // The archive slips to the night of 1920 around a lantern and comes back to today.
            Remember(true, LanternAhead());
            yield return ShowcaseWait(MemorySlide + 1.4f);
            yield return ShowcaseCue("memory_1920", false);
            Remember(false);
            yield return ShowcaseWait(MemorySlide + .8f);
            yield return ShowcaseCue("memory_today", false);
            yield return ShowcaseChapter("chapter_map");

            yield return ShowcaseVisit(SiteAction.Map, 0, MapView);
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("map");
            path.Clear(); path.AddRange(Journey.MapSolution);
            ShowMap();
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("map_route");
            if (story.SolveMap(Journey.MapSolution)) Complete("Yol bulundu", "Birinci telgraf şeridi defterine eklendi.");
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("map_solved");
            yield return ShowcaseChapter("chapter_water");

            yield return ShowcaseVisit(SiteAction.Water, 0, WaterView);
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("water");
            valves[0] = true; valves[1] = false; valves[2] = true;
            ShowWater();
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("water_flow");
            // The board completes the step by itself once the water arrives; this is only the safety net.
            yield return ShowcaseUntil(() => story.chapter != Chapter.Water, 5f);
            if (story.SolveWater(valves)) Complete("Geçit açıldı", "İkinci telgraf şeridi defterine eklendi.");
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("water_solved");
            yield return ShowcaseChapter("chapter_telegram");

            yield return ShowcaseVisit(SiteAction.Telegram, 0, TelegramView);
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("telegram");
            telegram.Clear(); telegram.AddRange(Journey.Code);
            ShowTelegram();
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("telegram_code");
            if (story.Send(Journey.Code)) Complete("Telgraf gönderildi", "Mesaj yerine ulaştı.");
            yield return ShowcaseUntil(() => momentActive, 8f);
            yield return ShowcaseWait(2.2f);
            yield return ShowcaseCue("chapter_solidarity");
            yield return ShowcaseUntil(() => !momentActive, 10f);

            yield return ShowcaseStroll(6950, 7060, true);
            yield return ShowcaseCue("gallery");
            yield return ShowcaseVisit(SiteAction.Supply, 0, SupplyViews[0]);
            yield return ShowcaseWait(2.2f);
            yield return ShowcaseCue("helper");
            yield return ShowcaseUntil(() => !momentActive, 60f);
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("supply");
            for (int task = 0; task < Journey.Deliveries.Length; task++) story.Deliver(task, Journey.Deliveries[task], 0);
            Complete("Hazırlık tamam", "Panoramada dört mahalle yardım bekliyor.");
            yield return ShowcaseChapter("chapter_panorama");

            yield return ShowcaseStroll(8020, 8155, false);
            yield return ShowcaseVisit(SiteAction.Panorama, 0, PanoramaView);
            yield return ShowcaseWait(1.6f);
            yield return ShowcaseCue("wave_ready");
            for (int attempt = 0; attempt < 9 && story.chapter == Chapter.Panorama; attempt++)
            {
                int number = story.wave;
                StartWave();
                yield return ShowcaseWait(1.5f);
                yield return ShowcaseCue("wave" + number);
                bool threatShown = false;
                while (wave != null)
                {
                    // The careful defender's orders, with the wave running several times faster than real time.
                    if (wave.Advise(out int where, out int order)) { SetSector(where); WaveOrder(order); }
                    if (!threatShown && wave.Time > 6f)
                    {
                        threatShown = true;
                        yield return ShowcaseCue("wave" + number + "_orders");
                    }
                    if (wave != null) wave.Tick(.45f);
                    yield return ShowcaseWait(.15f);
                }
                yield return ShowcaseWait(1.4f);
            }
            if (story.chapter == Chapter.Panorama)
            {
                Debug.LogError("Antep showcase: the panorama waves could not be completed.");
                yield return ShowcaseEnd(false);
                yield break;
            }

            yield return ShowcaseUntil(() => momentActive, 6f);
            if (!momentActive) ShowFarewell();
            yield return ShowcaseWait(2.6f);
            yield return ShowcaseCue("ending");
            yield return ShowcaseUntil(() => stageSpeech || !momentActive, 14f);
            yield return ShowcaseWait(1.4f);
            yield return ShowcaseCue("ending_chronology");
            yield return ShowcaseUntil(() => !momentActive, 120f);
            yield return ShowcaseWait(1.8f);
            yield return ShowcaseCue("credits");

            yield return ShowcaseEnd(true);
        }

        /// <summary>Writes the frame-time summary of a complete run and, for a review run or a batch-mode player, leaves the application.</summary>
        private IEnumerator ShowcaseEnd(bool complete, string success = null)
        {
            showcaseTiming = false;
            if (complete)
            {
                showcaseMs.Sort();
                float total = 0;
                for (int i = 0; i < showcaseMs.Count; i++) total += showcaseMs[i];
                int frames = Mathf.Max(1, showcaseMs.Count);
                float p95 = showcaseMs.Count > 0 ? showcaseMs[Mathf.Clamp(Mathf.CeilToInt(showcaseMs.Count * .95f) - 1, 0, showcaseMs.Count - 1)] : 0;
                Debug.Log((success ?? "Antep showcase reached credits through all five stages.") + $" {showcaseMs.Count} frames; mean {total / frames:F1} ms; p95 {p95:F1} ms.");
            }
            if (shotFolder == null && !Application.isBatchMode && !FilmVisit) yield break;
            // Let the last capture reach the disk before leaving.
            if (shotFolder != null) yield return ShowcaseUntil(() => lastShot == null || File.Exists(lastShot), 15f);
            yield return ShowcaseWait(FilmVisit ? 4f : .5f);
            Application.Quit(complete ? 0 : 1);
        }

        /// <summary>Logs a cue and saves its picture. An uncounted cue is an extra view that leaves the numbering of the others alone.</summary>
        private IEnumerator ShowcaseCue(string name, bool counted = true)
        {
            Debug.Log($"Antep showcase cue {(counted ? demoStep.ToString("D2") : "--")} at {Time.unscaledTime:F1}s: {name}");
            if (shotFolder != null)
            {
                // The capture is taken when this frame has finished drawing, interface included;
                // nothing may change the picture, or ask for another capture, before then.
                lastShot = Path.Combine(shotFolder, counted ? $"cue{demoStep:00}_{name}.png" : $"extra_{name}.png");
                ScreenCapture.CaptureScreenshot(lastShot);
                showcaseUntimed = 3;
                yield return frameDrawn;
                yield return null;
            }
            if (counted) demoStep++;
        }

        private static IEnumerator ShowcaseWait(float seconds)
        {
            float end = Time.unscaledTime + seconds;
            while (Time.unscaledTime < end) yield return null;
        }

        /// <summary>Waits for the game to reach a state. Playback carries on after the limit so one stall never hangs a capture (the old story only).</summary>
        private IEnumerator ShowcaseUntil(Func<bool> reached, float limit)
        {
            float end = Time.unscaledTime + limit;
            while (!reached())
            {
                if (Time.unscaledTime > end)
                {
                    Debug.LogWarning($"Antep showcase: cue {demoStep:D2} waited longer than {limit:F0}s.");
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>Waits for the card of the chapter the story has just moved into, then marks it.</summary>
        private IEnumerator ShowcaseChapter(string name)
        {
            yield return ShowcaseUntil(() => shownChapter == story.chapter && !momentActive, 10f);
            yield return ShowcaseWait(1.5f);
            yield return ShowcaseCue(name);
            yield return ShowcaseWait(1.5f);
        }

        /// <summary>Stands the visitor at a site's viewpoint and opens that site the way the action button would.</summary>
        private IEnumerator ShowcaseVisit(SiteAction action, int number, int sample)
        {
            yield return ShowcaseUntil(() => !busy && !momentActive, 20f);
            Jump(sample);
            yield return null;
            yield return ShowcaseUntil(() => !busy && !streaming, 30f);
            yield return ShowcaseWait(.9f);
            MuseumSite target = null;
            for (int i = 0; i < sites.Count; i++)
                if (sites[i] && sites[i].action == action && sites[i].number == number) { target = sites[i]; break; }
            if (!target) { Debug.LogWarning($"Antep showcase: no {action} site {number} is loaded."); yield break; }
            engagedGuide = target.guide;
            OpenSite(target);
        }

        private IEnumerator ShowcaseStroll(int from, int until, bool third)
        {
            yield return ShowcaseUntil(() => !busy && !momentActive, 20f);
            ShowcaseWalk(from, until, third);
            yield return null;
            yield return ShowcaseUntil(() => !busy && (stable >= demoSeek || guidePaused), 90f);
            ShowcaseStand();
            yield return ShowcaseWait(.4f);
        }

        private void ShowcaseWalk(int from, int until, bool third)
        {
            guiding = true;
            demoPlaying = true;
            showcaseThird = third;
            demoSeek = until;
            guidePaused = false;
            ui.SetGuide(false);
            Jump(from);
        }

        private void ShowcaseStand()
        {
            guiding = demoPlaying = false;
            SetFromSample(stable);
            ui.SetGuide(false);
        }

        // ================================================================== the approved story

        /// <summary>
        /// The approved story from the title to the credits, driven by the step table. The loop, until the
        /// story is complete: no kandil left: ContinueFromGate. The chronology owed: watch it to the credits.
        /// Otherwise the step in hand is Quest.Next: if a closed gate lies before its sample, stand at the
        /// gate and wait for it to open; else take the photograph it lacks, stand at its sample, open its site
        /// and wait for it to be done, solving the boards through their own handlers (the scenes, the doors,
        /// the box card and the lock board answer themselves in unattended playback). Part B adds a deliberate
        /// collapse at Nuri Hoca and "Bölümü baştan oyna", and after the credits a level select of Level 2
        /// left again through the menu.
        /// </summary>
        private IEnumerator ShowcaseQuest()
        {
            showcaseQuest = true;
            showcaseBegan = Time.unscaledTime;
            yield return ShowcaseCue("title");
            showcaseTiming = true;
            Launch(() => { story = null; Begin(false); });
            yield return ShowcaseMust(() => running && !busy && !launching && story != null && story.level >= 1, 30f, "the session did not start");
            var tries = new int[Quest.StepCount];
            bool lossDone = !ShowcasePartB;
            for (int turn = 0; turn < 300 && !ShowcaseFailed && story.chapter != Chapter.Complete; turn++)
            {
                if (story.chapter == Chapter.Farewell && Quest.Done(story, StepId.Notebook)) { yield return ShowcaseEnding(); continue; }
                int next = Quest.Next(story);
                yield return ShowcaseSettle(next == (int)StepId.Waves);
                if (ShowcaseFailed || story.chapter == Chapter.Complete) break;
                if (story.kandil <= 0)
                {
                    showcaseStep = "the collapse";
                    yield return ShowcaseWait(1.5f);
                    yield return ShowcaseCue("collapse_continue");
                    ContinueFromGate();
                    yield return ShowcaseMust(() => story.kandil > 0 && !busy, 30f, $"\"{StoryScript.ContinueButton}\" did not light two kandil again");
                    continue;
                }
                if (story.chapter == Chapter.Farewell && Quest.Done(story, StepId.Notebook)) continue;
                next = Quest.Next(story);
                if (next < 0) { ShowcaseFail("the step table", "no step is in hand"); break; }
                var step = Quest.Steps[next];
                showcaseStep = step.Id.ToString();
                int gate = ShowcaseGateBefore(step.Sample);
                if (gate >= 0) { yield return ShowcaseGate(gate); continue; }
                if (!lossDone && step.Id == StepId.Quiz1) { lossDone = true; yield return ShowcaseLoss(step); continue; }
                if (++tries[next] > 3) { ShowcaseFail(step.Id.ToString(), "it was attempted three times and is still not done"); break; }
                yield return ShowcaseStep(step);
            }
            if (!ShowcaseFailed && story.chapter != Chapter.Complete) ShowcaseFail(showcaseStep, "the step table did not lead to the credits");
            if (!ShowcaseFailed)
            {
                showcaseStep = "the credits";
                yield return ShowcaseMust(() => story.chapter == Chapter.Complete && !momentActive && !busy && ui.Modal, 30f, "the credits panel did not come up");
            }
            if (!ShowcaseFailed)
            {
                yield return ShowcaseWait(1.8f);
                yield return ShowcaseCue("credits");
                int first = story.stars != null && story.stars.Length == 2 ? story.stars[0] : -1, second = story.stars != null && story.stars.Length == 2 ? story.stars[1] : -1;
                float played = Time.unscaledTime - showcaseBegan;
                if (ShowcasePartB) yield return ShowcaseLevelSelect();
                if (!ShowcaseFailed)
                {
                    yield return ShowcaseEnd(true, $"Antep showcase: OK, the approved story was played from the title to the credits in {played:F0} s " +
                        $"(stars {first} and {second}, {showcaseLosses} kandil lost unasked{(ShowcasePartB ? ", one deliberate collapse, a level select of Level 2" : "")}).");
                    yield break;
                }
            }
            yield return ShowcaseEnd(false);
        }

        /// <summary>How long the game must stay quiet (no scene, jump, hall load or panel) before the next step is played.</summary>
        private const float ShowcaseQuiet = 1.2f;
        /// <summary>How long a panel some scene left up is given to answer itself before it is closed as Escape closes it.</summary>
        private const float ShowcasePanelPatience = 6f;

        /// <summary>
        /// Waits until nothing moves the game on by itself, continuously for <see cref="ShowcaseQuiet"/>: no scene,
        /// jump or hall change, and no panel. Something that follows a panel or a banner a moment later (the lock
        /// board's notebook scene, a level result) is waited for, never jumped into. A panel some scene left up is
        /// given <see cref="ShowcasePanelPatience"/> to answer itself in unattended playback, then closed as Escape
        /// closes it; the collapse panel is left for the loop, and the wave briefing when the waves are next.
        /// </summary>
        private IEnumerator ShowcaseSettle(bool wavesNext)
        {
            const float limit = 120f;
            float end = Time.unscaledTime + limit, quietSince = -1f, panelSince = -1f;
            while (!ShowcaseFailed)
            {
                // once the notebook is read the ending is owed to no step: the chronology starts by
                // itself and ends in the credits panel, which is the end of the run and must never be closed as a leftover.
                // The loop films it (ShowcaseEnding) and waits for that panel. Before this, the lock board, the notebook
                // scene and the chronology ran on without a quiet gap inside this wait, and the credits were closed here.
                if (story.chapter == Chapter.Complete || story.chapter == Chapter.Farewell && Quest.Done(story, StepId.Notebook)) yield break;
                if (Time.unscaledTime > end)
                {
                    ShowcaseFail(showcaseStep, $"the game did not come to rest: a scene, a jump, a hall load or a panel kept running (waited {limit:F0} s)");
                    yield break;
                }
                if (busy || momentActive || streaming || launching || loading.Count > 0) quietSince = panelSince = -1f;
                else if (ui.Modal)
                {
                    quietSince = -1f;
                    if (story.kandil <= 0 || wave != null || wavesNext) yield break;
                    if (panelSince < 0f) panelSince = Time.unscaledTime;
                    else if (Time.unscaledTime - panelSince > ShowcasePanelPatience)
                    {
                        Debug.Log($"Antep showcase: a panel left open before {showcaseStep} is closed as Escape would close it.");
                        ui.Close();
                        panelSince = -1f;
                    }
                }
                else
                {
                    panelSince = -1f;
                    if (quietSince < 0f) quietSince = Time.unscaledTime;
                    else if (Time.unscaledTime - quietSince >= ShowcaseQuiet) yield break;
                }
                yield return null;
            }
        }

        /// <summary>The first closed gate whose far side holds the sample, or -1.</summary>
        private int ShowcaseGateBefore(int sample)
        {
            for (int g = 0; g < Quest.GateCount; g++)
            {
                var gate = Quest.Gates[g];
                if (!Quest.Open(story, gate.Id) && sample >= gate.BehindFrom && sample <= gate.BehindTo) return g;
            }
            return -1;
        }

        /// <summary>A closed gate stands before the step in hand: walk up to it (its Stand) and wait for the rope to drop.</summary>
        private IEnumerator ShowcaseGate(int g)
        {
            var gate = Quest.Gates[g];
            string step = showcaseStep;
            showcaseStep = $"gate {gate.Id} (before {step})";
            if (!Quest.Unlocks(story, gate.Id)) { ShowcaseFail(showcaseStep, "the step in hand lies beyond it and its needs are not held"); yield break; }
            if (FilmVisit && gate.Id == GateId.DioramaNeck && currentRoom != 5)
            {
                // The painting gallery connects the two chapters and has no quest card of its own.
                yield return ShowcaseStroll(6802, 7120, false);
                yield return ShowcaseCue("paintings", false);
            }
            if (!gate.AtOnce && stable != gate.Stand)
            {
                Jump(gate.Stand);
                yield return null;
                yield return ShowcaseMust(() => !busy && !streaming, 30f, "the jump to the gate did not land");
                if (ShowcaseFailed) yield break;
            }
            yield return ShowcaseMust(() => Quest.Open(story, gate.Id), 20f, "the rope did not open for a visitor who holds what it asks for");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("gate_" + gate.Id);
        }

        /// <summary>Plays the step in hand through its site, or waits for a step that has none.</summary>
        private IEnumerator ShowcaseStep(Quest.Step step)
        {
            var id = step.Id;
            if (step.Site == SiteAction.Arrive)
            {
                if (id == StepId.Arrive) yield return ShowcaseArrive(step);
                // Moment 4: owed by the state, it plays by itself (MomentsTick); it is filmed by ShowcaseSealFrames.
                else yield return ShowcaseMust(() => Quest.Done(story, id), 120f, "a step with no site did not play by itself");
                yield break;
            }
            if (!Quest.Ready(story, id))
            {
                // A step that lacks only its photograph: the picture is taken first, as the viewfinder would.
                int lacking = step.NeedPhotos & ~story.photos;
                if (lacking != 0 && story.level == step.Level && story.moment == step.Moment && story.kandil > 0 &&
                    (story.steps & step.NeedSteps) == step.NeedSteps && (story.items & step.NeedItems) == step.NeedItems && (story.gates & step.NeedGates) == step.NeedGates)
                {
                    for (int s = 0; s < Quest.SubjectCount; s++) if ((lacking & 1 << s) != 0) TakePhoto((SubjectId)s);
                    yield return ShowcaseCue("photo_" + id);
                }
            }
            if (!Quest.Ready(story, id)) { ShowcaseFail(id.ToString(), "it is the step in hand but not ready"); yield break; }
            yield return ShowcaseGo(step);
            if (ShowcaseFailed) yield break;
            var target = ShowcaseSite(step);
            if (!target) { ShowcaseFail(id.ToString(), $"no ({step.Site}, {step.Number}) site is loaded at #{step.Sample}"); yield break; }
            engagedGuide = target.guide;
            OpenSite(target);
            // the box card answers itself within its beat, so it is filmed early.
            if (id == StepId.Box) { yield return ShowcaseWait(.7f); yield return ShowcaseCue("box_card"); yield return ShowcaseWait(1.5f); }
            else yield return ShowcaseWait(2.2f);
            yield return ShowcaseCue("step_" + id);
            if (id == StepId.Waves) { yield return ShowcaseWaves(); yield break; }
            yield return ShowcaseBoard(id);
            if (ShowcaseFailed) yield break;
            // The step is done; a scene may still be closing (finish first, then stage). A collapse goes back to the loop.
            yield return ShowcaseMust(() => Quest.Done(story, id) || story.kandil <= 0, 150f, "it was opened at its site and not done");
            if (id == StepId.Box && !ShowcaseFailed && story.kandil > 0)
            {
                // the lock board and the notebook follow the box by themselves; review frames of both.
                yield return ShowcaseMust(() => Quest.Done(story, StepId.Locks) || ui.Modal, 20f, "the lock board did not follow the box");
                if (!ShowcaseFailed && !Quest.Done(story, StepId.Locks)) { yield return ShowcaseWait(2f); yield return ShowcaseCue("locks"); }
                yield return ShowcaseMust(() => Quest.Done(story, StepId.Notebook) || momentActive && stageSpeech, 60f, "the notebook scene did not follow the locks");
                if (!ShowcaseFailed && !Quest.Done(story, StepId.Notebook)) { yield return ShowcaseWait(1.5f); yield return ShowcaseCue("notebook"); }
            }
        }

        /// <summary>Stands the visitor at the step's sample (the dolly's last place when it is already there).</summary>
        private IEnumerator ShowcaseGo(Quest.Step step)
        {
            if (stable == step.Sample && currentRoom == route.samples[step.Sample].room) yield break;
            if (FilmVisit && step.Id == StepId.Ticket)
            {
                yield return ShowcaseStroll(2860, 3090, true);
                yield return ShowcaseCue("court", false);
            }
            Jump(step.Sample);
            yield return null;
            yield return ShowcaseMust(() => !busy && !streaming, 30f, "the jump to the step did not land");
            yield return ShowcaseWait(.8f);
        }

        /// <summary>The site that performs the step: (Site, Number) among the loaded sites, or null (the run then fails naming the step).</summary>
        private MuseumSite ShowcaseSite(Quest.Step step)
        {
            for (int i = 0; i < sites.Count; i++)
                if (sites[i] && sites[i].action == step.Site && sites[i].number == step.Number) return sites[i];
            return null;
        }

        /// <summary>
        /// The boards wait for a player: once one is up for the step in hand it is solved through its own handlers
        /// (the map's check, the valves and the water's arrival, the telegram's send, the cart's places), and a box
        /// card that has not answered itself is confirmed by its own button. Everything else answers itself.
        /// </summary>
        private IEnumerator ShowcaseBoard(StepId id)
        {
            bool board = id is StepId.ZelihaMap or StepId.WaterLock or StepId.Telegram or StepId.HasanCart or StepId.Box;
            if (!board) yield break;
            yield return ShowcaseMust(() => Quest.Done(story, id) || story.kandil <= 0 || ui.Modal && !momentActive && !busy, 150f, "its board did not come up");
            if (ShowcaseFailed || Quest.Done(story, id) || story.kandil <= 0) yield break;
            yield return ShowcaseWait(1.2f);
            switch (id)
            {
                case StepId.ZelihaMap:
                    path.Clear(); path.AddRange(Journey.MapSolution);
                    ShowMap();
                    yield return ShowcaseWait(1.2f);
                    yield return ShowcaseCue("map_route");
                    CheckRoute();
                    break;
                case StepId.WaterLock:
                    Array.Copy(Journey.Valves, valves, valves.Length);
                    ShowWater();
                    yield return ShowcaseWait(1.2f);
                    yield return ShowcaseCue("water_flow");
                    // The board pays out by itself when the water arrives; its own callback is the safety net.
                    for (float until = Time.unscaledTime + 6f; !Quest.Done(story, id) && Time.unscaledTime < until;) yield return null;
                    if (!Quest.Done(story, id) && ui.Modal) WaterArrived();
                    break;
                case StepId.Telegram:
                    telegram.Clear(); telegram.AddRange(Journey.Code);
                    ShowTelegram();
                    yield return ShowcaseWait(1.2f);
                    yield return ShowcaseCue("telegram_code");
                    SendTelegram();
                    break;
                case StepId.HasanCart:
                    var plan = Journey.Deliveries[1];
                    yield return ShowcaseCue("cart");
                    for (int guard = 0; guard < plan.Length + 2 && delivery.Count < plan.Length && !Quest.Done(story, id); guard++)
                    {
                        ChoosePlace(1, plan[delivery.Count]);
                        yield return ShowcaseWait(.45f);
                    }
                    break;
                case StepId.Box:
                    // The finale's own card answers itself in unattended playback; the seam's stand-in waits for its button.
                    yield return ShowcaseWait(1.6f);
                    yield return ShowcaseCue("box");
                    if (!Quest.Done(story, id) && !ShowcaseTap(StoryScript.BoxConfirm) && ui.Modal)
                        Debug.Log("Antep showcase: the box card carries no confirm button; waiting for it to answer itself.");
                    break;
            }
            yield return ShowcaseWait(1f);
            yield return ShowcaseCue("solved_" + id);
        }

        /// <summary>
        /// The three looks of moment 3 (; MuseumGaze). The playback turns toward each place that is
        /// asked for, as a player would by dragging, and the game itself judges that the place has been looked at.
        /// </summary>
        private IEnumerator ShowcaseWaves()
        {
            yield return ShowcaseMust(() => !busy && !momentActive, 30f, "the panorama did not come to rest");
            if (ShowcaseFailed) yield break;
            if (!gazing && !Quest.Done(story, StepId.Waves)) GazeBegin();
            for (int guard = 0; guard <= StoryScript.Looks.Length && !ShowcaseFailed && story.chapter == Chapter.Panorama; guard++)
            {
                int number = story.wave;
                bool filmed = false;
                float limit = Time.unscaledTime + 60f, asked = -1f;
                while (story.chapter == Chapter.Panorama && story.wave == number)
                {
                    if (Time.unscaledTime > limit) { ShowcaseFail("Waves", $"look {number} was not seen (asked for {gazeAim}, held {gazeHeld:F1} s)"); yield break; }
                    if (!gazing) { ShowcaseFail("Waves", $"the ring view was left before look {number} was seen"); yield break; }
                    GazeSteer();
                    if (gazeAim >= 0 && asked < 0f) asked = Time.unscaledTime;
                    if (!filmed && asked >= 0f && Time.unscaledTime - asked > .9f) { filmed = true; yield return ShowcaseCue("wave" + number); }
                    yield return null;
                }
                // The grandfather's line about the place is up.
                yield return ShowcaseWait(1.5f);
                yield return ShowcaseCue("wave" + number + "_seen");
            }
            if (ShowcaseFailed || story.kandil <= 0) yield break;
            yield return ShowcaseMust(() => Quest.Done(story, StepId.Waves), 30f, "the third look was seen and its clue not handed over");
        }

        /// <summary>The tram ride, the walk off the platform, the cut to the museum steps and the walk up to the door.</summary>
        private IEnumerator ShowcaseArrive(Quest.Step step)
        {
            yield return ShowcaseWait(2.4f);
            yield return ShowcaseCue("tram");
            yield return ShowcaseMust(() => !arrival && !opening && !busy, 60f, "the tram did not arrive");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(FilmVisit ? 3.2f : 1.6f);
            yield return ShowcaseCue("platform");
            if (FilmVisit)
            {
                // Continue from the doors without a jump or a detour through the menu.
                guidePaused = false;
                guiding = demoPlaying = showcaseThird = true;
                body.enabled = false;
                SeekGuide(PlatformStart);
                yield return ShowcaseWait(7f);
                yield return ShowcaseCue("walk");
                yield return ShowcaseMust(() => stable >= MuseumFoot, 205f, "the pedestrian approach did not reach the entrance");
                if (ShowcaseFailed) yield break;
                yield return ShowcaseCue("museum");
                yield return ShowcaseMust(() => Quest.Done(story, StepId.Arrive), 40f, "walking in did not complete the arrival");
                ShowcaseStand();
                yield return ShowcaseWait(.4f);
                yield break;
            }
            ShowcaseWalk(PlatformStart, StationEnd, true);
            yield return ShowcaseWait(7f);
            yield return ShowcaseCue("walk");
            yield return ShowcaseMust(() => currentRoom == route.samples[MuseumFoot].room && !momentActive && !busy, 90f, "the cut from the station to the museum steps did not come");
            ShowcaseStand();
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("museum");
            // Up the steps: the step is done as the visitor passes the door (its sample).
            if (Quest.Done(story, StepId.Arrive)) yield break;
            yield return ShowcaseMust(() => !busy && !momentActive, 30f, "the museum steps did not come to rest");
            if (ShowcaseFailed) yield break;
            ShowcaseWalk(MuseumFoot + 4, step.Sample + 40, true);
            yield return null;
            yield return ShowcaseMust(() => Quest.Done(story, StepId.Arrive), 60f, "the walk up to the museum door did not complete it");
            ShowcaseStand();
            yield return ShowcaseWait(.4f);
        }

        /// <summary>
        /// Part B: Nuri Hoca's door answered wrong until the canlandırma collapses, then "Bölümü baştan oyna".
        /// Through the real scene when the keepers' door is there (its unattended answer is set to a wrong one),
        /// otherwise the three guesses are lost directly through LoseKandil.
        /// </summary>
        private IEnumerator ShowcaseLoss(Quest.Step step)
        {
            showcaseStep = "the deliberate collapse at " + step.Id;
            yield return ShowcaseGo(step);
            if (ShowcaseFailed) yield break;
            var site = ShowcaseSite(step);
            yield return ShowcaseCue("nuri");
            // Every kandil that goes out from here to the collapse is asked for: the watch counts them, this takes them off.
            showcaseLosses -= story.kandil;
            // The keepers' door answers itself with keepersDemoAnswer (0 right, 1 a wrong answer of the question's own
            // table: keepers' NOTES 3.4). It is read by name so this file compiles against the seam's stand-in too.
            var answer = typeof(MuseumGame).GetField("keepersDemoAnswer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (answer != null && answer.FieldType == typeof(int) && site)
            {
                int kept = (int)answer.GetValue(this);
                answer.SetValue(this, 1);
                try
                {
                    // His site is opened again after each scene until none is left: the door may ask all three questions
                    // in one scene or end after each wrong answer.
                    for (int visit = 0; visit < 4 && story.kandil > 0 && !ShowcaseFailed; visit++)
                    {
                        yield return ShowcaseMust(() => !busy && !momentActive || story.kandil <= 0, 30f, "Nuri Hoca's scene did not come to rest");
                        if (ShowcaseFailed || story.kandil <= 0) break;
                        int before = story.kandil;
                        engagedGuide = site.guide;
                        OpenSite(site);
                        yield return ShowcaseMust(() => story.kandil < before || Quest.Done(story, StepId.Quiz1), 150f, "a wrong answer did not put a kandil out");
                        if (Quest.Done(story, StepId.Quiz1)) { ShowcaseFail(showcaseStep, "the door was passed on wrong answers"); yield break; }
                    }
                }
                finally { answer.SetValue(this, kept); }
            }
            else
            {
                // The seam's stand-in door: the three guesses are lost directly.
                for (int guess = 0; guess < 3 && story.kandil > 0; guess++)
                {
                    LoseKandil(Cause.Guess);
                    yield return ShowcaseWait(1.6f);
                }
            }
            if (ShowcaseFailed) yield break;
            yield return ShowcaseMust(() => story.kandil == 0 && ShowcaseButton(StoryScript.RestartButton) != null, 20f, $"the collapse panel did not offer \"{StoryScript.RestartButton}\"");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("collapse");
            ShowcaseTap(StoryScript.RestartButton);
            yield return ShowcaseMust(() => !busy && !launching && story.kandil == Quest.Kandil && story.level == 1 && Quest.Done(story, StepId.Film) && !Quest.Done(story, StepId.Quiz1) &&
                                            story.anchor == Quest.AfterFilm, 30f, $"\"{StoryScript.RestartButton}\" did not start Level 1 again outside the cinema");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("restart");
        }

        /// <summary>Both levels are won: the chronology starts by itself (FinaleTick) and ends in the credits.</summary>
        private IEnumerator ShowcaseEnding()
        {
            showcaseStep = "the closing chronology";
            yield return ShowcaseMust(() => momentActive || story.chapter == Chapter.Complete, 30f, "it did not start by itself");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(2.6f);
            yield return ShowcaseCue("ending");
            yield return ShowcaseMust(() => stageSpeech || !momentActive, 30f, "its first date was not spoken");
            yield return ShowcaseWait(1.4f);
            yield return ShowcaseCue("ending_chronology");
            yield return ShowcaseMust(() => story.chapter == Chapter.Complete && !momentActive, 180f, "it did not end in the credits");
        }

        /// <summary>Part B, after the credits: "Bölüm seç", Level 2 on a scratch story, and back through the menu to the finished save.</summary>
        private IEnumerator ShowcaseLevelSelect()
        {
            showcaseStep = "level select";
            ShowChapters();
            yield return ShowcaseMust(() => ShowcaseButton(StoryScript.LevelStarts[1]) != null, 10f, "the credits do not offer Level 2");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(1.2f);
            yield return ShowcaseCue("levels");
            ShowcaseTap(StoryScript.LevelStarts[1]);
            yield return ShowcaseMust(() => running && !busy && !launching && replaying && story.level == 2 && story.chapter == Quest.Running && !Quest.Done(story, StepId.Moment1),
                60f, "Level 2 did not start");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(3f);
            yield return ShowcaseCue("level2");
            yield return ShowcaseMust(() => !busy && !momentActive, 30f, "the Level 2 start did not come to rest");
            if (ShowcaseFailed) yield break;
            ShowPause();
            yield return ShowcaseMust(() => ShowcaseButton(StoryScript.MenuButton) != null, 10f, "the pause panel offers no way to the menu");
            if (ShowcaseFailed) yield break;
            ShowcaseTap(StoryScript.MenuButton);
            yield return ShowcaseMust(() => !running && !replaying && story != null && story.chapter == Chapter.Complete, 20f, "the menu did not bring the finished story back");
            if (ShowcaseFailed) yield break;
            yield return ShowcaseWait(1f);
            yield return ShowcaseCue("menu");
        }

        /// <summary>Waits for the game to reach a state; past the limit the run fails, naming the step it waited for.</summary>
        private IEnumerator ShowcaseMust(Func<bool> reached, float limit, string what)
        {
            float end = Time.unscaledTime + limit;
            while (!ShowcaseFailed && !reached())
            {
                if (Time.unscaledTime > end) { ShowcaseFail(showcaseStep, $"{what} (waited {limit:F0} s)"); yield break; }
                yield return null;
            }
        }

        private void ShowcaseFail(string step, string why)
        {
            if (ShowcaseFailed) return;
            showcaseFailure = $"{step}: {why}";
            Debug.LogError($"Antep showcase: FAILED at {step}: {why}. {ShowcaseState()}");
        }

        private string ShowcaseState() => story == null ? "No story." :
            $"State: chapter {story.chapter}, level {story.level}, kandil {story.kandil}, moment {story.moment}, steps {Convert.ToString(story.steps, 2)}, " +
            $"gates {Convert.ToString(story.gates, 2)}, anchor #{story.anchor}, visitor #{stable} in hall {currentRoom}, next {(Quest.Next(story) is int n && n >= 0 ? ((StepId)n).ToString() : "none")}.";

        /// <summary>
        /// The three cues that fail the run, checked every frame of a story session: the chronology filmed in a
        /// hall that is not loaded, the visitor's sample behind a closed gate (for more than a moment, so the frames
        /// of a level restart before its jump lands do not count), a step done while a gate before its sample is closed.
        /// </summary>
        private void ShowcaseWatch()
        {
            if (ShowcaseFailed || !running || tour || story == null) return;
            // Kandil that go out are counted for the report (the deliberate ones are taken off by the playback).
            if (!ReferenceEquals(story, showcaseStory)) { showcaseStory = story; showcaseKandil = story.kandil; showcaseSteps = showcaseGates = -1; }
            if (story.kandil < showcaseKandil) showcaseLosses += showcaseKandil - story.kandil;
            showcaseKandil = story.kandil;
            int hall = route.samples[PanoramaView].room;
            if (!rooms.ContainsKey(hall))
                foreach (int view in ClosingViews)
                    if ((eyes.transform.position - route.samples[view].Eye).sqrMagnitude < .3f * .3f)
                    {
                        ShowcaseFail(showcaseStep, $"the camera is on the chronology's stand #{view} while hall {hall} is not loaded");
                        return;
                    }
            // moment 4 starts by itself, usually while the playback waits for the game to rest
            // after the waves, so it is filmed from here: once, when the grandfather's lines are up over the 1920 set.
            if (!showcaseSealFilmed && momentActive && stageSpeech && story.moment == 4 && !Quest.Done(story, StepId.Seal))
            {
                showcaseSealFilmed = true;
                StartCoroutine(ShowcaseSealFrames());
            }
            if (!GatesHold) { showcaseBehind = -1f; return; }
            if (!busy && Quest.Behind(story.gates, stable))
            {
                if (showcaseBehind < 0f) showcaseBehind = Time.unscaledTime;
                else if (Time.unscaledTime - showcaseBehind > .3f) { ShowcaseFail(showcaseStep, $"the visitor's sample #{stable} lies behind a closed gate"); return; }
            }
            else showcaseBehind = -1f;
            if (story.steps == showcaseSteps && story.gates == showcaseGates) return;
            showcaseSteps = story.steps; showcaseGates = story.gates;
            for (int i = 0; i < Quest.StepCount; i++)
                if (Quest.Done(story, (StepId)i) && Quest.Behind(story.gates, Quest.Steps[i].Sample))
                {
                    ShowcaseFail(showcaseStep, $"step {(StepId)i} is done while a gate before its sample #{Quest.Steps[i].Sample} is closed");
                    return;
                }
        }

        private bool showcaseSealFilmed;

        /// <summary>Review frames of moment 4 (integration step, session 2): the set while the grandfather speaks, then the seal on screen.</summary>
        private IEnumerator ShowcaseSealFrames()
        {
            yield return ShowcaseWait(1.5f);
            yield return ShowcaseCue("moment4_set", false);
            for (float end = Time.unscaledTime + 60f; momentActive && stageSpeech && Time.unscaledTime < end;) yield return null;
            if (!momentActive) yield break;
            yield return ShowcaseWait(1.4f);
            if (momentActive) yield return ShowcaseCue("moment4_seal", false);
        }

        /// <summary>An active, interactable button of the interface with this label (buttons are named "Button " + label).</summary>
        private Button ShowcaseButton(string label)
        {
            if (string.IsNullOrEmpty(label) || ui.Root == null) return null;
            foreach (var button in ui.Root.root.GetComponentsInChildren<Button>(false))
                if (button.name == "Button " + label && button.IsInteractable()) return button;
            return null;
        }

        /// <summary>Presses a button of the interface the way a tap would. False when there is none with that label.</summary>
        private bool ShowcaseTap(string label)
        {
            var button = ShowcaseButton(label);
            if (!button) return false;
            Debug.Log($"Antep showcase: taps \"{label}\".");
            button.onClick.Invoke();
            return true;
        }
    }
}
