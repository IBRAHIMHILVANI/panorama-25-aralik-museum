using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The player behind <see cref="MuseumVoice"/>: one hidden object that
    /// survives scene loads and owns the two voice sources (the line being said and the one fading out
    /// under it when a line is skipped). It runs before the game and the interface each frame, so the
    /// typewriter and a talking portrait read this frame's position of the voice.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    internal sealed class VoicePlayer : MonoBehaviour
    {
        private const float FadeOut = .08f;     // a cut line fades this fast: no click, no overlap worth hearing
        private const float Wait = .35f;        // the typewriter waits this long for a clip still loading, then types on its own
        private const float Hold = 1.2f;        // the duck stays this long after a voice, over the gap to the next line
        private const float Lead = .15f;        // the text runs this far ahead of the voice, so the eye is never behind the ear

        private enum State { Idle, Loading, Playing, Ended }

        private struct Pending { public ResourceRequest request; public string path; }

        private static VoicePlayer instance;
        private static bool closing;

        public static VoicePlayer Existing => instance;

        public static VoicePlayer Instance
        {
            get
            {
                if (instance) return instance;
                if (closing || !Application.isPlaying) return null;
                var host = new GameObject("Museum voice") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(host);
                return host.AddComponent<VoicePlayer>();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { instance = null; closing = false; }

        private readonly AudioSource[] sources = new AudioSource[2];
        private readonly string[] sourcePath = new string[2];
        private readonly bool[] fading = new bool[2];
        private readonly List<Pending> dropped = new List<Pending>();

        private State state;
        private MuseumVoice.Line line;
        private string speaker, requestPath;
        private ResourceRequest request;
        private AudioClip clip;
        private Object owner;
        private bool owned, ducking, panelWas;
        private int front, ticket, serial, begunFrame = -1;
        private float askedAt, startedAt, holdUntil, time;

        private void Awake()
        {
            instance = this;
            for (int i = 0; i < sources.Length; i++)
            {
                var holder = new GameObject("Voice " + i);
                holder.transform.SetParent(transform, false);
                var source = holder.AddComponent<AudioSource>();
                source.playOnAwake = false; source.loop = false;
                source.priority = 0;                    // a line is never the voice the mixer drops
                source.spatialBlend = 0f; source.dopplerLevel = 0f; source.reverbZoneMix = 0f;
                source.bypassEffects = source.bypassListenerEffects = source.bypassReverbZones = true;
                source.volume = MuseumVoice.Level;
                sources[i] = source;
            }
        }

        private void OnApplicationQuit() => closing = true;

        private void OnDestroy()
        {
            if (instance != this) return;
            instance = null;
            if (ducking && !Panel()) MuseumSound.Menu(false);
        }

        // ------------------------------------------------------------------ calls from the facade

        public int Begin(MuseumVoice.Line next, string who, Object by)
        {
            if (next == line && (state == State.Loading || state == State.Playing))
            {
                owner = by; owned = by != null;
                return ticket;
            }
            Retire();
            line = next; speaker = who; owner = by; owned = by != null;
            serial = serial == int.MaxValue ? 1 : serial + 1;
            ticket = serial;
            state = State.Loading;
            askedAt = UnityEngine.Time.unscaledTime; time = 0f;
            begunFrame = UnityEngine.Time.frameCount;
            requestPath = MuseumVoice.PathOf(next);
            request = Resources.LoadAsync<AudioClip>(requestPath);
            return ticket;
        }

        /// <summary>Ends the line in hand: a playing voice fades out on its source while the other source is free for the next line.</summary>
        public void Retire()
        {
            // A clip that has arrived but is still filling its memory is held by nothing else.
            var waiting = state == State.Loading ? clip : null;
            string waitingPath = requestPath;
            if (request != null) { dropped.Add(new Pending { request = request, path = requestPath }); request = null; waiting = null; }
            requestPath = null;
            if (state == State.Playing) holdUntil = UnityEngine.Time.unscaledTime + Hold;
            var current = sources[front];
            if (state == State.Playing && current.isPlaying)
            {
                int back = 1 - front;
                if (fading[back]) Silence(back);   // two lines skipped in a row: the older one is cut at once
                fading[front] = true;
                front = back;
            }
            else Silence(front);
            state = State.Idle;
            line = null; speaker = null; clip = null; owner = null; owned = false;
            ticket = 0;
            if (waiting) Free(waiting, waitingPath);
        }

        /// <summary>True while the line of this ticket is the one in hand (loading, playing or just ended).</summary>
        public bool Holds(int asked) => asked != 0 && asked == ticket && state != State.Idle;

        public bool Speaking => state == State.Playing && sources[front].isPlaying;
        public string Speaker => state == State.Idle ? null : speaker;
        public float Time => state == State.Playing ? time : state == State.Ended && line != null ? line.seconds : 0f;
        public float Length => state == State.Idle || line == null ? 0f : line.seconds;
        public int MouthIndex => Speaking ? MuseumVoice.MouthAt(line, time) : 0;

        public int MouthOf(string who)
        {
            if (state == State.Idle || who == null || !string.Equals(who, speaker, System.StringComparison.Ordinal)) return -1;
            return Speaking ? MuseumVoice.MouthAt(line, time) : 0;
        }

        public float Reveal(int asked)
        {
            if (asked == 0 || asked != ticket) return -1f;
            switch (state)
            {
                case State.Loading: return UnityEngine.Time.unscaledTime - askedAt < Wait ? 0f : -1f;
                case State.Playing: return MuseumVoice.Progress(line, time + Lead);
                case State.Ended: return 1f;
                default: return -1f;
            }
        }

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            float now = UnityEngine.Time.unscaledTime, dt = Mathf.Min(UnityEngine.Time.unscaledDeltaTime, .1f);

            for (int i = dropped.Count - 1; i >= 0; i--)
            {
                var gone = dropped[i];
                if (gone.request == null || !gone.request.isDone) continue;
                dropped.RemoveAt(i);
                Free(gone.request.asset as AudioClip, gone.path);
            }

            for (int i = 0; i < sources.Length; i++)
            {
                if (!fading[i]) continue;
                var source = sources[i];
                source.volume -= dt / FadeOut * MuseumVoice.Level;
                if (source.volume <= .001f || !source.isPlaying) Silence(i);
            }

            if (state == State.Idle) return;

            // The interface that asked for the line is gone with its scene, the sound was muted, or voices were switched off.
            if ((owned && !owner) || AudioListener.volume <= 0f || !MuseumVoice.Enabled)
            {
                if (owned && !owner) MuseumVoice.PanelDucks = null;
                Retire();
                return;
            }

            if (state == State.Loading) Arrive(now);

            if (state == State.Playing)
            {
                var source = sources[front];
                if (source.isPlaying)
                {
                    int rate = clip ? clip.frequency : 0;
                    time = rate > 0 ? source.timeSamples / (float)rate : source.time;
                }
                else if (now - startedAt > .1f)
                {
                    // Said to the end: the text is complete, the mouth rests, the clip is let go.
                    state = State.Ended;
                    time = line.seconds;
                    holdUntil = now + Hold;
                    clip = null;
                    Silence(front);
                }
            }
        }

        /// <summary>The clip of the line in hand has been asked for: start it once its sound is in memory.</summary>
        private void Arrive(float now)
        {
            if (request != null)
            {
                if (!request.isDone) return;
                clip = request.asset as AudioClip;
                request = null;
                if (!clip)
                {
                    MuseumVoice.ReportMissingClip(line);
                    Retire();
                    return;
                }
                if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            }
            if (!clip) { Retire(); return; }
            var loaded = clip.loadState;
            if (loaded == AudioDataLoadState.Loading) return;
            if (loaded == AudioDataLoadState.Failed) { MuseumVoice.ReportMissingClip(line); Retire(); return; }
            var source = sources[front];
            fading[front] = false;
            source.clip = clip;
            sourcePath[front] = requestPath ?? MuseumVoice.PathOf(line);
            source.volume = MuseumVoice.Level;
            source.Play();
            state = State.Playing;
            startedAt = now;
            time = 0f;
        }

        /// <summary>Music and room tone duck while a voice speaks, through the facade the panels use.</summary>
        private void LateUpdate()
        {
            bool panel = Panel();
            // A sheet that opens over a line ends it: the pause, the notebook or a board over a hall line. (A scene's
            // speech box is closed by the scene itself in that case.) A line asked for under an open sheet is let be.
            if (panel && !panelWas && (state == State.Loading || state == State.Playing) && begunFrame != UnityEngine.Time.frameCount) Retire();
            bool want = state == State.Playing || UnityEngine.Time.unscaledTime < holdUntil;
            if (want)
            {
                if (!ducking) { ducking = true; if (!panel) MuseumSound.Menu(true); }
                // A panel closed under the voice and lifted the duck with it.
                else if (panelWas && !panel) MuseumSound.Menu(true);
            }
            else if (ducking)
            {
                ducking = false;
                // A panel that is still open keeps its own duck.
                if (!panel) MuseumSound.Menu(false);
            }
            panelWas = panel;
        }

        private static bool Panel()
        {
            try { return MuseumVoice.PanelDucks != null && MuseumVoice.PanelDucks(); }
            catch (System.Exception) { return false; }
        }

        // ------------------------------------------------------------------ letting go

        /// <summary>Stops a source at once and lets go of its clip.</summary>
        private void Silence(int index)
        {
            var source = sources[index];
            fading[index] = false;
            var old = source.clip;
            string path = sourcePath[index];
            if (source.isPlaying) source.Stop();
            source.clip = null;
            sourcePath[index] = null;
            source.volume = MuseumVoice.Level;
            Free(old, path);
        }

        /// <summary>Unloads a clip nobody holds: not on a source, not the line in hand, not about to arrive again.</summary>
        private void Free(AudioClip old, string path)
        {
            if (!old || old == clip || sources[0].clip == old || sources[1].clip == old) return;
            if (path != null && request != null && path == requestPath) return;
            for (int i = 0; i < dropped.Count; i++) if (dropped[i].path == path && !dropped[i].request.isDone) return;
            Resources.UnloadAsset(old);
        }
    }
}
