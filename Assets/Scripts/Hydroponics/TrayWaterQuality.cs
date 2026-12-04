using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 水培水质判定。对应参考游戏的 <c>WaterHelper.GetContaminantPercentage</c>
    /// 和 <c>HydroponicHelper.HandleContaminant</c> / <c>ApplyContaminantEffect</c>。
    ///
    /// ── 移植后的接缝 ──
    /// 旧版读字典版化学成分（已删除的旧体系）。项目主体换成
    /// <see cref="LiquidContainerState.contents"/>（List&lt;LiquidAmount&gt;）之后，
    /// 这里改成读 List，浓度计算统一走 <see cref="LiquidMix.AmountUl"/>。
    /// 水质数据没有另建一套 —— 水槽里就是一瓶普通的液体容器物品，倒什么水进去长成什么样。
    /// </summary>
    public static class TrayWaterQuality
    {
        /// <summary>
        /// 分母（"water" 这个液体的量）为 0 时的哨兵浓度。
        /// 取 1000000 是为了让后续"浓度 &gt; 上限"和"污染物 &gt; 200"分支必然命中——
        /// 水没了，植株当然该以最狠的方式受损，而不是静默免疫。
        /// </summary>
        public const int NotSubmerged = 1000000;

        /// <summary>
        /// 浓度（万分比）= 该液体量 × 10000 / 水量。
        /// 注意口径：不是百分比。mineral 150 / water 10000 = 浓度 150，即 1.5%。
        /// 分母用的是 <c>water</c> 这一种液体的量，不是 contents 的总体积——
        /// 参考游戏就是拿水当溶剂基准，污染物再多也不稀释分母。
        /// </summary>
        public static int Concentration(List<LiquidAmount> contents, string liquidId)
        {
            if (contents == null) return NotSubmerged;
            int waterVolume = LiquidMix.AmountUl(contents, "water");
            if (waterVolume <= 0) return NotSubmerged;

            // 用 long 中转：万一某格液体量很大，先乘 10000 会溢出 int。
            long value = (long)LiquidMix.AmountUl(contents, liquidId) * 10000 / waterVolume;
            if (value > int.MaxValue) return int.MaxValue;
            if (value < 0) return 0;
            return (int)value;
        }

        /// <summary>
        /// 污染基础伤害查表。分段区间是左开右闭（num &lt;= 10 才免伤，num = 15 落在第二档）。
        /// sensitivity 阶段一固定 1.0，但保留参数，后续基因/模块系统会用到。
        /// </summary>
        public static int ContaminantDamage(int concentration, double sensitivity)
        {
            // num = min(1000000, round(浓度 × sensitivity))
            long scaled = (long)Math.Round(concentration * sensitivity);
            int num = scaled > NotSubmerged ? NotSubmerged : (int)scaled;
            if (num < 0) num = 0;

            if (num <= 10) return 0;
            if (num <= 15) return 15;
            if (num <= 20) return 20;
            if (num <= 25) return 30;
            if (num <= 30) return 40;
            if (num <= 40) return 60;
            if (num <= 60) return 80;
            if (num <= 100) return 160;
            if (num <= 200) return 320;
            return 640;   // num > 200
        }
    }
}
