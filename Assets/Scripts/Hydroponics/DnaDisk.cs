using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 能力块：这件东西是一张 DNA 磁盘。
    ///
    /// 判据做成 trait 而不是 id 白名单，理由和其他能力块一样（见 <see cref="PowerCellTrait"/>）：
    /// 加一种磁盘只改物品表，操作台那边判断"这是不是盘"的那一处不用动。
    ///
    /// 原版磁盘靠 <c>DNA_DISK_TRAIT_STRING</c> / <c>DNA_DISK_RANK_INT</c> /
    /// <c>DNA_DISK_USES_INT</c> 三个 tag 挂在物品上，并且用
    /// <c>SetSpriteAndShape(..., DiskSpriteFor(trait))</c> 换图标 —— 也就是说
    /// **空白盘和写入过的盘是同一件物品**，只是 tag 不同。这里照抄这个结构：
    /// 定义只有一条，写没写过、写的哪条、还能用几次，全在 <see cref="DnaDiskState"/> 里。
    /// </summary>
    [Serializable]
    public sealed class DnaDiskTrait : ItemTrait
    {
        public override string DisplayName
        {
            get { return "数据载体 · DNA 磁盘"; }
        }

        public static DnaDiskTrait Of(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<DnaDiskTrait>() : null;
        }

        public static bool IsDisk(GameItem item)
        {
            return Of(item) != null;
        }
    }

    /// <summary>
    /// 一张磁盘上写了什么。
    ///
    /// 三个字段就是原版的三个 tag：
    ///   <see cref="traitId"/> —— 写了哪条特性（空 = 空白盘）
    ///   <see cref="rank"/>    —— 写进去的等级（一块盘上头能写多级，施加时整块打进去）
    ///   <see cref="uses"/>    —— 还能用几次（见 <see cref="DnaDisk.SpendUse"/>）
    ///
    /// 为什么 uses 和 rank 分开：抽一条天生 III 级的特性，会得到"写 III 级、能用 3 次"的盘；
    /// 抽一条人工加过的一级特性，得到"写 I 级、能用 1 次"。等级和次数在
    /// <see cref="PlantGenetics.ExtractionUses"/> 里是同源的，但在盘上是两个独立读数 ——
    /// 用一次掉一次，掉光才销毁，等级不跟着降。
    /// </summary>
    [Serializable]
    public sealed class DnaDiskState : ItemState
    {
        /// <summary>写进去的特性 id。空 = 空白盘。</summary>
        public string traitId = "";

        /// <summary>写进去的等级。至少 1。</summary>
        public int rank;

        /// <summary>还能用几次。0 = 空白盘（没写过，也就没有次数）。</summary>
        public int uses;

        /// <summary>空白 = 没写特性，或次数已经耗光（后者不该出现，用完会销毁）。</summary>
        public bool isBlank { get { return string.IsNullOrEmpty(traitId) || uses <= 0; } }

        public override ItemState Clone()
        {
            return new DnaDiskState { traitId = traitId, rank = rank, uses = uses };
        }

        public override string ToString()
        {
            if (isBlank) return "DNA 磁盘（空白）";
            return "DNA 磁盘 " + traitId + " " + PlantGenetics.RankLabel(rank) + "（" + uses + " 次）";
        }
    }

    /// <summary>
    /// 磁盘的读写口。和 <see cref="PowerCell"/> 同层：把"状态里那几个数该怎么变"收在一处，
    /// 操作台只调这里，不直接改字段。
    /// </summary>
    public static class DnaDisk
    {
        /// <summary>图标名前缀。图在 <c>Assets/Art/Sprite/</c>，按状态挑一张。</summary>
        private const string IconBlank = "DNA磁盘_空_g38_0_16x16";
        private const string IconWritten = "DNA磁盘_已写_g38_1_16x16";
        private const string IconPositive = "DNA磁盘_正面_g38_2_16x16";
        private const string IconNegative = "DNA磁盘_负面_g38_3_16x16";
        private const string IconSpecial = "DNA磁盘_特殊_g38_4_16x16";

        public static bool IsDisk(GameItem item)
        {
            return DnaDiskTrait.IsDisk(item);
        }

        /// <summary>取状态但不创建。只读的地方用它。</summary>
        public static DnaDiskState StateOf(GameItem disk)
        {
            return disk != null ? disk.GetState<DnaDiskState>() : null;
        }

        public static DnaDiskState EnsureState(GameItem disk)
        {
            if (!IsDisk(disk)) return null;
            return disk.GetOrCreateState<DnaDiskState>();
        }

        public static bool IsBlank(GameItem disk)
        {
            DnaDiskState st = StateOf(disk);
            return st == null || st.isBlank;
        }

        public static bool IsWritten(GameItem disk)
        {
            return !IsBlank(disk) && TraitOf(disk) != null;
        }

        /// <summary>盘上写的那条特性。表里查不到（改过数据的老档）返回 null。</summary>
        public static PlantTrait TraitOf(GameItem disk)
        {
            DnaDiskState st = StateOf(disk);
            if (st == null || string.IsNullOrEmpty(st.traitId)) return null;
            return PlantTraitRegistry.Get(st.traitId);
        }

        public static int RankOf(GameItem disk)
        {
            DnaDiskState st = StateOf(disk);
            return st != null && st.rank > 0 ? st.rank : 1;
        }

        public static int UsesOf(GameItem disk)
        {
            DnaDiskState st = StateOf(disk);
            return st != null && st.uses > 0 ? st.uses : 0;
        }

        /// <summary>往空白盘上写一条特性。原版 <c>WriteDisk</c>。</summary>
        public static void Write(GameItem disk, PlantTrait trait, int rank, int uses)
        {
            DnaDiskState st = EnsureState(disk);
            if (st == null || trait == null) return;

            st.traitId = trait.id;
            st.rank = rank < 1 ? 1 : rank;
            st.uses = uses < 1 ? 1 : uses;
        }

        /// <summary>
        /// 往一块已经写了同一条特性的盘上补次数。原版 <c>AddDiskUses</c>。
        /// 抽离时如果盘上写的正好是这条，是"加次数"而不是"换一条"。
        /// </summary>
        public static bool AddUses(GameItem disk, PlantTrait trait, int amount)
        {
            DnaDiskState st = StateOf(disk);
            if (st == null || trait == null || amount <= 0) return false;
            if (st.traitId != trait.id) return false;

            st.uses += amount;
            return true;
        }

        /// <summary>
        /// 用掉一次。返回 <b>true 表示这块盘用完了、该销毁</b>。
        ///
        /// 原版 <c>SpendDiskUse</c> 就是这个返回约定，调用方照它决定 Destroy。
        /// 注意它只在<b>操作成功</b>时被调 —— 失败不吃次数（原版 FinishApply 里那句
        /// <c>if (success &amp;&amp; disk != null &amp;&amp; SpendDiskUse(disk))</c>）。
        /// 否则运气差的玩家会连盘带种子一起赔进去。
        /// </summary>
        public static bool SpendUse(GameItem disk)
        {
            DnaDiskState st = StateOf(disk);
            if (st == null || st.uses <= 0) return true;

            st.uses--;
            return st.uses <= 0;
        }

        /// <summary>
        /// 这张盘该显示哪张图。空 / 已写 / 正面 / 负面 / 特殊，五选一。
        ///
        /// 按 <see cref="PlantTrait.complexity"/> 分正负，是为了让玩家<b>扫一眼就知道</b>
        /// 手里那摞盘哪几张是好东西 —— 磁盘是消耗品，堆起来十几张的时候，
        /// 每张都点开看名字是不可接受的。
        ///
        /// 第六张「化学」暂时用不上：它对应原版里一类化学灌注特性（production_caffeine 等），
        /// 那 13 条卡在灌注系统上、没有搬进来（见 <see cref="PlantTraitList"/> 类注释）。
        /// 图留着，等灌注接上就能用。
        /// </summary>
        public static string IconNameOf(GameItem disk)
        {
            PlantTrait trait = TraitOf(disk);
            if (trait == null) return IsBlank(disk) ? IconBlank : IconWritten;

            if (trait.complexity > 0) return IconPositive;
            if (trait.complexity < 0) return IconNegative;
            return IconSpecial;
        }

        /// <summary>面板上那一行字："速生 II　2 次"。</summary>
        public static string Describe(GameItem disk)
        {
            PlantTrait trait = TraitOf(disk);
            if (trait == null) return "空白磁盘";

            string text = trait.displayName;
            if (trait.maxRank > 1) text += " " + PlantGenetics.RankLabel(RankOf(disk));
            return text + "　" + UsesOf(disk) + " 次";
        }
    }
}
