using System;
using System.Collections.Generic;
using System.Text;

namespace PSInventory.Core
{
    /// <summary>
    /// 一条特性在种子上的等级。存档里就是 (id, rank) 两个值 —— 存 id 不存引用，
    /// 和 <c>MachineState.selectedProcedureId</c> 同一个理由：资产引用会悬空，id 不会。
    /// </summary>
    [Serializable]
    public struct PlantTraitRank
    {
        public string id;
        public int rank;

        public PlantTraitRank(string id, int rank)
        {
            this.id = id;
            this.rank = rank;
        }

        public override string ToString()
        {
            return id + ":" + rank;
        }
    }

    /// <summary>
    /// 遗传计算。对应参考游戏的 <c>PlantGeneticsHelper</c>（ps_decomp，917 行）。
    ///
    /// ── 它到底在算什么 ──
    /// 三条公式，其余全是围绕它们的增删查：
    ///
    ///   等级缩放   scale(rank) = rank ^ 0.75
    ///              → 不是线性。二级只有 1.68 倍、十级 5.62 倍。原版这么设计是为了
    ///                让"叠很多级"仍然有收益但不至于爆表，我们照抄，别改成 rank。
    ///
    ///   数值乘算   multiplier(stat) = Π (1 + 每级百分比 × scale / 100)
    ///              → 多条特性连乘，不是连加。下限 0.0001（原版 MIN_STAT_MULTIPLIER），
    ///                防止叠满负特性把乘数压成 0 之后出现除零。
    ///
    ///   复杂度     complexity = Σ 特性复杂度 × (当前级 - 天生级)  + 热量
    ///              → 只算"被改动过的那部分"。原生带的等级不涨复杂度，
    ///                否则每种作物一出生就背着几十点，改造永远不可能成功。
    ///
    /// ── 存储位置 ──
    /// 原版把特性塞进物品的 tag 表（<c>PLANT_TRAIT_{id}</c> = 等级）。我们没那么一套
    /// 通用 tag，所以放进 <see cref="GrowthState.traits"/> —— 特性本来就只对"会长的东西"
    /// 有意义，而种子的 GrowthState 是出厂就挂好的（见 ItemDefinition.Create）。
    ///
    /// 纯 C#，不引 UnityEngine：pstest 里能不启编辑器整条跑完。
    /// </summary>
    public static class PlantGenetics
    {
        /// <summary>等级指数。别改成 1 —— 见类注释。</summary>
        public const float RANK_EXPONENT = 0.75f;

        /// <summary>百分比下限。原版 <c>MIN_RANKED_PERCENT</c>。</summary>
        public const float MIN_RANKED_PERCENT = -99.99f;

        /// <summary>乘数下限。原版 <c>MIN_STAT_MULTIPLIER</c>，防止除零。</summary>
        public const float MIN_STAT_MULTIPLIER = 0.0001f;

        /// <summary>
        /// 随机源。默认不固定种子；测试里用 <see cref="SetSeed"/> 钉死，
        /// 否则"25% 概率多给一颗种子"这种断言会随机红。
        /// </summary>
        private static Random rng = new Random();

        public static void SetSeed(int seed)
        {
            rng = new Random(seed);
        }

        // ─────────── 等级与百分比 ───────────

        /// <summary>rank^0.75。rank ≤ 0 视为没有这条特性，返回 0。</summary>
        public static float RankScale(int rank)
        {
            if (rank <= 0) return 0f;
            return (float)Math.Pow(rank, RANK_EXPONENT);
        }

        /// <summary>一条特性在某一级上给的实际百分比。一级 25% 的二级是 42.05%，不是 50%。</summary>
        public static float RankedPercent(float percentAtRankOne, int rank)
        {
            if (rank <= 0) return 0f;
            float v = percentAtRankOne * RankScale(rank);
            return v < MIN_RANKED_PERCENT ? MIN_RANKED_PERCENT : v;
        }

        /// <summary>
        /// 数值键 → 玩家看得懂的名字。tooltip、机器面板、磁盘说明共用这一张表 ——
        /// 三处各写一份的话，"生长速度"和"生长快"迟早会同时出现在两块屏幕上。
        /// </summary>
        public static string StatLabel(string stat)
        {
            switch (stat)
            {
                case PlantTraitList.STAT_GROWTH_SPEED: return "生长速度";
                case PlantTraitList.STAT_HARVEST_QUANTITY: return "收成";
                case PlantTraitList.STAT_WATER_USE: return "耗水";
                case PlantTraitList.STAT_CONTAMINANT_SENSITIVITY: return "脏水伤害";
                case PlantTraitList.STAT_SEED_YIELD: return "回种";
                default: return stat;
            }
        }

        /// <summary>特性表的五个数值键，按"玩家关心的顺序"排（生长 → 收成 → 耗水 → 抗性 → 回种）。</summary>
        public static readonly string[] StatKeys =
        {
            PlantTraitList.STAT_GROWTH_SPEED,
            PlantTraitList.STAT_HARVEST_QUANTITY,
            PlantTraitList.STAT_WATER_USE,
            PlantTraitList.STAT_CONTAMINANT_SENSITIVITY,
            PlantTraitList.STAT_SEED_YIELD,
        };

        /// <summary>带符号的百分比文案：42 → "+42%"，-30 → "-30%"。用 ASCII 减号，别指望字体里有 U+2212。</summary>
        public static string SignedPercent(float percent)
        {
            return (percent >= 0f ? "+" : "-") + Math.Abs(percent).ToString("0") + "%";
        }

        /// <summary>
        /// 一条特性在**这一级**上到底改了什么，写成一句人话：「生长速度 +42%」。
        ///
        /// 为什么必须带等级：百分比不是线性的（每级 × rank^0.75），
        /// 速生 I 是 25%，II 是 42%，III 是 57%。只写「速生 II」等于什么都没说 ——
        /// 玩家没法判断它值不值得占一个排他位。
        ///
        /// 基因组那两条特殊：它们不动数值，改的是"编辑这件事有多难"，
        /// 所以按每级 ±4 点复杂度单独翻译，不然它们会显示成空。
        /// </summary>
        public static string DescribeTraitEffect(PlantTrait trait, int rank)
        {
            if (trait == null || rank <= 0) return "";

            var parts = new List<string>();

            if (trait.id == "simple_genome" || trait.id == "complex_genome")
            {
                int per = trait.id == "simple_genome"
                    ? -PlantTraitList.GENOME_COMPLEXITY_PER_RANK
                    : PlantTraitList.GENOME_COMPLEXITY_PER_RANK;
                parts.Add("改造复杂度 " + (per * rank > 0 ? "+" : "") + (per * rank));
            }

            for (int i = 0; i < StatKeys.Length; i++)
            {
                float pct = trait.GetStatPercent(StatKeys[i], rank);
                if (pct == 0f) continue;
                parts.Add(StatLabel(StatKeys[i]) + " " + SignedPercent(pct));
            }

            if (parts.Count == 0)
            {
                // 兜底：收了特性却忘了挂数值，比显示成空白更该让人看见。
                return trait.description ?? "";
            }

            var sb = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) sb.Append("、");
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 这一株身上**实际生效**的加总。数据来源是 <see cref="GetStatMultiplier"/> ——
        /// 也就是生长引擎自己用的那个函数，不是另算一遍。
        ///
        /// 这是"我怎么知道效果有没有起作用"的答案：面板上这行只要跟着变，
        /// 就说明特性真的进了计算；写了特性而这行是空的，那就是没接上。
        /// 只列偏离 100% 的项 —— 一条条列 "+0%" 只会把真正在动的那几项淹掉。
        /// </summary>
        public static string DescribeActiveEffects(GrowthState growth)
        {
            if (growth == null || growth.traits == null || growth.traits.Count == 0) return "";

            var sb = new StringBuilder();
            for (int i = 0; i < StatKeys.Length; i++)
            {
                float mul = GetStatMultiplier(growth, StatKeys[i]);
                if (Math.Abs(mul - 1f) < 0.005f) continue;

                if (sb.Length > 0) sb.Append("　");
                sb.Append(StatLabel(StatKeys[i])).Append(' ')
                  .Append(SignedPercent((mul - 1f) * 100f));
            }
            return sb.ToString();
        }

        /// <summary>面板上的等级写法：1 → I，4 → IV，4000 以上直接写数字（罗马数字太长）。</summary>
        public static string RankLabel(int rank)
        {
            if (rank <= 0 || rank >= 4000) return rank.ToString();

            int[] values = { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };
            string[] symbols = { "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I" };

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < values.Length; i++)
            {
                while (rank >= values[i])
                {
                    sb.Append(symbols[i]);
                    rank -= values[i];
                }
            }
            return sb.ToString();
        }

        // ─────────── 读写等级 ───────────

        public static int GetTraitRank(GrowthState growth, string traitId)
        {
            if (growth == null || growth.traits == null || string.IsNullOrEmpty(traitId)) return 0;

            for (int i = 0; i < growth.traits.Count; i++)
            {
                if (growth.traits[i].id == traitId) return growth.traits[i].rank;
            }
            return 0;
        }

        /// <summary>
        /// 设等级。rank ≤ 0 等于移除这条特性。
        /// 表里查不到的 id 直接忽略 —— 存档里留着已经删掉的特性 id 时不该整帧崩。
        /// </summary>
        public static void SetTraitRank(GrowthState growth, string traitId, int rank)
        {
            if (growth == null || string.IsNullOrEmpty(traitId)) return;
            if (PlantTraitRegistry.Get(traitId) == null) return;

            if (growth.traits == null) growth.traits = new List<PlantTraitRank>();

            for (int i = 0; i < growth.traits.Count; i++)
            {
                if (growth.traits[i].id != traitId) continue;

                if (rank <= 0) growth.traits.RemoveAt(i);
                else
                {
                    PlantTraitRank t = growth.traits[i];
                    t.rank = rank;
                    growth.traits[i] = t;
                }
                return;
            }

            if (rank > 0) growth.traits.Add(new PlantTraitRank(traitId, rank));
        }

        public static void ClearTraits(GrowthState growth)
        {
            if (growth != null && growth.traits != null) growth.traits.Clear();
        }

        /// <summary>
        /// 按特性表顺序取出这件种子身上的全部特性（不带表里没有的 id）。
        /// 用表顺序而不是存档顺序：面板上的排列才不会因为读档而变。
        /// </summary>
        public static List<PlantTraitRank> TraitsOf(GrowthState growth)
        {
            var list = new List<PlantTraitRank>();
            if (growth == null || growth.traits == null) return list;

            IReadOnlyList<PlantTrait> all = PlantTraitRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                int rank = GetTraitRank(growth, all[i].id);
                if (rank > 0) list.Add(new PlantTraitRank(all[i].id, rank));
            }
            return list;
        }

        public static bool HasAnyTrait(GrowthState growth)
        {
            return TraitsOf(growth).Count > 0;
        }

        // ─────────── 数值 ───────────

        /// <summary>
        /// 某个数值的总乘数（所有特性连乘）。没有特性时正好是 1。
        /// 面板上显示"生长 -12%"也是从它反推的，别另算一套。
        /// </summary>
        public static float GetStatMultiplier(GrowthState growth, string stat)
        {
            float mul = 1f;
            if (growth == null || growth.traits == null) return mul;

            IReadOnlyList<PlantTrait> all = PlantTraitRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                PlantTrait trait = all[i];
                int rank = GetTraitRank(growth, trait.id);
                if (rank <= 0) continue;

                float percent = trait.GetStatPercent(stat, rank);
                if (percent == 0f) continue;
                mul *= 1f + percent / 100f;
            }
            return mul < MIN_STAT_MULTIPLIER ? MIN_STAT_MULTIPLIER : mul;
        }

        /// <summary>需要的进度。速生是把这个数<b>除</b>下去，不是每周期多加进度。</summary>
        public static int RequiredProgress(GrowthState growth, PlantDef def)
        {
            if (def == null) return 1;
            float mul = GetStatMultiplier(growth, PlantTraitList.STAT_GROWTH_SPEED);
            int v = (int)Math.Round(def.requiredProgress / mul);
            return v < 1 ? 1 : v;
        }

        /// <summary>一次收几件。四舍五入远离零（原版 MidpointRounding.AwayFromZero）。</summary>
        public static int HarvestQuantity(GrowthState growth, PlantDef def)
        {
            if (def == null) return 0;
            float mul = GetStatMultiplier(growth, PlantTraitList.STAT_HARVEST_QUANTITY);
            return (int)Math.Round(def.harvestQuantity * (double)mul, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// 每周期耗多少水，<b>返回 µl</b>（液体系统全用 µl）。
        ///
        /// 定义里写的是 ml（原版 <c>.Water(mlPerCycle)</c> 的量纲），这里乘 1000 换成 µl ——
        /// 原版是 <c>WaterHelper.RemoveMl(容器, GetWaterUsePerCycle(seed))</c>，同一个换算点在那边。
        /// 换在这一处，调用点（生长引擎、面板读数、缺水判定）就都只说 µl，不会各自换算一次。
        /// </summary>
        public static int WaterUsePerCycle(GrowthState growth, PlantDef def)
        {
            if (def == null) return 0;
            float mul = GetStatMultiplier(growth, PlantTraitList.STAT_WATER_USE);
            return (int)Math.Round(def.waterUseRate * 1000.0 * mul);
        }

        /// <summary>
        /// 污染敏感度乘数。它乘在"作物倍率 × 污染伤害"外面 —— 强韧 30% 就是 0.7 倍。
        /// 原来这里是个常量 1.0，注释写着"保留为常量方便后续接基因系统"，接的就是这个。
        /// </summary>
        public static float ContaminantSensitivity(GrowthState growth)
        {
            return GetStatMultiplier(growth, PlantTraitList.STAT_CONTAMINANT_SENSITIVITY);
        }

        /// <summary>回种份数的期望乘数：1 份 → 1.25 份（多籽一级）。</summary>
        public static float SeedYield(GrowthState growth)
        {
            return GetStatMultiplier(growth, PlantTraitList.STAT_SEED_YIELD);
        }

        /// <summary>
        /// 这一轮实际回几颗种子。整数部分必给，小数部分是概率 —— 原版的算法：
        /// 1.25 → 保底 1 颗 + 25% 概率再来一颗。这样多籽不会因为取整永远看不出效果。
        /// </summary>
        public static int SeedCopies(GrowthState growth)
        {
            float mul = SeedYield(growth);
            int whole = (int)mul;
            float frac = mul - whole;
            return whole + (Roll(frac * 100f) ? 1 : 0);
        }

        private static bool Roll(float percent)
        {
            if (percent <= 0f) return false;
            if (percent >= 100f) return true;
            return rng.NextDouble() * 100.0 < percent;
        }

        // ─────────── 复杂度（DNA 操作台的计价基础） ───────────

        /// <summary>
        /// 基因复杂度。只算"被改动过"的部分：当前等级 - 天生等级。
        /// 天生带的等级不计入 —— 否则营养果一出生就背着 complex_genome II，永远改不动。
        /// </summary>
        public static int GetComplexity(GrowthState growth, PlantDef def)
        {
            int total = 0;
            IReadOnlyList<PlantTrait> all = PlantTraitRegistry.All;

            for (int i = 0; i < all.Count; i++)
            {
                PlantTrait trait = all[i];
                int rank = GetTraitRank(growth, trait.id);
                int innate = def != null ? def.GetInnateRank(trait.id) : 0;
                int diff = rank - innate;

                if (diff < 0) total += Math.Abs(trait.complexity) * -diff;
                else total += trait.complexity * diff;

                total += GenomeOffset(trait) * rank;
            }
            return total;
        }

        /// <summary>基因组那条特性把复杂度推了多少。simple = -4/级，complex = +4/级。</summary>
        private static int GenomeOffset(PlantTrait trait)
        {
            if (trait.id == "simple_genome") return -PlantTraitList.GENOME_COMPLEXITY_PER_RANK;
            if (trait.id == "complex_genome") return PlantTraitList.GENOME_COMPLEXITY_PER_RANK;
            return 0;
        }

        /// <summary>有效复杂度 = 复杂度 + 热量。操作过一次就发热，越改越难。</summary>
        public static int GetEffectiveComplexity(GrowthState growth, PlantDef def)
        {
            return GetComplexity(growth, def) + (growth != null ? growth.geneticHeat : 0);
        }

        /// <summary>这一粒种子是不是"被改造过"。天生就带的等级不算改动。</summary>
        public static bool IsModified(GrowthState growth, PlantDef def)
        {
            if (growth == null || def == null) return false;

            IReadOnlyList<PlantTrait> all = PlantTraitRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (GetTraitRank(growth, all[i].id) != def.GetInnateRank(all[i].id)) return true;
            }
            return false;
        }

        // ─────────── 初始化 / 继承 ───────────

        /// <summary>按作物定义写入天生特性。新种子出厂时调一次。</summary>
        public static void InitInnate(GrowthState growth, PlantDef def)
        {
            if (growth == null || def == null) return;

            if (growth.traits == null) growth.traits = new List<PlantTraitRank>();
            else growth.traits.Clear();

            foreach (KeyValuePair<string, int> kv in def.innateTraits)
            {
                SetTraitRank(growth, kv.Key, kv.Value);
            }
            growth.geneticHeat = 0;
        }

        /// <summary>
        /// 回种：子代照抄父代全部等级。
        ///
        /// 原版就是这么做的（<c>InheritTraits</c> 逐条复制，然后清热量）——
        /// **没有随机变异、没有孟德尔分离**。这条要记住，不然容易照着自己想象的
        /// "遗传"去加一套概率，结果和原版玩法南辕北辙：
        /// 原版的变异不靠天，靠 DNA 操作台手动改，改了还要承担失败风险。
        /// </summary>
        public static void Inherit(GrowthState parent, GrowthState child)
        {
            if (parent == null || child == null) return;

            IReadOnlyList<PlantTrait> all = PlantTraitRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                string id = all[i].id;
                SetTraitRank(child, id, GetTraitRank(parent, id));
            }
            child.geneticHeat = 0;
        }

        /// <summary>
        /// 特性变了之后刷新实例上的派生字段。
        /// <see cref="GrowthState.requiredProgress"/> 是存在实例上的（允许单株单独调），
        /// 所以特性一改就得重算；进度超了要跟着夹回去，不然会卡在"1000/500"这种状态。
        /// </summary>
        public static void Refresh(GrowthState growth, PlantDef def)
        {
            if (growth == null || def == null) return;

            growth.requiredProgress = RequiredProgress(growth, def);
            if (growth.progress > growth.requiredProgress) growth.progress = growth.requiredProgress;
            if (growth.progress < 0) growth.progress = 0;
        }

        // ─────────── 施加校验 ───────────

        /// <summary>
        /// 能不能把这条件质打到这粒种子上。reason 是给面板直接显示的中文，
        /// 不是错误码 —— 原版也是这么干的（<c>PlantGeneticsText.BlockXxx</c>）。
        /// </summary>
        public static bool CanApply(GrowthState growth, PlantDef def, PlantTrait trait, out string reason)
        {
            reason = "";

            if (growth == null || def == null || trait == null)
            {
                reason = "没有可以改造的种子";
                return false;
            }
            if (trait.locked)
            {
                reason = trait.displayName + " 不能手动施加";
                return false;
            }
            if (trait.requiresSeedReturn && !def.returnsSeeds)
            {
                reason = trait.displayName + " 对不回种的作物没有效果";
                return false;
            }
            if (GetTraitRank(growth, trait.id) >= trait.maxRank)
            {
                reason = trait.displayName + " 已经到顶了";
                return false;
            }

            PlantTrait clash = GetIncompatible(growth, trait);
            if (clash != null)
            {
                reason = trait.displayName + " 与 " + clash.displayName + " 不能共存";
                return false;
            }

            PlantTrait sameGroup = GetExclusive(growth, trait);
            if (sameGroup != null)
            {
                reason = trait.displayName + " 与 " + sameGroup.displayName + " 同组，只能留一个";
                return false;
            }

            return true;
        }

        private static PlantTrait GetIncompatible(GrowthState growth, PlantTrait trait)
        {
            List<PlantTraitRank> mine = TraitsOf(growth);
            for (int i = 0; i < mine.Count; i++)
            {
                if (mine[i].id == trait.id) continue;

                PlantTrait other = PlantTraitRegistry.Get(mine[i].id);
                if (other == null) continue;

                if (trait.IsIncompatibleWith(other.id) || other.IsIncompatibleWith(trait.id)) return other;
            }
            return null;
        }

        private static PlantTrait GetExclusive(GrowthState growth, PlantTrait trait)
        {
            if (string.IsNullOrEmpty(trait.exclusiveGroup)) return null;

            List<PlantTraitRank> mine = TraitsOf(growth);
            for (int i = 0; i < mine.Count; i++)
            {
                if (mine[i].id == trait.id) continue;

                PlantTrait other = PlantTraitRegistry.Get(mine[i].id);
                if (other != null && other.exclusiveGroup == trait.exclusiveGroup) return other;
            }
            return null;
        }

        // ─────────── DNA 操作台：计价、加热、加级、抽离 ───────────
        //
        // 这一节是"人工变异"的全部数学。原理上是复杂度决定代价，代价分两处付：
        //   ① 风险 —— 成功率每涨 1 点复杂度掉 5 个百分点，保底 5%；
        //   ② 后遗症 —— 每操作一次都发热（HeatGain），热了就等于复杂度更高。
        //
        // 原版还有第三处代价：时间（一次操作跑二十几个周期）。我们不要了 ——
        // 操作台按一次就结算，它不吃电、不占天、不参与别的系统，周期数换算出来
        // 没有任何东西消费（见 MachineJobs.TryStart）。少这一条，剩下两条才是
        // 玩家真正感觉得到的东西：成功率决定赌不赌，发热决定还能改几次。
        //
        // ② 是最容易漏的一条：原版 <c>AddHeat</c> 在<b>成功和失败时都调</b>。
        // 失败不退钱、只让人更热，于是"反复撞运气"是一条越走越窄的路。
        // 想要洗掉热量只有一个办法：回种（<see cref="Inherit"/> 里清 0）。

        /// <summary>一次操作的基础发热。原版 <c>AddHeat</c>：<c>2 + |特性复杂度|</c>。</summary>
        public const int HEAT_BASE = 2;

        /// <summary>基础成功率（%）。原版 <c>GetSuccessChance</c> 里的 95。</summary>
        public const int OPERATION_BASE_SUCCESS = 95;

        /// <summary>每点有效复杂度扣几个百分点。</summary>
        public const int OPERATION_SUCCESS_PER_COMPLEXITY = 5;

        /// <summary>成功率下限（%）。原版 <c>Mathf.Clamp(..., 5, 100)</c> —— 再难也有 5% 的念想。</summary>
        public const int OPERATION_MIN_SUCCESS = 5;

        /// <summary>这条特性操作一次会发多少热。成功失败都一样。</summary>
        public static int HeatGain(PlantTrait trait)
        {
            return HEAT_BASE + (trait != null ? Math.Abs(trait.complexity) : 0);
        }

        /// <summary>
        /// 发热。<b>成功和失败都要调</b> —— 见本节开头 ③，这是操作台唯一的失败惩罚。
        /// </summary>
        public static void AddHeat(GrowthState growth, PlantTrait trait)
        {
            if (growth == null) return;
            growth.geneticHeat += HeatGain(trait);
        }

        public static void ClearHeat(GrowthState growth)
        {
            if (growth != null) growth.geneticHeat = 0;
        }

        /// <summary>
        /// 这次操作的成功率（%）。原版 <c>95 - 5 × max(0, 复杂度)</c>，夹到 [5, 100]。
        ///
        /// 用 <see cref="GetEffectiveComplexity"/> 而不是裸复杂度：热量要算进去。
        /// 少这一步的话，热到冒烟的种子和刚出生的种子一样好改，"越改越难"就没了。
        /// </summary>
        public static int SuccessChance(GrowthState growth, PlantDef def)
        {
            int complexity = GetEffectiveComplexity(growth, def);
            int value = OPERATION_BASE_SUCCESS - OPERATION_SUCCESS_PER_COMPLEXITY * Math.Max(0, complexity);
            if (value < OPERATION_MIN_SUCCESS) return OPERATION_MIN_SUCCESS;
            if (value > 100) return 100;
            return value;
        }

        /// <summary>掷骰。测试里用 <see cref="SetSeed"/> 钉死。</summary>
        public static bool RollSuccess(int chancePercent)
        {
            if (chancePercent <= 0) return false;
            if (chancePercent >= 100) return true;
            return rng.NextDouble() * 100.0 < chancePercent;
        }

        /// <summary>
        /// 加上若干级（磁盘上写的级数）。返回加完之后的等级。
        /// 原版 <c>ApplyTrait</c> 的形状一样：<c>Math.Max(1, ranks)</c> 保证至少加一级。
        /// </summary>
        public static int ApplyRank(GrowthState growth, PlantDef def, PlantTrait trait, int ranks = 1)
        {
            if (growth == null || trait == null) return 0;

            int next = GetTraitRank(growth, trait.id) + (ranks < 1 ? 1 : ranks);
            if (!trait.IsUnlimited && next > trait.maxRank) next = trait.maxRank;

            SetTraitRank(growth, trait.id, next);
            Refresh(growth, def);
            return next;
        }

        /// <summary>
        /// 抽离：掉一级。抽到 0 就是从种子上消失了。
        /// 原版 <c>RemoveTraitRank</c> 同样是 <c>Math.Max(0, rank - 1)</c>，一次只掉一级。
        /// </summary>
        public static int RemoveRank(GrowthState growth, PlantDef def, PlantTrait trait)
        {
            if (growth == null || trait == null) return 0;

            int next = Math.Max(0, GetTraitRank(growth, trait.id) - 1);
            SetTraitRank(growth, trait.id, next);
            Refresh(growth, def);
            return next;
        }

        /// <summary>
        /// 能不能从这粒种子上把这条特性抽出来。
        ///
        /// 挡 locked（基因组那两条只能天生带，不能抽也不能写）——
        /// 原版 <c>CanExtractOntoDisk</c> 与 <c>GetExtractableTraits</c> 里都有这一道。
        /// </summary>
        public static bool CanExtract(GrowthState growth, PlantTrait trait, out string reason)
        {
            reason = "";

            if (growth == null || trait == null)
            {
                reason = "没有可以抽离的特性";
                return false;
            }
            if (trait.locked)
            {
                reason = trait.displayName + " 不能抽离（只能天生带有）";
                return false;
            }
            if (GetTraitRank(growth, trait.id) <= 0)
            {
                reason = "这粒种子上没有 " + trait.displayName;
                return false;
            }
            return true;
        }

        /// <summary>
        /// 这粒种子上所有能抽的特性（排除 locked）。面板按这张表列候选。
        /// 顺序是特性表顺序，读档不会变。
        /// </summary>
        public static List<PlantTrait> ExtractableTraits(GrowthState growth)
        {
            var list = new List<PlantTrait>();
            if (growth == null) return list;

            IReadOnlyList<PlantTrait> all = PlantTraitRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].locked) continue;
                if (GetTraitRank(growth, all[i].id) > 0) list.Add(all[i]);
            }
            return list;
        }

        /// <summary>
        /// 从这粒种子上挑一条特性来抽：优先玩家指定的那条，没有就随机。
        ///
        /// 指定那条<b>必须在候选表里</b>才算数 —— 玩家可能选了一条种子上压根没有的特性
        /// （换过种子之后选择器还停在旧值），那时要退回随机，而不是抽出一个不存在的东西。
        /// </summary>
        public static PlantTrait PickExtractable(GrowthState growth, string preferredId)
        {
            return PickFromPool(ExtractableTraits(growth), preferredId);
        }

        /// <summary>
        /// 从<b>给定池</b>里挑：优先玩家指定的那条，没有就随机。
        ///
        /// 和 <see cref="PickExtractable"/> 拆开是因为过滤器：机器插了正/负过滤器模组时，
        /// 候选池先被筛过一遍（只留非负面 / 只留负面），挑选逻辑本身不变 ——
        /// 池是机器的规矩，挑选是种子的事，两层别搅在一起。
        /// </summary>
        public static PlantTrait PickFromPool(List<PlantTrait> pool, string preferredId)
        {
            if (pool == null || pool.Count == 0) return null;

            if (!string.IsNullOrEmpty(preferredId))
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i].id == preferredId) return pool[i];
                }
            }
            return pool[rng.Next(pool.Count)];
        }

        /// <summary>
        ///
        /// 原版 <c>ExtractionUses</c> 的规矩：这条特性是作物<b>天生</b>带的，就抽几级写几次
        /// （营养果天生速生 II → 抽出来是块两用磁盘）；不是天生的、纯人工加的，只写 1 次。
        /// 理由不难猜：天生特性是"这一品种的固有本事"，更稳定；人工加上去的是"临时补的一笔"，
        /// 抽下来也就能用一回。
        /// </summary>
        public static int ExtractionUses(GrowthState growth, PlantDef def, PlantTrait trait)
        {
            if (growth == null || trait == null) return 1;

            int innate = def != null ? def.GetInnateRank(trait.id) : 0;
            if (innate <= 0) return 1;

            int rank = GetTraitRank(growth, trait.id);
            return rank > 1 ? rank : 1;
        }

        // ─────────── 显示 ───────────

        /// <summary>面板上那一行："速生 II、强韧 I"。没有特性返回空串。</summary>
        public static string DescribeTraits(GrowthState growth)
        {
            List<PlantTraitRank> list = TraitsOf(growth);
            if (list.Count == 0) return "";

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                PlantTrait trait = PlantTraitRegistry.Get(list[i].id);
                if (trait == null) continue;

                if (sb.Length > 0) sb.Append("、");
                sb.Append(trait.displayName);
                if (trait.maxRank > 1) sb.Append(' ').Append(RankLabel(list[i].rank));
            }
            return sb.ToString();
        }
    }
}
