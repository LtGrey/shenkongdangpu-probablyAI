using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>化验单上的一行。</summary>
    public struct AnalysisRow
    {
        /// <summary>液体 id（存档 / 反应表用的那个）。</summary>
        public string id;

        /// <summary>显示名。</summary>
        public string name;

        /// <summary>含量（µl）。</summary>
        public int microLiters;

        /// <summary>占这瓶总量的比例，0~1。</summary>
        public float percent;

        /// <summary>
        /// 是不是有毒（<see cref="LiquidDefinition.isToxic"/>）。
        ///
        /// **读数窗口不显示它** —— 用户明确要求不做毒性提醒（"这瓶能不能喝"由玩家自己判断）。
        /// 留着是因为它是定义上的事实，将来"喝一口/注射"那条线要拿它算后果；
        /// 谁要再把它画到界面上，得先想清楚为什么。
        /// </summary>
        public bool toxic;
    }

    /// <summary>
    /// 把一瓶液体的内容读成一张排好序的化验单。
    ///
    /// **为什么要单独一个类**：这是"看穿成分"的唯一入口。tooltip 里只给容量
    /// （<see cref="LiquidSection"/>），想要知道瓶里到底有什么，必须拿容器去
    /// 检测探针（<see cref="ProbeTrait"/>）上验一次，结果画在 <see cref="AnalysisWindow"/> 里。
    /// 所以这段读法既是那张读数单的数据源，
    /// 也是"玩家能知道多少"的边界 —— 它不该散在 UI 代码里，否则下一个界面
    /// 顺手把成分列出来，这条边界就漏了。
    ///
    /// 纯函数：不动容器、不改 contents，只读出一份新表（原版那套 <c>SplitProportionally</c>
    /// 式的"边读边改"在这里一次都不需要）。
    /// </summary>
    public static class LiquidAnalysis
    {
        /// <summary>
        /// 读一瓶液体的成分，按含量从多到少排。非容器 / 空瓶返回空表（不是 null）。
        ///
        /// 排序是为了让"主成分"永远在第一行 —— 一瓶水里溶了七八种微量元素时，
        /// 玩家第一眼要看的不是字典序，而是"这主要是啥"。
        /// </summary>
        public static List<AnalysisRow> Read(GameItem container)
        {
            var rows = new List<AnalysisRow>();
            if (!LiquidSystem.IsContainer(container)) return rows;

            LiquidContainerState state = LiquidSystem.State(container);
            if (state == null || state.contents.Count == 0) return rows;

            int total = LiquidSystem.TotalUl(container);

            for (int i = 0; i < state.contents.Count; i++)
            {
                LiquidAmount a = state.contents[i];
                if (a == null || a.microLiters <= 0) continue;

                LiquidDefinition def = LiquidDirectory.Get(a.id);
                if (def == null) continue;

                rows.Add(new AnalysisRow
                {
                    id = a.id,
                    name = def.displayName,
                    microLiters = a.microLiters,
                    percent = total > 0 ? a.microLiters / (float)total : 0f,
                    toxic = def.isToxic,
                });
            }

            // 稳定降序：量相同就保持 contents 里的原顺序（List.Sort 不是稳定排序，
            // 所以相等时显式比较索引，免得同一瓶液体两次打开时行序会跳）。
            var order = new List<int>(rows.Count);
            for (int i = 0; i < rows.Count; i++) order.Add(i);
            order.Sort(delegate (int x, int y)
            {
                int cmp = rows[y].microLiters.CompareTo(rows[x].microLiters);
                return cmp != 0 ? cmp : x.CompareTo(y);
            });

            var sorted = new List<AnalysisRow>(rows.Count);
            for (int i = 0; i < order.Count; i++) sorted.Add(rows[order[i]]);
            return sorted;
        }

        /// <summary>这瓶液体里有没有毒。没有容器 / 空瓶返回 false。</summary>
        public static bool IsToxic(List<AnalysisRow> rows)
        {
            if (rows == null) return false;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].toxic) return true;
            }
            return false;
        }

        /// <summary>µl → "12.5" 这样的毫升级字符串。整数就不带小数点。</summary>
        public static string Ml(int microLiters)
        {
            float ml = microLiters / (float)LiquidMix.UlPerMl;
            return ml >= 10f ? ml.ToString("F0") : ml.ToString("0.#");
        }

        /// <summary>
        /// 容器的读数：<c>25/750ml</c>，当前 / 容量，单位写在末尾一次。
        ///
        /// 三件事说清楚它为什么长这样：
        ///  · **当前/容量**，不是一个数 —— 配比时玩家要的是"还能加多少"，光给 25 没用；
        ///  · **单位只写一次**放末尾。写两次（25ml/750ml）在 tooltip 一行里没有问题，
        ///    但配上"容量 空，满 2000 ml"那种旧写法会显得啰嗦，统一成这一种更好读；
        ///  · **不换升**。2000ml 就写 2000，不写 2L —— 这一行是读数不是标语，
        ///    而且换了单位以后小数位会吃掉精度（1.3/2L 到底是多少）。
        ///
        /// 空瓶也写 <c>0/750ml</c>：那个分母是"这瓶能装多少"，玩家挑容器时最要紧的信息，
        /// 不该非得倒点东西进去才看得见。只有压根装不了液体的东西（容量 0）才返回空串。
        /// </summary>
        public static string Gauge(int currentMl, int capacityMl)
        {
            if (capacityMl <= 0) return string.Empty;
            if (currentMl < 0) currentMl = 0;
            return currentMl + "/" + capacityMl + "ml";
        }
    }
}
