using PSInventory.Core;
using UnityEngine;
using Vengadores.UIFramework;

namespace PSInventory.UI
{
    /// <summary>
    /// 背包作为一个 Voodoo UIFramework 的「屏幕」，注册在 <b>Main 层</b>（最下的常驻层）。
    ///
    /// 三层规矩（见 UISettings.CreateDefault）：
    ///   Main  常驻 —— 货舱 / 主背包，打开容器时它还在，只是被压在下面
    ///   Sub   出门 —— 暂时空着
    ///   Temp  容器 —— 打开箱子之类弹出，带遮罩，关掉即销毁
    /// 所以这里不需要任何"关闭自己"的逻辑：主背包是被压住，不是被关掉。
    ///
    /// 只是一层薄壳：Canvas、层级、开关、交互锁、背景遮罩全由框架管，
    /// 像素网格那套渲染一点没动，仍然由 InventoryPanel 总装、PixelWindow 画窗口。
    ///
    /// 为什么不能做成纯代码屏幕（UsesCodeOnly）：
    /// 纯代码屏幕是 UILayer 现场 new 一个空对象，没有子节点 —— 而我们的窗口位置
    /// 是摆在 prefab 里的锚点节点上的（Scene 视图里拖、非 Play 状态能看见）。
    /// 所以这里走「预制体屏幕」，prefab 根节点挂本组件，下面挂着各个 Window 锚点。
    ///
    /// 生命周期上要注意：框架实例化屏幕后会立刻 SetActive(false)，然后才调 OnCreated。
    /// 也就是说节点是「关着的」状态下来到这里 —— Starter 不会跑，必须自己调 Build()。
    /// （InventoryPanel.Build 内部用 GetComponentsInChildren(true, ...)，带 includeInactive，没问题。）
    /// </summary>
    public class CargoScreen : UIScreen
    {
        [Tooltip("留空则自动在本节点及其子节点里找。")]
        [SerializeField] private InventoryPanel panel;

        protected override void OnCreated()
        {
            if (panel == null) panel = GetComponentInChildren<InventoryPanel>(true);

            if (panel == null)
            {
                Debug.LogError("[CargoScreen] 找不到 InventoryPanel，背包不会生成。", this);
                return;
            }

            // 关卡内容以"选关界面点的那一关"为准，其次是场景自己的覆盖开关，
            // 最后才是预制体上写死的那套。三级优先级的理由见 ApplyLevelContent。
            ApplyLevelContent(panel);

            panel.Build();
        }

        /// <summary>
        /// 决定这一关摆什么。三个来源，从具体到笼统：
        ///
        ///   ① <see cref="LevelRuntime.current"/> —— 选关界面点的那一关，带配货单路径。
        ///      这是主路径：一个场景挂好几关，靠它区分（见 LevelCatalogSeed 的注释）。
        ///   ② 场景里 <see cref="UIBootstrap"/> 的覆盖开关 —— 从编辑器直接按 Play 调场景时用。
        ///   ③ 都不给 —— 保持预制体上那一套（CargoScreen.prefab 上的 hydroponicPreset）。
        ///
        /// 为什么用 Resources.Load 而不是让关卡表直接引用 SO：
        /// 关卡表要能被"场景名 + 内容"这样一份纯数据描述（它连场景都只存字符串，
        /// 见 LevelCatalog 的类注释）。存引用的话，打包时一旦有人挪了资产，
        /// 关卡表会静默指向 null —— 那种"关卡进去是空的"最难查。
        /// 存路径的话，Load 失败还能当场报出是哪条路径找不到。
        /// </summary>
        private static void ApplyLevelContent(InventoryPanel panel)
        {
            LevelDefinition level = LevelRuntime.current;

            if (level != null)
            {
                // 水培优先：一关只该填一个，两个都填时以水培为准（它是更"装配好"的那一种）。
                if (!string.IsNullOrEmpty(level.hydroponicResource))
                {
                    var hydro = Resources.Load<HydroponicPreset>(level.hydroponicResource);
                    if (hydro != null)
                    {
                        panel.hydroponicPreset = hydro;
                        panel.levelPreset = null;
                        return;
                    }
                    Debug.LogWarning("[CargoScreen] 关卡 \"" + level.id + "\" 的水培配货单找不到：" +
                                     "Resources/" + level.hydroponicResource);
                }

                if (!string.IsNullOrEmpty(level.presetResource))
                {
                    var preset = Resources.Load<LevelPreset>(level.presetResource);
                    if (preset != null)
                    {
                        panel.levelPreset = preset;
                        // 必须清掉水培那份：InventoryPanel.SpawnItems 里水培分支优先，
                        // 不清的话关卡指定的货会被预制体那套水培设备顶掉。
                        panel.hydroponicPreset = null;
                        return;
                    }
                    Debug.LogWarning("[CargoScreen] 关卡 \"" + level.id + "\" 的配货单找不到：" +
                                     "Resources/" + level.presetResource);
                }
            }

            UIBootstrap boot = UIBootstrap.Instance;
            if (boot != null && boot.hasLevelContentOverride)
            {
                panel.hydroponicPreset = boot.levelHydroponicPreset;
                panel.levelPreset = boot.levelLevelPreset;
            }
        }

        protected override void OnOpened()
        {
            // 目前不需要额外处理；留着这个钩子方便以后加「打开时刷新物品/播放音效」
        }

        protected override void OnClosed()
        {
            // 关掉时把拖拽状态清干净，否则下次打开会带着上次没落位的那件东西
            if (panel != null && panel.dragHandler != null) panel.dragHandler.CancelDrag();

            // 机器面板是挂在窗口层上的独立窗口，不会跟着屏幕一起关 —— 得手动收掉，
            // 否则下次打开背包会发现上次那几台机器的面板还浮在上面（而且是过期的一份）。
            // 现在可能同时开着好几扇（一台机器一扇），所以是"收全部"而不是"收那一扇"。
            if (panel != null) panel.CloseMachinePanels();

            // 读数单同理。它是一次性的读取结果，留着只会让人下次打开背包时
            // 看到一份对不上眼前物品的旧数据。
            if (panel != null && panel.analysisWindow != null) panel.analysisWindow.Close();

            // 手册窗口也是窗口层上的独立窗口。它内容虽然是静态的，但"上次读到一半的书
            // 还浮在背包上"同样别扭 —— 而且关掉背包本来就是"我现在不想看这些"的意思。
            if (panel != null && panel.guideWindow != null) panel.guideWindow.Close();
        }
    }
}
