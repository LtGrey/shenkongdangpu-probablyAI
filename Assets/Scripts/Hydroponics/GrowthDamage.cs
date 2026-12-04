namespace PSInventory.Core
{
    /// <summary>
    /// 健康掉血的<b>归因账本</b>。一个周期结算完，各来源各扣了多少，记在这里。
    ///
    /// ── 为什么要有这个 ──
    /// 补完水质判读（<see cref="WaterPurity"/> / tooltip）之后，还剩最后一个说不清的地方：
    /// 面板上的健康百分比在掉，但<b>为什么掉</b>没有出处。可能是矿物浓度掉出了窗口，
    /// 也可能是水里长了微生物，还可能是水被抽干了 —— 三种情况面板长得一模一样。
    /// 玩家唯一的对策是"把水倒掉换一瓶"，而那既贵又可能白换。
    ///
    /// 所以这里不改任何规则，只记账：伤害照旧照原版算，算完顺手记一笔它是从哪来的。
    ///
    /// ── 为什么是定长数组而不是字典 ──
    /// 下标固定、数量封顶 9（1 缺水 + 2 矿物 + 6 污染物），查表比哈希快，也不分配。
    /// 这个结构每周期被写 8 次 × 9 个桶 —— 用字典会在花期里持续给 GC 添垃圾。
    ///
    /// ── 一个刻意的合并 ──
    /// 水被抽干时，浓度会算成"爆表"，于是矿物判成过量、六种污染物全按最高档扣血 ——
    /// 数值上这是对的（原版就这样），但显示成"-50 矿过量 + 3840 污染"纯属误导：
    /// 玩家该做的是加水，不是去稀释矿物。所以 <see cref="NoWater"/> 之外的桶在有旱情时
    /// 一律不记，全部并到"缺水"上。<b>只改标签，不改数值。</b>
    /// </summary>
    public static class GrowthDamage
    {
        /// <summary>水槽里没有水。所有伤害都归到这一桶（见类注释的"刻意的合并"）。</summary>
        public const int NoWater = 0;

        /// <summary>矿物浓度低于窗口下限。</summary>
        public const int MineralLow = 1;

        /// <summary>矿物浓度高于窗口上限。</summary>
        public const int MineralHigh = 2;

        /// <summary>
        /// 六种污染物从这里开始，顺序与 <c>GrowthEngine.Contaminants</c> <b>严格一致</b>：
        /// heavy_metal / chemical_contaminant / microbe / organic_waste / acid / base。
        /// 顺序错了不会崩，只会让面板指着微生物说"重金属"—— 所以那份数组上加了一行注释互指。
        /// </summary>
        public const int ContaminantBase = 3;

        /// <summary>桶数量。</summary>
        public const int Count = ContaminantBase + 6;

        private static readonly string[] Names =
        {
            "缺水",
            "缺矿",
            "矿过量",
            "重金属",
            "化学污染",
            "微生物",
            "有机废物",
            "酸蚀",
            "碱蚀",
        };

        /// <summary>账本。数组长度恒为 <see cref="Count"/>。</summary>
        public static int[] NewLedger()
        {
            return new int[Count];
        }

        /// <summary>把 <paramref name="growth"/> 的账本清零（每周期开头调一次）。</summary>
        public static void Clear(GrowthState growth)
        {
            if (growth == null) return;
            if (growth.cycleDamage == null || growth.cycleDamage.Length != Count)
            {
                growth.cycleDamage = NewLedger();
                return;
            }
            for (int i = 0; i < Count; i++) growth.cycleDamage[i] = 0;
        }

        /// <summary>记一笔。<paramref name="amount"/> 传正数（伤害量），不要传负。</summary>
        public static void Add(GrowthState growth, int source, int amount)
        {
            if (growth == null || amount <= 0) return;
            if (source < 0 || source >= Count) return;

            if (growth.cycleDamage == null || growth.cycleDamage.Length != Count)
                growth.cycleDamage = NewLedger();

            growth.cycleDamage[source] += amount;
        }

        /// <summary>本周期一共掉了多少血。</summary>
        public static int Total(int[] ledger)
        {
            if (ledger == null) return 0;
            int sum = 0;
            for (int i = 0; i < ledger.Length && i < Count; i++) sum += ledger[i];
            return sum;
        }

        /// <summary>
        /// 拼成一句人话：「缺矿 500 · 微生物 160」。
        /// 只列非零项，按伤害从大到小 —— 最大的那个才是玩家该去处理的。
        /// </summary>
        public static string Describe(int[] ledger)
        {
            return DescribeTop(ledger, 3);
        }

        /// <summary>按伤害从大到小列出前 <paramref name="max"/> 项。</summary>
        private static string DescribeTop(int[] ledger, int max)
        {
            if (ledger == null) return string.Empty;

            string result = string.Empty;
            int usedMask = 0;
            int n = ledger.Length < Count ? ledger.Length : Count;

            for (int shown = 0; shown < max; shown++)
            {
                int best = -1;
                int bestValue = 0;

                for (int i = 0; i < n; i++)
                {
                    if (ledger[i] <= 0) continue;
                    if ((usedMask & (1 << i)) != 0) continue;
                    if (ledger[i] > bestValue) { bestValue = ledger[i]; best = i; }
                }

                if (best < 0) break;

                usedMask |= 1 << best;
                if (result.Length > 0) result += " · ";
                result += Names[best] + " " + bestValue;
            }

            return result;
        }

        /// <summary>某个桶的名字（调试 / 测试用）。</summary>
        public static string NameOf(int source)
        {
            return source >= 0 && source < Count ? Names[source] : "未知";
        }
    }
}
