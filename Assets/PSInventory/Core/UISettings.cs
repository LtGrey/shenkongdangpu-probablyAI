using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 全局尺度的访问门面。真正的数据在 UISettingsAsset（ScriptableObject）上，
    /// 这里只做转发 —— 好处是三十几处调用点（UISettings.gridSize 之类）一行都不用改，
    /// 而数据已经变成了可以在 Inspector 里改的资产。
    ///
    /// 为什么要有这一层、而不是让所有人直接持有 asset 引用：
    ///  · 渲染层（GameItemElement / GameGridInventory / PixelWindow）分散在各处，
    ///    挨个拖引用既啰嗦又容易漏；静态门面保证「只要场景里有 UI，尺度和配色就永远一致」。
    ///
    /// 启动顺序：UISettingsBootstrap 在场景加载前 Resources.Load 一次；
    /// InventoryPanel 上如果手动填了 settings 字段，则以它为准（可以做多套皮肤）。
    /// </summary>
    public static class UISettings
    {
        private static UISettingsAsset active;

        /// <summary>当前生效的资产。可能是 null（表示用代码里的默认值）。</summary>
        public static UISettingsAsset current { get { return active; } }

        /// <summary>指定生效的资产，并让所有已生成的 UI 重刷一遍。</summary>
        public static void Use(UISettingsAsset asset)
        {
            if (asset == null || asset == active) return;
            active = asset;
            MarkDirty();
        }

        // ─────────── 脏标记 ───────────
        //
        // Play 中在 Inspector 改值 → SO.OnValidate → MarkDirty()。
        // 真正的重刷由 InventoryPanel.Update 消费，一帧内生效。
        // 中间隔一帧不是偷懒：OnValidate 里直接改 GameObject 会报
        // "SendMessage cannot be called during Awake/OnValidate"。

        private static bool dirty;

        public static void MarkDirty() { dirty = true; }

        /// <summary>取走脏标记（取走即清除）。</summary>
        public static bool ConsumeDirty()
        {
            if (!dirty) return false;
            dirty = false;
            return true;
        }

        // ─────────── 尺度 ───────────
        // 没有资产时给一套硬默认值，保证任何情况下都不会因为空引用崩掉。

        public static int gridSize
        {
            // 定死 16（UISettingsAsset.CellSize）。这里仍走资产，是为了让 UILayoutGizmo
            // 之类读到的永远是同一个值 —— 但资产上那个字段已经对 Inspector 隐藏了。
            get { return active != null ? Mathf.Max(1, active.gridSize) : UISettingsAsset.CellSize; }
            set { if (active != null) active.gridSize = Mathf.Max(1, value); }
        }

        public static int titleHeight
        {
            get { return active != null ? Mathf.Max(0, active.titleHeight) : 18; }
            set { if (active != null) active.titleHeight = Mathf.Max(0, value); }
        }

        /// <summary>画不画格子底和格线。关掉之后容器背景全透明，只剩物品本身。</summary>
        public static bool showGrid
        {
            get { return active != null && active.showGrid; }
            set { if (active != null) active.showGrid = value; }
        }

        public static int fontWidth
        {
            get { return active != null ? active.fontWidth : 8; }
            set { if (active != null) active.fontWidth = value; }
        }

        public static int fontHeight
        {
            get { return active != null ? active.fontHeight : 16; }
            set { if (active != null) active.fontHeight = value; }
        }

        public static float titleFontSize
        {
            get { return active != null ? active.titleFontSize : 12f; }
            set { if (active != null) active.titleFontSize = value; }
        }

        // ─────────── 行为 ───────────

        public static float dragOpacity
        {
            get { return active != null ? active.dragOpacity : 0.7f; }
            set { if (active != null) active.dragOpacity = Mathf.Clamp01(value); }
        }

        /// <summary>
        /// 液面层向内腐蚀的像素数。0 = 关掉腐蚀（整张图当液体形状）。
        /// 读的人是 <see cref="LiquidSprites.MaskMaterial"/>，它每次取材质都会同步一次。
        /// </summary>
        public static float liquidErodePx
        {
            get { return active != null ? Mathf.Max(0f, active.liquidErodePx) : 2f; }
            set { if (active != null) active.liquidErodePx = Mathf.Max(0f, value); }
        }

        public static float snapAnimationSpeed
        {
            get { return active != null ? active.snapAnimationSpeed : 20f; }
            set { if (active != null) active.snapAnimationSpeed = value; }
        }

        // ─────────── 配色 ───────────
        // 默认值刻意和 UISettingsAsset 的字段初始值保持一致：
        // 没有资产时看起来应该一模一样，否则「没配」会变成一个隐形的状态。

        public static Color32 panelBackground { get { return active != null ? active.panelBackground : new Color32(18, 20, 26, 255); } }
        public static Color32 titleBarBackground { get { return active != null ? active.titleBarBackground : new Color32(38, 42, 54, 255); } }
        public static Color32 cellBackground { get { return active != null ? active.cellBackground : new Color32(31, 33, 41, 255); } }
        public static Color32 cellBorder { get { return active != null ? active.cellBorder : new Color32(52, 56, 68, 255); } }
        public static Color32 cellWall { get { return active != null ? active.cellWall : new Color32(12, 13, 17, 255); } }
        public static Color32 validHighlight { get { return active != null ? active.validHighlight : new Color32(79, 209, 197, 140); } }
        public static Color32 invalidHighlight { get { return active != null ? active.invalidHighlight : new Color32(232, 84, 84, 140); } }
        public static Color32 mayHighlight { get { return active != null ? active.mayHighlight : new Color32(92, 148, 214, 120); } }
        public static Color32 textColor { get { return active != null ? active.textColor : new Color32(178, 194, 210, 255); } }
    }

    /// <summary>
    /// 启动时把 Resources/UISettings 接管为当前配置。
    /// 放在 Resources 下 + 这里自动加载，等于「零配置」：场景里什么都不用挂，
    /// 删掉资产也只会退回默认值，不会崩。
    /// </summary>
    internal static class UISettingsBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
        {
            var asset = Resources.Load<UISettingsAsset>("UISettings");
            if (asset != null) UISettings.Use(asset);
        }
    }
}
