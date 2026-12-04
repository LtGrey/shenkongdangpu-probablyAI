using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 一条植株特性。对应参考游戏的 <c>PlantTrait</c>（ps_decomp/PlantTrait.cs，270 行）。
    ///
    /// ── 与原版的差别 ──
    /// 原版那条类挂着一堆 <c>Func/Action</c> 钩子（<c>onHarvestItem</c> / <c>onGrowTick</c> /
    /// <c>onStartGrowing</c>）外加灌注、转化、模块中和器这些化学侧的东西。这里只留
    /// **纯数值**那部分：特性能改什么，由 <see cref="statPercentPerRank"/> 那张表说话。
    ///
    /// 砍掉钩子的理由不是偷懒：原版钩子做的四件事（可食用 / 卡路里 / 味道 / 灌注液）
    /// 全部依赖食物、味道、化学灌注三套系统，我们一样都还没有。把钩子搬过来只会得到
    /// 一堆永远不触发的 <c>Action</c>，然后在面板上显示一条没有效果的特性 ——
    /// 那比不写更糟，玩家会以为坏了。
    ///
    /// 特性改的是"哪几个数"，见 <see cref="PlantGenetics"/> 里那几个 Get 方法。
    /// </summary>
    [Serializable]
    public sealed class PlantTrait
    {
        /// <summary>特性 id。存档里存的就是它，改名等于废档，别随手改。</summary>
        public string id;

        /// <summary>中文名，面板上显示的就是这个。</summary>
        public string displayName;

        /// <summary>中文说明，一句话讲清它做什么。</summary>
        public string description;

        /// <summary>
        /// 复杂度。正数 = 好特性（也更难编辑），负数 = 坏特性。
        /// 0 的只有基因组那两条：它们不动数值，只调"编辑这台基因组有多难"。
        /// </summary>
        public int complexity;

        /// <summary>最高几级。<see cref="Unlimited"/> 表示不封顶。</summary>
        public int maxRank = 1;

        /// <summary>
        /// 排他组。同一组里只能有一条 —— 例如"生长"组同时只能有速生或迟生。
        /// 空 = 不参与排他。
        /// </summary>
        public string exclusiveGroup;

        /// <summary>
        /// 每级的百分比（一级的值）。实际值 = 这个数 × rank^0.75，见
        /// <see cref="PlantGenetics.RankedPercent"/>。写 25 就是 +25%/级。
        /// </summary>
        public Dictionary<string, float> statPercentPerRank = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>与这些 id 的特性互斥（单向声明就够，判定两个方向都查）。</summary>
        public List<string> incompatibleTraits = new List<string>();

        /// <summary>玩家不能自行施加（基因组那两条：只能由作物天生带）。</summary>
        public bool locked;

        /// <summary>
        /// 这条特性是否要求作物"会回种"。多籽/少籽对不回种的作物没有意义，
        /// 所以原版用 <c>cropRequirement</c> 把它挡在外面。这里退化成一个布尔判据。
        /// </summary>
        public bool requiresSeedReturn;

        /// <summary>不封顶。</summary>
        public const int Unlimited = int.MaxValue;

        public bool IsUnlimited
        {
            get { return maxRank == Unlimited; }
        }

        /// <summary>坏特性（面板上用红色那一类）。</summary>
        public bool IsNegative
        {
            get { return complexity < 0; }
        }

        public PlantTrait(string id, string displayName, int complexity, string description)
        {
            this.id = id;
            this.displayName = displayName;
            this.complexity = complexity;
            this.description = description;
        }

        /// <summary>声明这条特性改哪个数、每级多少百分比。</summary>
        public PlantTrait Stat(string stat, float percentAtRankOne)
        {
            statPercentPerRank[stat] = percentAtRankOne;
            return this;
        }

        public PlantTrait MaxRank(int rank)
        {
            maxRank = rank < 1 ? 1 : rank;
            return this;
        }

        public PlantTrait UnlimitedRank()
        {
            maxRank = Unlimited;
            return this;
        }

        public PlantTrait Exclusive(string group)
        {
            exclusiveGroup = group;
            return this;
        }

        public PlantTrait IncompatibleWith(params string[] traitIds)
        {
            if (traitIds != null) incompatibleTraits.AddRange(traitIds);
            return this;
        }

        public PlantTrait Locked()
        {
            locked = true;
            return this;
        }

        public PlantTrait RequiresSeedReturn()
        {
            requiresSeedReturn = true;
            return this;
        }

        public bool IsIncompatibleWith(string traitId)
        {
            return traitId != null && incompatibleTraits.Contains(traitId);
        }

        /// <summary>某个数值在这条特性的这一级上给多少百分比（未取整）。</summary>
        public float GetStatPercent(string stat, int rank)
        {
            float perRank;
            if (rank <= 0 || !statPercentPerRank.TryGetValue(stat, out perRank)) return 0f;
            return PlantGenetics.RankedPercent(perRank, rank);
        }

        public override string ToString()
        {
            return id + "(" + displayName + ")";
        }
    }

    /// <summary>
    /// 特性表。对应参考游戏的 <c>PlantTraitRegistry</c>。
    ///
    /// 静态构造里填表，保证"表已经装好"这件事不依赖任何人记得去调 Init ——
    /// 原版就是这么做的（<c>static PlantTraitRegistry()</c> 里直接 Register()）。
    /// </summary>
    public static class PlantTraitRegistry
    {
        private static readonly Dictionary<string, PlantTrait> byId =
            new Dictionary<string, PlantTrait>(StringComparer.Ordinal);

        private static readonly List<PlantTrait> ordered = new List<PlantTrait>();

        static PlantTraitRegistry()
        {
            PlantTraitList.Register();
        }

        public static IReadOnlyList<PlantTrait> All
        {
            get { return ordered; }
        }

        public static PlantTrait Add(PlantTrait trait)
        {
            if (trait == null || string.IsNullOrEmpty(trait.id)) return trait;
            if (byId.ContainsKey(trait.id)) ordered.RemoveAll(t => t.id == trait.id);
            byId[trait.id] = trait;
            ordered.Add(trait);
            return trait;
        }

        public static PlantTrait Get(string id)
        {
            PlantTrait hit;
            if (id != null && byId.TryGetValue(id, out hit)) return hit;
            return null;
        }

        public static bool Contains(string id)
        {
            return id != null && byId.ContainsKey(id);
        }
    }
}
