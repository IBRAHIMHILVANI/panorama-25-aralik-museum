using System;
using UnityEditor;
using UnityEngine;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Import rules for the recorded score under Assets/Resources/Music (made by Tools/Music/make_loop.py).
    /// One piece of about a hundred seconds that plays for the whole visit, on phones:
    ///   - stereo and its own 44.1 kHz kept;
    ///   - Vorbis at quality 0.6, Compressed In Memory: about a megabyte and a half held, decoded as it plays;
    ///     Decompress On Load would hold 17 MB of samples, and Streaming would keep a file open for the visit;
    ///   - loaded with the clip, in the foreground, so the first Play is the music and not a wait.
    /// The source is WAV, so the end of the loop meets its beginning without the gap an MP3 source would add.
    /// </summary>
    internal sealed class MusicImport : AssetPostprocessor
    {
        private const string Folder = "Assets/Resources/Music/";

        public override uint GetVersion() => 1;

        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder, StringComparison.Ordinal)) return;
            if (!(assetImporter is AudioImporter importer)) return;
            importer.forceToMono = false;
            importer.loadInBackground = false;
            importer.ambisonic = false;
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.CompressedInMemory;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = .6f;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            foreach (var platform in new[] { "Android", "iOS", "Standalone" })
                if (importer.ContainsSampleSettingsOverride(platform)) importer.ClearSampleSettingOverride(platform);
        }
    }
}
