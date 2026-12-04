using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 机器的心跳：每帧把已打开容器里的机器找出来，一台推一格。
    ///
    /// 为什么是"扫容器"而不是"机器自己注册进一个列表"：
    /// 注册式要求每个入口都记得注销 —— 物品被拖走、合堆、销毁、窗口关闭，
    /// 漏一处就留下一个悬空引用，然后某台不存在的机器继续吃时间。
    /// 扫描虽然每帧都要走一遍，但它的正确性不依赖任何调用方的自觉：
    /// 不在容器里的机器就是不跑（这本来也是对的行为 —— 收进背包的机器不该空转）。
    ///
    /// 代价是每帧一次小遍历。现在的规模是两个窗口、几十件东西，可以忽略；
    /// 等到容器上百个再换成"进容器时登记 + onSlotRemove 注销"，那时才值得付那份复杂度。
    /// </summary>
    public sealed class MachineRunner
    {
        private readonly List<GameItem> machines = new List<GameItem>();
        private readonly List<GameInventory> pending = new List<GameInventory>();

        /// <summary>这一帧跑完了几台机器的周期（面板靠它决定要刷新）。</summary>
        public int lastCycleCount { get; private set; }

        public int Tick(IEnumerable<GameInventory> roots, float deltaTime)
        {
            lastCycleCount = 0;
            if (deltaTime <= 0f) return 0;

            Collect(roots);

            for (int i = 0; i < machines.Count; i++)
            {
                if (MachineJobs.Tick(machines[i], deltaTime)) lastCycleCount++;
            }
            return lastCycleCount;
        }

        /// <summary>
        /// 把时间往前拨一个周期：所有<b>正在跑</b>的周期机器各结算一次。
        ///
        /// 和 <see cref="Tick"/> 的区别是"谁决定这一周期该发生"：
        /// Tick 是按秒攒进度攒满才跑，这里是不管进度、直接算一次时间跨过去了。
        /// 后者是「下一个周期」那个按钮用的 —— 玩家按它，意思就是"别等了，过一天"。
        ///
        /// 三条规矩：
        ///   · <b>只动 running 的机器</b>。停着的机器跳一天还是停着，凭空产出一批东西
        ///     会让"开始/停止"这个动作变得没有意义。
        ///   · <b>加热器不动</b>。它不是周期作业（见 <see cref="MachineJobs.TickHeater"/>）：
        ///     跳过一天不等于把水烧了一天，温度是连续的，没有"拨一格"这种东西。
        ///   · <b>出错就停</b>。BlockedReason 不为空就地 Stop，和 Tick 的行为一致 ——
        ///     不能让一台"容器被拖走了"的机器在跳天时凭空结算。
        ///
        /// 返回值是"这一跳里有几台机器真产出了东西"，用来给玩家一句回话。
        /// </summary>
        public int AdvanceOneCycle(IEnumerable<GameInventory> roots)
        {
            Collect(roots);

            int produced = 0;
            for (int i = 0; i < machines.Count; i++)
            {
                GameItem machine = machines[i];
                if (machine == null) continue;

                MachineTrait trait = MachineJobs.TraitOf(machine);
                if (trait == null || trait.kind == MachineKind.Heater) continue;

                MachineState st = MachineJobs.StateOf(machine);
                if (st == null || !st.running) continue;

                if (MachineJobs.BlockedReason(machine) != null)
                {
                    MachineJobs.Stop(machine);
                    continue;
                }

                int made;
                bool finished = false;

                // DNA 操作台现在是一按即结算（见 MachineJobs.TryStart），正常不会带着
                // running = true 走到这里。这条分支只剩一个用途：老存档里留着的半截操作 ——
                // 以前要跑 20 + 4×复杂度 个周期，读档时可能正停在半路。
                // 对它"跳一格"等于没跳，所以一口气推到底（RunCycle 现在一次就结算完，
                // 循环第一圈就 break）。上限只是防配置错误把这里变成死循环。
                if (trait.kind == MachineKind.DnaManipulator)
                {
                    made = 0;
                    int guard = 0;
                    while (guard < 1000)
                    {
                        st.progress = 0f;
                        made = MachineJobs.RunCycle(machine);
                        guard++;
                        if (made <= 0) { finished = true; break; }
                    }
                }
                else
                {
                    made = MachineJobs.RunCycle(machine);
                    // 时间已经跨过去了，进度不该留着上一周期的零头 —— 这是"按天"不是"按秒"。
                    st.progress = 0f;
                }

                if (made > 0) produced++;
                else
                {
                    MachineJobs.Stop(machine);   // 料干了 / 瓶子满了，和 Tick 一样收工
                    // 操作台"做完了"和"做不下去了"都返回 0，但前者是这一跳真出了结果
                    // （基因改了 / 盘写了），不该被当成空转。
                    if (finished) produced++;
                }
            }

            lastCycleCount = produced;
            return produced;
        }

        private void Collect(IEnumerable<GameInventory> roots)
        {
            machines.Clear();
            pending.Clear();

            if (roots != null)
            {
                foreach (GameInventory root in roots)
                {
                    if (root != null) pending.Add(root);
                }
            }

            // 背包里的背包也要钻进去 —— 机器可能被收在箱子里
            for (int i = 0; i < pending.Count; i++)
            {
                GameInventory inventory = pending[i];
                if (inventory == null) continue;

                List<GameItem> items = inventory.childItems;
                for (int j = 0; j < items.Count; j++)
                {
                    GameItem item = items[j];
                    if (item == null) continue;

                    if (MachineJobs.IsMachine(item)) machines.Add(item);
                    if (item.innerInventory != null) pending.Add(item.innerInventory);
                }
            }
        }

        /// <summary>当前扫到的机器数。调试 / 测试用。</summary>
        public int machineCount { get { return machines.Count; } }
    }
}
