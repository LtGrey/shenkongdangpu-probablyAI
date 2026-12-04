using System.Collections.Generic;
using System.Text;

namespace PSInventory.Core
{
    /// <summary>
    /// tooltip 的语义配色。用十六进制字符串而不是 Color32，是因为最终要塞进
    /// TMP 的 &lt;color=#RRGGBB&gt; 标签里 —— 中间再转一道只是多一层出错的余地。
    ///
    /// 「颜色即语义」是从原游戏抄的一条（RenderHandler.ColorPalette）：
    /// 玩家扫一眼颜色就知道这块是警告还是数值，不用逐字读。
    /// </summary>
    public static class TooltipPalette
    {
        /// <summary>标题（物品名）。最亮。</summary>
        public const string Title = "#E2E8F0";
        /// <summary>正文。</summary>
        public const string Body = "#B2C2D2";
        /// <summary>次要信息 / 标签名。压暗，不抢视线。</summary>
        public const string Dim = "#7A8798";
        /// <summary>数值（价格、数量）。</summary>
        public const string Value = "#E9C46A";
        /// <summary>正向状态。</summary>
        public const string Positive = "#6EC882";
        /// <summary>警告 / 违禁品。</summary>
        public const string Negative = "#E85454";
        /// <summary>类型标签（普通）。</summary>
        public const string Accent = "#6FC7B7";
    }

    /// <summary>
    /// tooltip 的一行。
    ///
    /// 为什么是「行」而不是一整段字符串：原版 RichTextBuilder 就是按行攒的
    /// （AddLine / NextLine / Build），因为行是唯一能同时承载
    /// 「颜色 + 粗斜体 + 缩进 + 前后间距」的最小单位。一整段字符串做不到这些。
    /// </summary>
    public struct TooltipLine
    {
        public string text;
        public string color;
        public bool bold;
        public bool italic;
        /// <summary>左侧缩进（半角空格数）。</summary>
        public int indent;

        public static TooltipLine Make(string text, string color, bool bold = false, bool italic = false, int indent = 0)
        {
            return new TooltipLine
            {
                text = text ?? string.Empty,
                color = color ?? TooltipPalette.Body,
                bold = bold,
                italic = italic,
                indent = indent,
            };
        }
    }

    /// <summary>
    /// 一次 tooltip 的完整内容。拼装期只往这里塞行，渲染期一次性转成富文本。
    ///
    /// 取舍：这一版渲染是「单个 TMP + 富文本标签」，不是「每行一个节点」。
    ///  · 好处：弹出时只改一个字符串，不重建节点；折行和中文排版全交给 TMP。
    ///  · 代价：做不到「左边标签、右边数值」的左右对齐，也塞不进进度条和图标。
    /// 要那些的时候，把 ToRichText() 换成逐行生成 TreeNodeRender 即可，
    /// 行模型不用动 —— 这也是为什么先定行模型、而不是直接拼字符串。
    /// </summary>
    public sealed class TooltipContent
    {
        private readonly List<TooltipLine> lines = new List<TooltipLine>();

        /// <summary>折行宽度（半角字符数）。中文按 1 个算，英文按 0.5 算，是个估算值。</summary>
        public int maxChars = 34;

        public IReadOnlyList<TooltipLine> Lines { get { return lines; } }
        public int lineCount { get { return lines.Count; } }
        public bool isEmpty { get { return lines.Count == 0; } }

        public TooltipContent Clear()
        {
            lines.Clear();
            return this;
        }

        /// <summary>
        /// 加一行。注意 <paramref name="text"/> 里**可以自带 TMP 标签**
        /// （AddRow 就这么用）：外层只会补一层 color，内层标签会覆盖它，不会打架。
        /// </summary>
        public TooltipContent Add(string text, string color = null, bool bold = false, bool italic = false, int indent = 0)
        {
            if (string.IsNullOrEmpty(text)) return this;
            lines.Add(TooltipLine.Make(text, color, bold, italic, indent));
            return this;
        }

        /// <summary>加一行「标签 + 值」：标签压暗、值高亮，同一行里两段颜色。</summary>
        public TooltipContent AddRow(string label, string value, string valueColor = null)
        {
            if (string.IsNullOrEmpty(label)) return Add(value, valueColor);
            if (string.IsNullOrEmpty(value)) return Add(label, TooltipPalette.Dim);

            string text = "<color=" + TooltipPalette.Dim + ">" + label + "</color> " +
                          "<color=" + (valueColor ?? TooltipPalette.Body) + ">" + value + "</color>";
            return Add(text);
        }

        /// <summary>空行。渲染成一行高的空白，用来分组。</summary>
        public TooltipContent AddGap()
        {
            lines.Add(TooltipLine.Make(string.Empty, TooltipPalette.Body));
            return this;
        }

        /// <summary>
        /// 拼成 TMP 富文本。
        ///
        /// 每行独立闭合颜色/粗体/斜体标签，不要想着「开一个 color 管好几行」——
        /// TMP 的标签是可以跨行的，但一旦某行漏了闭合，后面整段都会串色，
        /// 而且这种 bug 在看字符串的时候几乎发现不了。
        /// </summary>
        public string ToRichText()
        {
            if (lines.Count == 0) return string.Empty;

            var sb = new StringBuilder(256);
            for (int i = 0; i < lines.Count; i++)
            {
                TooltipLine line = lines[i];

                if (i > 0) sb.Append('\n');

                // 空行只留换行，不写标签 —— 少一串无用标签
                if (string.IsNullOrEmpty(line.text)) continue;

                sb.Append("<color=").Append(line.color).Append('>');
                if (line.bold) sb.Append("<b>");
                if (line.italic) sb.Append("<i>");

                for (int s = 0; s < line.indent; s++) sb.Append(' ');
                sb.Append(line.text);

                if (line.italic) sb.Append("</i>");
                if (line.bold) sb.Append("</b>");
                sb.Append("</color>");
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 一个 tooltip 片段。对应原游戏的 XxxHelper.CreateXxxTooltip。
    ///
    /// 契约只有一条：**自己判断要不要写**。拼装器不知道任何细节，
    /// 加一种新状态 = 加一个 section，主控一个字都不用改。
    /// 这是原版那 60 个 Helper 能堆得下的唯一原因。
    /// </summary>
    public interface ITooltipSection
    {
        void Append(TooltipContent content, GameItem item);
    }
}
