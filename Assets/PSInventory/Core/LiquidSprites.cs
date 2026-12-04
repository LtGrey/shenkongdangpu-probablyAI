using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 液面层的贴图解析。**只有两张图**，不按液位分档。
    ///
    /// 原版的做法是预先切好每一档：<c>{型号}_{色系}_{0|10|25|50|75|90|100}</c>，
    /// 全工程 177 张，还要乘上三种色系。这里改成：
    ///
    ///   ① 图只画一张灰阶剪影 —— 容器里液体该占的整个形状；
    ///   ② 液位交给 <c>Image.type = Filled</c>（Vertical + Bottom）按比例裁；
    ///   ③ 颜色交给 <c>LiquidMix.BlendColor()</c> 染色。
    ///
    /// 于是"每个型号 7 档 × 4 色系"变成"每个型号 1 张"，而且换任何液体颜色都自动跟着走 ——
    /// 原版新增一种液体就得补一批色系图，我们不用。
    ///
    /// 约定（图放 <c>Assets/Art/Sprite/</c>，和物品图标同一个目录）：
    /// <code>
    /// {liquidSpriteKey}_fill.png   灰阶液面剪影（必须有）
    /// {liquidSpriteKey}_hl.png     高光 / 玻璃反光（可选，叠在液面之上）
    /// </code>
    /// <c>liquidSpriteKey</c> 在 <see cref="LiquidContainerTrait"/> 上，留空则退回用物品 id。
    /// 例：25ml 量筒 → <c>25ml_fill.png</c> / <c>25ml_hl.png</c>。
    ///
    /// **灰阶怎么理解**：剪影图本身要接近白色（明暗可以保留，那是液体的质感），
    /// 因为最终颜色是 Image.color 乘上去的 —— 底图偏黄偏蓝，染出来就永远差一截。
    /// </summary>
    public static class LiquidSprites
    {
        public const string FillSuffix = "_fill";
        public const string HighlightSuffix = "_hl";

        /// <summary>液面层用的着色器（Assets/Shaders/UI-LiquidMask.shader）。</summary>
        public const string MaskShaderName = "PSInventory/UI-LiquidMask";

        /// <summary>找不到图时日志里给的目录提示。改目录要同步改这里。</summary>
        public const string FolderHint = "Assets/Art/Sprite/";

        /// <summary>已经报过缺失的型号。按型号报一次，不按物品实例报。</summary>
        private static readonly HashSet<string> warnedMissing = new HashSet<string>();

        private static Material maskMaterial;
        private static bool maskShaderMissing;

        /// <summary>
        /// 液面层专用材质：把图标的 alpha 当蒙版、向内腐蚀 <see cref="UISettings.liquidErodePx"/> 像素，
        /// 颜色走顶点色（Image.color），所以**所有容器共享这一份**，不打断 UGUI 合批。
        ///
        /// 拿不到 shader 就返回 null，调用方退回默认材质 —— 也就是没腐蚀、直接拿图标当液体形状。
        /// 那是"能看见但不精确"，比整个液面层消失好。
        /// </summary>
        public static Material MaskMaterial()
        {
            if (maskMaterial == null && !maskShaderMissing)
            {
                Shader shader = Shader.Find(MaskShaderName);
                if (shader == null)
                {
                    maskShaderMissing = true;
                    Debug.LogWarning("[PSInventory] 找不到着色器 '" + MaskShaderName +
                                     "'（Assets/Shaders/UI-LiquidMask.shader）。液面层先用默认材质，" +
                                     "液体形状会按整张图算，不会向内收。");
                    return null;
                }

                maskMaterial = new Material(shader);
                maskMaterial.hideFlags = HideFlags.DontSave;
            }

            // 半径是全局参数，每帧写一次可忽略；写在这里省掉"改设置后还要通知谁"这件事。
            if (maskMaterial != null) maskMaterial.SetFloat("_ErodePx", UISettings.liquidErodePx);
            return maskMaterial;
        }

        /// <summary>这张液面图叫什么名字（不含后缀）。不是容器就返回 null。</summary>
        public static string KeyOf(ItemDefinition def)
        {
            if (def == null) return null;

            LiquidContainerTrait container = def.LiquidContainer;
            if (container == null) return null;

            return string.IsNullOrEmpty(container.liquidSpriteKey)
                ? def.id
                : container.liquidSpriteKey;
        }

        /// <summary>灰阶液面剪影。没有就返回 null（调用方退回占位条）。</summary>
        public static Sprite Fill(ItemDefinition def)
        {
            return Load(def, FillSuffix);
        }

        /// <summary>高光层。绝大多数型号可以先不画 —— 没有就不叠。</summary>
        public static Sprite Highlight(ItemDefinition def)
        {
            return Load(def, HighlightSuffix);
        }

        /// <summary>清掉"已经报过缺失"的记录。编辑器里补完图之后调一下。</summary>
        public static void ResetWarnings()
        {
            warnedMissing.Clear();
        }

        private static Sprite Load(ItemDefinition def, string suffix)
        {
            string key = KeyOf(def);
            if (string.IsNullOrEmpty(key)) return null;

            string name = key + suffix;

            // 液面图缺失是"还没画"，不是错误，所以这条查找本身不要打 warning，
            // 由下面按型号统一报一次，并且要说清该往哪放文件。
            Sprite sprite = RenderHandler.TryLoadSprite(name, warn: false);

            if (sprite == null && suffix == FillSuffix && warnedMissing.Add(name))
            {
                Debug.Log("[PSInventory] 液面层没有专用图：" + FolderHint + name + ".png。" +
                          "暂时拿物品图标当蒙版（着色器向内腐蚀出内腔），能正常显示；" +
                          "想要更精确的瓶腹形状再补这张图。");
            }
            return sprite;
        }
    }
}
