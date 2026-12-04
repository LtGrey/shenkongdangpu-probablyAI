using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 加热相关的化学反应（8 条）。原版对应 <c>ChemicalHelper.HandleTemperatureReaction</c>
    /// 里那一长串加法链中的八段：梦帽菇萃取 + 咖啡因萃取两条线 + 去稳定剂 + 三种降解 + 前体转化。
    ///
    /// ── 为什么是新文件，不是恢复备份里的旧 ReactionEngine ──
    /// 旧那套（已删，备份在 _backup_化学旧体系_20261130）吃 <c>ChemicalContent</c> 字典，
    /// 是独立于游戏主体的孤岛。这里直接吃新通道：<see cref="GameItem"/> +
    /// <see cref="LiquidContainerState.contents"/>（List&lt;LiquidAmount&gt;），
    /// 所有写入走 <see cref="LiquidSystem.RemoveOf"/> / <see cref="LiquidSystem.Add"/>，
    /// 于是容量夹取、液面通知自动就有了。
    ///
    /// ── 公式来源 ──
    /// 八条反应逐字照抄 <c>ChemicalHelper</c> 里验证过的版本，反应常数一个没改。
    /// 只把 `c.Get(id)` → `LiquidSystem.AmountUlOf(item, id)`，
    /// `c.Add(id, ±n)` → `LiquidSystem.Add/RemoveOf`。
    ///
    /// ── 两处<b>故意</b>的不同 ──
    /// ① 产物按实际扣掉的量算。原版先算要扣多少、再按那个数去产生产物，
    ///    扣不动（比如容器满了）时产物照给 —— 账就对不上了。这里拿
    ///    <see cref="LiquidSystem.RemoveOf"/> 的返回值去算。
    /// ② 降温的时间尺度 125 → 450（<see cref="CoolSecondsPerTick"/>）。原版那个数
    ///    凉得太慢，玩家可以在火边来回踱步再起锅，"趁热"没有任何压力。
    ///
    /// ── 顺序硬要求 ──
    /// 萃取必须排在两种降解之前：高温下糊会先被降解，萃取永远抢不到物料。
    /// 去稳定剂必须排在前体转化之前：稳定剂不去掉，甲基醇被锁住不反应。
    /// 原版 HandleTemperatureReaction 里也是这个顺序。
    /// </summary>
    public static class ChemicalReactions
    {
        /// <summary>
        /// 降解速率的分段函数。三段：
        ///   起步段 [start, 70)：从 0 线性爬到 0.1，斜率 0.1/10（梦魇萃取液例外，斜率 0.1/2 —— 见 rampDiv）；
        ///   中段 [70, 100)：从 0.1 线性爬到 0.9；
        ///   猛烧段 [100, ∞)：0.9 起步，20°C 内爬满 1.0。
        ///
        /// rampDiv 是起步段的分母。只有梦魇萃取液用 2 —— 它 50°C 就开始降解，
        /// 到 70°C 速率已经 1.0（一 tick 全灭），是全表最脆的液体。
        /// </summary>
        private static double DegradationRate(double temp, double startTemp, double rampDiv = 10.0)
        {
            if (temp < startTemp) return 0.0;
            if (temp <= 70.0) return 0.1 * (temp - startTemp) / rampDiv;
            if (temp <= 100.0) return 0.1 + 0.8 * (temp - 70.0) / 30.0;
            return 0.9 + 0.1 * Math.Min((temp - 100.0) / 20.0, 1.0);
        }

        // ─────────── 降温 ───────────
        //
        // 原版 ChemicalHelper.GetCooledTemp / HandleAmbientTempDrop。
        // 这两段和反应挂在**同一个** onOneSecondItemFunc 里，而且降温排在反应之前 ——
        // 顺序要保留：离开加热器的那一瓶，这一秒先凉一点，再拿凉过的温度去判阈值。
        //
        // 没有它，一瓶烧到 125°C 的芬太端走以后永远停在 125°C：反应继续在背包里跑，
        // 烧过头那条（≥130 才降解）永远碰不到，温度也就彻底不构成代价。

        /// <summary>
        /// 每秒朝环境温度凉一截。返回跳完以后的温度（没有液体就原样返回）。
        ///
        /// 原版 <c>HandleAmbientTempDrop</c> 干三件事，这里一一对应：
        ///   ① 空容器 → 不管（没有可凉的对象）
        ///   ② 打了加热标记 → 把标记读掉、这一跳不凉，直接返回（让路给加热器）
        ///   ③ 否则按 <see cref="CoolStep"/> 算新温度
        ///
        /// ②那种"读掉一个每跳重打的标记"写法看着绕，但正是它让"火在烧就不凉、
        /// 火一停下一跳立刻开始凉"成立，而且不需要任何计时器。
        /// </summary>
        public static void CoolTowardAmbient(GameItem container)
        {
            if (container == null || !LiquidSystem.IsContainer(container)) return;

            int volumeUl = LiquidSystem.TotalUl(container);
            if (volumeUl <= 0) return;

            if (LiquidSystem.IsHeating(container))
            {
                LiquidSystem.SetHeating(container, false);
                return;
            }

            float current = LiquidSystem.TemperatureOf(container);
            float next = CoolStep(current, volumeUl, AmbientTempC, CoolSecondsPerTick);
            if (next < current) LiquidSystem.SetTempC(container, next);
        }

        /// <summary>
        /// 环境温度。原版写死 <c>26.0</c>；这里用自己的常温常量 —— 容器出厂就是
        /// <see cref="LiquidContainerState.RoomTempC"/>，目标是 26 的话，一瓶从没上过火的
        /// 水会每秒自己往上爬 6 度，看着像机器漏温。
        /// </summary>
        public const float AmbientTempC = LiquidContainerState.RoomTempC;

        /// <summary>
        /// 冷却的时间尺度。原版传 125，我们调到 <b>450</b> —— 这是这一整套里唯一一处
        /// **故意偏离原版数值**的地方，理由只有一个：原版凉得太慢，慢到没脾气。
        ///
        /// 它**不是**"每 450 秒凉一次"，而是把 1 秒的散热按 450 秒的尺度摊开：
        /// 一秒只走掉温差的 k×450，不是全部。调大 = 降温快。
        ///
        /// 原版 125 的手感：125ml 瓶从 125°C 凉到 60°C 要 56 秒，2L 锅在 110~130
        /// 这个温区里能待 35 秒 —— 玩家烧完可以慢慢转一圈再回来，温度还在。
        /// 这样"趁热"就不是压力，只是流程。450 把它压到 15.6 秒 / 9.8 秒：
        /// 起锅之后必须马上处理，慢一步那锅料就掉出温区了。
        ///
        /// 再快（600 以上）会开始难受：小瓶一秒掉 8 度以上，玩家手跟不上，
        /// 而且"关火→再开火"这个纠错动作会显得很狼狈。
        /// </summary>
        public const float CoolSecondsPerTick = 450f;

        /// <summary>
        /// 一跳凉多少。逐字照抄原版 <c>ChemicalHelper.GetCooledTemp</c>：
        ///
        ///   k = 系数 / (√体积 + 1 + 10)
        ///   新温度 = 环境 + (旧温度 - 环境) × e^(-k × 秒数)
        ///
        /// 形状是**标准的牛顿冷却**：温差越大凉得越快，越接近常温越慢，永远到不了常温
        /// （所以下面判 next &lt; current 就够，不需要"到常温就停"）。
        ///
        /// 体积开根号：一桶 2L 的凉得比一支 125ml 的慢，但不是慢 16 倍而是慢 4 倍。
        /// 配上 <see cref="CoolSecondsPerTick"/> = 450，实际手感（从 125°C 撒火起算）：
        ///
        ///   容器      一秒掉      125 → 60°C      125 → 110°C
        ///   125ml     6.5°C       15.6 秒        2.5 秒
        ///   500ml     3.3°C       30.8 秒        4.9 秒
        ///   2000ml    1.9°C       61.1 秒        **9.8 秒**
        ///
        /// 最下面那格才是关键：芬太的转化温区是 110~130，2L 锅一出火就只有
        /// **九秒多**留在里面。这就是"紧张"的全部来源，不是靠 UI 催。
        /// </summary>
        public static float CoolStep(float currentTemp, int volumeUl, float ambientTemp, float timeSeconds, double coolingFactor = 0.05)
        {
            if (volumeUl <= 0) return currentTemp;

            double k = coolingFactor / (Math.Sqrt(volumeUl) + 1.0 + 10.0);
            return (float)(ambientTemp + (currentTemp - ambientTemp) * Math.Exp(-k * timeSeconds));
        }

        /// <summary>
        /// 跑一遍所有加热反应（顺序固定）。返回本 tick 真正发生反应的条数。
        /// 调用方（<see cref="ChemicalRunner"/>）靠它判断要不要刷面板。
        ///
        /// 顺序照抄原版 HandleTemperatureReaction 的调用链（ChemicalHelper 244 行那串），
        /// 一条不缺：水质四条 → 两条菇萃取 → 咖啡两线 → Nomore → 四条降解 →
        /// 矿化/杀菌 → 两种沉降 → 蛋白沉淀 → 脂结合 → 中和 → 芬太两步 → 氯 → 沸腾。
        /// 改动顺序等于改配方 —— 降解会吃掉还没萃取的料，中和会吃掉还没干活的酸碱。
        /// </summary>
        public static int Tick(GameItem container)
        {
            if (container == null || !LiquidSystem.IsContainer(container)) return 0;
            if (LiquidSystem.IsEmpty(container)) return 0;

            int reacted = 0;

            // ── 水质四条（微生物 ×2 + 有机废料）──
            if (MicrobeHeat(container)) reacted++;
            if (MicrobeAlcohol(container)) reacted++;
            if (OrganicWasteHeat(container)) reacted++;

            // ── 两条菇萃取（同一形状，物料不同）──
            if (MushroomExtraction(container, "dream_cap_mush", "dream_cap_extract")) reacted++;
            if (MushroomExtraction(container, "nightmare_cap_mush", "nightmare_extract")) reacted++;

            // ── 咖啡两线（酒精 / 水）──
            if (CoffeeBeanExtraction(container, "alcohol", 50.0, 0.15, 0.75)) reacted++;
            if (CoffeeBeanExtraction(container, "water", 80.0, 0.05, 0.125)) reacted++;

            // ── Nomore 合成（在降解前：萃出来的料先给合成用，剩下的才轮到降解烧）──
            if (NomoreReaction(container)) reacted++;

            // ── 四条降解 ──
            if (ExtractDegradation(container, "dream_cap_extract", 60.0, 10.0)) reacted++;
            if (MushroomDegradation(container, "dream_cap_mush")) reacted++;
            if (ExtractDegradation(container, "nightmare_extract", 50.0, 2.0)) reacted++;
            if (MushroomDegradation(container, "nightmare_cap_mush")) reacted++;

            // ── 矿化 / 杀菌（酸碱的两件杂活）──
            if (OrganicWasteMineralization(container)) reacted++;
            if (AcidBaseMicrobeKill(container)) reacted++;

            // ── 两种沉降 + 蛋白沉淀（都在中和之前：先让酸碱各干一轮活，再互相吃）──
            if (StabilizingAgentSedimentation(container)) reacted++;
            if (ProteinPrecipitation(container)) reacted++;
            if (LipobondAgentSedimentation(container)) reacted++;
            if (AcidBaseNeutralization(container)) reacted++;

            // ── 芬太两步（转化在降解之后：130 以下产、以上烧，两条一起看才完整）──
            if (FantaDegradation(container)) reacted++;
            if (MethylolToFanta(container)) reacted++;

            // ── 氯处理 + 沸腾自蒸发（收尾）──
            if (ChlorineDisinfect(container)) reacted++;
            if (BoilingReaction(container)) reacted++;
            return reacted;
        }

        /// <summary>
        /// R3 菇糊萃取（梦帽/梦魇共用，原版两个函数逐字重复只差物料 id）。
        /// 温度 ≥ 40°C 且有糊 + 酒精。每 tick 处理 max(2000, 10%×剩余) 的糊；
        /// 酒精/糊比例 ≥5 时 50% 出萃取液，其余变植物质。
        /// 原版：ChemicalHelper.HandleDreamCapMushReaction / HandleNightmareCapMushReaction。
        /// </summary>
        private static bool MushroomExtraction(GameItem container, string mushId, string extractId)
        {
            if (LiquidSystem.TemperatureOf(container) < 40.0) return false;

            int mush = LiquidSystem.AmountUlOf(container, mushId);
            int alcohol = LiquidSystem.AmountUlOf(container, "alcohol");
            if (mush <= 0 || alcohol <= 0) return false;   // 先判 0 再除，避免除零

            int mushToProcess = Math.Min(Math.Max(2000, (int)Math.Round(mush * 0.1, MidpointRounding.AwayFromZero)), mush);
            double ratio = (double)alcohol / mush;
            double extractRate = ratio >= 5.0 ? 0.5 : Math.Max(0.0, 0.5 * ratio / 5.0);

            int extractAmount = (int)Math.Round(mushToProcess * extractRate, MidpointRounding.AwayFromZero);
            int plantMatter = mushToProcess - extractAmount;

            // 先扣后加：扣的是糊，加的是萃取液和渣，各走各自唯一入口。
            LiquidSystem.RemoveOf(container, mushId, mushToProcess);
            if (extractAmount > 0) LiquidSystem.Add(container, extractId, extractAmount);
            if (plantMatter > 0) LiquidSystem.Add(container, "plant_matter", plantMatter);
            return true;
        }

        /// <summary>
        /// R6/R7 咖啡豆萃取，两条平行线共用一套形状。原版是两个几乎逐字重复的方法
        /// （HandleCoffeeBeanExtractionSolvent / HandleCoffeeBeanExtractionWater），
        /// 只有「哪个溶剂」「多少度起步」「每 tick 处理百分之几」「产率上限」四个数不同 ——
        /// 所以这里收成一个函数，两行调用。
        ///
        ///   溶剂线：≥50°C，酒精 / 处理量 ≥5 时产率封顶 75%
        ///   水  线：≥80°C，水   / 处理量 ≥5 时产率封顶 12.5%
        ///
        /// 注意分母是<b>这一 tick 的处理量</b>，不是罐里全部的糊。原版就是这样，照抄：
        /// 它意味着"溶剂够不够"按当前这一批算，堆一大罐糊不会因为总量大就变慢。
        ///
        /// 两条线不互斥：80°C 以上又有酒精时，两段会连着跑，所以手册那句
        /// "加酒精 + 至少 80°C"是有意义的 —— 酒精线先按 15% 啃一口，水线再补一点。
        /// </summary>
        private static bool CoffeeBeanExtraction(GameItem container, string solventId,
                                                 double minTemp, double processRatio, double maxYield)
        {
            if (LiquidSystem.TemperatureOf(container) < minTemp) return false;

            int mush = LiquidSystem.AmountUlOf(container, "coffee_mush");
            int solvent = LiquidSystem.AmountUlOf(container, solventId);
            if (mush <= 0 || solvent <= 0) return false;

            int toProcess = Math.Min(Math.Max(1, (int)Math.Round(mush * processRatio, MidpointRounding.AwayFromZero)), mush);
            double ratio = (double)solvent / toProcess;
            double yield = ratio >= 5.0 ? maxYield : Math.Max(0.0, maxYield * ratio / 5.0);

            int caffeine = (int)Math.Round(toProcess * yield, MidpointRounding.AwayFromZero);
            int plantMatter = toProcess - caffeine;

            LiquidSystem.RemoveOf(container, "coffee_mush", toProcess);
            if (caffeine > 0) LiquidSystem.Add(container, "caffeine", caffeine);
            if (plantMatter > 0) LiquidSystem.Add(container, "plant_matter", plantMatter);
            return true;
        }

        /// <summary>
        /// R8 去稳定剂。前体里掺的稳定剂是"防降解但阻止反应"的双刃设计：
        /// 它让甲基醇在仓库里不变质，也让它一加热就不反应。
        ///
        /// 判据：罐里有稳定剂，且有酸或碱（哪种都行，原版不分）。
        /// 每 tick 沉掉 min(酸+碱, 稳定剂) 的 20%，但<b>至少 1000µl</b> ——
        /// 那个下限是原版的写法，效果是"几秒就能拔干净"，不用守着等。
        /// 沉掉的部分变成 debris（不溶杂质），同时扣 5% 的酸/碱（至少 100µl）。
        ///
        /// 原版：ChemicalHelper.HandleStabilizingAgentSedimentation。
        ///
        /// 为什么这条必须实现：芬太前体瓶出厂是甲基醇 125ml + 稳定剂 125ml，一比一。
        /// 而 <see cref="MethylolToFanta"/> 的判据是“甲基醇多出来的那部分才能反应”，
        /// 一比一就等于反应量恒为 0 —— 少了这条，第三章是个死关。
        /// </summary>
        private static bool StabilizingAgentSedimentation(GameItem container)
        {
            int stabilizing = LiquidSystem.AmountUlOf(container, "stabilizing_agent");
            if (stabilizing <= 0) return false;

            int acid = LiquidSystem.AmountUlOf(container, "acid");
            int baseUl = LiquidSystem.AmountUlOf(container, "base");
            if (acid <= 0 && baseUl <= 0) return false;

            int shared = Math.Min(acid + baseUl, stabilizing);
            int toSediment = Math.Min(shared, Math.Max(1000, (int)(shared * 0.2)));
            if (toSediment <= 0) return false;

            // 先扣后加：稳定剂走人腾出体积，再把这同等体积的杂质放回去，总液量不变。
            // 若反过来先加，满瓶时 Add 会被容量夹掉一部分，debris 的账就少了。
            int removed = LiquidSystem.RemoveOf(container, "stabilizing_agent", toSediment);
            if (removed <= 0) return false;
            LiquidSystem.Add(container, "debris", removed);

            // 酸/碱是被"消耗"掉的，不是变成杂质 —— 每 tick 各扣自己那 5%（至少 100µl）。
            // 没有酸时 acid=0，Math.Max(100,0)=100 再被 Min 夹成 0，不必单开分支。
            int acidCost = Math.Min(acid, Math.Max(100, (int)(acid * 0.05)));
            if (acidCost > 0) LiquidSystem.RemoveOf(container, "acid", acidCost);

            int baseCost = Math.Min(baseUl, Math.Max(100, (int)(baseUl * 0.05)));
            if (baseCost > 0) LiquidSystem.RemoveOf(container, "base", baseCost);
            return true;
        }

        /// <summary>
        /// R11 蛋白质沉淀。回答的是"酸碱能不能解决蛋白质"：**能，但要过量**。
        ///
        /// 判据是<b>净过量</b>：|酸 − 碱| 才算数。酸 1000 + 碱 1000 的罐子净剩为 0，
        /// 蛋白质一点都不会动（等量的那部分归 <see cref="AcidBaseNeutralization"/> 吃）。
        /// 每 tick 变性 min(净过量, 蛋白) 的 20%，<b>至少 1µl</b>（原版写法，没有 1000µl
        /// 下限 —— 蛋白质是"慢慢变性的"，和稳定剂那种一秒拔干净不是一个节奏）。
        /// 变性的蛋白质变成 debris 沉渣，之后靠过滤或净水器除去。
        ///
        /// 酸碱按<b>过量比例</b>消耗：先酸后碱，各扣 min(自己那份过量, 变性量)。
        /// 原版：ChemicalHelper.HandleProteinPrecipitation，链序在去稳定剂之后、中和之前。
        /// </summary>
        private static bool ProteinPrecipitation(GameItem container)
        {
            int protein = LiquidSystem.AmountUlOf(container, "protein");
            if (protein <= 0) return false;

            int acid = LiquidSystem.AmountUlOf(container, "acid");
            int baseUl = LiquidSystem.AmountUlOf(container, "base");
            int excessAcid = Math.Max(0, acid - baseUl);
            int excessBase = Math.Max(0, baseUl - acid);
            int excess = excessAcid + excessBase;
            if (excess <= 0) return false;   // 酸碱相抵（或都没有）：蛋白质安全

            int pool = Math.Min(excess, protein);
            int toDenature = Math.Min(pool, Math.Max(1, (int)(pool * 0.2)));
            if (toDenature <= 0) return false;

            // 先扣后加（体积中性）：蛋白质变性成沉渣，总液量不变。
            int removed = LiquidSystem.RemoveOf(container, "protein", toDenature);
            if (removed <= 0) return false;
            LiquidSystem.Add(container, "debris", removed);

            // 酸碱按过量比例消耗：先吃酸那份过量，不够再吃碱的 —— 不是各扣 20%。
            int acidCost = Math.Min(excessAcid, toDenature);
            int baseCost = Math.Min(excessBase, toDenature - acidCost);
            if (acidCost > 0) LiquidSystem.RemoveOf(container, "acid", acidCost);
            if (baseCost > 0) LiquidSystem.RemoveOf(container, "base", baseCost);
            return true;
        }

        /// <summary>
        /// R10 酸碱中和。酸和碱<b>同时</b>在罐里就发生，不看温度。
        /// 每 tick 各消耗 min(酸, 碱) 的 10%（至少 1000µl），两边等量同扣，
        /// <b>不产任何东西</b> —— 体积直接变少。这不是偷懒，原版就是这么写的
        /// （ChemicalHelper.HandleAcidBaseNeutralization）：生成的水和盐被从玩法里抹掉了，
        /// 剩下的只有"两份料都少了一截"这个结果。
        ///
        /// 为什么必须实现：芬太配方要"加酸<b>或</b>碱"沉稳定剂，但酸瓶碱瓶都在货架上，
        /// 玩家手一抖两瓶都倒进去是常态。没有这条，多加的那份会一直留着继续跟稳定剂反应，
        /// 玩家看不出任何区别；有了这条，多出来的会互相吃掉 —— 是惩罚（料白倒了）也是自愈
        /// （不会污染后续步骤的判据）。
        /// </summary>
        private static bool AcidBaseNeutralization(GameItem container)
        {
            int acid = LiquidSystem.AmountUlOf(container, "acid");
            if (acid <= 0) return false;

            int baseUl = LiquidSystem.AmountUlOf(container, "base");
            if (baseUl <= 0) return false;

            int shared = Math.Min(acid, baseUl);
            int toNeutralize = Math.Min(shared, Math.Max(1000, (int)(shared * 0.1)));
            if (toNeutralize <= 0) return false;

            // toNeutralize 不超过双方各自的余量，两笔 RemoveOf 都扣得干净，总液量少这么多。
            LiquidSystem.RemoveOf(container, "acid", toNeutralize);
            LiquidSystem.RemoveOf(container, "base", toNeutralize);
            return true;
        }

        /// <summary>
        /// R4 菇糊降解（梦帽/梦魇共用）。温度 ≥ 50°C 且有糊。按分段速率把糊变成植物质。
        /// 两种菇的曲线完全一样 —— 原版也是逐字重复的两份。
        /// 原版：ChemicalHelper.HandleDreamCapMushDegradation / HandleNightmareCapMushDegradation。
        /// </summary>
        private static bool MushroomDegradation(GameItem container, string mushId)
        {
            if (LiquidSystem.TemperatureOf(container) < 50.0) return false;

            int mush = LiquidSystem.AmountUlOf(container, mushId);
            if (mush <= 0) return false;

            int degraded = (int)(mush * DegradationRate(LiquidSystem.TemperatureOf(container), 50.0));
            if (degraded <= 0) return false;

            LiquidSystem.RemoveOf(container, mushId, degraded);
            LiquidSystem.Add(container, "plant_matter", degraded);
            return true;
        }

        /// <summary>
        /// R5 萃取液降解（梦帽/梦魇共用）。按分段速率直接销毁，**不产任何东西**。
        /// 这是它比糊更容易白给的原因 —— 高温翻车就是它把萃出来的东西又吃回去。
        ///
        /// 两菇的差别只在起步温度和起步段斜率：
        ///   梦帽 60°C 起步、斜率 0.1/10（缓）；
        ///   梦魇 50°C 起步、斜率 0.1/2（陡）—— 70°C 时速率已到 1.0，一 tick 全灭。
        /// 原版：ChemicalHelper.HandleDreamCapExtractDegradation / HandleNightmareCapExtractDegradation。
        /// </summary>
        private static bool ExtractDegradation(GameItem container, string extractId, double startTemp, double rampDiv)
        {
            if (LiquidSystem.TemperatureOf(container) < startTemp) return false;

            int extract = LiquidSystem.AmountUlOf(container, extractId);
            if (extract <= 0) return false;

            int destroyed = (int)(extract * DegradationRate(LiquidSystem.TemperatureOf(container), startTemp, rampDiv));
            if (destroyed <= 0) return false;

            LiquidSystem.RemoveOf(container, extractId, destroyed);
            return true;
        }

        /// <summary>
        /// R9 芬太热降解。≥130°C 每 tick 乘 0.98，产物直接销毁。
        /// 原版：ChemicalHelper.HandleFantaHeat。
        ///
        /// 这是整条芬太链唯一的「温度双刃」：110~130 是产，130 以上是烧。
        /// 原版对 ≥130 的处理是「先乘 0.98 再写回」，没写上限也没写提示 ——
        /// 玩家只会看到瓶子里的芬太一点点变少，找不出原因。手册里那句
        /// "芬太在 130°C 以上会降解"就是给这件事留的唯一线索。
        /// </summary>
        private static bool FantaDegradation(GameItem container)
        {
            if (LiquidSystem.TemperatureOf(container) < 130.0) return false;

            int fanta = LiquidSystem.AmountUlOf(container, "fanta");
            if (fanta <= 0) return false;

            int left = (int)(fanta * 0.98);
            int burned = fanta - left;
            if (burned <= 0) return false;   // 量太少时 2% 不足 1µl，不算发生反应

            LiquidSystem.RemoveOf(container, "fanta", burned);
            return true;
        }

        /// <summary>
        /// R10 甲基醇 → 芬太。整条链的收口，也是产率最难看的一步：<b>10%</b>。
        ///
        /// 三个条件缺一不可：
        ///   ① 甲基醇多于稳定剂 —— 超出的那部分才是"自由的"。一比一时反应量为 0，
        ///      这就是必须先做 <see cref="StabilizingAgentSedimentation"/> 的原因；
        ///   ② 有还原剂，且<b>可反应量被还原剂的数量卡住</b>（min(自由甲基醇, 还原剂)）；
        ///   ③ 温度落在 [110, 120) 或 [120, 130)：前者每 tick 2.5%，后者 15%。
        ///      130 以上直接返回 0 —— 交给上一条去烧。
        ///
        /// 每 tick 处理量 = min(可反应量, max(1000, 可反应量 × 速率))。那个 1000µl 的下限
        /// 和萃取那两条是同一个套路：保证"投够料就一定能推动"，不用等比等半天。
        ///
        /// 产物：芬太 = 反应量 × 0.1，还原剂消耗 = 反应量 × 0.75。
        /// 于是 10ml 甲基醇理论最多出 1ml 芬太 —— 成型只要 500µl，看着不多，
        /// 但那意味着要先反应掉 5ml 甲基醇，等于小半瓶前体。
        ///
        /// 原版：ChemicalHelper.HandleMethylolHeatReaction。
        /// </summary>
        private static bool MethylolToFanta(GameItem container)
        {
            int methylol = LiquidSystem.AmountUlOf(container, "methylol");
            if (methylol <= 0) return false;

            int stabilizing = LiquidSystem.AmountUlOf(container, "stabilizing_agent");
            if (methylol <= stabilizing) return false;   // 全被稳定剂锁着

            int reducing = LiquidSystem.AmountUlOf(container, "reducing_agent");
            if (reducing <= 0) return false;

            double temp = LiquidSystem.TemperatureOf(container);
            double rate;
            if (temp >= 110.0 && temp < 120.0) rate = 0.025;
            else if (temp >= 120.0 && temp < 130.0) rate = 0.15;
            else return false;

            int available = Math.Min(methylol - stabilizing, reducing);
            int toReact = Math.Min(available, Math.Max(1000, (int)(available * rate)));
            if (toReact <= 0) return false;

            // 用实际扣掉的量算产物与消耗：扣不动就不产，不赊账。
            int reacted = LiquidSystem.RemoveOf(container, "methylol", toReact);
            if (reacted <= 0) return false;

            int reducingCost = (int)Math.Round(reacted * 0.75, MidpointRounding.AwayFromZero);
            if (reducingCost > 0) LiquidSystem.RemoveOf(container, "reducing_agent", reducingCost);

            int fanta = (int)Math.Round(reacted * 0.1, MidpointRounding.AwayFromZero);
            if (fanta > 0) LiquidSystem.Add(container, "fanta", fanta);
            return true;
        }

        // ─────────── 水质反应 ───────────
        //
        // 下面这批不看配方、只看罐里"恰好同时有什么"。它们回答的是水培闭环里
        // 三个玩家天天会遇到的问题：水怎么烧开消毒、脏水怎么变肥料、酸碱还能干什么杂活。

        /// <summary>
        /// 微生物热死。≥70°C 每 tick 剩 80%（杀 20%），≥100°C 一次清零。
        /// 原版：ChemicalHelper.HandleMicrobeHeat。
        ///
        /// 这是"烧开水"的玩法根据：70~100 之间要煮好几 tick 才杀干净，滚开了反而一秒见效。
        /// 注意它<b>不消耗任何别的东西</b>——温度就是唯一的成本，也是燃料账单。
        /// </summary>
        private static bool MicrobeHeat(GameItem container)
        {
            int microbe = LiquidSystem.AmountUlOf(container, "microbe");
            if (microbe <= 0) return false;

            double temp = LiquidSystem.TemperatureOf(container);
            if (temp >= 100.0)
            {
                LiquidSystem.RemoveOf(container, "microbe", microbe);
                return true;
            }
            if (temp >= 70.0)
            {
                int killed = microbe - Math.Max(0, (int)(microbe * 0.8));
                if (killed <= 0) return false;   // 量太少时 20% 不足 1µl，不算发生反应
                LiquidSystem.RemoveOf(container, "microbe", killed);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 微生物酒精灭活。酒精占到<b>总液量 40%</b> 及以上时，一次性杀掉 min(微生物, 酒精)。
        /// 原版：ChemicalHelper.HandleMicrobeAlcohol。
        ///
        /// 两个容易误会的点，原版就是这样：
        /// ① 酒精<b>不消耗</b>——它是环境条件，不是反应物；
        /// ② 判据是"占总量的比例"，不是"绝对量"——半瓶纯酒精杀不了半瓶泥水，
        ///    但一小杯酒精兑进一杯清水就够了。消毒的门槛是浓度。
        /// </summary>
        private static bool MicrobeAlcohol(GameItem container)
        {
            int alcohol = LiquidSystem.AmountUlOf(container, "alcohol");
            int microbe = LiquidSystem.AmountUlOf(container, "microbe");
            if (alcohol <= 0 || microbe <= 0) return false;

            if ((double)alcohol < LiquidSystem.TotalUl(container) * 0.4) return false;

            int killed = Math.Min(microbe, alcohol);
            LiquidSystem.RemoveOf(container, "microbe", killed);
            return true;
        }

        /// <summary>
        /// 有机废料热解。≥80°C 每 tick 处理 15%（向上取整），≥100°C 全部；
        /// 处理量的 33% 变物理污染物，其余直接销毁——<b>体积不守恒</b>，这是原版的写法
        /// （ChemicalHelper.HandleOrganicWasteHeat）：热解本来就是"烧掉一部分、剩下一部分渣"。
        ///
        /// 它是净水器链条的反面教材：净水器把污染物抽出来还给你补回水，
        /// 这里是把废料当场烧掉 2/3、留 1/3 的渣给你接着滤。
        /// </summary>
        private static bool OrganicWasteHeat(GameItem container)
        {
            int organic = LiquidSystem.AmountUlOf(container, "organic_waste");
            if (organic <= 0) return false;

            double temp = LiquidSystem.TemperatureOf(container);
            if (temp < 80.0) return false;

            int processed = temp >= 100.0 ? organic : (int)Math.Ceiling(organic * 0.15);
            processed = Math.Min(processed, organic);
            int contaminant = (int)Math.Round(processed * 0.33, MidpointRounding.AwayFromZero);

            LiquidSystem.RemoveOf(container, "organic_waste", processed);
            if (contaminant > 0) LiquidSystem.Add(container, "physical_contaminant", contaminant);
            return true;
        }

        /// <summary>
        /// 有机废料矿化。酸碱当"催化剂"用：每 (酸+碱) 的 40 倍能处理一份废料，
        /// 处理量的 10% 变矿物——水培的养分闭环就是这一条：废料 + 酸碱 → 矿物 → 浇回去。
        /// 原版：ChemicalHelper.HandleOrganicWasteMineralization。
        ///
        /// 酸碱的消耗是 <c>(处理量+39)/40</c>（向上取整的除法），先酸后碱各扣自己的份。
        /// 注意酸的消耗量很小（1/40），所以"一勺酸处理一大桶废料"是合法操作——
        /// 酸在这里是引子，不是原料。
        /// </summary>
        private static bool OrganicWasteMineralization(GameItem container)
        {
            int organic = LiquidSystem.AmountUlOf(container, "organic_waste");
            if (organic <= 0) return false;

            int acid = LiquidSystem.AmountUlOf(container, "acid");
            int baseUl = LiquidSystem.AmountUlOf(container, "base");
            int alkali = acid + baseUl;
            if (alkali <= 0) return false;

            int processed = (int)Math.Min(organic, (long)alkali * 40L);
            if (processed <= 0) return false;

            int cost = (processed + 39) / 40;
            int mineral = processed / 10;
            int acidCost = Math.Min(acid, cost);
            int baseCost = Math.Min(baseUl, cost - acidCost);

            LiquidSystem.RemoveOf(container, "organic_waste", processed);
            if (mineral > 0) LiquidSystem.Add(container, "mineral", mineral);
            if (acidCost > 0) LiquidSystem.RemoveOf(container, "acid", acidCost);
            if (baseCost > 0) LiquidSystem.RemoveOf(container, "base", baseCost);
            return true;
        }

        /// <summary>
        /// 酸碱杀菌。和矿化同一个形状：每 (酸+碱) 的 20 倍杀一份微生物，
        /// 酸碱消耗 <c>(杀量+99)/100</c>（1/100，向上取整），先酸后碱。
        /// 原版：ChemicalHelper.HandleAcidBaseMicrobeKill。
        ///
        /// 和 <see cref="MicrobeHeat"/> 是同一件事的两条路：烧水不花钱但要等，
        /// 倒酸碱立竿见影但要料。消毒手段的冗余就是这么来的。
        /// </summary>
        private static bool AcidBaseMicrobeKill(GameItem container)
        {
            int microbe = LiquidSystem.AmountUlOf(container, "microbe");
            if (microbe <= 0) return false;

            int acid = LiquidSystem.AmountUlOf(container, "acid");
            int baseUl = LiquidSystem.AmountUlOf(container, "base");
            int alkali = acid + baseUl;
            if (alkali <= 0) return false;

            int killed = (int)Math.Min(microbe, (long)alkali * 20L);
            int cost = (killed + 99) / 100;
            int acidCost = Math.Min(acid, cost);
            int baseCost = Math.Min(baseUl, cost - acidCost);

            LiquidSystem.RemoveOf(container, "microbe", killed);
            if (acidCost > 0) LiquidSystem.RemoveOf(container, "acid", acidCost);
            if (baseCost > 0) LiquidSystem.RemoveOf(container, "base", baseCost);
            return true;
        }

        /// <summary>
        /// Nomore 合成。整条化学链里唯一的"暗配方"：梦帽萃取液 + 还原剂 + 脂结合剂，
        /// 45~55°C 温养，产出 nomore（60%）+ debris（40%）。
        /// 原版：ChemicalHelper.HandleNomoreReaction。
        ///
        /// 四个门槛：
        /// ① 温度窗只有 10°C，比芬太的还窄；
        /// ② 酒精 &gt; 总量 10% 就不反应——萃取完的罐子必须先把酒精滤干净再合料；
        /// ③ 三种料缺一不可；
        /// ④ 脂结合剂是<b>加成不是原料</b>：加成 = min(1, 结合剂×4/萃取液)，够 1/4 的量
        ///    就吃满 100%，多余的浪费。每 tick 消耗萃取液和还原剂各一份（等量同扣），
        ///    结合剂一颗都不扣。
        ///
        /// 反应量 = min(萃取液, 还原剂) × 速率 × 加成，下限 min(池, 100)——
        /// 料够就有保底产出，不会因为速率 5% 卡成半滴。
        /// </summary>
        private static bool NomoreReaction(GameItem container)
        {
            double temp = LiquidSystem.TemperatureOf(container);
            if (temp < 45.0 || temp > 55.0) return false;

            int extract = LiquidSystem.AmountUlOf(container, "dream_cap_extract");
            int reducing = LiquidSystem.AmountUlOf(container, "reducing_agent");
            int lipobond = LiquidSystem.AmountUlOf(container, "lipobond_agent");
            if (extract <= 0 || reducing <= 0 || lipobond <= 0) return false;

            int alcohol = LiquidSystem.AmountUlOf(container, "alcohol");
            if ((long)alcohol * 10L > LiquidSystem.TotalUl(container)) return false;

            double rate = temp >= 50.0 ? 0.1 : 0.05;
            double boost = Math.Min(1.0, (double)lipobond * 4.0 / extract);
            int pool = Math.Min(extract, reducing);

            int amount = (int)Math.Round(pool * rate * boost, MidpointRounding.AwayFromZero);
            amount = Math.Max(amount, Math.Min(pool, 100));
            amount = Math.Min(amount, pool);
            if (amount <= 0) return false;

            int nomore = (int)Math.Round(amount * 0.6, MidpointRounding.AwayFromZero);
            int debris = amount - nomore;

            LiquidSystem.RemoveOf(container, "dream_cap_extract", amount);
            LiquidSystem.RemoveOf(container, "reducing_agent", amount);
            if (nomore > 0) LiquidSystem.Add(container, "nomore", nomore);
            if (debris > 0) LiquidSystem.Add(container, "debris", debris);
            return true;
        }

        /// <summary>
        /// 脂结合剂沉降。结合剂能"抓住"自己 8 倍体积的油脂，每 tick 把可及量的 20%
        /// （至少 1000µl）沉成 debris，结合剂按沉量/8 消耗——账是平的：
        /// 沉 8000µl 油耗 1000µl 结合剂，正好 8:1。
        /// 原版：ChemicalHelper.HandleLipobondAgentSedimentation。
        ///
        /// 它和 <see cref="NomoreReaction"/> 用同一种试剂但互不干扰：Nomore 只看
        /// 结合剂"够不够 1/4"，这里才是真正扣结合剂的地方。
        /// </summary>
        private static bool LipobondAgentSedimentation(GameItem container)
        {
            int lipobond = LiquidSystem.AmountUlOf(container, "lipobond_agent");
            if (lipobond <= 0) return false;

            int fat = LiquidSystem.AmountUlOf(container, "fat");
            if (fat <= 0) return false;

            int reachable = (int)Math.Min(fat, (long)lipobond * 8L);
            int sediment = Math.Min(reachable, Math.Max(1000, (int)(reachable * 0.2)));
            if (sediment <= 0) return false;

            int consumed = sediment / 8;

            LiquidSystem.RemoveOf(container, "fat", sediment);
            if (consumed > 0) LiquidSystem.RemoveOf(container, "lipobond_agent", consumed);
            LiquidSystem.Add(container, "debris", sediment + consumed);
            return true;
        }

        /// <summary>
        /// 氯消毒。预算 = min(氯, 15000) × 5.1，先除化学污染物再杀微生物——
        /// 但化学污染物有个<b>容忍线</b>：只有超出总液量 0.7% 的部分才肯除。
        /// 原版：ChemicalHelper.HandleChlorine。
        ///
        /// 那条容忍线是这套水玩法的经济核心：微量杂质（≤0.7%）算"可饮用水"，
        /// 想喝纯水要么上净水器、要么蒸馏。氯是杀微生物的猛药，不是提纯手段。
        ///
        /// 氯自身的账：每 tick 固定消耗 min(氯, 15000)，剩余部分再自降 20%（至少 1000µl）
        /// ——氯在水里放着就自己挥发，倒多少都存不住。
        /// </summary>
        private static bool ChlorineDisinfect(GameItem container)
        {
            int chlorine = LiquidSystem.AmountUlOf(container, "chlorine");
            int water = LiquidSystem.AmountUlOf(container, "water");
            if (chlorine <= 0 || water <= 0) return false;

            int microbe = LiquidSystem.AmountUlOf(container, "microbe");
            int chemical = LiquidSystem.AmountUlOf(container, "chemical_contaminant");
            int total = LiquidSystem.TotalUl(container);

            long budget = (long)(Math.Min(chlorine, 15000) * 5.1);
            int tolerance = (int)(total * 0.007f);
            int chemRemoved = chemical > tolerance ? (int)Math.Min(chemical - tolerance, budget) : 0;
            budget -= chemRemoved;
            int microbeKilled = (int)Math.Min(microbe, budget);

            int chlorineSpent = Math.Min(chlorine, 15000);
            int chlorineLeft = chlorine - chlorineSpent;
            int selfDegraded = Math.Min(chlorineLeft, Math.Max(1000, (int)(chlorineLeft * 0.2)));

            if (chemRemoved > 0) LiquidSystem.RemoveOf(container, "chemical_contaminant", chemRemoved);
            if (microbeKilled > 0) LiquidSystem.RemoveOf(container, "microbe", microbeKilled);
            LiquidSystem.RemoveOf(container, "chlorine", chlorineSpent + selfDegraded);
            return true;
        }

        /// <summary>
        /// 沸腾自蒸发。所有 <c>isEvaporative</c> 的液体超过自己沸点就每 tick 掉
        /// max(2%, 100µl)——直接销毁，不给你蒸汽。原版：ChemicalHelper.HandleBoilingReaction。
        ///
        /// 那个 100µl 下限意味着<b>小量液体一 tick 就蒸光</b>：剩 50µl 酒精的锅再烧一秒就是空的。
        /// 水需要 100°C 以上、酒精 78.37°C 以上——"酒精先跑"就是蒸馏机的原理，
        /// 但在普通锅里这是纯损失：温度计看晚了，溶剂先没了。
        /// </summary>
        private static bool BoilingReaction(GameItem container)
        {
            double temp = LiquidSystem.TemperatureOf(container);
            bool evaporated = false;

            IReadOnlyList<LiquidDefinition> liquids = LiquidDirectory.All;
            for (int i = 0; i < liquids.Count; i++)
            {
                LiquidDefinition def = liquids[i];
                if (def == null || !def.isEvaporative) continue;
                if (temp <= def.boilingPoint) continue;

                int amount = LiquidSystem.AmountUlOf(container, def.id);
                if (amount <= 0) continue;

                int remove = Math.Max((int)(amount * 0.02), 100);
                if (remove > amount) remove = amount;
                LiquidSystem.RemoveOf(container, def.id, remove);
                evaporated = true;
            }
            return evaporated;
        }
    }
}
