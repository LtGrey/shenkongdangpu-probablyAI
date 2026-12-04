using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 化学成分：这件东西由哪些液体/溶质组成，各占多少。
    ///
    /// ── 为什么必须有它 ──
    /// 化学链（研磨 → 加热 → 蒸发 → 成型）的输入不是"物品"，是"物品里面有什么"。
    /// 梦帽蘑菇在研磨机里之所以能出梦帽菇糊，是因为它的<b>定义</b>里写着含 27.333ml 梦帽菇。
    /// 没有这条数据，四台机器就只是四个不会转的方块。
    ///
    /// ── 和原版的关键差异：稀疏存储 ──
    /// 原版把成分拆成"每种液体一个 tag"（ChemicalHelper.SetChemContentML →
    /// item.ModifyTag(liquid.currentPart)），所以 InitChemItem 要先把<b>全部</b>液体
    /// 各建一个 tag 填 0：
    /// <code>
    /// foreach (Liquid liquid in Liquid.Liquids)
    ///     item.ModifyTag(liquid.currentPart, s => s.Enable().SetInt(0));
    /// </code>
    /// 后果三条：
    ///   · 86 种液体 → 一个化学物品身上挂 86 个 tag，其中 80 个恒为零
    ///   · 造一个化学物品 = 86 次 ModifyTag = 86 次背包 UI 刷新
    ///   · 问"这东西含什么"要遍历<b>全部液体种类</b>，O(液体) 而不是 O(成分)
    /// 这里换成 List&lt;LiquidAmount&gt;，只存非零项。梦帽蘑菇 6 条就是 6 条。
    ///
    /// ── 成分是定义级，不是实例级 ──
    /// 原版把成分写在 GameItem 的 tag 上（实例级），因为它假定成分会随研磨/掺杂质变化。
    /// 但"这一朵蘑菇含多少"在定义时就定了，运行时不会变；掺杂质是<b>研磨机</b>的动作，
    /// 产出的是另一个对象（装液体的容器），不是回头去改原料。
    /// 所以这里留在 ItemDefinition 上，实例不复制 —— 也就不会出现"两朵蘑菇成分不一致"。
    ///
    /// ── 单位 ──
    /// <see cref="LiquidAmount.microLiters"/> 是 µl，和液体系统同一套，0.5ml = 500µl。
    /// 原版 SetChemContentML 内部也是 *1000 存成 "parts"，只是名字看不出来是什么。
    /// </summary>
    [Serializable]
    public sealed class ChemicalTrait : ItemTrait
    {
        /// <summary>
        /// 这件东西有多重（克）。和成分是两件事：
        ///   weightGrams  = 运输/负重/密度用
        ///   composition  = 研磨机能取出什么
        /// 一个 30g 的铁块 weightGrams=30 但 composition 为空。
        ///
        /// 原版 SetDreamCapComposition 把这个值同时当成分的<b>缩放分母</b>
        /// （<c>float num = weightGrams / 32.5f</c>，32.5 是硬编码的"标准蘑菇"重量）。
        /// 这里不这么干 —— 每条定义的成分直接写成这件东西的绝对量，
        /// "75g 的双倍蘑菇"是另一条定义，不是一个除法。少一个魔法分母，少一类错。
        /// </summary>
        public float weightGrams;

        /// <summary>
        /// 能被研磨机打碎。原版 BLENDABLE_TAG。
        /// 默认 false 而不是 true —— 忘了设的物品应该"不能研磨"，而不是意外能被扔进机器。
        /// </summary>
        public bool blendable;

        /// <summary>
        /// 能整个溶进容器。原版 SOLUBLE_TAG（原版同时挂了一整套 onItemTargetItemFunc，
        /// 判定条件是目标必须带 LIQUID_CONTAINER_TAG —— 那属于交互层，等交互系统起来再接）。
        /// </summary>
        public bool soluble;

        /// <summary>
        /// 成分表，只装非零项。id 走 <see cref="LiquidDirectory"/> 的同一套 id 空间。
        ///
        /// 校验：加载时会逐条确认 id 存在于液体目录（见 CatalogValidator）。
        /// 原版对不存在的 liquid id 是 GetCurrentPartFromId 返回一个空 tag 名，
        /// 然后默默写进去 —— 也就是"写错了也没人知道"。
        /// </summary>
        public List<LiquidAmount> composition = new List<LiquidAmount>();

        /// <summary>成分总量（µl）。研磨机算产出、tooltip 显示"含 37.8ml 物质"都用它。</summary>
        public long TotalUl
        {
            get
            {
                if (composition == null) return 0;
                long sum = 0;
                for (int i = 0; i < composition.Count; i++)
                {
                    LiquidAmount a = composition[i];
                    if (a != null && a.microLiters > 0) sum += a.microLiters;
                }
                return sum;
            }
        }

        public override string DisplayName
        {
            get
            {
                int n = composition != null ? composition.Count : 0;
                return "化学成分 " + (TotalUl / 1000f).ToString("0.#") + "ml / " + n + " 项" +
                       (blendable ? " · 可研磨" : "") +
                       (soluble ? " · 可溶" : "");
            }
        }
    }
}
