using UnityEditor;
using UnityEngine;

namespace AntepMuseum.Editor
{
    internal sealed class ArchiveAssetImport : AssetPostprocessor
    {
        internal const string Folder = "Assets/Models/Archive";
        internal const string Model = Folder + "/Gaziantep_03_Archives_Uniforms_Weapons.fbx";

        private void OnPreprocessModel()
        {
            if (assetPath != Model)
                return;
            var model = (ModelImporter)assetImporter;
            model.importAnimation = false;
            model.importCameras = false;
            model.importLights = false;
            model.importBlendShapes = false;
            // The build assigns the baked-down textures using the verified FBX
            // object-to-material mapping. Unity need not import embedded 4K maps.
            model.materialImportMode = ModelImporterMaterialImportMode.None;
            model.isReadable = false;
        }

        private void OnPreprocessTexture()
        {
            if (assetPath.StartsWith(MuseumLooks.Surfaces, System.StringComparison.Ordinal))
            {
                var detail = (TextureImporter)assetImporter;
                if (assetPath.EndsWith("/alleben-paving.png", System.StringComparison.Ordinal))
                {
                    detail.maxTextureSize=1024;
                    detail.wrapMode=TextureWrapMode.Repeat;
                    detail.mipmapEnabled=true;
                    detail.anisoLevel=8;
                    detail.filterMode=FilterMode.Trilinear;
                    Handheld(detail,1024,TextureImporterFormat.ASTC_6x6);
                    return;
                }
                bool canopy = assetPath.EndsWith("-canopy.png", System.StringComparison.Ordinal);
                if (canopy || assetPath.EndsWith("/antep-platform.png", System.StringComparison.Ordinal))
                {
                    detail.maxTextureSize = 512;
                    detail.mipmapEnabled = true;
                    detail.alphaSource = canopy ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                    detail.alphaIsTransparency = detail.mipMapsPreserveCoverage = canopy;
                    detail.alphaTestReferenceValue = .4f;
                    detail.wrapMode = TextureWrapMode.Clamp;
                    detail.filterMode = FilterMode.Trilinear;
                    detail.anisoLevel = 4;
                    detail.textureCompression = TextureImporterCompression.CompressedHQ;
                    Handheld(detail, 512, TextureImporterFormat.ASTC_6x6);
                    return;
                }
                if (assetPath.EndsWith("-pack.png", System.StringComparison.Ordinal))
                {
                    // Data texture for the triplanar surface shader: never colour-managed.
                    // A pack made from a colour picture carries finer relief: 1024 on desktop, 512 on phones.
                    string picture = assetPath.Substring(0, assetPath.Length - "-pack.png".Length) + "-albedo.png";
                    // The pack is imported again when its picture arrives or goes (the rule below depends on it).
                    context.DependsOnSourceAsset(picture);
                    bool pictured = System.IO.File.Exists(picture);
                    detail.maxTextureSize = pictured ? 1024 : 512;
                    detail.sRGBTexture = false;
                    detail.alphaSource = TextureImporterAlphaSource.FromInput;
                    detail.alphaIsTransparency = false;
                    detail.mipmapEnabled = true;
                    detail.anisoLevel = 8;
                    detail.filterMode = FilterMode.Trilinear;
                    detail.wrapMode = TextureWrapMode.Repeat;
                    detail.textureCompression = TextureImporterCompression.CompressedHQ;
                    if (pictured) Handheld(detail, 512, TextureImporterFormat.ASTC_4x4);
                    else Unhandheld(detail);    // a picture taken out again: the pack goes back to the default caps
                    return;
                }
                if (assetPath.EndsWith("-albedo.png", System.StringComparison.Ordinal))
                {
                    // Colour picture of a finish tile, projected like its pack: sRGB, wraps, sharp at a slant.
                    // 2048 on desktop; 1024 ASTC 6x6 on phones (about 0.6 MB with mipmaps).
                    detail.textureType = TextureImporterType.Default;
                    detail.sRGBTexture = true;
                    detail.alphaSource = TextureImporterAlphaSource.None;
                    detail.maxTextureSize = 2048;
                    detail.mipmapEnabled = true;
                    detail.anisoLevel = 8;
                    detail.filterMode = FilterMode.Trilinear;
                    detail.wrapMode = TextureWrapMode.Repeat;
                    detail.textureCompression = TextureImporterCompression.CompressedHQ;
                    Handheld(detail, 1024, TextureImporterFormat.ASTC_6x6);
                    return;
                }
                detail.maxTextureSize = 256;
                detail.wrapMode = TextureWrapMode.Repeat;
                if (assetPath.EndsWith("-normal.png", System.StringComparison.Ordinal))
                    detail.textureType = TextureImporterType.NormalMap;
                return;
            }
            if (assetPath.StartsWith(ExhibitPictures.Folder + "/", System.StringComparison.Ordinal))
            {
                // One picture per exhibit surface, cut from the camera original. Its own
                // pixels are the point: never rounded to a power of two, and sharp at a slant.
                var cut = (TextureImporter)assetImporter;
                bool mural = assetPath.Contains("/07/");
                cut.npotScale = TextureImporterNPOTScale.None;
                cut.maxTextureSize = 4096;
                cut.mipmapEnabled = true;
                cut.streamingMipmaps = true;
                cut.anisoLevel = 8;
                cut.filterMode = FilterMode.Trilinear;
                cut.wrapMode = TextureWrapMode.Clamp;
                // Pages and small pictures keep the finer compression; a wall-sized one is seen from further away.
                cut.GetSourceTextureWidthAndHeight(out int wide, out int high);
                cut.textureCompression = mural || (long)wide * high > 6_000_000 ? TextureImporterCompression.Compressed : TextureImporterCompression.CompressedHQ;
                var small = cut.GetPlatformTextureSettings("Android");
                small.overridden = true; small.maxTextureSize = 1024; small.format = TextureImporterFormat.ASTC_6x6;
                cut.SetPlatformTextureSettings(small);
                var handheld = cut.GetPlatformTextureSettings("iPhone");
                handheld.overridden = true; handheld.maxTextureSize = 2048; handheld.format = TextureImporterFormat.ASTC_6x6;
                cut.SetPlatformTextureSettings(handheld);
                return;
            }
            if (assetPath.StartsWith("Assets/Models/Campaign/Textures/", System.StringComparison.Ordinal))
            {
                // Exhibit images are read up close: full size on desktop and iOS, half on
                // Android where memory is tighter, and filtered so they stay sharp at a slant.
                var exhibit = (TextureImporter)assetImporter;
                bool mural = assetPath.Contains("/07/") || assetPath.Contains("Floor_Map");
                exhibit.maxTextureSize = 2048;
                exhibit.mipmapEnabled = true;
                exhibit.anisoLevel = mural ? 8 : 4;
                exhibit.textureCompression = TextureImporterCompression.Compressed;
                var android = exhibit.GetPlatformTextureSettings("Android");
                android.overridden = true; android.maxTextureSize = 1024; android.format = TextureImporterFormat.ASTC_6x6;
                exhibit.SetPlatformTextureSettings(android);
                var phone = exhibit.GetPlatformTextureSettings("iPhone");
                phone.overridden = true; phone.maxTextureSize = 2048; phone.format = TextureImporterFormat.ASTC_6x6;
                exhibit.SetPlatformTextureSettings(phone);
                return;
            }
            if (!assetPath.StartsWith(Folder + "/Textures/", System.StringComparison.Ordinal))
                return;
            var texture = (TextureImporter)assetImporter;
            texture.maxTextureSize = 1024;
            if (assetPath.EndsWith("/part03-original-documents-atlas.jpg", System.StringComparison.Ordinal))
            {
                texture.textureType = TextureImporterType.Sprite;
                texture.spriteImportMode = SpriteImportMode.Single;
            }
            texture.textureCompression = TextureImporterCompression.Compressed;
        }

        /// <summary>Clears the Android and iOS overrides <see cref="Handheld"/> set, if any.</summary>
        private static void Unhandheld(TextureImporter importer)
        {
            foreach (var target in new[] { "Android", "iPhone" })
            {
                var settings = importer.GetPlatformTextureSettings(target);
                if (!settings.overridden) continue;
                settings.overridden = false;
                importer.SetPlatformTextureSettings(settings);
            }
        }

        /// <summary>Caps a texture on Android and iOS.</summary>
        private static void Handheld(TextureImporter importer, int size, TextureImporterFormat format)
        {
            foreach (var target in new[] { "Android", "iPhone" })
            {
                var settings = importer.GetPlatformTextureSettings(target);
                settings.overridden = true; settings.maxTextureSize = size; settings.format = format;
                importer.SetPlatformTextureSettings(settings);
            }
        }
    }
}
