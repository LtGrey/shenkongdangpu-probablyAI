using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 一个周期的结算结果。用 struct 是因为这是高频、短生命周期的小对象，
    /// 每 tick 都 new 一个 class 只会给 GC 添堵。
    /// </summary>
    public struct HydroTickResult
    {
        /// <summary>
        /// 这一周期是不是**真的推进**了一步（进度前进 / 收获 / 死亡结算都算 true）。
        ///
        /// 存在的理由：<c>MachineJobs.RunHydroponic</c> 要拿它区分两种"没产出"——
        /// 生长中（推进了但还没熟，必须返回 1，否则 Tick 会当成"料干了"停机）
        /// 和 什么都没做（水槽空了 / 没种子 / 植株已结束，必须返回 0，否则机器空转不停）。
        /// 只看 message 文案判不了这件事，所以给一个明确字段。
        /// </summary>
        public bool advanced;

        /// <summary>本周期是否发生了收获。</summary>
        public bool harvestedNow;

        /// <summary>收获产物 id（未收获时为 null）。</summary>
        public string harvestItemId;

        /// <summary>收获产物份数（不含回种的那 1 份种子）。</summary>
        public int harvestCount;

        /// <summary>植株是否在本周期被判定为死亡。</summary>
        public bool died;

        /// <summary>给演示/日志用的一句话说明。</summary>
        public string message;
    }

    /// <summary>
    /// 生长引擎。对应参考游戏的 <c>MachineHydroponic.GrowOneCycle</c> →
    /// <c>HydroponicHelper.ContinueGrowing</c>。
    ///
    /// ── 移植后的身份 ──
    /// 旧版接收 <c>HydroponicTray</c>（一个装着旧 InventoryItem 的状态对象），自己直接改
    /// <c>chem.parts</c> 字典。新版接收的是一台真正的 <see cref="GameItem"/> 水培机：
    ///   · 水容器 = <c>MachineState.container</c>（单格槽里那件液体容器）
    ///   · 种子   = <c>MachineState.seedSlot</c> 里的物品，<see cref="GrowthState"/> 挂在它身上
    ///   · 水槽成分 = <c>LiquidSystem.State(水容器).contents</c>
    ///
    /// 所有对水的写入都走 <see cref="LiquidSystem"/>（抽矿物、抽水），不直接碰 contents——
    /// 直接改会漏掉容量夹取和液面通知，正是这次重构要断掉的那条路。
    /// 纯逻辑，不碰节点、不碰 MonoBehaviour，所以 pstest 里能整条跑完。
    ///
    /// 三级粒度是本类唯一容易写错的地方，先钉死：
    ///   每步：营养判定 + 污染判定各一次（速度 8 = 每周期 8 次伤害结算）
    ///   每周期：扣一次水、加一次进度
    ///   成熟后：结算一次收获
    /// 把水和进度塞进步循环里，数值会成倍放大——这是复刻时最常见的坑。
    /// </summary>
    public sealed class GrowthEngine
    {
        /// <summary>污染判定要检查的 6 种液体，顺序固定方便日志核对。</summary>
        private static readonly string[] Contaminants =
        {
            "heavy_metal",
            "chemical_contaminant",
            "microbe",
            "organic_waste",
            "acid",
            "base",
        };

        /// <summary>
        /// 推进一个生长周期。传入的是水培机本体；槽位与参数从它身上读。
        /// 顺序严格按方案第三节：前置判定 → 死亡判定 → 步循环 → 扣水 → 加进度 → 收获。
        /// </summary>
        public HydroTickResult Tick(GameItem machine)
        {
            HydroTickResult result = new HydroTickResult();

            MachineState st = MachineJobs.StateOf(machine);
            if (st == null)
            {
                result.message = "水培机没有状态";
                return result;
            }
            GameItem waterItem = st.container;
            GameItem seedItem = st.seed;

            if (waterItem == null)
            {
                result.message = "没放水";
                return result;
            }
            if (!LiquidSystem.IsContainer(waterItem))
            {
                result.message = "水槽里放的不是液体容器";
                return result;
            }
            if (seedItem == null)
            {
                result.message = "没放种子";
                return result;
            }

            GrowthState growth = seedItem.GetState<GrowthState>();
            if (growth == null)
            {
                result.message = "放进去的物品不是种子（没有 GrowthState）";
                return result;
            }
            if (!growth.growing)
            {
                result.message = "植株已结束生长";
                return result;
            }

            PlantDef def = PlantTable.Get(growth.plantId);
            if (def == null)
            {
                result.message = "未知植株 id：" + growth.plantId;
                return result;
            }

            // 死亡判定放在本周期开始。伤害是在下面的步循环里累加的，
            // 所以"血在这一周期内跌破 0"要等下一个周期开头才被正式判定为死亡——
            // 与参考游戏"先查状态再生长的机器 tick 顺序"一致。
            if (growth.health <= 0)
            {
                growth.progress = 0;
                growth.growing = false;
                result.died = true;
                result.advanced = true;   // 死亡也是一次结算，面板要刷到"已结束"
                result.message = "植株已死亡（健康归零），无产出";
                return result;
            }

            HydroponicMachineTrait t = MachineJobs.TraitOf(machine) as HydroponicMachineTrait;
            int speed = t != null ? t.processingSpeed : 8;
            if (speed < 0) speed = 0;

            // 模组加成。原版 GrowOneCycle 每次行动前调 MachineHelper.OnMachineActioned
            // 把模组效果写回机器 tag；这里直接汇总成 struct。
            // 性能轴作用于"每周期结算几步"——和原版一致：速度上去之后营养/污染判定
            // 也跟着变密，快是有代价的（矿物抽得更快）。
            // 产量加成（farm 模组）传给 Harvest，按收获物匹配。
            MachineJobs.ModuleSummary modules = MachineJobs.SummarizeModules(st);
            if (modules.performance != 0)
            {
                speed = (int)(speed * (1f + modules.performance / 100f));
                if (speed < 1) speed = 1;   // 负加成最多拖到"每周期 1 步"，不兴结成负数
            }

            // 水槽成分。只读浓度用的是 contents 快照；写入走 LiquidSystem。
            List<LiquidAmount> contents = LiquidSystem.State(waterItem) != null
                ? LiquidSystem.State(waterItem).contents
                : null;
            if (contents == null)
            {
                result.message = "水槽是空的（没有任何液体）";
                return result;
            }

            // 每步各做一次营养 + 污染判定。
            //
            // 账本在循环前清空：清在这里而不是 Tick 开头，是因为"健康归零"那条分支
            // 会在循环之前就 return —— 那时候上一周期的账还有用（它正是死因），
            // 清掉就什么都看不到了。
            GrowthDamage.Clear(growth);

            // 水抽干之后浓度会算成爆表，于是"矿物过量 + 六种污染全满档"一起砸下来。
            // 数值不改，但归因全记到"缺水"上 —— 玩家该做的是加水，不是去稀释矿物。
            bool dry = LiquidMix.AmountUl(contents, "water") <= 0;

            for (int i = 0; i < speed; i++)
            {
                NutrimentCheck(growth, def, waterItem, contents, dry);
                ContaminantCheck(growth, def, contents, dry);
            }

            // 扣水：每周期一次，不是每步一次。
            ConsumeWater(waterItem, def, growth);

            // 加进度并封顶。
            growth.progress += speed;
            if (growth.progress > growth.requiredProgress) growth.progress = growth.requiredProgress;
            result.advanced = true;

            // 满进度则收获。
            if (growth.progress >= growth.requiredProgress)
            {
                return Harvest(st, def, growth, modules);
            }

            result.message = "生长中：进度 " + growth.progress + "/" + growth.requiredProgress
                           + "，健康 " + growth.health;
            return result;
        }

        /// <summary>
        /// 营养判定。对应参考游戏的 <c>HydroponicHelper.HandleNutriment</c>。
        /// 注意矿物是"每步"都扣（不是每周期）——所以一槽低矿水会被迅速抽干，
        /// 这正是场景 1"慢死但能熟"的成因。
        /// </summary>
        private static void NutrimentCheck(GrowthState growth, PlantDef def, GameItem waterItem,
                                           List<LiquidAmount> contents, bool dry)
        {
            int concentration = TrayWaterQuality.Concentration(contents, "mineral");
            int low = def.nutrimentLevel - def.nutrimentRange;
            int high = def.nutrimentLevel + def.nutrimentRange;

            if (concentration < low)
            {
                growth.health -= 100;
                GrowthDamage.Add(growth, dry ? GrowthDamage.NoWater : GrowthDamage.MineralLow, 100);
            }
            else if (concentration > high)
            {
                growth.health -= 50;
                GrowthDamage.Add(growth, dry ? GrowthDamage.NoWater : GrowthDamage.MineralHigh, 50);
            }

            // 无论浓度合不合适，矿都会被动吸收。走 LiquidSystem 抽走指定组分 ——
            // 它会夹到实际存量、维护 contents 不变式、并喊一声让液面刷新。
            if (def.mineralUseRate > 0)
                LiquidSystem.RemoveOf(waterItem, "mineral", def.mineralUseRate);
        }

        /// <summary>
        /// 污染判定。对应参考游戏的 <c>HydroponicHelper.HandleContaminant</c>。
        /// 6 种污染物各算一次，各自查表得基础伤害，再乘作物倍率。
        ///
        /// 基因敏感度乘在<b>浓度</b>上，不是乘在伤害上 —— 这是原版写法
        /// （<c>ApplyContaminantEffect</c> 里 <c>concentration × sensitivity</c> 之后再查表）。
        /// 两者的差别很实在：伤害表是分档的（10/15/20/25/30/40/60/100/200 → 0/15/20/…/640），
        /// 先把浓度压到下一档，可能一下少掉半截伤害；乘在伤害上只是线性微调。
        /// </summary>
        private static void ContaminantCheck(GrowthState growth, PlantDef def, List<LiquidAmount> contents, bool dry)
        {
            double sensitivity = PlantGenetics.ContaminantSensitivity(growth);

            for (int i = 0; i < Contaminants.Length; i++)
            {
                int concentration = TrayWaterQuality.Concentration(contents, Contaminants[i]);
                int baseDamage = TrayWaterQuality.ContaminantDamage(concentration, sensitivity);
                if (baseDamage <= 0) continue;

                // 截断取整：646.4 记 646，与方案场景 3 的期望值对齐。
                int damage = (int)(baseDamage * def.contaminantEffect);
                if (damage != 0)
                {
                    growth.health -= damage;
                    // 下标与 GrowthDamage.ContaminantBase 之后的顺序一一对应 ——
                    // 那边数组的顺序必须和 Contaminants 一致，改一个就得改两个。
                    GrowthDamage.Add(growth,
                        dry ? GrowthDamage.NoWater : GrowthDamage.ContaminantBase + i, damage);
                }
            }
        }

        /// <summary>
        /// 扣水。对应参考游戏的 <c>MachineHydroponic.HandleWaterConsumption</c>。
        /// 同样走 LiquidSystem —— 这是"水槽里的水真的变少"的唯一合法路径。
        /// 每周期耗多少由基因决定（耐旱/费水），<see cref="PlantGenetics.WaterUsePerCycle"/>。
        /// </summary>
        private static void ConsumeWater(GameItem waterItem, PlantDef def, GrowthState growth)
        {
            int use = PlantGenetics.WaterUsePerCycle(growth, def);
            if (use > 0) LiquidSystem.RemoveOf(waterItem, "water", use);
        }

        /// <summary>
        /// 收获。对应参考游戏的 <c>PlantHarvest.DefaultHarvest</c>。
        /// 多年生不清零，而是退回到"已结果"的复果周期起点（requiredProgress - refruitProgress），
        /// 这样下一轮只差一小段就能再收一次，符合"复果"的直觉。
        ///
        /// 产物是<b>真实物品</b>：照 <c>ItemDirectory</c> 造出来，塞进机器的产出格，
        /// 玩家自己拖走（和成型机出药片同一套）。同时仍往 <see cref="MachineState.harvested"/>
        /// 记一笔流水 —— 那份记录改了语义（是历史，不是产物本体），原因见那个字段的注释。
        ///
        /// <b>塞不下就不收</b>：产物放不进产出格时整批撤销，growth 一点不动，植株停在成熟态。
        /// 反过来（先记收获再塞）会让玩家看着"已收获 9 件"却一件也拿不到 —— 那是数据说谎。
        /// 提前拦截这一情况的是 <c>MachineJobs.BlockedReason</c> 里的产出格满判断，
        /// 正常玩不会走到这里；这里兜的是"格子被玩家边收边塞满"的边角。
        /// </summary>
        private static HydroTickResult Harvest(MachineState st, PlantDef def, GrowthState growth,
                                               MachineJobs.ModuleSummary modules)
        {
            HydroTickResult result = new HydroTickResult();

            // 收几件 / 回几颗种，都由基因决定（丰产、多籽……）。
            // 两个数在这里各算一次、往下传，不能在下游各算一遍 ——
            // 多籽是概率判定（1.25 份 = 保底 1 颗 + 25% 再来一颗），
            // 算两次就会出现"产出格里有 2 件、流水里记 1 件"这种对不上的账。
            //
            // farm 模组的产量加成在基因算完之后<b>再加</b>：加成是"多产几件"，
            // 不参与多籽的概率折算，也不被基因缩放 —— 原版 NUTRIFRUIT_MODULE_BONUS_YIELD
            // 就是直接 +1，跟植株的其他参数互不搭理。
            int count = PlantGenetics.HarvestQuantity(growth, def)
                      + modules.YieldBonusFor(def.harvestItemId);
            if (count < 1) count = 1;
            int seedCopies = def.returnsSeeds ? PlantGenetics.SeedCopies(growth) : 0;

            // ── 先造实物、试摆。摆不下直接返回"没收获"，不改任何状态 ──
            List<GameItem> products = BuildHarvestItems(def, growth, count, seedCopies);
            if (products.Count > 0)
            {
                if (st.outputGrid == null)
                {
                    result.message = "产出格没建起来，收获未能落地";
                    return result;
                }

                var placed = new List<GameItem>(products.Count);
                for (int i = 0; i < products.Count; i++)
                {
                    GameItem it = products[i];
                    st.outputGrid.TryAcceptAll(it);
                    if (!ReferenceEquals(it.parentInventory, st.outputGrid)) break;
                    placed.Add(it);
                }

                if (placed.Count < products.Count)
                {
                    // 回滚：已经摆进去的全撤出来销毁，一样都不留。
                    // 不能用 Destroy 之外的办法 —— 这些实例是这一秒刚造的、还没进任何存档。
                    for (int i = 0; i < placed.Count; i++) placed[i].Destroy();
                    for (int i = placed.Count; i < products.Count; i++) products[i].Destroy();
                    result.message = "产出格放不下这次的收成，植株停在成熟态（先清格子）";
                    return result;
                }
            }

            // ── 摆好了，这才算数 ──
            result.advanced = true;
            result.harvestedNow = true;
            result.harvestItemId = def.harvestItemId;
            result.harvestCount = count;

            if (st.harvested == null) st.harvested = new List<string>();
            for (int i = 0; i < count; i++)
                st.harvested.Add(def.harvestItemId);

            for (int i = 0; i < seedCopies; i++)
                st.harvested.Add(def.id);

            if (IsPerennial(def, growth))
            {
                // 复果起点按<b>比例</b>算，不是拿 def 的裸值直接减：
                // 速生把 requiredProgress 压到 19 之后，还按裸值的 10 去减，
                // 剩下 9 点 —— 而本轮该剩的其实是 19 × (10/23) ≈ 8。
                // 每条特性的修正都该跟着一起缩，否则"速生"会白送一截复果进度。
                int restarted = RefruitProgress(growth, def);
                growth.progress = restarted < 0 ? 0 : restarted;
                growth.perennialEstablished = true;

                // 健康回满再开下一轮。
                //
                // 原版 StartNextFruitingCycle 第一件事就是 PLANT_HEALTH_INT = GetStartingHealthPercent(seed) * 100
                // —— 复果是"这株还活着，重新结果"，不是"拖着上一轮的残血继续"。
                // 不回满的话，多年生就成了单向消耗：蓝莓花收一轮掉 16%，五轮之后连水都吸不动，
                // 面板上还写着"多年生"，玩家会以为这机制是坏的。
                //
                // 原版那个 startingHealth 还会被 PLANT_HEALTH 基因缩放；我们两样都还没做，
                // 所以直接给满值（100%）。等 startingHealth 落地了，改的就是这一行。
                growth.health = GrowthState.HealthScale * GrowthState.HealthScale;

                // 血回满了，上一轮的掉血归因账本就该作废 —— 留着它会显示
                // "健康 100%，缺水 -3200"，账对不上。下一个周期开头本来也会 Clear，
                // 但收获那一帧面板就会刷出来，所以这里顺手清掉。
                GrowthDamage.Clear(growth);

                result.message = "多年生收获：" + def.harvestItemId + " x" + count
                               + "，进入复果周期（进度 " + growth.progress + "/" + growth.requiredProgress + "）";
            }
            else
            {
                growth.growing = false;

                // 一年生：收完就地清除植株，把种子槽空出来。
                //
                // 原版 HydroponicHelper.ContinueGrowing 末尾对非多年生就是
                //   childItem.mayInventoryRemoveItemFunc = (_, _) => true;
                //   childItem.Destroy();
                // 机器同时 FinishProgressTypeMachine 回待命。
                //
                // 以前这里只把 growing 置 false，植株留在槽里挂着"已结束"，
                // 玩家必须自己把它拖出去才能种下一株 —— 而他第一反应通常是
                // "收了一次就坏了"。一年生本来就该收完即死。
                //
                // 注意清的是<b>槽里那一件</b>，不是手上这个 growth 引用：销毁之后
                // growth 还能读，但已经不属于任何物品，别再拿它算东西。
                GameItem seed = st.seed;
                if (seed != null)
                {
                    if (st.seedSlot != null) st.seedSlot.Expel(seed);
                    seed.Destroy();
                }

                result.message = "收获：" + def.harvestItemId + " x" + count
                               + (seedCopies > 0 ? " + 种子 x" + seedCopies : "")
                               + "（一年生，植株已清除）";
            }
            return result;
        }

        /// <summary>
        /// 这株算不算多年生。原版 <c>HydroponicHelper.IsPerennial</c> 是「基因说了算，物种兜底」：
        /// <code>
        /// if (PlantGeneticsHelper.IsPerennial(seed)) return true;
        /// return seed.IsTag("PERENNIAL_TAG");
        /// </code>
        /// 所以一条 <c>perennial</c> 基因能把<b>任何</b>作物变成多年生。
        ///
        /// 我们以前只认 <see cref="PlantDef.isPerennial"/>（= refruitProgress &gt; 0，物种属性），
        /// 结果是那条基因只兑现了它的三项代价（产量、速度、留种一起打折），
        /// 一点好处都没给 —— 纯粹是个负面特性，还挂着"收完不死，继续结果"的文案。
        ///
        /// 面板也用它 —— 「生长」栏要告诉玩家"这株要砍才会走"，判据必须和收获取同一个，
        /// 两处各写一份迟早会分成"面板说是多年生、收获却按一年生清槽"那种对不上的状态。
        /// </summary>
        public static bool IsPerennial(PlantDef def, GrowthState growth)
        {
            if (def == null) return false;
            if (def.isPerennial) return true;
            return growth != null && PlantGenetics.GetTraitRank(growth, "perennial") > 0;
        }

        /// <summary>
        /// 按植株定义造这一轮的收获物：<paramref name="count"/> 件产物 + （若回种）
        /// <paramref name="seedCopies"/> 份自身种子。
        ///
        /// 一件一份、不堆叠：<c>harvestQuantity</c> 的语义就是"件数"，堆成一叠 N 会让
        /// 玩家看到"1 件"却拿到 9 个，tooltip 上的数量也对不上。
        ///
        /// 回种的种子<b>要带上父代的特性</b>（<see cref="PlantGenetics.Inherit"/>）——
        /// 这是"遗传"真正落地的那一行。忘了它，种子每轮都退回出厂天赋，
        /// 玩家改了一辈子的基因一代就没了。
        ///
        /// 查不到的 id <b>跳过并留一条 warning</b>，不抛：
        /// 收获发生在机器心跳里，抛异常会把整台机器卡死，比少收一件更难查。
        /// 缺定义属于数据问题，由启动时的 CatalogValidator 报，不该在这一层炸。
        /// </summary>
        private static List<GameItem> BuildHarvestItems(PlantDef def, GrowthState growth, int count, int seedCopies)
        {
            var list = new List<GameItem>();

            ItemDefinition productDef = ItemDirectory.Get(def.harvestItemId);
            if (productDef == null)
            {
                Debug.LogWarning("[Hydroponics] 植株 " + def.id + " 的产物 '" + def.harvestItemId +
                                 "' 在物品表里查不到，这一轮不产出实物。");
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    // 必须经 WithVisual 包一层，和 MachineJobs.Finish 出药片同一条规矩：
                    // ItemDirectory 造出来的是**裸 GameItem**，没有渲染节点。裸物品照样进得了格子、
                    // 数得到件数（outputCount 会老老实实报 9），但产出格里一片空白 ——
                    // 玩家看到的就是「9 件、格子全空」。
                    GameItem it = GameItem.WithVisual(productDef.Create(1));
                    if (it != null) list.Add(it);
                }
            }

            if (seedCopies > 0)
            {
                ItemDefinition seedDef = ItemDirectory.Get(def.id);
                if (seedDef == null)
                {
                    Debug.LogWarning("[Hydroponics] 植株 " + def.id + " 回种时找不到种子定义。");
                }
                else
                {
                    for (int i = 0; i < seedCopies; i++)
                    {
                        // 回种的种子同理：裸 GameItem 进产出格就是隐形的。
                        GameItem seed = GameItem.WithVisual(seedDef.Create(1));
                        if (seed == null) continue;

                        // 出厂那份是天生的，这里覆盖成父代的实际基因
                        GrowthState child = seed.GetState<GrowthState>();
                        if (child != null) PlantGenetics.Inherit(growth, child);
                        list.Add(seed);
                    }
                }
            }

            return list;
        }

        /// <summary>
        /// 多年生收完之后，进度退回哪儿（返回值直接写进 growth.progress）。
        ///
        /// 原版的写法是"下一轮只需要 refruitProgress 那么多"，我们这套是"退回到
        /// 总进度减去复果量"，等价于 next = required - refruit。差别在于 def 里的
        /// refruitProgress 是<b>裸值</b>，而 required 可能已经被速生压过，
        /// 所以这里先把 refruit 按同样的比例缩一遍再减。
        ///
        /// <b>物种没写 refruitProgress 时退回总工作量的 50%</b> —— 这是原版
        /// <c>GetRefruitBaseProgress</c> 的兜底，专给"靠 perennial 基因变成多年生"的作物用。
        /// 营养果的 def 里没有 Refruit()，但它要是被写进了 perennial 基因、真的成了多年生，
        /// 就必须有个复果起点；按旧代码 return 0 的话每轮从头长，"多年生"只等于
        /// "不用重播"，等于把这条基因的好处又收回去了。
        /// </summary>
        private static int RefruitProgress(GrowthState growth, PlantDef def)
        {
            int total = growth.requiredProgress;
            if (total <= 0) return 0;

            int refruit;
            if (def.refruitProgress > 0 && def.requiredProgress > 0)
                refruit = (int)Math.Round((double)total * def.refruitProgress / def.requiredProgress);
            else
                refruit = (int)Math.Round((double)total * 0.5);

            // 至少留 1 点的差距：退到 total 等于"收完立刻又熟"，一周期一收，变成刷子。
            if (refruit < 1) refruit = 1;
            if (refruit > total) refruit = total;
            return total - refruit;
        }
    }
}
