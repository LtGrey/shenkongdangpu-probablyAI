using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 机器的行为层：装东西、能不能启动、推进周期、产出。
    ///
    /// 这是整套机器系统里唯一有判断的地方 —— 面板只管把这里的结果画出来。
    /// 数据和行为的边界照着液体那套来：<see cref="MachineTrait"/> 是定义级参数，
    /// <see cref="MachineState"/> 是实例级状态，本类是"拿这两个算出下一步"的纯逻辑，
    /// 不碰节点、不碰 MonoBehaviour，所以能在 pstest 里整条跑完。
    ///
    /// 原版对应的是每个机器一个类里的 <c>onOneSecondItemFunc</c> / <c>onCycleEndSlotItemFunc</c>
    /// 闭包 —— 那些闭包直接引用窗口、按钮、音频、电池槽，测试不了也复用不了。
    /// 这里把"一个周期干什么"收成一个 <see cref="RunCycle"/>，其余都是它的前置条件和驱动。
    ///
    /// 现在能真跑的是三台：
    ///   研磨机  —— 周期结束把进料的化学成分按损耗灌进容器（化学链的入口）；
    ///   蒸发机  —— 周期结束把可挥发组分抽进馏出瓶（要装一块能量电池，见 <see cref="PowerCell"/>）；
    ///   加热器  —— 按档位每秒把容器温度往目标推（见 <see cref="TickHeater"/>）。
    /// 提取机缺药片物品与配方，所以它的 <see cref="BlockedReason"/> 会如实说"跑不了"，
    /// 而不是空转。
    ///
    /// **槽位是容器，不是字段**（这一版照原版抄的）：
    /// 进料是 GameGridInventory（固定 4×4），容器/馏出是 GameSlotInventory（单格、随物品长）。
    /// 于是"能不能收"有两个入口，两处必须给同一个答案：
    ///   · 拖到机器身上 —— <see cref="CanPut"/> / <see cref="TryPut"/>；
    ///   · 直接拖进面板里那个格子 —— 容器的 <c>mayInventoryAddItemFunc</c> 钩子，
    ///     挂的也是 <see cref="AcceptsInput"/> / <see cref="AcceptsContainerSlot"/>。
    /// 判定只写一遍，两条路共用。
    /// </summary>
    public static class MachineJobs
    {
        /// <summary>
        /// 槽位优先级。照原版 <c>slotPriorityFunc</c>：容器 3 最高、进料/馏出 2。
        ///
        /// 用途只有一个：一次拖到机器身上时"先塞哪个槽"。
        /// 瓶子既"是液体容器"又"不是机器"，两个槽都收得下 —— 有优先级才不会进原料堆。
        /// </summary>
        public const int PriorityInput = 2;
        public const int PriorityContainer = 3;
        public const int PriorityDistillate = 2;

        /// <summary>
        /// 电池槽。给 2，和进料/馏出同级。
        ///
        /// 它不能更高：一次拖到蒸发器身上的可能是瓶子（该进容器）也可能是电池，
        /// 而电池<b>只</b>能进电池槽、瓶子进不了电池槽，两者本来就不撞。
        /// 给 2 是为了让"拖到机器身上"这条路的顺序和原版一致（容器永远先问）。
        /// </summary>
        public const int PriorityPower = 2;

        /// <summary>产出格最低。一次拖到成型机上时，那瓶液体该进容器槽，不该掉进产出格。</summary>
        public const int PriorityOutput = 1;

        /// <summary>
        /// 磁盘槽。和进料/电池同级。
        ///
        /// 它不会和别的槽撞：只有 DNA 操作台有磁盘槽，而那台机器连容器槽都不长
        /// （见 <see cref="EnsureSlots"/>）。给 2 只是让"拖到机器身上"这条路的
        /// 数字和原版一致。
        /// </summary>
        public const int PriorityDisk = 2;

        /// <summary>
        /// 模组格。给 1（和产出格同级）。
        ///
        /// 模组是往"机器内部"放的小物件，一次拖到机器身上的东西几乎从来不是模组 ——
        /// 它通常从背包直接拖进面板上的模组栏。给低优先级就不会在"拖模组到机器身上"
        /// 时被误判成进料（模组不是机器，研磨机进料格原本什么都挡不住）。
        /// </summary>
        public const int PriorityModule = 1;

        /// <summary>
        /// 「按一次就长完」的保险丝：一次按下最多结算多少个周期。
        ///
        /// 正常一茬 = 作物定义里的 requiredProgress（十几到几十个周期），离这个数很远。
        /// 设上限不是为了限制玩法，是为了万一某个周期在"什么都没干却说自己推进了"时
        /// 不会把主线程锁死 —— 那种错误在游戏里表现为整个窗口卡住，比少长一截难查得多。
        /// </summary>
        public const int MaxInstantCycles = 400;

        // ─────────── 识别 ───────────

        public static MachineTrait TraitOf(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<MachineTrait>() : null;
        }

        public static bool IsMachine(GameItem item)
        {
            return TraitOf(item) != null;
        }

        /// <summary>
        /// 是不是一件工具（探针、斧头这类"拿在手上对别的东西使"的物品）。
        ///
        /// 判据是能力块，不是 <c>typeTags</c> —— 标签是给人看的分类，能力块才是行为。
        /// 目前两个：<see cref="ProbeTrait"/>、<see cref="HatchetTrait"/>。
        ///
        /// 存在的理由：研磨机的进料口原来是"不是机器就能进"，而工具正好卡在这个口子的
        /// 缝里 —— 把斧头拖到研磨机上会被当原料吃进去，磨完什么都不剩，玩家手里少了把斧头
        /// 还找不到原因。工具和机器一样，都不是料。
        /// </summary>
        public static bool IsTool(GameItem item)
        {
            if (item == null) return false;
            return ProbeTrait.IsProbe(item) || HatchetTrait.IsHatchet(item);
        }

        /// <summary>取状态但不创建。只读的地方用它，免得看一眼就长出几个空槽。</summary>
        public static MachineState StateOf(GameItem machine)
        {
            return machine != null ? machine.GetState<MachineState>() : null;
        }

        /// <summary>
        /// 取状态，没有就建，并且保证槽位齐了。
        ///
        /// 槽位是"这台机器该有哪几个格子"决定的（种类决定），所以放在这里而不是
        /// MachineState 的构造里 —— 状态对象不该知道自己是哪种机器。
        /// </summary>
        public static MachineState EnsureState(GameItem machine)
        {
            if (!IsMachine(machine)) return null;

            MachineState st = machine.GetOrCreateState<MachineState>();
            EnsureSlots(machine, st);
            return st;
        }

        /// <summary>按机器种类把槽位补齐。幂等：已经有的一律不动（里面的东西更不能动）。</summary>
        public static void EnsureSlots(GameItem machine, MachineState st)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || st == null) return;

            // 进料：固定 4×4 的自由网格。只有研磨机吃原料。
            if (t.kind == MachineKind.Blender && st.inputGrid == null)
            {
                var grid = new GameGridInventory(MachineState.InputCols, MachineState.InputRows);
                grid.identifier = "进料 " + MachineState.InputCols + "x" + MachineState.InputRows;
                grid.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    return AcceptsInput(machine, item);
                };
                grid.slotPriorityFunc = delegate { return PriorityInput; };
                st.inputGrid = grid;
                Park(machine, grid);
            }

            // 容器：单格槽。除 DNA 操作台外，四台机器都有（成型机装的是"待成型的那一瓶"）。
            //
            // 操作台为什么没有：它的"料"是种子和磁盘，两样都不是液体容器。给它长一个
            // 永远空着的容器格，面板上就多一栏"拖瓶子进格子"，而那只瓶子什么用都没有 ——
            // 一个假的投放目标比少一个格子更坏。
            if (t.kind != MachineKind.DnaManipulator && st.containerSlot == null)
            {
                GameSlotInventory slot = NewSlot("容器", machine);
                slot.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    return AcceptsContainerSlot(machine, item);
                };
                slot.slotPriorityFunc = delegate { return PriorityContainer; };
                st.containerSlot = slot;
                Park(machine, slot);
            }

            // 产出格：成型机 6×4、水培机 9×6（原版 MachineHydroponic 的 output 栏就是这个尺寸）。
            // 产物落在格子里、玩家自己拿走 —— 不是直接塞进背包。
            //
            // 水培以前是"收获只往 MachineState.harvested 里记一串 id"，玩家拿不到实物；
            // 补上物品定义和图之后，产物该和药片一样是能拖走的 GameItem，所以接到同一套产出格。
            if ((t.kind == MachineKind.ChemFinisher || t.kind == MachineKind.Hydroponic)
                && st.outputGrid == null)
            {
                bool hydro = t.kind == MachineKind.Hydroponic;
                int cols = hydro ? MachineState.HydroOutputCols : MachineState.OutputCols;
                int rows = hydro ? MachineState.HydroOutputRows : MachineState.OutputRows;

                var grid = new GameGridInventory(cols, rows);
                grid.identifier = "产出 " + cols + "x" + rows;
                grid.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    // 水培的产出格是"只出不进"：原版 MachineHydroponic.SetupOutputGrid 里写的是
                    //   outputGrid.mayInventoryAddItemFunc = (_, _) => false;
                    // 一件都不许手动塞进去。理由很实在 —— 那块地是植株的，玩家往里塞东西
                    // 只会把真正的收成挤掉。
                    // 成型机那边相反：允许放（只挡机器），因为药片出来后玩家常要顺手整理产出堆。
                    if (hydro) return false;

                    // 原版这里挂的是 ContainerHelper.CanContainerStoredItem：只挡机器和背包。
                    // 产出格不是仓库，别让人把一台研磨机塞进去。
                    return item != null && !IsMachine(item);
                };
                grid.slotPriorityFunc = delegate { return PriorityOutput; };
                st.outputGrid = grid;
                Park(machine, grid);
            }

            // 馏出瓶位：只有蒸发机有。
            if (t.kind == MachineKind.Evaporator && st.distillateSlot == null)
            {
                GameSlotInventory slot = NewSlot("馏出", machine);
                slot.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    return AcceptsDistillateSlot(machine, item);
                };
                slot.slotPriorityFunc = delegate { return PriorityDistillate; };
                st.distillateSlot = slot;
                Park(machine, slot);
            }

            // 电池槽：只有蒸发器有。
            //
            // 要不要电池格，看定义上的 powerPerCycle，不再逐个 kind 判断。
            // 现在吃电的是水培机和蒸发机 —— 都是"连续运转"的那类（见 MachineTrait.powerPerCycle）。
            if (t.powerPerCycle > 0 && st.powerSlot == null)
            {
                GameSlotInventory slot = NewSlot("电池", machine);
                slot.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    return AcceptsPowerSlot(machine, item);
                };
                slot.slotPriorityFunc = delegate { return PriorityPower; };
                st.powerSlot = slot;
                Park(machine, slot);
            }

            // 种子槽：水培机和 DNA 操作台共用。水培那边是"种下去"，操作台这边是"改造对象"，
            // 是同一件事的两个阶段 —— 一颗种子在水培机里长大、成熟前拿去操作台改基因，再种回去。
            if ((t.kind == MachineKind.Hydroponic || t.kind == MachineKind.DnaManipulator)
                && st.seedSlot == null)
            {
                GameSlotInventory slot = NewSlot("种子", machine);
                slot.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    return AcceptsSeedSlot(machine, item);
                };
                slot.slotPriorityFunc = delegate { return PriorityDistillate; };
                st.seedSlot = slot;
                Park(machine, slot);
            }

            // 磁盘输入 / 输出。只有操作台有，理由和分工见 MachineState 那两个字段的注释。
            if (t.kind == MachineKind.DnaManipulator)
            {
                if (st.diskSlot == null)
                {
                    GameSlotInventory slot = NewSlot("磁盘", machine);
                    slot.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                    {
                        return AcceptsDiskSlot(machine, item);
                    };
                    slot.slotPriorityFunc = delegate { return PriorityDisk; };
                    st.diskSlot = slot;
                    Park(machine, slot);
                }

                if (st.diskOutputSlot == null)
                {
                    GameSlotInventory slot = NewSlot("产盘", machine);
                    slot.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                    {
                        return AcceptsDiskOutputSlot(machine, item);
                    };
                    slot.slotPriorityFunc = delegate { return PriorityDisk; };
                    st.diskOutputSlot = slot;
                    Park(machine, slot);
                }
            }

            // 模组格：MachineState.ModuleCols×ModuleRows（现在是 4×2）。四种机器开 ——
            // 研磨（收化学模组，决定研磨损耗档位）、
            // 水培（收水培模组，产量加成）、DNA 操作台（收 DNA 模组，稳定器/过滤器/精度）、
            // 净水器（只收通用模组：性能抬除杂预算、品质抬纯度上限）。
            // 通用模组（ModuleKind.Universal）这四台都收 —— 原版 SetupModuleBay 的
            // 允许列表就是 "UNIVERSAL + 机器自己的类型" 两项（净水器原版只列了 UNIVERSAL）。
            //
            // 蒸发机 / 加热器 / 成型机不开：它们没有对应的专属模组，通用模组对它们
            // 也还没有接线好的收益轴，开了就是一排永远空着的格子。
            if ((t.kind == MachineKind.Blender || t.kind == MachineKind.Hydroponic ||
                 t.kind == MachineKind.DnaManipulator || t.kind == MachineKind.WaterPurifier)
                && st.moduleGrid == null)
            {
                var grid = new GameGridInventory(MachineState.ModuleCols, MachineState.ModuleRows);
                grid.identifier = "模组 " + MachineState.ModuleCols + "x" + MachineState.ModuleRows;
                grid.mayInventoryAddItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    return AcceptsModuleSlot(machine, item);
                };
                // 运行中锁格 —— 原版 StartOperation 调 MachineHelper.LockModuleInv，
                // 跑完再 Unlock。规矩是：机器在跑，模组就不许抽走（往里加倒是不拦，
                // 跟"跑着的时候也能再丢点原料进进料格"是同一种宽容）。
                grid.mayInventoryRemoveItemFunc = delegate (GameItem item, GameInventory inv)
                {
                    MachineState s = StateOf(machine);
                    return s == null || !s.running;
                };
                grid.slotPriorityFunc = delegate { return PriorityModule; };
                st.moduleGrid = grid;
                Park(machine, grid);
            }
        }

        /// <summary>
        /// 一个单格槽。底线尺寸给 2×2 —— 原版是 1×1、装进去再被撑大，
        /// 我们的面板是"开一次排一次版"，槽从 16×16 变成 16×32 会把整栏挤歪，
        /// 所以空着时也留出能装下一只 1×2 瓶子的位置。更大的东西照样会长出去。
        /// </summary>
        private static GameSlotInventory NewSlot(string name, GameItem machine)
        {
            var slot = new GameSlotInventory(MachineState.SlotCells, MachineState.SlotCells);
            slot.identifier = name;
            return slot;
        }

        /// <summary>
        /// 让槽位默认"不存在于屏幕上"。
        ///
        /// 槽位的节点是 EnsureState 建的，而 EnsureState 会在很多场合被调到（拖东西上去、
        /// 按开始、存档读取），面板却没开 —— 节点一旦建出来就默认是"活动的"，
        /// 挂在 tempRoot 左上角、还开着射线，屏幕上就会多出几块空格子。
        /// 所以建完立刻挂到机器自己身上并关掉，等面板打开时再由面板点亮（MachinePanel.AttachElement）。
        /// </summary>
        private static void Park(GameItem machine, GameInventory inventory)
        {
            var pixel = inventory as PixelElement;
            if (pixel == null || pixel.handler == null) return;

            var rh = RenderHandler.current;
            var owner = machine as GameItemElement;
            TreeNodeRender home = owner != null ? owner.handler : (rh != null ? rh.tempRoot : null);
            if (home != null) pixel.handler.SetParent(home);

            pixel.handler.gameObject.SetActive(false);
        }

        // ─────────── 模组 ───────────

        /// <summary>
        /// 模组格的三轴汇总 + 附加效果清单。一次算好、到处传 —— 周期里要用它好几次
        /// （速度、成功率、产量），每处都去摸一遍格子既慢又容易漏。
        /// </summary>
        public struct ModuleSummary
        {
            /// <summary>性能轴合计（%）。可负。</summary>
            public int performance;

            /// <summary>效率轴合计（%）。当前只做展示，没有机器消费它。</summary>
            public int efficiency;

            /// <summary>品质轴合计（%）。消费方按机器的比例折算（DNA 台 ÷2）。</summary>
            public int quality;

            /// <summary>插了几件模组。</summary>
            public int count;

            /// <summary>化学模组件数 —— 研磨损耗按它查表（35/20/10/5%）。</summary>
            public int chemCount;

            public bool hasStabilizer;
            public bool hasPositiveFilter;
            public bool hasNegativeFilter;
            public bool hasPrecision;

            /// <summary>
            /// 指定收获物的产量加成合计。只认 <see cref="ModuleEffect.YieldBonus"/>
            /// 且 targetHarvestId 匹配（空 = 不限作物）的模组 —— 营养果模组不会让填充草多结一颗。
            /// </summary>
            public int YieldBonusFor(string harvestItemId)
            {
                if (yieldSources == null || yieldSources.Count == 0) return 0;
                int sum = 0;
                for (int i = 0; i < yieldSources.Count; i++)
                {
                    string target = yieldTargets != null && i < yieldTargets.Count ? yieldTargets[i] : null;
                    if (string.IsNullOrEmpty(target) || target == harvestItemId) sum += yieldSources[i];
                }
                return sum;
            }

            /// <summary>各 YieldBonus 模组的加成值（与 yieldTargets 一一对应）。</summary>
            internal List<int> yieldSources;

            /// <summary>各 YieldBonus 模组限定的收获物 id（null = 不限）。</summary>
            internal List<string> yieldTargets;
        }

        /// <summary>
        /// 把模组格里的三轴和附加效果汇总出来。空格 / 没开模组槽都返回空汇总（全 0）。
        ///
        /// 原版是 ComputeModuleEffect 把三个 TOTAL_PERCENTAGE_*_BONUS_INT 写回机器的 tag，
        /// 周期函数再读出来 —— 一写一读绕一圈。咱们没有 tag 表，直接把 struct 传下去。
        /// </summary>
        public static ModuleSummary SummarizeModules(MachineState st)
        {
            var s = new ModuleSummary();
            if (st == null || st.moduleGrid == null) return s;

            List<GameItem> items = st.moduleGrid.childItems;
            for (int i = 0; i < items.Count; i++)
            {
                GameItem item = items[i];
                if (item == null || item.def == null) continue;
                ModuleTrait m = item.def.GetTrait<ModuleTrait>();
                if (m == null) continue;   // 模组格只可能收进带 ModuleTrait 的东西，这里只是兜底

                s.count++;
                s.performance += m.performanceBonus;
                s.efficiency += m.efficiencyBonus;
                s.quality += m.qualityBonus;

                if (m.moduleType == ModuleKind.Chem) s.chemCount++;

                switch (m.effect)
                {
                    case ModuleEffect.Stabilizer: s.hasStabilizer = true; break;
                    case ModuleEffect.PositiveFilter: s.hasPositiveFilter = true; break;
                    case ModuleEffect.NegativeFilter: s.hasNegativeFilter = true; break;
                    case ModuleEffect.Precision: s.hasPrecision = true; break;
                    case ModuleEffect.YieldBonus:
                        if (s.yieldSources == null)
                        {
                            s.yieldSources = new List<int>();
                            s.yieldTargets = new List<string>();
                        }
                        s.yieldSources.Add(m.yieldBonus);
                        s.yieldTargets.Add(m.targetHarvestId);
                        break;
                }
            }
            return s;
        }

        /// <summary>
        /// 品质轴的生效值。对应原版 <c>ModuleHelper.GetAjustedQuality</c>：
        /// 加成合计先除以机器的品质比例（DNA 台 MACHINE_QUALITY_RATIO_INT = 2），
        /// 比例 ≤0 直接不给 —— 那是原版"这台机器不吃品质"的写法。
        /// </summary>
        public static int AdjustedQuality(ModuleSummary modules, int qualityRatio)
        {
            if (qualityRatio <= 0) return 0;
            return modules.quality / qualityRatio;
        }

        /// <summary>
        /// 收不收进模组格。两个条件：<b>是模组</b>、类型对得上这台机器。
        ///
        /// 原版 SetupModuleBay 的允许列表就是两根字符串（"MODULE_TYPE_UNIVERSAL" + 机器类型），
        /// 道理一样：通用模组哪都能插，专属模组只进自己的机器。
        /// </summary>
        public static bool AcceptsModuleSlot(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null || item.def == null) return false;
            ModuleTrait m = item.def.GetTrait<ModuleTrait>();
            if (m == null) return false;

            ModuleKind wanted;
            switch (t.kind)
            {
                case MachineKind.Blender: wanted = ModuleKind.Chem; break;
                case MachineKind.Hydroponic: wanted = ModuleKind.Hydroponic; break;
                case MachineKind.DnaManipulator: wanted = ModuleKind.DnaManipulator; break;
                // 净水器没有专属模组 —— 原版它就只允许 MODULE_TYPE_UNIVERSAL 一种。
                case MachineKind.WaterPurifier: return m.moduleType == ModuleKind.Universal;
                default: return false;   // 这几台没开模组槽
            }
            return m.moduleType == ModuleKind.Universal || m.moduleType == wanted;
        }

        /// <summary>
        /// 模组栏的说明行：这台机器身上插着的模组现在<b>实际生效</b>的是什么。
        /// 三轴写合计，附加效果逐件写 —— 玩家不该去翻数据表才知道模组干了什么。
        /// 没插模组返回空串，面板就不画这一行。
        /// </summary>
        public static string DescribeModules(MachineState st)
        {
            ModuleSummary m = SummarizeModules(st);
            if (m.count == 0) return "";

            var parts = new List<string>();
            if (m.performance != 0)
                parts.Add("速度 " + Signed(m.performance) + "%");
            if (m.efficiency != 0)
                parts.Add("省电 " + Signed(m.efficiency) + "%");
            if (m.quality != 0)
                parts.Add("品质 " + Signed(m.quality) + "%");

            // 化学模组的收益是损耗档位，直接报表上的数 —— 玩家关心的是"磨一次少多少"。
            if (m.chemCount > 0)
                parts.Add("研磨损耗 " + Mathf.RoundToInt(BlendLoss(m.chemCount)) + "%");

            if (m.yieldSources != null)
            {
                for (int i = 0; i < m.yieldSources.Count; i++)
                {
                    string target = i < m.yieldTargets.Count ? m.yieldTargets[i] : null;
                    parts.Add(string.IsNullOrEmpty(target)
                        ? "产量 +" + m.yieldSources[i]
                        : "产量 +" + m.yieldSources[i] + "（" + target + "）");
                }
            }

            if (m.hasStabilizer) parts.Add("抽离保种子");
            if (m.hasPositiveFilter && m.hasNegativeFilter) parts.Add("过滤池被筛空");
            else if (m.hasPositiveFilter) parts.Add("只抽正面");
            else if (m.hasNegativeFilter) parts.Add("只抽负面");
            if (m.hasPrecision) parts.Add("指定抽取");

            return string.Join(" · ", parts);
        }

        /// <summary>带符号的百分数：+16 / -8。0 不会被传进来（调用方都判了 != 0）。</summary>
        private static string Signed(int value)
        {
            return (value > 0 ? "+" : "") + value;
        }

        // ─────────── 装东西：能不能收 ───────────

        /// <summary>
        /// 这台机器收不收这件当原料（进料网格）。
        ///
        /// 判据照原版 <c>ContainerHelper.CanContainerStoredItem</c>：只挡机器
        /// （原版还挡背包和未拥有的东西，我们没有那两套概念）。
        /// **不在这里判 blendable** —— 原版是"什么都能丢进进料口，磨的时候只吃
        /// BLENDABLE 的那几件"，所以丢一只瓶子进去它也就在那儿待着。
        /// 门口的规矩比"能不能磨"宽，玩家不会因为拖错一次就被弹回来。
        /// </summary>
        public static bool AcceptsInput(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null) return false;
            if (t.kind != MachineKind.Blender) return false;

            // 工具不能当料。少了这一句，斧头拖到研磨机上会被吃掉 ——
            // 它没有成分表，磨完产出 0，玩家只会发现"斧头不见了"。
            return !IsMachine(item) && !IsTool(item);
        }

        /// <summary>
        /// 收不收进**主容器槽**。两个条件：是液体容器、槽还空着。
        ///
        /// 槽只有一个位置（GameSlotInventory 的语义），所以这里不存在"第几件"的问题 ——
        /// 空着就收，占着就拒。
        /// </summary>
        public static bool AcceptsContainerSlot(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null || !LiquidSystem.IsContainer(item)) return false;

            // 操作台没有容器槽（EnsureSlots 那边不长它）。这里也挡住，否则"拖到机器身上"
            // 那条路会以为收下了、实际 AcceptInto(null) 什么也没做，物品弹回原处但亮着绿光。
            if (t.kind == MachineKind.DnaManipulator) return false;

            MachineState st = StateOf(machine);
            if (st == null || st.containerSlot == null) return true;
            return st.containerSlot.childItem == null;
        }

        /// <summary>收不收进馏出瓶位（只有蒸发机有这个槽）。</summary>
        public static bool AcceptsDistillateSlot(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null || !LiquidSystem.IsContainer(item)) return false;
            if (t.kind != MachineKind.Evaporator) return false;

            MachineState st = StateOf(machine);
            if (st == null || st.distillateSlot == null) return true;
            return st.distillateSlot.childItem == null;
        }

        /// <summary>
        /// 收不收进电池槽。
        ///
        /// 判据是"这件东西是电池"（挂 <see cref="PowerCellTrait"/>），不看它还剩几格电 ——
        /// 空电池也该放得进去，不然玩家没法把一块跑干的电池取出来换掉：
        /// 槽被占着，新电池进不来，旧电池又"因为没电所以不算电池"，就死锁了。
        ///
        /// "哪台机器有电池槽"跟着 **powerPerCycle** 走，不硬编码 kind。
        /// 以前这里写的是 `kind != Evaporator → false`，和建槽那边（按 powerPerCycle）
        /// 是两套判据：给水培机加上耗电以后，它会长出电池槽、面板也说"电池格是空的"，
        /// 但电池永远放不进去 —— 槽是个假的。
        /// </summary>
        public static bool AcceptsPowerSlot(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null || !PowerCellTrait.IsCell(item)) return false;
            if (t.powerPerCycle <= 0) return false;

            MachineState st = StateOf(machine);
            if (st == null || st.powerSlot == null) return true;
            return st.powerSlot.childItem == null;
        }

        /// <summary>收不收进种子槽（水培机和 DNA 操作台都有这个槽）。
        /// 判据是"这件物品能不能当种子"——即 defId 在作物表里查得到，
        /// 并且创建时确实挂上了 <see cref="GrowthState"/>（见 ItemDefinition.Create）。
        /// 槽空着就收，占着就拒。
        /// </summary>
        public static bool AcceptsSeedSlot(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null) return false;
            if (t.kind != MachineKind.Hydroponic && t.kind != MachineKind.DnaManipulator) return false;
            if (PlantTable.Get(item.defId) == null) return false;
            if (item.GetState<GrowthState>() == null) return false;

            MachineState st = StateOf(machine);
            if (st == null || st.seedSlot == null) return true;
            return st.seedSlot.childItem == null;
        }

        /// <summary>
        /// 这台机器里有没有"能砍的植株"。
        ///
        /// 判据只有一条：它是水培机，且种子槽里有东西。不看 growing —— 死掉/已结束的植株
        /// 恰恰<b>最需要</b>被砍掉：一年生收完现在会自动清槽（见 GrowthEngine.Harvest），
        /// 但枯死的、以及玩家中途不想要的多年生，只能靠砍。
        ///
        /// 拖拽时每帧都会问，所以这里只做字段读取，不建状态、不分配。
        /// </summary>
        public static bool HasPlantToChop(GameItem machine)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || t.kind != MachineKind.Hydroponic) return false;

            MachineState st = StateOf(machine);
            return st != null && st.seed != null;
        }

        /// <summary>
        /// 砍掉植株：把种子从槽里取出来销毁，机器回待命。
        ///
        /// 对应原版 <c>HydroponicHelper.RemovePlantFromHydroponic</c>：
        /// <code>
        /// MachineHelper.UnlockModuleInv(hydroponic);
        /// MachineProgressHelper.FinishProgressTypeMachine(hydroponic);
        /// gameItem.mayInventoryRemoveItemFunc = (_, _) =&gt; true;
        /// gameItem.Destroy();
        /// </code>
        ///
        /// <b>不返还任何东西</b> —— 砍就是砍。回种是收获的产出，不是砍的产出；
        /// 想要种子就去收，收完槽里会空出来（多年生则继续结果）。
        ///
        /// 和 <see cref="GrowthEngine"/> 一年生收获后的清槽是同一套动作，
        /// 区别只在"谁触发"：那边是收完自动，这边是玩家拿斧头砍。
        /// </summary>
        public static bool RemovePlant(GameItem machine)
        {
            if (!HasPlantToChop(machine)) return false;

            MachineState st = StateOf(machine);
            GameItem seed = st.seed;
            if (seed == null) return false;

            if (st.seedSlot != null) st.seedSlot.Expel(seed);
            seed.Destroy();

            // 机器回待命。不这么做的话，面板会留在"运行中"、进度条停在半截，
            // 而槽里已经没有东西可长了 —— 那个状态没有出口。
            st.running = false;
            st.progress = 0f;
            return true;
        }

        /// <summary>
        /// 收不收进输入磁盘槽。只收<b>写好的</b>磁盘 —— 空白盘没有特性可写，放这儿只会
        /// 让机器一直说"这块盘上什么都没有"。
        /// </summary>
        public static bool AcceptsDiskSlot(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null || t.kind != MachineKind.DnaManipulator) return false;
            if (!DnaDisk.IsWritten(item)) return false;

            MachineState st = StateOf(machine);
            if (st == null || st.diskSlot == null) return true;
            return st.diskSlot.childItem == null;
        }

        /// <summary>
        /// 收不收进产出磁盘槽。空白盘和已写盘都收：
        ///   · 空白盘 —— 等着被抽一条特性写上去；
        ///   · 已写盘 —— 等着给盘上那条特性<b>补次数</b>（原版 AddDiskUses 那条路）。
        /// </summary>
        public static bool AcceptsDiskOutputSlot(GameItem machine, GameItem item)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null || item == null || t.kind != MachineKind.DnaManipulator) return false;
            if (!DnaDisk.IsDisk(item)) return false;

            MachineState st = StateOf(machine);
            if (st == null || st.diskOutputSlot == null) return true;
            return st.diskOutputSlot.childItem == null;
        }

        /// <summary>容器类的槽（主容器或馏出瓶）任意一个还能收。拖到机器身上时用它。</summary>
        public static bool AcceptsContainer(GameItem machine, GameItem item)
        {
            return AcceptsContainerSlot(machine, item) || AcceptsDistillateSlot(machine, item);
        }

        /// <summary>
        /// 能不能收下（原料、容器、模组）。拖拽时用它决定"这件东西能不能落到机器上"。
        ///
        /// 这里比 <see cref="AcceptsInput"/> 多问一句"网格还有没有位置"：
        /// 进料口的规矩（不收机器）和"装得下"是两件事，前者是规则、后者是容量。
        /// 不问这一句的话，进料塞满之后拖上去照样亮绿，松手却什么都不会发生。
        /// 直接拖进格子那条路不用管：网格自己的 TryInventorySlot 本来就判空间。
        ///
        /// <b>模组必须排在进料之前问</b>：<see cref="AcceptsInput"/> 只挡机器，
        /// 一只化学模组在它眼里就是"能磨的原料" —— 先问进料，模组就会掉进原料堆，
        /// 被研磨机当料打掉。这也正是"模组拖到机器身上没反应"的老原因：
        /// 水培机和净水器根本没有进料口，四条判定全 false，拖上去连绿光都不亮。
        /// </summary>
        public static bool CanPut(GameItem machine, GameItem item)
        {
            if (AcceptsContainer(machine, item)) return true;
            if (AcceptsPowerSlot(machine, item)) return true;
            if (AcceptsSeedSlot(machine, item)) return true;
            if (AcceptsDiskSlot(machine, item)) return true;
            if (AcceptsDiskOutputSlot(machine, item)) return true;

            if (AcceptsModuleSlot(machine, item))
            {
                MachineState mst = StateOf(machine);
                return mst == null || mst.moduleGrid == null || mst.moduleGrid.TryFindOneValidSlot(item) != null;
            }

            if (!AcceptsInput(machine, item)) return false;

            MachineState st = StateOf(machine);
            if (st == null || st.inputGrid == null) return true;
            return st.inputGrid.TryFindOneValidSlot(item) != null;
        }

        // ─────────── 装东西：收下 ───────────

        /// <summary>
        /// 把一件东西放进机器。顺序照原版的 slotPriorityFunc：容器(3) → 馏出(2) → 进料(2)。
        ///
        /// 瓶子两个槽都收得下，先问容器，它就不会掉进原料堆；
        /// 蘑菇不是液体容器，前两个都拒，最后落到进料网格。
        ///
        /// 模组插在进料<b>之前</b>：理由和 <see cref="CanPut"/> 那条一样 ——
        /// 进料口只挡机器，化学模组在它眼里是能磨的料。顺序反了，模组会被当原料吃掉。
        ///
        /// 这是"拖到机器身上"那条路的落点。面板上直接拖进某个格子的走的是
        /// 容器自己的 TryAcceptOnce —— 两条路最后都落到同一个格子里，没有第二套状态。
        /// </summary>
        public static bool TryPut(GameItem machine, GameItem item)
        {
            MachineState st = EnsureState(machine);
            if (st == null || item == null || ReferenceEquals(machine, item)) return false;

            if (AcceptsContainerSlot(machine, item) && AcceptInto(st.containerSlot, item)) return true;
            if (AcceptsDistillateSlot(machine, item) && AcceptInto(st.distillateSlot, item)) return true;
            if (AcceptsPowerSlot(machine, item) && AcceptInto(st.powerSlot, item)) return true;
            if (AcceptsSeedSlot(machine, item) && AcceptInto(st.seedSlot, item)) return true;

            // 磁盘：先问输入槽（写好的盘 → 准备 apply），再问产出槽（空白盘 / 待补次数的盘）。
            // 顺序有讲究：一块写好的盘拖上去，默认是"我要把它写进种子"，不是"我要给它补次数"。
            if (AcceptsDiskSlot(machine, item) && AcceptInto(st.diskSlot, item)) return true;
            if (AcceptsDiskOutputSlot(machine, item) && AcceptInto(st.diskOutputSlot, item)) return true;

            if (AcceptsModuleSlot(machine, item) && AcceptInto(st.moduleGrid, item)) return true;

            if (AcceptsInput(machine, item) && AcceptInto(st.inputGrid, item)) return true;
            return false;
        }

        /// <summary>塞进一个容器：让它自己找第一个放得下的位置。</summary>
        private static bool AcceptInto(GameInventory inventory, GameItem item)
        {
            if (inventory == null) return false;
            inventory.TryAcceptAll(item);
            return ReferenceEquals(item.parentInventory, inventory);
        }

        // ─────────── DNA 操作台：计划 ───────────
        //
        // 操作台和其他机器最大的不同：**它做什么由槽里的东西决定，不由旋钮决定**。
        // 摆一块写好的盘就是"写入"，摆一块空白盘就是"抽取"，两块都有时写入优先。
        // 所以"能不能跑"和"要跑什么"是同一个问题的两面，收成一个 PlanDna 返回。
        //
        // 原版是同一个结构（MachineDnaManipulator.PlanOperation 返回 OperationPlan），
        // 连判定的顺序都一样：seed → input disk → output disk。

        public enum DnaOperationKind
        {
            None = 0,
            /// <summary>把磁盘上的特性写进种子。</summary>
            Apply = 1,
            /// <summary>从种子抽一条特性写到磁盘上。</summary>
            Extract = 2,
        }

        /// <summary>
        /// DNA 台的品质比例。原版 <c>MACHINE_QUALITY_RATIO_INT = 2</c>：品质模组的
        /// 合计加成先除以 2 才进成功率。
        ///
        /// 只有这一条轴对操作台有效。性能轴的正规用法是折周期 —— 工作量 ÷ 每周期推进量
        /// = 要跑几拍（见净水器那种按周期结算的机器）。操作台按一次就把这一次做完，
        /// 没有周期结算，所以这条轴在这台机器上不接、也不另找用途，见 <see cref="TryStart"/>。
        /// </summary>
        public const int DnaQualityRatio = 2;

        /// <summary>成功率夹回 [5, 100]。品质模组可以救回 5% 的保底线，但冲不过 100。</summary>
        public static int ClampedChance(int chance)
        {
            if (chance < PlantGenetics.OPERATION_MIN_SUCCESS) return PlantGenetics.OPERATION_MIN_SUCCESS;
            if (chance > 100) return 100;
            return chance;
        }

        /// <summary>按极性筛池。negative = true 留负面特性，false 留非负面。对应原版 GetExtractionFilter。</summary>
        private static List<PlantTrait> OnlyPolarity(List<PlantTrait> pool, bool negative)
        {
            var list = new List<PlantTrait>(pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null && pool[i].IsNegative == negative) list.Add(pool[i]);
            }
            return list;
        }

        /// <summary>一次操作的全部内容。按下那一刻算好、当场结算，没有中途。</summary>
        public struct DnaPlan
        {
            public DnaOperationKind operation;
            public PlantTrait trait;
            public GameItem disk;

            /// <summary>成功率（%）。</summary>
            public int chance;

            /// <summary>不能开跑的原因。null = 可以。</summary>
            public string blocked;

            public bool canRun { get { return blocked == null && operation != DnaOperationKind.None; } }
        }

        /// <summary>
        /// 算出这一次要做什么。返回的东西<b>同时</b>回答"能不能跑"（blocked 为 null）
        /// 和"跑起来是什么"（operation / trait / chance）。
        ///
        /// 副作用只有一个：<b>空白盘时会预先抽定一条特性</b>。这在原版里也是这样
        /// （PlanOperation 里直接调 PickRandomTrait），不这么做的话，面板每帧算一次计划
        /// 就会每帧换一个目标。
        ///
        /// 计划里<b>没有"要跑多久"</b>。原版一次操作要跑 20 + 4×复杂度 个周期，
        /// 我们这台机器改成一按即结算 —— 它不吃电、不占天、不参与任何别的系统，
        /// 留着周期数只会让面板多报一个不起作用的数字。
        /// </summary>
        public static DnaPlan PlanDna(GameItem machine)
        {
            var plan = new DnaPlan();
            MachineState st = StateOf(machine) ?? new MachineState();

            if (st.seed == null)
            {
                plan.blocked = "先放一颗种子（拖种子到种子格）";
                return plan;
            }

            GrowthState growth = st.seed.GetState<GrowthState>();
            PlantDef def = growth != null ? PlantTable.Get(growth.plantId) : null;
            if (growth == null || def == null)
            {
                plan.blocked = "种子格里不是种子";
                return plan;
            }

            // 模组加成只有品质轴进得来：品质比例 2 缓冲（原版 MACHINE_QUALITY_RATIO_INT），
            // 模组上写的百分比先除以 2 再生效 —— 两件 +8 品质模组对操作台就是
            // +8 个百分点，不是 +16。
            MachineJobs.ModuleSummary modules = SummarizeModules(st);
            plan.chance = ClampedChance(PlantGenetics.SuccessChance(growth, def) +
                                        AdjustedQuality(modules, DnaQualityRatio));

            // ① 输入槽有写好的盘 → 写入。
            GameItem inDisk = st.disk;
            if (DnaDisk.IsWritten(inDisk))
            {
                PlantTrait trait = DnaDisk.TraitOf(inDisk);
                plan.operation = DnaOperationKind.Apply;
                plan.trait = trait;
                plan.disk = inDisk;

                if (trait == null)
                {
                    plan.blocked = "磁盘上记的特性在表里查不到（数据改过？）";
                    return plan;
                }

                string why;
                if (!PlantGenetics.CanApply(growth, def, trait, out why)) plan.blocked = why;
                return plan;
            }

            // ② 产出槽有盘 → 抽取。
            GameItem outDisk = st.diskOutput;
            if (outDisk != null)
            {
                if (!DnaDisk.IsDisk(outDisk))
                {
                    plan.blocked = "产盘格里放的不是磁盘";
                    return plan;
                }

                plan.operation = DnaOperationKind.Extract;
                plan.disk = outDisk;

                // 盘上已经写着某条 → 这次是给它补次数，抽的必须是同一条。
                // 原版这条规矩写在 CanExtractOntoDisk 里：种子上没有这条就拦下来，
                // 免得"抽出来一条，写回去却是另一条"。
                PlantTrait onDisk = DnaDisk.TraitOf(outDisk);
                if (onDisk != null)
                {
                    if (onDisk.locked)
                    {
                        plan.blocked = onDisk.displayName + " 不能抽离（只能天生带有）";
                        return plan;
                    }
                    if (PlantGenetics.GetTraitRank(growth, onDisk.id) <= 0)
                    {
                        plan.blocked = "这粒种子上已经没有 " + onDisk.displayName + " 了";
                        return plan;
                    }
                    plan.trait = onDisk;
                    return plan;
                }

                // 空白盘：抽离池先过过滤器模组，再按玩家指定抽（需要精度模组）；没指定就随机。
                //
                // 三层规矩，对应原版 GetExtractionFilter 那一串：
                //   ① 正负过滤器同时插着 → 池被筛空，什么都抽不出来（原版返回 (_, _) => false）；
                //   ② 只插一个 → 池里只留对应极性的特性；
                //   ③ 精度模组在位才认 dnaPickTraitId —— "指定抽取"是精度模块买来的能力，
                //      不是面板白送的。没插就退回随机，选择器成了摆设。
                List<PlantTrait> pool = PlantGenetics.ExtractableTraits(growth);
                if (modules.hasPositiveFilter && modules.hasNegativeFilter)
                {
                    plan.blocked = "正负过滤器同时生效，抽离池被筛空了（拔掉一个再试）";
                    return plan;
                }
                if (modules.hasPositiveFilter)
                {
                    pool = OnlyPolarity(pool, false);
                }
                else if (modules.hasNegativeFilter)
                {
                    pool = OnlyPolarity(pool, true);
                }

                if (pool.Count == 0)
                {
                    plan.blocked = "这粒种子上没有可抽离的特性" +
                                   (modules.hasPositiveFilter || modules.hasNegativeFilter
                                        ? "（或都被过滤器筛掉了）"
                                        : "");
                    return plan;
                }

                plan.trait = PlantGenetics.PickFromPool(pool,
                    modules.hasPrecision ? st.dnaPickTraitId : null);
                if (plan.trait == null) plan.blocked = "这粒种子上没有可抽离的特性";
                return plan;
            }

            plan.blocked = "放一块磁盘（写好的盘用来写入，空白盘用来抽取）";
            return plan;
        }

        /// <summary>
        /// 把计划写进状态。<b>返回 false 表示计划跑不了</b>（调用方不该启动）。
        ///
        /// 计划在"按下按钮 → 立刻结算"这同一次调用里活，看起来可以不存；
        /// 但还是写进状态，因为结算那一层（FinishDna）是照状态读的，
        /// 面板上的指纹也靠这几个字段判断"这一次做的是什么"。
        /// </summary>
        private static bool StartDnaOperation(GameItem machine, MachineState st)
        {
            DnaPlan plan = PlanDna(machine);
            if (!plan.canRun) return false;

            st.dnaOperation = plan.operation == DnaOperationKind.Apply ? "apply" : "extract";
            st.dnaTraitId = plan.trait != null ? plan.trait.id : "";
            st.dnaSuccessChance = plan.chance;
            return true;
        }

        // ─────────── 启动 / 停止 ───────────

        /// <summary>
        /// 现在为什么不能跑。null = 可以启动。
        ///
        /// 返回的字符串直接显示在面板上，所以写的是人能看懂的话，
        /// 而不是 "ERR_NO_CONTAINER" 这种等着被翻译的东西。
        /// </summary>
        public static string BlockedReason(GameItem machine)
        {
            MachineTrait t = TraitOf(machine);
            if (t == null) return "这不是机器";

            // 从来没有被碰过的机器没有状态，按"空机器"算 —— 否则面板会显示一句
            // 「还没有内容」，像是在说数据坏了，而它真正缺的是容器。
            // 空状态里的槽位是 null / 空，下面那些读法全都 null 安全。
            MachineState st = StateOf(machine) ?? new MachineState();

            switch (t.kind)
            {
                case MachineKind.Blender:
                {
                    if (st.container == null) return "先放一个容器（拖一瓶到容器格）";
                    if (LiquidSystem.CapacityUl(st.container) <= 0) return "这件容器装不了液体";
                    if (st.inputCount == 0) return "进料是空的（拖原料进进料格）";
                    if (LiquidSystem.IsFull(st.container)) return "容器已经满了";
                    if (!HasBlendable(st)) return "进料里没有可研磨的东西";
                    return null;
                }

                case MachineKind.Evaporator:
                {
                    if (st.container == null) return "先放一个容器";
                    if (st.distillate == null) return "再放一个馏出瓶";
                    // 电排在液体前面判：一瓶该抽的料配着一块空电池，真正的拦路虎是电，
                    // 先说"容器里没有可挥发的组分"会让玩家去翻液体，白费一轮。
                    if (st.powerCell == null) return "电池格是空的（拖一块能量电池进去）";
                    if (!PowerCell.HasPower(st.powerCell)) return "电池没电了（换一块）";
                    if (LiquidSystem.IsEmpty(st.container)) return "容器里没有液体";
                    if (LiquidSystem.IsFull(st.distillate)) return "馏出瓶已经满了";
                    if (!HasEvaporative(st.container)) return "容器里没有可挥发的组分";
                    return null;
                }

                case MachineKind.Heater:
                {
                    if (st.container == null) return "先放一个容器（拖一瓶到容器格）";
                    if (LiquidSystem.CapacityUl(st.container) <= 0) return "这件容器装不了液体";
                    if (LiquidSystem.IsEmpty(st.container)) return "容器里没有液体";
                    if (st.mode <= 0) return "旋钮在「关闭」档，拨到保温或加热";
                    return null;
                }

                case MachineKind.ChemFinisher:
                {
                    if (st.container == null) return "先放一个容器（把那一瓶液体拖进容器格）";
                    if (LiquidSystem.IsEmpty(st.container)) return "容器里没有液体";

                    // 配方必须自己选 —— 原版也是这个规矩（机器身上那个 SELECTED_CHEM_ID_TAG）。
                    // 不自动猜"这瓶大概能做啥"：一瓶液体常常同时满足两条配方（比如纯度不同的
                    // 同一味药），替玩家猜等于替他做决定。
                    if (string.IsNullOrEmpty(st.selectedProcedureId)) return "还没选配方（左边「配方」栏选一个）";

                    ChemProcedure procedure = ChemProcedureDirectory.Get(st.selectedProcedureId);
                    if (procedure == null)
                    {
                        return "选中的配方「" + st.selectedProcedureId + "」在流程表里查不到";
                    }

                    string why = ChemProcedureRules.BlockedReason(
                        LiquidSystem.State(st.container) != null ? LiquidSystem.State(st.container).contents : null,
                        procedure);
                    if (why != null) return why;

                    // 产出格满了就明确说，别让玩家按了没反应。
                    // 这里只按"格数"粗判（24 格），不按形状精算 —— 精算要造一件产物出来试摆放，
                    // 而这句判断每秒都会被面板问一次。真塞不下时 Finish 会拒绝出料、宁可不动。
                    if (st.outputGrid == null) return "产出格没建起来";
                    if (st.outputCapacity > 0 && st.outputCount >= st.outputCapacity)
                    {
                        return "产出格满了（先把里面的东西拿走）";
                    }

                    return null;
                }

                case MachineKind.Hydroponic:
                {
                    // 电排在水和种子前面：原版 GetGrowStatus 的顺序就是"没水没电 → 没电 → 没水 → 等种子"。
                    // 一台没装电池的水培机，先说"水槽是空的"会让玩家去倒水，倒完还是不动。
                    if (st.powerSlot != null && st.powerCell == null) return "电池格是空的（拖一块能量电池进去）";
                    if (st.powerCell != null && !PowerCell.HasPower(st.powerCell)) return "电池没电了（换一块）";
                    if (st.container == null) return "先放一个水槽（拖液体容器到水槽格）";
                    if (!LiquidSystem.IsContainer(st.container)) return "水槽格里的不是液体容器";
                    // 判"有没有水"必须看**装量**，不能看"有没有 state"：
                    // 屏幕上的容器一定有 state（GameItemElement 构造时会 EnsureState 一份空的，
                    // 好让 onChanged 订阅落得下去），于是"state == null"在游戏里永远为 false，
                    // 空水槽会被当成有水直接开跑。纯数据物品上这个判断碰巧成立，所以测试也没抓到。
                    if (LiquidSystem.IsEmpty(st.container)) return "水槽是空的（先倒水进去）";
                    if (st.seed == null) return "再放一颗种子（拖种子到种子格）";
                    GrowthState growth = st.seed.GetState<GrowthState>();
                    if (growth == null) return "种子格里不是种子";
                    if (!growth.growing) return "植株已经结束生长（拿斧头砍掉，或直接拖走）";

                    // 水够不够跑完这一个周期。原版 MachineHydroponic.CanWater 就是这一句：
                    // 容器里剩余的水 >= 这株每周期要喝的，不然机器不转、状态写「没水」。
                    // 以前没有这条，水喝干了还在"生长"，只是每步给一次缺水伤害 ——
                    // 玩家看到的是"没水也能长，就是血一直掉"，跟"该加水"这件事对不上。
                    PlantDef hydroDef = PlantTable.Get(growth.plantId);
                    int waterNeed = PlantGenetics.WaterUsePerCycle(growth, hydroDef);
                    int waterHave = LiquidSystem.AmountUlOf(st.container, "water");
                    if (waterNeed > 0 && waterHave < waterNeed)
                    {
                        return "水不够一周期（要 " + (waterNeed / 1000f).ToString("0.#") + "ml，水箱里只剩 "
                             + (waterHave / 1000f).ToString("0.#") + "ml）";
                    }

                    // 产物要落进产出格。格子满了就别让它继续长 —— 否则"长熟了但塞不下"
                    // 这一周期会白跑，玩家看到进度条满了却什么也没有。
                    // 只按格数粗判（和成型机同一套写法）：真塞不下时 Harvest 会拒绝出料、
                    // 让植株停在成熟态，等玩家清格子。
                    if (st.outputGrid == null) return "产出格没建起来";
                    if (st.outputCapacity > 0 && st.outputCount >= st.outputCapacity)
                    {
                        return "产出格满了（先把里面的东西拿走）";
                    }

                    return null;
                }

                case MachineKind.DnaManipulator:
                {
                    // 这里把"能不能跑"完全交给计划 —— 判据只写一遍。
                    // 面板、启动、Tick 三处问的都是这一句，不会出现"面板说能按、按了没反应"。
                    return PlanDna(machine).blocked;
                }

                case MachineKind.WaterPurifier:
                {
                    // 电排在液体前面判：空瓶子配没电的电池，先说"没电"，
                    // 玩家换电池才有事做；先说"没水"他会去翻液体，白费一轮。
                    if (st.container == null) return "先放一个容器（拖一瓶到容器格）";
                    if (st.powerCell == null) return "电池格是空的（拖一块能量电池进去）";
                    if (!PowerCell.HasPower(st.powerCell)) return "电池没电了（换一块）";
                    if (LiquidSystem.IsEmpty(st.container)) return "容器里没有液体";
                    if (LiquidSystem.AmountUlOf(st.container, "water") <= 0) return "容器里没有水（净的是水，不是别的液体）";
                    if (LiquidSystem.TotalUl(st.container) <= LiquidSystem.AmountUlOf(st.container, "water"))
                        return "没什么可净化的（罐里只有水）";
                    return null;
                }

                default:
                    return "这台机器没有循环";
            }
        }

        public static bool CanStart(GameItem machine)
        {
            return BlockedReason(machine) == null;
        }

        public static bool TryStart(GameItem machine)
        {
            if (!CanStart(machine)) return false;

            MachineTrait t = TraitOf(machine);
            // 加热器没有"开始"这个动作：档位一拨就在烧（原版炉子上也只有旋钮，没有开关）。
            // 这里挡一道，免得 running 被设成 true、面板显示"运行中"，实际什么都没在推进。
            if (t != null && t.kind == MachineKind.Heater) return false;

            MachineState st = EnsureState(machine);
            if (st == null) return false;

            // DNA 操作台是一次性动作：按下 → 当场结算 → 结束。不进 running、不留 progress。
            //
            // 它和任何"随时间推进"的系统都不接壤 —— 不吃电、不占天、没有后续状态，
            // 所以"跑二十几个周期"只是在拖玩家时间，不会和别的玩法产生交互。
            // 计划算不出来（盘不对、特性冲突）就当按了没反应，原因由 BlockedReason
            // 写在面板状态行上，不弹窗。
            if (t != null && t.kind == MachineKind.DnaManipulator)
            {
                if (!StartDnaOperation(machine, st)) return false;
                RunCycle(machine);   // → RunDna → FinishDna，一次做完
                Stop(machine);
                return true;
            }

            // 水培机同理：按一次 = 把这一茬长完（长到熟 / 水不够 / 电没了 / 产出格满了就停）。
            // 面板上不再有"运行中 43%"，玩家按下去看到的是结果。
            //
            // 和 DNA 的差别只在"停在哪"：DNA 是一次结算，水培是一直结到跑不动为止，
            // 所以中间那些成本（每周期扣水、扣电、缺水掉血）一分都没少算，
            // 只是不再摊在玩家眼前的那几分钟里。
            if (t != null && t.kind == MachineKind.Hydroponic)
            {
                RunHydroponicToResult(machine);
                Stop(machine);
                return true;
            }

            st.running = true;
            st.progress = 0f;

            // 研磨机没有"进度"：按下去就是把料一次吃完，磨完立刻停。
            // 原版 MachineBlender 的按钮回调也是同一形状 —— 遍历一遍 inputGrid 把成分灌进容器，
            // 中间没有任何"正在研磨 43%"的状态。所以这里直接把这一个周期跑掉，
            // 不留 running，面板上也就永远看不到半格进度条。
            //
            // 成型机同理：原版那个「输出」按钮就是一次性动作（MachineChemFinisher 里
            // 按钮回调直接 TransferLiquidToChem + TryAcceptAll），没有周期。
            if (t != null && (t.kind == MachineKind.Blender || t.kind == MachineKind.ChemFinisher))
            {
                RunCycle(machine);
                Stop(machine);
            }
            return true;
        }

        public static void Stop(GameItem machine)
        {
            MachineState st = StateOf(machine);
            if (st == null) return;

            st.running = false;
            st.progress = 0f;
        }

        // ─────────── 推进 ───────────

        /// <summary>
        /// 每帧推一次。返回 true 表示这一帧跑完了至少一个周期（面板据此刷新液量）。
        ///
        /// 周期走满只执行**一个**周期，剩下的时间留在 progress 里。
        /// 不做 while 循环：一帧要跑两个周期意味着 cycleSeconds 填得比帧间隔还小，
        /// 那是配置错误，让它慢慢追就好，别在掉帧时把整批料一口气吃完。
        /// </summary>
        public static bool Tick(GameItem machine, float deltaTime)
        {
            MachineState st = StateOf(machine);
            if (st == null) return false;

            MachineTrait t = TraitOf(machine);
            if (t == null) { Stop(machine); return false; }

            // 加热器不是周期作业，是持续过程 —— 它不看 running，看档位（见 TickHeater）
            if (t.kind == MachineKind.Heater)
            {
                return TickHeater(machine, st, t as HeatingMachineTrait, deltaTime);
            }

            if (!st.running) return false;

            // 条件中途没了（容器被拖走 / 料用完了）就地停，不留半截进度
            if (BlockedReason(machine) != null) { Stop(machine); return false; }

            // 水培机不按秒推进（见 TryStart）。走到这里只有一种情况：老存档里
            // 留着 running = true 的半截生长 —— 那时它还是"每周期攒进度"的机器。
            // 对它"接着攒"= 让玩家盯着一条永远不动的条，所以一口气结完再停。
            if (t.kind == MachineKind.Hydroponic)
            {
                RunHydroponicToResult(machine);
                Stop(machine);
                return true;
            }

            st.progress += deltaTime / Mathf.Max(0.1f, t.cycleSeconds);
            if (st.progress < 1f) return false;

            int produced = RunCycle(machine);

            st.progress -= 1f;
            if (st.progress < 0f) st.progress = 0f;

            // 这一周期什么都没产出：料干了 / 瓶子满了，停。
            if (produced <= 0) Stop(machine);
            return produced > 0;
        }

        /// <summary>执行一个周期，返回产出量（µl）。0 = 什么也没发生。</summary>
        public static int RunCycle(GameItem machine)
        {
            MachineTrait t = TraitOf(machine);
            MachineState st = StateOf(machine);
            if (t == null || st == null) return 0;

            switch (t.kind)
            {
                case MachineKind.Blender:
                    return Blend(machine, st, t as BlendingMachineTrait);
                case MachineKind.Evaporator:
                    return Evaporate(machine, st, t as EvaporatingMachineTrait);
                case MachineKind.Heater:
                    // 加热不在这条路上：它不是周期作业，由 Tick → TickHeater 每秒推进。
                    // 留这个分支是为了让"漏接一个机器"这件事有个显式的落点，
                    // 而不是滚到 default 里去。
                    return 0;
                case MachineKind.Hydroponic:
                    return RunHydroponic(machine);
                case MachineKind.ChemFinisher:
                    return Finish(machine, st, t);
                case MachineKind.DnaManipulator:
                    return RunDna(machine, st);
                case MachineKind.WaterPurifier:
                    return RunPurifier(machine, st);
                default:
                    return 0;
            }
        }

        /// <summary>
        /// 水培机的一个周期，转交给 <see cref="GrowthEngine"/>。
        ///
        /// 返回值是"这一周期发生了什么"的量化信号，供 <see cref="RunHydroponicToResult"/>（以及
        /// 老存档里还在 running 的 <see cref="Tick"/>）决定是否接着跑：
        ///   · 收获：返回产量（&gt;0），面板刷一次，随后 BlockedReason 因 growing=false 挡住；
        ///   · 生长中：返回 1（周期确实推进了，但还没产出）——不能返回 0，
        ///     否则 Tick 会当成"料干了"立刻停机，植株永远长不到成熟；
        ///   · 死亡：产量 0，但这一周期也确实结算了，返回 1 让面板刷到死亡状态，
        ///     下一周期由 BlockedReason 挡住；
        ///   · **什么也没做**（水槽空了 / 没种子 / 已结束）：返回 0。
        ///
        /// 最后一条靠的是 <see cref="HydroTickResult.advanced"/>，不能只看"没产出"——
        /// "生长中"和"没干活"在产出量上是同一个数，混在一起要么机器空转不停，
        /// 要么植株长不到成熟。这条是水培和其他机器最大的不同。
        /// </summary>
        private static int RunHydroponic(GameItem machine)
        {
            HydroTickResult r = new GrowthEngine().Tick(machine);

            // 这一周期真的推进了（生长 / 收获 / 判死都算结算）才扣电。
            // 空转不扣 —— 上面 BlockedReason 已经把"没电"挡在运行之外，
            // 走到这里的都是该结算的周期；而 advanced=false 表示"什么也没做"，
            // 那种周期不该吃掉玩家的电。
            if (r.advanced)
            {
                MachineState st = StateOf(machine);
                MachineTrait t = TraitOf(machine);
                if (st != null && t != null && t.powerPerCycle > 0 && st.powerCell != null)
                    PowerCell.Consume(st.powerCell, t.powerPerCycle);
            }

            if (r.harvestedNow) return Mathf.Max(1, r.harvestCount);
            return r.advanced ? 1 : 0;
        }

        /// <summary>
        /// 按一次「培育」把这一茬一口气长完，返回跑掉的周期数。
        ///
        /// 为什么是"结到跑不动"而不是"结一个周期"：水培的结算是幂等的一串 ——
        /// 每周期扣水、扣电、算营养、判死 —— 玩家要看的是最后那株熟没熟，
        /// 中间的 22 个周期除了占时间不产生任何决定。所以压成一次。
        ///
        /// 退出条件三条，缺一条都会滚成死循环：
        ///   · <see cref="BlockedReason"/> 有话说（水不够一周期 / 电没了 / 产出格满 / 植株已结束）——
        ///     那句原因本来就是面板状态行要显示的东西，直接借过来当终止条件；
        ///   · 这一周期什么也没推进（返回 0）；
        ///   · <b>刚收了一茬就停</b>（产出格件数变了）。多年生收完会继续结果，
        ///     不在这里刹住，一口气能把好几年的果子全收进格子。
        /// </summary>
        private static int RunHydroponicToResult(GameItem machine)
        {
            MachineState st = StateOf(machine);
            if (st == null) return 0;

            int outputsBefore = st.outputCount;
            int cycles = 0;

            // 上限只是保险丝：正常一茬 = requiredProgress 个周期（十几到几十）。
            // 撞到它说明有周期在"什么都没干却说自己推进了"，宁可少长一截也别卡死游戏。
            for (; cycles < MaxInstantCycles; cycles++)
            {
                if (BlockedReason(machine) != null) break;

                int made = RunCycle(machine);
                if (made <= 0) break;
                if (st.outputCount != outputsBefore) break;
            }
            return cycles;
        }

        // ─────────── 加热 ───────────
        //
        // 这是整套机器里唯一"不是周期"的循环，值得单独讲清楚。
        //
        // 温度本身是容器（液体）的属性，读写都归 LiquidSystem —— 这里只负责算"这一秒涨多少"。
        // 别图省事直接写 liquid.tempC：那正是这次重构要断掉的那条路。

        /// <summary>
        /// 加热器的心跳。返回 true 表示这次温度动了（面板据此刷新）。
        ///
        /// **为什么加热不走 RunCycle**：原版加热器挂的是 <c>onOneSecondItemFunc</c> ——
        /// 一秒跳一次，一直跳，既没有"周期"也没有"产出"。研磨 / 蒸发是批量作业
        /// （放一批料 → 等一个周期 → 收一批产物），加热是持续过程（火一直在烧）。
        /// 硬塞进 cycleSeconds 那套会得到两个错的东西：进度条每 6 秒回到 0，
        /// 以及"这个周期没产出 → 停"，于是水烧到 40°C 就自己灭了。
        ///
        /// **为什么按秒累积，而不是 temp += 每秒增量 × deltaTime**：
        /// 原版那一步里带着一个"至少涨 1 度"的保底（见 <see cref="HeatLiquidStep"/>），
        /// 那是**每跳一次**的保底，不是每秒的速率。按 dt 摊开的话，这 1 度就变成
        /// "每帧涨 1 度"—— 60 帧下就是一秒 60 度。所以只累积时间、不改公式：
        /// 攒够 1 秒跳一次，跳的那一次逐字照抄原版。
        ///
        /// **温度写在容器上，不写在机器上**：端走一瓶 60°C 的热水，它还是 60°C；
        /// 换一瓶凉水进来，从 20°C 开始烧。
        ///
        /// **降温不在这里**：火一停，容器自己的每秒心跳就把它朝常温拉
        /// （<see cref="ChemicalReactions.CoolTowardAmbient"/>）。这里只负责在被烧的每一帧
        /// 打一个"火开着"的标记，让那一步让路 —— 升温管升、降温管降，两边不互相踩。
        /// </summary>
        public static bool TickHeater(GameItem machine, MachineState st, HeatingMachineTrait t, float deltaTime)
        {
            if (st == null || st.mode <= 0) return false;

            GameItem container = st.container;
            if (container == null) return false;
            if (LiquidSystem.IsEmpty(container)) return false;

            st.heatAccum += deltaTime;

            // 火"推得动"才算在加热 —— 打标记的条件是"还没到目标温度"。
            //
            // 三种情况分开看：
            //   · 当前 < 目标：在升温，当然算在加热（打标记）
            //   · 当前 = 目标：保温。**也要打**（含等号），否则会凉一点再烧回来，
            //     一秒一个锯齿，温度条在目标上下抖
            //   · 当前 > 目标：火推不动了 —— `HeatLiquidStep` 到温就原样返回。
            //     这时候**不打**，让自然降温接管。玩家把旋钮从 160 调到 26，
            //     意思就是"凉下来"，而不是"停在 160 什么也不做"。
            //     凉到目标以后条件变成"等于"，标记重新打上，自动转成保温。
            //
            // 原来这里是无条件打标记（原版 HandleHeating 也是），结果"调低旋钮"这个
            // 最自然的操作完全无效 —— 面板还明写着"这台机器不降温"，等于告诉玩家别等。
            // 原版只能靠档位拨到"关闭"来断火，那是它面板上只有旋钮的局限，不是设计意图。
            bool fireOn = LiquidSystem.TemperatureOf(container) <= st.targetTempC + 0.001;
            LiquidSystem.SetHeating(container, fireOn);

            double factor = st.mode >= 2
                ? (t != null ? t.modeTwoFactor : 30.0)
                : (t != null ? t.modeOneFactor : 10.0);

            bool changed = false;

            // 一帧最多补 4 跳。再多说明引擎卡了很久（断点、切场景、读盘），
            // 那种情况让它慢慢追 —— 别在恢复的那一帧把整瓶水直接烧开。
            int guard = 0;
            while (st.heatAccum >= 1f && guard < 4)
            {
                st.heatAccum -= 1f;
                guard++;

                double current = LiquidSystem.TemperatureOf(container);
                double next = HeatLiquidStep(current, st.targetTempC, LiquidSystem.TotalUl(container), factor);
                if (next <= current) continue;   // 到温了 / 没液体：这一跳不算动

                // 每次跳都重新问 LiquidSystem，而不是缓存一份 state 手改字段：
                // 温度是液体域的数据，写入口只有这一个。
                LiquidSystem.SetTempC(container, (float)next);
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// 一跳的升温量。逐字照抄原版 <c>MachineHeatingPlate.HeatLiquidOnStove</c>：
        ///
        ///   没有液体   → 原样返回（没有可加热的对象，空瓶子烧不热）
        ///   已经到温   → 原样返回（不继续涨；掉温是另一条路，见 <see cref="ChemicalReactions.CoolTowardAmbient"/>）
        ///   否则       → 涨 (目标 - 当前) × 系数/350 + 1，再夹到目标温度
        ///
        /// 这个形状值得说一句：它是"越接近目标涨得越慢"（指数逼近），**外加每跳保底 1 度**。
        /// 保底那 1 度是关键 —— 光有指数逼近，20→99 起步 2.3 度/秒看着还行，
        /// 但到 98 度时 (99-98)×10/350 只剩 0.03，玩家会以为机器坏了。
        /// 保底把尾巴变成每秒 1 度，最后一度也就 1 秒。
        ///
        /// 350 这个除数原版没解释，它的作用就是"系数 10 → 一秒走掉 1/35 的剩余温差"。
        /// </summary>
        public static double HeatLiquidStep(double currentTemp, double targetTemp, int volumeUl, double heatingFactor)
        {
            if (volumeUl <= 0) return currentTemp;
            if (currentTemp >= targetTemp) return currentTemp;

            double rise = (targetTemp - currentTemp) * (heatingFactor / 350.0) + 1.0;
            return Math.Min(currentTemp + rise, targetTemp);
        }

        // ─────────── 净水器 ───────────
        //
        // 原版 MachinePurifier 的核心搬进来。这台机器的形状值得先说清，免得把它
        // 当成"药物提纯机"：它<b>不区分</b>污染物和活性成分 —— 除水以外的任何液体
        // 都按颗粒大小从大到小被抽走、补回等体积的水，直到纯度上限。
        // 所以净水器是水质管理工具（水培进水、洗脏瓶子），不是保药的手段；
        // 真正的"提纯"那是另一台机器的事。

        /// <summary>
        /// 品质轴进纯度上限的比例。原版 <c>MACHINE_QUALITY_RATIO_INT = 2</c>，
        /// 和 DNA 台同一个软闸：品质模组合计先除以 2。
        /// </summary>
        public const int PurifierQualityRatio = 2;

        /// <summary>净水器最后才动的三种液体。它们是<b>养分</b>：水培水里的矿物不该被净化掉。
        /// 原版 REMOVED_LAST = { "mineral", "chemical_contaminant", "heavy_metal" }，照抄。</summary>
        private static readonly string[] PurifierRemovedLast = { "mineral", "chemical_contaminant", "heavy_metal" };

        /// <summary>每周期预算的体积基数上限（µl）。原版 BUDGET_VOLUME_CAP_UL = 10000000（10L）。
        /// 超大罐按 10L 算预算 —— 免得一罐 100L 的水一周期除掉 300L（不可能，但公式会失真）。</summary>
        public const int PurifierBudgetVolumeCapUl = 10000000;

        /// <summary>预算 = 体积 × 3‰ + 固定 25ml。原版 BUDGET_VOLUME_PERMILLE / BUDGET_FLAT_UL。</summary>
        public const int PurifierBudgetPerMille = 3;
        public const int PurifierBudgetFlatUl = 25000;

        /// <summary>预算总乘数。原版 REMOVAL_MULTIPLIER = 1.25。</summary>
        public const double PurifierRemovalMultiplier = 1.25;

        /// <summary>
        /// 无品质加成时的纯度上限基数。原版 BASE_MAX_PURITY = 9901 ——
        /// 光靠净水器永远到不了 10000（纯水），最后 0.99% 得靠别的手段。
        /// </summary>
        public const int PurifierBaseMaxPurity = 9901;

        /// <summary>
        /// 越脏抽得越猛：水质纯度 → 除杂预算乘数，六点分段线性插值。
        /// 原版 DIRT_BONUS_CURVE。脏水的杂质"松"，一滤一大片；干净水的残余"顽固"，
        /// 每周期只能啃一点点 —— 所以从 9800 到 3750 乘数从 ×1 涨到 ×20。
        /// </summary>
        private static readonly (int purity, double bonus)[] PurifierDirtCurve =
        {
            (9800, 1.0),
            (9400, 2.0),
            (8850, 5.0),
            (8000, 10.0),
            (6250, 15.0),
            (3750, 20.0),
        };

        public static double PurifierDirtBonus(int purity)
        {
            if (purity >= PurifierDirtCurve[0].purity) return PurifierDirtCurve[0].bonus;
            for (int i = 1; i < PurifierDirtCurve.Length; i++)
            {
                int hi = PurifierDirtCurve[i - 1].purity;
                double hiBonus = PurifierDirtCurve[i - 1].bonus;
                int lo = PurifierDirtCurve[i].purity;
                double loBonus = PurifierDirtCurve[i].bonus;
                if (purity >= lo)
                {
                    // purity=lo → t=1 → 返回 loBonus；purity=hi → t=0 → 返回 hiBonus。
                    // 方向别写反：中点（t=0.5）两种写法等值，只有端点能暴露这条 bug。
                    double t = (double)(hi - purity) / (hi - lo);
                    return hiBonus + t * (loBonus - hiBonus);
                }
            }
            return PurifierDirtCurve[PurifierDirtCurve.Length - 1].bonus;
        }

        /// <summary>
        /// 品质加成 → 纯度上限系数。加成越大系数越小（上限越接近 10000）；
        /// ≥200 时直接 0 —— 那是"这台净水器能出纯水"的档位，要三件以上品质模组。
        /// 原版 GetPurityMult。
        /// </summary>
        public static double PurifierPurityMult(int qualityBonus)
        {
            if (qualityBonus >= 200) return 0.0;
            if (qualityBonus >= 100) return 0.1;
            if (qualityBonus >= 75) return 0.2;
            if (qualityBonus >= 50) return 0.35;
            if (qualityBonus >= 25) return 0.65;
            if (qualityBonus >= 15) return 0.85;
            return 1.0;
        }

        /// <summary>这一台净水器目前的纯度上限（万分比）。品质模组抬高它。原版 GetMaxPurityCap。</summary>
        public static int PurifierMaxPurityCap(int qualityBonus)
        {
            return 10000 - (int)Math.Round(99.0 * PurifierPurityMult(qualityBonus));
        }

        /// <summary>
        /// 净水器的一个周期：把 <paramref name="container"/> 里的杂质按颗粒大小从大到小抽走，
        /// 补回等体积的水。返回实际除掉的 µl 数（0 = 什么都没除）。
        ///
        /// 两条预算线，哪条先到就停：
        ///   ① <b>周期预算</b> —— (体积×3‰ + 25ml) × (脏水乘数 + 性能加成) × 1.25；
        ///   ② <b>纯度上限</b> —— 除到 cap 为止，剩下的那点杂质机器无能为力（品质模组抬 cap）。
        ///
        /// 顺序按 <c>particleSize</c> 降序（大块先掉），矿物/化学污染/重金属排最后
        /// （<see cref="PurifierRemovedLast"/>，水培水里的矿物是养分，不该被净化掉）。
        /// 同组内按现有量等比扣 —— 原版 RemoveLargestFirst 的形状。
        /// </summary>
        public static int Purify(GameItem container, int qualityBonus, int performanceBonus)
        {
            if (container == null || !LiquidSystem.IsContainer(container)) return 0;

            int totalVolume = LiquidSystem.TotalUl(container);
            int water = LiquidSystem.AmountUlOf(container, "water");
            if (totalVolume <= 0 || water <= 0) return 0;

            // 越脏越猛 + 性能模组抬预算；乘数夹 0 起步，负性能别把预算变成负数。
            double dirt = Math.Max(0.0, PurifierDirtBonus(WaterPurity.Of(container)) + performanceBonus / 100.0)
                          * PurifierRemovalMultiplier;
            long budget = (long)((Math.Min((long)totalVolume, PurifierBudgetVolumeCapUl) * PurifierBudgetPerMille / 1000.0
                                  + PurifierBudgetFlatUl) * dirt);

            // 纯度上限允许的最大除杂量：除到 cap 就得停 —— 水占比再低也不许继续。
            int cap = PurifierMaxPurityCap(qualityBonus);
            long removeLimit = (long)totalVolume * (10000 - cap) / 10000;
            long quota = Math.Min((long)budget, (long)totalVolume - water - removeLimit);
            if (quota <= 0) return 0;

            // 可除清单：除水之外、标记 canBeRemovedByPurifier 的、罐里真有的。
            // 排序键 = (养分后置 ? 1000000 : 0) − 颗粒大小：升序遍历 = 大块先掉、养分最后。
            var groups = new SortedDictionary<int, List<string>>();
            IReadOnlyList<LiquidDefinition> all = LiquidDirectory.All;
            for (int i = 0; i < all.Count; i++)
            {
                LiquidDefinition def = all[i];
                if (def == null || def.id == "water" || !def.canBeRemovedByPurifier) continue;
                if (LiquidSystem.AmountUlOf(container, def.id) <= 0) continue;

                bool last = Array.IndexOf(PurifierRemovedLast, def.id) >= 0;
                int key = (last ? 1000000 : 0) - def.particleSize;
                if (!groups.TryGetValue(key, out var list))
                {
                    list = new List<string>();
                    groups[key] = list;
                }
                list.Add(def.id);
            }

            int removedTotal = 0;
            foreach (var pair in groups)
            {
                if (quota <= 0) break;

                List<string> ids = pair.Value;
                long groupTotal = 0;
                for (int i = 0; i < ids.Count; i++) groupTotal += LiquidSystem.AmountUlOf(container, ids[i]);
                if (groupTotal <= 0) continue;

                long take = Math.Min(groupTotal, quota);
                long taken = 0;
                for (int i = 0; i < ids.Count; i++)
                {
                    int have = LiquidSystem.AmountUlOf(container, ids[i]);
                    // 最后一件用余数兜底，前面的等比 —— 免得整除损失把预算留在桌上。
                    long share = i == ids.Count - 1 ? take - taken : (long)have * take / groupTotal;
                    share = Math.Min(share, have);
                    if (share > 0)
                    {
                        LiquidSystem.RemoveOf(container, ids[i], (int)share);
                        taken += share;
                    }
                }

                removedTotal += (int)taken;
                quota -= taken;
            }

            if (removedTotal > 0) LiquidSystem.Add(container, "water", removedTotal);
            return removedTotal;
        }

        /// <summary>
        /// 最近一次净水器周期除掉的量（µl）。给面板"上一周期除杂 Xml"用。
        /// 和 <see cref="lastFinishPurity"/> 同一个规矩：0 也照写（这一拍没除东西
        /// 该让玩家看见），失败（没启动）不动它。
        /// </summary>
        public static int lastPurifierRemoved { get; private set; }

        /// <summary>净水器的一个周期。返回值语义同其他机器：推进了 → 1，没活干 → 0。</summary>
        private static int RunPurifier(GameItem machine, MachineState st)
        {
            if (st.container == null) return 0;
            ModuleSummary mods = SummarizeModules(st);
            int removed = Purify(st.container,
                                 AdjustedQuality(mods, PurifierQualityRatio), mods.performance);
            lastPurifierRemoved = removed;
            return removed > 0 ? 1 : 0;
        }

        // ─────────── 两个循环 ───────────

        /// <summary>
        /// 研磨损耗表（%）。原版 <c>MachineBlender.GetLoss</c>：
        /// 化学模组 0/1/2/3+ 件 → 35/20/10/5。
        /// 参数是"件数"而不是模组本身 —— 原版也不看是哪件化学模组，只数数量。
        /// </summary>
        public static float BlendLoss(int chemModuleCount)
        {
            switch (chemModuleCount)
            {
                case 0: return 35f;
                case 1: return 20f;
                case 2: return 10f;
                default: return 5f;
            }
        }

        /// <summary>
        /// 研磨：进料网格里每件可融合物品的全部成分 × (1-损耗) 灌进容器，然后原料销毁。
        ///
        /// 原版 MachineBlender 的按钮回调就是这段：遍历 inputGrid.childItems，
        /// 对 <c>BLENDABLE_TAG</c> 的调 <c>ChemicalHelper.BlendInto</c>，
        /// 遇到容器满就 break（我们这边 LiquidSystem.Add 自己会截断，多出来的部分同样消失）。
        /// 不可融合的东西**留在格子里** —— 原版也是这样，不是漏处理。
        ///
        /// 销毁前必须先从网格里 Expel：容器持有的是引用，直接把物品 Destroy 掉
        /// 会在格子里留一个已经死掉的空壳，下一件东西进来就会发现"格子里有东西"。
        /// </summary>
        private static int Blend(GameItem machine, MachineState st, BlendingMachineTrait t)
        {
            if (st.container == null || st.inputGrid == null) return 0;
            if (LiquidSystem.CapacityUl(st.container) <= 0) return 0;

            // 研磨损耗。原版 MachineBlender.GetLoss 按插着的化学模组数分档：
            // 0/1/2/3+ 件 → 35/20/10/5%。BlendingMachineTrait.lossPercent 是模组系统
            // 落地前的占位（值就是 0 级档的 35），现在直接查表 —— 见 BlendLoss。
            ModuleSummary mods = SummarizeModules(st);
            float keep = 1f - Mathf.Clamp(BlendLoss(mods.chemCount), 0f, 100f) / 100f;
            int moved = 0;

            // 快照：Expel 会改 childItems，边遍历边删会漏项
            List<GameItem> snapshot = st.inputs;
            for (int i = 0; i < snapshot.Count; i++)
            {
                GameItem input = snapshot[i];
                if (input == null) continue;
                if (LiquidSystem.IsFull(st.container)) break;

                ChemicalTrait chem = input.def != null ? input.def.GetTrait<ChemicalTrait>() : null;
                if (chem == null || !chem.blendable) continue;

                for (int c = 0; c < chem.composition.Count; c++)
                {
                    LiquidAmount a = chem.composition[c];
                    if (a == null || a.microLiters <= 0) continue;

                    int ul = Mathf.RoundToInt(a.microLiters * keep);
                    if (ul <= 0) continue;

                    // 容器装不下的部分丢掉 —— 原版也是"满了就不再往里打"，差额同样消失
                    moved += LiquidSystem.Add(st.container, a.id, ul);
                }

                st.inputGrid.Expel(input);
                input.Destroy();
            }

            return moved;
        }

        /// <summary>
        /// 蒸发：把可挥发组分按量抽进馏出瓶，最多 ulPerCycle。
        ///
        /// 只动 <c>isEvaporative</c> 的那几种，而且是唯一一种"按组分抽"的地方 ——
        /// 用等比扣会把水一起带走，蒸出来的东西就不对了。
        /// 馏出瓶装不下的那部分直接散掉（周期开始时已经确认过没满）。
        ///
        /// <b>电在最后扣，而且只在真抽出东西时扣。</b>
        /// 空转的周期不该吃电 —— 机器一开一关就把一块电池耗掉半格，玩家会觉得
        /// 这电池在漏电。反过来"抽了但抽得少"照样扣一格：一格电 = 一个周期，
        /// 不是 = 三百毫升，否则计时和计量会纠在一起，面板上没法解释。
        /// </summary>
        private static int Evaporate(GameItem machine, MachineState st, EvaporatingMachineTrait t)
        {
            if (st.container == null || st.distillate == null) return 0;

            LiquidContainerState src = LiquidSystem.State(st.container);
            if (src == null) return 0;

            int budget = Mathf.Max(1, t != null ? t.ulPerCycle : 300000);
            int moved = 0;

            // 快照：ExtractUl 会改 contents，边遍历边删会漏项
            var snapshot = new List<LiquidAmount>(src.contents.Count);
            for (int i = 0; i < src.contents.Count; i++)
            {
                LiquidAmount a = src.contents[i];
                if (a != null && a.microLiters > 0) snapshot.Add(new LiquidAmount(a.id, a.microLiters));
            }

            for (int i = 0; i < snapshot.Count; i++)
            {
                int left = budget - moved;
                if (left <= 0) break;

                LiquidDefinition def = LiquidDirectory.Get(snapshot[i].id);
                if (def == null || !def.isEvaporative) continue;

                int take = Mathf.Min(snapshot[i].microLiters, left);
                int real = LiquidSystem.RemoveOf(st.container, snapshot[i].id, take);
                if (real <= 0) continue;

                moved += LiquidSystem.Add(st.distillate, snapshot[i].id, real);
            }

            if (moved > 0) PowerCell.Consume(st.powerCell, Mathf.Max(1, t != null ? t.powerPerCycle : 1));

            return moved;
        }

        /// <summary>
        /// 最近一次成型"条件都过了、按下去却什么也没出"的原因。null = 上一次是成功的。
        ///
        /// 为什么需要它：<see cref="BlockedReason"/> 只回答"现在能不能按"，回答不了
        /// "按下去之后发生了什么"。而 Finish 内部还有几处只有真按下去才知道的失败
        /// （产物定义查不到、产出格塞不下），原来一律 `return 0` 吞掉 ——
        /// 玩家看到的就是"条件齐了、按了、没反应"，连往哪查都不知道。
        ///
        /// 静态字段，多台成型机会互相覆盖。同一时刻只开一扇成型机面板，认这个。
        /// 面板在 <see cref="BlockedReason"/> 为 null 时把它显示出来。
        /// </summary>
        public static string lastFinishFailure { get; private set; }

        /// <summary>
        /// 最近一次成型产物的纯度（"67% · 街头标准级"）。null = 还没有成功成型过。
        ///
        /// 和 <see cref="lastFinishFailure"/> 同一条规矩：静态字段、认"最后按的那一下"，
        /// 失败不改它（失败没出货，"上一批"仍是上一批成功的）。
        /// 面板把"上一批纯度 …"接在状态行后面 —— 估价玩法落地前，这是纯度唯一的显示口。
        /// </summary>
        public static string lastFinishPurity { get; private set; }

        private static int FinishFail(string why)
        {
            lastFinishFailure = why;
            return 0;
        }

        /// <summary>
        /// 成型：按选中的配方把容器里的液体做成一件物品，落在产出格里。
        ///
        /// 对应原版 <c>MachineChemFinisher</c> 那个「输出」按钮的回调，四步一模一样：
        ///   ① 照配方造出产物物品（<c>DirectoryMaster.Item(recipeId)</c>）
        ///   ② 把 <c>requiredVolume</c> 那么多料从容器里扣掉（原版是 TransferLiquidToChem 搬走）
        ///   ③ 掺入污染物（原版 IntroduceImpurity，0 级机器 12%）
        ///   ④ 塞进产出格（原版 TryAcceptAll(outputGrid)）
        ///
        /// ②和③我们只做了一半，原因写在下面那段注释里 —— 不是漏了，是没地方写。
        /// 宁可少做一步也不假装做了：产物定义里那套代表成分（见 ItemCatalogSeed）已经写明
        /// 它是"纯度系统落地前的兜底"，成型时再掺一遍杂质只会让两处数据互相打脸。
        ///
        /// 顺序上有一处刻意的保守：<b>先造出来试摆放，放不下就立刻撤销、一滴料都不扣</b>。
        /// 反过来（先扣料再塞）在产出格满的时候会白吃玩家一批料，而面板上只会显示"没反应"。
        /// </summary>
        private static int Finish(GameItem machine, MachineState st, MachineTrait t)
        {
            lastFinishFailure = null;
            if (st.container == null) return FinishFail("灌注格里没有瓶子");
            if (st.outputGrid == null) return FinishFail("产出格没建起来");
            if (string.IsNullOrEmpty(st.selectedProcedureId)) return FinishFail("还没选配方");

            ChemProcedure procedure = ChemProcedureDirectory.Get(st.selectedProcedureId);
            if (procedure == null) return FinishFail("配方「" + st.selectedProcedureId + "」查不到");

            LiquidContainerState src = LiquidSystem.State(st.container);
            if (src == null) return FinishFail("瓶子里没有液体状态");

            if (!ChemProcedureRules.CanFinish(src.contents, procedure))
            {
                return FinishFail(ChemProcedureRules.BlockedReason(src.contents, procedure));
            }

            ItemDefinition def = ItemDirectory.Get(procedure.productItemId);
            if (def == null) return FinishFail("产物「" + procedure.productItemId + "」在物品表里查不到");

            // 必须经 WithVisual 包一层：裸 GameItem 没有渲染节点，
            // 进了产出格也只是数据 —— 玩家看到"1 件"、格子里空的。
            GameItem product = GameItem.WithVisual(def.Create(1));
            if (product == null) return FinishFail("产物造不出来（" + procedure.productItemId + "）");

            // 成分继承瓶子（原版 TransferLiquidToChem）：产物成分 = 瓶内液体按投料量等比抽出的那一份。
            // 原版造产物时会先掷一份街头标准配比，但紧接着 RemoveAllLiquid 清零 —— 那掷只是
            // "商店直接买的成品"的出厂值，走成型机的货全看瓶里有什么。所以这里不掷（Purity.RollComposition
            // 留着给以后商店成品用）。想要高纯度，去提纯原料。
            int bottleTotal = LiquidMix.TotalUl(src.contents);
            int take = Mathf.Min(procedure.requiredVolumeUl, bottleTotal);
            List<LiquidAmount> moved = bottleTotal > 0
                ? LiquidMix.SplitProportionally(src.contents, take)
                : new List<LiquidAmount>();

            ChemContentState chem = product.GetOrCreateState<ChemContentState>();
            chem.composition = moved;

            // 机器损耗（原版 IntroduceImpurity，0 级 = 12%）：往成品里掺物理污染，纯度打 88 折。
            // 原版的动作是"等比扣 12%，再补回等量污染"—— 体积中性、活性变少，这就是"机器加错料"的稀释。
            // 没有升级概念，固定 12%（原版 0 级档；升满级是 0%，等做升级系统时接上）。
            const int LossPercent = 12;
            int lossUl = (int)((long)take * LossPercent / 100);
            if (lossUl > 0)
            {
                LiquidMix.RemoveUl(chem.composition, lossUl);
                chem.composition.Add(new LiquidAmount("physical_contaminant", lossUl));
            }
            lastFinishPurity = Purity.Describe(product);

            st.outputGrid.TryAcceptAll(product);
            if (!ReferenceEquals(product.parentInventory, st.outputGrid))
            {
                // 放不下。产物是这一秒刚造出来的、还没进任何容器，直接销毁，容器里的料原封不动。
                product.Destroy();
                return FinishFail("产出格放不下（" + st.outputCount + " / " + st.outputCapacity + " 格被占）");
            }

            // 扣料：按比例从容器里拿走 requiredVolume。等比分法与上面搬进产物的那份一致
            // （同一份 contents、同一个等比切法）—— 瓶里少的和成品里多的对得上账。
            LiquidSystem.Remove(st.container, take);

            return Mathf.Max(1, take);
        }

        // ─────────── DNA 操作台：按下即结算 ───────────

        /// <summary>
        /// 最近一次 DNA 操作的结果，给面板显示。null = 还没跑过。
        ///
        /// 和 <see cref="lastFinishFailure"/> 同一个理由：这台机器跑完是<b>悄悄改数值</b>的
        /// （成功加一级、失败只发热），不报一句的话，"按了二十秒什么都没变"和
        /// "成功了但我看不出来"在玩家眼里是一回事。
        ///
        /// 静态字段，多台操作台会互相覆盖。同一时刻只开一扇面板，认这个。
        /// </summary>
        public static string lastDnaResult { get; private set; }

        /// <summary>
        /// 操作台的一次结算：按下就是结算，没有"第几拍"。
        ///
        /// 原版是一次操作跑完二十几个周期<b>才 Roll 一次</b>（FinishOperation 里那句
        /// <c>RNG.Roll(successChance)</c>）。我们不跑周期了，但那条规矩照旧：
        /// 一次操作只掷一次骰子，成功率就是"这一次成功的机会"。
        /// 每按一次算一次操作 —— 连按两次就是两次操作、两次发热、两次耗盘。
        ///
        /// 返回值恒为 0：操作台没有"继续跑"，调用方（<see cref="TryStart"/>）
        /// 已经在同一次调用里把它结算完了。返回 1 会让 <see cref="Tick"/> 以为还要接着跑。
        /// </summary>
        private static int RunDna(GameItem machine, MachineState st)
        {
            if (string.IsNullOrEmpty(st.dnaOperation)) return 0;   // 没有计划，不该走到这儿

            FinishDna(machine, st);
            return 0;
        }

        /// <summary>结算这一次操作，然后把计划清空。</summary>
        private static void FinishDna(GameItem machine, MachineState st)
        {
            var machineTrait = TraitOf(machine) as DnaMachineTrait;
            PlantTrait target = PlantTraitRegistry.Get(st.dnaTraitId);

            GameItem seed = st.seed;
            GrowthState growth = seed != null ? seed.GetState<GrowthState>() : null;
            PlantDef def = growth != null ? PlantTable.Get(growth.plantId) : null;

            bool success = PlantGenetics.RollSuccess(st.dnaSuccessChance);
            string operation = st.dnaOperation;

            if (growth != null && def != null && target != null)
            {
                if (operation == "apply") FinishDnaApply(st, growth, def, target, success);
                else if (operation == "extract") FinishDnaExtract(machineTrait, st, growth, def, target, success);
            }

            st.dnaOperation = "";
            st.dnaTraitId = "";
            st.dnaSuccessChance = 0;
        }

        /// <summary>
        /// 写入结算。对应原版 <c>FinishApply</c>，三条规矩一条不改：
        ///   ① 成功且仍能施加 → 加级（加的是<b>磁盘上写的级数</b>，不是 1 级）；
        ///   ② <b>成功失败都发热</b> —— 这是失败唯一的惩罚，也是"反复撞运气"唯一的成本；
        ///   ③ 只有成功才消耗磁盘次数，用完才销毁磁盘。
        /// </summary>
        private static void FinishDnaApply(MachineState st, GrowthState growth, PlantDef def,
                                           PlantTrait trait, bool success)
        {
            GameItem disk = st.disk;

            if (success && PlantGenetics.CanApply(growth, def, trait, out _))
            {
                int rank = PlantGenetics.ApplyRank(growth, def, trait, DnaDisk.RankOf(disk));
                lastDnaResult = "写入成功：" + trait.displayName +
                                (trait.maxRank > 1 ? " 升到 " + PlantGenetics.RankLabel(rank) : "") + "。";
            }
            else
            {
                lastDnaResult = "写入失败：种子没变，但发热 " + PlantGenetics.HeatGain(trait) + " 点。";
            }

            PlantGenetics.AddHeat(growth, trait);

            if (success && disk != null && DnaDisk.SpendUse(disk))
            {
                if (st.diskSlot != null) st.diskSlot.Expel(disk);
                disk.Destroy();
            }
        }

        /// <summary>
        /// 抽离结算。对应原版 <c>FinishExtract</c>。
        ///
        /// 稳定器那一支是原版最狠的一条规矩：<b>没有稳定器，种子直接销毁</b>，
        /// 成败都一样（那边是 if/else，else 里只有一句 seed.Destroy()）。
        /// 我们默认给上稳定器，理由见 <see cref="DnaMachineTrait"/> 的类注释；
        /// 这个 else 分支留着，等模块系统接上就能直接开。
        /// </summary>
        private static void FinishDnaExtract(DnaMachineTrait machineTrait, MachineState st,
                                             GrowthState growth, PlantDef def, PlantTrait trait, bool success)
        {
            GameItem disk = st.diskOutput;

            if (success && disk != null)
            {
                int uses = PlantGenetics.ExtractionUses(growth, def, trait);

                // 盘上写的正好是这条 → 补次数；否则（空白盘 / 别的条）→ 整块重写。
                // 补次数优先，不然"抽同一条特性两次"会把前一次的次数冲掉。
                if (!DnaDisk.AddUses(disk, trait, uses)) DnaDisk.Write(disk, trait, 1, uses);

                lastDnaResult = "抽离成功：" + trait.displayName + " 写进磁盘，" + DnaDisk.UsesOf(disk) + " 次。";
            }
            else
            {
                lastDnaResult = "抽离失败：磁盘没写进去。";
            }

            // 稳定器。原版只认模组（HasStabilizer = 模组格里有没有 dna_manipulator_module_stabilizer），
            // 没插的话抽离成败都毁种子 —— 这是"抽离有代价"的那半截设计。
            // DnaMachineTrait.hasStabilizer 现在是<b>兼容开关</b>（默认 false）：
            // 给某台机器"出厂自带稳定器"用，正常配货里都是 false，让玩家自己插模组。
            ModuleSummary modules = SummarizeModules(st);
            bool stabilizer = modules.hasStabilizer || (machineTrait != null && machineTrait.hasStabilizer);
            if (stabilizer)
            {
                if (success) PlantGenetics.RemoveRank(growth, def, trait);
                PlantGenetics.AddHeat(growth, trait);
                return;
            }

            GameItem seed = st.seed;
            if (st.seedSlot != null && seed != null) st.seedSlot.Expel(seed);
            if (seed != null) seed.Destroy();
            lastDnaResult = "抽离完成：这台机器没有稳定器，种子已经被销毁。";
        }

        /// <summary>
        /// 把"要抽哪条"往后拨一格：随机 → 第一条 → 第二条 → … → 随机。
        ///
        /// 为什么是循环按钮而不是下拉框：候选表跟着种子变（换了种子、抽走一条，
        /// 名单就不一样了），动态重建一个下拉框既麻烦又容易留下悬空回调。
        /// 一个"换一个"的按钮配一行当前选择，读起来更省事，也不用管重建。
        /// </summary>
        public static void CycleDnaPick(GameItem machine)
        {
            MachineState st = StateOf(machine);
            if (st == null || st.seed == null) return;

            GrowthState growth = st.seed.GetState<GrowthState>();
            List<PlantTrait> pool = PlantGenetics.ExtractableTraits(growth);
            if (pool.Count == 0) { st.dnaPickTraitId = ""; return; }

            int index = -1;
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].id == st.dnaPickTraitId) { index = i; break; }
            }

            index++;
            st.dnaPickTraitId = index >= pool.Count ? "" : pool[index].id;
        }

        /// <summary>
        /// 当前选中的抽取目标该怎么写。空 = 随机。
        /// 面板和"换一个"按钮共用它，两处的说法不会分叉。
        /// </summary>
        public static string DescribeDnaPick(MachineState st)
        {
            if (st == null || string.IsNullOrEmpty(st.dnaPickTraitId)) return "随机";
            PlantTrait trait = PlantTraitRegistry.Get(st.dnaPickTraitId);
            return trait != null ? trait.displayName : "随机";
        }

        /// <summary>进料里有没有可研磨的东西。</summary>
        public static bool HasBlendable(MachineState st)
        {
            if (st == null || st.inputGrid == null) return false;
            List<GameItem> items = st.inputGrid.childItems;
            for (int i = 0; i < items.Count; i++)
            {
                ChemicalTrait chem = items[i] != null && items[i].def != null
                    ? items[i].def.GetTrait<ChemicalTrait>() : null;
                if (chem != null && chem.blendable) return true;
            }
            return false;
        }

        /// <summary>容器里有没有可挥发的组分。</summary>
        public static bool HasEvaporative(GameItem container)
        {
            LiquidContainerState s = LiquidSystem.State(container);
            if (s == null) return false;

            for (int i = 0; i < s.contents.Count; i++)
            {
                LiquidAmount a = s.contents[i];
                if (a == null || a.microLiters <= 0) continue;

                LiquidDefinition def = LiquidDirectory.Get(a.id);
                if (def != null && def.isEvaporative) return true;
            }
            return false;
        }

        // ─────────── 给面板用的摘要 ───────────

        /// <summary>"酸剂瓶 250ml / 250ml" 这种一行字。没东西时返回 null。</summary>
        public static string DescribeItem(GameItem item)
        {
            if (item == null) return null;

            string name = item.GetDisplayName();

            // 电池不是液体容器，走的不是下面那条"液量"分支 —— 它要报的是还剩几个周期。
            // 和 tooltip 的「电量」那一行是同一份事实的两种说法：tooltip 给百分比条，
            // 这里给机器面板上一行能扫一眼的数。
            if (PowerCellTrait.IsCell(item))
            {
                return name + "　" + PowerCell.Charge(item) + "/" + PowerCell.MaxCharge(item) + " 周期";
            }

            // 磁盘报的是"写了什么、还能用几次"，不是名字。一块写好的盘光看名字
            // 等于没信息 —— 玩家真正要区分的是"这张是速生 II、还剩两次"。
            if (DnaDisk.IsDisk(item))
            {
                return DnaDisk.IsBlank(item) ? name : name + "　" + DnaDisk.Describe(item);
            }

            // 成型产物报纯度：同一配方每批成分不同，光看名字分不出好坏，
            // 玩家要盯的就是这个数。没有实例成分的（兜底定义、手搓原料）不标 —— 标了是噪音。
            if (item.GetState<ChemContentState>() != null)
            {
                string purity = Purity.Describe(item);
                if (purity != null) return name + "　" + purity;
            }

            if (!LiquidSystem.IsContainer(item)) return name;

            int total = LiquidSystem.TotalUl(item);
            int capacity = LiquidSystem.CapacityUl(item);
            if (total <= 0) return name + "（空）";

            string text = name + "　" + (total / 1000f).ToString("0.#") + "/" + (capacity / 1000f).ToString("0.#") + "ml";

            // 温度只在离开常温时才写出来：背包里一瓶凉水写个"20°C"是噪音，
            // 但加热器上那瓶正在升温的水，这个数是玩家唯一要盯的东西。
            float temp = LiquidSystem.TemperatureOf(item);
            if (Mathf.Abs(temp - LiquidContainerState.RoomTempC) >= 1f)
            {
                text += "　" + Mathf.RoundToInt(temp) + "°C";
            }
            return text;
        }

        /// <summary>进料摘要。空的时候给 null。</summary>
        public static string DescribeInputs(MachineState st)
        {
            if (st == null || st.inputCount == 0) return null;

            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            for (int i = 0; i < st.inputCount; i++)
            {
                GameItem item = st.InputAt(i);
                if (item == null) continue;

                string name = item.GetDisplayName();
                if (!counts.ContainsKey(name)) { counts[name] = 0; order.Add(name); }
                counts[name]++;
            }

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < order.Count; i++)
            {
                if (sb.Length > 0) sb.Append("、");
                sb.Append(order[i]);
                if (counts[order[i]] > 1) sb.Append(" ×").Append(counts[order[i]]);
            }
            return sb.ToString();
        }
    }
}
