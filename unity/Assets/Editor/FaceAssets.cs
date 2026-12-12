using UnityEditor;
using UnityEngine;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Import rules for the talking faces of the speech box (Resources/Faces, built by Tools/Faces/build_faces.py).
    /// Each picture is a sheet of eight 256 px tiles that the interface shows one at a time at about half size:
    /// no mip levels (a smaller level would let one tile bleed into the next), never repeated, and compressed at
    /// high quality, because a face shows every block of a coarse compression.
    /// </summary>
    internal sealed class FaceAssets : AssetPostprocessor
    {
        private const string Folder = "Assets/Resources/Faces/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder, System.StringComparison.Ordinal)) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
        }
    }
}
