using UnityEditor;

namespace AnimeStudio.Unity.Editor
{
    /// <summary>
    /// 演示美术（Resources/Art/）的导入设置：界面用的图，不缩到 2 的幂、不出 mipmap、不压缩（避免人物描边糊掉）。
    /// </summary>
    public sealed class ArtImport : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/Resources/Art/"))
            {
                return;
            }

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
        }
    }
}
