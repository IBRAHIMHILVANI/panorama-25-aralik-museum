using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Gives an exhibit surface its own picture. The reviewed models show each wall
    /// photograph as one whole image shared by everything it covers; Tools/bake_exhibits.py
    /// cuts every surface's part out of the camera original, several times sharper, and
    /// lists where that cut sits. Here the surface receives a material of its own that shows
    /// the cut at exactly the place the shared photograph occupied, so nothing moves.
    /// A picture in Assets/Art/Exhibits/Enhanced takes the cut's place when it exists.
    /// </summary>
    internal static class ExhibitPictures
    {
        [Serializable] private sealed class Listing { public Surface[] surfaces; }
        [Serializable]
        private sealed class Surface
        {
            public int room;
            public string node, material, file, enhanced;
            public float[] scale, offset;
        }

        internal const string Folder = "Assets/Art/Exhibits";
        private const string Index = Folder + "/Exhibits.json";
        private const string Materials = "Assets/CampaignStage/Materials/Exhibits";
        private static Dictionary<string, Surface> listed;

        /// <summary>Surfaces that received their own picture since the last <see cref="Begin"/>.</summary>
        internal static int Placed { get; private set; }
        /// <summary>Surfaces the listing holds a picture for.</summary>
        internal static int Listed => listed?.Count ?? 0;

        /// <summary>Reads the listing afresh; call once before the halls are generated.</summary>
        internal static void Begin()
        {
            listed = new Dictionary<string, Surface>(StringComparer.Ordinal);
            Placed = 0;
            if (!File.Exists(Index)) return;
            var wanted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var surface in JsonUtility.FromJson<Listing>(File.ReadAllText(Index)).surfaces)
            {
                listed[Key(surface.room, surface.node, surface.material)] = surface;
                wanted.Add($"{surface.room:00}_{Path.GetFileNameWithoutExtension(surface.file)}");
            }
            Directory.CreateDirectory(Materials);
            // A surface whose cut was withdrawn goes back to the shared photograph: its material must not linger.
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { Materials }))
            {
                string old = AssetDatabase.GUIDToAssetPath(guid);
                if (!wanted.Contains(Path.GetFileNameWithoutExtension(old))) AssetDatabase.DeleteAsset(old);
            }
        }

        private static string Key(int room, string node, string material) => room + "|" + node + "|" + material;

        /// <summary>
        /// The material a surface should wear: its own picture when one was cut for it,
        /// otherwise the shared one it was given.
        /// </summary>
        internal static Material For(Material shared, int room, Transform surface)
        {
            if (!shared || listed == null || listed.Count == 0) return shared;
            // A model part with several materials arrives as children named after their parent.
            if (!listed.TryGetValue(Key(room, surface.name, shared.name), out var cut) &&
                !(surface.parent && listed.TryGetValue(Key(room, surface.parent.name, shared.name), out cut)))
                return shared;
            var picture = string.IsNullOrEmpty(cut.enhanced) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(cut.enhanced);
            if (!picture) picture = AssetDatabase.LoadAssetAtPath<Texture2D>(cut.file);
            if (!picture) return shared;

            string path = $"{Materials}/{room:00}_{Path.GetFileNameWithoutExtension(cut.file)}.mat";
            var own = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!own) { own = new Material(shared); AssetDatabase.CreateAsset(own, path); }
            own.shader = shared.shader;
            own.CopyPropertiesFromMaterial(shared);
            own.shaderKeywords = shared.shaderKeywords;
            own.renderQueue = shared.renderQueue;
            own.globalIlluminationFlags = shared.globalIlluminationFlags;
            // Rules elsewhere recognise exhibit photographs by this name.
            own.name = shared.name;
            var scale = new Vector2(cut.scale[0], cut.scale[1]);
            var offset = new Vector2(cut.offset[0], cut.offset[1]);
            own.SetTexture("_BaseMap", picture);
            own.SetTextureScale("_BaseMap", scale);
            own.SetTextureOffset("_BaseMap", offset);
            // The lit shader reads its glow with the base picture's placement.
            if (own.HasProperty("_EmissionMap") && own.IsKeywordEnabled("_EMISSION")) own.SetTexture("_EmissionMap", picture);
            EditorUtility.SetDirty(own);
            Placed++;
            return own;
        }
    }
}
