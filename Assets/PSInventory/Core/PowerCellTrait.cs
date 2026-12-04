using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 电源能力块：这件东西能往外供电，供多少格。
    ///
    /// 对应原版那几个电力 tag（<c>POWER_SOURCE_ITEM_TAG</c> / <c>POWER_ENERGY_TAG</c> /
    /// <c>POWER_MAX_ENERGY_TAG</c> / <c>POWER_BANDWIDTH_TAG</c>）。
    /// 原版那套是<b>连续功率分配</b>：每台机器每秒记一个 kW 需求，一个电源按带宽
    /// 把 kJ 分下去，分不到就掉速。我们没有"持续耗电"的场景 —— 我们的机器是
    /// **一次一个周期**（见 <see cref="MachineJobs.RunCycle"/>），中间那 8 秒里
    /// 机器并不"正在用电"，它只是在等进度条走满。
    ///
    /// 所以这里不做 kW/kJ 那套分配，改成<b>按周期计数</b>：一格电 = 一个周期。
    /// 这是有意的简化，而不是"电力系统还没做"—— 后者会让这台机器永远跑不起来，
    /// 而前者现在就能玩：装一块电池跑八个周期，灯灭一格，跑完换一块。
    ///
    /// 什么时候该换成原版那套：等出现"同一块电源同时带三台机器、功率不够就一起变慢"
    /// 这种玩法时。那时 <see cref="maxCharge"/> 要换成 kJ，扣法从"每周期扣 1"换成
    /// "每周期扣 (kW × 秒)"，<see cref="MachineJobs"/> 里那一行 Consume 的位置不用动。
    /// </summary>
    [Serializable]
    public sealed class PowerCellTrait : ItemTrait
    {
        /// <summary>
        /// 满电时能撑几个周期。这是**定义级**的数（同一型号的电池一样多），
        /// 现在还剩几格是实例级的，存在 <see cref="DurabilityState"/> 里 ——
        /// 见 <see cref="PowerCell"/> 的注释，为什么跟耐久共用一个状态。
        /// </summary>
        public int maxCharge = 8;

        public override string DisplayName
        {
            get { return "电源 · 能量电池 " + maxCharge + " 周期"; }
        }

        /// <summary>取能力块。不是电源就返回 null。</summary>
        public static PowerCellTrait Of(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<PowerCellTrait>() : null;
        }

        /// <summary>这件东西是不是一块电池。</summary>
        public static bool IsCell(GameItem item)
        {
            return Of(item) != null;
        }
    }
}
