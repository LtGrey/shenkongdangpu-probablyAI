using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 机器的实例状态：面板上拧到哪一档 + 现在跑到哪一步 + 机身里放着什么。
    ///
    /// 和 <see cref="MachineTrait"/> 的分工：那边是"这台机器是什么"（只读、一份共享），
    /// 这边是"这一台现在怎么样"（可变、一件一份）。和液体容器完全同构。
    ///
    /// 三组字段：
    ///   · 旋钮（mode / targetTempC）—— 玩家在面板上拧的；
    ///   · 循环（running / progress）—— 运行时推进，重启后回 false / 0；
    ///   · 槽位 —— 机身里放的东西。
    ///
    /// **槽位就是原版那几个容器实例**（照 MachineBlender.CreateMachineInventoryWindow 抄的）：
    ///
    ///   · <see cref="inputGrid"/>  —— 进料：<b>固定格数的自由网格</b>（GameGridInventory 4×4）。
    ///     格数定死，物品在里面按自己的形状占格；放什么由容器的 mayInventoryAddItemFunc 卡
    ///     （原版 CanContainerStoredItem：只挡机器和背包），"能不能磨"是周期里按 blendable 判的，
    ///     不是门口的规矩 —— 所以瓶瓶罐罐丢进去不会被拒，只是磨不出东西。
    ///   · <see cref="containerSlot"/> / <see cref="distillateSlot"/> —— 容器 / 馏出：
    ///     <b>单格槽</b>（GameSlotInventory）。它只有一个位置，但尺寸会跟着里面的物品长
    ///     （GameSlotInventory.Validate 取 max(底线尺寸, 物品尺寸)）—— 这就是"随意拓展的格子"。
    ///
    /// 三个槽的 <c>slotPriorityFunc</c> 照原版给成 进料 2 / 容器 3 / 馏出 2：
    /// 一次拖到机器身上时先问容器再问进料，瓶子不会被塞进原料堆里。
    ///
    /// 节点由面板负责挂进窗口，关面板时摘下来寄存（见 MachinePanel.ParkSlots），
    /// 所以容器活得比面板久 —— 状态在物品上，面板只是把它摆出来。
    /// </summary>
    [Serializable]
    public sealed class MachineState : ItemState
    {
        /// <summary>进料网格的格数（固定）。原版是 4×4。</summary>
        public const int InputCols = 4;
        public const int InputRows = 4;

        /// <summary>成型机产出格的格数（固定）。原版 <c>CreateMachineInventoryWindow</c> 里是 6×4。</summary>
        public const int OutputCols = 6;
        public const int OutputRows = 4;

        /// <summary>
        /// 水培机产出格的格数。9×6 = 54 格 —— <b>这是原版数值</b>：
        /// <c>MachineHydroponic.CreateMachineInventoryWindow</c> 里
        /// <c>new GameGridInventory(9, 6)</c> 就是产出那一栏。
        ///
        /// 一开始我按"最坏收成 10 件"定成 5×4，那是把机器当成"只收一批"的东西了。
        /// 实际上这台机器是长期作物架：填满 54 格要收十几轮，玩家可以攒着一起搬。
        /// </summary>
        public const int HydroOutputCols = 9;
        public const int HydroOutputRows = 6;

        /// <summary>容器 / 馏出槽"空着时"的底线尺寸（格）。装进去的东西更大就跟着长。</summary>
        public const int SlotCells = 2;

        /// <summary>
        /// 模组格的格数：6×4 = 24 格。
        ///
        /// 这个数被两件事同时卡住，不是随手定的：
        ///
        /// ① <b>模组本身的高度</b>。水培和 DNA 的专属模组在原版里就是 1 宽 4 高的长条
        ///    （贴图 16×64，像一根立着的内存条），所以格子至少 4 行 —— 3 行的话
        ///    连一件专属模组都插不进去。
        ///
        /// ② <b>插齐一套要多少格</b>。水培 4 种作物增产模组、DNA 4 件套都是 1×4，
        ///    并排要 4 列 = 16 格；通用模组是 32×32 的 2×2，再留 2 列 × 4 行 = 8 格放两件。
        ///    加起来 24 格。只留 16 格的话，四件专属插满就一格不剩，三轴加成永远没地方放 ——
        ///    那等于"格子够了、玩法还是不够"。
        ///
        /// 原版 DNA 操作台的模组栏是 7 格异形格（见上面 moduleGrid 的注释），我们给 24，
        /// 明显比原版松。理由是我们没有"模组卡死/坏模组"那套惩罚，模组的稀缺性靠掉落和价格管，
        /// 不靠格子。真觉得离谱，改这两个数就行，别去动模组本身的加成值。
        /// </summary>
        public const int ModuleCols = 6;
        public const int ModuleRows = 4;

        // ── 旋钮 ──

        /// <summary>
        /// 第几档。含义由机器自己解释（现在只有加热器用：0 关 / 1 保温 / 2 加热）。
        ///
        /// 成型机早期也占了这个字段（0 药片 / 1 灌装），接上真正的配方选择后就不再用了——
        /// "做什么"由 <see cref="selectedProcedureId"/> 决定，档位那套只会多一个和它打架的开关。
        /// </summary>
        public int mode;

        /// <summary>目标温度（°C）。原版 <c>CURRENT_TARGET_TEMP</c>，只有加热器用。</summary>
        public int targetTempC = 99;

        /// <summary>
        /// 成型机选中的配方（<see cref="ChemProcedure.id"/>）。空 = 还没选。
        ///
        /// 存 id 而不是存 ChemProcedure 引用：配方是 SO 里的共享数据，
        /// 状态里捏着资产引用会在存档/热重载时变成悬空指针。原版也是存 id
        /// （机器身上那个 <c>SELECTED_CHEM_ID_TAG</c>），理由一样。
        /// </summary>
        public string selectedProcedureId;

        // ── DNA 操作台（只有这一台机器用）──

        /// <summary>
        /// 正在做哪一种操作："apply"（写进种子）/ "extract"（抽出来）/ 空（没在跑）。
        ///
        /// 存字符串而不是枚举：存档走 JsonUtility，字符串一定是安全的；而且原版就是用
        /// <c>DNA_OPERATION_STRING</c> 这个 tag 存同样的两个值，对着看能直接对上。
        /// </summary>
        public string dnaOperation = "";

        /// <summary>这一次操作锁定的特性 id。开工时定下来，中途不变 —— 存档也存得下。</summary>
        public string dnaTraitId = "";

        /// <summary>这一次操作的成功率（%）。<span>按下那一刻</span>按当时的复杂度算好，掷骰用的就是这个数。</summary>
        public int dnaSuccessChance;

        /// <summary>
        /// 玩家指定要抽哪条特性。空 = 没指定，空白盘上随机抽一条。
        ///
        /// 原版靠"精度模块"实现指定抽取（把那块盘塞进模块里读一遍，机器就只抽那条）。
        /// 我们把"读盘"搬到面板上做成一个选择器，但<b>能力本身还是模组给的</b>：
        /// 操作台的模组格里插着精度模组（<see cref="ModuleEffect.Precision"/>）时选择器才生效，
        /// 没插就退回随机抽 —— 面板是操作界面，模组是能力来源，两层别混。
        /// </summary>
        public string dnaPickTraitId = "";

        // ── 循环 ──

        /// <summary>正在跑。停下时 <see cref="progress"/> 归零，不留半截周期。</summary>
        public bool running;

        /// <summary>当前周期进度，0~1。走满 1 就执行一次 <see cref="MachineJobs.RunCycle"/>。</summary>
        public float progress;

        /// <summary>
        /// 加热器攒了多久（秒）。攒够 1 秒跳一次升温 —— 原版是 <c>onOneSecondItemFunc</c>，
        /// 一秒一跳；我们按时长累积，掉帧只会让这一跳晚来，不会一次补两度。
        /// 见 <see cref="MachineJobs.TickHeater"/>。
        ///
        /// 只是"这一秒攒了多少"，不是进度也不是存档内容，所以 Clone 不复制它。
        /// </summary>
        public float heatAccum;

        // ── 槽位 ──

        /// <summary>
        /// 进料网格（只有研磨机有）。固定 4×4。
        ///
        /// 标 [NonSerialized]：这些是活着的容器对象，手里捏着 UGUI 节点，
        /// 序列化它们既存不下来（Unity 不认识 GameGridInventory）也没意义 ——
        /// 存档要存的是"里面有什么"，那是 SaveItemNode 的事。
        /// 读档时由 <see cref="MachineJobs.EnsureState"/> 重新长出来。
        /// </summary>
        [NonSerialized] public GameGridInventory inputGrid;

        /// <summary>主容器槽：单格，尺寸随物品长。</summary>
        [NonSerialized] public GameSlotInventory containerSlot;

        /// <summary>馏出瓶槽（只有蒸发机用）：单格。</summary>
        [NonSerialized] public GameSlotInventory distillateSlot;

        /// <summary>种子槽（只有水培机用）：单格。种子不是液体容器，进不了 containerSlot。</summary>
        [NonSerialized] public GameSlotInventory seedSlot;

        /// <summary>
        /// 输入磁盘槽（只有 DNA 操作台用）：单格，只收<b>已经写好</b>的磁盘 ——
        /// 盘上有特性才谈得上"写进种子"。
        ///
        /// 和产出磁盘槽分成两个格子，是照原版的 PlanOperation 抄的：
        /// 那边先看 inputDisk 有没有写过的盘（有 → apply），
        /// 再看 outputDisk（有 → extract）。两个槽同时存在时 apply 优先，
        /// 所以玩家把两块盘都摆上，机器做的是"写入"。
        /// 合成一个槽的话就失去这个优先级，也失去"边抽边写"的余地。
        /// </summary>
        [NonSerialized] public GameSlotInventory diskSlot;

        /// <summary>
        /// 产出磁盘槽（只有 DNA 操作台用）：单格。空白盘放这儿等着被写，写好的也放这儿等着补次数。
        /// 抽离成功后就地变成"已写盘"，不需要玩家再从别的格子搬。
        /// </summary>
        [NonSerialized] public GameSlotInventory diskOutputSlot;

        /// <summary>
        /// 电池槽（只有蒸发器用）：单格，装一块 <see cref="PowerCellTrait"/>。
        ///
        /// 原版这台机器是直接吃 <c>POWER_SOURCE_ITEM_TAG</c> 的 —— 电力从"这台机器
        /// 有没有接上电源"里来，没有可见的槽。我们把它做成一个能拖进拖出的格子，
        /// 理由和滤口一样：<b>看不见的消耗就是玩家不知道自己在消耗什么</b>。
        /// 装上、看着电量掉、没电了换一块 —— 这三步都得能用鼠标完成。
        /// </summary>
        [NonSerialized] public GameSlotInventory powerSlot;

        /// <summary>
        /// 产出格：自由网格。成型机 6×4、水培机 5×2，尺寸由机器类型决定（见 MachineJobs.EnsureSlots）。
        /// 产物落在格子里，玩家自己拿走 —— 不是凭空进背包。两台机器共用同一个字段，
        /// 因为"产出格"在语义上是同一件事，没必要为水培另开一个。
        /// </summary>
        [NonSerialized] public GameGridInventory outputGrid;

        /// <summary>
        /// 模组格：<see cref="ModuleCols"/>×<see cref="ModuleRows"/> 的自由网格。只有开了模组槽
        /// 的机器有（研磨 / 水培 / DNA 操作台 / 净水器，见 MachineJobs.EnsureSlots ——
        /// 能收哪类模组由机器种类决定）。
        ///
        /// 为什么是网格不是单格槽：原版就是 GameGridInventory（DNA 台的模组栏是一个
        /// 7 格异形格，水培也允许多件模组同时插着）。三轴加成是<b>逐件累加</b>的，
        /// 所以"能插几件"本身就是玩法 —— 插满三个品质模组和插一个，成功率差一截。
        ///
        /// 收货规矩挂在网格的 mayInventoryAddItemFunc 上（ModuleTrait 的类型匹配），
        /// "插了之后有什么效果"是周期里的事，不是门口的事 —— 和进料格同一个分工。
        /// </summary>
        [NonSerialized] public GameGridInventory moduleGrid;

        // ── 读法 ──

        /// <summary>主容器里那一件。空槽返回 null。</summary>
        public GameItem container { get { return containerSlot != null ? containerSlot.childItem : null; } }

        /// <summary>馏出瓶。空槽返回 null。</summary>
        public GameItem distillate { get { return distillateSlot != null ? distillateSlot.childItem : null; } }

        /// <summary>水培机里的种子。空槽返回 null。</summary>
        public GameItem seed { get { return seedSlot != null ? seedSlot.childItem : null; } }

        /// <summary>DNA 操作台的输入磁盘（写好的那张）。空槽返回 null。</summary>
        public GameItem disk { get { return diskSlot != null ? diskSlot.childItem : null; } }

        /// <summary>DNA 操作台的产出磁盘（空白或待补次数的）。空槽返回 null。</summary>
        public GameItem diskOutput { get { return diskOutputSlot != null ? diskOutputSlot.childItem : null; } }

        /// <summary>蒸发器里的电池。空槽返回 null。</summary>
        public GameItem powerCell { get { return powerSlot != null ? powerSlot.childItem : null; } }

        /// <summary>模组格里有几件模组。没开模组槽的机器恒为 0。</summary>
        public int moduleCount { get { return moduleGrid != null ? moduleGrid.childItems.Count : 0; } }

        /// <summary>
        /// 水培收获<b>记录</b>（产物 id，含回种的种子 id）。
        ///
        /// 它<b>不再是</b>唯一产物出口：实物由 <c>GrowthEngine.Harvest</c> 造出来放进
        /// <see cref="outputGrid"/>，玩家从格子里搬走。这张列表保留下来有两个理由：
        ///   ① 它是「这块地历史上收过什么」的流水，面板/存档核对用得上；
        ///   ② HydroDemo 的自测断言逐条按 id 数产出，改成读实物会牵动那套断言。
        /// 所以别把它当"产物就在这儿"去读 —— 要拿东西去看 <see cref="outputGrid"/>。
        /// </summary>
        public List<string> harvested = new List<string>();

        /// <summary>进料里有几件。</summary>
        public int inputCount { get { return inputGrid != null ? inputGrid.childItems.Count : 0; } }

        /// <summary>产出格里有几件。</summary>
        public int outputCount { get { return outputGrid != null ? outputGrid.childItems.Count : 0; } }

        /// <summary>
        /// 产出格的格数上限。成型机 24、水培机 10 —— 两者不同，所以别拿常量硬写，
        /// 问机器自己的网格。
        /// </summary>
        public int outputCapacity
        {
            get { return outputGrid != null ? outputGrid.width * outputGrid.height : 0; }
        }

        /// <summary>第 index 件进料。越界返回 null。</summary>
        public GameItem InputAt(int index)
        {
            if (inputGrid == null) return null;
            List<GameItem> items = inputGrid.childItems;
            return index >= 0 && index < items.Count ? items[index] : null;
        }

        /// <summary>
        /// 进料快照。**每次调用都新建一张表** —— 拉一下就能遍历，
        /// 但改这张表不会影响网格（要挪东西请走网格自己的 Expel / TryAcceptAll）。
        /// </summary>
        public List<GameItem> inputs
        {
            get { return inputGrid != null ? new List<GameItem>(inputGrid.childItems) : new List<GameItem>(); }
        }

        /// <summary>机身里有没有东西。</summary>
        public bool hasAnything
        {
            get
            {
                return container != null || distillate != null || seed != null || powerCell != null ||
                       disk != null || diskOutput != null || inputCount > 0 || outputCount > 0 ||
                       moduleCount > 0;
            }
        }

        /// <summary>这台机器身上所有的槽位容器（没有的跳过）。面板据此挂节点、注册拖放目标。</summary>
        public IEnumerable<GameInventory> slots
        {
            get
            {
                if (inputGrid != null) yield return inputGrid;
                if (containerSlot != null) yield return containerSlot;
                if (distillateSlot != null) yield return distillateSlot;
                if (seedSlot != null) yield return seedSlot;
                if (diskSlot != null) yield return diskSlot;
                if (diskOutputSlot != null) yield return diskOutputSlot;
                if (powerSlot != null) yield return powerSlot;
                if (moduleGrid != null) yield return moduleGrid;
                if (outputGrid != null) yield return outputGrid;
            }
        }

        /// <summary>
        /// 只复制旋钮和循环进度，**不复制槽位里的东西**。
        ///
        /// 这是一条明确的边界，不是漏写：机器一次只搬一件，没有拆堆这条路径；
        /// 唯一会克隆的场合是外部做快照 / 调试复制，而那种动作本来就不该把机器里的东西
        /// 再复制一份出来（会出现两瓶一样的酸）。真要连内容一起搬，那是存档序列化的事，
        /// 得走 SaveItemNode 那条路，不能靠 Clone 蒙过去。
        ///
        /// 克隆出来的这一份槽位是空的：<see cref="MachineJobs.EnsureState"/> 会给它重新长一套。
        /// </summary>
        public override ItemState Clone()
        {
            return new MachineState
            {
                mode = mode,
                targetTempC = targetTempC,
                running = running,
                progress = progress,
            };
        }

        public override string ToString()
        {
            string dna = "";
            if (!string.IsNullOrEmpty(dnaOperation))
            {
                dna = " 操作=" + dnaOperation + "(" + dnaTraitId + ") 成功率=" + dnaSuccessChance + "%";
            }
            return "机器 mode=" + mode + " 温度=" + targetTempC + "°C 进度=" +
                   (int)(progress * 100f) + "%" + (running ? " 运行中" : " 停止") +
                   " 进料=" + inputCount + " 容器=" + (container != null ? container.defId : "空") + dna;
        }
    }
}
