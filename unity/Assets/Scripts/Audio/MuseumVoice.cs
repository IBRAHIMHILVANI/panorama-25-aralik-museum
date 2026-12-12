using System;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The game's single entry point for spoken lines, beside MuseumSound.
    ///
    /// A line is known by (speaker, text): the speaker's display name as StoryScript holds it and the
    /// exact text handed to the speech box. Its id (VoiceKey) finds an entry in the manifest
    /// Resources/Voice/Voices.json; the clip is Resources/Voice/&lt;slug&gt;/&lt;id&gt;. A line without an entry,
    /// without its clip, with the sound muted or with "Seslendirme" off is simply not spoken: every call
    /// here is safe in every state and never throws, so the speech box and its typewriter work as before.
    ///
    /// While a voice speaks, music and room tone duck through MuseumSound.Menu (the facade's own duck),
    /// and stay down for a moment after it, so a conversation does not pump between lines. The clip
    /// plays on its own 2D source, which follows AudioListener.volume (the "Ses" switch), and is let go
    /// as soon as it has ended or been cut. A sheet (the pause, the notebook, a board) that opens over a
    /// line ends it.
    /// </summary>
    public static class MuseumVoice
    {
        /// <summary>The manifest, as a TextAsset under Resources.</summary>
        public const string ManifestPath = "Voice/Voices";
        /// <summary>PlayerPrefs key of the "Seslendirme" setting: 1 on (the default), 0 off.</summary>
        public const string SettingKey = "antep-voice";
        /// <summary>Play level of every line. Clips are expected at about -18 LUFS (NOTES.txt).</summary>
        public const float Level = 1f;
        /// <summary>The mouth letters in index order: X rest, then A to G .</summary>
        public const string Shapes = "XABCDEFG";

        [Serializable]
        public sealed class Manifest
        {
            public int version;
            public int rate;
            public Line[] lines;
        }

        [Serializable]
        public sealed class Line
        {
            public string id, speaker, slug, mouth;
            public float seconds;
            [NonSerialized] internal string path;     // Resources path of the clip, made once
            [NonSerialized] internal int[] spoken;     // mouth frames that are not rest, counted up to each frame
        }

        private static Dictionary<uint, Line> lines;
        private static HashSet<uint> reported;
        private static int rate = 20;
        private static bool settingRead, enabled = true;

        /// <summary>Set by the speech box: true while a panel holds the duck itself, so the voice never takes it away from the panel.</summary>
        internal static Func<bool> PanelDucks;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            lines = null; reported = null; rate = 20;
            settingRead = false; enabled = true;
            PanelDucks = null;
        }

        // ------------------------------------------------------------------ setting

        /// <summary>The "Seslendirme" setting.</summary>
        public static bool Enabled
        {
            get
            {
                if (!settingRead)
                {
                    settingRead = true;
                    try { enabled = PlayerPrefs.GetInt(SettingKey, 1) != 0; } catch (Exception) { enabled = true; }
                }
                return enabled;
            }
        }

        /// <summary>Turns "Seslendirme" on or off and remembers it. Off silences the line being spoken.</summary>
        public static void Toggle()
        {
            enabled = !Enabled;
            try { PlayerPrefs.SetInt(SettingKey, enabled ? 1 : 0); PlayerPrefs.Save(); } catch (Exception) { }
            if (!enabled) Stop();
        }

        /// <summary>True when this build carries voiced lines at all (the settings show the switch only then).</summary>
        public static bool Available => Table.Count > 0;

        // ------------------------------------------------------------------ lines

        /// <summary>True when the line has a voice in this build.</summary>
        public static bool Has(string speaker, string text) => Find(speaker, text) != null;

        /// <summary>Length of the line's voice in seconds, or 0 when it has none.</summary>
        public static float Seconds(string speaker, string text) => Find(speaker, text)?.seconds ?? 0f;

        /// <summary>
        /// Speaks a line, cutting whatever line was speaking (a short fade). Returns a ticket for
        /// <see cref="Reveal"/>, or 0 when the line will not be heard: no entry, muted, switched off,
        /// or no text. The same line asked again while it is still being said keeps playing.
        /// <paramref name="owner"/>: the voice stops by itself once this object is destroyed.
        /// </summary>
        public static int Say(string speaker, string text, UnityEngine.Object owner = null)
        {
            try
            {
                var line = Ready ? Find(speaker, text) : null;
                if (line == null)
                {
                    Stop();
                    if (Ready) Report(speaker, text);
                    return 0;
                }
                var player = VoicePlayer.Instance;
                return player ? player.Begin(line, speaker, owner) : 0;
            }
            catch (Exception problem)
            {
                Debug.LogException(problem);
                return 0;
            }
        }

        /// <summary>Cuts the line being spoken (a short fade) and lets go of its clip. Safe at any time.</summary>
        public static void Stop()
        {
            try { var player = VoicePlayer.Existing; if (player) player.Retire(); }
            catch (Exception problem) { Debug.LogException(problem); }
        }

        /// <summary>
        /// Cuts the line of <paramref name="ticket"/> (from <see cref="Say"/>) only if it is still the line in hand;
        /// a line asked for since then is let be. Safe at any time, and with 0.
        /// </summary>
        public static void Stop(int ticket)
        {
            if (ticket == 0) return;
            try { var player = VoicePlayer.Existing; if (player && player.Holds(ticket)) player.Retire(); }
            catch (Exception problem) { Debug.LogException(problem); }
        }

        // ------------------------------------------------------------------ what is speaking now

        /// <summary>True while a voice is heard.</summary>
        public static bool Speaking { get { var p = VoicePlayer.Existing; return p && p.Speaking; } }

        /// <summary>Display name of the line in hand (loading, playing or just ended), or null.</summary>
        public static string Speaker { get { var p = VoicePlayer.Existing; return p ? p.Speaker : null; } }

        /// <summary>Seconds into the line in hand.</summary>
        public static float Time { get { var p = VoicePlayer.Existing; return p ? p.Time : 0f; } }

        /// <summary>Length of the line in hand from the manifest, known as soon as it is asked for; 0 with none.</summary>
        public static float Length { get { var p = VoicePlayer.Existing; return p ? p.Length : 0f; } }

        /// <summary>Mouth letter of the voice at this moment: 'X' (rest) or 'A' to 'G'. 'X' when nothing is heard.</summary>
        public static char Mouth => Shapes[MouthIndex];

        /// <summary>Mouth shape of the voice at this moment: 0 rest (X), 1 to 7 for A to G.</summary>
        public static int MouthIndex { get { var p = VoicePlayer.Existing; return p ? p.MouthIndex : 0; } }

        /// <summary>
        /// For a talking portrait: the mouth shape of <paramref name="speaker"/> now (0 rest, 1 to 7 for A to G)
        /// while a line of theirs is in hand, or -1 when no voice of theirs is: draw the mouth from the text then.
        /// </summary>
        public static int MouthOf(string speaker) { var p = VoicePlayer.Existing; return p ? p.MouthOf(speaker) : -1; }

        /// <summary>
        /// For the typewriter: the share of the line (0 to 1) that should be on screen for ticket
        /// <paramref name="ticket"/>, or -1 when that ticket's voice does not lead the text (none, cut, or
        /// not started after a third of a second).
        /// </summary>
        public static float Reveal(int ticket) { var p = VoicePlayer.Existing; return p ? p.Reveal(ticket) : -1f; }

        /// <summary>Mouth frames per second of the manifest (the contract says 20).</summary>
        public static int Rate { get { _ = Table; return rate; } }

        // ------------------------------------------------------------------ inside

        private static bool Ready => Application.isPlaying && Enabled && AudioListener.volume > 0f;

        private static Line Find(string speaker, string text)
        {
            if (string.IsNullOrEmpty(speaker) || string.IsNullOrEmpty(text)) return null;
            var table = Table;
            return table.Count > 0 && table.TryGetValue(VoiceKey.Hash(speaker, text), out var line) ? line : null;
        }

        /// <summary>The manifest, read the first time a line is asked for. A missing or broken one is an empty table.</summary>
        private static Dictionary<uint, Line> Table
        {
            get
            {
                if (lines != null) return lines;
                lines = new Dictionary<uint, Line>();
                TextAsset asset = null;
                try
                {
                    asset = Resources.Load<TextAsset>(ManifestPath);
                    if (!asset) return lines;
                    var manifest = JsonUtility.FromJson<Manifest>(asset.text);
                    if (manifest == null || manifest.lines == null) return lines;
                    rate = manifest.rate > 0 ? manifest.rate : 20;
                    foreach (var line in manifest.lines)
                    {
                        if (line == null || string.IsNullOrEmpty(line.slug) || line.seconds <= 0f || !VoiceKey.TryParse(line.id, out uint key)) continue;
                        if (lines.ContainsKey(key)) { Debug.LogWarning("Voice: id " + line.id + " is in the manifest twice; the first entry is used."); continue; }
                        lines.Add(key, line);
                    }
                }
                catch (Exception problem)
                {
                    Debug.LogWarning("Voice: the manifest could not be read, no line is voiced (" + problem.Message + ").");
                    lines.Clear();
                }
                finally
                {
                    if (asset) Resources.UnloadAsset(asset);
                }
                return lines;
            }
        }

        /// <summary>Development builds: one console line for each line of the cast that has no voice, so a text changed after the voicing is found in play.</summary>
        private static void Report(string speaker, string text)
        {
            if (!Debug.isDebugBuild || string.IsNullOrEmpty(text) || lines == null || lines.Count == 0) return;
            string slug = VoiceKey.Slug(speaker);
            if (slug == null) return;
            uint key = VoiceKey.Hash(speaker, text);
            if (!(reported ??= new HashSet<uint>()).Add(key)) return;
            Debug.Log("Voice: no clip for " + slug + "/" + key.ToString("x8") + " \"" + text + "\"");
        }

        /// <summary>Development builds: a manifest entry whose clip is not in the build.</summary>
        internal static void ReportMissingClip(Line line)
        {
            if (!Debug.isDebugBuild || line == null || !VoiceKey.TryParse(line.id, out uint key)) return;
            if (!(reported ??= new HashSet<uint>()).Add(key)) return;
            Debug.LogWarning("Voice: the manifest names Resources/" + line.path + " but there is no such clip.");
        }

        internal static string PathOf(Line line) => line.path ??= "Voice/" + line.slug + "/" + line.id;

        /// <summary>The mouth letter of a line at <paramref name="seconds"/>: mouth[min(length - 1, floor(t * rate))].</summary>
        internal static int MouthAt(Line line, float seconds)
        {
            string mouth = line?.mouth;
            if (string.IsNullOrEmpty(mouth)) return 0;
            int frame = Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(0f, seconds) * Rate), 0, mouth.Length - 1);
            int shape = Shapes.IndexOf(mouth[frame]);
            return shape < 0 ? 0 : shape;
        }

        /// <summary>
        /// How much of the line has been said at <paramref name="seconds"/>, 0 to 1. Counted in mouth frames
        /// that are not rest, so the text waits through the pauses and moves while the voice speaks. A line
        /// without a usable mouth track is taken as said evenly, finishing a quarter second before its end.
        /// </summary>
        internal static float Progress(Line line, float seconds)
        {
            if (line == null || line.seconds <= 0f) return 1f;
            string mouth = line.mouth ?? "";
            var spoken = line.spoken ??= Count(mouth);
            int frames = spoken.Length, total = frames > 0 ? spoken[frames - 1] : 0;
            if (total < 3) return Mathf.Clamp01(seconds / Mathf.Max(.1f, line.seconds - .25f));
            float at = Mathf.Max(0f, seconds) * Rate;
            int frame = Mathf.FloorToInt(at);
            if (frame >= frames) return 1f;
            float said = (frame > 0 ? spoken[frame - 1] : 0) + (mouth[frame] != 'X' ? at - frame : 0f);
            return Mathf.Clamp01(said / total);
        }

        private static int[] Count(string mouth)
        {
            var spoken = new int[mouth.Length];
            int sum = 0;
            for (int i = 0; i < mouth.Length; i++) spoken[i] = sum += mouth[i] != 'X' ? 1 : 0;
            return spoken;
        }
    }
}
