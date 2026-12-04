using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 三条化学流程的种子数据。<b>逐条对照《化学入门指南》</b>（游戏里那本化学手册）写的，
    /// 不是凭空设计的玩法。
    ///
    /// ── 手册里有什么，这里就有什么 ──
    /// 手册讲了三条完整配方：梦尘、咖啡因片、芬太片。每条都写明了"接研磨机 → 加热器 → 蒸发器
    /// → 化学品提取机"四步，以及温度、溶剂倍数这些条件。这里的步骤顺序、温度数字、倍数
    /// 全部照抄手册；手册没写、但从原版代码里能查到的（反应速率、消耗比例）写在 note 里，
    /// 用来解释"为什么要这个温度"。
    ///
    /// ── 手册提了、但我们没做成步骤的两件事 ──
    ///   · **过滤（韧棉织物）**：手册劝玩家"（可选）过滤掉大颗粒"。物品那头已经齐了 ——
    ///     <c>kotton_fabric</c> 有定义、挂了 <see cref="FilterTrait"/>（孔 150 / 耐久 1000），
    ///     液体那头的 filterMinimumPurity / filterDurabilityUsage / filterVolumeRemoved 也都是填好的。
    ///     缺的是<b>动作</b>：没有耐久系统、没有 HandleFilter 的移植、也没有第五种
    ///     <see cref="ChemStepKind"/>。所以这里仍然不建空步骤 —— 空步骤会让
    ///     <see cref="ChemProcedure.UnavailableStepCount"/> 永远不为 0，那个计数就失去意义了。
    ///     这句话继续留在蒸发那一步的 note 里，玩家照样看得到。
    ///   · **纯度核验（成分光谱仪）**：手册每篇最后都写"（可选）用成分光谱仪检查纯度"。
    ///     我们有水分检测器（analyzer）能读成分，但 7 级纯度分级还没做，所以不写进流程。
    ///
    /// ── 为什么不是一条流程一个 .asset ──
    /// 见 <see cref="ChemProcedureCatalog"/>：一张表 + 代码种子 + 菜单生成，
    /// 和物品表、液体表走同一条路。
    /// </summary>
    public static class ChemProcedureSeed
    {
        public static List<ChemProcedure> Build()
        {
            var list = new List<ChemProcedure>();
            list.Add(DreamDust());
            list.Add(CaffeinePill());
            list.Add(FantaPill());
            return list;
        }

        /// <summary>
        /// 梦尘 —— 手册第一篇，也是唯一一条现在就能从头跑到尾的流程。
        ///
        /// 四步对应的原版反应（ps_decomp/ChemicalHelper.cs）：
        ///   ① 研磨  —— MachineBlender：把梦帽菇的 6 条成分灌进容器（损耗 35%，0 级）
        ///   ② 萃取  —— HandleDreamCapMushReaction：≥40°C，每 tick 处理 max(2000, 10%) 的糊；
        ///              酒精/糊 ≥ 5 时 50% 出萃取液，不足按比例递减
        ///   ③ 蒸发  —— MachineEvaporator：每周期抽 300000µl 可挥发液体（水、酒精）
        ///   ④ 成型  —— ChemFinisherRecipe["dream_dust"]：2000µl、要干透、活性成分 dream_cap_extract
        ///
        /// 温度区间 40~60 是两端都有代价的那一段：
        ///   低于 40 不反应；50 起糊会开始降解；60 起已经萃出来的萃取液也开始降解
        ///   （HandleDreamCapExtractDegradation 只销毁、不产任何东西）。
        /// 手册说"切勿过热，否则梦帽菇会被破坏"，指的就是这两条降解链。
        /// </summary>
        private static ChemProcedure DreamDust()
        {
            var p = new ChemProcedure
            {
                id = "dream_dust",
                displayName = "梦尘",
                sourceNote = "《化学入门指南》· 梦尘",
                requiredVolumeUl = 2000,
                requireDry = true,
                activeLiquidId = "dream_cap_extract",
                productItemId = "dream_dust",
            };

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Grind,
                machineItemId = "blender",
                note = "把液体容器接到研磨机上，加几株梦帽菇，搅成梦帽菇糊。",
                outputLiquidId = "dream_cap_mush",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.React,
                machineItemId = "heating_plate",
                tempMinC = 40f,
                tempMaxC = 60f,
                solventLiquidId = "alcohol",
                solventFactorMin = 3f,
                solventFactorMax = 6f,
                inputLiquidId = "dream_cap_mush",
                outputLiquidId = "dream_cap_extract",
                note = "把容器放进加热器，加相当于糊体积 3~6 倍的酒精，加热到 40~60°C。超过 60°C 萃出来的东西会开始降解。",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Evaporate,
                machineItemId = "evaporator",
                note = "（可选）先用韧棉织物过滤掉大颗粒，再把容器放进蒸发器，等水和酒精抽干。蒸发器要装能量电池。",
                inputLiquidId = "dream_cap_extract",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Finish,
                machineItemId = "chem_finisher",
                note = "干透之后放进化学品提取机，选「梦尘」配方，按输出。",
                inputLiquidId = "dream_cap_extract",
            });

            return p;
        }

        /// <summary>
        /// 咖啡因片 —— 手册第二篇。关键差别是<b>温度高得多</b>：咖啡因耐热，手册明说"至少 80°C"。
        ///
        /// 原版给了两条平行的萃取路线，产物都是 caffeine，产率差 6 倍：
        ///   HandleCoffeeBeanExtractionSolvent：≥50°C，消耗酒精，每 tick 处理 15% 的糊，最高 75% 转成咖啡因；
        ///   HandleCoffeeBeanExtractionWater  ：≥80°C，消耗水，每 tick 只处理 5%，最高 12.5%。
        /// 手册写的是"（可选但推荐）加酒精 + 至少 80°C"—— 因为两条路线不互斥，
        /// 80°C 以上加了酒精等于两条一起吃。所以这里溶剂路线是必需的，水路线标成可选：
        /// 没酒精也能做，只是慢、且废料多。
        ///
        /// 另一个容易算错的地方：咖啡豆本身含 4.4ml 咖啡因（见 ItemCatalogSeed 的注释），
        /// 所以"研磨完就已经有咖啡因了"。成型只看活性成分在不在，不看它从哪来 ——
        /// 但玩家若只磨不萃，5000µl 的体积多半凑不够，这也是手册要写完整四步的原因。
        /// </summary>
        private static ChemProcedure CaffeinePill()
        {
            var p = new ChemProcedure
            {
                id = "caffeine_pill",
                displayName = "咖啡因药片",
                sourceNote = "《化学入门指南》· 咖啡因片配方",
                requiredVolumeUl = 5000,
                requireDry = true,
                activeLiquidId = "caffeine",
                productItemId = "caffeine_pill",
            };

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Grind,
                machineItemId = "blender",
                note = "把液体容器接到研磨机上，加一些咖啡豆，搅成咖啡豆糊。",
                outputLiquidId = "coffee_mush",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.React,
                machineItemId = "heating_plate",
                tempMinC = 50f,
                solventLiquidId = "alcohol",
                solventFactorMin = 3f,
                solventFactorMax = 6f,
                inputLiquidId = "coffee_mush",
                outputLiquidId = "caffeine",
                note = "加相当于糊体积 3~6 倍的酒精，加热。这条路线 50°C 起就有效，手册写 80°C 是因为同时还会有水路线在跑。",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.React,
                machineItemId = "heating_plate",
                required = false,
                tempMinC = 80f,
                solventLiquidId = "water",
                inputLiquidId = "coffee_mush",
                outputLiquidId = "caffeine",
                note = "没有酒精时的替代路线：用水在 80°C 以上萃取。产率只有溶剂路线的六分之一。",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Evaporate,
                machineItemId = "evaporator",
                note = "（可选）先过滤，再放进蒸发器抽干水和酒精。",
                inputLiquidId = "caffeine",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Finish,
                machineItemId = "chem_finisher",
                note = "干透之后放进化学品提取机，选「咖啡因药片」配方，按输出。手册提醒：咖啡因耐热，但别把溶剂一起蒸进去。",
                inputLiquidId = "caffeine",
            });

            return p;
        }

        /// <summary>
        /// 芬太片 —— 手册第三篇，也是唯一一条"手册自己都说配方保密、只整理公开资料"的流程。
        /// 它比前两条多一步，因为前体里掺了稳定剂，不弄掉就不反应。
        ///
        /// 五步 → 原版三条反应：
        ///   ① 去稳定剂 —— HandleStabilizingAgentSedimentation：有酸或碱时，
        ///      每 tick 把 min(酸+碱, 稳定剂) 的 20%（至少 1000µl）沉成 debris，
        ///      同时扣掉 5% 的酸/碱。手册那段"必须设法将稳定剂去除"就是这一步。
        ///   ② 前体转化 —— HandleMethylolHeatReaction：只有 methylol 超出 stabilizing_agent
        ///      的那一部分能反应，而且必须同时有还原剂：
        ///        110~120°C → 每 tick 2.5%
        ///        120~130°C → 每 tick 15%
        ///        产物 fanta = 反应量 × 0.1，还原剂按 × 0.75 消耗
        ///      注意产率只有 10%：10ml 甲基醇理论最多出 1ml 芬太，这直接决定了要投多少前体。
        ///   ③ 降解 —— HandleFantaHeat：≥130°C 每 tick 乘 0.98。手册那句"芬太在 130°C 以上会降解"
        ///      不是提醒，是硬编码的惩罚。
        ///
        /// 所以温度上限 130 是<b>必须</b>填的：加热器在 99°C 档不够，得升级过才能进这个区间，
        /// 而一旦冲过 130 就开始倒扣 —— 这条流程是三条里唯一"温度是双刃"的。
        ///
        /// 成型只要 500µl，看着很少，但你得先萃出 500µl 的芬太，也就是要反应掉 5ml 甲基醇。
        /// </summary>
        private static ChemProcedure FantaPill()
        {
            var p = new ChemProcedure
            {
                id = "fanta_pill",
                displayName = "芬太片",
                sourceNote = "《化学入门指南》· 芬太片资料（公开资料整理）",
                requiredVolumeUl = 500,
                requireDry = true,
                activeLiquidId = "fanta",
                productItemId = "fanta_pill",
            };

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.React,
                machineItemId = "heating_plate",
                inputLiquidId = "stabilizing_agent",
                outputLiquidId = "debris",
                note = "加酸或碱，把前体里的稳定剂一点点沉成不溶杂质（每轮 20%，至少 1ml）。稳定剂不去掉，后面那步不会反应。",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.React,
                machineItemId = "heating_plate",
                tempMinC = 110f,
                tempMaxC = 130f,
                inputLiquidId = "methylol",
                outputLiquidId = "fanta",
                note = "加还原剂，加热到 110~130°C。110~120 慢（每轮 2.5%），120~130 快（15%）。超过 130°C 产物开始降解。",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Evaporate,
                machineItemId = "evaporator",
                note = "（可选）过滤溶液，再放进蒸发器抽干。手册原文：之后过滤溶液，再按常规方式成型封装。",
                inputLiquidId = "fanta",
            });

            p.steps.Add(new ChemStep
            {
                kind = ChemStepKind.Finish,
                machineItemId = "chem_finisher",
                note = "干透之后放进化学品提取机，选「芬太片」配方，按输出。",
                inputLiquidId = "fanta",
            });

            return p;
        }
    }
}
