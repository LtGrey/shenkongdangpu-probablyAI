using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 把 <c>Assets/Art/Sprite</c> 下的贴图统一成像素风导入设置。
    ///
    /// 为什么需要这个：Unity 新导入一张 png 的默认设置是 **Bilinear + 压缩 + 可能带 mipmap**，
    /// 而像素画在这三样下面都会糊 —— 尤其是画布按整数倍放大时，Bilinear 会把每个像素
    /// 和邻居混在一起，看起来就是"膨胀/变形"。这不是渲染代码的问题，是导入设置的问题，
    /// 而且在 Inspector 里很难一眼看出来。
    ///
    /// 这几条和 2026-11-27 手工改过的那五张 .meta 完全一致，脚本只是把它变成可重复的操作。
    /// </summary>
    public static class PixelSpriteImportSettings
    {
        /// <summary>贴图目录。液面层和物品图标放一起，统一走这套设置。</summary>
        private const string SpriteFolder = "Assets/Art/Sprite";

        [MenuItem("Tools/PSInventory/贴图/像素风导入设置")]
        private static void ApplyToFolder()
        {
            Apply(SpriteFolder);
        }

        [MenuItem("Tools/PSInventory/贴图/像素风导入设置（只处理选中的）")]
        private static void ApplyToSelection()
        {
            Object[] selected = Selection.objects;
            if (selected == null || selected.Length == 0)
            {
                EditorUtility.DisplayDialog("没选东西", "先在 Project 面板里选中要处理的贴图。", "好");
                return;
            }

            int changed = 0;
            for (int i = 0; i < selected.Length; i++)
            {
                string path = AssetDatabase.GetAssetPath(selected[i]);
                if (SetPixelArtSettings(path)) changed++;
            }

            AssetDatabase.Refresh();
            Debug.Log("[PSInventory] 像素风导入设置：处理了 " + changed + " / " + selected.Length + " 张。");
        }

        /// <summary>批量处理某个目录（含子目录）。</summary>
        private static void Apply(string folder)
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
            int changed = 0;

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (SetPixelArtSettings(path)) changed++;
            }

            AssetDatabase.Refresh();

            if (changed == 0) Debug.Log("[PSInventory] " + folder + " 下 " + guids.Length + " 张贴图已经是像素风设置了。");
            else Debug.Log("[PSInventory] 像素风导入设置：" + folder + " 下改了 " + changed + " / " + guids.Length + " 张。");
        }

        /// <summary>改好了返回 true；本来就是对的返回 false。</summary>
        private static bool SetPixelArtSettings(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return false;

            bool dirty = false;

            // 点采样。像素画的命根子 —— 改了这一个就解决大半个"膨胀"。
            if (importer.filterMode != FilterMode.Point)
            {
                importer.filterMode = FilterMode.Point;
                dirty = true;
            }

            if (importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                dirty = true;
            }

            if (importer.mipmapEnabled)
            {
                importer.mipmapEnabled = false;
                dirty = true;
            }

            if (importer.maxTextureSize < 2048) importer.maxTextureSize = 2048;

            // 只为 sprite 类型动这两项：液面剪影要的是整块矩形网格，
            // Tight 会把边缘收进透明区里，Filled 裁切时形状会抖。
            if (importer.textureType == TextureImporterType.Sprite)
            {
                if (!importer.alphaIsTransparency)
                {
                    importer.alphaIsTransparency = true;
                    dirty = true;
                }

                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                if (settings.spriteMeshType != SpriteMeshType.FullRect)
                {
                    settings.spriteMeshType = SpriteMeshType.FullRect;
                    importer.SetTextureSettings(settings);
                    dirty = true;
                }
            }

            if (dirty) importer.SaveAndReimport();
            return dirty;
        }
    }
}
