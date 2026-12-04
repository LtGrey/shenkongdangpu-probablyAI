using System.Text;

namespace PSInventory.Core
{
    /// <summary>
    /// 机器模组的三行数据：插哪台机器、三轴加几个点、三轴之外还干了什么。
    ///
    /// ── 为什么非要有这一段 ──
    /// 模组的全部数据都在 <see cref="ModuleTrait"/> 里，可在此之前 tooltip 只有
    /// 「[MODULE]」这个英文标签加一句中文描述 —— 玩家要把"+16%"从描述句里读出来，
    /// 而且看不到"它能不能插我这台机器"。机器面板那边（<see cref="MachineJobs.DescribeModules"/>）
    /// 报的是**插上之后**的合计，插之前无从比较两块模组哪个更值。
    ///
    /// ── 三行分别回答三个问题 ──
    ///   适配  能插进哪台机器（<see cref="ModuleKind"/>）
    ///   加成  三轴各几点（<see cref="ModuleTrait.performanceBonus"/> 等）
    ///   效果  三轴之外的事（稳定器 / 正负过滤 / 精度 / 增产）
    ///
    /// ── 没有数字的模组怎么办 ──
    /// 化学模组三轴全 0、效果 None，它的收益是"研磨损耗降一档"，而档位是按**插了几件**
    /// 算的（<see cref="MachineJobs.BlendLoss"/>），挂在物品身上报不出来。所以这里
    /// 只留"适配：研磨机"一行，具体档位交给描述 —— 不硬凑一行假数据。
    /// </summary>
    public sealed class ModuleSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            if (item == null || item.def == null) return;

            ModuleTrait m = item.def.GetTrait<ModuleTrait>();
            if (m == null) return;          // 不是模组，这段不出场

            c.AddGap();
            c.AddRow("适配", MachineName(m.moduleType));

            bool hasNegative;
            string bonus = Bonuses(m, out hasNegative);
            if (bonus.Length > 0)
            {
                // 有负项就整行退回正文色：一行里一半绿一半红要靠内嵌标签，
                // 而 <see cref="TooltipContent.AddRow"/> 只上一个值色，混色得手写标签，不值。
                c.AddRow("加成", bonus, hasNegative ? TooltipPalette.Body : TooltipPalette.Positive);
            }

            string effect = Effect(m);
            if (effect.Length > 0) c.AddRow("效果", effect, TooltipPalette.Accent);
        }

        /// <summary>这条模组能插进哪台机器。<see cref="ModuleKind.Universal"/> 哪台都收。</summary>
        public static string MachineName(ModuleKind kind)
        {
            switch (kind)
            {
                case ModuleKind.Hydroponic: return "水培机";
                case ModuleKind.Chem: return "研磨机";
                case ModuleKind.DnaManipulator: return "DNA 操作台";
                default: return "通用 · 任何有模组槽的机器";
            }
        }

        /// <summary>三轴合计。全 0 返回空串（化学模组就是这种，别画一行"速度 +0%"）。</summary>
        public static string Bonuses(ModuleTrait m, out bool hasNegative)
        {
            hasNegative = m.performanceBonus < 0 || m.efficiencyBonus < 0 || m.qualityBonus < 0;
            var sb = new StringBuilder();

            Append(sb, "速度", m.performanceBonus, false);
            // 省电这根轴还没接进电耗（见 ModuleTrait.efficiencyBonus 的注释），
            // 照实标一句"未接线" —— 不然玩家插上发现一点没省，会当成 bug 来报。
            // 接上线那天，把这个 suffix 删掉就行。
            Append(sb, "省电", m.efficiencyBonus, true);
            Append(sb, "品质", m.qualityBonus, false);

            return sb.ToString();
        }

        private static void Append(StringBuilder sb, string label, int value, bool unwired)
        {
            if (value == 0) return;
            if (sb.Length > 0) sb.Append('　');
            sb.Append(label).Append(' ').Append(value > 0 ? "+" : "").Append(value).Append('%');
            if (unwired) sb.Append("（未接线）");
        }

        /// <summary>三轴之外的效果。<see cref="ModuleEffect.None"/> 返回空串。</summary>
        public static string Effect(ModuleTrait m)
        {
            switch (m.effect)
            {
                case ModuleEffect.YieldBonus:
                    return "产量 +" + m.yieldBonus + "（" + TargetName(m.targetHarvestId) + "）";
                case ModuleEffect.Stabilizer:
                    return "抽离失败不毁种子";
                case ModuleEffect.PositiveFilter:
                    return "抽离池只留正面特性";
                case ModuleEffect.NegativeFilter:
                    return "抽离池只留负面特性";
                case ModuleEffect.Precision:
                    return "解锁指定抽取";
                default:
                    return "";
            }
        }

        /// <summary>
        /// 增产模组认的是收获物 id（<c>fillerweed</c> 这种），直接吐原文玩家看不懂，
        /// 翻成物品表里的中文名。查不到就回落 id —— 别静默吞成空白。
        /// </summary>
        private static string TargetName(string harvestId)
        {
            if (string.IsNullOrEmpty(harvestId)) return "不限作物";
            ItemDefinition target = ItemDirectory.Get(harvestId);
            return target != null && !string.IsNullOrEmpty(target.displayName)
                ? target.displayName
                : harvestId;
        }
    }
}
