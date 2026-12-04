namespace PSInventory.Core
{
    /// <summary>
    /// 容器里有多少：<c>25/750ml</c>。对应原游戏 <c>WaterHelper.CreateWaterContainerTooltip</c>。
    ///
    /// **这一行是玩家判断配比时唯一的读数**，所以它必须在 tooltip 上、而且必须是实时的 ——
    /// 悬停的每一帧都是当场读 <see cref="LiquidSystem.TotalUl"/>，不倒、不蒸发就还是那个数，
    /// 倒完再看立刻变。不做缓存，因为 tooltip 本来就是"当下这一刻"的读数。
    ///
    /// **有刻度 / 没刻度两套写法已经合并成一套**（原版是没刻度的只给"过半"这类模糊值）。
    /// 理由：那个规则是想让玩家"买没刻度的便宜容器就得接受看不清"，但它把
    /// "这瓶还能装多少"这件最基础的信息也一起藏了，配比时只能靠猜。
    /// 现在所有液体容器都报 `当前/容量`，<see cref="LiquidContainerTrait.graduated"/> 仍然留着
    /// （将来接"机器按刻度精确取液"时要用），只是不再决定这一行怎么写。
    ///
    /// **只报容量，不报成分**。原版也看不见成分 —— 一瓶标着水的氰化物在背包里
    /// 和真水长得一样，这正是化学链要靠"验"而不是"看"的地方。
    /// 想看瓶里有什么，得拿探针（<see cref="ProbeTrait"/>）去点一下容器
    /// （<see cref="AnalysisWindow"/> + <see cref="LiquidAnalysis"/>）。
    /// 以前这里列过前三种成分、还标过"含剧毒"，等于免费把化验结果送给了玩家，已经删掉。
    /// </summary>
    public sealed class LiquidSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            LiquidContainerTrait container = item.def != null ? item.def.LiquidContainer : null;
            if (container == null) return;

            int capacity = container.CapacityUl;
            if (capacity <= 0) return;

            int current = LiquidSystem.TotalUl(item);

            c.AddGap();
            c.AddRow("容量", LiquidAnalysis.Gauge(ToMl(current), ToMl(capacity)), TooltipPalette.Body);
        }

        /// <summary>µl → ml（四舍五入到整数）。显示只要整数，小数点在这里没有信息量。</summary>
        private static int ToMl(int microLiters)
        {
            return (microLiters + LiquidMix.UlPerMl / 2) / LiquidMix.UlPerMl;
        }
    }
}
