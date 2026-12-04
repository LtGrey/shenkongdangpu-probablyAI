using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PSInventory.Core
{
    /// <summary>
    /// 纯 C# 演示：不继承 MonoBehaviour，新逻辑本身也不引用 UnityEngine 运行时对象，
    /// Unity 外面能直接跑（pstest / psverify）。
    ///
    /// ── 移植后的变化 ──
    /// 旧版自己造 HydroponicTray + InventoryItem + 字典版化学成分（已删除的旧体系），
    /// 是一套和游戏主体并行的假数据。新版造的是**真的游戏对象**：
    ///   · 水培机 = ItemCatalogSeed 里的 hydroponic 定义 → GameItem → MachineState 槽位
    ///   · 水槽   = 100ml 量筒（真液体容器）→ LiquidSystem.Add 倒水/矿物/污染物
    ///   · 种子   = dream_cap_seed 定义 → GameItem → Create 自动挂 GrowthState
    /// 走完这一遍，等于把"玩家在面板上拖水、拖种子、按开始"整条链路的数据侧跑通。
    ///
    /// 覆盖 PLAN_HYDRO.md 第五节的三段验收场景 + 一段缺养枯死夹具。
    /// 数字格式统一 InvariantCulture，避免中文区域设置把小数点变成逗号。
    /// </summary>
    public static class HydroDemo
    {
        private const string ProduceId = "dream_cap";
        private const string SeedId = "dream_cap_seed";
        /// <summary>当水槽用的量筒容量 100000µl（100ml），装得下测试用水 + 污染物。</summary>
        private const string WaterContainerId = "100ml_cylinder";

        /// <summary>跑全部场景，返回文本报告。</summary>
        public static string RunAll()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("==== 水培系统演示（移植后 · GameItem + LiquidSystem + MachineState）====");
            sb.AppendLine();
            ScenarioEasyDeathButRipe(sb);
            sb.AppendLine();
            ScenarioStarved(sb);
            sb.AppendLine();
            ScenarioStarvedDeathFixture(sb);
            sb.AppendLine();
            ScenarioContaminated(sb);
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 场景 1：慢死但能熟
        // 水 10000 + mineral 250，速度 8，dream_cap（窗口 [175,325]，每步耗矿 30）。
        // 前 3 步浓度 250/220/190 合格；第 4 步起跌破 175，每步 -100。
        // ------------------------------------------------------------------
        private static void ScenarioEasyDeathButRipe(StringBuilder sb)
        {
            sb.AppendLine("[场景1] 慢死但能熟：dream_cap_seed，水 10000µL + mineral 250，速度 8");
            GameItem machine = NewMachine(NewWater(10000, 250, 0), NewSeed(SeedId, 28));
            AppendInitial(sb, machine);

            GrowthEngine engine = new GrowthEngine();
            for (int cycle = 1; cycle <= 4; cycle++)
            {
                HydroTickResult r = engine.Tick(machine);
                AppendCycle(sb, cycle, machine, r);
            }

            MachineState st = MachineJobs.StateOf(machine);
            GrowthState g = st.seed.GetState<GrowthState>();
            int produce = CountHarvest(st, ProduceId);
            int seeds = CountHarvest(st, SeedId);
            int water = LiquidSystem.AmountUlOf(st.container, "water");

            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  实际结果：健康 {0} / 进度 {1} / 产物 {2} 份 + 种子 {3} 份 / 水 {4} / 生长中 {5}",
                g.health, g.progress, produce, seeds, water, g.growing ? "是" : "否"));

            bool ok = g.health == 7100 && g.progress == 28
                      && produce == 8 && seeds == 1 && water == 9600 && !g.growing;
            AppendVerdict(sb, ok,
                "预期 健康 7100 / 进度 28 / 产物 8 + 种子 1 / 水 9600 / 一年生收获后停止");
        }

        // ------------------------------------------------------------------
        // 场景 2：缺养枯死（按方案原文跑：同一颗 dream_cap 种子，矿 = 0）
        // ------------------------------------------------------------------
        private static void ScenarioStarved(StringBuilder sb)
        {
            sb.AppendLine("[场景2] 缺养（方案原文）：dream_cap_seed，水 10000，mineral 0，速度 8");
            GameItem machine = NewMachine(NewWater(10000, 0, 0), NewSeed(SeedId, 28));
            GrowthEngine engine = new GrowthEngine();
            HydroTickResult last = new HydroTickResult();
            for (int cycle = 1; cycle <= 4; cycle++) last = engine.Tick(machine);

            MachineState st = MachineJobs.StateOf(machine);
            GrowthState g = st.seed.GetState<GrowthState>();
            int produce = CountHarvest(st, ProduceId);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  实际结果：健康 {0} / 进度 {1} / 产物 {2} / 生长中 {3}",
                g.health, g.progress, produce, g.growing ? "是" : "否"));
            bool ok = g.health == 6800 && g.progress == 28 && produce == 8 && !g.growing;
            AppendVerdict(sb, ok,
                "预期 健康 6800 / 进度 28 / 产物 8（缺养只磨血，不义务绝收；4 周期就熟）");
        }

        // ------------------------------------------------------------------
        // 场景 2b：死亡路径隔离夹具
        // ------------------------------------------------------------------
        private static void ScenarioStarvedDeathFixture(StringBuilder sb)
        {
            sb.AppendLine("[场景2b] 死亡路径夹具：水 10000，矿 0，requiredProgress 临时=1000");
            GameItem machine = NewMachine(NewWater(10000, 0, 0), NewSeed(SeedId, 1000));
            GrowthEngine engine = new GrowthEngine();
            int cycles = 0;
            HydroTickResult last = new HydroTickResult();
            for (; cycles < 40; cycles++)
            {
                last = engine.Tick(machine);
                MachineState st = MachineJobs.StateOf(machine);
                GrowthState g = st.seed.GetState<GrowthState>();
                if (!g.growing) break;
            }

            MachineState st2 = MachineJobs.StateOf(machine);
            GrowthState g2 = st2.seed.GetState<GrowthState>();
            int produce = CountHarvest(st2, ProduceId);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  实际结果：第 {0} 周期结束 / 健康 {1} / 进度 {2} / 产物 {3} / 死亡 {4}",
                cycles + 1, g2.health, g2.progress, produce, last.died ? "是" : "否"));
            bool ok = !g2.growing && produce == 0 && g2.health <= 0 && g2.progress == 0;
            AppendVerdict(sb, ok, "预期 血尽死亡 / 进度清零 / 零产出");
        }

        // ------------------------------------------------------------------
        // 场景 3：污染致死
        // ------------------------------------------------------------------
        private static void ScenarioContaminated(StringBuilder sb)
        {
            sb.AppendLine("[场景3] 污染致死：水 10000 + mineral 250 + heavy_metal 500，速度 8");
            GameItem machine = NewMachine(NewWater(10000, 250, 500), NewSeed(SeedId, 28));
            GrowthEngine engine = new GrowthEngine();
            int cycles = 0;
            HydroTickResult last = new HydroTickResult();
            for (; cycles < 10; cycles++)
            {
                last = engine.Tick(machine);
                MachineState st = MachineJobs.StateOf(machine);
                GrowthState g = st.seed.GetState<GrowthState>();
                if (!g.growing) break;
            }

            MachineState st3 = MachineJobs.StateOf(machine);
            GrowthState g3 = st3.seed.GetState<GrowthState>();
            int produce = CountHarvest(st3, ProduceId);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  实际结果：第 {0} 周期结束 / 健康 {1} / 产物 {2} / 生长中 {3}",
                cycles + 1, g3.health, produce, g3.growing ? "是" : "否"));
            bool ok = !g3.growing && produce == 0;
            AppendVerdict(sb, ok, "预期 约第 3 周期死 / 零产出（比场景 1 早得多）");
        }

        // ── 造真游戏对象 ──

        private static GameItem NewMachine(GameItem water, GameItem seed)
        {
            ItemDefinition def = ItemDirectory.Get("hydroponic");
            GameItem machine = def.Create();
            MachineState st = MachineJobs.EnsureState(machine);

            if (water != null) MachineJobs.TryPut(machine, water);
            if (seed != null) MachineJobs.TryPut(machine, seed);
            return machine;
        }

        private static GameItem NewWater(int waterUl, int mineralUl, int heavyMetalUl)
        {
            ItemDefinition def = ItemDirectory.Get(WaterContainerId);
            GameItem item = def.Create();
            LiquidSystem.Add(item, "water", waterUl);
            if (mineralUl > 0) LiquidSystem.Add(item, "mineral", mineralUl);
            if (heavyMetalUl > 0) LiquidSystem.Add(item, "heavy_metal", heavyMetalUl);
            return item;
        }

        private static GameItem NewSeed(string plantId, int requiredProgress)
        {
            ItemDefinition def = ItemDirectory.Get(plantId);
            GameItem item = def.Create();
            // Create 已按 defId 挂好 GrowthState，这里只按需覆盖夹具的 requiredProgress。
            GrowthState g = item.GetState<GrowthState>();
            if (g != null && requiredProgress > 0) g.requiredProgress = requiredProgress;
            return item;
        }

        // ── 读数 ──

        private static void AppendInitial(StringBuilder sb, GameItem machine)
        {
            MachineState st = MachineJobs.StateOf(machine);
            List<LiquidAmount> c = LiquidSystem.State(st.container).contents;
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  初始：水 {0}µl / 矿 {1}µl / 速度 {2}",
                LiquidMix.AmountUl(c, "water"), LiquidMix.AmountUl(c, "mineral"),
                (MachineJobs.TraitOf(machine) as HydroponicMachineTrait).processingSpeed));
        }

        private static void AppendConcentrationTrace(StringBuilder sb, GameItem machine, int steps)
        {
            // 只算不扣：用一份独立的快照跑前几步浓度，不改真实水槽。
            MachineState st = MachineJobs.StateOf(machine);
            List<LiquidAmount> sim = CloneContents(LiquidSystem.State(st.container).contents);
            sb.Append("  前几步矿浓度：");
            for (int i = 0; i < steps; i++)
            {
                int conc = TrayWaterQuality.Concentration(sim, "mineral");
                sb.Append(conc).Append(" ");
                LiquidAmount mineral = Find(sim, "mineral");
                if (mineral != null)
                    LiquidMix.SetUl(sim, "mineral", mineral.microLiters - 30);
            }
            sb.AppendLine();
        }

        private static List<LiquidAmount> CloneContents(List<LiquidAmount> src)
        {
            var copy = new System.Collections.Generic.List<LiquidAmount>();
            if (src == null) return copy;
            for (int i = 0; i < src.Count; i++)
                if (src[i] != null) copy.Add(src[i].Clone());
            return copy;
        }

        private static LiquidAmount Find(System.Collections.Generic.List<LiquidAmount> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].id == id) return list[i];
            return null;
        }

        private static void AppendCycle(StringBuilder sb, int cycle, GameItem machine, HydroTickResult r)
        {
            MachineState st = MachineJobs.StateOf(machine);
            GrowthState g = st.seed.GetState<GrowthState>();
            int water = LiquidSystem.AmountUlOf(st.container, "water");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  周期{0}: {1} | 进度{2}/{3} 健康{4} 水{5}",
                cycle, r.message, g.progress, g.requiredProgress, g.health, water));
        }

        private static int CountHarvest(MachineState st, string id)
        {
            if (st.harvested == null) return 0;
            int n = 0;
            for (int i = 0; i < st.harvested.Count; i++)
                if (st.harvested[i] == id) n++;
            return n;
        }

        private static void AppendVerdict(StringBuilder sb, bool ok, string detail)
        {
            sb.AppendLine(ok ? "  [OK] 与预期一致" : "  [差异] " + detail);
        }
    }
}
