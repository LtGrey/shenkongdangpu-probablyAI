using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 手册窗口：双击一本书翻开来，看这一章该怎么做。
    ///
    /// ── 它和机器面板/读数单的区别 ──
    /// 机器面板挂在机器身上（关掉再开回到同一台），读数单跟着某个容器的实时状态走。
    /// 这本书两样都不是：<b>内容是静态的</b> —— 一条配方就是那几步，倒多少、烧多少度、
    /// 什么时候必须干透，从开局到通关一个字都不会变。
    /// 所以它不 Tick、不比对指纹、不重建，开一次摆完就完事。
    ///
    /// ── 一次只留一本 ──
    /// 背包里可能同时有几本书（跨关带过来的），但同时读两本没意义，而且两扇窗叠在一起
    /// 会挡住货舱。所以再双击另一本 = 换成那一本。
    ///
    /// ── 排版全靠 <see cref="GuideMetrics"/> ──
    /// 行高、留白、折行宽度都在 Core 里定义，窗口这一层只管照着数摆节点，
    /// 不自己算高度 —— 算两遍必然有一天两边不一致（正文被裁掉半行就是这么来的）。
    /// </summary>
    public sealed class GuideWindow
    {
        private const float SubtitleSize = 10f;
        private const float StepSize = 11f;
        private const float NoteSize = 10f;

        private PixelWindow window;
        private TreeNodeRender body;
        private GameItem target;

        public bool isOpen { get { return window != null && window.isVisible; } }
        public GameItem current { get { return target; } }

        /// <summary>
        /// 翻开一本。已经是这本就合上（双击当开关用 —— 再双击一次关掉，
        /// 比"必须去点右上角那个叉"少一次瞄准）。
        ///
        /// 返回 false = 这次没做成（不是手册 / UI 还没就绪），调用方据此决定要不要吞掉双击。
        /// </summary>
        public bool Toggle(GameItem book)
        {
            if (!GuideBookTrait.IsGuide(book)) return false;

            if (window != null && ReferenceEquals(target, book))
            {
                Close();
                return true;
            }
            return Open(book);
        }

        public bool Open(GameItem book)
        {
            if (!GuideBookTrait.IsGuide(book)) return false;

            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null)
            {
                // 没 UI 环境（单元测试、加载中还早）就当没做成，别抛 —— 和 AnalysisWindow 一致。
                Debug.LogWarning("[PSInventory] 手册窗口打不开：RenderHandler / windowRoot 还没就绪。");
                return false;
            }

            Close();

            target = book;
            ChemProcedure procedure = GuideBookTrait.Resolve(book);

            window = new PixelWindow(GuideBook.Title(procedure), true);
            window.titleCentered = true;
            window.showCloseButton = true;
            // 叉和自己共用一个收尾入口：必须把 window 引用一起清掉，
            // 否则下次 Toggle 会拿着一扇已经没了的窗去比 ReferenceEquals。
            window.onClose = Close;

            body = window.inner;
            Build(procedure);
            Place();
            window.ToFront();
            return true;
        }

        public void Close()
        {
            PixelWindow w = window;
            window = null;
            body = null;
            target = null;
            if (w != null) w.Destroy();
        }

        // ─────────── 建 / 摆 ───────────

        private void Build(ChemProcedure procedure)
        {
            if (window == null || body == null) return;

            List<GuideLine> lines = GuideBook.Read(procedure);
            int y = GuideMetrics.PadY;

            for (int i = 0; i < lines.Count; i++)
            {
                GuideLine line = lines[i];

                switch (line.kind)
                {
                    case GuideLineKind.Empty:
                        y += GuideMetrics.EmptyH;
                        break;

                    case GuideLineKind.Rule:
                        y += GuideMetrics.RuleAbove;
                        MakeRule(y);
                        y += GuideMetrics.RuleH + GuideMetrics.RuleBelow;
                        break;

                    case GuideLineKind.Subtitle:
                        MakeText(y, GuideMetrics.SubtitleH, line.text, Dim(UISettings.textColor), SubtitleSize);
                        y += GuideMetrics.SubtitleH;
                        break;

                    case GuideLineKind.Step:
                        y += GuideMetrics.StepGap;
                        MakeText(y, GuideMetrics.StepH, line.text, UISettings.textColor, StepSize);
                        y += GuideMetrics.StepH;
                        break;

                    case GuideLineKind.Note:
                        MakeText(y, GuideMetrics.NoteH, line.text, Dim(UISettings.textColor), NoteSize);
                        y += GuideMetrics.NoteH;
                        break;

                    case GuideLineKind.Summary:
                        MakeText(y, GuideMetrics.SummaryH, line.text, UISettings.textColor, NoteSize);
                        y += GuideMetrics.SummaryH;
                        break;
                }
            }

            window.ResizePixels(GuideMetrics.WindowW, y + GuideMetrics.PadY + UISettings.titleHeight);
        }

        /// <summary>1px 分隔线。用底色画而不是描边，和读数单、机器面板一个做法。</summary>
        private void MakeRule(int y)
        {
            TreeNodeRender rule = TreeNodeRender.Spawn();
            if (rule == null) return;

            rule.SetParent(body);
            rule.CacheImage(RenderHandler.current != null ? RenderHandler.current.whiteSquare : null,
                            UISettings.cellWall, false);
            rule.rectTransform.sizeDelta = new Vector2(GuideMetrics.TextW, GuideMetrics.RuleH);
            rule.rectTransform.anchoredPosition = new Vector2(GuideMetrics.PadX, -y);
        }

        private TMP_Text MakeText(int y, int height, string content, Color color, float size)
        {
            if (body == null) return null;

            TreeNodeRender node = TreeNodeRender.SpawnText();
            if (node == null || node.text == null) return null;

            node.SetParent(body);
            node.rectTransform.sizeDelta = new Vector2(GuideMetrics.TextW, height);
            node.rectTransform.anchoredPosition = new Vector2(GuideMetrics.PadX, -y);

            TMP_Text tmp = node.text;
            tmp.text = content;
            tmp.color = color;
            tmp.fontSize = size;
            tmp.alignment = TextAlignmentOptions.TopLeft;
            // 正文已经按 MaxUnits 折好了行，这里再开自动折行等于折两遍 ——
            // TMP 折出来的行数和 GuideMetrics.HeightOf 算的对不上，最后一行就会被切。
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.richText = false;
            tmp.raycastTarget = false;

            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) tmp.font = font;
            return tmp;
        }

        /// <summary>
        /// 窗口层中间偏上。和读数单同一套摆法（不用 PixelWindow.Center：
        /// 那个方法是按另一种锚点算的，在这里会把窗口推出画布）。
        /// 高度夹一下：手册比读数单长，不夹的话底部会落到屏幕外面。
        /// </summary>
        private void Place()
        {
            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null || window == null) return;

            Rect area = rh.windowRoot.rectTransform.rect;

            float y = area.yMax - 96f;
            float minY = area.yMin + window.heightPixels + 8f;
            if (y < minY) y = minY;

            window.SetPosition(
                Mathf.Round(area.xMin + (area.width - window.widthPixels) * 0.5f),
                Mathf.Round(y));
        }

        private static Color Dim(Color32 color)
        {
            return new Color32(color.r, color.g, color.b, 150);
        }
    }
}
