using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 检测读数窗口：拿探针点一下容器，弹出来的那张化验单。
    ///
    /// **它不属于任何物品**。机器面板挂在机器身上（关掉再开会回到同一台），
    /// 这张单子不一样 —— 它是"刚才那一下读数"，没有状态、没有主、关掉就没了。
    /// 所以它是窗口层上的一个独立窗口，一次只留一张（再点另一个容器就换掉）。
    ///
    /// **行数是真实的**。机器面板那边因为排版只跑一次，得预建 10 行再折叠；
    /// 这里是"新建一个 UI"，读到几条就建几行，高度跟着内容走 —— 这也是它比
    /// 复用机器面板更合适的原因：探针读到什么，窗口就多大。
    ///
    /// 数据全部来自 <see cref="LiquidAnalysis"/>，本类只管摆。
    ///
    /// **它不判断有毒没毒**。仪器把读到的成分列出来就够了 ——
    /// 「这瓶能不能喝」是玩家拿配方和常识去决定的事，不该由一个数字替他说。
    /// </summary>
    public sealed class AnalysisWindow
    {
        // ─────────── 版式 ───────────
        private const int PadX = 9;
        private const int PadY = 7;

        private const int NameCol = 78;
        private const int AmountCol = 58;
        private const int ShareCol = 34;
        private const int ColGap = 6;

        private const int RowH = 15;
        private const int RowStep = RowH + 4;
        private const int RuleH = 1;
        private const float FontSize = 12f;

        /// <summary>三列加起来再加两个间隔 —— 窗口内容宽度。160px 上下，不会比 tooltip 宽太多。</summary>
        private const int ColTotal = NameCol + ColGap + AmountCol + ColGap + ShareCol;

        // ─────────── 当前实例 ───────────
        //
        // 交互层是静态的（ItemInteractions 全局注册），拿不到"哪个 InventoryPanel 建了窗口"。
        // 所以窗口自己登记一个当前实例，交互只要能 Request 到它就行；没有实例（还没建、
        // 或者正在跑测试）时 Request 返回 false，交互层就当这次没做成。

        private static AnalysisWindow active;

        public static void Bind(AnalysisWindow window) { active = window; }
        public static void Unbind(AnalysisWindow window) { if (ReferenceEquals(active, window)) active = null; }

        /// <summary>开一张读数单。没有可用窗口时返回 false（不抛）。</summary>
        public static bool Request(GameItem container)
        {
            return active != null && active.Open(container);
        }

        /// <summary>收掉当前那张（关背包 / 切场景时调）。</summary>
        public static void RequestClose()
        {
            if (active != null) active.Close();
        }

        // ─────────── 实例 ───────────

        private PixelWindow window;
        private TreeNodeRender body;
        private GameItem target;

        private readonly List<TMP_Text> names = new List<TMP_Text>();
        private readonly List<TMP_Text> amounts = new List<TMP_Text>();
        private readonly List<TMP_Text> shares = new List<TMP_Text>();
        private TMP_Text headline;
        private TMP_Text purity;
        private TMP_Text verdict;
        private int rowCount = -1;

        /// <summary>
        /// 上一次刷出来的内容指纹。**Tick 每帧都跑**，不先比一下就每帧重读一遍成分表、
        /// 建两个 List —— 窗口开着的时候玩家可能什么也没干，那些分配全是白烧的。
        /// 用哈希而不是拼字符串，就是为了这条路上一分钱都不花。
        /// </summary>
        private uint lastFingerprint;

        public bool isOpen { get { return window != null && window.isVisible; } }
        public GameItem current { get { return target; } }

        /// <summary>
        /// 打开（或换成）一张读数单。返回 false 表示这次没能开出来（UI 还没就绪 / 目标不是容器）。
        ///
        /// 同一件容器再点一次不重建 —— 只刷新数字。玩家连着戳同一瓶水不该看到窗口跳一下。
        /// </summary>
        public bool Open(GameItem container)
        {
            if (container == null || !LiquidSystem.IsContainer(container)) return false;

            if (window != null && ReferenceEquals(target, container))
            {
                window.ToFront();
                Refresh();
                lastFingerprint = Fingerprint(container);
                return true;
            }

            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null)
            {
                // 没 UI 环境（单元测试、加载中还早）就当没做成，别抛。
                // 注意这句在 Close() 之前：开不出来的时候不该先把原来那张关掉。
                Debug.LogWarning("[PSInventory] 读数窗口打不开：RenderHandler / windowRoot 还没就绪。");
                return false;
            }

            Close();

            target = container;

            window = new PixelWindow("检测 · " + container.GetDisplayName(), true);
            window.titleCentered = true;
            window.showCloseButton = true;
            // 叉和面板自己共用一个收尾入口：面板必须把 window 引用一起清掉，
            // 否则下一帧 Tick 会拿着一扇已经没了的窗继续跑。
            window.onClose = Close;

            body = window.inner;
            rowCount = -1;
            Build();
            Place();
            Refresh();
            lastFingerprint = Fingerprint(container);
            window.ToFront();
            return true;
        }

        public void Close()
        {
            PixelWindow w = window;

            window = null;
            body = null;
            target = null;
            rowCount = -1;
            lastFingerprint = 0u;
            names.Clear();
            amounts.Clear();
            shares.Clear();
            headline = null;
            purity = null;
            verdict = null;

            if (w != null) w.Destroy();
        }

        /// <summary>
        /// 每帧由 InventoryPanel 调。**实时**是这张单子的全部意义 ——
        /// 容器里的液体在它眼前变了（倒、蒸发、反应），读数就该跟着变。
        /// </summary>
        public void Tick()
        {
            if (window == null || body == null || target == null) return;

            // 容器被用掉 / 从容器里拿走了，这张单子读的就是一件不在场的东西 —— 收掉。
            // 不收的话它会一直显示最后那一次读数，看上去像还能用。
            if (target.destroyed || target.parentInventory == null)
            {
                Close();
                return;
            }

            uint fp = Fingerprint(target);
            if (fp == lastFingerprint) return;

            lastFingerprint = fp;
            Refresh();
        }

        // ─────────── 建 / 摆 ───────────

        /// <summary>
        /// 一次成型：读一遍当前成分，按条数建行，再把窗口尺寸定下来。
        /// 行数是"这一次读到的条数"，不是上限 —— 见类注释。
        /// </summary>
        private void Build()
        {
            if (window == null || body == null) return;

            List<AnalysisRow> rows = LiquidAnalysis.Read(target);
            rowCount = rows.Count;

            int y = PadY;

            headline = MakeText(body, PadX, y, ColTotal, RowH, string.Empty, UISettings.textColor,
                                FontSize, TextAlignmentOptions.TopLeft);
            y += RowStep;

            // 水质一行。放在"共 12 ml"下面、明细上面 —— 它和总量一样是<b>整瓶</b>的属性，
            // 不属于任何一条成分。成分表回答"里面有什么"，这一行回答"这算不算好水"。
            purity = MakeText(body, PadX, y, ColTotal, RowH, string.Empty, UISettings.textColor,
                              FontSize, TextAlignmentOptions.TopLeft);
            y += RowStep;

            // 一条 1px 的线，把"总量"和"明细"分开。用底色而不是描边，和机器面板一致。
            TreeNodeRender rule = TreeNodeRender.Spawn();
            if (rule != null)
            {
                rule.SetParent(body);
                rule.CacheImage(RenderHandler.current != null ? RenderHandler.current.whiteSquare : null,
                                UISettings.cellWall, false);
                rule.rectTransform.sizeDelta = new Vector2(ColTotal, RuleH);
                rule.rectTransform.anchoredPosition = new Vector2(PadX, -y);
            }
            y += RuleH + 5;

            for (int i = 0; i < rows.Count; i++)
            {
                names.Add(MakeText(body, PadX, y, NameCol, RowH, string.Empty, UISettings.textColor,
                                   FontSize, TextAlignmentOptions.TopLeft));
                amounts.Add(MakeText(body, PadX + NameCol + ColGap, y, AmountCol, RowH, string.Empty,
                                     UISettings.textColor, FontSize, TextAlignmentOptions.TopRight));
                shares.Add(MakeText(body, PadX + NameCol + ColGap + AmountCol + ColGap, y, ShareCol, RowH,
                                    string.Empty, UISettings.textColor, FontSize, TextAlignmentOptions.TopRight));
                y += RowStep;
            }

            // 一行都没有时也要有个东西占位，否则窗口标题下面直接是结论，看着像坏了
            if (rows.Count == 0) y += RowStep;

            y += 4;
            verdict = MakeText(body, PadX, y, ColTotal, RowH, string.Empty, UISettings.textColor,
                               FontSize, TextAlignmentOptions.TopLeft);
            y += RowH;

            window.ResizePixels(ColTotal + PadX * 2, y + PadY + UISettings.titleHeight);
        }

        /// <summary>
        /// 窗口层中间偏上。不用 PixelWindow.Center()：那个方法是按另一种锚点算的，
        /// 在这里会把窗口推到画布外（照 MachinePanel.PlaceWindow 的做法）。
        /// </summary>
        private void Place()
        {
            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null || window == null) return;

            Rect area = rh.windowRoot.rectTransform.rect;

            // 默认离顶 120。但成分多的时候这张单子会长到两百多像素，
            // 不夹一下底部会跑出屏幕 —— 那时候玩家只能拖回来，很别扭。
            float y = area.yMax - 120f;
            float minY = area.yMin + window.heightPixels + 12f;
            if (y < minY) y = minY;

            window.SetPosition(
                Mathf.Round(area.xMin + (area.width - window.widthPixels) * 0.5f),
                Mathf.Round(y));
        }

        // ─────────── 刷 ───────────

        /// <summary>
        /// 重读一遍，把字换掉。
        ///
        /// 条数变了就整张重建：行是节点，改数量得增删节点，而这张单子的尺寸也跟着行数走，
        /// 与其原地调尺寸不如重开一张。这种事只会在"窗口开着时有人往瓶里倒了东西"发生。
        /// </summary>
        private void Refresh()
        {
            if (window == null || body == null || target == null) return;

            List<AnalysisRow> rows = LiquidAnalysis.Read(target);

            if (rows.Count != rowCount)
            {
                // 先接住目标：Close() 会把它清空，之后还要用它重开一张
                GameItem keep = target;
                float x = window.rectTransform.anchoredPosition.x;
                float y = window.rectTransform.anchoredPosition.y;

                Close();
                // 重开之后把位置放回原处，别让窗口在玩家眼前跳一格
                if (!Open(keep)) return;
                window.SetPosition(x, y);
                return;
            }

            if (headline != null)
            {
                int total = ToMl(LiquidSystem.TotalUl(target));
                int capacity = ToMl(LiquidSystem.CapacityUl(target));

                // 和 tooltip 那一行用同一个写法，免得同一个数在两处长得不一样
                string text = "共 " + LiquidAnalysis.Gauge(total, capacity);

                // 温度只在离开常温时写 —— 和 DescribeItem 一个判断，免得每张单子都挂个 20°C
                float temp = LiquidSystem.TemperatureOf(target);
                if (Mathf.Abs(temp - LiquidContainerState.RoomTempC) >= 1f)
                {
                    text += "　·　" + Mathf.RoundToInt(temp) + "°C";
                }

                if (headline.text != text) headline.text = text;
                headline.color = UISettings.textColor;
            }

            if (purity != null)
            {
                // 空瓶不写水质：下面那行已经在说「瓶里没有可读的东西」，
                // 再补一句「不含水」是重复的噪音。
                string text = rows.Count == 0 ? string.Empty : "水质　" + WaterPurity.Describe(target);
                if (purity.text != text) purity.text = text;
                purity.color = UISettings.textColor;
            }

            for (int i = 0; i < names.Count; i++)
            {
                bool has = i < rows.Count;

                if (names[i] != null)
                {
                    string name = has ? rows[i].name : string.Empty;
                    if (names[i].text != name) names[i].text = name;
                    names[i].color = UISettings.textColor;
                }
                if (amounts[i] != null)
                {
                    string amount = has ? LiquidAnalysis.Ml(rows[i].microLiters) + " ml" : string.Empty;
                    if (amounts[i].text != amount) amounts[i].text = amount;
                }
                if (shares[i] != null)
                {
                    string share = has ? Mathf.RoundToInt(rows[i].percent * 100f) + "%" : string.Empty;
                    if (shares[i].text != share) shares[i].text = share;
                }
            }

            if (verdict != null)
            {
                // 空瓶才说话。有读数的时候这一行留空 —— 它原来放的是毒检结论，已经撤掉。
                string text = rows.Count == 0 ? "瓶里没有可读的东西。" : string.Empty;
                if (verdict.text != text) verdict.text = text;
                verdict.color = Dim(UISettings.textColor);
            }
        }

        // ─────────── 小工具 ───────────

        private static TMP_Text MakeText(TreeNodeRender parent, int x, int y, int width, int height,
                                         string content, Color color, float size, TextAlignmentOptions align)
        {
            if (parent == null) return null;

            TreeNodeRender node = TreeNodeRender.SpawnText();
            if (node == null || node.text == null) return null;

            node.SetParent(parent);
            node.rectTransform.sizeDelta = new Vector2(width, height);
            node.rectTransform.anchoredPosition = new Vector2(x, -y);

            TMP_Text tmp = node.text;
            tmp.text = content;
            tmp.color = color;
            tmp.fontSize = size;
            tmp.alignment = align;
            // 富文本关掉：成分名里出现 < > 不该被当成标签吃掉
            tmp.richText = false;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;

            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) tmp.font = font;
            return tmp;
        }

        /// <summary>µl → ml（四舍五入）。窗口上的数字只到整数毫升。</summary>
        private static int ToMl(int microLiters)
        {
            return (microLiters + LiquidMix.UlPerMl / 2) / LiquidMix.UlPerMl;
        }

        /// <summary>
        /// 内容指纹：总量 + 每种成分的量 + 温度。FNV-1a，不分配字符串。
        ///
        /// 不把 id 的完整字符串拼进来 —— <c>string.GetHashCode</c> 已经算过一遍内容，
        /// 这里只需要"变没变"，不需要"变成什么"。
        /// </summary>
        private static uint Fingerprint(GameItem container)
        {
            LiquidContainerState state = LiquidSystem.State(container);
            if (state == null) return 0u;

            uint h = 2166136261u;
            h = (h ^ (uint)LiquidSystem.TotalUl(container)) * 16777619u;
            h = (h ^ (uint)Mathf.RoundToInt(LiquidSystem.TemperatureOf(container))) * 16777619u;

            for (int i = 0; i < state.contents.Count; i++)
            {
                LiquidAmount a = state.contents[i];
                if (a == null) continue;
                h = (h ^ (uint)a.microLiters) * 16777619u;
                h = (h ^ (uint)(a.id != null ? a.id.GetHashCode() : 0)) * 16777619u;
            }
            return h;
        }

        private static Color Dim(Color32 color)
        {
            return new Color32(color.r, color.g, color.b, 140);
        }
    }
}
