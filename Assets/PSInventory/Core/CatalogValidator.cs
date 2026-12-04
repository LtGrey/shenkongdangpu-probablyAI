using System.Collections.Generic;
using System.Text;

namespace PSInventory.Core
{
    /// <summary>
    /// 数据校验。把"写错一件物品"从<b>运行时才炸</b>提前到<b>加载那一刻就报</b>。
    ///
    /// ── 为什么需要这个东西 ──
    /// 物品定义里全是字符串引用（液体 id、贴图名、形状字符画）。字符串写错编译器不管，
    /// 结果就是：图标变成 unknown、液体灌进去查不到、成分表少一行没人发现。
    /// 原版对这些的处理是 LogWarning + 继续跑，于是"为什么这件东西不对"要查到半夜。
    ///
    /// ── 设计上的两条约束 ──
    ///   ① <b>不抛异常，聚合全部问题</b>。一次运行看完所有毛病，而不是改一个跑一次。
    ///   ② <b>不改数据、不建缓存</b>。读的是 shapeRows 原始字符串，不碰 ItemDefinition.Shape
    ///      （那会惰性建 GridShape 缓存，校验不该有副作用）。
    ///
    /// 三个入口共用：编辑器菜单、ItemsBootstrap（仅 Editor / Development Build）、pstest 断言。
    /// </summary>
    public static class CatalogValidator
    {
        /// <summary>一条问题。isError = false 表示能跑但不合理（提示）。</summary>
        public readonly struct Issue
        {
            public readonly string itemId;
            public readonly string message;
            public readonly bool isError;

            public Issue(string itemId, string message, bool isError)
            {
                this.itemId = itemId;
                this.message = message;
                this.isError = isError;
            }

            public override string ToString()
            {
                return (isError ? "[错误] " : "[提示] ") + itemId + " —— " + message;
            }
        }

        /// <summary>
        /// 全表体检。返回的问题列表为空 = 干净。
        /// 建议先 <see cref="LiquidDirectory.EnsureLoaded"/>，否则液体引用检查会全部报"不存在"。
        /// </summary>
        public static List<Issue> Validate(IEnumerable<ItemDefinition> items)
        {
            var issues = new List<Issue>();
            if (items == null) return issues;

            LiquidDirectory.EnsureLoaded();

            var seen = new HashSet<string>();

            foreach (ItemDefinition def in items)
            {
                if (def == null)
                {
                    issues.Add(new Issue("(null)", "表里有一个 null 条目。", true));
                    continue;
                }

                // ── 身份 ──
                if (string.IsNullOrEmpty(def.id))
                {
                    issues.Add(new Issue("(无 id)", "displayName=\"" + def.displayName + "\" 的条目没有 id。", true));
                    continue;   // 没 id 后面的检查没法定位，跳过
                }
                if (!seen.Add(def.id))
                {
                    issues.Add(new Issue(def.id, "id 重复。两个条目只有一个会生效。", true));
                }
                if (string.IsNullOrEmpty(def.displayName))
                {
                    issues.Add(new Issue(def.id, "displayName 为空，tooltip 标题会是空白。", true));
                }

                // ── 外观 ──
                if (string.IsNullOrEmpty(def.spriteName) && def.sprite == null)
                {
                    issues.Add(new Issue(def.id, "spriteName 和 sprite 都为空，会渲染成色块。", false));
                }
                ValidateShape(def, issues);

                if (def.typeTags != null)
                {
                    for (int t = 0; t < def.typeTags.Length; t++)
                    {
                        if (string.IsNullOrEmpty(def.typeTags[t]))
                        {
                            issues.Add(new Issue(def.id, "typeTags 第 " + t + " 项是空的（tooltip 会显示一个空标签）。", false));
                        }
                    }
                }

                // ── 数值 ──
                if (def.unitBaseValue < 0)
                {
                    issues.Add(new Issue(def.id, "unitBaseValue=" + def.unitBaseValue + " 是负数，价格会算成负的。", true));
                }

                // ── 容器 ──
                LiquidContainerTrait container = def.GetTrait<LiquidContainerTrait>();
                if (container != null)
                {
                    if (container.capacityMl <= 0)
                    {
                        issues.Add(new Issue(def.id, "容器 capacityMl=" + container.capacityMl + "，加液体永远返回 0。", true));
                    }
                    if (container.containerPrice < 0)
                    {
                        issues.Add(new Issue(def.id, "containerPrice 是负数。", true));
                    }
                }

                // ── 出厂装填 ──
                if (def.initialContents != null && def.initialContents.Count > 0)
                {
                    if (container == null)
                    {
                        issues.Add(new Issue(def.id, "有 initialContents 但没有 LiquidContainerTrait —— 液体没有地方装，会被静默丢弃。", true));
                    }
                    else
                    {
                        long sum = 0;
                        for (int i = 0; i < def.initialContents.Count; i++)
                        {
                            LiquidAmount a = def.initialContents[i];
                            if (a == null) continue;
                            if (a.microLiters <= 0)
                            {
                                issues.Add(new Issue(def.id, "initialContents 里有一条 " + a.id + " 的量是 " + a.microLiters + "µl。", false));
                                continue;
                            }
                            if (!LiquidDirectory.Has(a.id))
                            {
                                issues.Add(new Issue(def.id, "initialContents 引用了不存在的液体 \"" + a.id + "\"。", true));
                            }
                            sum += a.microLiters;
                        }

                        // 原版 SetUl 不带容量参数，所以灌超了不报错，液面只是停在满格
                        // —— pstest 当时只能断言"液面到 1"。这里让它变成一个明确的错误。
                        if (container != null && sum > container.CapacityUl)
                        {
                            issues.Add(new Issue(def.id,
                                "initialContents 总量 " + (sum / 1000f).ToString("0.#") + "ml 超过容量 " +
                                container.capacityMl + "ml，多出来的会被 LiquidSystem.Add 夹掉。", true));
                        }
                    }
                }

                // ── 化学成分 ──
                ChemicalTrait chem = def.GetTrait<ChemicalTrait>();
                if (chem != null) ValidateChemical(def, chem, issues);

                // ── 化学角色 ──
                ValidateChemicalRole(def, container, chem, issues);
            }

            return issues;
        }

        /// <summary>
        /// 化学角色和真实能力对不对得上。
        ///
        /// 这一节存在的理由：<see cref="ChemicalRole"/> 是个手工填的枚举，填错不会崩，
        /// 只会让"按角色筛原料/容器"的查询默默漏掉一件东西 —— 而那类 bug 要等配方做不出来
        /// 才会被发现。所以在这里把每一对矛盾都点出来。
        ///
        /// 判据只有一条：<b>角色是"它是什么"，能力块是"它能做什么"，两者必须一致</b>。
        /// 不一致时按哪个算？角色的错报错，能力的错报提示 —— 因为角色是手填的、容易错，
        /// 而能力块错通常意味着数据本身还没想清（比如有成分表却标了 blendable=false）。
        /// </summary>
        private static void ValidateChemicalRole(ItemDefinition def, LiquidContainerTrait container, ChemicalTrait chem, List<Issue> issues)
        {
            ChemicalRole role = def.chemicalRole;
            bool hasMachine = def.HasTrait<MachineTrait>();

            if (role == ChemicalRole.None)
            {
                if (container != null)
                {
                    issues.Add(new Issue(def.id,
                        "挂着液体容器能力块，chemicalRole 却是 None —— 按角色筛容器时它会被漏掉。", false));
                }
                if (chem != null)
                {
                    issues.Add(new Issue(def.id,
                        "挂着化学成分能力块，chemicalRole 却是 None —— 它进不了按角色取的料表。", false));
                }
                return;
            }

            switch (role)
            {
                case ChemicalRole.Container:
                    if (container == null)
                    {
                        issues.Add(new Issue(def.id,
                            "标成容器，但没有 LiquidContainerTrait —— 它一滴液体都装不进去。", true));
                    }
                    if (chem != null)
                    {
                        issues.Add(new Issue(def.id,
                            "既是容器又挂着化学成分能力块：瓶里的液体记在实例状态上，成分表记在定义上，" +
                            "是两套数据，别指望研磨机能从瓶子里读出成分。", false));
                    }
                    break;

                case ChemicalRole.Raw:
                    if (container != null)
                    {
                        issues.Add(new Issue(def.id,
                            "标成原料，又是液体容器 —— 原料是「拿在手里等着被加工」的，" +
                            "容器是「装着东西的」，两者通常不该同时成立。", false));
                    }
                    if (chem == null)
                    {
                        issues.Add(new Issue(def.id,
                            "标成原料，但没有 ChemicalTrait —— 研磨机拿它提不出任何东西。", false));
                    }
                    break;

                case ChemicalRole.Machine:
                    if (!hasMachine)
                    {
                        issues.Add(new Issue(def.id,
                            "标成机器，但没有机器能力块 —— 双击不会出面板，也不会被心跳扫到。", true));
                    }
                    break;

                // Product 不要求任何能力块：药片既不是容器也不含成分表，这正是"产物"的样子。
                // 等第一批产物做出来再看要不要加检查，现在凭空写规则只会写错。

                case ChemicalRole.Tool:
                    // 「工具」目前有两个能力块：
                    //   · ProbeTrait   —— 探针，点容器出读数单
                    //   · HatchetTrait —— 斧头，拖到水培机上砍植株
                    // 以后再加工具，要么挂这两个之一，要么记得把新能力块加进这条判据；
                    // 漏了新能力块的话，它不是"没被检查到"，而是会被误报成下面这句。
                    if (!def.HasTrait<ProbeTrait>() && !def.HasTrait<HatchetTrait>())
                    {
                        issues.Add(new Issue(def.id,
                            "标成工具，但没有工具能力块 —— 它对任何东西都不会有反应。", true));
                    }
                    break;
            }

            // 反向：能研磨却不是原料。这条抓的是"给一件东西挂了 ChemicalTrait{blendable}，
            // 却忘了把它登记成原料" —— 它会被研磨机拒收，而玩家看不出为什么。
            // role 为 None 的情况上面已经报过了，这里不重复说一遍。
            //
            // **产物是例外，不是漏网**：原版药片全部 InitChemItem(isBlendable: true)
            // （MedsItemDirectory 里六种成品都是），意思就是"做坏了可以磨回粉末重来"。
            // 所以"是产物 + 可研磨"是合法组合，报出来只会教人把 blendable 关掉。
            if (chem != null && chem.blendable && role != ChemicalRole.None &&
                role != ChemicalRole.Raw && role != ChemicalRole.Product)
            {
                issues.Add(new Issue(def.id,
                    "标了 blendable（可研磨），角色却是" + ChemicalRoles.Name(role) +
                    " —— 研磨机会把它当非原料拒收。", false));
            }
        }

        private static void ValidateShape(ItemDefinition def, List<Issue> issues)
        {
            string[] rows = def.shapeRows;
            if (rows == null || rows.Length == 0)
            {
                issues.Add(new Issue(def.id, "shapeRows 为空，会退化成 1×1。", false));
                return;
            }

            int width = rows[0] != null ? rows[0].Length : 0;
            bool anySolid = false;

            for (int y = 0; y < rows.Length; y++)
            {
                string row = rows[y];
                if (string.IsNullOrEmpty(row))
                {
                    issues.Add(new Issue(def.id, "shapeRows 第 " + y + " 行是空的。", true));
                    continue;
                }
                if (row.Length != width)
                {
                    // GridShapeBuilder 会按最长行补空，所以短行不报错、只是右边整列变空 ——
                    // 作者以为写了 3×3 其实是 3×3 缺一格。这类错误肉眼很难发现，必须拦。
                    issues.Add(new Issue(def.id,
                        "shapeRows 第 " + y + " 行宽 " + row.Length + "，和第 0 行的 " + width + " 不一致（会被静默补空）。", true));
                }

                for (int x = 0; x < row.Length; x++)
                {
                    char c = row[x];
                    bool valid = (c >= '0' && c <= '9') || c == '.' || c == ' ';
                    if (!valid)
                    {
                        issues.Add(new Issue(def.id,
                            "shapeRows 第 " + y + " 行第 " + x + " 列是 '" + c + "'，只认 0-9 / '.' / 空格。", true));
                    }
                    if (c >= '1' && c <= '9') anySolid = true;
                }
            }

            if (!anySolid)
            {
                issues.Add(new Issue(def.id, "shapeRows 全是空格，这件物品占不了任何格子。", true));
            }

            if (width > 10)
            {
                issues.Add(new Issue(def.id, "形状宽 " + width + " 格，超过 10 格的物品很难在背包里找到位置。", false));
            }
        }

        private static void ValidateChemical(ItemDefinition def, ChemicalTrait chem, List<Issue> issues)
        {
            if (chem.weightGrams <= 0)
            {
                issues.Add(new Issue(def.id, "ChemicalTrait.weightGrams=" + chem.weightGrams + "，应该 > 0。", false));
            }

            if (chem.composition == null || chem.composition.Count == 0)
            {
                issues.Add(new Issue(def.id, "ChemicalTrait 存在但成分表是空的 —— 研磨机拿它提不出东西。", false));
                return;
            }

            var ids = new HashSet<string>();
            for (int i = 0; i < chem.composition.Count; i++)
            {
                LiquidAmount a = chem.composition[i];
                if (a == null)
                {
                    issues.Add(new Issue(def.id, "ChemicalTrait 成分表第 " + i + " 条是 null。", true));
                    continue;
                }
                if (!LiquidDirectory.Has(a.id))
                {
                    issues.Add(new Issue(def.id, "化学成分引用了不存在的液体 \"" + a.id + "\"。", true));
                }
                if (a.microLiters <= 0)
                {
                    issues.Add(new Issue(def.id, "化学成分 \"" + a.id + "\" 的量是 " + a.microLiters + "µl，非零项不该出现在表里。", true));
                }
                if (!ids.Add(a.id))
                {
                    issues.Add(new Issue(def.id, "化学成分 \"" + a.id + "\" 重复出现，后一条会盖掉前一条。", true));
                }
            }

            if (!chem.blendable)
            {
                issues.Add(new Issue(def.id, "有成分表但 blendable=false —— 能提炼却标了不可研磨，是矛盾数据。", false));
            }
        }

        /// <summary>拼成一段能直接 Debug.Log 的文本。没问题时返回空串。</summary>
        public static string Report(List<Issue> issues)
        {
            if (issues == null || issues.Count == 0) return "";

            var sb = new StringBuilder();
            int errors = 0;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].isError) errors++;
                sb.AppendLine("  " + issues[i]);
            }
            sb.Insert(0, "[CatalogValidator] " + issues.Count + " 条问题（错误 " + errors + "）：\n");
            return sb.ToString();
        }
    }
}
