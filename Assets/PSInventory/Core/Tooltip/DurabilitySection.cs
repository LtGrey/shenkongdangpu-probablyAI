namespace PSInventory.Core
{
    /// <summary>
    /// 耐久条。只有真挂了 <see cref="DurabilityState"/> 的物品才会写这一行。
    ///
    /// 对应原版 <c>DurabilityHelper.CreateIngotTooltip</c>：一行 "Durability: 380/1000" + 一条进度条。
    /// 原版那条是真进度条（RichTextBuilder.AddProgressBar，10 格方块）；
    /// 我们的 tooltip 是单个 TMP + 富文本（见 <see cref="TooltipContent"/> 的注释，
    /// 那一版刻意不做逐行节点，所以塞不进真进度条），这里用方块字符凑一条出来 ——
    /// 观感一样，而且不需要动渲染层。
    ///
    /// 颜色按剩余量走：≥50% 绿、≥20% 黄、更低红。原版整条是青色，
    /// 那是给"当铺估价"用的中性色；我们这边耐久只有一个用途（还能不能过滤），
    /// 用颜色直接回答"还能用多久"更有用。
    /// </summary>
    public sealed class DurabilitySection : ITooltipSection
    {
        /// <summary>方块数量。原版进度条也是 10 格。</summary>
        private const int BarCells = 10;

        public void Append(TooltipContent c, GameItem item)
        {
            DurabilityState s = Durability.State(item);
            if (s == null || s.max <= 0) return;

            string color = s.ratio >= 0.5f ? TooltipPalette.Positive
                         : s.ratio >= 0.2f ? TooltipPalette.Value
                         : TooltipPalette.Negative;

            // 同一份状态，两种说法：
            //   滤材 = "耐久" 1000 点，磨光了还能拿去洗、去修（Durability.Repair）；
            //   电池 = "电量" 8 格，用光是"耗尽"，修不回来。
            // 这一行是这两者唯一该在界面上的差别，所以分在这里，别处一律不分开。
            bool cell = PowerCellTrait.IsCell(item);
            string label = cell ? "电量" : "耐久";
            string unit = cell ? " 周期" : string.Empty;
            string dead = cell ? "（已耗尽）" : "（已失效）";

            // 用光了要说人话。"0/1000" 看得出来是坏了吗？看得出来，但不刺眼。
            string value = Bar(s.ratio) + " " + s.current + "/" + s.max + unit + (s.isBroken ? dead : string.Empty);
            c.AddRow(label, value, color);
        }

        private static string Bar(float ratio)
        {
            int filled = (int)(ratio * BarCells + 0.5f);
            if (filled < 0) filled = 0;
            if (filled > BarCells) filled = BarCells;

            var chars = new char[BarCells];
            for (int i = 0; i < BarCells; i++) chars[i] = i < filled ? '▰' : '▱';
            return new string(chars);
        }
    }
}
