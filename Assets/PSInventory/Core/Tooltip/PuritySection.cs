namespace PSInventory.Core
{
    /// <summary>
    /// 成型产物的纯度。同一张配方每批成分都不一样，「这一颗比那一颗纯」是纯度玩法
    /// 成立的前提 —— 可背包里两粒药片长得一模一样，不写出来玩家没法比较，只能瞎猜。
    ///
    /// ── 为什么只对实例成分写 ──
    /// 手搓的原料、只有兜底定义的物品都没有 <see cref="ChemContentState"/>，
    /// 它们的成分是"定义上那一份"、不会变，标纯度是噪音。
    /// 数据来源和机器面板那行（<c>MachineJobs.DescribeItem</c>）完全相同，
    /// 免得同一样东西在两个地方显示成两个数。
    ///
    /// ── 为什么不标百分比之外的东西 ──
    /// 手册那张分级表还有一栏"价值修正"（纯品级 +135% / 淀粉级 -95%）。
    /// 那是估价验货落地后才该生效的数，现在写出来只会让玩家以为卖了真能多拿钱 ——
    /// 拿它决定颜色就够了。
    /// </summary>
    public sealed class PuritySection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            if (item == null) return;

            ChemContentState chem = item.GetState<ChemContentState>();
            if (chem == null || chem.composition == null || chem.composition.Count == 0) return;

            // 活性成分是谁由流程表说（产物 id → 唯一一条配方）。查不到 = 这件东西
            // 根本不是成型机做出来的，没有"纯度"这回事。
            ChemProcedure procedure = ChemProcedureDirectory.ByProduct(item.defId);
            if (procedure == null || string.IsNullOrEmpty(procedure.activeLiquidId)) return;

            double percent = Purity.RatioPercent(chem.composition, procedure.activeLiquidId);

            // 档位色按价值修正分三档，方向跟手册那张表一致。
            // 不拿档位名的字符串去比 —— 名字改一个字，颜色就静默失效了。
            int modifier = Purity.ValueModifierPercent(percent);
            string color = modifier >= 40 ? TooltipPalette.Positive
                         : modifier >= 0 ? TooltipPalette.Value
                         : TooltipPalette.Negative;

            c.AddGap();
            // 显示原始比例（一位小数），和档位判断用同一个数 —— 不出现"写着 90% 却是近药用级"的分裂
            c.AddRow("纯度", percent.ToString("0.#") + "% · " + Purity.GradeName(percent), color);
        }
    }
}
