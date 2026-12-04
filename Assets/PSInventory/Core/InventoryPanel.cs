using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// 总装：画布、输入模块、像素缩放、拖拽注册、初始物品。
    ///
    /// 窗口本身不在这里生成 —— 每个背包由 prefab 里的一个「锚点节点」负责，
    /// 节点上挂 InventoryWindow（标题 / 格数 / 初始物品都长在那个组件上）。
    /// 这样位置和参数都在节点上：非 Play 状态能看见、能改；要加货架、保险柜，
    /// 复制一个锚点节点就行，不用动代码。
    ///
    /// 它演示的正是原版的三层：
    ///  数据（GameGridInventory / GameItem）
    ///  → 渲染（GameItemElement 色块自绘、PixelWindow 承载、RenderHandler 定尺度）
    ///  → 交互（ItemDragHandler 拖放 + 出票 + 染色）
    /// </summary>
    public class InventoryPanel : MonoBehaviour
    {
        [Header("尺度和配色")]
        [Tooltip("留空则自动用 Resources/UISettings。填了就以这个为准（想按关卡换配色时用）。")]
        public UISettingsAsset settings;

        [Header("关卡内容")]
        [Tooltip("这一关每个容器里初始放什么。留空 = 回落到锚点上的旧 initialItems（兼容用）。\n" +
                 "预设只在容器刚建起来时灌一次，读档不会重灌（否则物品翻倍）。")]
        public LevelPreset levelPreset;

        [Tooltip("水培关配货单（机器/水槽/种子/产物展示）。挂了就把整套铺进主货舱；\n" +
                 "和 levelPreset 二选一，都填时水培预设优先。不挂则完全不影响现有行为。")]
        public HydroponicPreset hydroponicPreset;

        [Header("像素对齐（这套 UI 是 1px 线 + 格子拼的，必须整数倍缩放）")]
        [Tooltip("最小缩放倍数。1 = 小分辨率下 UI 偏小但一定放得下；2 = 更大，但 720p 以下的 Game 视图会溢出。")]
        public int minPixelScale = 1;

        public Canvas canvas { get; private set; }
        public ItemDragHandler dragHandler { get; private set; }
        public ItemTooltipHandler tooltipHandler { get; private set; }

        /// <summary>
        /// 机器面板（双击机器弹出）。<b>一台机器一扇窗，可以同时开好几扇</b> ——
        /// 看萃取的时候要顺手看一眼加热器烧到几度，只能开一个的话每次都得关掉再开。
        /// 关掉的那扇会从列表里自己摘出去（见 <see cref="OnMachinePanelClosed"/>）。
        /// </summary>
        public IReadOnlyList<MachinePanel> machinePanels { get { return machinePanelList; } }

        /// <summary>滤口面板（双击带滤口的容器弹出）。和机器面板并列，同样按需建。</summary>
        public FilterPanel filterPanel { get; private set; }

        /// <summary>
        /// 检测读数窗口（拿探针点容器弹出）。它不属于任何物品，所以由总装持有 ——
        /// 挂在探针或容器上都会出现"源没了窗口还在"的问题。没开过就是 null。
        /// </summary>
        public AnalysisWindow analysisWindow { get; private set; }

        /// <summary>手册窗口（双击书本弹出）。内容是静态的，所以它不 Tick、不用每帧刷。</summary>
        public GuideWindow guideWindow { get; private set; }

        /// <summary>机器心跳。每帧扫一遍窗口里的容器，把在跑的机器推一格。</summary>
        public MachineRunner machineRunner { get; private set; }

        /// <summary>
        /// 化学反应心跳。每秒扫一遍所有液体容器（含机器槽里的），跑加热相关反应。
        /// 和 machineRunner 并列：加热器只负责把容器烧热，反应由这个心跳消费温度。
        /// </summary>
        public ChemicalRunner chemicalRunner { get; private set; }

        /// <summary>机器扫描的根：场景里所有背包锚点的容器。Build 时收一次，之后不变。</summary>
        private readonly List<GameInventory> machineRoots = new List<GameInventory>();

        /// <summary>场景里所有的背包锚点（按层级顺序）。</summary>
        public readonly List<InventoryWindow> windows = new List<InventoryWindow>();

        /// <summary>
        /// 开着的机器面板。用 List 而不是 Dictionary&lt;GameItem, MachinePanel&gt;：
        /// 面板数量是个位数的，线性找一遍比维护 key 的生命周期省事 ——
        /// 机器的 GameItem 会被销毁、会被搬走，拿它当 key 迟早遇到"哈希在、对象没了"。
        /// </summary>
        private readonly List<MachinePanel> machinePanelList = new List<MachinePanel>();

        private static InventoryPanel instance;

        /// <summary>
        /// 当前这一套总装。给"不属于任何物品"的界面控件当入口用 ——
        /// 顶栏那个「下一个周期」按钮就是靠它找到机器心跳的扫描根。
        /// 它是场景级的单例，不是全局配置：没有第二套背包时才有意义。
        /// </summary>
        public static InventoryPanel current { get { return instance; } }

        /// <summary>代码里一键装一套。</summary>
        public static InventoryPanel Install()
        {
            if (instance != null) return instance;
            var go = new GameObject("InventoryPanel", typeof(RectTransform));
            DontDestroyOnLoad(go);
            var demo = go.AddComponent<InventoryPanel>();

            // 没有 prefab 时的兜底锚点：贴左上角，10×21 货舱
            var anchor = new GameObject("Window (货舱)", typeof(RectTransform)).GetComponent<RectTransform>();
            anchor.SetParent(go.transform, false);
            anchor.anchorMin = anchor.anchorMax = new Vector2(0f, 1f);
            anchor.pivot = new Vector2(0f, 1f);
            anchor.anchoredPosition = new Vector2(24f, -24f);
            anchor.gameObject.AddComponent<InventoryWindow>();

            demo.Build();
            return demo;
        }

        private void Awake()
        {
            // 必须早于任何 InventoryWindow.Start：格子大小、标题栏高度都由 UISettings 决定，
            // 谁先 Start 谁就用哪套参数的话，那就变成靠脚本执行顺序吃饭了。
            UISettings.Use(ResolveSettings());
        }

        private UISettingsAsset ResolveSettings()
        {
            if (settings != null) return settings;
            // Resources 里那份在 Bootstrap 阶段已经接管过；这里再兜一次，
            // 防止有人在运行时手动建 Panel（Install()）而 Bootstrap 没赶上。
            var fromResources = Resources.Load<UISettingsAsset>("UISettings");
            return fromResources != null ? fromResources : UISettings.current;
        }

        private void Start()
        {
            Build();
        }

        public void Build()
        {
            // 幂等。CargoScreen.OnCreated 会先手动调一次（那时节点还是 inactive，
            // Start 不会跑）；等 UIFrame 把屏幕 SetActive(true) 时 Start 又会调一次，
            // 不挡的话会挂上第二个 ItemDragHandler、再把初始物品塞一遍。
            if (dragHandler != null) return;

            instance = this;
            UISettings.Use(ResolveSettings());
            if (UISettings.current == null)
            {
                // 这条不报的话，"改了 UISettings 没反应"会变成一桩悬案 ——
                // 没有资产时所有字段都退回代码里的默认值，看起来一切正常，只是改什么都不动。
                Debug.LogWarning("[PSInventory] 没找到 UISettings 资产（Assets/PSInventory/Resources/UISettings），" +
                                 "整套 UI 在用代码默认值，改 Inspector 不会有任何反应。");
            }

            canvas = EnsureCanvas();
            RenderHandler.EnsureCurrent(canvas);
            if (RenderHandler.current == null)
            {
                Debug.LogError("[PSInventory] RenderHandler 创建失败，检查 Canvas。");
                return;
            }

            // 每个锚点自己长一个窗口出来。位置、标题、格数全在节点上。
            windows.Clear();
            GetComponentsInChildren(true, windows);
            if (windows.Count == 0)
            {
                Debug.LogError("[PSInventory] 层级里找不到任何 InventoryWindow 锚点。" +
                               "给每个背包窗口建一个空 RectTransform 节点，挂上 InventoryWindow 组件即可。");
                return;
            }

            for (int i = 0; i < windows.Count; i++) windows[i].Build();

            dragHandler = gameObject.AddComponent<ItemDragHandler>();
            for (int i = 0; i < windows.Count; i++)
                if (windows[i].inventory != null) dragHandler.HookInventory(windows[i].inventory);

            // 双击机器出面板。挂给拖拽处理器而不是自己另起一个监听器：
            // 物品的事件表只有 ItemDragHandler.Register 那一处统一装配，
            // 在这里再扫一遍层级去挂双击，等于把同一件事做两遍，还容易漏掉后放进来的物品。
            //
            // 注意这里不再构造一个常驻的 MachinePanel：一台机器一扇窗，按需建（见 ToggleMachinePanel）。
            // 滤口面板仍然是单个 —— 一个瓶口只有一个滤口，没有"同时看两个"的需求。
            filterPanel = new FilterPanel(dragHandler);
            dragHandler.onItemDoubleClick = OnItemDoubleClicked;

            // 读数窗口。构造一个空壳并登记成"当前实例"，交互层才能在拖完探针之后
            // 找到它（ItemInteractions 是静态的，拿不到谁建的窗口，见 AnalysisWindow.Request）。
            analysisWindow = new AnalysisWindow();
            AnalysisWindow.Bind(analysisWindow);

            // 手册窗口。不需要登记成"当前实例"—— 它只由这里的双击入口开，
            // 没有第二条路要找它（读数单要，是因为探针的交互是静态注册的）。
            guideWindow = new GuideWindow();

            // 数据 → 渲染的注入口（见 GameItem.visualFactory）。
            // 关卡装填那条路自己会包 GameItemElement，但**运行中造出来**的东西
            // （成型机产出的药片、水培收获的作物）是数据层 new 的裸 GameItem ——
            // 不装这个工厂，它们进得了格子、数得到件数，就是画不出来。
            GameItem.visualFactory = delegate (GameItem data) { return new GameItemElement(data); };

            // 机器心跳的扫描根。窗口不会在运行时增删（都是 prefab 里的锚点），收一次就够。
            machineRunner = new MachineRunner();
            chemicalRunner = new ChemicalRunner();
            machineRoots.Clear();
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i].inventory != null) machineRoots.Add(windows[i].inventory);
            }

            // 悬停提示。挂在总装节点上，不挂在物品上 —— 物品是会生会灭的，
            // 一个常驻的监听器每帧射线反查，比给每件物品挂一对 enter/exit 干净得多。
            tooltipHandler = gameObject.AddComponent<ItemTooltipHandler>();
            tooltipHandler.Init(dragHandler);

            WarnDuplicateContainerIds();
            for (int i = 0; i < windows.Count; i++) SpawnItems(windows[i]);
            // 刚建完的那一遍已经是按最新配置算的，把 Awake/Use 留下的脏标记吃掉，
            // 免得第一帧再白刷一次。
            UISettings.ConsumeDirty();
        }

        /// <summary>
        /// 双击一件物品。顺序是"先问具体动作，再问通用动作"。
        ///
        /// 现在有三条：滤口面板、机器面板、手册窗口。三者的判据完全不重叠
        /// （一台机器不会同时是带滤口的容器，一本书也不会是机器），但顺序仍然要写死 ——
        /// 将来若出现"既是机器又带滤口"的东西，先拔滤材比先弹面板更符合直觉。
        /// 手册排在最后：它是最"软"的一条，读文档不该抢掉前两个实打实的功能。
        /// </summary>
        private bool OnItemDoubleClicked(GameItemElement element)
        {
            if (element == null) return false;

            // 过滤瓶：弹滤口面板（把滤材拖进那格才算装上）。
            // 第一版这里是"双击直接拔布"，是个零反馈的手势 —— 玩家看不出发生了什么。
            // 现在双击 = 打开，拔布变成面板里的一次拖拽，和机器面板的手感统一。
            if (FilterPanel.IsFilterContainer(element.def))
            {
                filterPanel.Toggle(element);
                return true;
            }

            if (MachinePanel.IsMachine(element.def))
            {
                ToggleMachinePanel(element);
                return true;
            }

            // 手册：翻到这一章该怎么做。再双击一次合上（Toggle）。
            return guideWindow != null && guideWindow.Toggle(element);
        }

        /// <summary>
        /// 双击一台机器：开着就收起来，没开就开一扇新的。
        ///
        /// <b>这里只碰被点的那一台</b>。以前是"关掉旧的再开新的"，于是看加热器的温度
        /// 就得先把蒸发器的面板关掉 —— 而这游戏最常做的事恰恰是"一边烧一边看另一台"。
        /// 现在每台机器各有一扇窗，互不影响；开几扇上限就是台数，不会无限涨。
        /// </summary>
        private void ToggleMachinePanel(GameItem machine)
        {
            for (int i = 0; i < machinePanelList.Count; i++)
            {
                MachinePanel open = machinePanelList[i];
                if (open == null || !ReferenceEquals(open.machine, machine)) continue;

                open.Close();   // 关掉会回调 OnMachinePanelClosed，把自己从列表里摘掉
                return;
            }

            var panel = new MachinePanel(dragHandler);
            panel.onClosed = OnMachinePanelClosed;

            // 先开再入列表：开的过程中若自己关了一次（异常自愈），回调就不该误删别的东西。
            // 错位序号取"已经开着几扇"，这样新开的永远露在最右下，不会正好压住上一扇。
            panel.Open(machine, machinePanelList.Count);
            if (panel.isOpen) machinePanelList.Add(panel);
        }

        private void OnMachinePanelClosed(MachinePanel panel)
        {
            machinePanelList.Remove(panel);
        }

        /// <summary>收掉所有机器面板。关背包 / 切场景时调。</summary>
        public void CloseMachinePanels()
        {
            // 倒着遍历 + 拷贝：Close 会回调 OnMachinePanelClosed 去改列表，
            // 直接正序 for 会在删除后跳过下一扇。
            var snapshot = new List<MachinePanel>(machinePanelList);
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] != null) snapshot[i].Close();
            }
            machinePanelList.Clear();
        }

        /// <summary>
        /// 把初始内容灌进一个容器。**只在容器刚建起来时调一次**。
        ///
        /// 两条路径：挂了关卡预设就走预设，没挂才回落到锚点上的旧 initialItems。
        /// 预设<b>优先</b>而不是合并 —— 合并的话「预设里漏了一条」和「故意不放」
        /// 长得一模一样，而这两件事完全不同。
        ///
        /// <b>读档时不要调这里</b>：预置是"新开局"的行为，读过档的容器里已经有东西了，
        /// 再灌一遍就是双份。现在它只在 Build 里被调，天然满足；将来接存档入口时这条别破。
        /// </summary>
        private void SpawnItems(InventoryWindow anchor)
        {
            if (anchor == null || anchor.inventory == null) return;

            // 水培预设优先：只铺进主货舱（containerId=cargo）。
            // 机器用 BuildReadyMachine 造"已装好水+种子"的那台，其余按分组铺开。
            // 其他容器（equip/still…）仍走 levelPreset，两者可以共存。
            if (hydroponicPreset != null && anchor.containerId == "cargo")
            {
                GameItem machine = hydroponicPreset.BuildReadyMachine();
                if (machine != null) Place(anchor, machine);

                // machines 里第 2 台往后原样铺开。
                //
                // 早先这里只造 machines[0]：那时列表里只有一台水培机，"预装好水+种子"
                // 这件事只对那台有意义。后来货舱里要摆第二台机器（DNA 操作台就排在
                // 水培机后面），它不需要预装任何东西 —— 少这段循环，资产里写进去的机器
                // 就会被静默丢掉，玩家在游戏里根本见不到它。
                if (hydroponicPreset.machines != null)
                {
                    for (int i = 1; i < hydroponicPreset.machines.Count; i++)
                    {
                        GameItem extra = LevelPreset.BuildItem(hydroponicPreset.machines[i]);
                        if (extra != null) Place(anchor, extra);
                    }
                }

                var rest = new System.Collections.Generic.List<LevelPreset.ItemPlacement>();
                AddRange(rest, hydroponicPreset.waterContainers);
                AddRange(rest, hydroponicPreset.seeds);
                AddRange(rest, hydroponicPreset.produceDisplay);
                AddRange(rest, hydroponicPreset.tools);

                // count 是件数（没有堆叠，"一叠 12 块"这个形态不存在）。
                //
                // 早先这段一件一条：资产里写 count: 12 的 DNA 磁盘进游戏只剩 1 块，
                // 种子写 2 颗也只给 1 颗 —— 数值看着没错，是加载路径把它吃掉了。
                // 代价很具体：玩家抽一次特性就烧光了盘，操作台买了没法用。
                for (int i = 0; i < rest.Count; i++)
                {
                    LevelPreset.ItemPlacement p = rest[i];
                    int copies = LevelPreset.ResolveCount(p != null ? p.count : 1);

                    for (int k = 0; k < copies; k++)
                    {
                        GameItem data = LevelPreset.BuildItem(p);
                        if (data == null) break;   // id 建不出来，重试只会再失败一次
                        Place(anchor, data);
                    }
                }
                return;
            }

            // ── 挂关卡的配货单 ──
            //
            // 关键一条：**挂了配货单，缺组就等于空**，不再往下回落 initialItems。
            // 早先这里是 `setup != null` 才走预设、否则继续往下走，于是"这一关什么都不摆"
            // 根本表达不出来 —— 设了空预设，玩家看到的却是预制体锚点上那串旧清单
            // （1ml 滴管…检测器），而界面上没有任何地方说得出这东西是从哪来的。
            // 现在只要 levelPreset 非空，这个容器的最终内容就只有它说了算。
            if (levelPreset != null)
            {
                LevelPreset.ContainerSetup setup = levelPreset.Find(anchor.containerId);
                if (setup == null || setup.items == null) return;

                for (int i = 0; i < setup.items.Count; i++)
                {
                    LevelPreset.ItemPlacement p = setup.items[i];
                    // 没有堆叠：count 是件数，一件一条记录建一次。
                    int copies = LevelPreset.ResolveCount(p != null ? p.count : 1);

                    for (int k = 0; k < copies; k++)
                    {
                        GameItem data = LevelPreset.BuildItem(p);

                        if (data == null)
                        {
                            // 走到这儿说明有条 id 建不出来。校验器本该在编辑器里拦下来，
                            // 运行时还是留一条 —— 静默少一件是最难查的那种错。
                            Debug.LogWarning(
                                "[PSInventory] 关卡预设 \"" + levelPreset.levelName + "\" 的 " +
                                anchor.containerId + " 组里有一条建不出来（itemId=\"" +
                                (p != null ? p.itemId : "null") + "\"）。", levelPreset);
                            break;
                        }

                        Place(anchor, data);
                    }
                }
                return;
            }

            // ── 旧路径：锚点上的 string[] ──
            if (anchor.initialItems == null) return;

            for (int i = 0; i < anchor.initialItems.Length; i++)
            {
                ItemDefinition def = ItemDirectory.Get(anchor.initialItems[i]);
                if (def == null) continue;

                GameItem data = def.Create(1);
                if (data == null) continue;

                Place(anchor, data);
            }
        }

        private static void AddRange(System.Collections.Generic.List<LevelPreset.ItemPlacement> dest,
            System.Collections.Generic.List<LevelPreset.ItemPlacement> src)
        {
            if (src == null) return;
            dest.AddRange(src);
        }

        /// <summary>
        /// 数据 → 渲染：包一层 GameItemElement 才看得见，然后塞进容器。
        /// 放不进去的必须在这里销毁，原因见下。
        /// </summary>
        private void Place(InventoryWindow anchor, GameItem data)
        {
            var element = new GameItemElement(data);
            anchor.inventory.TryAcceptAll(element);

            // TryAcceptAll 放不进去时只是 break，不回传成败（GameInventory.cs:156）。
            // 而 GameItemElement 在构造时就把节点造好、挂到 tempRoot 下了，
            // 所以"没进容器"必须在这里清掉，否则节点会永久画在左上角，
            // 而且没有任何引用能再找回它。判据用 parentInventory：
            // 只要被 UncheckedAccept 收下，它就会被置成那个容器（GameGridInventory.cs:523）。
            //
            // 没有堆叠，所以落空只有一种情况：这一件根本没放下（格子不够 / 被容器规则拒了）。
            // 那是配置错误，不能悄悄吞掉，要报出来。
            if (element.parentInventory == null)
            {
                Debug.LogWarning(
                    "[PSInventory] \"" + element.defId +
                    "\" 没放进容器（窗口 \"" + anchor.name + "\"）。" +
                    "检查关卡预设 / initialItems 是不是写多了，或者格子不够。", anchor);
                element.Destroy();
            }
        }

        /// <summary>
        /// 两个窗口填了同一个 containerId 时，两边会各拿一份同样的内容。
        /// 从预设的角度看这是配置错误（每组只该被一扇窗消费），但它不会崩，
        /// 所以只警告。故意这么写（两个一样的箱子）也不是不行。
        /// </summary>
        private void WarnDuplicateContainerIds()
        {
            for (int i = 0; i < windows.Count; i++)
            {
                InventoryWindow a = windows[i];
                if (a == null || string.IsNullOrEmpty(a.containerId)) continue;

                for (int j = i + 1; j < windows.Count; j++)
                {
                    InventoryWindow b = windows[j];
                    if (b == null || a.containerId != b.containerId) continue;

                    Debug.LogWarning(
                        "[PSInventory] 两扇窗用了同一个 containerId \"" + a.containerId + "\"（\"" +
                        a.name + "\" 和 \"" + b.name + "\"），预设里那组内容会各灌一份。", b);
                }
            }
        }

        // ─────────── 场景脚手架 ───────────

        private Canvas EnsureCanvas()
        {
            // 只认「自己挂在某个 Canvas 下」这一种情况；
            // 不会去抢场景里别的 Canvas（工程里旧背包那套 UI 可能还在用）。
            Canvas existing = GetComponentInParent<Canvas>();
            if (existing != null)
            {
                EnsureEventSystem();
                if (existing.GetComponent<GraphicRaycaster>() == null) existing.gameObject.AddComponent<GraphicRaycaster>();
                ApplyPixelPerfectScale(existing);
                return existing;
            }

            var go = new GameObject("Canvas (PSInventory)", typeof(RectTransform));
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            // 和 prefab 里的参考分辨率保持一致，否则两条路径算出来的 k 不一样
            scaler.referenceResolution = new Vector2(960f, 540f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();
            EnsureEventSystem();
            ApplyPixelPerfectScale(c);
            return c;
        }

        // ─────────── 像素对齐 ───────────

        private CanvasScaler pixelScaler;
        private Vector2 pixelReference = new Vector2(960f, 540f);
        private int appliedPixelScale = -1;

        /// <summary>
        /// 整数倍缩放。
        /// 等比缩放（CanvasScaler.ScaleWithScreenSize）在 1366×768 上给出 1.422 这种倍率，
        /// 1px 的格线会被渲染成 1.4px —— 有的线粗有的线细，像素风直接毁掉。
        /// 所以改成 ConstantPixelSize + 自己算整数倍。
        /// </summary>
        private void ApplyPixelPerfectScale(Canvas target)
        {
            if (target == null) return;

            pixelScaler = target.GetComponent<CanvasScaler>();
            if (pixelScaler == null) pixelScaler = target.gameObject.AddComponent<CanvasScaler>();

            // 参考分辨率从「prefab 上已经配好的值」读，不在代码里再写死一份
            Vector2 reference = pixelScaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize
                ? pixelScaler.referenceResolution
                : new Vector2(960f, 540f);
            if (reference.x < 1f || reference.y < 1f) reference = new Vector2(960f, 540f);

            pixelScaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            pixelReference = reference;
            ApplyScale(ComputePixelScale(reference));
        }

        private int ComputePixelScale(Vector2 reference)
        {
            float fit = Mathf.Min(Screen.width / reference.x, Screen.height / reference.y);
            return Mathf.Max(Mathf.Max(1, minPixelScale), Mathf.FloorToInt(fit));
        }

        /// <summary>
        /// 把时间往前拨一天。给「下一个周期」按钮用。
        ///
        /// 顺序是<b>先跑机器、再记时间</b>。反过来也能跑，但那样"第 3 天"这一帧里
        /// 机器算的其实是第 2 天的产出 —— 面板上会看到日期先跳、产物后到。
        /// 先跑机器，玩家按下按钮看到的那一屏就是"这一天结算完了"的样子。
        ///
        /// 返回值 = 真产出东西的机器台数，用来给玩家一句"发生了什么"的反馈。
        /// 0 不代表出错：可能一台都没在跑，也可能机器停了 —— 那正是要让玩家看到的。
        /// </summary>
        public int AdvanceOneDay()
        {
            int produced = machineRunner != null ? machineRunner.AdvanceOneCycle(machineRoots) : 0;
            GameClock.AdvanceCycle();

            // 面板的进度条/状态字是每帧刷的，但按钮按下的这一刻可能还没到下一帧，
            // 手动推一次，玩家的点击和画面的变化才落在同一帧里。
            TickMachinePanels();
            if (filterPanel != null) filterPanel.Tick();

            return produced;
        }

        /// <summary>机器扫描的根（场景里所有背包锚点的容器）。只读给外部看，别拿去改。</summary>
        public IReadOnlyList<GameInventory> Roots { get { return machineRoots; } }

        private void Update()
        {
            // UISettings 在 Inspector 里被改过（Play 中也能改）→ 这一帧重刷
            if (UISettings.ConsumeDirty()) RefreshFromSettings();

            PollPixelScale();

            // 机器心跳。放这里而不是给每台机器挂组件：机器是数据（GameItem），
            // 不是场景对象；谁在跑由"它在不在容器里"决定，不在容器里的机器不该空转。
            if (machineRunner != null) machineRunner.Tick(machineRoots, Time.deltaTime);
            if (chemicalRunner != null) chemicalRunner.Tick(machineRoots, Time.deltaTime);

            // 面板的进度条和状态文字跟着走。面板是窗口层的视图，自己没有 Update。
            TickMachinePanels();
            if (filterPanel != null) filterPanel.Tick();

            // 读数单是"实时"的：容器里的液体在它眼前变了，数字就该跟着变。
            if (analysisWindow != null) analysisWindow.Tick();
        }

        /// <summary>
        /// 把所有开着的机器面板推一帧。开着几扇就推几扇 —— 关掉的那扇已经自己从列表里走了。
        ///
        /// 用倒序 for：万一某一扇在 Tick 里关掉了自己（比如机器被拿走），
        /// 正序会跳过紧接着的那一扇。
        /// </summary>
        private void TickMachinePanels()
        {
            for (int i = machinePanelList.Count - 1; i >= 0; i--)
            {
                MachinePanel panel = machinePanelList[i];
                if (panel == null) { machinePanelList.RemoveAt(i); continue; }
                panel.Tick();
            }
        }

        /// <summary>
        /// 面板被销毁（切场景 / 关掉界面）时把自己从"当前读数窗口"的位置上摘下来。
        ///
        /// 不摘的话，那个静态引用会一直指着一个属于旧场景的实例 —— 下次有人拿探针点容器，
        /// Request 会去开一扇挂在已经没了的世界里的窗。Close 由 CargoScreen 负责，
        /// 这里只管把引用断掉。
        /// </summary>
        private void OnDestroy()
        {
            AnalysisWindow.Unbind(analysisWindow);

            // 手册窗口不靠静态引用活着，但节点属于这个面板 —— 面板被销毁时留着它会是一扇
            // 挂在已销毁层级上的窗。Close 里会 Destroy，交给它收。
            if (guideWindow != null) guideWindow.Close();

            // 机器面板现在可能开着好几扇，一起收。不关的话那些窗口的节点会挂在
            // 已经没人管的层级上（切场景时看起来是"面板闪进新场景又消失"）。
            CloseMachinePanels();
        }

        private void PollPixelScale()
        {
            // 分辨率变了（改 Game 视图尺寸 / 全屏切换）才重算，平时只是一次比较
            if (pixelScaler == null) return;

            int k = ComputePixelScale(pixelReference);
            if (k == appliedPixelScale) return;

            ApplyScale(k);
        }

        /// <summary>
        /// 落一次整数倍，并把算式打进日志。
        ///
        /// 为什么值得打这一行：「界面怎么变小了 / 有一大圈黑边」这类问题，九成是
        /// 窗口客户区差了几十像素，floor 掉了一档 —— 1920×1049 的客户区算出来是 1.94，
        /// 取整就是 1，整个界面缩一半。有这行日志，看 Console 就能判，不用截图猜。
        /// 只在倍数变化时打，不会刷屏。
        /// </summary>
        private void ApplyScale(int k)
        {
            appliedPixelScale = k;
            if (pixelScaler != null) pixelScaler.scaleFactor = k;

            Debug.Log("[PSInventory] 画布整数倍 " + k + "×：屏幕 " + Screen.width + "×" + Screen.height +
                      " → 画布 " + (Screen.width / k) + "×" + (Screen.height / k) +
                      "（设计分辨率 " + pixelReference.x + "×" + pixelReference.y + "）");
        }

        /// <summary>
        /// 把 UISettings 的改动铺到已经长出来的 UI 上。
        ///
        /// 只有这一条刷新路径，不做「哪些字段变了」的细分判断 —— 一次全量重算的成本
        /// 是几十个节点的 sizeDelta 加一次格线重画，比维护一套脏分区的复杂度低得多，
        /// 而且不会出现「改了颜色结果尺寸没跟着更新」这种半截状态。
        /// </summary>
        public void RefreshFromSettings()
        {
            if (windows.Count == 0) return;   // 还没建过，不用刷
            if (dragHandler != null && dragHandler.isDragging)
            {
                // 拖拽中重排会把手里那件东西的位置算错，标记退回去下一帧再试
                UISettings.MarkDirty();
                return;
            }

            // 格线贴图是按 gridSize 画的九宫格边框，格宽变了必须重画
            if (RenderHandler.current != null) RenderHandler.current.RebuildSprites();

            for (int i = 0; i < windows.Count; i++) windows[i].RefreshLayout();

            PollPixelScale();
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null)
            {
                // 场景里已经有 EventSystem 了 —— 但它挂的可能是旧的 StandaloneInputModule。
                // 工程若设成「仅新输入」（Project Settings → Active Input Handling = Input System Package），
                // StandaloneInputModule 每帧都会抛 InvalidOperationException，整套 UI 收不到任何指针事件。
                RepairInputModule(EventSystem.current.gameObject);
                return;
            }

            var go = new GameObject("EventSystem", typeof(EventSystem));
            AttachInputModule(go);
        }

        private static void AttachInputModule(GameObject go)
        {
#if ENABLE_INPUT_SYSTEM
            var module = go.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            if (module == null) module = go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            module.enabled = true;
            // 没有指定 Actions 时模块会在 OnEnable 里自动补一套默认的，无需额外配置
#elif ENABLE_LEGACY_INPUT_MANAGER
            var module = go.GetComponent<StandaloneInputModule>();
            if (module == null) module = go.AddComponent<StandaloneInputModule>();
            module.enabled = true;
#else
            Debug.LogWarning("[PSInventory] 没有可用的输入模块，拖放不会响应。请检查 Active Input Handling。");
#endif
        }

        /// <summary>仅新输入时，把场景里遗留的旧输入模块换成新的。</summary>
        private static void RepairInputModule(GameObject go)
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            var legacy = go.GetComponent<StandaloneInputModule>();
            if (legacy != null)
            {
                legacy.enabled = false;
                Destroy(legacy);
                Debug.LogWarning("[PSInventory] 场景里的 EventSystem 用的是旧输入模块，已就地换成 InputSystemUIInputModule。");
            }
            AttachInputModule(go);
#endif
        }
    }
}
