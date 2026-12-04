namespace PSInventory.Core
{
    /// <summary>
    /// 手册的"能翻"提示：双击翻开，翻到的是这一章。
    ///
    /// 为什么值得单独一行：双击这手势在背包里已经背了三个意思（开机器、开滤口、开手册），
    /// 玩家不可能靠猜发现"这本书也能双击"。一行提示比一段教学便宜得多。
    ///
    /// 而且这一行自带内容 —— 「双击翻阅　芬太片」直接告诉他这一章是什么，
    /// 不用真翻开才知道自己拿的是哪一章。
    /// </summary>
    public sealed class GuideSection : ITooltipSection
    {
        public void Append(TooltipContent content, GameItem item)
        {
            GuideBookTrait trait = GuideBookTrait.Of(item);
            if (trait == null) return;

            ChemProcedure procedure = GuideBookTrait.Resolve(item);
            string what = procedure != null ? procedure.displayName : "目录";

            content.AddRow("双击翻阅", what, TooltipPalette.Accent);
        }
    }
}
