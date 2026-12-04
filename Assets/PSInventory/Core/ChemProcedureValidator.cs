using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 化学流程的静态校验。和 <see cref="LevelPresetValidator"/> 同一个思路、同一个 Issue 类型。
    ///
    /// 它查的是"这条流程在我们这堆数据上到底跑不跑得通"，分两类：
    ///
    ///   <b>错误</b>（一定跑不通，必须改）
    ///     · 流程 id / 产物 id 为空、id 重复
    ///     · 产物物品不存在 —— 成型机会造出一个查不到定义的空壳
    ///     · 步骤引用的机器不存在，或者存在但不是那种机器（把蒸发步骤填成研磨机）
    ///     · 步骤引用的液体 id 不存在 —— 反应永远不触发，且不报错
    ///     · 成型体积 ≤ 0，或活性成分是空/不存在
    ///     · 温度区间反了（min &gt; max）
    ///     · 缺 Finish 步骤，或 Finish 不在最后 —— 这条流程没有出口
    ///
    ///   <b>提示</b>（能跑，但数据看着可疑）
    ///     · 必需步骤没有机器承接（等于这一步玩家做不了）
    ///     · 成型活性成分和最后一条反应步骤的产物对不上
    ///     · 成型要求干透，但流程里没有蒸发步骤 —— 那就只能靠手等，实际上做不到
    ///     · 反应步骤既没有温度也没有溶剂，也没什么可消耗的
    ///
    /// 为什么不抛异常：一次看完所有毛病，而不是改一个跑一次。这条规矩抄自 CatalogValidator。
    /// </summary>
    public static class ChemProcedureValidator
    {
        public static List<CatalogValidator.Issue> Validate(IEnumerable<ChemProcedure> procedures)
        {
            var issues = new List<CatalogValidator.Issue>();

            // 校验依赖物品表和液体表。没先加载的话，引用检查会全部报"不存在"，
            // 那种满屏红字比不校验更糟。
            ItemDirectory.EnsureLoaded();
            LiquidDirectory.EnsureLoaded();

            if (procedures == null)
            {
                issues.Add(new CatalogValidator.Issue("(流程表)", "流程表是 null。", true));
                return issues;
            }

            var seen = new HashSet<string>();
            int index = 0;

            foreach (ChemProcedure p in procedures)
            {
                index++;
                if (p == null)
                {
                    issues.Add(new CatalogValidator.Issue("(第 " + index + " 条)",
                        "流程表里有一个 null 条目。", true));
                    continue;
                }

                string who = string.IsNullOrEmpty(p.id) ? "(第 " + index + " 条)" : p.id;
                ValidateOne(p, who, seen, issues);
            }

            return issues;
        }

        /// <summary>单条流程的校验。公开出来是为了让编辑器工具能只查选中的那一条。</summary>
        public static List<CatalogValidator.Issue> ValidateOne(ChemProcedure p)
        {
            ItemDirectory.EnsureLoaded();
            LiquidDirectory.EnsureLoaded();
            return ValidateOne(p, p != null && !string.IsNullOrEmpty(p.id) ? p.id : "(流程)", new HashSet<string>(), new List<CatalogValidator.Issue>());
        }

        private static List<CatalogValidator.Issue> ValidateOne(
            ChemProcedure p, string who, HashSet<string> seenIds, List<CatalogValidator.Issue> issues)
        {
            // ── 身份 ──
            if (string.IsNullOrEmpty(p.id))
            {
                issues.Add(new CatalogValidator.Issue(who, "没有 id。", true));
            }
            else if (!seenIds.Add(p.id))
            {
                issues.Add(new CatalogValidator.Issue(who, "id 重复。两条流程只有一条会生效。", true));
            }

            if (string.IsNullOrEmpty(p.displayName))
            {
                issues.Add(new CatalogValidator.Issue(who, "没有 displayName，面板上会是空白标题。", true));
            }

            // ── 产物 ──
            if (string.IsNullOrEmpty(p.productItemId))
            {
                issues.Add(new CatalogValidator.Issue(who, "没有 productItemId，成型机不知道该造什么。", true));
            }
            else if (!ItemDirectory.Has(p.productItemId))
            {
                issues.Add(new CatalogValidator.Issue(who,
                    "产物 \"" + p.productItemId + "\" 在物品表里查不到 —— 成型会造出一个空壳。", true));
            }

            // ── 成型参数 ──
            if (p.requiredVolumeUl <= 0)
            {
                issues.Add(new CatalogValidator.Issue(who,
                    "requiredVolumeUl=" + p.requiredVolumeUl + "，任何一瓶都满足不了（或永远满足）。", true));
            }

            if (string.IsNullOrEmpty(p.activeLiquidId))
            {
                issues.Add(new CatalogValidator.Issue(who,
                    "没有 activeLiquidId —— 成型时不检查那一味在不在，一瓶清水也会被做成药。", true));
            }
            else if (!LiquidDirectory.Has(p.activeLiquidId))
            {
                issues.Add(new CatalogValidator.Issue(who,
                    "活性成分 \"" + p.activeLiquidId + "\" 在液体表里不存在。", true));
            }

            // ── 步骤 ──
            if (p.steps == null || p.steps.Count == 0)
            {
                issues.Add(new CatalogValidator.Issue(who, "一个步骤都没有。", true));
                return issues;
            }

            bool hasEvaporate = false;
            string lastReactOutput = null;

            for (int i = 0; i < p.steps.Count; i++)
            {
                ChemStep s = p.steps[i];
                string where = "第 " + (i + 1) + " 步（" + ChemProcedureRules.StepKindName(
                    s != null ? s.kind : ChemStepKind.React) + "）";

                if (s == null)
                {
                    issues.Add(new CatalogValidator.Issue(who, where + "是 null。", true));
                    continue;
                }

                if (s.kind == ChemStepKind.Evaporate) hasEvaporate = true;
                if (s.kind == ChemStepKind.React && !string.IsNullOrEmpty(s.outputLiquidId)) lastReactOutput = s.outputLiquidId;

                // Finish 必须在最后：放在中间意味着"成型之后还要再加工一遍成品"，
                // 那条路我们没有（成型产出的是一件新物品，不再是液体容器）。
                if (s.kind == ChemStepKind.Finish && i != p.steps.Count - 1)
                {
                    issues.Add(new CatalogValidator.Issue(who, where + " 是成型步骤，但后面还有步骤。成型必须是最后一步。", true));
                }

                // 机器：空 = 没实现；非空 = 必须在物品表里，而且是那种机器
                if (string.IsNullOrEmpty(s.machineItemId))
                {
                    if (s.required)
                    {
                        issues.Add(new CatalogValidator.Issue(who,
                            where + " 没有机器承接，但它是必需步骤 —— 玩家走到这里会卡住。", false));
                    }
                }
                else
                {
                    ValidateMachine(who, where, s, issues);
                }

                // 温度区间
                if (s.tempMaxC > 0f && s.tempMinC > s.tempMaxC)
                {
                    issues.Add(new CatalogValidator.Issue(who,
                        where + " 温度区间反了：" + s.tempMinC + " ~ " + s.tempMaxC + "。", true));
                }
                if (s.tempMaxC < 0f || s.tempMinC < 0f)
                {
                    issues.Add(new CatalogValidator.Issue(who, where + " 温度是负数。", true));
                }

                // 溶剂
                if (!string.IsNullOrEmpty(s.solventLiquidId) && !LiquidDirectory.Has(s.solventLiquidId))
                {
                    issues.Add(new CatalogValidator.Issue(who,
                        where + " 的溶剂 \"" + s.solventLiquidId + "\" 在液体表里不存在。", true));
                }
                if (s.solventFactorMax > 0f && s.solventFactorMin > s.solventFactorMax)
                {
                    issues.Add(new CatalogValidator.Issue(who,
                        where + " 溶剂倍数区间反了：" + s.solventFactorMin + " ~ " + s.solventFactorMax + "。", true));
                }

                // 进出口液体
                if (!string.IsNullOrEmpty(s.inputLiquidId) && !LiquidDirectory.Has(s.inputLiquidId))
                {
                    issues.Add(new CatalogValidator.Issue(who,
                        where + " 的输入液体 \"" + s.inputLiquidId + "\" 在液体表里不存在。", true));
                }
                if (!string.IsNullOrEmpty(s.outputLiquidId) && !LiquidDirectory.Has(s.outputLiquidId))
                {
                    // 成型那一步的产物是物品，不是液体。填在这里就是拿物品 id 去查液体表，
                    // 一定查不到 —— 报"液体不存在"会把人引到错的方向，所以先点破这一点。
                    if (s.kind == ChemStepKind.Finish)
                    {
                        issues.Add(new CatalogValidator.Issue(who,
                            where + " 填了 outputLiquidId=\"" + s.outputLiquidId +
                            "\"。成型产出的是物品，应该填在流程的 productItemId 上，这一步不用写。", true));
                    }
                    else
                    {
                        issues.Add(new CatalogValidator.Issue(who,
                            where + " 的输出液体 \"" + s.outputLiquidId + "\" 在液体表里不存在。", true));
                    }
                }

                // 反应步骤什么条件都没有，多半是数据没填完
                if (s.kind == ChemStepKind.React && s.required &&
                    s.tempMinC <= 0f && string.IsNullOrEmpty(s.solventLiquidId) &&
                    string.IsNullOrEmpty(s.inputLiquidId))
                {
                    issues.Add(new CatalogValidator.Issue(who,
                        where + " 既没有温度、也没有溶剂和输入液体 —— 这步不会发生任何事。", false));
                }
            }

            // ── 整体一致性 ──
            if (p.FinishStep == null)
            {
                issues.Add(new CatalogValidator.Issue(who, "没有成型步骤 —— 这条流程没有出口。", true));
            }

            if (!string.IsNullOrEmpty(p.activeLiquidId) && !string.IsNullOrEmpty(lastReactOutput) &&
                p.activeLiquidId != lastReactOutput)
            {
                issues.Add(new CatalogValidator.Issue(who,
                    "成型要的活性成分是 \"" + p.activeLiquidId + "\"，但最后一条反应步骤产出的是 \"" +
                    lastReactOutput + "\" —— 中间少了一步转化，或者其中一处填错了。", false));
            }

            if (p.requireDry && !hasEvaporate)
            {
                issues.Add(new CatalogValidator.Issue(who,
                    "要求干透，但流程里没有蒸发步骤 —— 靠等待蒸不干，成型会永远卡在「还没干透」。", false));
            }

            return issues;
        }

        private static void ValidateMachine(string who, string where, ChemStep s, List<CatalogValidator.Issue> issues)
        {
            ItemDefinition def = ItemDirectory.Get(s.machineItemId);
            if (def == null)
            {
                issues.Add(new CatalogValidator.Issue(who,
                    where + " 引用的机器 \"" + s.machineItemId + "\" 在物品表里查不到。", true));
                return;
            }

            MachineTrait machine = def.GetTrait<MachineTrait>();
            if (machine == null)
            {
                issues.Add(new CatalogValidator.Issue(who,
                    where + " 引用的 \"" + s.machineItemId + "\" 不是机器 —— 它没有机器能力块。", true));
                return;
            }

            MachineKind expected = ChemProcedureRules.ExpectedMachineKind(s.kind);
            if (machine.kind != expected)
            {
                issues.Add(new CatalogValidator.Issue(who,
                    where + " 需要的是 " + expected + "，但 \"" + s.machineItemId + "\" 是 " + machine.kind + "。", true));
            }

            // 加热类步骤要的温度，这台机器能不能烧到。
            // 这条抓的是"配方写了 130°C，但加热板上限只有 99°C"——
            // 表现是容器一直停在 99、反应永远不触发，玩家只会以为机器坏了。
            HeatingMachineTrait heater = def.GetTrait<HeatingMachineTrait>();
            if (heater != null && s.tempMinC > heater.maxTargetTempC)
            {
                issues.Add(new CatalogValidator.Issue(who,
                    where + " 要 " + s.tempMinC + "°C 才反应，但加热板上限是 " +
                    heater.maxTargetTempC + "°C（升级前只能到 " + heater.maxTargetTempC + "）。", true));
            }
        }
    }
}
