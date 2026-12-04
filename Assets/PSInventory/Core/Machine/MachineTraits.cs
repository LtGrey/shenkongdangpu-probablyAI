using System;

namespace PSInventory.Core
{
    /// <summary>机器种类。决定这台机器跑哪个循环，和面板上出现哪几个控件。</summary>
    public enum MachineKind
    {
        /// <summary>研磨机：把进料打成成分，灌进容器。</summary>
        Blender = 0,
        /// <summary>蒸发机：把可挥发组分抽进馏出瓶。</summary>
        Evaporator = 1,
        /// <summary>加热器：按目标温度推进容器温度，触发提取反应（反应表未接）。</summary>
        Heater = 2,

        /// <summary>化学品提取机：把液体做成药片或灌装（配方未接）。</summary>
        ChemFinisher = 3,

        /// <summary>水培机：水槽 + 种子，按周期结算营养/污染/生长，成熟产出作物。</summary>
        Hydroponic = 4,

        /// <summary>
        /// DNA 操作台：种子 + 磁盘，把磁盘上的特性写进种子（apply），或从种子抽一条出来（extract）。
        /// 这是整套遗传系统里<b>唯一</b>能改变特性组合的环节 —— 回种只是原样拷贝。
        /// </summary>
        DnaManipulator = 5,

        /// <summary>
        /// 净水器：按颗粒大小从大到小把水里的杂质抽走、补回等体积水，
        /// 直到纯度上限（品质模组抬上限）或本周期预算用完（性能模组抬预算）。
        /// 只认通用模组。原版 MachinePurifier。
        /// </summary>
        WaterPurifier = 6,
    }

    /// <summary>
    /// 机器能力块。定义级：这台机器是什么、一个周期多久。
    ///
    /// 对应原版每个机器一个 <c>MachineXxx</c> 类里那一堆 <c>EnableTag</c> + <c>onOneSecondItemFunc</c>。
    /// 原版把「机器参数」塞进 GameItem 的 tag 表（<c>CURRENT_TARGET_TEMP</c>、<c>HEATING_PLATE_STATE</c>、
    /// <c>CHEMICAL_MACHINE_UPGRADE_COUNT</c>…），一台机器能挂十几个键；这里参数留在定义上只读，
    /// 只有"玩家拧到哪一档"进 <see cref="MachineState"/>。
    ///
    /// 子类放各机器独有的数值（<see cref="BlendingMachineTrait"/> / <see cref="EvaporatingMachineTrait"/>），
    /// 而不是往这一个类里堆所有机器的字段 —— 那样它会变成第二个原版 TagSystem 七槽。
    /// <c>GetTrait&lt;MachineTrait&gt;()</c> 对子类实例也成立（as 转换），所以取通用参数永远走基类。
    /// </summary>
    [Serializable]
    public class MachineTrait : ItemTrait
    {
        public MachineKind kind = MachineKind.Blender;

        /// <summary>一个周期多少秒。0.1 秒是下限（防止有人填 0 把一帧跑成几千个周期）。</summary>
        public float cycleSeconds = 8f;

        /// <summary>
        /// 每跑一个周期吃几格电。0 = 不吃电，机器上也就不会有电池格。
        ///
        /// 原版这几台机器都挂 <c>POWER_SOURCE_ITEM_TAG</c>，每周期走一次
        /// <c>MachineHelper.TryDrawCyclePower</c>（水培 BASE_POWER_USAGE = 8）。我们这边
        /// 电池是按"格"记的（<see cref="PowerCellTrait.maxCharge"/> = 8，一块撑八个周期），
        /// 所以这里的 1 格 == 原版一个周期的耗电，别照抄成 8 —— 那会变成一块电池只跑一轮。
        ///
        /// 谁吃电：<b>连续运转</b>的那几台（水培机、蒸发机）。研磨和成型是"按一下"的
        /// 瞬时动作，给它们加电池只会让玩家多点两次，不会多一个决定；加热器是插电的，
        /// 连"开始"键都没有，更不该靠一块能拿走的电池活着。
        /// </summary>
        public int powerPerCycle;

        public override string DisplayName
        {
            get { return "机器 · " + KindName(kind); }
        }

        public static string KindName(MachineKind kind)
        {
            switch (kind)
            {
                case MachineKind.Blender: return "研磨机";
                case MachineKind.Evaporator: return "蒸发机";
                case MachineKind.Heater: return "加热器";
                case MachineKind.ChemFinisher: return "化学品提取机";
                case MachineKind.Hydroponic: return "水培机";
                case MachineKind.DnaManipulator: return "DNA 操作台";
                case MachineKind.WaterPurifier: return "净水器";
                default: return "机器";
            }
        }
    }

    /// <summary>
    /// 研磨机参数。原版 <c>MachineBlender.GetLoss</c>：按化学模块数 0/1/2/3 级给 35/20/10/5% 损耗。
    /// 我们没有模块系统，所以损耗直接写在定义上（现在四台都没模块，取 0 级的 35%）。
    /// </summary>
    [Serializable]
    public sealed class BlendingMachineTrait : MachineTrait
    {
        /// <summary>研磨损耗（百分比）。成分是"打进去的量 = 原量 × (1 - 损耗)"。</summary>
        public float lossPercent = 35f;
    }

    /// <summary>
    /// 加热器参数。原版 <c>MachineHeatingPlate</c> 里那几个常量搬到这里：
    /// 档位 1 的系数 10、档位 2 的系数 30，目标温度区间 26~160。
    ///
    /// 原版的 99 / 160 是**升级等级锁死的**（0 级只有 99，1 级 160，2 级以上随便调），
    /// 我们没有模块与升级系统，所以直接把整段 26~160 放开，等升级接进来再按等级夹。
    ///
    /// 为什么系数是 10 和 30：原版 <c>HandleHeating</c> 里 heatingState 1 → 10、2 → 30，
    /// 再乘升级加成（3 级 ×4、4 级 ×16）。这里保留前两个数，"×4/×16" 归升级系统。
    /// </summary>
    [Serializable]
    public sealed class HeatingMachineTrait : MachineTrait
    {
        /// <summary>档位 1（保温）的升温系数。原版 <c>heatingFactor = 10.0</c>。</summary>
        public float modeOneFactor = 10f;

        /// <summary>档位 2（加热）的升温系数。原版 <c>heatingFactor = 30.0</c>。</summary>
        public float modeTwoFactor = 30f;

        /// <summary>目标温度下限（°C）。原版降到 26 就不能再减。</summary>
        public int minTargetTempC = 26;

        /// <summary>目标温度上限（°C）。原版 1 级机器的 HIGH_TEMP。</summary>
        public int maxTargetTempC = 160;

        /// <summary>面板上 +/- 一次动几度。</summary>
        public int tempStepC = 5;
    }

    /// <summary>
    /// 蒸发机参数。原版每周期抽 300000µl（=300ml）可挥发液体，且受性能加成影响；
    /// 我们没有模块加成，先按固定值抽。
    /// </summary>
    [Serializable]
    public sealed class EvaporatingMachineTrait : MachineTrait
    {
        /// <summary>每个周期最多抽走多少 µl 可挥发液体。</summary>
        public int ulPerCycle = 300000;
    }

    /// <summary>
    /// 水培机参数。对应原版 <c>MachineHydroponic</c> 的
    /// <c>BASE_PROCESSING_SPEED</c> / <c>BASE_POWER_USAGE</c> 那一组常量。
    ///
    /// 注意"速度"的语义：它是**每周期结算几次伤害**，同时也是每周期加几点进度。
    /// 原版 8 意味着一周期跑 8 步营养/污染判定，但只扣 1 次水。把它当"每秒进度"用
    /// 会让伤害和水耗一起翻 8 倍 —— 这是复刻里最容易踩的坑，见 GrowthEngine 的类注释。
    ///
    /// 植株本身的参数（营养窗口、耗水、污染倍率）不在这里，在 <see cref="PlantDef"/> —— 那是
    /// "种什么"的数据，不是"这台机器多快"的数据。
    /// </summary>
    [Serializable]
    public sealed class HydroponicMachineTrait : MachineTrait
    {
        /// <summary>每周期推进的进度点 / 伤害结算次数。原版 BASE_PROCESSING_SPEED = 8。</summary>
        public int processingSpeed = 8;
    }

    /// <summary>
    /// DNA 操作台参数。
    ///
    /// ── 为什么这里几乎没有字段 ──
    /// 那一组关键数值（基础成功率 95、每点复杂度 -5%）是<b>遗传公式的一部分</b>，
    /// 不是"这台机器多快"的参数。放在 <see cref="PlantGenetics"/> 里，
    /// 好处是测试和面板都能直接调，不用先拿到机器实例。这里只留两个真正属于机器的开关。
    ///
    /// ── 没有"耗时"这回事 ──
    /// 原版一次操作要跑 <c>20 + 4×复杂度</c> 个周期。我们把它砍了：操作台按一次就结算完
    /// （<see cref="MachineJobs.TryStart"/> 里走一次性分支），不进 running、不留进度条。
    /// 原因很简单 —— 这个操作和任何系统都不接壤：不吃电、不占天、没有中途状态，
    /// 那二十几个周期唯一的作用就是让玩家等。
    ///
    /// ── 为什么不吃电（powerPerCycle = 0）──
    /// 原版每周期调 <c>MachineHelper.TryDrawCyclePower</c>，确实吃电。但原版的电源是设备侧的
    /// 持续供电；我们的电池是按格记的（<see cref="PowerCellTrait.maxCharge"/> = 8，
    /// 一块撑八个周期）。既然现在连周期都没有了，耗电这件事更没处落。
    ///
    /// 所以这台先按<b>插电</b>处理（powerPerCycle = 0 在
    /// <see cref="MachineJobs.EnsureSlots"/> 里就是"不长电池槽"）。等电网系统做完、
    /// 电变成"这台机器接没接上电"而不是"格子里那块电池还剩几格"，再把数字填回来。
    ///
    /// ── 稳定器归模组管 ──
    /// 原版 extract 的规则很狠：机器上没插 <c>dna_manipulator_module_stabilizer</c>
    /// 模块时，<b>种子直接销毁</b>（MachineDnaManipulator.FinishExtract 里的 else 分支），
    /// 成败都销毁。模组系统落地前这里曾把稳定器内建（hasStabilizer = true）当过渡；
    /// 现在回归原版：稳定器是 <see cref="ModuleEffect.Stabilizer"/> 模组，玩家自己插，
    /// 没插就承受抽离毁种子的风险。DNA 关卡的配货单里配了一块，见 HydroponicPreset。
    /// </summary>
    [Serializable]
    public sealed class DnaMachineTrait : MachineTrait
    {
        /// <summary>
        /// 出厂自带稳定器。没有的话抽离成功与否都会销毁种子（原版行为）。
        ///
        /// 模组系统落地后这条已退役成<b>兼容开关</b>：正常机器填 false，稳定器
        /// 由 dna_stabilizer 模组提供（<see cref="ModuleEffect.Stabilizer"/>）。
        /// 默认值从 true 改成 false 就是那次交接 —— 想要"这台机器天生安全"的
        /// 特殊定义再手动打开。配货单记得给玩家递一块稳定器模组，否则第一颗
        /// 种子就是教学案例。
        /// </summary>
        public bool hasStabilizer = false;
    }
}
