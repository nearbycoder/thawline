using UnityEditor;
using UnityEngine;

namespace Thawline.EditorTools
{
    /// <summary>Import rules so every asset lands with the right settings without hand-tuning.</summary>
    sealed class ThawlineImport : AssetPostprocessor
    {
        const string Root = "Assets/Thawline/Resources/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root)) return;
            var ti = (TextureImporter)assetImporter;
            if (assetPath.StartsWith(Root + "World/"))
            {
                // the hidden mural is read on the CPU at world generation
                ti.textureType = TextureImporterType.Default;
                ti.isReadable = true;
                ti.mipmapEnabled = false;
                ti.filterMode = FilterMode.Point;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.maxTextureSize = 4096;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.sRGBTexture = false;
                return;
            }
            if (assetPath.StartsWith(Root + "UI/"))
            {
                ti.textureType = TextureImporterType.Default;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = assetPath.Contains("/Icons/");
                ti.filterMode = FilterMode.Bilinear;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.maxTextureSize = 2048;
            }
        }

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Root + "Audio/")) return;
            var ai = (AudioImporter)assetImporter;
            var s = ai.defaultSampleSettings;
            if (assetPath.Contains("/music/"))
            {
                ai.forceToMono = false;
                ai.loadInBackground = true;
                s.loadType = AudioClipLoadType.Streaming;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.6f;
                s.preloadAudioData = false;
            }
            else
            {
                ai.forceToMono = true;
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.7f;
                s.preloadAudioData = true;
            }
            ai.defaultSampleSettings = s;
        }
    }
}
