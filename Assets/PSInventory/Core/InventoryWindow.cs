using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PSInventory.Core
{
    public enum ContainerKind
    {
        /// <summary>矩形/异形网格容器（GameGridInventory）。</summary>
        Grid,
        /// <summary>单格容器（GameSlotInventory），装备槽、快捷栏用它。</summary>
        Slot
    }

    /// <summary>
    /// 一个「背包窗口」的生成器，挂在 prefab 里的锚点节点上。
    ///
    /// 为什么做成组件、而不是写在 InventoryPanel 里：
    ///  · 位置、名字、格数、初始物品全部长在节点上 —— 非 Play 状态就能看见、能改；
    ///  · 要加「货架」「保险柜」，复制一个节点、改格数就行，不动代码；
    ///  · 窗口的锚点/轴心/位置留在 prefab，由 Scene 视图决定，代码不再算魔法数字。
    ///
    /// 它只负责「在自己的位置长出一个窗口 + 一个容器」。
    /// 拖拽注册和初始物品由 InventoryPanel 统一处理（那里才知道全部容器）。
    ///
    /// 生成结果全部是运行时的：这个节点本身只是锚点，退出 Play 后不残留。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class InventoryWindow : MonoBehaviour
    {
        [Header("窗口")]
        public string title = "货舱";
        public bool canMove = true;

        [Tooltip("只要格子。勾上：不画标题栏、不画窗口底色（外框）—— 只剩格线和格块，以及里面摆的物品。\n" +
                 "搭布局 / 量格子 / 当成游戏里的一块面板时用。按窗口单独设置，Play 中勾选即时生效。\n" +
                 "（物品不受影响，照样显示。想看空盘面去 UISettings 那边调格块颜色。）")]
        public bool skeletonOnly;

        [Header("容器类型")]
        public ContainerKind kind = ContainerKind.Grid;

        [Header("容器尺寸（格）")]
        public int gridWidth = 10;
        public int gridHeight = 21;

        [Tooltip("勾上：窗口尺寸 = 格数 × 格宽 + 内边距，由代码算，Inspector 里改 Width/Height 会被弹回去。\n" +
                 "取消：尺寸完全由你在 Inspector 里填，代码不碰。\n" +
                 "改完尺寸要重新量格子的话，用组件右键菜单「按格子重算尺寸」。")]
        public bool autoSize = true;

        [Header("容器标识")]
        [Tooltip("关卡预设靠它认这扇窗：和 LevelPreset 里某一组的 containerId 对上，那组内容就进这扇窗。\n" +
                 "对不上 = 这扇窗是空的（不是错误，预设里没配它而已）。改这个名字要同步改预设。")]
        public string containerId = "cargo";

        [Header("初始物品 id（旧路径）")]
        [Tooltip("只在没有挂关卡预设时使用 —— 有预设且对上了 containerId，走预设，这个数组一个字都不读。\n" +
                 "用 Tools/PSInventory/关卡/从选中 Prefab 生成预设 把这里的内容搬进 SO，之后可以清空它。")]
        public string[] initialItems;

        public PixelWindow window { get; private set; }
        public GameInventory inventory { get; private set; }

        /// <summary>这个窗口建出来会有多大（像素）。编辑器和运行时用同一套算法。</summary>
        public Vector2 PreviewSize { get { return PreviewSizeFor(ResolveCellSize()); } }

        public Vector2 PreviewSizeFor(int cell)
        {
            if (cell < 1) cell = 16;
            // 与 PixelWindow 一致：4px 内边距 ×2 + 标题栏（骨架模式下没有标题栏）
            int titleH = skeletonOnly ? 0 : UISettings.titleHeight;
            return new Vector2(gridWidth * cell + 8f, gridHeight * cell + 8f + titleH);
        }

        /// <summary>格子尺寸只有一处来源：UISettings。这里不再自己兜一套默认值。</summary>
        private int ResolveCellSize()
        {
            return UISettings.gridSize;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (gridWidth < 1) gridWidth = 1;
            if (gridHeight < 1) gridHeight = 1;

            // 自动尺寸：把锚点节点撑成 Play 后窗口的真实大小，这样选中它时 Scene 里的蓝框
            // 就是最终的框 —— 想摆哪儿、想开多大，进 Play 之前就能定。
            // 只改尺寸，锚点/轴心/位置一个字都不动（那是你在 Scene 里摆的）。
            //
            // 关掉 autoSize 就是完全交给手填：这里一个字都不写，否则每改一次别的字段
            // 尺寸就被算回去，等于没法调。
            if (autoSize)
            {
                var rt = (RectTransform)transform;
                Vector2 size = PreviewSize;
                if (rt.sizeDelta != size) rt.sizeDelta = size;
            }

            // Play 中勾/取消骨架模式，要立刻重排标题栏和物品的显隐。
            // 真正的重排交给 InventoryPanel 下一帧做 —— 这里动 GameObject 会报
            // "SendMessage cannot be called during OnValidate"。
            UISettings.MarkDirty();
        }

        /// <summary>
        /// 按当前格数和格宽重算一次窗口尺寸。手填模式下（autoSize 关掉）用来对齐，
        /// 编辑器面板上那个按钮和组件右键菜单都走这里。
        /// </summary>
        [ContextMenu("按格子重算尺寸")]
        public void FitSizeToGrid()
        {
            var rt = (RectTransform)transform;
            if (rt != null) rt.sizeDelta = PreviewSize;
        }

        /// <summary>
        /// 编辑态：把打开着的场景 / Prefab 编辑模式里所有锚点的尺寸按当前 UISettings 重新量一遍。
        ///
        /// 为什么需要：改 UISettings 的格宽时，没有任何 InventoryWindow 的 OnValidate 会被调到，
        /// 于是 prefab 里那些节点的 sizeDelta 还停在旧值 —— Scene 视图里看不出改没改，
        /// 只能手动点右键「按格子重算尺寸」。这里把它们一起补上。
        /// 只动 autoSize 的节点；手填尺寸的那些，尺寸就是你自己定的，不该被改。
        /// </summary>
        public static void RefitAllInEditor()
        {
            var all = FindObjectsByType<InventoryWindow>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                InventoryWindow w = all[i];
                if (w == null || !w.autoSize) continue;

                var rt = w.transform as RectTransform;
                if (rt == null) continue;

                Vector2 size = w.PreviewSize;
                if (rt.sizeDelta == size) continue;

                Undo.RecordObject(rt, "按格宽重算窗口尺寸");
                rt.sizeDelta = size;
            }
        }
#endif

        private void Start()
        {
            Build();
        }

        /// <summary>幂等：重复调用只建一次。</summary>
        public GameInventory Build()
        {
            if (inventory != null) return inventory;
            if (RenderHandler.current == null) return null;

            // 锚点节点本身就要当窗口根节点用，所以它必须带 TreeNodeRender
            var host = GetComponent<TreeNodeRender>();
            if (host == null) host = gameObject.AddComponent<TreeNodeRender>();

            window = new PixelWindow(title, canMove, host);
            window.hideTitleBar = skeletonOnly;

            // 手填尺寸：把 prefab 里那个 Width/Height 喂给窗口。
            // PixelWindow 构造时宽高是 0，Validate 会把框缩成 0 —— 必须先喂进去。
            if (!autoSize)
            {
                var self = (RectTransform)transform;
                window.ResizePixels(Mathf.RoundToInt(self.sizeDelta.x),
                                    Mathf.RoundToInt(self.sizeDelta.y));
            }

            inventory = kind == ContainerKind.Slot
                ? (GameInventory)new GameSlotInventory(gridWidth, gridHeight)
                : new GameGridInventory(gridWidth, gridHeight);

            // 骨架模式只影响「窗口自己那层装饰画不画」，不碰容器、更不碰物品
            window.hideBackground = skeletonOnly;
            window.SetChildElement(inventory as PixelElement);
            if (autoSize) window.FitToChild();
            window.SnapToPixel();
            return inventory;
        }

        /// <summary>
        /// 尺度和配色改过之后，把这一扇窗重排一遍。由 InventoryPanel 统一调度
        /// （它才知道总共有几扇窗、现在是不是正在拖东西）。
        ///
        /// 顺序不能反：容器先按新格宽算出 widthPixels，窗口才能拿它撑开自己。
        /// </summary>
        public void RefreshLayout()
        {
            if (window == null) return;

            // 把本节点的开关同步下去（Play 中在 Inspector 里勾/取消走这条路）
            window.hideTitleBar = skeletonOnly;
            window.hideBackground = skeletonOnly;

            // 格数也是 Play 中可调的：先让容器换形状，窗口才有新尺寸可用。
            // 这一步必须早于 Validate —— 容器自己算的 widthPixels 是窗口尺寸的来源。
            var grid = inventory as GameGridInventory;
            if (grid != null) grid.ResizeGrid(gridWidth, gridHeight);

            var slot = inventory as GameSlotInventory;
            if (slot != null) slot.SetGridSize(gridWidth, gridHeight);

            if (inventory != null) inventory.Validate();
            if (autoSize) window.FitToChild();
            window.RefreshStyle();

            if (grid != null) grid.RefreshStyle();
            if (slot != null) slot.RefreshStyle();
        }
    }
}
