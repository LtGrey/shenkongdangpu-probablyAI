using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace PSInventory.Core
{
    /// <summary>
    /// 给 TMP 找一个能显示中文的字体。
    ///
    /// 为什么非要有这个东西：TMP 的默认字体是 LiberationSans，只有拉丁字母。
    /// 直接拿它写中文，屏幕上是一片豆腐块 —— 而且不报任何错，看起来就像功能没做完。
    /// 工程里 `Assets/PSInventory/Fonts/SimHei.ttf` 是一份普通 TTF，
    /// 不是 TMP 的字体资产（带 SDF 图集那种），所以不能直接塞给 TextMeshProUGUI。
    ///
    /// 三级兜底，从便宜到贵：
    ///   ① RenderHandler 上手动指定的 TMP_FontAsset（想换字体就拖这里）
    ///   ② Resources/PSFont 是 TMP 字体资产 → 直接用
    ///   ③ Resources/PSFont 是普通 TTF → 运行时生成动态 SDF 图集
    /// 全失败就返回 null，调用方保持 TMP 默认字体，界面照常跑，只是中文是方块。
    ///
    /// 第 ③ 步的参数说明（改之前先想清楚）：
    ///   · samplingPointSize = 32：SDF 是按这个尺寸采样再缩放的，13px 显示 32 采样足够，
    ///     再大会让每个字形占的图集面积翻倍；
    ///   · atlas 2048²：中文按需入图，1024² 大约只装得下三四百字，不够用；
    ///   · Dynamic：不预烘全字库（那会是几十 MB 的贴图），用到哪个烘哪个；
    ///   · enableMultiAtlasSupport：一张装满了允许它自动开下一张，否则后面的字会变方块。
    /// </summary>
    public static class PSFont
    {
        private static TMP_FontAsset cached;
        private static bool tried;
        private static bool warned;

        public static TMP_FontAsset Resolve()
        {
            if (tried) return cached;
            tried = true;

            var rh = RenderHandler.current;
            if (rh != null && rh.uiFont != null)
            {
                cached = rh.uiFont;
                return cached;
            }

            cached = Resources.Load<TMP_FontAsset>("PSFont");
            if (cached != null) return cached;

            Font ttf = Resources.Load<Font>("PSFont");
            if (ttf != null)
            {
                cached = TMP_FontAsset.CreateFontAsset(
                    ttf,
                    samplingPointSize: 32,
                    atlasPadding: 5,
                    renderMode: GlyphRenderMode.SDFAA,
                    atlasWidth: 2048,
                    atlasHeight: 2048,
                    atlasPopulationMode: AtlasPopulationMode.Dynamic,
                    enableMultiAtlasSupport: true);

                if (cached != null)
                {
                    cached.name = "PSFont (runtime SDF)";
                    return cached;
                }
            }

            if (!warned)
            {
                warned = true;
                Debug.LogWarning("[PSInventory] 找不到可用的中文字体：把 SimHei.ttf 放到 " +
                                 "Assets/PSInventory/Resources/ 下并改名 PSFont，中文才不是方块。");
            }
            return null;
        }

        /// <summary>换过字体 / 重新导入资源之后调一次，让下次 Resolve 重新查。</summary>
        public static void ResetCache()
        {
            tried = false;
            cached = null;
        }
    }
}
