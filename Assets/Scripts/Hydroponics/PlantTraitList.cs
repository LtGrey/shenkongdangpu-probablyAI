namespace PSInventory.Core
{
    /// <summary>
    /// 特性表本体。对应参考游戏的 <c>PlantTraitList.Register</c>（ps_decomp/PlantTraitList.cs）。
    ///
    /// 数值一律照抄，别在这里调平衡：这些百分比是"每级"的值，实际效果还要乘
    /// rank^0.75（<see cref="PlantGenetics.RankedPercent"/>），看着小的数字叠几级就很大了。
    ///
    /// ── 只收进来 13 条，剩下的留在原版 ──
    /// 原版 26 条（ps_decomp 里数 `PlantTraitRegistry.Add` 就是 26 次），
    /// 这里收的是**在我们这套系统里真的会产生效果**的那些：
    ///
    ///   生长   fast_grower / slow_grower          → 需要的进度（<see cref="PlantDef.requiredProgress"/>）
    ///   产量   bountiful / sparse                 → 一次收几件
    ///   用水   drought_resistant / thirsty        → 每周期耗水
    ///   抗性   hardy / frail                      → 污染伤害倍率
    ///   种子   fertile / infertile                → 回种份数
    ///   基因组 simple_genome / complex_genome     → 编辑难度（DNA 操作台，阶段二）
    ///   多生   perennial                          → 收完继续结果
    ///
    /// 没收进来的，以及它们卡在哪：
    ///   edible / nutritious / nutrient_poor / delicious / unappetizing
    ///       → 食物与售价系统（我们还没有卡路里和商店）
    ///   production_caffeine / production_coffee_mush / production_dream_cap_mush / potent / weak
    ///       → 化学灌注（产物里灌液体的那套，我们的化学系统还没接到收获上）
    ///   dense            → 产物耐久（水苇那种耐用品；有 Durability，但收获物目前不按特性调最大耐久）
    ///   purifying / polluting → 水质净化（要把生长周期里的水成分往回改）
    ///
    /// 这些等对应的系统落地再补进来 —— 先塞进来只会得到"面板上写着 +25% 但什么都不发生"
    /// 的假特性，比没有更糟。
    /// </summary>
    public static class PlantTraitList
    {
        // ── 数值键。字符串照抄原版的 tag 名，好处是查原版代码时能直接对上 ──
        public const string STAT_GROWTH_SPEED = "GROWTH_SPEED";
        public const string STAT_HARVEST_QUANTITY = "HARVEST_QUANTITY";
        public const string STAT_WATER_USE = "WATER_USE";
        public const string STAT_CONTAMINANT_SENSITIVITY = "CONTAMINANT_SENSITIVITY";
        public const string STAT_SEED_YIELD = "SEED_YIELD";

        // ── 排他组 ──
        public const string GROUP_GROWTH = "growth";
        public const string GROUP_YIELD = "yield";
        public const string GROUP_WATER = "water";
        public const string GROUP_RESILIENCE = "resilience";
        public const string GROUP_SEEDS = "seeds";
        public const string GROUP_GENOME = "genome";

        // ── 每级百分比（原版常量逐字搬）──
        public const float FAST_GROWER_PERCENT = 25f;
        public const float BOUNTIFUL_PERCENT = 20f;
        public const float DROUGHT_RESISTANT_PERCENT = -25f;
        public const float HARDY_PERCENT = -30f;
        public const float FERTILE_PERCENT = 25f;
        public const float PERENNIAL_HARVEST_PERCENT = -25f;
        public const float PERENNIAL_GROWTH_PERCENT = -20f;
        public const float PERENNIAL_SEED_PERCENT = -50f;
        public const int GENOME_COMPLEXITY_PER_RANK = 4;

        public static void Register()
        {
            // ── 生长 ──
            PlantTraitRegistry.Add(new PlantTrait("fast_grower", "速生", 4,
                    "长得快：需要的进度更少。")
                .Stat(STAT_GROWTH_SPEED, FAST_GROWER_PERCENT).UnlimitedRank().Exclusive(GROUP_GROWTH));

            PlantTraitRegistry.Add(new PlantTrait("slow_grower", "迟生", -3,
                    "长得慢：需要的进度更多。")
                .Stat(STAT_GROWTH_SPEED, -FAST_GROWER_PERCENT).UnlimitedRank().Exclusive(GROUP_GROWTH));

            // ── 产量 ──
            PlantTraitRegistry.Add(new PlantTrait("bountiful", "丰产", 4,
                    "收成更多。")
                .Stat(STAT_HARVEST_QUANTITY, BOUNTIFUL_PERCENT).UnlimitedRank().Exclusive(GROUP_YIELD));

            PlantTraitRegistry.Add(new PlantTrait("sparse", "歉收", -3,
                    "收成更少。")
                .Stat(STAT_HARVEST_QUANTITY, -BOUNTIFUL_PERCENT).UnlimitedRank().Exclusive(GROUP_YIELD));

            // ── 用水 ──
            PlantTraitRegistry.Add(new PlantTrait("drought_resistant", "耐旱", 2,
                    "喝水少。")
                .Stat(STAT_WATER_USE, DROUGHT_RESISTANT_PERCENT).UnlimitedRank().Exclusive(GROUP_WATER));

            PlantTraitRegistry.Add(new PlantTrait("thirsty", "费水", -1,
                    "喝水多。")
                .Stat(STAT_WATER_USE, -DROUGHT_RESISTANT_PERCENT).UnlimitedRank().Exclusive(GROUP_WATER));

            // ── 抗污染 ──
            PlantTraitRegistry.Add(new PlantTrait("hardy", "强韧", 3,
                    "不那么怕水里的脏东西。")
                .Stat(STAT_CONTAMINANT_SENSITIVITY, HARDY_PERCENT).UnlimitedRank().Exclusive(GROUP_RESILIENCE));

            PlantTraitRegistry.Add(new PlantTrait("frail", "娇弱", -2,
                    "更怕水里的脏东西。")
                .Stat(STAT_CONTAMINANT_SENSITIVITY, -HARDY_PERCENT).UnlimitedRank().Exclusive(GROUP_RESILIENCE));

            // ── 种子 ──
            // requiresSeedReturn：不回种的作物（咖啡）带这两条没有意义，判定时要挡掉。
            PlantTraitRegistry.Add(new PlantTrait("fertile", "多籽", 2,
                    "收获时还给更多种子。")
                .Stat(STAT_SEED_YIELD, FERTILE_PERCENT).UnlimitedRank().Exclusive(GROUP_SEEDS)
                .RequiresSeedReturn());

            PlantTraitRegistry.Add(new PlantTrait("infertile", "少籽", -1,
                    "收获时给回的种子更少。")
                .Stat(STAT_SEED_YIELD, -FERTILE_PERCENT).UnlimitedRank().Exclusive(GROUP_SEEDS)
                .RequiresSeedReturn());

            // ── 基因组 ──
            // 这两条不动任何数值，只改"编辑难度"：complexity 越高，DNA 操作台的
            // 操作进度越长、成功率越低（原版 GetOperationProgress / GetSuccessChance）。
            // 阶段一没有操作台，所以它俩现在只是躺在种子上，等操作台来接。
            PlantTraitRegistry.Add(new PlantTrait("simple_genome", "简基因组", 0,
                    "基因组简单：改造更容易。")
                .UnlimitedRank().Exclusive(GROUP_GENOME).Locked());

            PlantTraitRegistry.Add(new PlantTrait("complex_genome", "繁基因组", 0,
                    "基因组纠缠：改造更困难。")
                .UnlimitedRank().Exclusive(GROUP_GENOME).Locked());

            // ── 多年生 ──
            // 注意它的三个负数：能反复结果，代价是收得少、长得慢、几乎不留种。
            // 原版就是拿这三个数换"不用重新播"。
            PlantTraitRegistry.Add(new PlantTrait("perennial", "多年生", 5,
                    "收完不死，继续结果；代价是产量、速度和留种都打折。")
                .Stat(STAT_HARVEST_QUANTITY, PERENNIAL_HARVEST_PERCENT)
                .Stat(STAT_GROWTH_SPEED, PERENNIAL_GROWTH_PERCENT)
                .Stat(STAT_SEED_YIELD, PERENNIAL_SEED_PERCENT)
                .IncompatibleWith("infertile"));
        }
    }
}
