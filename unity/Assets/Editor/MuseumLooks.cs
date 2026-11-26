using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AntepMuseum.Editor
{
    /// <summary>The same visual assignments drive art review and Unity material setup.</summary>
    internal sealed class MuseumLooks
    {
        private const string Direction = "Assets/Art/MuseumVisualDirection.json";
        internal const string Surfaces = "Assets/Art/SurfaceLibrary/";

        [Serializable]
        private sealed class Catalog
        {
            public Surface[] surfaceProfiles;
            public Room[] rooms;
        }

        [Serializable]
        private sealed class Surface
        {
            public string id;
            public float roughness, metallic, detail, mip;
        }

        [Serializable]
        private sealed class Rule
        {
            public string profile;
            public string[] prefix;
            public string color;    // optional sRGB "#rrggbb": the colour these materials wear (a multiplier on a colour picture)
            public string yaw;      // optional: the picture's frame yaw for these materials, "auto" or degrees
            public bool dropPhoto;  // optional: a photo crop these materials carry cannot tile; they wear the finish instead
            public float alpha;     // with profile "glass": the pane's opacity (0..1); the material becomes the museum glass
        }

        /// <summary>
        /// One mesh that is two real materials: the tram body shell carries its own inner faces (wall and
        /// ceiling lining). The look rig gives the faces that look into the shell a second material, a copy
        /// of the renderer's own called <see cref="name"/>, which a rule then finishes like any other.
        /// With <see cref="above"/> or <see cref="below"/> the faces are chosen by height instead: those whose
        /// centre lies above (or below) that fraction of the mesh's own height (the folded door leaves standing
        /// over the tram's orange band, the end blocks under a bench's slats).
        /// </summary>
        [Serializable]
        internal sealed class Lining
        {
            public string renderer;     // renderer (game object) name prefix
            public string name;         // the lining material's name
            public float above;         // optional, 0..1 of the mesh height: faces whose centre is higher
            public float below;         // optional, 0..1 of the mesh height: faces whose centre is lower
            public bool ByHeight => above > 0 || below > 0;
        }

        /// <summary>
        /// Some source materials cover surfaces that are different materials in the real hall (the cinema's
        /// oak covers the white acoustic side walls too). The renderers named here get their own material,
        /// a copy of the source called <see cref="name"/>, which a rule then finishes like any other.
        /// </summary>
        [Serializable]
        internal sealed class Split
        {
            public string material;     // source material name
            public string[] renderers;  // renderer (game object) name prefixes
            public string name;         // the new material's name
        }

        [Serializable]
        private sealed class Room
        {
            public string id;
            public Rule[] surfaces;
            public Split[] splits;
            public Lining[] linings;
            public string[] twoSided;   // renderer name prefixes of single-sided panes seen from both sides
        }

        private readonly Rule[] rules;
        private readonly Dictionary<string, Surface> profiles;

        /// <summary>Renderer splits of this hall, applied by the look rig before it finishes the hall.</summary>
        public IReadOnlyList<Split> Splits { get; }

        /// <summary>Shells whose inner faces get their own material, applied after the splits.</summary>
        public IReadOnlyList<Lining> Linings { get; }

        /// <summary>
        /// Renderer name prefixes of panes modelled as one face that the visitor also sees from behind (the
        /// shelters' canopy glass faces up; the glass shader culls back faces, so from the platform it was not there).
        /// </summary>
        public IReadOnlyList<string> TwoSided { get; }

        private MuseumLooks(Rule[] rules, Dictionary<string, Surface> profiles, Split[] splits, Lining[] linings, string[] twoSided)
        {
            this.rules = rules;
            this.profiles = profiles;
            Splits = splits ?? Array.Empty<Split>();
            Linings = linings ?? Array.Empty<Lining>();
            TwoSided = twoSided ?? Array.Empty<string>();
        }

        public static MuseumLooks ForRoom(string id)
        {
            var direction = AssetDatabase.LoadAssetAtPath<TextAsset>(Direction);
            if (!direction)
                throw new InvalidOperationException("Museum art direction is missing.");
            var catalog = JsonUtility.FromJson<Catalog>(direction.text);
            var room = catalog.rooms.Single(p => p.id == id);
            return new MuseumLooks(room.surfaces, catalog.surfaceProfiles.ToDictionary(s => s.id, StringComparer.Ordinal), room.splits, room.linings, room.twoSided);
        }

        private Rule RuleFor(string sourceName) =>
            rules.FirstOrDefault(r => r.prefix.Any(p => sourceName.StartsWith(p, StringComparison.Ordinal)));

        /// <summary>The curated finish for a source material in this hall, or null.</summary>
        public string ProfileFor(string sourceName) => RuleFor(sourceName)?.profile;

        /// <summary>The colour a rule gives these materials, or null to keep the model's own.</summary>
        public Color? ColourFor(string sourceName)
        {
            string hex = RuleFor(sourceName)?.color;
            if (string.IsNullOrEmpty(hex)) return null;
            if (!ColorUtility.TryParseHtmlString(hex, out var colour))
                throw new InvalidOperationException($"Museum art direction: colour '{hex}' for {sourceName} is not #rrggbb.");
            return colour;
        }

        /// <summary>The frame yaw a rule gives these materials ("auto" or degrees), or null.</summary>
        public string YawFor(string sourceName) => RuleFor(sourceName)?.yaw;

        /// <summary>True when the rule says this textured material's photo crop gives way to the finish.</summary>
        public bool DropsPhoto(string sourceName) => RuleFor(sourceName)?.dropPhoto == true;

        /// <summary>
        /// The pane a "glass" rule makes of these materials: its colour (sRGB) and opacity, or null when
        /// no glass rule names them. A material the model left opaque (a glazing partition) becomes glass.
        /// </summary>
        public (Color colour, float alpha)? GlassFor(string sourceName)
        {
            var rule = RuleFor(sourceName);
            if (rule == null || rule.profile != "glass") return null;
            var colour = ColourFor(sourceName) ?? throw new InvalidOperationException($"Museum art direction: glass rule for {sourceName} needs a colour.");
            if (rule.alpha <= 0 || rule.alpha > 1)
                throw new InvalidOperationException($"Museum art direction: glass rule for {sourceName} needs an alpha in (0, 1].");
            return (colour, rule.alpha);
        }

        public void Apply(Material material, string sourceName, bool hasPhoto, bool isOpaque)
        {
            if (!isOpaque)
                return;
            var rule = RuleFor(sourceName);
            // A rule may name a projected finish (SurfaceLibrary/SurfaceFinishes.json) that has no Lit profile here.
            if (rule == null || !profiles.TryGetValue(rule.profile, out var profile))
                return;
            material.SetFloat("_Smoothness", 1 - profile.roughness);
            material.SetFloat("_Metallic", profile.metallic);
            // Exhibit photographs retain their own pixels.
            if (hasPhoto)
                return;
            var map = AssetDatabase.LoadAssetAtPath<Texture2D>(Surfaces + profile.id + "-detail.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(Surfaces + profile.id + "-normal.png");
            if (!map || !normal)
                throw new InvalidOperationException("Missing shared museum finish: " + profile.id);
            material.EnableKeyword("_DETAIL_SCALED");
            material.SetTexture("_DetailAlbedoMap", map);
            material.SetTexture("_DetailNormalMap", normal);
            material.SetTextureScale("_DetailAlbedoMap", new Vector2(profile.mip * 3f, profile.mip * 3f));
            material.SetFloat("_DetailAlbedoMapScale", profile.detail);
            material.SetFloat("_DetailNormalMapScale", profile.detail * .6f);
        }
    }
}
