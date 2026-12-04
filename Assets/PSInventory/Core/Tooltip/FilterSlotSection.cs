namespace PSInventory.Core
{
    /// <summary>
    /// 滤口状态。只有带滤口的容器（<see cref="LiquidContainerTrait.filter"/>）才会写。
    ///
    /// 三种情况三种话：
    ///   没滤口        → 什么都不写（普通瓶子不该看到这一行）
    ///   滤口空着      → "滤口 空着（双击打开滤口）" —— 提示怎么用，而不是只报状态
    ///   装了滤材      → "滤口 韧棉织物 ▰▰▰▰▰▰▰▰▰▰ 990/1000"
    ///
    /// 为什么把滤材耐久也写在这里、而不是等玩家去悬停那块布：
    /// <b>装在滤口里的布已经不在背包里了</b>（槽接管了它），玩家悬停不到它。
    /// 不写在这，耐久就成了一个看不见的数字 —— 而它恰恰是"什么时候该换布"的唯一依据。
    /// 面板里也能看到同一串数（<see cref="FilterPanel"/>），这里留一份是为了不打开面板也能扫一眼。
    /// </summary>
    public sealed class FilterSlotSection : ITooltipSection
    {
        private const int BarCells = 10;

        public void Append(TooltipContent c, GameItem item)
        {
            if (!LiquidFilter.IsFilterContainer(item)) return;

            GameItem filter = LiquidFilter.FilterOf(item);
            if (filter == null)
            {
                c.AddRow("滤口", "空着（双击打开滤口）", TooltipPalette.Dim);
                return;
            }

            string name = filter.GetDisplayName();
            DurabilityState s = Durability.State(filter);
            if (s == null || s.max <= 0)
            {
                c.AddRow("滤口", name);
                return;
            }

            string color = s.ratio >= 0.5f ? TooltipPalette.Positive
                         : s.ratio >= 0.2f ? TooltipPalette.Value
                         : TooltipPalette.Negative;

            c.AddRow("滤口", name + " " + Bar(s.ratio) + " " + s.current + "/" + s.max, color);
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
