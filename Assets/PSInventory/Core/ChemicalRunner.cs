using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 化学反应的心跳：每满 1 秒，把所有容器里的反应跑一遍。
    ///
    /// ── 为什么是"扫容器"而不是"加热器调反应" ──
    /// 原版就是这么做的：每个液体容器在创建时挂一个 <c>onOneSecondItemFunc</c>（降温 + 反应），
    /// 加热器只是往容器上写温度、打一个 HEATING_TAG 让降温让路，反应由容器自己的 tick 跑。
    /// 我们照这个分工：加热器 <see cref="MachineJobs.TickHeater"/> 只管升温，
    /// 本类每秒扫一遍容器跑 <see cref="ChemicalReactions.Tick"/>。于是"端走一瓶 60°C 的热水，
    /// 它继续在背包里萃取"这种事自然成立 —— 反应跟着容器，不跟着机器。
    ///
    /// 和 <see cref="MachineRunner"/> 同构：扫描式，正确性不依赖调用方记得注册/注销。
    ///
    /// ── 频率 ──
    /// 原版是 1 秒一次（onOneSecondItemFunc）。这里按秒累积，掉帧只会让这一跳晚来，
    /// 不会一帧补好几跳。当前只搬了 3 条加热反应，1 秒一次足够。
    /// </summary>
    public sealed class ChemicalRunner
    {
        private readonly List<GameItem> containers = new List<GameItem>();
        private readonly List<GameInventory> pending = new List<GameInventory>();
        private float accum;

        /// <summary>这一秒跑出了几次反应（面板/调试用）。</summary>
        public int lastReactionCount { get; private set; }

        /// <summary>
        /// 每帧调。累计满 1 秒才扫一遍。返回这一跳发生反应的条数。
        /// </summary>
        public int Tick(IEnumerable<GameInventory> roots, float deltaTime)
        {
            lastReactionCount = 0;
            if (deltaTime <= 0f) return 0;

            accum += deltaTime;
            if (accum < 1f) return 0;
            accum -= 1f;

            Collect(roots);

#if UNITY_EDITOR
            Diagnose();
#endif

            for (int i = 0; i < containers.Count; i++)
            {
                // 先降温、再反应 —— 原版 onOneSecondItemFunc 就是这个顺序
                // （HandleAmbientTempDrop → HandleTemperatureReaction）。
                // 反过来的话，这一秒的反应用的是"上一秒的温度"：烧过头那条会晚一秒才触发。
                ChemicalReactions.CoolTowardAmbient(containers[i]);
                lastReactionCount += ChemicalReactions.Tick(containers[i]);
            }
            return lastReactionCount;
        }

#if UNITY_EDITOR
        private readonly Dictionary<GameItem, float> lastTemps = new Dictionary<GameItem, float>();

        /// <summary>
        /// 兜底诊断：只在"该凉却没凉"的时候说话 —— 火关着、温度还在常温以上、
        /// 这一秒却一点没动。正常降温时它一声不响（Console 干净），真卡住了才报一行。
        ///
        /// 加它是因为"停火不降温"这类问题，数据层的测试永远是通的（根节点都是自己造的），
        /// 只有游戏里的真实扫描路径才可能漏。查完可以整块删掉，删了不影响任何行为。
        /// </summary>
        private void Diagnose()
        {
            if (lastTemps.Count > 256) lastTemps.Clear();   // 容器被销毁后不清理，兜个上限

            for (int i = 0; i < containers.Count; i++)
            {
                GameItem c = containers[i];
                if (c == null) continue;

                float temp = LiquidSystem.TemperatureOf(c);
                bool heating = LiquidSystem.IsHeating(c);

                float prev;
                bool had = lastTemps.TryGetValue(c, out prev);
                lastTemps[c] = temp;

                if (had && !heating && temp > LiquidContainerState.RoomTempC + 1f
                    && UnityEngine.Mathf.Abs(temp - prev) < 0.01f)
                {
                    UnityEngine.Debug.LogWarning("[降温] " + c.defId + " 卡在 "
                        + temp.ToString("0.#") + "°C（体积 " + LiquidSystem.TotalUl(c) + "µl）");
                }
            }
        }
#endif

        private void Collect(IEnumerable<GameInventory> roots)
        {
            containers.Clear();
            pending.Clear();

            if (roots != null)
            {
                foreach (GameInventory root in roots)
                {
                    if (root != null) pending.Add(root);
                }
            }

            // 背包里的背包也要钻进去 —— 容器可能被收在箱子里（和 MachineRunner 一致）。
            for (int i = 0; i < pending.Count; i++)
            {
                GameInventory inventory = pending[i];
                if (inventory == null) continue;

                List<GameItem> items = inventory.childItems;
                for (int j = 0; j < items.Count; j++)
                {
                    GameItem item = items[j];
                    if (item == null) continue;

                    if (LiquidSystem.IsContainer(item)) containers.Add(item);
                    if (item.innerInventory != null) pending.Add(item.innerInventory);

                    // 机器槽里的容器不在货舱树里（槽是 GameSlotInventory，Park 在机器节点上）。
                    // 加热器烧的那瓶水就在 containerSlot 里 —— 不钻进来，反应永远碰不到它。
                    MachineState st = MachineJobs.StateOf(item);
                    if (st != null)
                    {
                        foreach (GameInventory slot in st.slots)
                        {
                            if (slot != null) pending.Add(slot);
                        }
                    }
                }
            }
        }

        /// <summary>当前扫到的液体容器数。调试 / 测试用。</summary>
        public int containerCount { get { return containers.Count; } }
    }
}
