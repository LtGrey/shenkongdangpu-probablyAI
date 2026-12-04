using System.Collections.Generic;
using System.Text;

namespace PSInventory.Core
{
    /// <summary>
    /// 种子的遗传信息。有 <see cref="GrowthState"/> 的东西才有这一段 ——
    /// 也就是说 7 种种子、以及从它们身上长出来的每一粒后代。
    ///
    /// ── 为什么非要有这一段 ──
    /// 遗传系统落地之后，"这粒填充草"和"另一粒填充草"可以完全不是一回事：
    /// 一边是天生四条，一边是被人抽掉两级强韧、又塞了两级娇弱、还热到冒烟。
    /// 在加这一段之前，这两粒种子在背包里长得一模一样 —— 连 tooltip 都一字不差。
    /// 玩家改造完把种子从操作台拖回背包，就再也认不出哪颗是自己改的了。
    ///
    /// ── 三行分别回答三个问题 ──
    ///   特性  它带了什么（正绿 / 负红 / 锁定灰）
    ///   生长  所以它会长成什么样（进度、产量、水耗、回种）
    ///   基因  所以它好不好改（复杂度、成功率）
    ///
    /// ── 关于「隐形的基因」 ──
    /// <c>simple_genome</c> / <c>complex_genome</c> 这两条在原版里是<b>看不见</b>的：
    /// 它们不动任何数值，只改编辑难度，所以不出现在任何一条属性里。
    /// 但玩家恰恰最需要知道它们 —— "为什么这颗种子改一次只剩 55% 成功率"的答案就在这儿。
    /// 所以这里把它们照常列进特性行（灰色），再单独补一句"抽不出、也写不进"，
    /// 免得有人以为那是漏了翻译的怪东西。
    /// </summary>
    public sealed class SeedSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            GrowthState g = item.GetState<GrowthState>();
            if (g == null) return;

            PlantDef def = PlantTable.Get(item.defId) ?? PlantTable.Get(g.plantId);
            if (def == null) return;

            c.AddGap();

            // 不单开一行写作物名：物品名本来就是「填充草种子」，再写一遍只是噪音。
            // "被改造过没有"这个信号放在基因行 —— 那里本来就在讲"这粒被改到什么程度"。
            AppendTraits(c, g);
            AppendGrowth(c, g, def);
            AppendWater(c, g, def);
            AppendGenetics(c, g, def);
        }

        // ── 特性 ──

        /// <summary>
        /// 一条特性一行，**后面跟着它在这一级上的实际效果**。
        ///
        /// 只写「速生 II」等于什么都没说：百分比是按 rank^0.75 走的，
        /// 速生 I 是 25%、II 是 42%、III 是 57% —— 玩家光看罗马数字猜不出值不值。
        /// 早先这里把所有特性挤在" · "一行里，34 字宽一折行就分不清谁配谁了。
        /// </summary>
        private static void AppendTraits(TooltipContent c, GrowthState g)
        {
            List<PlantTraitRank> list = PlantGenetics.TraitsOf(g);
            if (list.Count == 0)
            {
                c.AddRow("特性", "无", TooltipPalette.Dim);
                return;
            }

            var locked = new List<PlantTrait>();
            bool first = true;

            for (int i = 0; i < list.Count; i++)
            {
                PlantTrait t = PlantTraitRegistry.Get(list[i].id);
                if (t == null) continue;

                // 颜色就是语义：绿的能要，红的要躲，灰的不归你管。
                // 用 complexity 分正负而不是另立一个 bool —— 它和操作台的计价是同一个数，
                // 分开维护迟早会出现"看着是绿的、改起来却很贵"。
                string color = t.locked ? TooltipPalette.Dim
                             : t.complexity > 0 ? TooltipPalette.Positive
                             : t.complexity < 0 ? TooltipPalette.Negative
                             : TooltipPalette.Body;

                var sb = new StringBuilder();
                sb.Append("<color=").Append(color).Append('>').Append(t.displayName);
                if (t.maxRank > 1) sb.Append(' ').Append(PlantGenetics.RankLabel(list[i].rank));
                sb.Append("</color>");

                // 效果跟等级挂钩，而且直接用 GetStatPercent 算 ——
                // 和生长引擎读的是同一个函数，不存在"写着 +42%、实际算 +25%"。
                string effect = PlantGenetics.DescribeTraitEffect(t, list[i].rank);
                if (effect.Length > 0)
                {
                    sb.Append("　").Append(effect);
                }

                if (first) c.AddRow("特性", sb.ToString());
                else c.Add(sb.ToString(), null, false, false, 4);
                first = false;

                if (t.locked) locked.Add(t);
            }

            for (int i = 0; i < locked.Count; i++)
            {
                c.Add(locked[i].displayName + " 只能天生带有：抽不出，也写不进", TooltipPalette.Dim,
                      italic: true, indent: 2);
            }
        }

        // ── 生长：这一粒会长成什么样 ──

        /// <summary>
        /// 生效后的数，以及<b>原始数</b>。
        ///
        /// 括号里那个"原始 N"是这一段的重点：它是"特性有没有起作用"的判据。
        /// 填充草天生速生 II，进度就是 11 → 8；如果有人把特性表或乘数改坏了，
        /// 这两个数会一起变回 11 —— 玩家（和我）一眼就能看出来。
        /// 没被特性碰过的数不写括号，免得每行都挂个一样的前后值。
        /// </summary>
        private static void AppendGrowth(TooltipContent c, GrowthState g, PlantDef def)
        {
            var sb = new StringBuilder();

            sb.Append("进度 ").Append(g.progress).Append('/').Append(g.requiredProgress);
            if (g.requiredProgress != def.requiredProgress)
                sb.Append("（原始 ").Append(def.requiredProgress).Append('）');

            int harvest = PlantGenetics.HarvestQuantity(g, def);
            sb.Append("　收成 ").Append(harvest);
            if (harvest != def.harvestQuantity)
                sb.Append("（原始 ").Append(def.harvestQuantity).Append('）');

            // 耗水按 ml 报：内部是 µl，玩家读的是"这一株一周期喝多少毫升"。
            int water = PlantGenetics.WaterUsePerCycle(g, def);
            sb.Append("　水 ").Append((water / 1000f).ToString("0.#")).Append("ml/周期");
            if (water != def.waterUseRate * 1000)
                sb.Append("（原始 ").Append(def.waterUseRate).Append("ml）");

            // 不回种的作物（咖啡）写"不回种"，不写 ×0 —— 后者看着像坏了。
            if (def.returnsSeeds) sb.Append("　回种 ×").Append(PlantGenetics.SeedYield(g).ToString("0.##"));
            else sb.Append("　不回种");

            c.AddRow("生长", sb.ToString());
        }

        // ── 水质：这一粒要什么样的水 ──

        /// <summary>
        /// 矿物窗口与污染敏感度。两样都写在 <see cref="PlantDef"/> 里、也在
        /// <c>GrowthEngine</c> 里真在算，但界面此前一个字都没写 ——
        /// 玩家只知道"健康在掉"，不知道为什么掉。
        ///
        /// <b>为什么用百分比而不是万分比</b>：规则内部（<see cref="TrayWaterQuality"/>）
        /// 用的是万分比浓度，而读数单的成分占比列显示的是百分比。玩家拿两个不同口径的数
        /// 没法比 —— 所以这里统一翻成百分比，让他能直接拿读数单上的 "mineral 2.5%"
        /// 对照这一行的 "矿 0%–2%"。
        ///
        /// 有一点近似要说清：这里的窗口是"矿物 ÷ 水量"，读数单的占比是"矿物 ÷ 总体积"。
        /// 水培槽里水是主体，两者差不到 1%；只有水被别的液体顶掉时才会明显偏离 ——
        /// 那种情况下本来就该去看读数单，而不是靠这一行。
        /// </summary>
        private static void AppendWater(TooltipContent c, GrowthState g, PlantDef def)
        {
            var sb = new StringBuilder();

            int low = def.nutrimentLevel - def.nutrimentRange;
            int high = def.nutrimentLevel + def.nutrimentRange;
            if (low < 0) low = 0;

            sb.Append("矿 ").Append(Share(low)).Append('–').Append(Share(high));

            // 污染那半句用"实际有多脆"而不是分开报两个倍率：
            // 伤害 = 查表(浓度 × 基因敏感度) × 作物倍率，两个因子玩家都要，
            // 但分开写成"×1.26　基因 ×0.7"没人愿意在 tooltip 里做乘法。
            // 这里给乘积当相对脆弱度 —— 查表是分档的，它不精确，方向是对的。
            double effect = def.contaminantEffect;
            if (effect <= 0.0)
            {
                sb.Append("　免疫污染");
            }
            else
            {
                double sens = PlantGenetics.ContaminantSensitivity(g);
                sb.Append("　污染 ×").Append((effect * sens).ToString("0.##"));
            }

            c.AddRow("水质", sb.ToString());
        }

        /// <summary>万分比 → 百分比文案。250 → "2.5%"，200 → "2%"。</summary>
        private static string Share(int perMyriad)
        {
            return (perMyriad / 100f).ToString("0.#") + "%";
        }

        // ── 基因：这一粒好不好改 ──

        private static void AppendGenetics(TooltipContent c, GrowthState g, PlantDef def)
        {
            int complexity = PlantGenetics.GetEffectiveComplexity(g, def);
            int chance = PlantGenetics.SuccessChance(g, def);

            var sb = new StringBuilder();
            if (PlantGenetics.IsModified(g, def)) sb.Append("已改造　");
            sb.Append("复杂度 ").Append(complexity > 0 ? "+" : "").Append(complexity);
            // 报成功率，不报"要跑几个周期"：操作台按一次就结算，周期那个数没人消费。
            sb.Append("　改造 ").Append(chance).Append('%');

            // 热量藏在复杂度里会让"为什么这次这么慢"变得没法解释，所以单独点出来。
            if (g.geneticHeat > 0) sb.Append("（其中发热 +").Append(g.geneticHeat).Append('）');

            // 难度用颜色前置：成功率低于一半就开始刺眼，剩下去看正文色。
            string color = chance < 50 ? TooltipPalette.Negative
                         : chance < 80 ? TooltipPalette.Value
                         : TooltipPalette.Body;

            c.AddRow("基因", sb.ToString(), color);
        }
    }
}
