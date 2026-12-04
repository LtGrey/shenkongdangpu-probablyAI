using System.Collections.Generic;
using System.Text;

namespace PSInventory.Core
{
    /// <summary>
    /// tooltip 总装。对应原游戏 GameItemElement.GetTooltipBasic()（近 200 行、60 个 Helper 调用）。
    ///
    /// 这里只保留那套**结构**，不保留那套体量：
    ///  · sections 是一个有序列表，顺序即显示顺序；
    ///  · 每个 section 自己判断要不要写，主控不认识任何业务；
    ///  · 加新状态 = Add 一个 section，Build 一行不改。
    ///
    /// 排序规则照抄原版的一条结论：**动态状态在前，静态文本在后**。
    /// 理由（原版是商店经营游戏）：玩家第一眼要的是"这东西值多少钱、能不能卖"，
    /// 氛围文字是点缀。如果你的游戏靠叙事驱动，把 FlavorSection 挪到前面就行 —— 一行的事。
    /// </summary>
    public static class ItemTooltip
    {
        private static readonly List<ITooltipSection> sections = new List<ITooltipSection>();

        static ItemTooltip()
        {
            Reset();
        }

        /// <summary>恢复默认的片段顺序。运行时想插自己的，用 Add / Insert。</summary>
        public static void Reset()
        {
            sections.Clear();
            Insert(0, new TitleSection());
            Insert(1, new TypeSection());
            Insert(2, new ManufacturerSection());
            // 「双击翻阅」紧跟在身份之后：它回答的是"这东西怎么用"，
            // 排在装了什么/值多少钱之前 —— 拿不准该点哪本书的玩家，先看这一行。
            Insert(3, new GuideSection());
            // 装了什么属于"动态状态"，排在价格前面：一瓶有毒的水，
            // 玩家该在看到价钱之前就知道。
            Insert(4, new LiquidSection());
            // 滤口和耐久都属"动态状态"，紧跟液体之后 —— 玩家倒液前该先看一眼
            // "我的滤布还剩多少、要不要换一张"，这比价格更影响他接下来的操作。
            Insert(5, new FilterSlotSection());
            Insert(6, new DurabilitySection());
            // 种子的遗传信息和磁盘内容也是"动态状态"，排在价格前。
            // 这两段的意义是让"同一件的两个实例"在背包里能区分开：
            // 一粒被改过的填充草和刚出厂的填充草，值钱程度、能不能再改都不一样。
            Insert(7, new SeedSection());
            Insert(8, new DiskSection());
            // 纯度跟磁盘是同一类问题：「同一件物品的两个实例怎么区分」。
            // 所以紧挨着磁盘排，玩家比较两粒药片时眼睛不用换地方。
            Insert(9, new PuritySection());
            // 模组的三行（适配/加成/效果）也属"动态状态"，排价格前。
            // 它的数据和种子不一样，不随实例变 —— 但玩家悬停模组时问的也是
            // "这东西插哪儿、加几个点"，和种子的"这粒被改成什么样"是同一类问题。
            Insert(10, new ModuleSection());
            Insert(11, new ValueSection());
            Insert(12, new ShapeSection());
            Insert(13, new DescriptionSection());
            Insert(14, new FlavorSection());
        }

        public static void Add(ITooltipSection section)
        {
            if (section != null) sections.Add(section);
        }

        public static void Insert(int index, ITooltipSection section)
        {
            if (section == null) return;
            if (index < 0) index = 0;
            if (index > sections.Count) index = sections.Count;
            sections.Insert(index, section);
        }

        public static bool Remove(ITooltipSection section)
        {
            return sections.Remove(section);
        }

        /// <summary>
        /// 拼一份内容。每次新建而不是复用同一份缓冲：
        /// 复用省下的那点分配，换来的是"两个东西同时被问内容时互相污染"的隐患，不值。
        /// 悬停目标变化时才调一次，频率本来就低。
        /// </summary>
        public static TooltipContent Build(GameItem item, bool advanced = false)
        {
            var content = new TooltipContent();
            if (item == null) return content;
            if (advanced) content.maxChars = 52;

            for (int i = 0; i < sections.Count; i++)
            {
                sections[i].Append(content, item);
            }
            return content;
        }
    }

    // ─────────── 默认片段 ───────────

    /// <summary>标题行：物品名 + 堆叠数量。玩家改过名就用改过的。</summary>
    public sealed class TitleSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            string name = item.GetDisplayName();
            if (string.IsNullOrEmpty(name)) name = "(无名)";
            if (item.unitCount > 1) name = name + " ×" + item.unitCount;
            c.Add(name, TooltipPalette.Title, bold: true);
        }
    }

    /// <summary>类型标签，形如 [工具] [违禁品]。违禁品走红。对应原版 CreateItemTypeTooltip。</summary>
    public sealed class TypeSection : ITooltipSection
    {
        // 这张表要覆盖 <c>ItemCatalogSeed</c> 里出现过的**全部** tag。
        //
        // 以前只翻了 8 条，剩下 13 条（SEED / MACHINE / MEDICAL / NARCOTIC…）在 tooltip 里
        // 原样吐英文大写，玩家看到的是「[SEED]」这种像没做完的东西 —— 而种子恰恰是
        // 玩家最常悬停的一类。查不到就回落原名是对的（别静默吞掉），但前提是表别缺。
        // 校验脚本里有一条盯着"种子表里出现过、这张表里没有"的差集，别再漏。
        private static readonly Dictionary<string, string> names = new Dictionary<string, string>
        {
            // 身份 / 用途
            { "SHIP_PART", "船用部件" },
            { "HEAVY", "重型" },
            { "DATA", "数据" },
            { "DOCUMENT", "文书" },
            { "IMPORTANT", "要物" },
            { "CURRENCY", "通货" },
            { "TOOL", "工具" },
            { "WEAPON", "武器" },
            { "MELEE_WEAPON", "近战武器" },
            { "POWER", "电源" },
            { "FILTER", "滤材" },

            // 分类
            { "CHEMICAL_SUPPLIES", "化学耗材" },
            { "MACHINE", "机器" },
            { "MEDICAL", "医疗用品" },
            { "NARCOTIC", "管制药品" },
            { "POISON", "毒物" },
            { "SUBSTANCE", "物质" },
            { "MATERIAL", "材料" },
            { "HOUSEHOLD_GOOD", "日用杂货" },

            // 生物
            { "SEED", "种子" },
            { "PRODUCE", "农产品" },
            { "FARMING_SUPPLIES", "水培耗材" },

            // 机器附件
            { "MODULE", "模组" },

            // 卖场
            { "CONTRABAND", "违禁品" },
            { "LUXURY_ITEM", "奢侈品" },
        };

        public void Append(TooltipContent c, GameItem item)
        {
            ItemDefinition def = item.def;
            if (def == null || def.typeTags == null || def.typeTags.Length == 0) return;

            var sb = new StringBuilder();
            for (int i = 0; i < def.typeTags.Length; i++)
            {
                string tag = def.typeTags[i];
                if (string.IsNullOrEmpty(tag)) continue;

                // 违禁品单独走红：这是原版里唯一被特判的类型色
                bool contraband = tag == "CONTRABAND";
                string label;
                if (!names.TryGetValue(tag, out label)) label = tag;

                if (sb.Length > 0) sb.Append(' ');
                sb.Append("<color=").Append(contraband ? TooltipPalette.Negative : TooltipPalette.Accent)
                  .Append(">[").Append(label).Append("]</color>");
            }
            if (sb.Length > 0) c.Add(sb.ToString());
        }
    }

    /// <summary>制造商。对应原版 DisplayManufacturer。</summary>
    public sealed class ManufacturerSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            if (item.def == null || string.IsNullOrEmpty(item.def.manufacturer)) return;
            c.AddRow("厂商", item.def.manufacturer, TooltipPalette.Accent);
        }
    }

    /// <summary>价值。单价必出，堆叠时才补总价。</summary>
    public sealed class ValueSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            c.AddGap();
            c.AddRow("单价", item.unitBaseValue.ToString(), TooltipPalette.Value);
            if (item.unitCount > 1)
            {
                c.AddRow("总价", item.GetValue().ToString(), TooltipPalette.Value);
            }
        }
    }

    /// <summary>占格。1×1 的不写 —— 那是最常见的情况，写出来只是噪音。</summary>
    public sealed class ShapeSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            GridShape s = item.modifiedShape;
            if (s == null) return;

            int w = s.globalWidth;
            int h = s.globalHeight;
            if (w <= 1 && h <= 1) return;

            c.AddRow("占格", w + " × " + h);
        }
    }

    /// <summary>静态功能描述。对应原版 GameItemElement.cs:1144-1146 那个位置。</summary>
    public sealed class DescriptionSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            string text = item.shortDescription;
            if (string.IsNullOrEmpty(text)) return;
            c.AddGap();
            c.Add(text, TooltipPalette.Body);
        }
    }

    /// <summary>风味文本。灰色斜体，永远最后一行 —— 原版就是这么排的。</summary>
    public sealed class FlavorSection : ITooltipSection
    {
        public void Append(TooltipContent c, GameItem item)
        {
            string text = item.flavorText;
            if (string.IsNullOrEmpty(text)) return;
            c.AddGap();
            c.Add(text, TooltipPalette.Dim, italic: true);
        }
    }
}
