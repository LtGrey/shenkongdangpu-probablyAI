using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 整套像素 UI 的尺度与配色。对应原游戏的 UISettings（原版就是 ScriptableObject，
    /// 放在工程里当资产拖来拖去）。
    ///
    /// 这里是唯一的存放地点：格宽、标题栏高度、字体基准、拖拽透明度、九种颜色，
    /// 全部在这一个资产上。代码里不再有魔法数字。
    ///
    /// **Play 中可以直接改**：改 Inspector 里任何一个值 → OnValidate 置脏标记 →
    /// InventoryPanel 下一帧把布局/配色重刷一遍。不需要重进 Play，也不用改代码。
    /// （Unity 在 Play 模式下编辑 Inspector 会照常调 OnValidate，这正是实现在线调参的钩子。）
    ///
    /// 资产位置：Assets/PSInventory/Resources/UISettings.asset
    /// 放 Resources 下是为了启动时能靠 Resources.Load 自动接管，不需要在任何地方挂引用。
    /// </summary>
    [CreateAssetMenu(fileName = "UISettings", menuName = "PSInventory/UI Settings")]
    public class UISettingsAsset : ScriptableObject
    {
        /// <summary>格子边长的唯一出处。定死 16，见下面 gridSize 的说明。</summary>
        public const int CellSize = 16;

        /// <summary>
        /// 格子边长。<b>定死 16，不要改。</b>
        ///
        /// 理由：物品形状是「sprite 像素宽 ÷ 这个值」算出来的（原版
        /// GameItem.BuildShapeFromSprite 就是逐格采样 alpha）。一改，整库物品的
        /// 形状全跟着错位 —— 48px 的图在 16 下是 3×3，在 18 下变成 2×2。
        /// 它不是一个视觉缩放参数，是形状换算的分母。
        ///
        /// 真要改整套 UI 大小，别动这里：改 InventoryPanel.minPixelScale（整数倍缩放），
        /// 或者改美术图的格子尺寸（那要重新标图集）。
        ///
        /// 所以从 Inspector 里藏了，只留常量。2026-11-27 定。
        /// </summary>
        [Header("尺度（单位：像素）")]
        [HideInInspector]
        public int gridSize = CellSize;

        [Tooltip("窗口标题栏高度。窗口总高 = 内容高 + 上下内边距 + 这个值。")]
        public int titleHeight = 18;

        [Tooltip("字体基准宽。标题宽度估算用（原版 8）。")]
        public int fontWidth = 8;

        [Tooltip("字体基准高（原版 16）。")]
        public int fontHeight = 16;

        [Tooltip("标题文字字号。")]
        public float titleFontSize = 12f;

        [Header("行为")]
        [Tooltip("拖拽时原位置影子的透明度。原版 0.7。")]
        [Range(0f, 1f)] public float dragOpacity = 0.7f;

        [Tooltip("液面层向内腐蚀多少像素（图内像素）。\n" +
                 "拿物品图标的 alpha 当蒙版，向内收这么多得到\"内腔\"，外面那圈就是玻璃。\n" +
                 "0 = 不腐蚀（整张图当液体形状），瓶子造型简单时 1~2 就够。")]
        [Range(0f, 8f)] public float liquidErodePx = 2f;

        [Tooltip("落位吸附动画速度。原版 20。")]
        public float snapAnimationSpeed = 20f;

        [Header("格子")]
        [Tooltip("画容器自己的格子底和格线。关掉 = 容器背景全透明，适合做场景里的悬浮货架。\n" +
                 "注意：这只管容器底板，和物品格子后面露不露颜色无关 —— 物品格块现在永远透明。")]
        public bool showGrid = true;

        [Header("配色")]
        public Color32 panelBackground = new Color32(18, 20, 26, 255);
        public Color32 titleBarBackground = new Color32(38, 42, 54, 255);
        public Color32 cellBackground = new Color32(31, 33, 41, 255);
        public Color32 cellBorder = new Color32(52, 56, 68, 255);
        [Tooltip("容器轮廓（形状值为 1 的格）的颜色。")]
        public Color32 cellWall = new Color32(12, 13, 17, 255);
        public Color32 validHighlight = new Color32(79, 209, 197, 140);
        public Color32 invalidHighlight = new Color32(232, 84, 84, 140);
        public Color32 mayHighlight = new Color32(92, 148, 214, 120);
        public Color32 textColor = new Color32(178, 194, 210, 255);

        private void OnEnable()
        {
            // 资产被加载时（打开 Inspector、Resources.Load、场景引用）自动接管。
            // 这样编辑器里不用跑 Bootstrap 也能拿到真实的格宽 / 标题栏高度 ——
            // InventoryWindow 的预览尺寸、编辑器的尺寸显示都靠这个。
            // 运行时的 Bootstrap 也会调一次 Use，两边不冲突（同一份就早退）。
            UISettings.Use(this);
        }

        private void OnValidate()
        {
            // Play 中改 Inspector 也会走到这里。只置标记、不碰任何 GameObject ——
            // OnValidate 里操作场景会报 "SendMessage cannot be called during OnValidate"，
            // 真正的刷新交给 InventoryPanel 在 Update 里做。
            if (gridSize < 1) gridSize = 1;
            if (titleHeight < 0) titleHeight = 0;
            UISettings.MarkDirty();

#if UNITY_EDITOR
            QueueEditorRefit();
#endif
        }

#if UNITY_EDITOR
        private static bool refitQueued;

        /// <summary>
        /// 非 Play 状态下改了格宽 / 标题栏高度，场景和 Prefab 编辑模式里那些锚点节点
        /// 不会自己重新量尺寸（UISettings 改了跟它们没有因果关系），Scene 里看到还是旧大小。
        /// 这里推到下一帧统一重量一遍 —— OnValidate 里不能动 GameObject。
        /// 连续拨数字只排一次队，不会堆一长串回调。
        /// </summary>
        private static void QueueEditorRefit()
        {
            if (refitQueued) return;
            refitQueued = true;

            UnityEditor.EditorApplication.delayCall += delegate
            {
                refitQueued = false;
                if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;
                InventoryWindow.RefitAllInEditor();
            };
        }
#endif

        [ContextMenu("恢复默认值")]
        public void ResetToDefaults()
        {
            gridSize = 16;
            titleHeight = 18;
            fontWidth = 8;
            fontHeight = 16;
            titleFontSize = 12f;
            dragOpacity = 0.7f;
            liquidErodePx = 2f;
            snapAnimationSpeed = 20f;

            panelBackground = new Color32(18, 20, 26, 255);
            titleBarBackground = new Color32(38, 42, 54, 255);
            cellBackground = new Color32(31, 33, 41, 255);
            cellBorder = new Color32(52, 56, 68, 255);
            cellWall = new Color32(12, 13, 17, 255);
            validHighlight = new Color32(79, 209, 197, 140);
            invalidHighlight = new Color32(232, 84, 84, 140);
            mayHighlight = new Color32(92, 148, 214, 120);
            textColor = new Color32(178, 194, 210, 255);

            UISettings.MarkDirty();
        }
    }
}
