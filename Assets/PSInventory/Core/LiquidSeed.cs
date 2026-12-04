using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 36 种液体/溶质的数据。逐条抄自原游戏 <c>ps_decomp/Liquid.cs</c> 的 <c>InitLiquid()</c>。
    ///
    /// 为什么是代码而不是 .asset：和 <see cref="ItemCatalogSeed"/> 同理 —— 现在还生成不了资产文件，
    /// 而"数据可序列化 + 可注入"已经由 <see cref="LiquidDefinition"/> / <see cref="LiquidDirectory"/> 保证了。
    /// 菜单 Tools/PSInventory/液体/生成液体目录资产 会把这张表写进 Resources/LiquidCatalog.asset，
    /// 之后就在 Inspector 里改，不再回头动这个文件。
    ///
    /// **改动时的规矩**：只加条目，不调顺序。顺序本身不该有意义（查找全按 id 走），
    /// 但改动顺序会让"和原版对不上"从 git diff 里看不出来。
    ///
    /// 下面出现的魔法数字只有三个来源，逐个解释一遍，后面就不重复注了：
    ///   particleSize 5      = 溶解态（分子级，滤芯基本拦不住）
    ///   particleSize 200    = 大块悬浮物（一滤就掉）
    ///   maxPurity 12 / 净化去除 4000 = 原版给"普通化学物质"的默认档，占了 20 多条
    /// </summary>
    public static class LiquidSeed
    {
        public static List<LiquidDefinition> Build()
        {
            var list = new List<LiquidDefinition>();

            // ─────────── 基准 ───────────

            // 水：唯一的基准物。净化机对它无能为力（canBeRemovedByPurifier = false），
            // 因为"提纯"的定义就是把别的东西从水里拿掉，水本身不是杂质。
            list.Add(new LiquidDefinition("water", "水", "67aaa5")
            {
                particleSize = 10,
                boilingPoint = 100.0,
                isEvaporative = true,
                maxPurityFromMachine = 0,
                purifierRemoveAmount = 0,
                canBeRemovedByPurifier = false,
            });

            // ─────────── 污染物（滤芯针对的就是这一族）───────────

            list.Add(new LiquidDefinition("heavy_metal", "重金属", "44464c")
            {
                description = "溶解的金属离子。滤不掉，只能靠净化机。",
                particleSize = 12,
                maxPurityFromMachine = 25,
                purifierRemoveAmount = 2000,
                colorWeight = 4,   // 一点点就把整瓶水染黑
            });

            list.Add(new LiquidDefinition("organic_waste", "有机废料", "955c4b")
            {
                description = "腐坏的有机物。颗粒大，滤芯一遍就干净。",
                particleSize = 40,
                maxPurityFromMachine = 10,
                purifierRemoveAmount = 5000,
                filterMinimumPurity = 0.0016,
                filterDurabilityUsage = 1,
                colorWeight = 7,
            });

            list.Add(new LiquidDefinition("microplastic", "微塑料", "44464c")
            {
                description = "看得见颗粒、滤不干净的东西。",
                particleSize = 25,
                maxPurityFromMachine = 18,
                purifierRemoveAmount = 2500,
                filterMinimumPurity = 0.002,
                filterVolumeRemoved = 1500,
            });

            list.Add(new LiquidDefinition("microbe", "微生物", "3d823f")
            {
                description = "细菌与孢子。煮沸或紫外才管用，普通滤芯拦不住。",
                particleSize = 50,
                maxPurityFromMachine = 9,
                purifierRemoveAmount = 5000,
                colorWeight = 4,
            });

            list.Add(new LiquidDefinition("chemical_contaminant", "化学污染物", "7ab053")
            {
                description = "分子级污染。滤芯完全无解。",
                particleSize = 2,
                maxPurityFromMachine = 16,
                purifierRemoveAmount = 3000,
                colorWeight = 6,
            });

            list.Add(new LiquidDefinition("physical_contaminant", "物理杂质", "44464c")
            {
                description = "沙、纤维、碎屑。最容易被滤掉。",
                particleSize = 100,
                maxPurityFromMachine = 7,
                purifierRemoveAmount = 5000,
                filterMinimumPurity = 0.0016,
                filterVolumeRemoved = 1500,
            });

            list.Add(new LiquidDefinition("mineral", "矿物质", "44464c")
            {
                description = "钙镁一类。不算脏，但也不算纯。",
                particleSize = 30,
                maxPurityFromMachine = 7,
                purifierRemoveAmount = 5000,
                filterMinimumPurity = 0.0016,
                filterDurabilityUsage = 1,
                filterVolumeRemoved = 2000,
            });

            list.Add(new LiquidDefinition("debris", "不溶杂质", "44464c")
            {
                description = "沉在底下的那层。净化机能扔，滤芯不行。",
                particleSize = 200,
                maxPurityFromMachine = 0,
                purifierRemoveAmount = 6000,
            });

            // ─────────── 生物来源 ───────────

            // 名字带「糊」：这是<b>研磨过的</b>东西，不是那朵菇本身。
            // 早先这里叫「梦帽菇」，和物品名一模一样 —— 玩家把菇丢进研磨机，
            // 瓶子里还是写着"梦帽菇"，看不出它已经变成糊了，还以为是没反应。
            list.Add(new LiquidDefinition("dream_cap_mush", "梦帽菇糊", "955c4b")
            {
                description = "整朵菌打碎成的浆。要提取过才有用。",
                particleSize = 200,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                euphoria = 0.04,
            });

            list.Add(new LiquidDefinition("dream_cap_extract", "梦帽提取液", "bb8a65")
            {
                description = "梦帽的有效成分。澄澈，微甜。",
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                euphoria = 1.0,
            });

            list.Add(new LiquidDefinition("nightmare_cap_mush", "梦魇帽菇", "74313b")
            {
                description = "梦帽的近亲。颜色更深，后劲更足。",
                particleSize = 200,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                lethality = 0.6,
                euphoria = 0.1,
            });

            list.Add(new LiquidDefinition("nightmare_extract", "梦魇提取液", "9c3738")
            {
                description = "提取不当会毒死人。",
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                lethality = 4.0,
                euphoria = 0.25,
                colorWeight = 4,
            });

            list.Add(new LiquidDefinition("plant_matter", "植物纤维", "4d5438")
            {
                particleSize = 200,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            // 「咖啡豆霉」是笔误（mush = 糊，不是霉）。手册和步骤文案里一直写的是"咖啡豆糊"，
            // 只有液体名写错，于是同一件事在两个地方叫两个名。
            list.Add(new LiquidDefinition("coffee_mush", "咖啡豆糊", "4a2f38")
            {
                particleSize = 200,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            // ─────────── 营养成分 ───────────

            list.Add(new LiquidDefinition("protein", "蛋白质", "67aaa5")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("fat", "脂肪", "67aaa5")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("starch", "淀粉", "67aaa5")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("sugar", "糖", "67aaa5")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("caffeine", "咖啡因", "7d4f4a")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("alcohol", "乙醇", "ffffff")
            {
                description = "沸点比水低 —— 加热能把它先蒸出来。",
                particleSize = 10,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                boilingPoint = 78.37,
                isEvaporative = true,
            });

            list.Add(new LiquidDefinition("wine_extract", "酒提取液", "955699")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                colorWeight = 150,   // 一滴就能把整瓶染成紫红
            });

            // ─────────── 药物 ───────────

            list.Add(new LiquidDefinition("contraceptive", "避孕激素", "67aaa5")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("nomore", "停经剂", "d98cb3")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("livestock_steroid", "畜用类固醇", "ffcc00")
            {
                description = "长肉快，抵抗力差。",
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                metabolismRatePerDay = 5,
            });

            list.Add(new LiquidDefinition("livestock_immunity", "畜用免疫剂", "00ccff")
            {
                description = "抵抗力强，吃得也多。",
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                metabolismRatePerDay = 5,
            });

            // ─────────── 工业化学品 ───────────

            list.Add(new LiquidDefinition("acid", "酸液", "7ab053")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                lethality = 0.1,
            });

            list.Add(new LiquidDefinition("base", "碱液", "67aaa5")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                lethality = 0.1,
            });

            list.Add(new LiquidDefinition("reducing_agent", "还原剂", "67aaa5")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("stabilizing_agent", "稳定剂", "8abfbb")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("methylol", "甲基醇", "355271")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("lipobond_agent", "脂结剂", "cc7755")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                boilingPoint = 55.0,
                isEvaporative = true,
            });

            list.Add(new LiquidDefinition("chlorine", "氯", "84a251")
            {
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("synaprest", "息突静", "79746e")
            {
                description = "压制神经活动的药剂。",
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
            });

            list.Add(new LiquidDefinition("zyanide", "氰化物", "275654")
            {
                description = "一口的量就够。",
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                lethality = 1.66,
            });

            list.Add(new LiquidDefinition("fanta", "芬太原液", "a272ac")
            {
                description = "颜色不对劲。喝下去更不对劲。",
                particleSize = 5,
                maxPurityFromMachine = 12,
                purifierRemoveAmount = 4000,
                lethality = 2.0,
                euphoria = 10.0,
            });

            return list;
        }
    }
}
