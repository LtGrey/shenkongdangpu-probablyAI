using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 机器面板：双击一台机器，在窗口层弹一块属于这台机器的操作面板。
    ///
    /// 版式照原版机器窗口（MachineHelper.CreateMachineryWindow）来：
    ///  窗口 = 一排「栏」，栏与栏之间一根 1px 分隔线；
    ///  每一栏 = 一块栏板 + 顶部居中一块标签牌 + 凹陷的进气框，内容塞在进气框里。
    ///
    /// **栏里装的是真格子，不是一行字**（这一版照原版抄的）：
    /// 原版机器窗口的每一个槽位本身就是背包 —— 物品站在格子里，拖进去、看得见、还能再拖出来。
    /// 所以这里也不画文字描述，直接把 <see cref="MachineState"/> 里那几个容器元素挂进来：
    ///   · 进料 —— 固定 4×4 的自由网格（GameGridInventory），物品按自己的形状占格；
    ///   · 容器 / 馏出 —— 单格槽（GameSlotInventory），尺寸随里面的物品长。
    /// 面板不持有这些东西：容器属于机器，面板只是「把它摆出来」，关掉时摘下来寄存
    /// （<see cref="ParkSlots"/>）。所以关了面板再打开，格子里的东西还在。
    ///
    /// 面板不判断任何机器逻辑 —— 能不能启动、跑到第几秒、槽位里是什么，
    /// 全部问 <see cref="MachineJobs"/>。
    ///
    /// 原版把窗口**塞进物品里**（GameItem.SetContentWindow），每台机器建的时候就把窗口造好挂着。
    /// 这里没照搬那一层：窗口仍然"按需建、关掉就销毁"，只是**内容**（槽位）跟着机器活。
    /// </summary>
    public sealed class MachinePanel
    {
        // ─────────── 版式 ───────────
        // 分寸照原版 MachineryStyle，但字号我们比他大一档（原版正文 6px，我们 12px），
        // 所以留白跟着放大了一点，不然字会贴到框上。

        /// <summary>窗口内容区四周留白。</summary>
        private const int BodyPad = 6;

        /// <summary>栏板内边距（原版 PANEL_PAD = 4）。</summary>
        private const int PanelPad = 5;

        /// <summary>进气框内边距（原版 INTAKE_PAD = 4）。</summary>
        private const int IntakePad = 4;

        private const int LabelY = 4;
        private const int LabelH = 11;
        private const int LabelPadX = 6;

        /// <summary>标签牌下沿到进气框的间距。原版 CONTENT_Y = 18，我们标签牌矮一点，取 18 正好。</summary>
        private const int ContentY = 18;

        private const int SeparatorW = 1;

        /// <summary>分隔线上下各缩进多少。原版是底部缩 4（SEPARATOR_BOTTOM_PAD）。</summary>
        private const int SeparatorPad = 5;

        private const int CellGap = 5;
        private const int RowGap = 4;
        private const int TextHeight = 15;
        private const int ButtonHeight = 17;
        private const int ProgressHeight = 8;

        private const float FontSize = 12f;
        private const float CaptionSize = 11f;
        private const float LabelSize = 11f;

        // 各栏的内容宽度（进气框里那块）。进料与容器都是 4 格宽 = 64px。
        private const int InputCol = 64;
        private const int SlotCol = 64;
        private const int ControlCol = 100;
        private const int TempCol = 98;

        /// <summary>产出格那栏的宽度：6 格 × 16px。成型机是唯一有 6 宽网格的机器。</summary>
        private const int OutputCol = 96;

        /// <summary>水培机产出格那栏的宽度：5 格 × 16px。比成型机窄一格，别和 OutputCol 混用。</summary>
        private const int HydroOutputCol = MachineState.HydroOutputCols * 16;

        // 目标温度的默认区间。真正生效的数在加热器的能力块上（HeatingMachineTrait）——
        // 这里是"能力块没给"时的兜底，也是原版的数值：26 是原版减不动的下限，160 是 1 级机器的高温档。
        private const int FallbackMinTargetTemp = 26;
        private const int FallbackMaxTargetTemp = 160;
        private const int FallbackTempStep = 5;

        /// <summary>
        /// 温度条的颜色。整个面板里唯一一个不来自 UISettings 的颜色 ——
        /// 它不是主题色而是物理量的颜色（暖 = 热），跟着主题走反而会失真。
        /// </summary>
        private static readonly Color32 HeatFillColor = new Color32(216, 126, 74, 255);

        // 各栏底色。栏板比窗口底亮一档、进气框比栏板暗一档，
        // 明度一升一降就是"凸起的栏板 + 凹进去的进气框"，不用九宫格描边。
        private static Color32 PlateColor { get { return UISettings.cellBackground; } }
        private static Color32 FrameColor { get { return UISettings.cellBorder; } }
        private static Color32 IntakeColor { get { return UISettings.cellWall; } }
        private static Color32 LabelPlateColor { get { return UISettings.titleBarBackground; } }
        private static Color32 RuleColor { get { return UISettings.cellWall; } }

        private readonly ItemDragHandler dragHandler;

        private PixelWindow window;
        private TreeNodeRender body;
        private GameItem current;
        private int cascade;

        private readonly List<Column> columns = new List<Column>();

        /// <summary>正在建的栏。排版原语（NewNode / BeginRow …）都往它里面画。</summary>
        private Column col;

        private int bodyWidth;
        private int bodyHeight;

        /// <summary>控件改完状态后拿它刷自己（文字 / 选中底色 / 按钮标题）。</summary>
        private readonly List<Action> refreshers = new List<Action>();

        // 进度条与运行状态（只有会跑的机器才有）
        private TreeNodeRender progressFill;
        private int progressBarWidth;
        private TMP_Text progressLabel;
        private TMP_Text statusLabel;
        private TMP_Text startButtonLabel;

        /// <summary>上一次刷新的状态指纹。变了才刷值，没变就只动进度条宽度。</summary>
        private string lastSignature;

        /// <param name="dragHandler">
        /// 面板要把自己的槽位注册成拖放目标 —— 那是拖拽处理器的事，不是面板的。
        /// 传 null 时面板仍然能开，只是格子接不住东西（调试 / 纯截图用）。
        /// </param>
        public MachinePanel(ItemDragHandler dragHandler)
        {
            this.dragHandler = dragHandler;
        }

        public bool isOpen { get { return window != null && window.isVisible; } }

        /// <summary>当前面板显示的是哪台机器。没开就是 null。</summary>
        public GameItem machine { get { return current; } }

        /// <summary>
        /// 面板关掉之后通知一声。总装靠它把这一扇从"开着的那几扇"里删掉 ——
        /// 之前是单例，关不关无所谓；现在一台机器一扇窗，不删就会留下一个
        /// 引用着一扇已销毁窗口的对象，下次双击同一台机器还会拿它去 Toggle。
        /// 只在<b>真的关掉了</b>的时候触发一次（Close 是幂等的，见那里）。
        /// </summary>
        public Action<MachinePanel> onClosed;

        // ─────────── 入口 ───────────

        /// <summary>
        /// 是不是机器。判据是"定义上有没有机器能力块"，而不是 id 白名单或类型标签：
        /// 加一台新机器只要给它挂 trait，这里和 tick 那边都不用改一行。
        /// </summary>
        public static bool IsMachine(ItemDefinition def)
        {
            return def != null && def.HasTrait<MachineTrait>();
        }

        /// <summary>
        /// 开一扇面板。<paramref name="cascade"/> 只是"这是第几扇开着的窗"，用来错位摆放 ——
        /// 它不影响内容，同一台机器永远长得一样。
        /// </summary>
        public void Open(GameItem item, int cascade = 0)
        {
            if (item == null) return;

            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null)
            {
                Debug.LogWarning("[PSInventory] 机器面板打不开：RenderHandler / windowRoot 还没就绪。");
                return;
            }

            // 同一个实例只服务一台机器，正常路径下这里已经是关着的；留着是为了自愈
            // （上一次 Close 半路抛了之类），Close 本身幂等。
            Close();
            current = item;
            this.cascade = cascade;

            window = new PixelWindow(item.GetDisplayName(), true);
            window.titleCentered = true;
            window.showCloseButton = true;
            // 叉和面板自己共用一个收尾入口：面板必须把 window 引用一起清掉，
            // 否则下一帧 Tick 会拿着一扇已经没了窗的 null 引用继续跑。
            window.onClose = Close;

            body = window.inner;

            columns.Clear();
            col = null;
            bodyWidth = 0;
            bodyHeight = 0;
            refreshers.Clear();
            progressFill = null;
            progressLabel = null;
            statusLabel = null;
            startButtonLabel = null;
            lastSignature = null;

            // EnsureState 保证槽位已经长出来了（哪种机器有哪几个格子由它决定）
            MachineState state = MachineJobs.EnsureState(item);
            if (state == null)
            {
                Debug.LogWarning("[PSInventory] \"" + item.defId + "\" 没有机器能力块，面板是空的。");
                return;
            }

            BuildColumns(item, state);
            LayoutColumns();

            window.ResizePixels(bodyWidth, bodyHeight + UISettings.titleHeight);

            PlaceWindow();
            HookSlots(state);
            Refresh();
            window.ToFront();
        }

        public void Close()
        {
            // 幂等：没开着就什么都不做。重复调用有两处来源 ——
            // window.onClose（点叉）、以及总装关背包时统一收（CloseAll）。
            // 不挡的话第二次会走进下面的 ParkSlots，把已经搬回货舱的瓶子再搬一遍。
            if (window == null && current == null) return;

            PixelWindow w = window;
            GameItem owner = current;
            MachineState state = owner != null ? MachineJobs.StateOf(owner) : null;

            window = null;
            body = null;
            current = null;
            col = null;
            progressFill = null;
            progressLabel = null;
            statusLabel = null;
            startButtonLabel = null;
            columns.Clear();
            refreshers.Clear();

            // 顺序不能反：先把槽位从"候选落点"和窗口里摘出来，再销毁窗口。
            // 反了的话，槽位的节点会跟着窗口一起被销毁 —— 机器里的东西就没了。
            UnhookSlots(state);
            ParkSlots(owner, state);

            // 先断开引用再销毁：Destroy 之后 onClose 若还指回来，会再进一次 Close，
            // 那时 window 已经是 null，直接空转退出，不会递归。
            if (w != null) w.Destroy();

            Action<MachinePanel> cb = onClosed;
            if (cb != null) cb(this);
        }

        /// <summary>
        /// 每帧由 InventoryPanel 调。只做两件事：推进步条、状态变了就刷值。
        ///
        /// 面板不是 MonoBehaviour —— 它是一段"窗口 + 控件"的视图代码，
        /// 没有 Update 可挂。挂上去反而要多一个会在切换场景时偷偷活下来的组件，
        /// 由持有它的背包总装统一驱动更干净。
        /// </summary>
        public void Tick()
        {
            if (window == null || current == null) return;

            MachineState state = MachineJobs.StateOf(current);
            if (state == null) return;

            if (progressFill != null && progressFill.rectTransform != null)
            {
                SetFill(progressFill, progressBarWidth, state.progress);
            }

            if (progressLabel != null)
            {
                progressLabel.text = state.running
                    ? "运行中 " + Mathf.FloorToInt(Mathf.Clamp01(state.progress) * 100f) + "%"
                    : "停止";
            }

            string signature = Signature(state);
            if (signature == lastSignature) return;

            lastSignature = signature;
            Refresh();
        }

        /// <summary>
        /// 状态指纹。用字符串比较虽然土，但它是这里最不容易出错的做法：
        /// 槽位换人、进料件数变、液量变、开停变 —— 任何一条都该刷，
        /// 逐字段写比较一定会漏掉某一条，然后表现为"数据变了但面板没动"。
        /// </summary>
        private static string Signature(MachineState state)
        {
            if (state == null) return "";
            return (state.container != null ? state.container.defId + LiquidSystem.TotalUl(state.container) : "-") + "|" +
                   (state.distillate != null ? state.distillate.defId + LiquidSystem.TotalUl(state.distillate) : "-") + "|" +
                   state.inputCount + "|" +
                   // 温度取整再比：加热器每秒涨零点几到几度，按浮点比会每帧都算"变了"
                   Mathf.RoundToInt(LiquidSystem.TemperatureOf(state.container)) + "|" +
                   SeedSignature(state) + "|" +
                   DiskSignature(state) + "|" +
                   state.harvested.Count + "|" +
                   (state.running ? "1" : "0") + "|" +
                   state.mode + "|" +
                   state.targetTempC;
        }

        /// <summary>
        /// 操作台那两个磁盘槽和操作进度。
        ///
        /// 磁盘写没写、剩几次、正在跑第几个周期 —— 这几样都不在 <see cref="SeedSignature"/> 里，
        /// 不单独算进指纹的话，抽离成功那一刻盘变了、面板却还画着旧读数。
        /// </summary>
        private static string DiskSignature(MachineState state)
        {
            if (state == null) return "-";

            string inDisk = state.disk != null ? state.disk.defId + DnaDisk.Describe(state.disk) : "-";
            string outDisk = state.diskOutput != null ? state.diskOutput.defId + DnaDisk.Describe(state.diskOutput) : "-";

            return inDisk + "|" + outDisk + "|" +
                   state.dnaOperation + "|" + state.dnaTraitId + "|" +
                   state.dnaPickTraitId + "|" +
                   (MachineJobs.lastDnaResult ?? "-");
        }

        /// <summary>
        /// 种子那一格的变化。
        ///
        /// 水培机在跑的时候，真正在动的就是这几个数 —— 不把它们算进指纹，
        /// 面板上的"进度 x/y、健康 z%"会永远停在打开面板那一刻，
        /// 看上去像"机器在跑但植株不长"。这条正是 <see cref="Signature"/> 注释里
        /// 警告过的"加了新字段忘了加指纹"。
        /// </summary>
        private static string SeedSignature(MachineState state)
        {
            GameItem seed = state.seed;
            if (seed == null) return "-";

            GrowthState g = seed.GetState<GrowthState>();
            if (g == null) return seed.defId;

            return seed.defId + ":" + g.plantId + ":" + g.progress + "/" + g.requiredProgress +
                   ":" + g.health + ":" + (g.growing ? "1" : "0") +
                   // 特性与热量也要进指纹：操作台改完基因，种子本身没换、进度也没动，
                   // 只有这两样变了 —— 漏掉的话面板上那行"特性：…"会一直是改造前的。
                   ":" + PlantGenetics.DescribeTraits(g) + ":" + g.geneticHeat;
        }

        /// <summary>多开时的错位步长。够让下一扇的标题栏（和那个叉）露出来，又不至于跑出屏幕。</summary>
        private const int CascadeStep = 18;

        /// <summary>
        /// 放在窗口层中间偏上。不用 PixelWindow.Center()：那个方法是按另一种锚点摆放算的，
        /// 在这里会把窗口推到画布外。
        ///
        /// <b>多开要靠错位区分</b>：第 0 扇居中偏上，之后每多一扇就往右下挪 18px。
        /// 不错位的话，第二扇正好严丝合缝压在第一个上面 —— 玩家会以为"机器被替换掉了"，
        /// 而其实两扇都在，只是下面那扇一点边都没露。
        ///
        /// 挪完还要夹回画布：摞到第五六扇时会顶到右下角，不夹就直接出去了。
        /// </summary>
        private void PlaceWindow()
        {
            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null || window == null) return;

            Rect area = rh.windowRoot.rectTransform.rect;

            int shift = cascade * CascadeStep;
            float x = Mathf.Round(area.xMin + (area.width - window.widthPixels) * 0.5f) + shift;
            float y = Mathf.Round(area.yMax - 96f) - shift;

            float maxX = area.xMax - window.widthPixels - 4f;
            float minY = area.yMin + window.heightPixels + 4f;

            x = Mathf.Clamp(x, area.xMin + 4f, Mathf.Max(area.xMin + 4f, maxX));
            y = Mathf.Clamp(y, Mathf.Min(minY, area.yMax - 4f), area.yMax - 4f);

            window.SetPosition(x, y);
        }

        // ─────────── 槽位的挂载 / 注册 ───────────

        private void HookSlots(MachineState state)
        {
            if (dragHandler == null || state == null) return;
            foreach (GameInventory slot in state.slots)
            {
                dragHandler.HookInventory(slot);
            }
        }

        private void UnhookSlots(MachineState state)
        {
            if (dragHandler == null || state == null) return;
            foreach (GameInventory slot in state.slots)
            {
                dragHandler.UnhookInventory(slot);
            }
        }

        /// <summary>
        /// 把槽位的节点寄存在机器身上（关掉，但不销毁）。
        ///
        /// 为什么要寄存而不是让它们跟着窗口一起销毁：窗口是"用一次建一次"的，
        /// 槽位是"机器从生到死只有一套"的。挂在机器自己的节点下面，机器的生命周期
        /// 就顺带管住了它们 —— 机器被销毁，寄存的节点一起没；机器还在，下次开面板
        /// 挂回新窗口里，里面的东西原样还在。
        /// </summary>
        private void ParkSlots(GameItem owner, MachineState state)
        {
            if (state == null) return;

            var rh = RenderHandler.current;
            var element = owner as GameItemElement;
            TreeNodeRender home = element != null ? element.handler : null;
            if (home == null && rh != null) home = rh.tempRoot;

            foreach (GameInventory slot in state.slots)
            {
                var pixel = slot as PixelElement;
                if (pixel == null || pixel.handler == null) continue;

                if (home != null) pixel.handler.SetParent(home);
                pixel.handler.gameObject.SetActive(false);
            }
        }

        // ─────────── 各机器的栏 ───────────

        private void BuildColumns(GameItem item, MachineState state)
        {
            MachineTrait trait = MachineJobs.TraitOf(item);
            MachineKind kind = trait != null ? trait.kind : MachineKind.Blender;

            switch (kind)
            {
                case MachineKind.Blender: BuildBlender(item, state); break;
                case MachineKind.Evaporator: BuildEvaporator(item, state); break;
                case MachineKind.Heater: BuildHeater(item, state); break;
                case MachineKind.ChemFinisher: BuildChemFinisher(item, state); break;
                case MachineKind.Hydroponic: BuildHydroponic(item, state); break;
                case MachineKind.DnaManipulator: BuildDnaManipulator(item, state); break;
                case MachineKind.WaterPurifier: BuildPurifier(item, state); break;
                default: AddColumn("机器", SlotCol, delegate { AddNote("这台机器还没有面板内容。"); }); break;
            }
        }

        // ── 研磨机 ──

        private void BuildBlender(GameItem item, MachineState state)
        {
            AddColumn("进料", InputCol, delegate
            {
                // 进料是固定 4×4 的自由网格：物品在里面按自己的形状占格，格数不会变。
                AttachElement(state.inputGrid);

                BeginRow();
                TMP_Text count = AddLine("0 件", Dim(UISettings.textColor), CaptionSize, false);
                if (count != null)
                {
                    refreshers.Add(delegate
                    {
                        count.text = state.inputCount + " 件";
                    });
                }

                AddGap(2);
                // 损耗随化学模组数变（35/20/10/5%），而模组可以中途插拔，
                // 所以这行走 refresher 动态刷，不写死 —— 见 MachineJobs.BlendLoss。
                TMP_Text loss = AddLine("", Dim(UISettings.textColor), CaptionSize, false);
                if (loss != null)
                {
                    refreshers.Add(delegate
                    {
                        loss.text = "损耗 " + Mathf.RoundToInt(
                            MachineJobs.BlendLoss(MachineJobs.SummarizeModules(state).chemCount)) + "%";
                    });
                }
            });

            AddContainerColumn("容器", state);

            AddModuleColumn(state);

            // 研磨机没有进度条：按一下就把料吃完（见 MachineJobs.TryStart），
            // 中间不存在"磨到一半"的状态，画一根永远停在 0 的条只会误导人。
            AddControlColumn(item, state, null, false);
        }

        // ── 蒸发机 ──

        private void BuildEvaporator(GameItem item, MachineState state)
        {
            AddContainerColumn("容器", state);
            AddSlotColumn("馏出", state.distillateSlot, delegate { return state.distillate; }, "拖瓶子进格子");

            // 电池栏。原版这台机器没有可见的电源槽 —— 它只认 POWER_SOURCE_ITEM_TAG，
            // 电源在"设备"那一侧。我们把它搬到面板上，因为它现在是**会被耗掉**的东西：
            // 玩家必须看得见还剩几格，才知道下一次按开始会不会白按。
            // 那一行字由 MachineJobs.DescribeItem 给（"能量电池　6/8 周期"）。
            AddSlotColumn("电池", state.powerSlot, delegate { return state.powerCell; }, "拖一块能量电池进格子");

            AddControlColumn(item, state, "每周期抽走 " + (UlPerCycle(item) / 1000) + "ml 可挥发组分。跑一周期耗一格电。");
        }

        // ── 加热器 ──
        //
        // 加热器没有「开始」键。档位一拨就在烧 —— 原版炉子上也只有旋钮，没有开关
        // （MachineHeatingPlate 的 onOneSecondItemFunc 每秒自己看档位和容器，不看任何 running）。
        // 所以这里只有三栏：容器、旋钮、温度。第三栏是这次补上的东西 ——
        // 以前面板只写"目标 99°C"，而真正在变的是容器里的水温，玩家看不到。

        private void BuildHeater(GameItem item, MachineState state)
        {
            HeatingMachineTrait trait = HeaterTrait(item);
            int minTemp = trait != null ? trait.minTargetTempC : FallbackMinTargetTemp;
            int maxTemp = trait != null ? trait.maxTargetTempC : FallbackMaxTargetTemp;
            int step = trait != null ? Mathf.Max(1, trait.tempStepC) : FallbackTempStep;

            AddContainerColumn("容器", state);

            AddColumn("旋钮", TempCol, delegate
            {
                BeginRow();
                AddButton("-", 18, delegate
                {
                    state.targetTempC = Mathf.Clamp(state.targetTempC - step, minTemp, maxTemp);
                    Refresh();
                });
                TMP_Text readout = AddReadout(52);
                AddButton("+", 18, delegate
                {
                    state.targetTempC = Mathf.Clamp(state.targetTempC + step, minTemp, maxTemp);
                    Refresh();
                });

                if (readout != null) refreshers.Add(delegate { readout.text = state.targetTempC + "°C"; });

                AddGap(4);
                AddChoice(new[] { "关闭", "保温", "加热" }, 29,
                          delegate { return state.mode; },
                          delegate (int i) { state.mode = i; });
            });

            AddColumn("温度", TempCol, delegate
            {
                TMP_Text now = AddLine(string.Empty, UISettings.textColor, FontSize, false);

                int fillWidth;
                TreeNodeRender fill = AddBar(TempCol, HeatFillColor, out fillWidth);

                TMP_Text hint = AddFixedLines(string.Empty, Dim(UISettings.textColor), CaptionSize, 3);

                if (now != null && hint != null)
                {
                    refreshers.Add(delegate
                    {
                        GameItem container = state.container;
                        int target = state.targetTempC;
                        float temp = LiquidSystem.TemperatureOf(container);

                        // "20 → 99°C"：左边是会变的那个数，右边是它要去的地方。
                        now.text = Mathf.RoundToInt(temp) + " → " + target + "°C";
                        now.color = temp >= target - 0.5f ? UISettings.validHighlight : UISettings.textColor;

                        // 温度条 = 当前 / 目标。不是"进度"，因为保温会一直停在 100%。
                        SetFill(fill, fillWidth, target > 0 ? temp / target : 0f);

                        hint.text = HeatHint(state, container, temp);
                        hint.color = Dim(UISettings.textColor);
                    });
                }
            });
        }

        /// <summary>温度栏底下那句"现在为什么不动 / 正在干什么"。比 BlockedReason 更细一层。</summary>
        private static string HeatHint(MachineState state, GameItem container, float temp)
        {
            if (container == null) return "没有容器。拖一瓶到左边的格子。";
            if (LiquidSystem.IsEmpty(container)) return "容器是空的，烧不热。";

            // 断火就是断火 —— 高于常温时它正在自己凉，得让玩家知道"这个数会动"。
            // 原来这里只有一句"拨到保温或加热"，看不出温度正在往下走。
            if (state.mode <= 0)
            {
                return temp > LiquidContainerState.RoomTempC + 0.5f
                    ? "已断火，正在自然降温。"
                    : "旋钮在「关闭」档，拨到保温或加热。";
            }

            // 火往上推、凉往下走。把目标调低到当前温度以下时，火推不动了，
            // 于是交给自然降温 —— 一路凉到目标就自动转保温。这句要说出来，
            // 不然玩家不知道"调低旋钮"这个动作真的在做事情。
            if (temp > state.targetTempC + 0.5f) return "目标比当前低，正在自然降温。";
            if (temp >= state.targetTempC - 0.5f) return "已到目标温度，正在保温。";

            return "每秒向目标推一步，越接近越慢（保底 1°C）。";
        }

        // ── 水培机 ──

        /// <summary>
        /// 水培机的三栏：水槽（复用容器槽）、种子槽、控制 + 收获清单。
        /// 用 AddSlotColumn 挂真槽位节点，文字只显示读数 —— 和其他机器的栏一个拼法。
        /// </summary>
        private void BuildHydroponic(GameItem item, MachineState state)
        {
            // 电池栏放最左，和原版列序一致（COL_BATTERY = 0）。
            // 水培是连续运转的机器，没电就不长 —— 电比水更该先看见。
            if (state.powerSlot != null)
                AddSlotColumn("电池", state.powerSlot, delegate { return state.powerCell; }, "拖一块能量电池进格子");

            AddContainerColumn("水槽", state);

            AddSlotColumn("种子", state.seedSlot, delegate { return state.seed; }, "拖种子进格子");

            AddModuleColumn(state);

            AddColumn("生长", ControlCol, delegate
            {
                TMP_Text detail = AddFixedLines("—", UISettings.textColor, CaptionSize, 4);
                AddGap(2);
                // 4 行：特性行 + 生效行 + 回种/多年生那两行都可能折行，3 行装不下会被截。
                TMP_Text genetic = AddFixedLines("", Dim(UISettings.textColor), CaptionSize, 4);

                refreshers.Add(delegate
                {
                    GameItem seed = state.seed;
                    GrowthState g = seed != null ? seed.GetState<GrowthState>() : null;
                    if (g == null)
                    {
                        if (detail != null) detail.text = "放一颗种子开始。";
                        if (genetic != null) genetic.text = "";
                        return;
                    }
                    PlantDef def = PlantTable.Get(g.plantId);
                    string name = def != null ? def.displayName : g.plantId;
                    if (detail != null)
                    {
                        string line = name + " 进度 " + g.progress + "/" + g.requiredProgress
                                    + "，健康 " + (g.health / (float)GrowthState.HealthScale).ToString("0.#") + "%"
                                    + (g.growing ? "" : "（已结束）");

                        // 只在"正在长、而且真的掉了血"时才提归因。
                        // 健康的植株不需要每个周期都被告知一次"你没掉血"——
                        // 那行字一出现就意味着有事要处理。
                        int hurt = GrowthDamage.Total(g.cycleDamage);
                        if (g.growing && hurt > 0)
                        {
                            line += "\n本周期 −" + hurt + "：" + GrowthDamage.Describe(g.cycleDamage);
                        }

                        // 多年生收完不会自己走（一年生收完会自动清槽，见 GrowthEngine.Harvest）。
                        // 不写这一行，玩家收完第一茬就会盯着满进度条等第二茬，
                        // 或者以为机器卡住了 —— 而它其实在正常复果，只是没被告知。
                        if (g.growing && GrowthEngine.IsPerennial(def, g))
                        {
                            line += "\n多年生，收完继续结果 · 想清掉就用斧头砍";
                        }

                        detail.text = line;
                    }

                    // 特性是"这一株"和"同种作物的另一株"唯一的差别，不写出来
                    // 玩家根本不知道自己在改什么。回种份数只报**期望乘数**不报实际颗数：
                    // SeedCopies 会掷骰子，放在每帧刷新的阅读器里会一闪一闪地变。
                    if (genetic != null)
                    {
                        string traits = PlantGenetics.DescribeTraits(g);
                        genetic.text = traits.Length > 0 ? "特性：" + traits : "特性：天生（无改造）";

                        // "生效"行是特性有没有真进计算的证据：它读的是
                        // PlantGenetics.GetStatMultiplier —— 生长引擎自己用的那个函数。
                        // 写了特性而这行空着，就说明没接上；数字变了，就说明真的在算。
                        string active = PlantGenetics.DescribeActiveEffects(g);
                        if (active.Length > 0) genetic.text += "\n生效：" + active;

                        if (def != null && def.returnsSeeds)
                        {
                            genetic.text += "\n回种 ×" + PlantGenetics.SeedYield(g).ToString("0.##");
                        }
                    }
                });
            });

            // 不画进度条：按一次就把这一茬结到跑不动（见 MachineJobs.RunHydroponicToResult）,
            // 面板上没有"正在长 43%"这个状态，条永远停在 0 只会误导人。
            AddControlColumn(item, state,
                "水槽倒水、种子入槽后按培育：一次把这一茬长完，停在熟 / 没水 / 没电 / 产出格满。",
                false);

            // 产出格。以前这里只是一行「已收获 N 件」的字 —— 产物记在 harvested 列表里，
            // 玩家没有地方把它拿出来。现在收获物是真实 GameItem、落在格子里，和成型机同一套。
            //
            // 仍然显示 harvested 的件数，但改叫「历史」：那一串 id 现在是流水，
            // 不是"东西还在这儿"。两者不一致时（玩家把产物拿走了）能一眼看出来。
            AddColumn("产出", HydroOutputCol, delegate
            {
                AttachElement(state.outputGrid);

                BeginRow();
                TMP_Text count = AddLine("0 件", Dim(UISettings.textColor), CaptionSize, false);
                if (count != null)
                {
                    refreshers.Add(delegate { count.text = state.outputCount + " 件"; });
                }

                AddGap(2);
                AddNote(MachineState.HydroOutputCols + "×" + MachineState.HydroOutputRows + "，自己拿走");

                BeginRow();
                TMP_Text history = AddLine("", Dim(UISettings.textColor), CaptionSize, false);
                if (history != null)
                {
                    refreshers.Add(delegate
                    {
                        int n = state.harvested != null ? state.harvested.Count : 0;
                        history.text = n > 0 ? "累计收获 " + n + " 件" : "还没有收过";
                    });
                }
            });
        }

        // ── DNA 操作台 ──
        //
        // 五栏：种子、写入盘、抽取盘、计划、控制。
        //
        // 为什么"计划"要单独一栏，而不是像别的机器那样把话都塞进控制栏的状态行：
        // 这台机器的操作有**明确的内容**（写哪条特性、抽哪条、要多久、成功率多少），
        // 而控制栏那行字只回答"现在能不能按"。把"这一次会做什么"和"能不能做"混在一起，
        // 玩家按下开始前根本不知道自己签的是什么。

        private void BuildDnaManipulator(GameItem item, MachineState state)
        {
            AddSlotColumn("种子", state.seedSlot, delegate { return state.seed; }, "拖种子进格子");
            AddSlotColumn("写入盘", state.diskSlot, delegate { return state.disk; }, "拖写好的盘进格子");
            AddSlotColumn("抽取盘", state.diskOutputSlot, delegate { return state.diskOutput; }, "拖空白盘进格子");

            AddModuleColumn(state);

            AddColumn("计划", TempCol, delegate
            {
                TMP_Text plan = AddFixedLines("—", UISettings.textColor, CaptionSize, 5);

                AddGap(3);
                ButtonRef pick = AddButton("抽取：随机", TempCol, delegate
                {
                    MachineJobs.CycleDnaPick(item);
                    lastSignature = null;
                    Refresh();
                });

                if (plan == null || pick.label == null) return;

                refreshers.Add(delegate
                {
                    // 指定抽取是精度模组买来的能力：没插精度模组时选择器不生效
                    // （PlanDna 会忽略 dnaPickTraitId），按钮上直接说清，免得玩家
                    // 拧了半天选择器以为机器坏掉了。
                    MachineJobs.ModuleSummary mods = MachineJobs.SummarizeModules(state);
                    pick.label.text = mods.hasPrecision
                        ? "抽取：" + MachineJobs.DescribeDnaPick(state)
                        : "抽取：随机（需精度模组）";

                    GameItem seed = state.seed;
                    GrowthState g = seed != null ? seed.GetState<GrowthState>() : null;
                    if (g == null)
                    {
                        plan.text = "放一颗种子开始。";
                        plan.color = Dim(UISettings.textColor);
                        return;
                    }

                    PlantDef def = PlantTable.Get(g.plantId);
                    int heat = g.geneticHeat;
                    int complexity = PlantGenetics.GetEffectiveComplexity(g, def);

                    MachineJobs.DnaPlan p = MachineJobs.PlanDna(item);
                    if (p.blocked != null)
                    {
                        plan.text = p.blocked + "。";
                        plan.color = UISettings.invalidHighlight;
                        return;
                    }

                    // 空白盘时目标是当场随机的 —— 这里不写具体名字。
                    // 写了的话每帧重算一次 PlanDna 就会是另一个特性，看起来像抽奖结果在闪。
                    string target;
                    if (p.operation == MachineJobs.DnaOperationKind.Apply)
                    {
                        target = "写入 " + (p.trait != null ? p.trait.displayName : "?");
                    }
                    else
                    {
                        bool random = DnaDisk.TraitOf(state.diskOutput) == null;
                        target = random ? "抽取（随机一条）"
                                        : "抽取 " + (p.trait != null ? p.trait.displayName : "?");
                    }

                    // 不写"要跑多少周期"：这台机器按一次就结算，周期数是个不起作用的数字，
                    // 摆出来只会让人以为要等。报的是"按下去掷的是几成"。
                    plan.text = target + "\n"
                              + "成功率 " + p.chance + "%\n"
                              + "复杂度 " + complexity + (heat > 0 ? "（含发热 " + heat + "）" : "");

                    // 稳定器状态只对抽离有意义，也是原版 tooltip 那两条
                    //（TargetKept / TargetDestroyed）的对位：插了稳定器 → 目标保留；
                    // 没插 → 这一次抽离无论成败都会销毁种子，必须提前亮红。
                    if (p.operation == MachineJobs.DnaOperationKind.Extract)
                    {
                        bool kept = mods.hasStabilizer;
                        plan.text += kept ? "\n目标保留" : "\n目标将被销毁（需稳定器模组）";
                    }

                    // 上一次的结果挂在最后一行。操作台改完是悄悄改数值的，
                    // 不说一句的话"失败"和"成功但我没看出来"长得一样。
                    if (!string.IsNullOrEmpty(MachineJobs.lastDnaResult))
                    {
                        plan.text += "\n" + MachineJobs.lastDnaResult;
                    }

                    plan.color = UISettings.textColor;
                });
            });

            // 没有进度条：按一次就把这一次做完，和研磨机/成型机一个形状。
            AddControlColumn(item, state,
                "按一次就完成。改造后种子发热，越改越难；回种会清零。", false);
        }

        // ── 净水器 ──

        /// <summary>
        /// 净水器的四栏：电池、容器（要净的那瓶）、模组、控制 + 读数。
        ///
        /// 控制栏多两行常驻读数：<b>纯度上限</b>（品质模组抬它，玩家要知道这台机器
        /// 顶到哪儿）和<b>上一周期除杂</b>（这台机器每周期都在悄悄干活，
        /// 不报数的话"跑了几周期有没有效果"只能靠尝）。
        /// </summary>
        private void BuildPurifier(GameItem item, MachineState state)
        {
            AddSlotColumn("电池", state.powerSlot, delegate { return state.powerCell; }, "拖一块能量电池进格子");
            AddContainerColumn("容器", state);
            AddModuleColumn(state);

            AddControlColumn(item, state, "每周期按颗粒大小除杂、补回水。矿物最后才动。");

            AddColumn("读数", ControlCol, delegate
            {
                TMP_Text cap = AddFixedLines("—", UISettings.textColor, CaptionSize, 3);
                AddGap(2);
                TMP_Text removed = AddLine("", Dim(UISettings.textColor), CaptionSize, false);

                refreshers.Add(delegate
                {
                    MachineJobs.ModuleSummary mods = MachineJobs.SummarizeModules(state);
                    int quality = MachineJobs.AdjustedQuality(mods, MachineJobs.PurifierQualityRatio);
                    int capValue = MachineJobs.PurifierMaxPurityCap(quality);
                    if (cap != null)
                    {
                        cap.text = "纯度上限 " + (capValue / 100.0).ToString("0.##") + "%";
                    }
                    if (removed != null)
                    {
                        removed.text = MachineJobs.lastPurifierRemoved > 0
                            ? "上一周期除杂 " + (MachineJobs.lastPurifierRemoved / 1000.0).ToString("0.#") + " ml"
                            : "还没有除过东西";
                    }
                });
            });
        }

        // ── 化学品提取机 ──

        private void BuildChemFinisher(GameItem item, MachineState state)
        {
            // 灌注槽 = 那瓶等着成型的液体。原版叫 container slot，面板上写「灌注」。
            AddContainerColumn("灌注", state);

            // 产出格：6×4。产物落在这儿，玩家自己搬走 —— 原版就是这个布局，不是自动进背包。
            AddColumn("产出", OutputCol, delegate
            {
                AttachElement(state.outputGrid);

                BeginRow();
                TMP_Text count = AddLine("0 件", Dim(UISettings.textColor), CaptionSize, false);
                if (count != null)
                {
                    refreshers.Add(delegate { count.text = state.outputCount + " 件"; });
                }

                AddGap(2);
                AddNote("6×4，自己拿走");
            });

            // 配方：必须自己选（原版也是），选不选由玩家决定，机器不替他猜。
            AddColumn("配方", ControlCol, delegate
            {
                IReadOnlyList<ChemProcedure> all = ChemProcedureDirectory.All;
                string[] names = new string[all.Count + 1];
                names[0] = "未选";
                for (int i = 0; i < all.Count; i++)
                {
                    names[i + 1] = all[i] != null ? all[i].displayName : "?";
                }

                AddChoice(names, 29,
                          delegate
                          {
                              if (string.IsNullOrEmpty(state.selectedProcedureId)) return 0;
                              for (int i = 0; i < all.Count; i++)
                              {
                                  if (all[i] != null && all[i].id == state.selectedProcedureId) return i + 1;
                              }
                              return 0;
                          },
                          delegate (int index)
                          {
                              state.selectedProcedureId = index <= 0 ? "" : all[index - 1].id;
                              Refresh();
                          });

                AddGap(4);
                TMP_Text detail = AddFixedLines("先选一条配方。", Dim(UISettings.textColor), CaptionSize, 5);
                if (detail != null)
                {
                    refreshers.Add(delegate
                    {
                        ChemProcedure p = ChemProcedureDirectory.Get(state.selectedProcedureId);
                        if (p == null)
                        {
                            detail.text = "先选一条配方。";
                            return;
                        }

                        // 产物名走物品表，别直接甩 productItemId —— 玩家看到的应该是
                        // "芬太片"，不是 "fanta_pill"。
                        ItemDefinition product = ItemDirectory.Get(p.productItemId);
                        string productName = product != null && !string.IsNullOrEmpty(product.displayName)
                            ? product.displayName
                            : p.productItemId;

                        detail.text = "需 " + (p.requiredVolumeUl / 1000f).ToString("0.###") + "ml" +
                                      (p.requireDry ? " · 要干透" : " · 不用干透") + "\n" +
                                      "产物 " + productName;
                    });
                }
            });

            // 成型是"按一次出一次"，没有周期进度条。
            AddControlColumn(item, state, "破旧机器会掺入 12% 污染物（掺杂质等纯度系统接入后才生效）。", false);
        }

        // ── 通用栏 ──

        /// <summary>主容器栏 = 单格槽 + 一行读数。蒸发机和加热器也用它。</summary>
        private void AddContainerColumn(string caption, MachineState state)
        {
            AddSlotColumn(caption, state.containerSlot, delegate { return state.container; }, "拖瓶子进格子");
        }

        /// <summary>
        /// 模组栏：<see cref="MachineState.ModuleCols"/>×<see cref="MachineState.ModuleRows"/>
        /// 的自由网格 + 一行"实际生效了什么"的说明。
        /// 研磨 / 水培 / DNA 三台机器共用 —— 收什么模组由机器种类卡
        /// （MachineJobs.AcceptsModuleSlot），插了之后怎么生效是周期里的事。
        /// 说明行走 <see cref="MachineJobs.DescribeModules"/>：三轴合计、损耗档位、
        /// 产量目标、稳定器/过滤器/精度，插什么报什么；空着就不画那行字。
        /// </summary>
        private void AddModuleColumn(MachineState state)
        {
            // 栏宽跟着格数走，别再写死 32 —— 改格数时忘了改这里，模组格会被栏框裁掉一截，
            // 表现是"右边那一列放不进去"，看着像拖拽坏了。
            AddColumn("模组", MachineState.ModuleCols * 16, delegate
            {
                if (state.moduleGrid == null)
                {
                    AddNote("这台机器没有模组槽。");
                    return;
                }

                AttachElement(state.moduleGrid);

                BeginRow();
                TMP_Text count = AddLine("0 件", Dim(UISettings.textColor), CaptionSize, false);
                TMP_Text effect = AddLine("", Dim(UISettings.textColor), CaptionSize, false);
                if (count != null)
                {
                    refreshers.Add(delegate
                    {
                        count.text = state.moduleCount + " 件";
                        if (effect != null)
                        {
                            string describe = MachineJobs.DescribeModules(state);
                            effect.text = describe;
                            effect.color = describe.Length > 0 ? UISettings.textColor : Dim(UISettings.textColor);
                        }
                    });
                }

                AddGap(2);
                AddNote(MachineState.ModuleCols + "×" + MachineState.ModuleRows + "，插上就生效");
            });
        }

        /// <summary>
        /// 一个"槽"栏：挂的是真的 GameSlotInventory / GameGridInventory 节点。
        /// 格子里就是真东西，底下的文字只是读数（多少 ml）——
        /// 物品自己已经画在格子里了，不需要再用文字描述一遍。
        /// </summary>
        private void AddSlotColumn(string caption, PixelElement element, Func<GameItem> read, string emptyHint)
        {
            AddColumn(caption, SlotCol, delegate
            {
                AttachElement(element);

                TMP_Text value = AddFixedLines("—", UISettings.textColor, CaptionSize, 3);
                if (value != null && read != null)
                {
                    refreshers.Add(delegate
                    {
                        GameItem it = read();
                        value.text = MachineJobs.DescribeItem(it) ?? emptyHint;
                        value.color = it != null ? UISettings.textColor : Dim(UISettings.textColor);
                    });
                }
            });
        }

        /// <summary>
        /// 一个"控制栏"：开始键 + 进度条 + 状态说明。
        ///
        /// <paramref name="showProgress"/> 只对**批量作业**有意义。研磨机是"按一下就完事"，
        /// 它连 running 的中间态都没有，所以那一栏不画条、按钮也固定写"研磨"——
        /// 一个从来不处于运行中的东西，按钮上出现"停止"是假的。
        /// </summary>
        private void AddControlColumn(GameItem item, MachineState state, string note, bool showProgress = true)
        {
            MachineTrait trait = MachineJobs.TraitOf(item);
            // 按下即出结果的那几台。判据用 kind 而不是 showProgress，
            // 因为"按钮写什么"和"画不画条"是同一件事的两个面，得从同一个事实推出来。
            //
            // DNA 操作台也在这条线上：它以前是"跑二十几个周期"，现在按一次就结算完
            // （见 MachineJobs.TryStart），再画一根进度条就是在骗人。
            // 水培机同理：按一次 = 这一茬结到跑不动（水/电/产出格），中间不留进度。
            bool instant = trait != null &&
                           (trait.kind == MachineKind.Blender || trait.kind == MachineKind.ChemFinisher ||
                            trait.kind == MachineKind.DnaManipulator || trait.kind == MachineKind.Hydroponic);

            // 即时作业的按钮文案。四台是同一个形状（按一次 = 跑完一个动作），
            // 但动作名字不一样，别让成型机上出现「研磨」、操作台上出现「输出」。
            string instantLabel = trait != null && trait.kind == MachineKind.ChemFinisher ? "输出"
                                : trait != null && trait.kind == MachineKind.DnaManipulator ? "执行"
                                : trait != null && trait.kind == MachineKind.Hydroponic ? "培育"
                                : "研磨";
            bool finisher = trait != null && trait.kind == MachineKind.ChemFinisher;

            AddColumn("控制", ControlCol, delegate
            {
                ButtonRef start = AddButton(instant ? instantLabel : "开始", ControlCol, delegate { ToggleRun(item, state); });
                startButtonLabel = start.label;

                if (showProgress)
                {
                    AddGap(4);
                    BuildProgress(ControlCol);
                }

                AddGap(3);
                statusLabel = AddFixedLines("…", Dim(UISettings.textColor), CaptionSize, 4);

                refreshers.Add(delegate
                {
                    string blocked = MachineJobs.BlockedReason(item);

                    // BlockedReason 为 null 说明"能按"，但不等于"按了会出东西" ——
                    // 成型机内部还有几处只有真按下去才知道的失败（产物查不到、产出格塞不下）。
                    // 上一次按了却是空的，就把那句话接在后面，别让玩家对着空格子猜。
                    // 只给成型机看：研磨机不写这个字段，跟着看会串味。
                    string msg = blocked;
                    if (msg == null && finisher && !string.IsNullOrEmpty(MachineJobs.lastFinishFailure))
                    {
                        msg = "上次按了没出来：" + MachineJobs.lastFinishFailure;
                    }

                    // 成型成功过的话，把上一批的纯度报出来。纯度按批掷骰，
                    // 扫一眼就知道手里这批值不值钱 —— 估价玩法落地前它唯一的显示口。
                    // 单独走 info 而不是塞进 msg：它是说明不是提醒，别染成警示红。
                    string info = null;
                    if (msg == null && finisher && !string.IsNullOrEmpty(MachineJobs.lastFinishPurity))
                    {
                        info = "上一批纯度 " + MachineJobs.lastFinishPurity;
                    }

                    if (startButtonLabel != null)
                    {
                        startButtonLabel.text = instant ? instantLabel : (state.running ? "停止" : "开始");
                    }
                    if (statusLabel != null)
                    {
                        if (instant)
                        {
                            statusLabel.text = msg != null
                                ? msg + "。"
                                : (info != null ? info + "。" : ("条件齐了，按" + instantLabel + "。"));
                        }
                        else
                        {
                            statusLabel.text = state.running
                                ? "正在工作。条件不满足时会自己停。"
                                : (msg != null ? msg + "。" : "条件齐了，按开始。");
                        }

                        // 拦住了就染成警示色。原来这行字和"条件齐了"一个颜色、一个字号，
                        // 玩家按一下没反应，会以为是按钮坏了 —— 实际是机器一直在说缺什么。
                        // 成立时用暗色（它是说明，不是提醒），拦住时用红（它才是当前要做的事）。
                        statusLabel.color = msg != null
                            ? UISettings.invalidHighlight
                            : Dim(UISettings.textColor);
                    }
                });

                AddGap(2);
                if (!string.IsNullOrEmpty(note)) AddNote(note);
            });
        }

        // ─────────── 运行控件 ───────────

        private void BuildProgress(int width)
        {
            int fillWidth;
            progressFill = AddBar(width, UISettings.validHighlight, out fillWidth);
            progressBarWidth = fillWidth;

            BeginRow();
            progressLabel = AddLine("停止", Dim(UISettings.textColor), CaptionSize, false);
        }

        /// <summary>
        /// 一根凹槽 + 填充条。返回的是**填充节点**，宽度由调用方按比例设
        /// （<paramref name="fillWidth"/> 是满格宽度）。
        ///
        /// 周期进度条和温度条共用它：两处都是"一个比例的条形读数"，
        /// 画法再写一遍就会在某个细节上分叉（比如内缩 1px，忘了就 100% 溢出边框）。
        /// </summary>
        private TreeNodeRender AddBar(int width, Color32 fillColor, out int fillWidth)
        {
            BeginRow();
            // 槽宽扣掉左右各 1px 的内缩，不然 100% 时填充会溢出槽的右边界
            fillWidth = Mathf.Max(0, width - 2);

            TreeNodeRender track = AddBox(width, ProgressHeight, IntakeColor, false);
            if (track == null) return null;

            TreeNodeRender fill = TreeNodeRender.Spawn();
            if (fill == null) return null;

            fill.SetParent(track);
            fill.CacheImage(RenderHandler.current != null ? RenderHandler.current.whiteSquare : null, fillColor, false);
            fill.rectTransform.sizeDelta = new Vector2(0f, ProgressHeight - 2);
            fill.rectTransform.anchoredPosition = new Vector2(1f, -1f);
            return fill;
        }

        /// <summary>按比例改填充条宽度。宽度没变就不碰 —— 每帧写 RectTransform 会白白弄脏布局。</summary>
        private static void SetFill(TreeNodeRender fill, int fullWidth, float ratio)
        {
            if (fill == null || fill.rectTransform == null) return;

            float width = Mathf.Round(fullWidth * Mathf.Clamp01(ratio));
            Vector2 size = fill.rectTransform.sizeDelta;
            if (Mathf.Approximately(size.x, width)) return;

            size.x = width;
            fill.rectTransform.sizeDelta = size;
        }

        private void ToggleRun(GameItem item, MachineState state)
        {
            if (state.running)
            {
                MachineJobs.Stop(item);
            }
            else
            {
                int before = state.outputCount;
                if (!MachineJobs.TryStart(item))
                {
                    // 启动不了不弹窗：状态行本来就写着原因（BlockedReason），
                    // 再弹一个只会让人点掉一个多余的框。
                    Debug.Log("[PSInventory] " + item.GetDisplayName() + " 启动不了：" + MachineJobs.BlockedReason(item));
                }
#if UNITY_EDITOR
                else if (IsFinisher(item) && state.outputCount == before)
                {
                    // 拦阻条件全过了、按下去却一件没出。这不是玩家操作问题，
                    // 是 MachineJobs.Finish 里某条 return 0 把原因吞了
                    // （产物定义查不到 / 产出格塞不进）。只在编辑器里报，打包不带上。
                    Debug.LogWarning("[PSInventory] " + item.GetDisplayName()
                        + " 条件齐了但按「输出」没有产出 —— 查 MachineJobs.Finish 里的静默 return 0。");
                }
#endif
            }
            lastSignature = null;
            Tick();
        }

        private static bool IsFinisher(GameItem item)
        {
            MachineTrait t = MachineJobs.TraitOf(item);
            return t != null && t.kind == MachineKind.ChemFinisher;
        }

        // ─────────── 栏的创建与摆放 ───────────

        /// <summary>
        /// 一栏。字段全是"建的时候不知道、摆的时候才知道"的东西 —— 和原版 MachineryPanel 一样，
        /// 先建出来、尺寸先给 0，等所有栏都建完再统一摆（那时候才量得出每栏多高）。
        /// </summary>
        private sealed class Column
        {
            public string caption;
            public int width;

            public TreeNodeRender frame;
            public TreeNodeRender plate;
            public TreeNodeRender intake;
            public TreeNodeRender content;
            public TreeNodeRender labelPlate;
            public TMP_Text labelText;
            public int labelWidth;

            /// <summary>内容实际用掉的高度。排完版就不再变。</summary>
            public int height;

            // 排版光标（相对内容宿主左上角）
            public int cursorY;
            public int rowX;
            public int rowMaxH;

            /// <summary>整栏宽度 = 内容 + 进气框内边距 + 栏板内边距。</summary>
            public int outerWidth { get { return width + IntakePad * 2 + PanelPad * 2; } }
        }

        private void AddColumn(string caption, int width, Action build)
        {
            if (body == null) return;

            Column c = new Column();
            c.caption = caption;
            c.width = width;
            columns.Add(c);

            // 先建框和底，再建标签（后建的盖在前面），最后是内容
            c.frame = AddRawBox(body, FrameColor, false);
            c.plate = AddRawBox(body, PlateColor, false);
            c.intake = AddRawBox(body, IntakeColor, false);
            c.content = TreeNodeRender.Spawn();
            if (c.content != null)
            {
                c.content.SetParent(body);
                if (c.content.image != null) c.content.image.enabled = false;
            }

            c.labelPlate = AddRawBox(body, LabelPlateColor, false);
            c.labelText = MakeLabel(body, caption);
            c.labelWidth = Mathf.Clamp(TextWidth(c.labelText) + LabelPadX * 2,
                                       Mathf.Max(LabelH, 24),
                                       Mathf.Max(LabelH, c.outerWidth - PanelPad * 2));

            // 换栏：把光标交给这一栏，建完再收回来
            Column previous = col;
            col = c;

            col.cursorY = 0;
            col.rowX = 0;
            col.rowMaxH = 0;
            if (build != null) build();
            c.height = c.cursorY + c.rowMaxH;

            col = previous;
        }

        /// <summary>
        /// 摆放。两步的量都在这里结算：先取各栏最高值当统一高度（原版一模一样 ——
        /// 一行里的栏拉成同高，栏间那根线才不会参差不齐），再从左往右铺。
        /// </summary>
        private void LayoutColumns()
        {
            if (body == null || columns.Count == 0) return;

            int contentH = 0;
            for (int i = 0; i < columns.Count; i++) contentH = Mathf.Max(contentH, columns[i].height);
            if (contentH <= 0) contentH = TextHeight * 2;

            int intakeH = contentH + IntakePad * 2;
            int outerH = ContentY + intakeH + PanelPad;
            int x = BodyPad;

            for (int i = 0; i < columns.Count; i++)
            {
                Column c = columns[i];

                if (i > 0)
                {
                    TreeNodeRender rule = AddRawBox(body, RuleColor, false);
                    Place(rule, x, BodyPad + SeparatorPad, SeparatorW,
                          Mathf.Max(0, outerH - SeparatorPad * 2));
                    x += SeparatorW;
                }

                Place(c.frame, x, BodyPad, c.outerWidth, outerH);
                Place(c.plate, x + 1, BodyPad + 1, Mathf.Max(0, c.outerWidth - 2), Mathf.Max(0, outerH - 2));
                Place(c.intake, x + PanelPad, BodyPad + ContentY, c.width + IntakePad * 2, intakeH);
                Place(c.content, x + PanelPad + IntakePad, BodyPad + ContentY + IntakePad, c.width, contentH);

                int labelX = x + PanelPad + (c.width + IntakePad * 2 - c.labelWidth) / 2;
                Place(c.labelPlate, labelX, BodyPad + LabelY, c.labelWidth, LabelH);
                if (c.labelText != null) Place(c.labelText.rectTransform, labelX, BodyPad + LabelY, c.labelWidth, LabelH);

                x += c.outerWidth;
            }

            bodyWidth = x + BodyPad;
            bodyHeight = BodyPad + outerH + BodyPad;
        }

        private static void Place(TreeNodeRender node, int x, int y, int width, int height)
        {
            if (node == null || node.rectTransform == null) return;
            node.rectTransform.anchoredPosition = new Vector2(x, -y);
            node.rectTransform.sizeDelta = new Vector2(Mathf.Max(0, width), Mathf.Max(0, height));
        }

        private static void Place(RectTransform rt, int x, int y, int width, int height)
        {
            if (rt == null) return;
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(Mathf.Max(0, width), Mathf.Max(0, height));
        }

        /// <summary>
        /// 把一个元素（进料盘 / 网格槽）挂进当前栏，并占掉一格排版位。
        ///
        /// 尺寸由元素自己报（它才知道自己有几格、格宽多少），这里只负责摆。
        /// </summary>
        private bool AttachElement(PixelElement element)
        {
            if (element == null || element.handler == null || col == null || col.content == null) return false;

            TreeNodeRender node = element.handler;
            node.SetParent(col.content);
            node.gameObject.SetActive(true);
            node.rectTransform.anchoredPosition = new Vector2(col.rowX, -col.cursorY);

            // 先 Validate 再取宽高：元素在 Validate 里才把尺寸算出来
            element.Validate();
            node.rectTransform.sizeDelta = new Vector2(element.widthPixels, element.heightPixels);

            if (element.heightPixels > col.rowMaxH) col.rowMaxH = element.heightPixels;
            return true;
        }

        /// <summary>建一个不带排版光标的纯色块（栏板 / 分隔线这类，位置靠自己 Place）。</summary>
        private static TreeNodeRender AddRawBox(TreeNodeRender parent, Color32 color, bool raycast)
        {
            if (parent == null) return null;
            TreeNodeRender node = TreeNodeRender.Spawn();
            if (node == null) return null;

            node.SetParent(parent);
            node.CacheImage(RenderHandler.current != null ? RenderHandler.current.whiteSquare : null, color, raycast);
            if (raycast) node.InitEventHandler();
            node.rectTransform.sizeDelta = Vector2.zero;
            node.rectTransform.anchoredPosition = Vector2.zero;
            return node;
        }

        /// <summary>栏顶的标签牌文字。深色底板 + 正文色，不抢内容的注意力。</summary>
        private static TMP_Text MakeLabel(TreeNodeRender parent, string caption)
        {
            TreeNodeRender node = TreeNodeRender.SpawnText();
            if (node == null) return null;
            node.SetParent(parent);

            TMP_Text text = node.text;
            if (text == null) return null;

            text.text = caption;
            text.color = UISettings.textColor;
            text.fontSize = LabelSize;
            text.alignment = TextAlignmentOptions.Center;
            text.richText = false;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;

            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) text.font = font;
            return text;
        }

        private static int TextWidth(TMP_Text text)
        {
            if (text == null) return 0;
            text.ForceMeshUpdate();
            float width = text.preferredWidth;
            return width > 0f ? Mathf.CeilToInt(width) : 0;
        }

        // ─────────── 栏内的排版原语 ───────────
        //
        // 顺序流：每次 BeginRow 开一行，行内用 AddXxx 从左往右摆，超宽不换行（栏窄，
        // 排之前就算好宽度）。一行里最高的那个决定这一行的行高。

        private void BeginRow()
        {
            if (col == null) return;
            if (col.rowMaxH > 0)
            {
                col.cursorY += col.rowMaxH + RowGap;
                col.rowMaxH = 0;
            }
            col.rowX = 0;
        }

        private void AddGap(int height)
        {
            if (col == null) return;
            BeginRow();
            col.cursorY += height;
        }

        private TreeNodeRender NewNode(int width, int height, bool isText)
        {
            if (col == null || col.content == null) return null;

            TreeNodeRender node = isText ? TreeNodeRender.SpawnText() : TreeNodeRender.Spawn();
            if (node == null) return null;

            node.SetParent(col.content);
            node.rectTransform.sizeDelta = new Vector2(width, height);
            node.rectTransform.anchoredPosition = new Vector2(col.rowX, -col.cursorY);

            col.rowX += width + CellGap;
            if (height > col.rowMaxH) col.rowMaxH = height;
            return node;
        }

        private TreeNodeRender AddBox(int width, int height, Color32 color, bool raycast)
        {
            TreeNodeRender node = NewNode(width, height, false);
            if (node == null) return null;

            node.CacheImage(RenderHandler.current != null ? RenderHandler.current.whiteSquare : null, color, raycast);
            if (raycast) node.InitEventHandler();
            return node;
        }

        private TMP_Text AddTextIn(TreeNodeRender parent, string content, Color color, float size, TextAlignmentOptions align)
        {
            if (parent == null) return null;

            TreeNodeRender node = TreeNodeRender.SpawnText();
            if (node == null) return null;

            node.SetParent(parent);
            node.rectTransform.sizeDelta = parent.rectTransform.sizeDelta;
            node.rectTransform.anchoredPosition = Vector2.zero;

            TMP_Text tmp = node.text;
            if (tmp == null) return null;

            tmp.text = content;
            tmp.color = color;
            tmp.fontSize = size;
            tmp.alignment = align;
            tmp.richText = true;
            tmp.raycastTarget = false;

            // 盒子里就那么多地方，字多长由数据决定 —— "咖啡因药片" 五个字 60px 宽，
            // 塞进 29px 的按钮只会压在边框上；读数格里的 "12000 µl" 同理。
            // 让 TMP 自己缩到装得下：宁可小一号，也不糊出格子。
            tmp.enableAutoSizing = true;
            tmp.fontSizeMax = size;
            tmp.fontSizeMin = Mathf.Min(size, 8f);

            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) tmp.font = font;
            return tmp;
        }

        /// <summary>独占一行的文字。wrap=true 时按栏宽折行并撑高这一行。</summary>
        private TMP_Text AddLine(string content, Color color, float size, bool wrap)
        {
            BeginRow();
            if (string.IsNullOrEmpty(content) || col == null) return null;

            int width = col.width;
            TreeNodeRender node = NewNode(width, TextHeight, true);
            if (node == null || node.text == null) return null;

            TMP_Text tmp = node.text;
            tmp.text = content;
            tmp.color = color;
            tmp.fontSize = size;
            tmp.alignment = TextAlignmentOptions.TopLeft;
            tmp.richText = true;
            tmp.raycastTarget = false;

            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) tmp.font = font;

            // 不用 enableWordWrapping：Unity 6 的 TMP 里已废弃
            tmp.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;

            if (!wrap)
            {
                // 定宽不折行的读数：高度是建的时候定死的，可内容由数据决定，
                // 长了就横向糊出栏外（"上一周期除杂 12.3 ml" 在 100px 的栏里要 150px）。
                // 让它自己缩，别改高度 —— 改高度会把下面几行控件顶下去。
                tmp.enableAutoSizing = true;
                tmp.fontSizeMax = size;
                tmp.fontSizeMin = Mathf.Min(size, 8f);
            }

            if (wrap)
            {
                tmp.ForceMeshUpdate();
                float height = Mathf.Ceil(tmp.preferredHeight);
                if (height > TextHeight)
                {
                    node.rectTransform.sizeDelta = new Vector2(width, height);
                    col.rowMaxH = Mathf.Max(col.rowMaxH, Mathf.RoundToInt(height));
                }
            }
            return tmp;
        }

        /// <summary>
        /// 定高折行文字：先按 <paramref name="lines"/> 行留出高度，内容后填。
        ///
        /// 和 <see cref="AddLine"/> 的区别：那个按建的时候的内容量高度，适合一次性写死的说明；
        /// 这个高度固定，适合"文字会变"的位置（槽位读数 / 状态行）—— 否则刷新时换一段
        /// 更长或更短的文字，栏高不会跟着变，文字就会压到下面那一行控件上。
        /// </summary>
        private TMP_Text AddFixedLines(string content, Color color, float size, int lines)
        {
            BeginRow();
            if (col == null) return null;
            if (lines < 1) lines = 1;

            int width = col.width;
            TreeNodeRender node = NewNode(width, TextHeight * lines, true);
            if (node == null || node.text == null) return null;

            TMP_Text tmp = node.text;
            tmp.text = string.IsNullOrEmpty(content) ? "…" : content;
            tmp.color = color;
            tmp.fontSize = size;
            tmp.alignment = TextAlignmentOptions.TopLeft;
            tmp.richText = true;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.Normal;

            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) tmp.font = font;
            return tmp;
        }

        /// <summary>暗一档的说明文字。用来说"这块还没接"，不抢正文的注意力。</summary>
        private void AddNote(string content)
        {
            AddLine(content, Dim(UISettings.textColor), CaptionSize, true);
        }

        private TMP_Text AddReadout(int width)
        {
            TreeNodeRender box = AddBox(width, ButtonHeight, IntakeColor, false);
            return AddTextIn(box, string.Empty, UISettings.textColor, FontSize, TextAlignmentOptions.Center);
        }

        private ButtonRef AddButton(string caption, int width, Action onClick)
        {
            var reference = new ButtonRef();
            TreeNodeRender box = AddBox(width, ButtonHeight, FrameColor, true);
            if (box == null) return reference;

            reference.box = box;
            reference.label = AddTextIn(box, caption, UISettings.textColor, FontSize, TextAlignmentOptions.Center);

            if (onClick != null)
            {
                box.eventHandler.mouseClickFunc.Add(delegate { onClick(); return true; });
            }
            return reference;
        }

        /// <summary>
        /// 一排单选按钮。选中的那格换个底色，其余调暗。
        ///
        /// ── 为什么要按名字长度自己排，而不是死排一行 ──
        /// 以前是「一格固定 buttonWidth、全塞同一行」。选项是数据决定的：
        /// 加热器只有"关闭 / 保温 / 加热"（2 字，29px 够），成型机的配方却是
        /// "未选 / 梦尘 / 咖啡因药片 / 芬太片"—— 五字的那个要 60px。
        /// 四格并排 131px 直接顶出 100px 的栏外，字还压在边框上。
        /// 现在按最长那个名字算"一行能放几个"，放不下就换行，并把格子铺满栏宽。
        /// </summary>
        private void AddChoice(string[] captions, int buttonWidth, Func<int> read, Action<int> write)
        {
            if (captions == null || captions.Length == 0 || col == null) return;

            int widest = buttonWidth;
            for (int i = 0; i < captions.Length; i++)
            {
                int need = EstimateTextWidth(captions[i]);
                if (need > widest) widest = need;
            }

            // 一行放得下几个：每个格子留 CellGap 的间隙，末尾那个不算间隙
            int perRow = Mathf.Max(1, (col.width + CellGap) / (widest + CellGap));

            // 铺满栏宽：一列时就是整栏宽，三列时是均分后的宽（但不小于调用方要的宽度）
            int width = Mathf.Max(buttonWidth, (col.width - (perRow - 1) * CellGap) / perRow);

            BeginRow();

            var buttons = new ButtonRef[captions.Length];
            for (int i = 0; i < captions.Length; i++)
            {
                if (i > 0 && i % perRow == 0) BeginRow();

                int index = i;
                // 点完必须自己刷一遍：选中态是「底色 + 字色」，不重刷不会自动变
                buttons[i] = AddButton(captions[i], width, delegate { write(index); Refresh(); });
            }

            refreshers.Add(delegate
            {
                int selected = read();
                for (int i = 0; i < buttons.Length; i++)
                {
                    bool on = i == selected;
                    if (buttons[i].box != null && buttons[i].box.image != null)
                    {
                        buttons[i].box.image.color = on ? UISettings.titleBarBackground : UISettings.cellBorder;
                    }
                    if (buttons[i].label != null)
                    {
                        buttons[i].label.color = on ? UISettings.textColor : Dim(UISettings.textColor);
                    }
                }
            });
        }

        private void Refresh()
        {
            for (int i = 0; i < refreshers.Count; i++) refreshers[i]();
        }

        private static Color Dim(Color32 color)
        {
            return new Color32(color.r, color.g, color.b, 140);
        }

        /// <summary>
        /// 粗估一段文字的像素宽。汉字/全角按一个字号宽算，拉丁字母和数字按 0.55 算。
        ///
        /// 只是个排版用的估值，不做真实测量：TMP 的 preferredWidth 要建完 layout 才有值，
        /// 而这里是在<b>建节点之前</b>就要决定格子放几个。估宽了顶多换行早一点，
        /// 估窄了还有按钮上的自动缩放兜着，不会糊出去。
        /// </summary>
        private static int EstimateTextWidth(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;

            float w = 0f;
            for (int i = 0; i < s.Length; i++)
            {
                // 0x2E80 是 CJK 部首区起点，往上一律当全角
                w += s[i] < 0x2E80 ? FontSize * 0.55f : FontSize;
            }
            return Mathf.CeilToInt(w) + 4;   // +4 是左右各 2px 的呼吸位
        }

        // ─────────── 从能力块里读的几个数字 ───────────

        private static int UlPerCycle(GameItem item)
        {
            var evap = (item != null && item.def != null ? item.def.GetTrait<EvaporatingMachineTrait>() : null);
            return evap != null ? evap.ulPerCycle : 0;
        }

        /// <summary>加热器的专用参数。机器只挂了通用能力块时返回 null，一路走兜底值。</summary>
        private static HeatingMachineTrait HeaterTrait(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<HeatingMachineTrait>() : null;
        }

        private struct ButtonRef
        {
            public TreeNodeRender box;
            public TMP_Text label;
        }
    }
}
