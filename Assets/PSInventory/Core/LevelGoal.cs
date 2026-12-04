using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 关卡的「阈值」判定：这一关要的那件东西，现在在不在场上。
    ///
    /// ── 为什么阈值就是一个物品 id ──
    /// 手册上讲清楚的东西只有一件：**做出来的是什么东西**。纯度分级没做（7 级分级缺数据）、
    /// 产量取决于玩家投多少料、时间也不计分。能判的只有"在不在"。
    /// 与其编一个"纯度 ≥ 60% 算过"然后拿假数据算，不如只判这一条 ——
    /// 判据少，但它说的每句话都成立。
    ///
    /// ── 为什么要扫"全场"而不是只看产出格 ──
    /// 产物可能被玩家从成型机的产出格里拖出来、放进背包、塞进另一台机器。
    /// 只看产出格的话，玩家一拿走，进度条就"退回未完成" —— 那看起来像 bug。
    /// 所以这里扫全场：背包、背包里的背包、以及每台机器身上所有的槽。
    ///
    /// 扫的时候不去重（同一件东西只可能在一条链上），但**必须防环**：
    /// 背包可以装背包，万一有谁把 A 装进 B、B 装进 A，不设防就是死循环。
    /// </summary>
    public static class LevelGoal
    {
        /// <summary>扫描深度上限。防环，也顺手挡住"背包套娃"那种病态结构。</summary>
        private const int MaxDepth = 8;

        /// <summary>场上有没有这件东西。</summary>
        public static bool IsReached(string itemId, IEnumerable<GameInventory> roots)
        {
            return CountOf(itemId, roots) > 0;
        }

        /// <summary>
        /// 场上有几件。<paramref name="itemId"/> 为空时返回 0（= 这一关没有阈值）。
        ///
        /// 数的是<b>堆叠后的件数</b>：一件 unitCount=3 的算 3 个。
        /// 现在阈值都是"做出 1 个"，数几个不影响判定，但将来要"做出 5 片"时这里是对的。
        /// </summary>
        public static int CountOf(string itemId, IEnumerable<GameInventory> roots)
        {
            if (string.IsNullOrEmpty(itemId) || roots == null) return 0;

            int count = 0;
            var queue = new List<GameInventory>();
            var seen = new HashSet<GameInventory>();

            foreach (GameInventory root in roots)
            {
                if (root != null && seen.Add(root)) queue.Add(root);
            }

            for (int i = 0; i < queue.Count; i++)
            {
                GameInventory inventory = queue[i];
                List<GameItem> items = inventory.childItems;
                if (items == null) continue;

                for (int j = 0; j < items.Count; j++)
                {
                    GameItem item = items[j];
                    if (item == null) continue;

                    if (item.defId == itemId) count += item.unitCount > 0 ? item.unitCount : 1;

                    // 背包类物品：里面还能有东西
                    if (item.innerInventory != null && seen.Add(item.innerInventory))
                        queue.Add(item.innerInventory);

                    // 机器：进料 / 容器 / 馏出 / 电池 / 产出格全是槽，产物很可能就躺在产出格里。
                    // 用 MachineJobs.StateOf（只读、不建状态）—— 这里每 0.4 秒扫一次，
                    // 用 EnsureState 会在玩家还没碰过的机器身上长出五个空槽。
                    MachineState st = MachineJobs.StateOf(item);
                    if (st == null) continue;

                    foreach (GameInventory slot in st.slots)
                    {
                        if (slot != null && seen.Add(slot)) queue.Add(slot);
                    }
                }
            }

            return count;
        }

        /// <summary>
        /// 一关的阈值文案。没有目标时返回 null（HUD 据此不画那一行）。
        /// 优先用关卡上写的人话，没写就按目标物品名拼一句。
        /// </summary>
        public static string Describe(LevelDefinition level)
        {
            if (level == null || string.IsNullOrEmpty(level.goalItemId)) return null;

            if (!string.IsNullOrEmpty(level.goalText)) return level.goalText;

            ItemDefinition def = ItemDirectory.Get(level.goalItemId);
            string name = def != null && !string.IsNullOrEmpty(def.displayName) ? def.displayName : level.goalItemId;
            return "做出 1 份" + name;
        }
    }
}
