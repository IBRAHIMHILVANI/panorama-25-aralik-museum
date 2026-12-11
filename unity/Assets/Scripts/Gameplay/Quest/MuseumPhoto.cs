using System;
using UnityEngine;

namespace AntepMuseum
{
    // The viewfinder mode, the subject test, the pictures held.
    //
    // The viewfinder is a mode of free walking, not a scripted moment: it uses neither the letterbox
    // nor controlLocked, because both would switch the look pad off. While it is up QuestFrame takes
    // the frame from Walk: the visitor stands, the view is aimed through the visitor's own eyes, and
    // the subject in frame (MuseumSubject.Framed) is named in the caption. A picture is one bit in the
    // save and becomes held in one place only, TakePhoto.
    //
    // Nothing here trusts an event to lower the viewfinder. Whatever takes the frame away is seen the
    // next frame: by QuestFrame (a panel or a scripted moment: free is false), and by the interface's
    // own tick through PhotoReady (a jump, the menu, a wave, the ride, a kandil lost, a moment begun).
    public sealed partial class MuseumGame
    {
        private const int PhotoNone = -1;               // no subject
        private const float PhotoHintSeconds = 3f;      // how long the line under a shot stays

        private bool photoOpen;                         // the viewfinder is up
        private bool photoThird;                        // the view the player had chosen when it went up
        private int photoSubject = PhotoNone;           // SubjectId in frame as of the last test
        private int photoCaption = PhotoNone;           // what the caption line shows: a SubjectId, or PhotoNone for the hint
        private Action photoShutter, photoClose;

        /// <summary>True while the viewfinder is up.</summary>
        internal bool PhotoOpen => photoOpen;

        /// <summary>
        /// A story session of the approved story is running (questOn, running, not a tour, a story). The only
        /// time a picture can become held or the flash can fire: never in the old story, a tour or on the title
        /// screen. Unlike PhotoHeld it stays true on the dolly, in a moment and in a wave, so the showcase and
        /// the build pipeline's fallback (a button that takes the picture with a flash) can use TakePhoto and ui.Flash.
        /// </summary>
        internal bool PhotoSession => questOn && running && !tour && story != null;

        /// <summary>
        /// The camera is in the visitor's hands and this is a time for it: a story session of the approved
        /// story, the item held, a kandil burning, today (no 1920 moment), no wave, not on the tram, not on
        /// the dolly. This is what puts the camera button on the play HUD. Safe before a story exists.
        /// </summary>
        internal bool PhotoHeld =>
            PhotoSession && Quest.Has(story, ItemId.Camera) && story.kandil > 0 && story.moment == 0 &&
            wave == null && !arrival && !opening && !guiding;

        /// <summary>The viewfinder may go up, or stay up, this very frame: PhotoHeld, and no jump, scripted moment or panel.</summary>
        internal bool PhotoReady => PhotoHeld && !busy && !momentActive && !controlLocked && ui != null && !ui.Modal;

        /// <summary>
        /// Raises the viewfinder. Refused unless PhotoReady, that is refused: outside a story session of the
        /// approved story (questOn, running, not a tour, a story), without the camera item, with no kandil left,
        /// inside a 1920 moment (moment above 0), behind a panel (ui.Modal), in a scripted moment (momentActive,
        /// controlLocked), in a wave, on the tram (arrival), while busy (a jump), and also during the opening
        /// and on the guided dolly. The interface refuses it as well while the play HUD is not live (a
        /// dialogue line, the letterbox); then it is lowered again at once.
        /// </summary>
        public void BeginPhoto()
        {
            if (photoOpen || !PhotoReady) return;
            photoOpen = true;
            photoThird = rig.ThirdPerson;
            photoSubject = photoCaption = PhotoNone;
            // Nothing is offered through the viewfinder: the site pin and the action button go, and the
            // E key finds nothing to open. Sites are looked for again the moment it comes down.
            Choose(null);
            lookIdle = 0f;
            rig.ForceEyeView(true);
            photoShutter ??= PhotoShutter;
            photoClose ??= PhotoLower;
            ui.Viewfinder(true, StoryScript.PhotoHint, photoShutter, photoClose);
            // The interface has the last word on what it shows; never stand in a mode that is not on screen.
            if (!ui.ViewfinderOpen) PhotoLower();
        }

        /// <summary>
        /// The frame of the viewfinder, in place of Walk. Called every walking frame of every mode once the
        /// approved story is switched on, also in a tour and with no story: it returns at once unless the
        /// viewfinder is up.
        /// </summary>
        partial void QuestFrame(bool free, ref bool taken)
        {
            // the three looks at the panorama take the frame first (MuseumGaze); the viewfinder is never up then.
            if (gazing && GazeFrame(free)) { taken = true; return; }
            if (!photoOpen) return;
            // Cannot be up here; lowered without a look at the story.
            if (tour || story == null) { PhotoLower(); return; }
            // A panel or a scripted moment took over, or the camera can no longer be used: Walk has this frame.
            if (!free || !PhotoReady) { PhotoLower(); return; }

            taken = true;
            // The V key is read before this hook and would change the view behind the viewfinder.
            if (rig.ThirdPerson != photoThird) PhotoKeepView();
            rig.ForceEyeView(true);
            // The same look input as walking: the look pad, the held right mouse button, the arrow keys.
            Vector2 view = ReadLook();
            yaw += view.x;
            pitch = Mathf.Clamp(pitch - view.y, rig.PitchMin, rig.PitchMax);
            lookIdle = 0f;
            // The visitor stands: the body brakes as it does behind a panel.
            motor.Ease(step);
            speed = motor.Velocity;
            avatar.FollowMovement(speed, step);
            ui.Sprint(motor.Running);
            rig.SetGait(motor.PlanarSpeed, Stride, false);
            rig.Aim(yaw, pitch, step);
            PhotoLook();
        }

        /// <summary>Finds the subject in frame and tells the viewfinder: its name in the caption, or the hint.</summary>
        private void PhotoLook()
        {
            Vector3 eye, gaze;
            float lens = 66f;
            if (eyes)
            {
                // The lens itself: what is tested is what is on screen, also while the view glides to the eye.
                var seen = eyes.transform;
                eye = seen.position; gaze = seen.forward; lens = eyes.fieldOfView;
            }
            else
            {
                eye = transform.position + Vector3.up * route.eyeHeight;
                gaze = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
            }
            var found = MuseumSubject.Framed(eye, gaze);
            photoSubject = found ? found.subject : PhotoNone;
            if (photoSubject != photoCaption)
            {
                photoCaption = photoSubject;
                ui.Viewfinder(true, PhotoName(photoSubject), photoShutter, photoClose);
            }
            // The brackets enclose exactly the part of the picture the test accepts a centre in.
            float cone = Mathf.Tan(MuseumSubject.Cone * Mathf.Deg2Rad) / Mathf.Tan(Mathf.Clamp(lens, 20f, 120f) * .5f * Mathf.Deg2Rad);
            ui.PhotoFocus(photoSubject >= 0, cone);
        }

        /// <summary>The caption for a subject, or the hint when there is none (or its name is not written).</summary>
        private static string PhotoName(int subject)
        {
            var names = StoryScript.Subjects;
            string name = names != null && subject >= 0 && subject < names.Length ? names[subject] : null;
            // An empty name would hide the caption while the brackets say a subject is in frame.
            return string.IsNullOrEmpty(name) ? StoryScript.PhotoHint : name;
        }

        /// <summary>
        /// The shutter: a flash and a click; then, with a subject in frame, TakePhoto and a hint with its name,
        /// and with none the hint only. The viewfinder stays up; close lowers it.
        /// </summary>
        private void PhotoShutter()
        {
            if (!photoOpen || !PhotoReady) return;
            // What the lens sees at the press, not a frame earlier.
            PhotoLook();
            ui.Flash();
            MuseumSound.Play(Cue.Tap);
            int subject = photoSubject;
            if (subject >= 0) TakePhoto((SubjectId)subject);
            ui.Hint(PhotoName(subject), PhotoHintSeconds);
        }

        /// <summary>
        /// Lowers the viewfinder and gives the view back as the player had chosen it. Safe to call in any
        /// mode and at any time; it never looks at the story.
        /// </summary>
        private void PhotoLower()
        {
            if (!photoOpen) return;
            photoOpen = false;
            photoSubject = photoCaption = PhotoNone;
            if (rig)
            {
                if (rig.ThirdPerson != photoThird) PhotoKeepView();
                // Walk, the ride and the dolly each force the eye view again where they need it.
                rig.ForceEyeView(false);
            }
            // Look for a site again at once.
            scan = 0f;
            if (ui != null) ui.Viewfinder(false, null, null, null);
        }

        /// <summary>Puts the player's own choice of view back, as ToggleCamera would have stored it.</summary>
        private void PhotoKeepView()
        {
            rig.SetThirdPerson(photoThird);
            ShowCameraLabel(photoThird);
            PlayerPrefs.SetInt(CameraSetting, photoThird ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Records a picture of a subject as held (Quest.Photograph) and saves. The one place a picture
        /// becomes held: the shutter calls it, and so does unattended playback.
        /// </summary>
        internal void TakePhoto(SubjectId subject)
        {
            // A story session of the approved story only: on the title screen and in a tour the saved
            // story is in memory too, and must not gain a picture there.
            if (!PhotoSession) return;
            // The save keeps one bit per SubjectId and is refused as a whole with any other bit set.
            if ((int)subject < 0 || (int)subject >= Quest.SubjectCount) return;
            Quest.Photograph(story, subject);
            Save();
            RefreshObjective();
        }
    }
}
