using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 一种液体在一个容器里的量。只存非零项 —— 这是和原版最大的结构差别之一。
    ///
    /// 原版给每个容器预建 36 个 tag（<c>CURRENT_PART_WATER</c> … 全置 0），
    /// 于是每次求总量都要遍历 36 次字符串字典。用 <c>List</c> 只存非零项，
    /// 求总量是 O(实际组分数)，而且"这一瓶里到底有什么"直接可读，不用反查常量表。
    /// </summary>
    [Serializable]
    public sealed class LiquidAmount
    {
        /// <summary><see cref="LiquidDefinition.id"/>。</summary>
        public string id;

        /// <summary>
        /// 量，单位**微升（µl）**。
        ///
        /// 为什么内部一律用 µl 而不是 ml：1 ml 不够分。一滴管 1ml 要分成十次滴，
        /// 每次剩 100µl；用 ml 存整数就是 0，一滴就没了。原版 <c>capacityInMl * 1000</c>
        /// 同一个理由，只是它没把这个决定说清楚，结果出现了三个同义不同量纲的函数名。
        ///
        /// 上限：单条 int32 → 2 147 483 647 µl ≈ 2147 L。容器容量因此卡在 2 147 483 ml，
        /// 原版也卡在同一个数（<c>WaterHelper.InitLiquidContainerItem</c> 里那段 clamp）。
        /// </summary>
        public int microLiters;

        public LiquidAmount() { }

        public LiquidAmount(string id, int microLiters)
        {
            this.id = id;
            this.microLiters = microLiters;
        }

        public LiquidAmount Clone()
        {
            return new LiquidAmount(id, microLiters);
        }

        public override string ToString()
        {
            return id + ": " + microLiters + "µl";
        }
    }

    /// <summary>
    /// 混合液体的纯算法。**不碰 GameItem、不碰 UI、不碰存档**，所以能在 pstest 里直接跑。
    ///
    /// 对应原游戏 <c>WaterHelper</c> 里那一批数学函数（<c>SplitProportionally</c> /
    /// <c>TransferLiquid</c> / <c>RemoveMl</c> / <c>Remove</c> / <c>GetTotalVolume</c> …），
    /// 但做了三处结构改动：
    ///
    ///  1. **按 id 走，不按下标走。** 原版 <c>SplitProportionally(int[] parts, int amount)</c>
    ///     的入参是"按 Liquid.Liquids 顺序排好的数组"，出参也靠下标对回去。
    ///     只要有人往表中间插一条液体，全库的配比计算就会静默错位 —— 一个有 36 次机会踩的坑。
    ///  2. **单位只有一个。** 原版 <c>GetCurrentCapacity</c> 返回 0~100 的百分比、
    ///     <c>GetCurrentCapacityML</c> 返回 ml、<c>GetCurrentCapacityUL</c> 返回 µl，
    ///     三个名字长得几乎一样但量纲不同。这里全部是 µl，ml 只在显示层换算。
    ///  3. **余数分配可复现。** 原版按"余数降序、原量降序"排，平手时靠数组原来的顺序；
    ///     这里平手再按 id 字典序，同一个输入在任何机器上都是同一个输出。
    /// </summary>
    public static class LiquidMix
    {
        /// <summary>1 ml = 1000 µl。整份代码里唯一的换算常数。</summary>
        public const int UlPerMl = 1000;

        /// <summary>单条 <see cref="LiquidAmount.microLiters"/> 的理论上限（int32）。</summary>
        public const int MaxUl = int.MaxValue;

        // ─────────── 读 ───────────

        /// <summary>总量（µl）。用 long 是为了在"容器被灌爆了"这种异常状态下也不溢出。</summary>
        public static long TotalUl64(List<LiquidAmount> contents)
        {
            if (contents == null) return 0L;

            long total = 0L;
            for (int i = 0; i < contents.Count; i++)
            {
                LiquidAmount a = contents[i];
                if (a != null && a.microLiters > 0) total += a.microLiters;
            }
            return total;
        }

        /// <summary>总量（µl），夹到 int 范围。正常容器永远用不到夹。</summary>
        public static int TotalUl(List<LiquidAmount> contents)
        {
            long total = TotalUl64(contents);
            return total > MaxUl ? MaxUl : (int)total;
        }

        /// <summary>总量（ml），向下取整。tooltip 显示用。</summary>
        public static int TotalMl(List<LiquidAmount> contents)
        {
            return (int)(TotalUl64(contents) / UlPerMl);
        }

        /// <summary>某种液体有多少 µl。没有就是 0。</summary>
        public static int AmountUl(List<LiquidAmount> contents, string id)
        {
            int index = IndexOf(contents, id);
            return index < 0 ? 0 : contents[index].microLiters;
        }

        public static bool IsEmpty(List<LiquidAmount> contents)
        {
            return TotalUl64(contents) <= 0L;
        }

        /// <summary>还能装多少 µl。容量小于已装量时返回 0（不返回负数）。</summary>
        public static int FreeUl(List<LiquidAmount> contents, int capacityUl)
        {
            long free = (long)capacityUl - TotalUl64(contents);
            if (free <= 0L) return 0;
            return free > MaxUl ? MaxUl : (int)free;
        }

        /// <summary>装满了吗。</summary>
        public static bool IsFull(List<LiquidAmount> contents, int capacityUl)
        {
            return TotalUl64(contents) >= capacityUl;
        }

        // ─────────── 写 ───────────

        /// <summary>直接设成某个量。传 0 或负数等于移除这一项（不留 0 值残渣）。</summary>
        public static void SetUl(List<LiquidAmount> contents, string id, int microLiters)
        {
            if (contents == null || string.IsNullOrEmpty(id)) return;

            int index = IndexOf(contents, id);
            if (microLiters <= 0)
            {
                if (index >= 0) contents.RemoveAt(index);
                return;
            }

            if (index >= 0) contents[index].microLiters = microLiters;
            else contents.Add(new LiquidAmount(id, microLiters));
        }

        /// <summary>
        /// 加，受容量限制。返回**实际加进去的量** —— 加了 500 只装得下 120 的话返回 120，
        /// 调用方要拿这个数去扣来源。原版 <c>AddLiquid</c> 是 void，溢出的部分悄悄消失。
        /// </summary>
        public static int AddUl(List<LiquidAmount> contents, string id, int microLiters, int capacityUl)
        {
            if (contents == null || string.IsNullOrEmpty(id) || microLiters <= 0) return 0;

            int free = FreeUl(contents, capacityUl);
            int actual = Math.Min(microLiters, free);
            if (actual <= 0) return 0;

            SetUl(contents, id, AmountUl(contents, id) + actual);
            return actual;
        }

        /// <summary>清空。原版的 <c>EmptyContainer</c>。</summary>
        public static void Clear(List<LiquidAmount> contents)
        {
            if (contents != null) contents.Clear();
        }

        /// <summary>去掉 null 和量 &lt;= 0 的残项。批量改完统一收拾一次。</summary>
        public static void Normalize(List<LiquidAmount> contents)
        {
            if (contents == null) return;

            for (int i = contents.Count - 1; i >= 0; i--)
            {
                if (contents[i] == null || contents[i].microLiters <= 0 || string.IsNullOrEmpty(contents[i].id))
                {
                    contents.RemoveAt(i);
                }
            }
        }

        // ─────────── 按比例分 ───────────

        /// <summary>
        /// 从一份混合液里按**原配比**切出 amountUl，不改动入参。
        ///
        /// 这是整套液体系统的核心。倒一半出去，不是把第一个组分倒空，
        /// 而是每种都按比例少一半 —— 否则倒两次就分层了，玩家会看到"倒出来的和倒出去的不一样"。
        ///
        /// 算法和原版一致：先 floor(量 × 切量 / 总量)，除不尽的零头按
        /// (余数降序, 原量降序, id 升序) 一项补 1 µl。末位那个 id 是原版没有的，
        /// 加它是为了让同一个输入永远产出同一个结果（原版平手时吃数组顺序）。
        /// </summary>
        public static List<LiquidAmount> SplitProportionally(List<LiquidAmount> contents, int amountUl)
        {
            var result = new List<LiquidAmount>();
            if (contents == null || contents.Count == 0 || amountUl <= 0) return result;

            long total = TotalUl64(contents);
            if (total <= 0L) return result;

            // 要的比有的还多（或者正好一样）→ 整份给出去
            if (amountUl >= total)
            {
                for (int i = 0; i < contents.Count; i++)
                {
                    LiquidAmount a = contents[i];
                    if (a != null && a.microLiters > 0) result.Add(a.Clone());
                }
                return result;
            }

            int n = contents.Count;
            int[] parts = new int[n];
            long[] remainders = new long[n];
            long distributed = 0L;

            for (int i = 0; i < n; i++)
            {
                LiquidAmount a = contents[i];
                if (a == null || a.microLiters <= 0) continue;

                long product = (long)a.microLiters * amountUl;
                parts[i] = (int)(product / total);
                remainders[i] = product % total;
                distributed += parts[i];
            }

            // 零头：最多 n-1 µl，一次遍历必定分完
            long left = amountUl - distributed;
            if (left > 0L)
            {
                var order = new List<int>(n);
                for (int i = 0; i < n; i++)
                {
                    if (remainders[i] > 0L) order.Add(i);
                }

                order.Sort(delegate (int x, int y)
                {
                    if (remainders[y] != remainders[x]) return remainders[y].CompareTo(remainders[x]);
                    if (contents[y].microLiters != contents[x].microLiters)
                        return contents[y].microLiters.CompareTo(contents[x].microLiters);
                    return string.CompareOrdinal(contents[x].id, contents[y].id);
                });

                for (int i = 0; i < order.Count && left > 0L; i++)
                {
                    parts[order[i]]++;
                    left--;
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (parts[i] > 0) result.Add(new LiquidAmount(contents[i].id, parts[i]));
            }
            return result;
        }

        /// <summary>
        /// 按比例倒出去 amountUl。返回**实际倒出的量**（不足时等于原有的全部）。
        /// 原版的 <c>Remove</c> / <c>RemoveMl</c> 是同一件事的两份拷贝，只差一个 ×1000。
        /// </summary>
        public static int RemoveUl(List<LiquidAmount> contents, int amountUl)
        {
            if (contents == null || amountUl <= 0) return 0;

            long total = TotalUl64(contents);
            if (total <= 0L) return 0;

            if (amountUl >= total)
            {
                int removedAll = (int)total;
                contents.Clear();
                return removedAll;
            }

            List<LiquidAmount> taken = SplitProportionally(contents, amountUl);
            for (int i = 0; i < taken.Count; i++)
            {
                LiquidAmount t = taken[i];
                SetUl(contents, t.id, AmountUl(contents, t.id) - t.microLiters);
            }
            Normalize(contents);
            return amountUl;
        }

        /// <summary>
        /// 只抽走某**一种**组分，最多 amountUl。返回实际抽走的量。
        ///
        /// 和 <see cref="RemoveUl"/> 的区别：那个按原配比等比扣（倒一半，每种都少一半），
        /// 这个只动点名的那一种 —— 蒸发机抽可挥发组分就是这种动作：
        /// 混合液里酒精被抽走，水原地不动。用等比扣会把水也带走，蒸出来的东西不对。
        /// </summary>
        public static int ExtractUl(List<LiquidAmount> contents, string id, int amountUl)
        {
            if (contents == null || string.IsNullOrEmpty(id) || amountUl <= 0) return 0;

            int have = AmountUl(contents, id);
            if (have <= 0) return 0;

            int take = Math.Min(have, amountUl);
            SetUl(contents, id, have - take);
            Normalize(contents);
            return take;
        }

        /// <summary>
        /// 从 from 倒进 to，受 to 的容量限制。返回**实际转移的量**。
        ///
        /// 原版 <c>WaterHelper.TransferLiquid</c> 有 50 行，其中 40 行是 tag 读写；
        /// 这里只剩三句：能装多少、按比例切、两边各改一次。
        /// </summary>
        public static int Transfer(List<LiquidAmount> from, List<LiquidAmount> to, int toCapacityUl)
        {
            if (from == null || to == null || ReferenceEquals(from, to)) return 0;

            int free = FreeUl(to, toCapacityUl);
            if (free <= 0) return 0;

            long sourceTotal = TotalUl64(from);
            if (sourceTotal <= 0L) return 0;

            int amount = (int)Math.Min((long)free, sourceTotal);
            List<LiquidAmount> moving = SplitProportionally(from, amount);

            // 先算、后写：两边都不依赖写入过程中的中间状态
            for (int i = 0; i < moving.Count; i++)
            {
                LiquidAmount m = moving[i];
                SetUl(to, m.id, AmountUl(to, m.id) + m.microLiters);
                SetUl(from, m.id, AmountUl(from, m.id) - m.microLiters);
            }
            Normalize(from);
            Normalize(to);
            return amount;
        }

        // ─────────── 表现 ───────────

        /// <summary>
        /// 按 (量 × 颜色权重) 加权平均出一道颜色。渲染液体层时用。
        ///
        /// 权重不能省：<c>wine_extract</c> 的权重是 150，<c>heavy_metal</c> 是 4 ——
        /// 不乘权重的话，1ml 红酒滴进 1L 水里，混出来的颜色几乎和纯水一样，看着像没倒。
        /// </summary>
        public static Color32 BlendColor(List<LiquidAmount> contents)
        {
            if (contents == null) return new Color32(0, 0, 0, 0);

            float r = 0f, g = 0f, b = 0f, weight = 0f;

            for (int i = 0; i < contents.Count; i++)
            {
                LiquidAmount a = contents[i];
                if (a == null || a.microLiters <= 0) continue;

                LiquidDefinition def = LiquidDirectory.Get(a.id);
                if (def == null) continue;

                float k = (float)a.microLiters * Mathf.Max(1, def.colorWeight);
                r += (def.color.r / 255f) * k;
                g += (def.color.g / 255f) * k;
                b += (def.color.b / 255f) * k;
                weight += k;
            }

            if (weight <= 0f) return new Color32(0, 0, 0, 0);

            return new Color32(
                (byte)Mathf.RoundToInt(Mathf.Clamp01(r / weight) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(g / weight) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(b / weight) * 255f),
                255);
        }

        // ─────────── 内部 ───────────

        private static int IndexOf(List<LiquidAmount> contents, string id)
        {
            if (contents == null || string.IsNullOrEmpty(id)) return -1;

            for (int i = 0; i < contents.Count; i++)
            {
                LiquidAmount a = contents[i];
                if (a != null && string.Equals(a.id, id, StringComparison.Ordinal)) return i;
            }
            return -1;
        }
    }
}
