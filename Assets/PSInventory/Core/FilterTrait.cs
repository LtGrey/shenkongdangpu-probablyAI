using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 滤材：能把液体里的大颗粒拦下来。
    ///
    /// 对应原版 <c>AmenitiesItemDirectory.KottonFabric</c>：
    /// <code>
    /// gameItem.SetGameItemType("MATERIAL");
    /// gameItem.SetGameItemType("FILTER");
    /// gameItem.unitValue = 65L;
    /// gameItem.ModifyTag("FILTER_SIZE_TAG", s => s.Enable().SetInt(150));
    /// DurabilityHelper.InitItemWithDurability(gameItem, 1000);
    /// gameItem.EnableTag("WATER_FILTER");
    /// </code>
    /// 也就是说原版「韧棉织物」本身就是一块<b>滤材</b>，不是普通布料 —— 手册里那三步
    /// 「（可选）用韧棉织物过滤上一步所得溶液」说的就是它。
    ///
    /// ── 谁在读它 ──
    /// <b>运行时还没有消费方。</b>过滤要落地，需要的是三件事，现在一件都还没做：
    ///   1. 一个"剩余耐久"的实例状态（原版 DurabilityHelper，我们完全没有耐久系统）；
    ///   2. 过滤动作本身（原版 WaterHelper.HandleFilter，算法见下面 <see cref="CanCatch"/> 的注释）；
    ///   3. 流程里的一个过滤步骤（<see cref="ChemStepKind"/> 现在只有 研磨/反应/蒸发/成型）。
    ///
    /// 那为什么还先把这个 Trait 建出来：因为 <see cref="LiquidDefinition"/> 里那几个
    /// filter 字段（filterMinimumPurity / filterDurabilityUsage / filterVolumeRemoved）
    /// 早就填好了数据却没有任何消费方 —— 光看液体那边会以为"过滤已经做了一半"。
    /// 把滤材这一侧的数值也落下来，两边才配得成对，缺口也才数得清（缺的是机制，不是数据）。
    /// </summary>
    [Serializable]
    public sealed class FilterTrait : ItemTrait
    {
        public override string DisplayName { get { return "滤材"; } }

        /// <summary>
        /// 滤孔尺寸（原版 FILTER_SIZE_TAG）。<b>数值越大孔越粗</b>，能拦住的东西越少。
        ///
        /// 原版判据（WaterHelper.cs:369-374）：
        /// <code>
        /// if (filterSize &gt; liquid.particleSize) break;   // 孔比颗粒大 → 拦不住，原样放过去
        /// </code>
        /// 参考值：韧棉织物 150、普通滤芯 22、高级滤芯 22（但耐久翻倍）、水苇滤芯 22。
        /// 我们液体表里 particleSize 最大是 200（植物纤维 / 菇肉这类大块悬浮物），
        /// 所以 150 的棉布只拦得住 200 那一档 —— 正好对上手册写的「去除<b>大颗粒</b>污染物」，
        /// 它拦不住 physical_contaminant(100)，更拦不住溶在水里的东西(5)。
        /// </summary>
        public int filterSize = 150;

        /// <summary>
        /// 满耐久（原版 InitItemWithDurability 的入参）：韧棉织物 1000、普通滤芯 400、水苇滤芯 200。
        ///
        /// <b>这是定义级的"满值"，不是当前值。</b>当前剩余耐久属于单个实例，
        /// 得等耐久系统落地后挂在 GameItem 上 —— 别在这里加一个 mutable 的 durability 字段，
        /// 那会让同一张定义的所有布共享一条耐久（原版也是每件独立算的）。
        /// </summary>
        public int maxDurability = 1000;

        public static FilterTrait Of(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<FilterTrait>() : null;
        }

        public static bool IsFilter(GameItem item)
        {
            return Of(item) != null;
        }

        /// <summary>
        /// 这块滤材能否拦住某种液体里的颗粒。判据照抄原版：孔比颗粒粗就拦不住。
        /// 液体不存在时返回 false（宁可当作"没滤"也不静默通过）。
        /// </summary>
        public bool CanCatch(string liquidId)
        {
            LiquidDefinition liquid = LiquidDirectory.Get(liquidId);
            if (liquid == null) return false;
            return filterSize <= liquid.particleSize;
        }
    }
}
