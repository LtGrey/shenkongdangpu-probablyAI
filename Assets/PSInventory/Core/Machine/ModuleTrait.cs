using System;

namespace PSInventory.Core
{
    /// <summary>模组适配哪一类机器。对应原版 <c>MODULE_TYPE_*</c> 那组 tag。</summary>
    public enum ModuleKind
    {
        /// <summary>通用 —— 什么机器都能插（原版 MODULE_TYPE_UNIVERSAL）。</summary>
        Universal = 0,

        /// <summary>水培机专属（原版 MODULE_TYPE_HYDROPONIC，farm_module 系列）。</summary>
        Hydroponic = 1,

        /// <summary>研磨机专属（原版 MODULE_TYPE_CHEM 的 chem_module，决定研磨损耗档位）。</summary>
        Chem = 2,

        /// <summary>DNA 操作台专属（原版 MODULE_TYPE_DNA_MANIPULATOR）。</summary>
        DnaManipulator = 3,
    }

    /// <summary>
    /// 三轴数值之外的"附加效果"。对应原版 ModuleEffectHelper 里那些按 id 特判的行为 ——
    /// 那边是字符串 id 一串 if，这边是枚举，机器读的时候不用认识模组的 id。
    /// </summary>
    public enum ModuleEffect
    {
        /// <summary>没有附加效果，只有三轴数值。</summary>
        None = 0,

        /// <summary>产量加成：收获时指定作物多产 <see cref="yieldBonus"/> 件（farm_module 系列）。</summary>
        YieldBonus = 1,

        /// <summary>稳定器：DNA 抽离时保留种子。没有它，抽离成败都会销毁种子（原版行为）。</summary>
        Stabilizer = 2,

        /// <summary>正过滤器：抽离池只留非负面特性。</summary>
        PositiveFilter = 3,

        /// <summary>负过滤器：抽离池只留负面特性。</summary>
        NegativeFilter = 4,

        /// <summary>精度：解锁"指定抽取"。面板上的特性选择器只在它插着时生效。</summary>
        Precision = 5,
    }

    /// <summary>
    /// 机器模组。对应原版 <c>ModuleDirectory</c> + <c>ModuleHelper.InitModuleItem</c>
    /// 那一组 BONUS_PERCENTAGE_*_INT tag，数据搬进 Trait（与工程纪律一致：定义只读，
    /// 一个模组物品 = 一份共享数据）。
    ///
    /// ── 三轴是什么 ──
    /// 原版每台机器吃模组加成的方式（ModuleHelper.ApplyBasicModuleEffect）：
    ///   · performance（性能）—— 处理速度按百分比加快；
    ///   · efficiency（效率）—— 每周期耗电按百分比减少；
    ///   · quality（品质）—— 汇总后除以机器的 QUALITY_RATIO 才生效（DNA 台是 2），
    ///     作用于成功率。可正可负：负数就是"插了个拖后腿的"。
    ///
    /// ── 为什么没有卡死 / 损坏 ──
    /// 原版有 MODULE_STUCK_TAG（模组插进去可能拔不出来，要 module_extractor 工具拆）
    /// 和 ruined/corrupt 坏模组。那是"机器事故"玩法的一部分，牵扯事故触发、工具、
    /// 耐久三套东西 —— 先不做，等基础装载跑通再说。三轴数值只在装载时生效，
    /// 没有"temp 被事故打到 0"的分支，所以也用不上 BONUS/TEMP 双值。
    /// </summary>
    [Serializable]
    public sealed class ModuleTrait : ItemTrait
    {
        /// <summary>适配的机器类型。<see cref="ModuleKind.Universal"/> 任何机器都收。</summary>
        public ModuleKind moduleType = ModuleKind.Universal;

        /// <summary>性能加成（%）。正数加快处理，负数拖慢。</summary>
        public int performanceBonus;

        /// <summary>效率加成（%）。正数省电。当前只有水培吃电（电池按格记），
        /// 这根轴接进"等效电耗"之前先保持展示用 —— 别填了数字没效果还找不到原因。</summary>
        public int efficiencyBonus;

        /// <summary>品质加成（%）。汇总后按机器的品质比例折算（DNA 台 ÷2）再进成功率。</summary>
        public int qualityBonus;

        /// <summary>三轴之外的附加效果。</summary>
        public ModuleEffect effect = ModuleEffect.None;

        /// <summary>
        /// 产量加成件数。只在 <see cref="effect"/> == <see cref="ModuleEffect.YieldBonus"/> 时读。
        /// 原版数值：营养果 +1（NUTRIFRUIT_MODULE_BONUS_YIELD）、填充草 +4、
        /// 水苇 +1（HYDROREED_FILTER_YIELD_BONUS）、梦帽菇 +2（DREAM_CAP_NEUTRALIZER_YIELD_BONUS）。
        /// </summary>
        public int yieldBonus;

        /// <summary>
        /// 产量加成限定哪种收获物（<see cref="PlantDef.harvestItemId"/>）。空 = 不限。
        /// 原版 farm 模组都是认作物的：营养果模组插着也不会让填充草多结一颗。
        /// </summary>
        public string targetHarvestId = "";

        public override string DisplayName
        {
            get
            {
                switch (moduleType)
                {
                    case ModuleKind.Hydroponic: return "模组 · 水培";
                    case ModuleKind.Chem: return "模组 · 化学";
                    case ModuleKind.DnaManipulator: return "模组 · DNA";
                    default: return "模组 · 通用";
                }
            }
        }
    }
}
