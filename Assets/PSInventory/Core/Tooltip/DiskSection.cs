namespace PSInventory.Core
{
    /// <summary>
    /// DNA 磁盘的 tooltip。一块空白盘和一块写着「强韧 III　3 次」的盘是<b>同一件物品</b>
    /// （同一个 defId，换的只是 sprite），所以背包里不写清内容，玩家只能靠认图 ——
    /// 而六张图里有三张长得差不多。
    ///
    /// 格式和机器面板里 <c>MachineJobs.DescribeItem</c> 那一行完全一致（都走
    /// <see cref="DnaDisk.Describe"/>），免得同一个东西在两个地方写法不同。
    /// </summary>
    public sealed class DiskSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            if (!DnaDisk.IsDisk(item)) return;

            c.AddGap();

            PlantTrait trait = DnaDisk.TraitOf(item);
            if (trait == null)
            {
                // 空白盘：说清它是"载体"而不是"没用的东西"，否则玩家会当成垃圾卖掉。
                c.AddRow("内容", "空白（放进抽取盘记一条特性）", TooltipPalette.Dim);
                return;
            }

            int uses = DnaDisk.UsesOf(item);
            string color = trait.complexity < 0 ? TooltipPalette.Negative : TooltipPalette.Positive;
            c.AddRow("内容", DnaDisk.Describe(item), color);

            // 盘上这条特性在**这个级数**上干多少事，直接写出来。
            // 盘是买"一条能力"的凭据，只写名字和级数（强韧 III）玩家没法比较两块盘。
            string effect = PlantGenetics.DescribeTraitEffect(trait, DnaDisk.RankOf(item));
            if (effect.Length > 0) c.AddRow("效果", effect);

            // 只剩最后一次时明说。盘用完会销毁，玩家该在拖进写入格之前就知道。
            if (uses <= 1) c.Add("最后一次：写完这块盘就没了", TooltipPalette.Value, italic: true, indent: 2);
        }
    }
}
