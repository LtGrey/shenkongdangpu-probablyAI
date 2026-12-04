using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 剩余耐久。挂在"会磨损的东西"上，每件一份。
    ///
    /// 对应原版 <c>DurabilityHelper</c> 的四条 tag：
    ///   <c>DURABILITY_TAG</c>（真实剩余）、<c>DURABILITY_FAKE_TAG</c>（标称剩余）、
    ///   <c>MAX_DURABILITY_TAG</c>（满值）、<c>DEFAULT_DURABILITY_TAG</c>（出厂满值，用于算折价）。
    ///
    /// ── 原版为什么有"真实"和"标称"两套 ──
    /// 因为《深空当铺》是当铺买卖：卖家拿一块用了八成的滤布来，标签上写着九成新，
    /// 买家不验货就按九成付钱。玩家用成分探针一类的手段 <c>ExposeFeature()</c> 之后，
    /// tooltip 才从 fake 切到 real（见 <c>DurabilityHelper.GetExposeDialog</c>）。
    /// 这是整条"估价—验货—讨价还价"玩法的一环。
    ///
    /// 我们这套还没做：估价、验货、讨价都还没有。所以这里<b>只存一套真实值</b>。
    /// 不是把原版简化着抄，是刻意不存一个没人读、反而会被误信的数字 ——
    /// 等估价系统落地，再加 <c>fakeDurability</c> 字段，那时它才有消费方。
    ///
    /// ── 为什么它不是 ItemTrait ──
    /// Trait 是定义级只读（"这块布出厂满耐久 1000"），State 是实例级可变（"这块还剩 380"）。
    /// 满值在 <see cref="FilterTrait.maxDurability"/>，剩余值在这里。
    /// </summary>
    [Serializable]
    public sealed class DurabilityState : ItemState
    {
        /// <summary>剩余耐久。不变量：0 ≤ current ≤ max。</summary>
        public int current;

        /// <summary>
        /// 满值。从 <see cref="FilterTrait.maxDurability"/> 拷下来，之后跟着实例走。
        ///
        /// 为什么不在读的时候现查 trait：原版耐久可以被打磨/改装拉高（max 是可变的），
        /// 而且同一件物品的定义将来可能被热改 —— 那一刻在用的那件该保住自己出厂时的满值。
        /// </summary>
        public int max;

        /// <summary>0 ≤ ratio ≤ 1。tooltip 画进度条用。</summary>
        public float ratio
        {
            get { return max <= 0 ? 0f : Math.Min(1f, (float)current / max); }
        }

        /// <summary>用光了。滤材用光 = 滤不动了（原版 HandleFilter 里 realDurability == 0 直接原样放过去）。</summary>
        public bool isBroken { get { return current <= 0; } }

        public override ItemState Clone()
        {
            var copy = new DurabilityState();
            copy.current = current;
            copy.max = max;
            return copy;
        }

        public override string ToString()
        {
            return "耐久 " + current + " / " + max;
        }
    }
}
