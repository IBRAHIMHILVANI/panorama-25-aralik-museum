using System;
using UnityEngine;

namespace AntepMuseum
{
    // Panorama finale ("look, then read" flow). In the approved story the panorama no
    // longer asks for the three aid waves (four neighbourhoods, three orders, a stock, a timer, a kandil at
    // stake): simplified for pacing in the final museum hall.
    //
    // In its place the grandfather asks the visitor to look at three places on the canvas. The visitor pans
    // round the viewing ring (the same ring camera the waves used), brings the place to the middle of the
    // screen and keeps it there for a moment; the grandfather then says one line about it. Nothing can be
    // lost, nothing is timed and nothing is counted but the three looks.
    //
    // Nothing of the rules changes. A look that has been seen is recorded exactly as a won wave was
    // (Journey.EndWave), so the saved state, the old saves, the proofs and the hand-over to clue 3 and
    // moment 4 (QuestWavesWon) are the ones that existed before. The old story still plays the waves.
    public sealed partial class MuseumGame
    {
        private const float GazeHold = 1.3f;            // seconds a place has to stay in the middle of the screen
        private const float GazeWindow = .15f;          // half the width of "the middle", as a fraction of the screen's width
        private const float GazeFirstBeat = 1.4f;       // the ring is shown for at least this long before the first place is asked for
        private const float GazeLead = 40f;             // the opening pan stops this far before the first place, so it waits at the right of the screen
        private const float GazeSweepRate = 55f;        // look units a second of that pan: slow enough to see the canvas go by
        private const float GazeStartTilt = -8f;        // the ring view begins with the eyes a little raised, on the canvas instead of the rail
        private const float GazeStickRate = 70f;        // look units a second for a walking thumb held fully sideways
        private const float GazeRadius = 19.4169f;      // the canvas cylinder of the model, when its panels cannot be measured
        private const float GazeStripStart = -175.652f; // bearing of the strip's left edge, degrees 
        private const float GazeStripTurn = 2.950347f;  // degrees of bearing per metre along the strip
        private const float GazeStripFoot = 1.9406f;    // strip height of the canvas's bottom edge, metres

        /// <summary>
        /// Where the three places are on the canvas, in the stitched strip's own coordinates (metres along it,
        /// metres up it; design notes, section 6): the citadel on its
        /// hill, the stone minaret, the arched market. One row per row of StoryScript.Looks.
        /// </summary>
        private static readonly Vector2[] GazeStrip = { new(62.5f, 6.7f), new(79.2f, 7.0f), new(93.4f, 3.6f) };
        private static readonly int[] GazeFull = { 100, 100, 100, 100 };

        private bool gazing;                // the ring view is up and a place is being looked for
        private int gazeAim = -1;           // the row of StoryScript.Looks the pin and the task line show, -1 none
        private float gazeHeld;             // how long that place has been in the middle of the screen
        private float gazeQuietUntil;       // nothing is asked or judged before this (the grandfather is speaking)
        private bool gazeSweep;             // the opening pan across the canvas is still on its way
        private float gazeSweepTo;          // where it ends
        private Vector3 gazePoint;          // that place in the hall
        private float gazeLook, gazeTilt;   // the look that puts it in the middle (unattended playback looks there itself)
        private bool gazeMeasured;
        private Vector3 gazeAxis;           // the canvas cylinder: a point of its axis at the height of the canvas's bottom edge
        private float gazeReach;            // and its radius

        /// <summary>True while the three looks own the frame (the ring camera, no walking, no sites).</summary>
        internal bool Gazing => gazing;

        /// <summary>
        /// Opens the three looks: after the scene that enters moment 3, and from the panorama's rail whenever
        /// the step is still open (after a pause, "Ana menü" and "Devam et", or a kill). Looks already seen stay seen.
        /// </summary>
        internal void GazeBegin()
        {
            if (!questOn || tour || story == null || gazing || wave != null) return;
            // A reward left waiting by a board that was dismissed inside its beat is settled first; it may start a scene of its own.
            ClaimReward();
            if (momentActive || ui.Modal || busy) return;
            if (story.chapter == Chapter.Farewell)
            {
                // The third look was seen and its clue is still owed (the game was left on the grandfather's last line).
                if (!Quest.Done(story, StepId.Waves)) QuestWavesWon();
                return;
            }
            if (story.chapter != Chapter.Panorama || !Quest.Ready(story, StepId.Waves)) return;
            gazing = true;
            gazeAim = -1;
            gazeHeld = 0f;
            gazeQuietUntil = Time.unscaledTime + GazeFirstBeat;
            // The ring is entered beside the visitor. From there the view pans slowly across the canvas and stops a little
            // before the place that is asked for next, so that place waits at the right of the screen and one short
            // turn brings it to the middle. The three places follow one another to the right.
            watching = false;
            panoramaLook = new Vector2(RingLook(transform.position), GazeStartTilt);
            GazeSolve(GazePlace(Mathf.Clamp(story.wave - 1, 0, StoryScript.Looks.Length - 1)), out float toward, out _);
            gazeSweepTo = toward - GazeLead;
            gazeSweep = !rig.ReducedMotion;
            if (!gazeSweep) panoramaLook.x = gazeSweepTo;
            Choose(null);
            ui.SetMarker(null, eyes);
            waypointSet = false;
            HideWaypoint();
            RefreshObjective();
        }

        /// <summary>Leaves the ring view. What has been seen is saved state already; nothing else is kept here.</summary>
        private void GazeEnd()
        {
            if (!gazing) return;
            gazing = false;
            gazeSweep = false;
            gazeAim = -1;
            gazeHeld = 0f;
            watching = false;
            guidanceDue = 0;
            if (story != null) RefreshObjective();
        }

        /// <summary>
        /// The frame of the three looks, in place of Walk. False when the state no longer owes them (a restart,
        /// a collapse elsewhere, another story): the ring view is left and Walk has the frame.
        /// </summary>
        private bool GazeFrame(bool free)
        {
            bool live = questOn && !tour && story != null && story.kandil > 0;
            // The third look has been seen (Journey.EndWave has set Farewell) and the grandfather is still speaking.
            bool last = live && story.chapter == Chapter.Farewell && !Quest.Done(story, StepId.Waves);
            if (!live || !last && (story.chapter != Chapter.Panorama || !Quest.Ready(story, StepId.Waves)))
            {
                GazeEnd();
                return false;
            }
            float now = Time.unscaledTime;
            int look = Mathf.Clamp(story.wave - 1, 0, StoryScript.Looks.Length - 1);
            if (!last && free && !gazeSweep && now >= gazeQuietUntil && look != gazeAim) GazeAsk(look);

            if (free)
            {
                Vector2 view = ReadLook();
                // There is nowhere to walk on the ring view, so the walking thumb (and A / D) turns the view as well:
                // whichever thumb the player uses, the canvas comes round.
                float turn = ui.Movement.x + (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0);
                view.x += Mathf.Clamp(turn, -1f, 1f) * GazeStickRate * step;
                if (gazeSweep)
                {
                    // The opening pan; the player's own hand ends it at once.
                    if (Mathf.Abs(view.x) > .01f) gazeSweep = false;
                    else
                    {
                        panoramaLook.x = Mathf.MoveTowardsAngle(panoramaLook.x, gazeSweepTo, GazeSweepRate * step);
                        gazeSweep = Mathf.Abs(Mathf.DeltaAngle(panoramaLook.x, gazeSweepTo)) > .5f;
                    }
                }
                panoramaLook.x += view.x;
                panoramaLook.y = Mathf.Clamp(panoramaLook.y - view.y, PanoramaUp, PanoramaDown);
            }
            motor.Ease(step);
            speed = motor.Velocity;
            avatar.FollowMovement(speed, step);
            panoramaTick = true;
            AimPanorama();

            if (last)
            {
                // His last line has been heard: clue 3 and moment 4, exactly as after the third wave.
                if (free && now >= gazeQuietUntil) { GazeEnd(); QuestWavesWon(); }
                return true;
            }
            if (!free || gazeAim < 0) { gazeHeld = 0f; return true; }
            // Judged on what is on screen, after the camera has made its move for the frame.
            gazeHeld = GazeCentred() ? gazeHeld + step : Mathf.Max(0f, gazeHeld - step * 2f);
            if (gazeHeld >= GazeHold) GazeSeen(gazeAim);
            return true;
        }

        /// <summary>
        /// Unattended playback looks toward the place that is asked for. Called by the showcase on every frame of a
        /// look, so the looks are seen when the showcase plays them and never behind its back.
        /// </summary>
        private void GazeSteer()
        {
            if (!gazing || gazeAim < 0) return;
            panoramaLook.x = Mathf.MoveTowardsAngle(panoramaLook.x, gazeLook, 70f * step);
            panoramaLook.y = Mathf.MoveTowards(panoramaLook.y, gazeTilt, 30f * step);
        }

        /// <summary>The grandfather asks for a place: the task line, the pin on the canvas and where unattended playback has to look.</summary>
        private void GazeAsk(int look)
        {
            gazeAim = look;
            gazeHeld = 0f;
            gazePoint = GazePlace(look);
            GazeSolve(gazePoint, out gazeLook, out gazeTilt);
            guidanceDue = 0;            // the pin moves on this frame's own guidance tick (QuestWaypoint)
            RefreshObjective();
            ui.Hint(StoryScript.Looks[look].Ask, 5f);
        }

        /// <summary>The place is in the middle third of the screen and in front of the camera.</summary>
        private bool GazeCentred()
        {
            if (!eyes) return false;
            Vector3 seen = eyes.WorldToViewportPoint(gazePoint);
            return seen.z > .5f && Mathf.Abs(seen.x - .5f) < GazeWindow && seen.y > .06f && seen.y < .94f;
        }

        /// <summary>
        /// A place has been looked at. It is saved at once, as a won wave was; then the grandfather says his
        /// line, and the next place is asked for when he has finished.
        /// </summary>
        private void GazeSeen(int look)
        {
            gazeHeld = 0f;
            if (!story.EndWave(GazeFull, Mathf.Clamp(story.waveReserve, 0, 130))) { GazeEnd(); return; }
            Save();
            var text = StoryScript.Looks[look];
            string speaker = StoryScript.Keepers[(int)KeeperId.Halil].Name;
            float seconds = Mathf.Max(5f, MuseumVoice.Seconds(speaker, text.Line) + 1.2f);
            MuseumSound.Play(Cue.Confirm);
            MuseumSound.Haptic(1);
            ui.Hint(text.Line, seconds);
            ui.VoiceHint(speaker, text.Line, seconds);
            gazeQuietUntil = Time.unscaledTime + seconds;
            // No pin and no task while he speaks; the canvas can still be looked round.
            gazeAim = -1;
            waypointSet = false;
            HideWaypoint();
            RefreshObjective();
        }

        /// <summary>The task line while a place is asked for; the step's own line otherwise.</summary>
        private void GazeObjective(ref string text)
        {
            if (!gazing || gazeAim < 0 || gazeAim >= StoryScript.Looks.Length) return;
            text = $"{StoryScript.Looks[gazeAim].Ask}  ·  {gazeAim + 1}/{StoryScript.Looks.Length}";
        }

        /// <summary>The pin of the place that is asked for. True when the three looks own the guidance.</summary>
        private bool GazeWaypoint()
        {
            if (!gazing) return false;
            if (gazeAim >= 0 && gazeAim < StoryScript.Looks.Length) SetWaypoint(gazePoint, StoryScript.Looks[gazeAim].Pin);
            return true;
        }

        // ------------------------------------------------------------------ where the places are

        /// <summary>A place of <see cref="GazeStrip"/> in the hall: on the canvas cylinder, at the strip's bearing and height.</summary>
        private Vector3 GazePlace(int look)
        {
            GazeMeasure();
            Vector2 strip = GazeStrip[Mathf.Clamp(look, 0, GazeStrip.Length - 1)];
            float bearing = (GazeStripStart + strip.x * GazeStripTurn) * Mathf.Deg2Rad;
            // The import mirrors the model's x, so a bearing of the model is measured against -x here (CampaignScenes.TurnPanoramaProps).
            return gazeAxis + new Vector3(-Mathf.Cos(bearing), 0f, Mathf.Sin(bearing)) * gazeReach + Vector3.up * (strip.y - GazeStripFoot);
        }

        /// <summary>
        /// Measures the canvas once from its eight panels (the generator names them Panorama_…_Canvas_…): the
        /// axis, the radius and the height of the bottom edge. Without them the ring's own centre stands in.
        /// </summary>
        private void GazeMeasure()
        {
            if (gazeMeasured) return;
            var ring = new Bounds();
            int panels = 0;
            foreach (var panel in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                string name = panel.name;
                if (!name.StartsWith("Panorama_", StringComparison.Ordinal) || !name.Contains("_Canvas_")) continue;
                if (panels++ == 0) ring = panel.bounds; else ring.Encapsulate(panel.bounds);
            }
            if (panels >= 8)
            {
                gazeMeasured = true;
                gazeAxis = new Vector3(ring.center.x, ring.min.y, ring.center.z);
                gazeReach = (ring.extents.x + ring.extents.z) * .5f;
                return;
            }
            // Not kept: the hall may simply not be loaded yet, and the next question measures again.
            Debug.LogWarning($"Antep: {panels} panorama panels found instead of 8; the three looks are placed from the viewing ring.");
            gazeAxis = new Vector3(ringCentre.x, ringCentre.y - route.eyeHeight - 2.4f, ringCentre.z);
            gazeReach = GazeRadius;
        }

        /// <summary>The look value (and the tilt) of the ring camera that puts a point in the middle of the screen.</summary>
        private void GazeSolve(Vector3 point, out float look, out float tilt)
        {
            look = 0f; tilt = 0f;
            float best = float.MaxValue;
            for (int i = 0; i < 720; i++)
            {
                float candidate = i * .5f;
                RingPose(candidate, out Vector3 eye, out float heading, out float lean);
                Vector3 toward = point - eye;
                float off = Mathf.Abs(Mathf.DeltaAngle(heading, Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg));
                if (off >= best) continue;
                best = off;
                look = candidate;
                float rise = -Mathf.Atan2(toward.y, new Vector2(toward.x, toward.z).magnitude) * Mathf.Rad2Deg;
                tilt = Mathf.Clamp(rise - lean, PanoramaUp, PanoramaDown);
            }
        }
    }
}
