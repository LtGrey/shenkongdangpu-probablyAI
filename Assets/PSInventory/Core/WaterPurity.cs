using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 水的纯度（0–10000）与六档命名。对应参考游戏的
    /// <c>WaterHelper.GetWaterPurity</c> + <c>WaterFeatureHelper.WATER_DISPLAY / WATER_PURITIES</c>。
    ///
    /// ── 为什么要有这一层 ──
    /// 读数单本来只报成分：mineral 250 µl、microbe 40 µl、占 2.5%……玩家要自己心算"这算不算好水"。
    /// 原版把这件事压成一个数：<b>水占总体积的比例 × 10000</b>，再按阈值给个名字
    /// （纯水 / 优质水 / 基础水 / 幽灵水 / 锈水 / 沟渠水）。一个词就替掉了整张成分表。
    ///
    /// 这个数不额外存储，每次都从成分现算 —— 和 <see cref="TrayWaterQuality"/> 同一个立场：
    /// 水槽就是一瓶普通液体，倒什么进去长成什么样，别另建一套平行的"水质数据"。
    ///
    /// ── 注意分母 ──
    /// 纯度用<b>总体积</b>当分母，而 <see cref="TrayWaterQuality.Concentration"/> 用<b>水量</b>当分母。
    /// 两个口径不是笔误：栽种的浓度问的是"水里溶了多少"，
    /// 而纯度问的是"这瓶东西里有几成是水"。水被抽干时一个爆表、一个归零，方向正好相反。
    /// </summary>
    public static class WaterPurity
    {
        /// <summary>满值。纯度 = 水量 × 10000 / 总体积。</summary>
        public const int Full = 10000;

        /// <summary>
        /// 六档阈值，<b>从高到低</b>排列。整数照抄原版
        /// <c>WaterFeatureHelper.WATER_PURITIES = {9990, 9900, 9800, 9600, 9000, 3500}</c>。
        ///
        /// 判定方式是"命中第一个 <c>纯度 &gt;= 阈值</c>"，也就是左闭右开 ——
        /// 9989 是优质水，9990 才是纯水。低于最低档（3500）原版给
        /// <c>mech_unknown_water</c>，这里叫「未定级」。
        /// </summary>
        private static readonly int[] Thresholds = { 9990, 9900, 9800, 9600, 9000, 3500 };

        /// <summary>档名。顺序与 <see cref="Thresholds"/> 一一对应。</summary>
        private static readonly string[] Names = { "纯水", "优质水", "基础水", "幽灵水", "锈水", "沟渠水" };

        /// <summary>
        /// 区间文案，照抄原版 <c>WATER_VALUE_DISPLAY</c>。
        /// 有它才能写"基础水（98%–99%）"这种话 —— 光给一个 98.50% 玩家没有参照。
        /// </summary>
        private static readonly string[] Ranges = { "99.9%+", "99%–99.9%", "98%–99%", "96%–98%", "90%–96%", "90%-" };

        /// <summary>低于最低档时 <see cref="Index"/> 的返回值。</summary>
        public const int NoTier = -1;

        /// <summary>
        /// 从成分表算纯度。总容积为 0 时返回 0（原版同样返回 0）。
        /// </summary>
        public static int Of(List<LiquidAmount> contents)
        {
            if (contents == null) return 0;

            int water = LiquidMix.AmountUl(contents, "water");
            if (water <= 0) return 0;

            int total = LiquidMix.TotalUl(contents);
            if (total <= 0) return 0;

            // long 中转：乘 10000 之前先扩宽，免得某格液体量很大时溢出 int。
            long value = (long)water * Full / total;
            if (value > Full) return Full;
            return (int)value;
        }

        /// <summary>容器当前纯度。非容器返回 0。</summary>
        public static int Of(GameItem container)
        {
            LiquidContainerState state = LiquidSystem.State(container);
            return state != null ? Of(state.contents) : 0;
        }

        /// <summary>档位下标（0 = 纯水 … 5 = 沟渠水）。低于 3500 返回 <see cref="NoTier"/>。</summary>
        public static int Index(int purity)
        {
            for (int i = 0; i < Thresholds.Length; i++)
            {
                if (purity >= Thresholds[i]) return i;
            }
            return NoTier;
        }

        /// <summary>档名。逐字对应原版六档，低于最低档写「未定级」。</summary>
        public static string Name(int purity)
        {
            int i = Index(purity);
            return i == NoTier ? "未定级" : Names[i];
        }

        /// <summary>这一档的区间文案，如「98%–99%」。</summary>
        public static string Range(int purity)
        {
            int i = Index(purity);
            return i == NoTier ? "—" : Ranges[i];
        }

        /// <summary>
        /// 百分比，两位小数。原版 <c>FormatPurityPercentage</c> 就是 <c>(纯度 / 100f).ToString("F2") + "%"</c>，
        /// 所以 9850 写作 98.50%。照抄是为了两边对得上，不是为了好看。
        /// </summary>
        public static string Percent(int purity)
        {
            return ((float)purity / 100f).ToString("F2") + "%";
        }

        /// <summary>
        /// 一行结论：「基础水 98.50%（98%–99%）」。
        ///
        /// 三种情况分开写，因为它们对玩家意味着完全不同的事：
        ///   · 瓶里没有水  → 「不含水」（纯酒精、纯酸，谈不上水质）
        ///   · 水是少数派  → 「未定级」（混了大量别的液体，纯度低到没有档位）
        ///   · 有档位        → 「基础水 98.50%（98%–99%）」
        /// </summary>
        public static string Describe(List<LiquidAmount> contents)
        {            if (contents == null) return "不含水";

            int total = LiquidMix.TotalUl(contents);
            if (total <= 0) return "不含水";

            if (LiquidMix.AmountUl(contents, "water") <= 0) return "不含水";

            int purity = Of(contents);
            int i = Index(purity);
            if (i == NoTier) return "未定级（水只占 " + Percent(purity) + "）";

            return Names[i] + " " + Percent(purity) + "（" + Ranges[i] + "）";
        }

        /// <summary>容器版本的 <see cref="Describe(List{LiquidAmount})"/>。</summary>
        public static string Describe(GameItem container)
        {
            LiquidContainerState state = LiquidSystem.State(container);
            return state != null ? Describe(state.contents) : "不含水";
        }
    }
}
