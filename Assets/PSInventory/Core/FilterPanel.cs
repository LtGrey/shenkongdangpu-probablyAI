using TMPro;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 过滤瓶的滤口面板：点开它、把滤材拖进那格、关掉就生效。
    ///
    /// ── 为什么要有这个面板 ──
    /// 第一版是"拖滤布到瓶子上就直接装上、双击直接拔出来"。行为等价，但**交互不等价**：
    /// 没有中间态，玩家不知道自己刚才那一下算不算成功；取下更是一个零反馈的手势
    /// （除了 tooltip 的数字变了，屏幕上什么都没动）。原版不是这样 —— 它把滤口做成容器的
    /// 内容窗口，看得见、拖得进、拖得出。这里就是补上这一层。
    ///
    /// ── 和 MachinePanel 的关系 ──
    /// 骨架同源但**故意不共用**：那边 1200 行里绝大部分是"栏 / 板 / 进度条 / 按钮"，
    /// 是为了摆下一台机器的七八个控件才长出来的。滤口只有一个槽加两行字，
    /// 硬套那套版式等于为了用现成的代码把一个三行界面写成三百行。
    /// 所以这里只用它那几件小原语（Place / MakeLabel / SpawnText），不复制它的栏式排版。
    ///
    /// ── 槽节点的归属 ──
    /// 槽活在物品身上（<see cref="LiquidContainerState.filterSlot"/>），面板只是把它摆出来。
    /// 关面板时把节点从窗口摘下来寄存到物品自己的节点下（<see cref="ParkSlot"/>），
    /// 所以关掉再打开、甚至拖着物品换窗口，槽里那块布都还在。
    /// 这条和 <see cref="MachinePanel.ParkSlots"/> 是同一套纪律。
    /// </summary>
    public sealed class FilterPanel
    {
        // 版式照 MachinePanel 的度量走，免得两个面板摆在一起像两个游戏做的。
        private const int BodyPad = 6;
        private const int LabelH = 11;
        private const int ContentY = 18;
        private const int TextHeight = 15;
        private const float CaptionSize = 11f;
        private const int MinWidth = 140;

        private readonly ItemDragHandler dragHandler;

        private PixelWindow window;
        private TreeNodeRender body;
        private GameItem current;
        private TMP_Text statusLabel;
        private GameSlotInventory slot;

        /// <summary>上一次刷进去的那串字。一样就不重写 TMP —— 每帧写一次会让布局反复重算。</summary>
        private string lastSignature;

        public FilterPanel(ItemDragHandler dragHandler)
        {
            this.dragHandler = dragHandler;
        }

        /// <summary>面板正开着的那只瓶子。关着是 null。</summary>
        public GameItem owner { get { return current; } }

        public bool isOpen { get { return window != null && window.isVisible; } }

        /// <summary>
        /// 是不是"能开这个面板的东西"。判据是定义上有没有带滤口的容器能力，
        /// 不是 id 白名单 —— 以后再加第二只过滤容器，这里一行都不用改。
        /// </summary>
        public static bool IsFilterContainer(ItemDefinition def)
        {
            return def != null && def.LiquidContainer != null && def.LiquidContainer.filter;
        }

        /// <summary>同一只瓶子再点一次 = 关掉；换一只 = 换面板。</summary>
        public void Toggle(GameItem item)
        {
            if (window != null && ReferenceEquals(current, item) && window.isVisible)
            {
                Close();
                return;
            }
            Open(item);
        }

        public void Open(GameItem item)
        {
            if (item == null) return;

            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null)
            {
                Debug.LogWarning("[PSInventory] 滤口面板打不开：RenderHandler / windowRoot 还没就绪。");
                return;
            }

            Close();
            current = item;
            lastSignature = null;

            window = new PixelWindow(item.GetDisplayName(), true);
            window.titleCentered = true;
            window.showCloseButton = true;
            // 叉和面板共用同一个收尾入口，否则 window 引用会留在半空，
            // 下一帧 Tick 拿着一扇已经没了的窗继续跑。
            window.onClose = Close;
            body = window.inner;

            slot = LiquidFilter.EnsureSlot(item);
            if (slot == null)
            {
                Debug.LogWarning("[PSInventory] \"" + item.defId + "\" 没有滤口，面板是空的。");
                window.Destroy();
                window = null;
                body = null;
                current = null;
                return;
            }

            BuildBody();

            if (dragHandler != null) dragHandler.HookInventory(slot);
            Refresh();
            window.ToFront();
        }

        public void Close()
        {
            PixelWindow w = window;
            GameItem owner = current;

            window = null;
            body = null;
            current = null;
            statusLabel = null;
            slot = null;
            lastSignature = null;

            // 顺序不能反：先把槽节点从窗口里摘出来，再销毁窗口。
            // 反了的话槽节点会跟着窗口一起被销毁，那块布就"还在数据里、但没地方显示"了。
            ParkSlot(owner);
            if (w != null) w.Destroy();
        }

        /// <summary>由 InventoryPanel 每帧调。只在内容真变了的时候重写文字。</summary>
        public void Tick()
        {
            if (window == null || current == null) return;

            string signature = Signature();
            if (signature == lastSignature) return;
            Refresh();
        }

        // ─────────── 排版 ───────────

        private void BuildBody()
        {
            if (body == null || slot == null) return;

            // 标签「滤口」
            TMP_Text caption = MakeLabel(body, "滤口");

            // 槽节点：先挂进来再 Validate（Validate 里才把宽高按装了的东西算出来）
            TreeNodeRender node = slot.handler;
            if (node != null)
            {
                node.SetParent(body);
                node.gameObject.SetActive(true);
            }
            slot.Validate();

            // 槽的尺寸由槽自己报（空着是 1 格，装了布就按布的形状长），
            // 只给一个 48px 的下限 —— 1 格的槽按原始格宽画出来只有十几个像素，
            // 摆在一个 140 宽的窗口里像个误触的灰点。
            int slotW = Mathf.Max(48, slot.widthPixels);
            int slotH = Mathf.Max(48, slot.heightPixels);

            // 状态文字：三行够写「装着什么 / 耐久 / 为什么不能用」
            statusLabel = MakeText(body);

            int width = Mathf.Max(MinWidth, slotW + BodyPad * 2);
            int textTop = ContentY + slotH + 4;
            int textH = TextHeight * 3;

            Place(node, BodyPad, ContentY, slotW, slotH);
            Place(caption, BodyPad, BodyPad, slotW, LabelH);
            Place(statusLabel, BodyPad, textTop, slotW, textH);

            // 加标题栏高度：内容是画在标题栏<b>下面</b>的，漏掉这一项窗口会矮一截，
            // 最后一行的字被裁掉半行。MachinePanel 那边也是这么加的。
            window.ResizePixels(width, textTop + textH + BodyPad + UISettings.titleHeight);
            PlaceWindow();
        }

        private void PlaceWindow()
        {
            var rh = RenderHandler.current;
            if (rh == null || rh.windowRoot == null || window == null) return;

            Rect area = rh.windowRoot.rectTransform.rect;
            window.SetPosition(
                Mathf.Round(area.xMin + (area.width - window.widthPixels) * 0.5f),
                Mathf.Round(area.yMax - 96f));
        }

        private static void Place(TreeNodeRender node, int x, int y, int width, int height)
        {
            if (node == null || node.rectTransform == null) return;
            node.rectTransform.anchoredPosition = new Vector2(x, -y);
            node.rectTransform.sizeDelta = new Vector2(Mathf.Max(0, width), Mathf.Max(0, height));
        }

        private static void Place(TMP_Text text, int x, int y, int width, int height)
        {
            if (text == null || text.rectTransform == null) return;
            text.rectTransform.anchoredPosition = new Vector2(x, -y);
            text.rectTransform.sizeDelta = new Vector2(Mathf.Max(0, width), Mathf.Max(0, height));
        }

        private static TMP_Text MakeLabel(TreeNodeRender parent, string caption)
        {
            TreeNodeRender node = TreeNodeRender.SpawnText();
            if (node == null) return null;

            node.SetParent(parent);
            TMP_Text text = node.text;
            if (text == null) return null;

            text.text = caption;
            text.color = UISettings.textColor;
            text.fontSize = CaptionSize;
            text.alignment = TextAlignmentOptions.Center;
            text.richText = false;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            ApplyFont(text);
            return text;
        }

        private static TMP_Text MakeText(TreeNodeRender parent)
        {
            TreeNodeRender node = TreeNodeRender.SpawnText();
            if (node == null) return null;

            node.SetParent(parent);
            TMP_Text text = node.text;
            if (text == null) return null;

            text.text = "…";
            text.color = UISettings.textColor;
            text.fontSize = CaptionSize;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.richText = true;                       // 里面要拼颜色
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            ApplyFont(text);
            return text;
        }

        private static void ApplyFont(TMP_Text text)
        {
            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) text.font = font;
        }

        // ─────────── 刷新 ───────────

        /// <summary>
        /// 内容签名。只包含"玩家看得见的变化"：装了谁、耐久多少。
        /// 用 id + 耐久两个数拼，不拼整段文字 —— 拼文字的话每次都得先算一遍文字，白算。
        /// </summary>
        private string Signature()
        {
            GameItem filter = LiquidFilter.FilterOf(current);
            if (filter == null) return "empty";
            return filter.defId + ":" + Durability.Get(filter) + "/" + Durability.Max(filter);
        }

        private void Refresh()
        {
            if (statusLabel == null) return;

            lastSignature = Signature();
            GameItem filter = LiquidFilter.FilterOf(current);

            if (filter == null)
            {
                statusLabel.text = "<color=" + TooltipPalette.Dim + ">空着</color>\n"
                                 + "<color=" + TooltipPalette.Dim + ">把一块滤材拖进上面的格子</color>";
                statusLabel.color = UISettings.textColor;
                return;
            }

            string state = DescribeState(filter);
            statusLabel.text = filter.GetDisplayName() + "\n" + state;
            statusLabel.color = UISettings.textColor;
        }

        /// <summary>
        /// 一句话说清"这块布现在能不能干活"。三种状态各自说明白，不留"看起来好的但它不工作"。
        /// </summary>
        private static string DescribeState(GameItem filter)
        {
            DurabilityState d = Durability.State(filter);
            if (d == null) return "<color=" + TooltipPalette.Positive + ">随时可用</color>";

            string bar = Bar(d.ratio);
            string line = bar + " " + d.current + "/" + d.max;

            if (d.isBroken)
            {
                return "<color=" + TooltipPalette.Negative + ">" + line + "（已失效，倒进去的东西不会被过滤）</color>";
            }

            string color = d.ratio >= 0.5f ? TooltipPalette.Positive
                         : d.ratio >= 0.2f ? TooltipPalette.Value
                         : TooltipPalette.Negative;
            return "<color=" + color + ">" + line + "</color>";
        }

        private static string Bar(float ratio)
        {
            const int cells = 10;
            int filled = (int)(ratio * cells + 0.5f);
            if (filled < 0) filled = 0;
            if (filled > cells) filled = cells;

            var chars = new char[cells];
            for (int i = 0; i < cells; i++) chars[i] = i < filled ? '▰' : '▱';
            return new string(chars);
        }

        // ─────────── 槽节点寄存 ───────────

        /// <summary>
        /// 把槽节点从窗口里摘下来，挪到物品自己的节点下面并隐藏。
        ///
        /// 不销毁它 —— 槽里那块布还在里面，节点一没，那块布就变成"数据里有、画面没有"。
        /// 找不到物品节点时退到 RenderHandler.tempRoot：那个根节点的存在理由就是
        /// "暂时没有归属的东西先挂在它下面"。
        /// </summary>
        private static void ParkSlot(GameItem owner)
        {
            if (owner == null) return;

            GameSlotInventory slot = LiquidFilter.SlotOf(owner);
            if (slot == null || slot.handler == null) return;

            var rh = RenderHandler.current;
            var element = owner as GameItemElement;
            TreeNodeRender home = element != null ? element.handler : null;
            if (home == null && rh != null) home = rh.tempRoot;

            if (home != null) slot.handler.SetParent(home);
            slot.handler.gameObject.SetActive(false);
        }
    }
}
