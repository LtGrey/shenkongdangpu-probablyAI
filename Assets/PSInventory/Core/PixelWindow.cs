using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// 窗口。对应原游戏 PixelWindow（1085 行）的精简版。
    ///
    /// 原版 1085 行里有：停靠（dock）、多屏约束、标题栏按钮、透明度渐变、
    /// tooltip 跟随、z 序管理（focusStamp）…… 这些属于「窗口系统」，不是背包本身。
    /// 这里只保留背包真正用到的四条契约：
    ///  · handler / inner 两级节点，子元素挂 inner；
    ///  · xPadding / yPadding（GridPixelElement 排布时读它）；
    ///  · ToFront / ToBack（点窗口置顶）；
    ///  · childElement 单子元素（窗口里装一个容器）。
    ///
    /// 标题栏可以拖动，因为原版窗口能拖；不做边界吸附。
    /// </summary>
    public class PixelWindow : PixelElement, GraphNodeStorage
    {
        /// <summary>叉离窗口右边缘的距离。原版 MachineryStyle.CLOSE_MARGIN 也是 2。</summary>
        private const int CLOSE_MARGIN = 2;

        public bool canMove { get; private set; }
        public string titleString { get; private set; }

        /// <summary>
        /// 不画标题栏（连同标题文字一起藏掉），窗口高度里也不再留出标题那一条。
        ///
        /// 这是**每扇窗自己的属性**，不是全局开关 —— 「货舱」可能还在调位置、要空标题，
        /// 而旁边的「保险柜」已经定稿、要正常显示。放在 UISettings 里就成了全局一刀切。
        ///
        /// 注意它只管标题栏。格子、格线、物品都在 inner 里，由容器自己的
        /// <see cref="GameInventory.hideItems"/> 决定藏不藏物品。
        /// </summary>
        public bool hideTitleBar
        {
            get { return hideTitleBarValue; }
            set
            {
                if (hideTitleBarValue == value) return;
                hideTitleBarValue = value;
                Validate();
            }
        }

        private bool hideTitleBarValue;

        /// <summary>
        /// 不画窗口底（那块 panelBackground 纯色矩形）—— 也就是"外框"。
        ///
        /// 和 hideTitleBar 各自独立：要"只要格子、不要任何窗口装饰"就把两个都开。
        /// 底图藏掉后，格子（容器自己的 background）和物品照样画在原来的位置，
        /// 因为它们挂在 inner 下，和这一层没有父子关系。
        /// </summary>
        public bool hideBackground
        {
            get { return hideBackgroundValue; }
            set
            {
                if (hideBackgroundValue == value) return;
                hideBackgroundValue = value;
                Validate();
            }
        }

        private bool hideBackgroundValue;

        public int xPadding { get; set; }
        public int yPadding { get; set; }

        public TreeNodeRender handler { get; private set; }
        public TreeNodeRender inner { get; private set; }
        public RectTransform rectTransform { get { return handler != null ? handler.rectTransform : null; } }

        public PixelElement childElement { get; private set; }

        public int widthPixels { get; private set; }
        public int heightPixels { get; private set; }

        public bool canResize { get { return false; } }
        public bool isVisible { get { return handler != null && handler.gameObject.activeSelf; } }

        private TreeNodeRender background;
        private TreeNodeRender titleBar;
        private TreeNodeRender titleText;
        private TreeNodeRender closeButton;
        private TMP_Text closeGlyph;
        private float transparency = 1f;
        private bool destroyed;

        /// <summary>
        /// 标题文字居中。原版机器窗口就是居中标题 + 右上角叉，背包窗口是左对齐。
        /// 默认 false，保持已有的背包/保险柜窗口一眼不变。
        /// </summary>
        public bool titleCentered
        {
            get { return titleCenteredValue; }
            set
            {
                if (titleCenteredValue == value) return;
                titleCenteredValue = value;
                Validate();
            }
        }

        private bool titleCenteredValue;

        /// <summary>
        /// 点右上角叉时做什么。为空就只是把窗口藏起来（不销毁）。
        ///
        /// 窗口自己不决定"关掉"是什么意思 —— 对背包来说可能是隐藏，对机器面板来说
        /// 必须连带把面板持有的状态一起清掉，否则下一次双击会拿到一个指向已销毁窗口的引用。
        /// </summary>
        public Action onClose;

        /// <summary>右上角要不要画叉。开了会有自己的命中区，标题栏照旧可拖（叉那块除外）。</summary>
        public bool showCloseButton
        {
            get { return closeButton != null; }
            set
            {
                if (value) EnsureCloseButton();
                else DestroyCloseButton();
                Validate();
            }
        }

        public List<GraphNodeStorage> parents
        {
            get { return new List<GraphNodeStorage>(); }
        }

        public List<GraphNodeStorage> children
        {
            get
            {
                var list = new List<GraphNodeStorage>();
                if (childElement is GraphNodeStorage) list.Add((GraphNodeStorage)childElement);
                return list;
            }
        }

        public PixelWindow(string title = null, bool canMove = true)
            : this(0, 0, canMove, 4, 4, title, null) { }

        public PixelWindow(string title, bool canMove, TreeNodeRender host)
            : this(0, 0, canMove, 4, 4, title, host) { }

        /// <summary>
        /// host 不为空时，不新建窗口根节点，直接接管 prefab 里那个具名节点 ——
        /// 这样窗口的「位置/锚点/轴心」全部留在 prefab 里，可以在 Scene 视图直接拖，
        /// 代码不再用魔法数字算位置。host 为空则完全走原来的路（运行时生成）。
        /// </summary>
        public PixelWindow(int width, int height, bool canMove = true, int xPadding = 4, int yPadding = 4, string title = null, TreeNodeRender host = null)
        {
            this.canMove = canMove;
            this.xPadding = xPadding;
            this.yPadding = yPadding;
            titleString = title;

            if (RenderHandler.current == null)
            {
                Debug.LogError("[PSInventory] PixelWindow 需要 RenderHandler.current，请先 RenderHandler.EnsureCurrent(canvas)。");
                return;
            }

            if (host != null)
            {
                handler = host;
                handler.window = this;
                handler.CacheComponents();
                handler.InitEventHandler();
            }
            else
            {
                handler = TreeNodeRender.Spawn(this, "Window");
                // 名字带上标题，和原版一致（原版是 "Window (仓库)"），方便在运行时层级里认出来
                handler.gameObject.name = string.IsNullOrEmpty(title) ? "Window" : "Window (" + title + ")";
                handler.InitEventHandler();
            }

            background = TreeNodeRender.Spawn().SetParent(handler);
            background.CacheImage(RenderHandler.current.whiteSquare, UISettings.panelBackground, true);
            background.InitEventHandler();
            background.eventHandler.mouseDownFunc.Add(delegate { ToFront(); return true; });

            inner = TreeNodeRender.Spawn().SetParent(handler);

            if (!string.IsNullOrEmpty(title)) EnsureTitleBar();
            if (width > 0 && height > 0) ResizePixels(width, height);

            Validate();
        }

        /// <summary>
        /// 建标题栏。构造时标题非空就走一次；后来才开 <see cref="showCloseButton"/> 的窗口
        /// （标题为空的那种）也走这里补出来，所以它必须能被重复调用而不会建第二根。
        /// </summary>
        private void EnsureTitleBar()
        {
            if (titleBar != null) return;

            titleBar = TreeNodeRender.Spawn().SetParent(handler);
            titleBar.CacheImage(RenderHandler.current.whiteSquare, UISettings.titleBarBackground, true);
            titleBar.InitEventHandler();

            if (!string.IsNullOrEmpty(titleString))
            {
                titleText = TreeNodeRender.SpawnText().SetParent(titleBar);
                if (titleText.text != null)
                {
                    titleText.text.text = titleString;
                    titleText.text.color = UISettings.textColor;
                    titleText.text.fontSize = UISettings.titleFontSize;
                    // TMP 默认字体没有中文字形，不换字体标题就是一排方块
                    var font = PSFont.Resolve();
                    if (font != null) titleText.text.font = font;
                }
            }

            if (!canMove) return;

            Vector2 last = Vector2.zero;
            titleBar.eventHandler.mouseDownFunc.Add(delegate (PointerEventData e)
            {
                last = e.position;
                ToFront();
                return true;
            });
            titleBar.eventHandler.mouseDragFunc.Add(delegate (PointerEventData e)
            {
                Vector2 delta = e.position - last;
                last = e.position;
                rectTransform.anchoredPosition += ToCanvasUnits(delta);
                SnapToPixel();
                return true;
            });
        }

        /// <summary>
        /// 右上角的叉。命中区就是那一小块方块，拖动还是靠标题栏剩下的那部分 ——
        /// 叉自己带事件，指针在它上面时 UGUI 派给叉而不是标题栏，两者不会打架。
        /// </summary>
        private void EnsureCloseButton()
        {
            EnsureTitleBar();
            if (closeButton != null || titleBar == null) return;

            closeButton = TreeNodeRender.Spawn().SetParent(titleBar);
            closeButton.CacheImage(RenderHandler.current != null ? RenderHandler.current.whiteSquare : null,
                                   UISettings.cellBackground, true);
            closeButton.InitEventHandler();

            closeButton.eventHandler.mouseEnterFunc.Add(delegate { SetCloseHot(true); return true; });
            closeButton.eventHandler.mouseExitFunc.Add(delegate { SetCloseHot(false); return true; });
            closeButton.eventHandler.mouseClickFunc.Add(delegate
            {
                // 不走 Destroy：谁来收尾（藏起来 / 连状态一起清）由 onClose 决定。
                if (onClose != null) onClose();
                else Hide();
                return true;
            });

            TreeNodeRender glyphNode = TreeNodeRender.SpawnText();
            if (glyphNode != null)
            {
                glyphNode.SetParent(closeButton);
                closeGlyph = glyphNode.text;
            }

            if (closeGlyph != null)
            {
                closeGlyph.text = "×";
                closeGlyph.color = UISettings.textColor;
                closeGlyph.fontSize = CloseGlyphSize;
                closeGlyph.alignment = TextAlignmentOptions.Center;
                closeGlyph.richText = false;
                closeGlyph.raycastTarget = false;
                var font = PSFont.Resolve();
                if (font != null) closeGlyph.font = font;
            }
        }

        private void DestroyCloseButton()
        {
            if (closeButton == null) return;
            UnityEngine.Object.Destroy(closeButton.gameObject);
            closeButton = null;
            closeGlyph = null;
        }

        private void SetCloseHot(bool hot)
        {
            if (closeButton == null || closeButton.image == null) return;
            closeButton.image.color = hot ? UISettings.cellBorder : UISettings.cellBackground;
        }

        /// <summary>叉的边长与字号。跟着标题栏高度走，标题栏变矮/变高都不会错位。</summary>
        private int CloseSize
        {
            get
            {
                int h = UISettings.titleHeight;
                return Mathf.Max(8, h - 4);
            }
        }

        private float CloseGlyphSize
        {
            get { return Mathf.Max(8f, UISettings.titleFontSize + 1f); }
        }

        /// <summary>
        /// 把窗口吸附到物理像素网格。
        /// 取整的是【世界坐标】而不是 anchoredPosition：屏幕空间画布的 world 就等于屏幕像素，
        /// 取整到屏幕像素，1px 格线才落在整像素上；取整局部单位在 k&gt;1 时又太粗（一跳 k 个像素）。
        /// 原版 PixelWindow.cs:212 就是这么做的，拖拽中每帧一次。
        /// </summary>
        public void SnapToPixel()
        {
            if (rectTransform == null) return;
            Vector3 p = rectTransform.position;
            rectTransform.position = new Vector3(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), p.z);
        }

        /// <summary>屏幕像素位移 → 画布局部位移。Overlay 画布是 1:1，缩放画布要除 scaleFactor。</summary>
        private static Vector2 ToCanvasUnits(Vector2 screenDelta)
        {
            Canvas canvas = RenderHandler.current != null ? RenderHandler.current.windowUICanvas : null;
            float scale = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
            return screenDelta / scale;
        }

        public PixelWindow SetTitle(string title)
        {
            titleString = title;
            if (titleText != null && titleText.text != null) titleText.text.text = title;
            return this;
        }

        public PixelWindow SetTransparency(float value)
        {
            transparency = Mathf.Clamp01(value);
            Validate();
            return this;
        }

        public PixelWindow SetChildElement(PixelElement element)
        {
            if (childElement != null) Detach(childElement);
            Attach(element);
            return this;
        }

        public PixelWindow Center()
        {
            if (rectTransform != null)
                rectTransform.anchoredPosition = new Vector2(-widthPixels / 2f, heightPixels / 2f);
            return this;
        }

        public PixelWindow SetPosition(float x, float y)
        {
            if (rectTransform != null) rectTransform.anchoredPosition = new Vector2(x, y);
            return this;
        }

        public PixelWindow Show()
        {
            if (handler != null) handler.gameObject.SetActive(true);
            ToFront();
            return this;
        }

        public PixelWindow Hide()
        {
            if (handler != null) handler.gameObject.SetActive(false);
            return this;
        }

        public void ToFront()
        {
            if (handler != null) handler.rectTransform.SetAsLastSibling();
        }

        public void ToBack()
        {
            if (handler != null) handler.rectTransform.SetAsFirstSibling();
        }

        // ─────────── 尺寸 ───────────

        public void ResizePixels(int width, int height)
        {
            widthPixels = Mathf.Max(0, width);
            heightPixels = Mathf.Max(0, height);
            Validate();
        }

        public int WidthPixelsClamp(int width) { return widthPixels; }
        public int HeightPixelsClamp(int height) { return heightPixels; }
        public int XClamp(int x) { return x; }
        public int YClamp(int y) { return y; }

        /// <summary>
        /// 标题栏实际占的高度。标题栏藏起来时一点高度都不占 ——
        /// 否则窗口顶部会留一截空带，量出来的框是错的。
        /// </summary>
        private int TitleHeightPx
        {
            get { return (titleBar != null && !hideTitleBarValue) ? UISettings.titleHeight : 0; }
        }

        public void Validate()
        {
            if (handler == null) return;

            int titleH = TitleHeightPx;
            bool hideTitle = hideTitleBarValue;

            if (background != null)
            {
                // 连节点一起关：底图自己带的事件（点一下提到最前）也一并不响应，
                // 反正没有框可点了。
                if (background.gameObject.activeSelf == hideBackgroundValue)
                    background.gameObject.SetActive(!hideBackgroundValue);

                background.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);

                // 底图永远是纯色块。格子由容器自己画在它上面 —— 窗口这一层不该有分支，
                // 否则「骨架模式」一开，格线就画在一块本该是边框的底图上，看起来很脏。
                background.image.type = Image.Type.Simple;
                if (RenderHandler.current != null) background.image.sprite = RenderHandler.current.whiteSquare;
                Color c = UISettings.panelBackground;
                c.a *= transparency;
                background.image.color = c;
            }

            if (titleBar != null)
            {
                // 藏标题栏时连节点一起关掉，标题文字挂在它下面，跟着消失
                if (titleBar.gameObject.activeSelf == hideTitle)
                    titleBar.gameObject.SetActive(!hideTitle);

                titleBar.rectTransform.sizeDelta = new Vector2(widthPixels, titleH);
                titleBar.rectTransform.anchoredPosition = Vector2.zero;
                Color c = UISettings.titleBarBackground;
                c.a *= transparency;
                titleBar.image.color = c;

                // 叉占掉右边一块，标题文字要给它的位置让出来；不画叉就不让
                int reserveRight = closeButton != null ? CloseSize + CLOSE_MARGIN * 2 : 0;

                if (titleText != null && titleText.rectTransform != null)
                {
                    if (titleText.text != null)
                    {
                        titleText.text.alignment = titleCenteredValue
                            ? TextAlignmentOptions.Center
                            : TextAlignmentOptions.Left;
                    }

                    // 居中时按整条标题栏算（左右各留 4）—— 按"让开叉"算的话，
                    // 文字会被挤偏到左边 7px 左右，"居中"反而看着不居中。
                    // 机器窗口的标题都很短，撞不到右上角那块。
                    int w = titleCenteredValue
                        ? Mathf.Max(0, widthPixels - 8)
                        : Mathf.Max(0, widthPixels - 8 - reserveRight);

                    titleText.rectTransform.sizeDelta = new Vector2(w, titleH);
                    titleText.rectTransform.anchoredPosition = new Vector2(4f, 0f);
                }

                if (closeButton != null && closeButton.rectTransform != null)
                {
                    int size = CloseSize;
                    closeButton.rectTransform.sizeDelta = new Vector2(size, size);
                    closeButton.rectTransform.anchoredPosition =
                        new Vector2(widthPixels - size - CLOSE_MARGIN, -(titleH - size) / 2f);

                    if (closeGlyph != null && closeGlyph.rectTransform != null)
                    {
                        closeGlyph.rectTransform.sizeDelta = new Vector2(size, size);
                        closeGlyph.rectTransform.anchoredPosition = Vector2.zero;
                        closeGlyph.fontSize = CloseGlyphSize;
                    }
                }
            }

            if (inner != null)
            {
                // 内容层永远留着：格子容器就挂在这下面，藏了它连框和格子都没了。
                // 「不要物品」是容器自己的事（GameInventory.hideItems），不是窗口的。
                if (!inner.gameObject.activeSelf) inner.gameObject.SetActive(true);

                inner.rectTransform.sizeDelta = new Vector2(widthPixels, Mathf.Max(0, heightPixels - titleH));
                inner.rectTransform.anchoredPosition = new Vector2(0f, -titleH);
            }

            if (childElement != null && childElement.handler != null)
            {
                childElement.handler.rectTransform.anchoredPosition =
                    new Vector2(xPadding, -(titleH + yPadding));
            }

            handler.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
        }

        /// <summary>
        /// 只重刷配色和字号，不动位置、不动尺寸之外的东西。
        /// Play 中改 UISettings 就是走这里 —— 尺寸由 FitToChild 负责，这里补上
        /// Validate() 之外那些只在建造时设过一次的东西（标题字色、字号）。
        /// </summary>
        public void RefreshStyle()
        {
            if (handler == null) return;
            Validate();
            if (titleText != null && titleText.text != null)
            {
                titleText.text.color = UISettings.textColor;
                titleText.text.fontSize = UISettings.titleFontSize;
            }
        }

        /// <summary>按子元素撑开窗口（原版 SizeToChild 的简化版）。</summary>
        public PixelWindow FitToChild()
        {
            if (childElement == null) return this;
            ResizePixels(childElement.widthPixels + xPadding * 2,
                          childElement.heightPixels + yPadding * 2 + TitleHeightPx);
            return this;
        }

        // ─────────── 子元素 ───────────

        public bool Attach(PixelElement element)
        {
            if (element == null || childElement != null) return false;
            childElement = element;
            element.SetRenderingParent(this);
            Validate();
            return true;
        }

        public bool Detach(PixelElement element)
        {
            if (element == null || childElement != element) return false;
            if (element.handler != null) element.handler.ResetParent();
            childElement = null;
            Validate();
            return true;
        }

        public bool AddParent(GraphNodeStorage node) { return false; }
        public bool RemoveParent(GraphNodeStorage node) { return false; }

        public bool MayHaveValidInventorySlot(GameItem item)
        {
            var storage = childElement as GraphNodeStorage;
            return storage != null && InventoryQuery.AnySlot(storage, item);
        }

        public void Destroy()
        {
            if (destroyed || handler == null) return;
            destroyed = true;
            UnityEngine.Object.Destroy(handler.gameObject);
            handler = null;
            inner = null;
            childElement = null;
            titleBar = null;
            titleText = null;
            closeButton = null;
            closeGlyph = null;
            background = null;
        }
    }
}
