using System;
using UnityEngine;
using UnityEngine.Video;

namespace AntepMuseum
{
    /// <summary>
    /// The film's lines as moving
    /// pictures: one clip a line (Resources/Film/shot1 … shot7, made by design notes), in which the
    /// grandfather says the line himself. The reel plays a clip into a picture that the film lays on the picture layer
    /// and on the hall's screen exactly as it lays a still, and plays the clip's own sound at the level of the voices.
    ///
    /// The clips are dressing, like the stills. A build without them, a clip that will not open, or a phone that takes
    /// too long to start one: the line keeps its still and its recorded voice, as before.
    /// </summary>
    public sealed class FilmReel : MonoBehaviour
    {
        private const int Width = 1280, Height = 720;

        private VideoPlayer player;
        private AudioSource sound;
        private RenderTexture picture;
        private bool broken, ducking, shown;
        private float endedAt = -1f;

        /// <summary>The clip of a line of the film (0 is the first), or null when this build has none for it.</summary>
        public static VideoClip ClipOf(int line)
        {
            try { return Resources.Load<VideoClip>("Film/shot" + (line + 1)); }
            catch (Exception problem) { Debug.LogException(problem); return null; }
        }

        /// <summary>What the reel shows. Black between clips.</summary>
        public Texture Picture => picture;
        /// <summary>The clip that was loaded can start at once.</summary>
        public bool Ready => player && !broken && player.isPrepared;
        /// <summary>The clip that was loaded cannot be played.</summary>
        public bool Broken => broken;
        public bool Rolling => player && player.isPlaying;
        /// <summary>The clip that was started has played to its end, at least <paramref name="seconds"/> ago.</summary>
        public bool Ended(float seconds) => endedAt >= 0f && Time.unscaledTime - endedAt >= seconds;
        /// <summary>How far into the loaded clip the reel is, in seconds.</summary>
        public double Seconds => player ? player.time : 0d;

        /// <summary>Opens a clip without showing it yet. <see cref="Ready"/> turns true when it can start.</summary>
        public void Load(VideoClip clip)
        {
            Build();
            broken = false;
            endedAt = -1f;
            // The last picture of the clip before stays up while this one opens: one shot cuts to the next, with no black between.
            player.Stop();
            if (!shown) Blank();
            player.clip = clip;
            player.Prepare();
        }

        /// <summary>Starts the loaded clip. Its sound follows the "Seslendirme" switch, like every voice.</summary>
        public void Roll()
        {
            if (!Ready) return;
            sound.volume = MuseumVoice.Enabled ? MuseumVoice.Level : 0f;
            shown = true;
            endedAt = -1f;
            player.Play();
        }

        /// <summary>Stops the clip where it is; the last picture stays until the next <see cref="Load"/>.</summary>
        public void Rest()
        {
            if (player && (player.isPlaying || player.isPrepared)) player.Pause();
            if (sound) sound.volume = 0f;
            Duck(false);
        }

        private void Update()
        {
            if (!player) return;
            // Music and room tone give way while he speaks, through the switch the voices use. A recorded voice that
            // ends just now lifts that switch; it is set again here for as long as the clip runs.
            bool heard = player.isPlaying && sound.volume > 0f;
            if (heard) { ducking = true; MuseumSound.Menu(true); }
            else if (ducking) Duck(false);
        }

        private void Duck(bool on)
        {
            if (ducking == on) return;
            ducking = on;
            MuseumSound.Menu(on);
        }

        private void Build()
        {
            if (player) return;
            picture = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32) { name = "Film reel", useMipMap = false, wrapMode = TextureWrapMode.Clamp };
            picture.Create();
            Blank();
            sound = gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.priority = 0;
            sound.spatialBlend = 0f; sound.dopplerLevel = 0f; sound.reverbZoneMix = 0f;
            player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.source = VideoSource.VideoClip;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.targetTexture = picture;
            player.aspectRatio = VideoAspectRatio.FitInside;
            player.isLooping = false;
            player.skipOnDrop = true;
            player.waitForFirstFrame = true;
            player.audioOutputMode = VideoAudioOutputMode.AudioSource;
            player.controlledAudioTrackCount = 1;
            player.EnableAudioTrack(0, true);
            player.SetTargetAudioSource(0, sound);
            player.errorReceived += (_, message) => { broken = true; Debug.LogWarning("Film reel: " + message); };
            player.loopPointReached += _ => { if (endedAt < 0f) endedAt = Time.unscaledTime; };
        }

        private void Blank()
        {
            if (!picture) return;
            var before = RenderTexture.active;
            RenderTexture.active = picture;
            GL.Clear(false, true, Color.black);
            RenderTexture.active = before;
        }

        private void OnDisable() { Rest(); shown = false; }

        private void OnDestroy()
        {
            if (!picture) return;
            if (player) player.targetTexture = null;
            picture.Release();
            Destroy(picture);
        }
    }
}
