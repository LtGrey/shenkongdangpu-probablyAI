using System.Collections.Generic;
using System.Text;

namespace PSInventory.Core
{
    /// <summary>手册正文一行的种类。窗口只按种类决定字号/颜色/行高，不认业务。</summary>
    public enum GuideLineKind
    {
        /// <summary>章节副标题（出处 + 共几步）。</summary>
        Subtitle,
        /// <summary>步骤标题：序号 + 种类 + 机器 + 条件。</summary>
        Step,
        /// <summary>步骤说明（手册原话，已折行）。</summary>
        Note,
        /// <summary>成型条件一览。</summary>
        Summary,
        /// <summary>分隔线。</summary>
        Rule,
        /// <summary>空行（留白，不画东西）。</summary>
        Empty,
    }

    public struct GuideLine
    {
        public GuideLineKind kind;
        public string text;
    }

    /// <summary>
    /// 手册正文。纯函数，只吃 <see cref="ChemProcedure"/>，不碰任何 UI ——
    /// 所以 pstest 能直接验"第一章的书里写了什么"，不用开 Unity。
    ///
    /// ── 为什么不直接显示 <see cref="ChemStep.Describe"/> ──
    /// 那个是给日志和校验器看的，里面是 <c>heating_plate</c> 这种 id、
    /// 用全角空格硬拼的字段串。玩家读的是"加热器 · ≥110~130°C"。
    /// 两者的读者不同，所以是两个函数：Describe 求准，这里求读得懂。
    ///
    /// ── 折行自己算 ──
    /// 和 <see cref="TooltipContent.maxChars"/> 一个路数：按半角字符数估。
    /// 交给 TMP 自动折行更省事，但那样"这一行多高"就得到运行时才知道，
    /// 而窗口高度是按行数一次算死的 —— 测量一旦偏一点，正文就会被窗口裁掉。
    /// 全角算 1、半角算 0.5，中文排版里这个估算足够准。
    /// </summary>
    public static class GuideBook
    {
        /// <summary>一行能装几个全角字。正文宽 340px、字号 10，取 30 是留了一点余量。</summary>
        public const int MaxUnits = GuideMetrics.MaxUnits;

        /// <summary>窗口标题：书名叫什么、这一章叫什么。</summary>
        public static string Title(ChemProcedure procedure)
        {
            if (procedure == null) return "化学入门指南";
            return "化学入门指南 · " + procedure.displayName;
        }

        /// <summary>
        /// 翻到某一页。procedure 为 null 时给目录（沙盒关、或者配方表还没加载）。
        /// </summary>
        public static List<GuideLine> Read(ChemProcedure procedure)
        {
            return procedure == null ? ReadIndex() : ReadProcedure(procedure);
        }

        /// <summary>目录页：手册里记着哪几条配方。每条的箭头链直接用 Describe 拼。</summary>
        public static List<GuideLine> ReadIndex()
        {
            var lines = new List<GuideLine>();
            Add(lines, GuideLineKind.Subtitle, "这一关没有指定配方。");
            Add(lines, GuideLineKind.Empty, null);
            Add(lines, GuideLineKind.Step, "手册里记着三条配方：");

            IReadOnlyList<ChemProcedure> all = ChemProcedureDirectory.All;
            for (int i = 0; i < all.Count; i++)
            {
                ChemProcedure p = all[i];
                if (p == null) continue;
                AddWrapped(lines, GuideLineKind.Note, "· " + p.Describe());
            }

            Add(lines, GuideLineKind.Empty, null);
            AddWrapped(lines, GuideLineKind.Note, "（在章节关里翻开这本书，会显示那一章的做法）");
            return lines;
        }

        private static List<GuideLine> ReadProcedure(ChemProcedure procedure)
        {
            var lines = new List<GuideLine>();

            int steps = procedure.steps != null ? procedure.steps.Count : 0;
            string subtitle = string.IsNullOrEmpty(procedure.sourceNote) ? string.Empty : procedure.sourceNote;
            subtitle = subtitle + "　共 " + steps + " 步";
            Add(lines, GuideLineKind.Subtitle, subtitle.Trim());
            Add(lines, GuideLineKind.Empty, null);

            for (int i = 0; i < steps; i++)
            {
                ChemStep step = procedure.steps[i];
                if (step == null) continue;

                AddWrapped(lines, GuideLineKind.Step, StepHead(i + 1, step));
                if (!string.IsNullOrEmpty(step.note))
                {
                    AddWrapped(lines, GuideLineKind.Note, "　" + step.note);
                }
            }

            Add(lines, GuideLineKind.Rule, null);
            AddWrapped(lines, GuideLineKind.Summary, FinishSummary(procedure));
            AddWrapped(lines, GuideLineKind.Summary,
                      "产出　" + ItemName(procedure.productItemId));
            return lines;
        }

        /// <summary>
        /// 一步的标题行：<c>2　加热反应 · 加热器　≥110~130°C　乙醇 ×3~6　（可选）</c>。
        /// 条件按"温度 → 溶剂 → 可选"排 —— 和玩家操作机器的顺序一致。
        /// </summary>
        public static string StepHead(int index, ChemStep step)
        {
            if (step == null) return string.Empty;

            var sb = new StringBuilder();
            sb.Append(index).Append("　").Append(ChemProcedureRules.StepKindName(step.kind));
            sb.Append(" · ").Append(MachineName(step.machineItemId));

            if (step.tempMaxC > 0f)
            {
                sb.Append("　").Append(step.tempMinC.ToString("0")).Append("~")
                  .Append(step.tempMaxC.ToString("0")).Append("°C");
            }
            else if (step.tempMinC > 0f)
            {
                sb.Append("　≥").Append(step.tempMinC.ToString("0")).Append("°C");
            }

            if (step.solventFactorMin > 0f)
            {
                string solvent = LiquidName(step.solventLiquidId);
                if (!string.IsNullOrEmpty(solvent)) sb.Append("　").Append(solvent).Append(' ');
                sb.Append("×").Append(step.solventFactorMin.ToString("0.#"));
                if (step.solventFactorMax > 0f) sb.Append("~").Append(step.solventFactorMax.ToString("0.#"));
            }

            if (!step.required) sb.Append("　（可选）");
            return sb.ToString();
        }

        /// <summary>
        /// 成型那一行。三个判据和 <see cref="ChemProcedureRules.BlockedReason"/> 一一对应：
        /// 量够不够、干没干、活性成分在不在。手册写在最后，因为它们同时管着这三件事。
        /// </summary>
        public static string FinishSummary(ChemProcedure procedure)
        {
            var sb = new StringBuilder("成型　液体 ≥");
            sb.Append(((procedure.requiredVolumeUl + LiquidMix.UlPerMl / 2) / LiquidMix.UlPerMl))
              .Append("ml");

            if (procedure.requireDry) sb.Append("　必须干透");

            string active = LiquidName(procedure.activeLiquidId);
            if (!string.IsNullOrEmpty(active)) sb.Append("　活性成分：").Append(active);
            return sb.ToString();
        }

        /// <summary>机器 id → 中文名。查不到（或者根本没填）就说清楚，别把 id 甩给玩家。</summary>
        public static string MachineName(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return "（暂无机器）";
            ItemDefinition def = ItemDirectory.Get(itemId);
            return def != null && !string.IsNullOrEmpty(def.displayName) ? def.displayName : itemId;
        }

        /// <summary>液体 id → 中文名。</summary>
        public static string LiquidName(string liquidId)
        {
            if (string.IsNullOrEmpty(liquidId)) return string.Empty;
            LiquidDefinition def = LiquidDirectory.Get(liquidId);
            return def != null && !string.IsNullOrEmpty(def.displayName) ? def.displayName : liquidId;
        }

        private static string ItemName(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return "—";
            ItemDefinition def = ItemDirectory.Get(itemId);
            return def != null && !string.IsNullOrEmpty(def.displayName) ? def.displayName : itemId;
        }

        // ─────────── 内部：加行 + 折行 ───────────

        private static void Add(List<GuideLine> lines, GuideLineKind kind, string text)
        {
            lines.Add(new GuideLine { kind = kind, text = text ?? string.Empty });
        }

        /// <summary>加一段可能要折行的正文。折出来的每一行都是独立一行，行高统一。</summary>
        private static void AddWrapped(List<GuideLine> lines, GuideLineKind kind, string text)
        {
            List<string> parts = WrapText(text, MaxUnits);
            for (int i = 0; i < parts.Count; i++) Add(lines, kind, parts[i]);
        }

        /// <summary>
        /// 按"半角字符数"折行。全角 1、半角 0.5；行首不放全角标点（把上一行的最后一个字挤下来）。
        /// 空行（\n）单独成段 —— note 里偶尔有手写的换行，别把它吃掉。
        /// </summary>
        public static List<string> WrapText(string text, int maxUnits)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;
            if (maxUnits < 2) maxUnits = 2;

            var sb = new StringBuilder();
            double width = 0.0;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '\n')
                {
                    result.Add(sb.ToString());
                    sb.Length = 0;
                    width = 0.0;
                    continue;
                }

                double unit = c < 0x80 ? 0.5 : 1.0;

                if (width + unit > maxUnits + 0.0001 && sb.Length > 0)
                {
                    result.Add(sb.ToString());
                    sb.Length = 0;
                    width = 0.0;

                    // 行首避头点：这个字符本身就是标点时，把它连同上一行的最后一个字一起搬下来。
                    if (IsLeadingForbidden(c) && result.Count > 0)
                    {
                        string prev = result[result.Count - 1];
                        if (prev.Length > 1)
                        {
                            result[result.Count - 1] = prev.Substring(0, prev.Length - 1);
                            sb.Append(prev[prev.Length - 1]);
                            width = prev[prev.Length - 1] < 0x80 ? 0.5 : 1.0;
                        }
                    }
                }

                sb.Append(c);
                width += unit;
            }

            if (sb.Length > 0) result.Add(sb.ToString());
            return result;
        }

        /// <summary>不能出现在行首的标点（中文避头尾规则里最常踩的那几个）。</summary>
        private static bool IsLeadingForbidden(char c)
        {
            switch (c)
            {
                case '，': case '。': case '、': case '；': case '：':
                case '？': case '！': case '）': case '」': case '』':
                case '·': case '…':
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// 手册窗口的版式常数 —— <b>放在 Core 里、和渲染代码分开</b>，只有它一个来源。
    ///
    /// 理由不是"洁癖"：窗口高度是按行数一次算死的（见 <see cref="GuideBook"/> 的折行说明），
    /// 一旦排版的数和折行的数对不上，正文就会被窗口裁掉 —— 而且是运行时才看得见的裁。
    /// 把常数和 <see cref="HeightOf"/> 放在 Core，pstest 就能在不开 Unity 的情况下
    /// 断言"这三章的手册都装得进一屏"。窗口那边只是照着这些数摆节点。
    ///
    /// 一屏有多高：像素画布是 480×270（960×540 参考分辨率 ÷ 整数倍缩放），
    /// 手册窗口允许占 250 —— 留下标题栏和边距的余量。
    /// </summary>
    public static class GuideMetrics
    {
        public const int PadX = 10;
        public const int PadY = 6;

        /// <summary>正文宽。340 是在 480 宽的画布上留一半给货舱之后还读得舒服的数。</summary>
        public const int TextW = 340;
        public const int MaxUnits = 30;

        public const int SubtitleH = 13;
        public const int StepH = 15;
        public const int NoteH = 11;
        public const int SummaryH = 13;

        /// <summary>空行的高度（比一行正文矮一点，只当留白用）。</summary>
        public const int EmptyH = 4;

        /// <summary>步骤之间的额外间隔。步骤靠这个间隙分组，不靠空行。</summary>
        public const int StepGap = 4;

        public const int RuleH = 1;
        public const int RuleAbove = 3;
        public const int RuleBelow = 3;

        /// <summary>窗口内容宽（正文 + 左右留白）。</summary>
        public const int WindowW = TextW + PadX * 2;

        /// <summary>
        /// 按行算出内容高度（不含标题栏）。和窗口里那一串 <c>y +=</c> 必须一一对应 ——
        /// 改一边忘了另一边，表现就是最后一行被切掉半截。
        /// </summary>
        public static int HeightOf(List<GuideLine> lines)
        {
            if (lines == null || lines.Count == 0) return PadY * 2;

            int y = PadY;
            for (int i = 0; i < lines.Count; i++)
            {
                switch (lines[i].kind)
                {
                    case GuideLineKind.Empty: y += EmptyH; break;
                    case GuideLineKind.Rule: y += RuleAbove + RuleH + RuleBelow; break;
                    case GuideLineKind.Subtitle: y += SubtitleH; break;
                    case GuideLineKind.Step: y += StepGap + StepH; break;
                    case GuideLineKind.Note: y += NoteH; break;
                    case GuideLineKind.Summary: y += SummaryH; break;
                }
            }
            return y + PadY;
        }
    }
}
