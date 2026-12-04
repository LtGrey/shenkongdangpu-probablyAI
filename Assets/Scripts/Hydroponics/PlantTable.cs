using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 7 种作物的静态表。对应参考游戏的 <c>PlantList.Register</c>。
    ///
    /// 数值逐字照抄 PLAN_HYDRO.md 附录 A，不要在这里"顺手调平衡"——
    /// 要改先改方案再同步，否则演示里的验收数字会当场对不上。
    /// 提供两个入口：Get(id) 单查（找不到返回 null），All 全表（只读）。
    ///
    /// 移植说明：只收进 <c>PSInventory.Core</c> 命名空间，表数据一字未动。
    /// </summary>
    public static class PlantTable
    {
        private static readonly List<PlantDef> all = new List<PlantDef>();
        private static readonly Dictionary<string, PlantDef> byId =
            new Dictionary<string, PlantDef>(StringComparer.Ordinal);

        static PlantTable()
        {
            // 顺序 = 附录 A 的书写顺序。
            // 注：nutrifruit / dream_cap / coffee / bloomberry 没写 .Water()，沿用默认 100。
            //
            // 天生特性（.Innate）原版写在 PlantList.Register 里，逐条搬过来，只留我们
            // 这套系统里有效的那些（被跳过的写在 PlantTraitList 的类注释里）。
            // 它们会让实际产量/进度偏离附录 A 的裸值 —— 这是原版行为，不是抄错。
            Add(new PlantDef("nutrifruit_seed",  "营养果", "nutrifruit", 23, 5)
                .Nutriment(150, 100, 50)
                .Contaminant(1.0)
                .ReturnsSeeds()
                .Innate("complex_genome", 2)
                .Innate("fast_grower", 2)
                .Innate("bountiful", 2)
                .Innate("hardy", 1));
                // 原版这里还有 .Innate("infertile", 10)：营养果的种子一开始是被扣着的，
                // 靠剧情 flag（IsNutrifruitFreed）才放出来，未放出来时一颗种子都不回。
                // 我们的存档没有这个 flag，按"已解锁"处理 —— 否则演示关收一次就绝种。

            Add(new PlantDef("kotton_seed",      "科顿棉", "kotton_fiber", 32, 9)
                .Nutriment(350, 150, 75)
                .Contaminant(1.26)
                .Water(176)
                .ReturnsSeeds()
                .Innate("bountiful", 3)
                .Innate("thirsty", 2)
                .Innate("frail", 2)
                .Innate("slow_grower", 1));

            Add(new PlantDef("dream_cap_seed",   "梦帽菇", "dream_cap", 28, 8)
                .Nutriment(250, 75, 30)
                .Contaminant(1.01)
                .ReturnsSeeds()
                .Innate("fertile", 1));

            // 咖啡在原版靠 production_caffeine / production_coffee_mush / potent 三条立命，
            // 那三条都依赖化学灌注，本轮没有 —— 所以它天生不带特性，纯靠基础数值。
            Add(new PlantDef("coffee_bean",      "咖啡", "coffee_bean", 21, 8)
                .Nutriment(250, 75, 30)
                .Contaminant(1.01));

            Add(new PlantDef("fillerweed_seed",  "填充草", "fillerweed", 11, 4)
                .Nutriment(100, 100, 75)
                .Contaminant(0.0)
                .Water(287)
                .ReturnsSeeds()
                .Innate("simple_genome", 2)
                .Innate("hardy", 3)
                .Innate("bountiful", 2)
                .Innate("fast_grower", 2)
                .Innate("thirsty", 3));

            Add(new PlantDef("hydroreed_seed",   "水苇", "hydroreed", 18, 0)
                .Nutriment(100, 100, 25)
                .Contaminant(0.0)
                .Water(20)
                .ReturnsSeeds()
                .DurableProduce()
                .Innate("hardy", 1));
                // 原版另有 purifying 4（净化水）与 dense 1（产物更耐久），
                // 分别等水质系统和"收获物按特性调耐久"落地。

            Add(new PlantDef("bloomberry_seed",  "蓝莓花", "bloomberry", 18, 8)
                .Nutriment(200, 75, 50)
                .Contaminant(1.25)
                .Refruit(10)
                .Innate("perennial", 1));
        }

        private static void Add(PlantDef def)
        {
            all.Add(def);
            byId.Add(def.id, def);
        }

        /// <summary>全表（只读，顺序 = 附录 A）。</summary>
        public static IReadOnlyList<PlantDef> All
        {
            get { return all; }
        }

        /// <summary>
        /// 按 id 查表，找不到返回 null。
        /// 与水培槽里可能出现的旧存档/拼错 id 共存时不至于整帧崩溃，调用方显式判空即可。
        /// </summary>
        public static PlantDef Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            PlantDef def;
            return byId.TryGetValue(id, out def) ? def : null;
        }
    }
}
