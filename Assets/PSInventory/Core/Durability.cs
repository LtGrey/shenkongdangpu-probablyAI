using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 耐久的读写入口。对应原版 <c>DurabilityHelper</c>（一个 static class，一堆 tag 读写）。
    ///
    /// 原版是 <c>gameItem.ModifyTag("DURABILITY_TAG", s =&gt; s.SetInt(x))</c> 满天飞，
    /// 这里收成一个地方：谁要扣耐久都调 <see cref="Change"/>，别自己去动 state。
    ///
    /// ── 没搬过来的两件事 ──
    /// 1. <b>价格修正</b>（<c>GetValueModifier</c>）：原版按 <c>-(100 - cur*100/max)/2 - …</c>
    ///    把耐久折成一个百分比乘数，接进 <c>ComposeStagedValue</c> 那套多层乘数里。
    ///    我们的定价还是 <c>unitBaseValue</c> 一个整数、没有乘数层，硬塞进来会算出一堆
    ///    没人用的浮点。等估价系统（market / innate / finalFactor）落地再补。
    /// 2. <b>真假两套耐久</b>：见 <see cref="DurabilityState"/> 的注释 —— 那是骗顾客用的，
    ///    验货玩法还没做，所以只维护真实值。
    /// </summary>
    public static class Durability
    {
        /// <summary>取状态，没有就是 null（= 这件东西不吃磨损）。只读路径用它。</summary>
        public static DurabilityState State(GameItem item)
        {
            return item != null ? item.GetState<DurabilityState>() : null;
        }

        /// <summary>
        /// 建状态（满值）。已经有的原样返回 —— 重复调用不会把一块旧布修好，
        /// 也不会把一块用了一半的电池充满。
        ///
        /// 满值有两个来源，取先命中的那个：
        ///   · <see cref="FilterTrait.maxDurability"/> —— 滤材的耐久；
        ///   · <see cref="PowerCellTrait.maxCharge"/>   —— 电池的电量。
        /// 两个都没有、或者满值 ≤ 0，就不建（返回 null）：这类物品不该有这条读数。
        ///
        /// 为什么不给电池单开一个状态类型：见 <see cref="PowerCell"/> 的类注释 ——
        /// 字段形状一样，分开只会得到第二份一模一样的夹取 / 判活代码。
        /// </summary>
        public static DurabilityState EnsureState(GameItem item)
        {
            DurabilityState s = State(item);
            if (s != null) return s;
            if (item == null) return null;

            int max = MaxValueOf(item);
            if (max <= 0) return null;

            s = item.GetOrCreateState<DurabilityState>();
            s.max = max;
            s.current = max;
            return s;
        }

        /// <summary>这件物品的满值是多少（0 = 它没有这条读数）。</summary>
        public static int MaxValueOf(GameItem item)
        {
            if (item == null) return 0;

            FilterTrait filter = FilterTrait.Of(item);
            if (filter != null && filter.maxDurability > 0) return filter.maxDurability;

            PowerCellTrait cell = PowerCellTrait.Of(item);
            if (cell != null && cell.maxCharge > 0) return cell.maxCharge;

            return 0;
        }

        /// <summary>剩余耐久。没有状态就是 0 —— 一件不吃磨损的东西"剩多少"没有意义，按 0 处理，
        /// 调用方一律用 <see cref="IsAlive"/> 判活，别直接比这个数。</summary>
        public static int Get(GameItem item)
        {
            DurabilityState s = State(item);
            return s != null ? s.current : 0;
        }

        /// <summary>满耐久。没有状态就是 0。</summary>
        public static int Max(GameItem item)
        {
            DurabilityState s = State(item);
            return s != null ? s.max : 0;
        }

        /// <summary>
        /// 还有没有耐久可用。**这是"这件东西还能不能干活"的唯一判据** ——
        /// 原版 <c>HandleFilter</c> 就是先拿它判，等级 0 直接原样放行（滤芯废了就当没有）。
        /// </summary>
        public static bool IsAlive(GameItem item)
        {
            DurabilityState s = State(item);
            return s != null && s.current > 0;
        }

        /// <summary>
        /// 加减耐久（负数=磨损）。返回**实际变化量**，已经夹到 [0, max]。
        ///
        /// 返回实际值而不是 void：磨一块只剩 1 点的布、想扣 2 点时，调用方需要知道
        /// "只磨掉了 1 点"，否则会以为又扣了 2 点。
        /// </summary>
        public static int Change(GameItem item, int amount)
        {
            DurabilityState s = State(item);
            if (s == null || amount == 0) return 0;

            int before = s.current;
            int after = before + amount;
            if (after < 0) after = 0;
            if (after > s.max) after = s.max;

            s.current = after;
            return after - before;
        }

        /// <summary>直接设剩余值（夹到 [0, max]）。修理、读档回填用。</summary>
        public static void Set(GameItem item, int value)
        {
            DurabilityState s = State(item);
            if (s == null) return;

            if (value < 0) value = 0;
            if (value > s.max) value = s.max;
            s.current = value;
        }

        /// <summary>修满。返回补了多少点。</summary>
        public static int Repair(GameItem item)
        {
            DurabilityState s = State(item);
            if (s == null) return 0;

            int before = s.current;
            s.current = s.max;
            return s.max - before;
        }
    }
}
