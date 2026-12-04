using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 手册能力块：这件东西是本书，双击能翻开。
    ///
    /// ── 为什么只存一个 id ──
    /// 原版把手册做成一串 tag（<c>HANDBOOK_ITEM_TAG</c> + 章节号），正文写在
    /// HandbookHelper 里写死的常量字符串 —— 于是"手册说加 5 倍酒精"和
    /// "代码里真的是 5 倍"是两份互不相干的数据，改一边另一边不会动。
    /// 我们的配方本来就在 <see cref="ChemProcedure"/> 里，手册没有第二份内容可维护：
    /// 它只是「把第几条流程翻出来给玩家看」的入口，所以这里只存流程 id。
    ///
    /// ── 留空 = 跟着关卡走 ──
    /// 配货单里每关只放一本《化学入门指南》。玩家在第一章翻到梦尘、第二章翻到咖啡因，
    /// 靠的是 <see cref="LevelRuntime"/> 的 goalItemId 反查 productItemId，而不是
    /// 三本不同的书 —— 三本书意味着三份定义、三份配货单条目，而内容还是同一段代码生成的，
    /// 除了多出改名成本什么也没多。
    ///
    /// 真要分章本（比如"残页"这种碎片叙事），新建一条物品定义、把 <see cref="procedureId"/>
    /// 填死就行，代码一个字不用改。
    /// </summary>
    [Serializable]
    public sealed class GuideBookTrait : ItemTrait
    {
        /// <summary>这本书讲哪一条流程（<see cref="ChemProcedure.id"/>）。空 = 按当前关卡的目标反查。</summary>
        public string procedureId;

        public override string DisplayName
        {
            get
            {
                return string.IsNullOrEmpty(procedureId)
                    ? "手册 · 跟随关卡"
                    : "手册 · " + procedureId;
            }
        }

        public static GuideBookTrait Of(ItemDefinition def)
        {
            return def != null ? def.GetTrait<GuideBookTrait>() : null;
        }

        public static GuideBookTrait Of(GameItem item)
        {
            return item != null && item.def != null ? Of(item.def) : null;
        }

        /// <summary>这件东西是不是可以翻的手册。</summary>
        public static bool IsGuide(GameItem item)
        {
            return Of(item) != null;
        }

        public static bool IsGuide(ItemDefinition def)
        {
            return Of(def) != null;
        }

        /// <summary>
        /// 这本书该翻出哪一条流程。可能返回 null（沙盒关、配方表还没加载）。
        ///
        /// 三级回落，顺序有意：写死的 id 优先，其次当前关卡的目标，最后不猜 ——
        /// 猜"最像的那条"会让玩家在第一章读到芬太的做法，那比读不到更糟。
        /// </summary>
        public static ChemProcedure Resolve(GameItem item)
        {
            GuideBookTrait trait = Of(item);
            if (trait == null) return null;

            if (!string.IsNullOrEmpty(trait.procedureId))
            {
                return ChemProcedureDirectory.Get(trait.procedureId);
            }

            LevelDefinition level = LevelRuntime.current;
            if (level == null || string.IsNullOrEmpty(level.goalItemId)) return null;

            return ChemProcedureDirectory.ByProduct(level.goalItemId);
        }
    }
}
