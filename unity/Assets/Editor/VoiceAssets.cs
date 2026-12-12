using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Import rules for the spoken lines under Assets/Resources/Voice.
    ///
    /// Many short clips of speech, one heard at a time, on phones:
    /// - mono, the generator's 24 kHz kept (speech needs nothing above 12 kHz);
    /// - Vorbis at quality 0.5: clean speech at roughly 40 to 50 kbit/s, about 5 KB a second of voice;
    /// - Compressed In Memory: a line's few dozen kilobytes are read at once (no stall when a line
    /// begins) and decoded while it plays, which costs one voice's worth of CPU; Decompress On Load
    /// would decode the whole line on the main thread as it starts, and Streaming would open a
    /// stream per line;
    /// - audio data loaded with the clip, in the foreground, so MuseumVoice's asynchronous load hands
    /// over a clip that can play at once.
    /// The same settings on every platform: no platform overrides.
    /// </summary>
    internal sealed class VoiceImport : AssetPostprocessor
    {
        public const string Folder = "Assets/Resources/Voice";
        public const float Quality = .5f;

        /// <summary>Raise when the rules change: Unity then imports the clips again with the new ones.</summary>
        public override uint GetVersion() => 1;

        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder + "/", StringComparison.Ordinal)) return;
            if (assetImporter is AudioImporter importer) Apply(importer);
        }

        /// <summary>Gives an importer the voice settings.</summary>
        internal static void Apply(AudioImporter importer)
        {
            importer.forceToMono = true;
            importer.loadInBackground = false;
            importer.ambisonic = false;
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.CompressedInMemory;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = Quality;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            foreach (var platform in new[] { "Android", "iOS", "Standalone" })
                if (importer.ContainsSampleSettingsOverride(platform)) importer.ClearSampleSettingOverride(platform);
        }

        /// <summary>True when an importer already has the voice settings.</summary>
        internal static bool Fits(AudioImporter importer)
        {
            var settings = importer.defaultSampleSettings;
            return importer.forceToMono && !importer.loadInBackground
                && settings.loadType == AudioClipLoadType.CompressedInMemory
                && settings.compressionFormat == AudioCompressionFormat.Vorbis
                && Mathf.Abs(settings.quality - Quality) < .01f
                && settings.preloadAudioData;
        }
    }

    /// <summary>
    /// The check of the voice files, for the campaign check (CheckVoice below)
    /// and the menu. Every manifest entry must have its clip and every clip its entry; each entry must
    /// follow the contract (id, slug, seconds, mouth letters). No voice folder at all is not a fault:
    /// the game is silent and complete without it.
    /// </summary>
    public static class VoiceAssets
    {
        public const string Folder = VoiceImport.Folder;
        public const string ManifestFile = Folder + "/Voices.json";
        public const int Version = 1, Rate = 20, Frequency = 24000;
        private const float SecondsSlack = .06f;     // clip length against the manifest's seconds
        private const int MouthSlack = 2;            // mouth letters against seconds × rate

        /// <summary>
        /// Every fault of the voice files, empty when there is none. <paramref name="summary"/> is one line for
        /// the log. <paramref name="warnings"/>, when given, receives what is not a fault: manifest entries
        /// that match no line of StoryScript (a text changed after it was voiced; that line is silent).
        /// </summary>
        public static List<string> Problems(out string summary, List<string> warnings = null)
        {
            var problems = new List<string>();
            if (!Directory.Exists(Folder))
            {
                summary = "Voice: no voiced lines in this build (" + Folder + " does not exist).";
                return problems;
            }

            // Every file in the folder except Unity's own and the Finder's.
            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(Folder, "*", SearchOption.AllDirectories))
            {
                string path = file.Replace('\\', '/');
                string name = Path.GetFileName(path);
                if (path.EndsWith(".meta", StringComparison.Ordinal) || name == ".DS_Store") continue;
                files.Add(path);
            }

            if (!File.Exists(ManifestFile))
            {
                if (files.Count > 0) problems.Add(files.Count + " file(s) under " + Folder + " but no Voices.json");
                summary = "Voice: no manifest, no voiced lines.";
                return problems;
            }
            files.Remove(ManifestFile);

            MuseumVoice.Manifest manifest = null;
            try { manifest = JsonUtility.FromJson<MuseumVoice.Manifest>(File.ReadAllText(ManifestFile)); }
            catch (Exception problem) { problems.Add("Voices.json cannot be read: " + problem.Message); }
            if (manifest == null)
            {
                if (problems.Count == 0) problems.Add("Voices.json is empty");
                summary = "Voice: the manifest is broken.";
                return problems;
            }
            if (manifest.version != Version) problems.Add("Voices.json version is " + manifest.version + ", the contract's is " + Version);
            if (manifest.rate != Rate) problems.Add("Voices.json rate is " + manifest.rate + ", the contract's is " + Rate);
            var lines = manifest.lines ?? Array.Empty<MuseumVoice.Line>();
            if (manifest.lines == null) problems.Add("Voices.json has no \"lines\" array");

            var ids = new Dictionary<uint, MuseumVoice.Line>();
            var expected = new HashSet<string>(StringComparer.Ordinal);
            var speakers = new HashSet<string>(StringComparer.Ordinal);
            float total = 0f;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line == null) { problems.Add("entry " + i + " is empty"); continue; }
                string at = "entry " + i + " (" + line.id + ")";
                bool named = VoiceKey.TryParse(line.id, out uint key);
                if (!named) problems.Add(at + ": the id is not eight lower-case hex digits");
                else if (ids.ContainsKey(key)) problems.Add(at + ": the id is in the manifest twice");
                else ids.Add(key, line);

                string slug = VoiceKey.Slug(line.speaker);
                if (slug == null) problems.Add(at + ": \"" + line.speaker + "\" is not one of the eleven speakers");
                else if (slug != line.slug) problems.Add(at + ": slug \"" + line.slug + "\" for " + line.speaker + ", the contract's is \"" + slug + "\"");
                else speakers.Add(slug);

                if (!(line.seconds > 0f && line.seconds < 120f)) problems.Add(at + ": seconds " + line.seconds + " is not a line's length");
                else total += line.seconds;

                string mouth = line.mouth ?? "";
                if (mouth.Length == 0) problems.Add(at + ": no mouth letters");
                else
                {
                    for (int c = 0; c < mouth.Length; c++)
                        if (MuseumVoice.Shapes.IndexOf(mouth[c]) < 0) { problems.Add(at + ": mouth letter '" + mouth[c] + "' is not one of " + MuseumVoice.Shapes); break; }
                    float frames = line.seconds * Rate;
                    if (Mathf.Abs(mouth.Length - frames) > MouthSlack)
                        problems.Add(at + ": " + mouth.Length + " mouth letters for " + line.seconds.ToString("0.###") + " s (about " + Mathf.CeilToInt(frames) + " expected)");
                }

                if (!named || string.IsNullOrEmpty(line.slug)) continue;
                string clip = Folder + "/" + line.slug + "/" + line.id + ".ogg";
                expected.Add(clip);
                if (!files.Contains(clip)) { problems.Add(at + ": its clip " + clip + " is missing"); continue; }
                CheckClip(clip, line, at, problems);
            }

            foreach (var file in files)
                if (!expected.Contains(file))
                    problems.Add(file + " has no entry in Voices.json" + (file.EndsWith(".ogg", StringComparison.Ordinal) ? "" : " (and only .ogg clips belong here)"));

            if (warnings != null && ids.Count > 0)
            {
                var script = ScriptIds();
                int stale = 0;
                foreach (var pair in ids)
                    if (!script.Contains(pair.Key))
                    {
                        if (stale++ < 12) warnings.Add("Voice: " + pair.Value.slug + "/" + pair.Value.id + " matches no line of StoryScript; it will never be heard (was the text changed after voicing?).");
                    }
                if (stale > 12) warnings.Add("Voice: " + (stale - 12) + " more entries match no line of StoryScript.");
                if (stale == ids.Count) warnings.Add("Voice: NO entry matches StoryScript: check the speaker names and the id rule against VoiceKey.");
            }

            summary = "Voice: " + ids.Count + " voiced lines, " + total.ToString("0") + " s, " + speakers.Count + " of 11 speakers"
                + (problems.Count == 0 ? "; every entry has its clip and every clip its entry." : "; " + problems.Count + " fault(s).");
            return problems;
        }

        private static void CheckClip(string path, MuseumVoice.Line line, string at, List<string> problems)
        {
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (!importer) { problems.Add(at + ": " + path + " is not imported as audio"); return; }
            if (!VoiceImport.Fits(importer)) problems.Add(at + ": import settings differ from the voice rules (reimport " + Folder + ")");
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (!clip) { problems.Add(at + ": " + path + " does not load as a clip"); return; }
            if (clip.channels != 1) problems.Add(at + ": " + clip.channels + " channels, a line is mono");
            if (clip.frequency != Frequency) problems.Add(at + ": " + clip.frequency + " Hz, the contract's is " + Frequency);
            if (Mathf.Abs(clip.length - line.seconds) > SecondsSlack)
                problems.Add(at + ": the clip is " + clip.length.ToString("0.###") + " s, the manifest says " + line.seconds.ToString("0.###"));
        }

        /// <summary>The ids of every string in StoryScript as said by each of the eleven: what the game can ask for.</summary>
        private static HashSet<uint> ScriptIds()
        {
            var strings = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var field in typeof(StoryScript).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    Collect(field.GetValue(null), strings, 0);
            }
            catch (Exception problem) { Debug.LogWarning("Voice: StoryScript could not be read for the check (" + problem.Message + ")."); }
            var ids = new HashSet<uint>();
            foreach (var text in strings)
                foreach (var speaker in VoiceKey.Speakers)
                    ids.Add(VoiceKey.Hash(speaker, text));
            return ids;
        }

        private static void Collect(object value, HashSet<string> into, int depth)
        {
            if (value == null || depth > 6) return;
            if (value is string text) { into.Add(text); return; }
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is UnityEngine.Object || value is Delegate) return;
            if (value is IEnumerable items) { foreach (var item in items) Collect(item, into, depth + 1); return; }
            bool tuple = type.IsGenericType && type.FullName != null && type.FullName.StartsWith("System.ValueTuple", StringComparison.Ordinal);
            if (!tuple && type.Namespace != "AntepMuseum") return;
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                Collect(field.GetValue(value), into, depth + 1);
        }

        [MenuItem("Gaziantep/Voice/Check voice files")]
        private static void CheckMenu()
        {
            var warnings = new List<string>();
            var problems = Problems(out string summary, warnings);
            foreach (var problem in problems) Debug.LogError("Voice: " + problem);
            foreach (var warning in warnings) Debug.LogWarning(warning);
            Debug.Log(summary);
        }

        [MenuItem("Gaziantep/Voice/Reimport voice files")]
        private static void ReimportMenu()
        {
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.ImportAsset(Folder, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        }
    }

    internal static partial class CampaignScenes
    {
        /// <summary>
        /// Called from Verify (scene verification entry point): every manifest entry has its clip,
        /// every clip its entry, each entry follows the contract. Passes when the build has no voice at all.
        /// </summary>
        private static void CheckVoice()
        {
            var warnings = new List<string>();
            var problems = VoiceAssets.Problems(out string summary, warnings);
            foreach (var warning in warnings) Debug.LogWarning(warning);
            if (problems.Count > 0)
            {
                int shown = Math.Min(problems.Count, 8);
                Need(false, "voice files: " + string.Join(" | ", problems.GetRange(0, shown)) + (problems.Count > shown ? " | and " + (problems.Count - shown) + " more" : ""));
            }
            Debug.Log(summary);
        }
    }
}
