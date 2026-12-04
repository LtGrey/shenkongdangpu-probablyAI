using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// tooltip 的视觉。纯色底板 + 一块 TMP。
    ///
    /// 为什么不复用 PixelWindow：窗口那套带标题栏、内边距、单子元素、FitToChild，
    /// 全是为了「容器」设计的。tooltip 要的是「内容决定尺寸」，套进去等于把
    /// 一半字段设成 0 再绕过另一半，不如直接建两个节点。
    ///
    /// 节点结构（两层，够用）：
    ///   root          ← 挂在 overlayRoot 下，pivot 在左上
    ///   ├─ background ← 纯色底板（就是你说的"先用方块代替"里的那块方块）
    ///   └─ text       ← TMP 富文本
    ///
    /// 全程 raycastTarget = false。这一点不能漏：tooltip 跟着鼠标走，
    /// 一旦它自己接收射线，鼠标就"悬停在自己身上"，下一帧就查不到物品了 ——
    /// 表现是 tooltip 闪现一下然后消失，或者疯狂闪烁。
    /// </summary>
    public sealed class TooltipWindow
    {
        // ─────────── 尺寸常量 ───────────
        // 刻意没塞进 UISettings：这一版 tooltip 是独立的调试设施，
        // 等它稳定下来、要跟着整套 UI 一起调的时候再提上去。
        private const int PadX = 8;
        private const int PadY = 6;
        private const int MaxWidthPx = 260;
        private const float FontSize = 13f;

        private TreeNodeRender root;
        private TreeNodeRender background;
        private TreeNodeRender textNode;
        private bool visible;
        private string lastRichText;

        public bool isVisible { get { return visible; } }
        public float widthPixels { get; private set; }
        public float heightPixels { get; private set; }

        public static TooltipWindow Create()
        {
            if (RenderHandler.current == null || RenderHandler.current.overlayRoot == null) return null;

            var w = new TooltipWindow();

            w.root = TreeNodeRender.Spawn().SetParentOverlayRoot();
            w.root.gameObject.name = "Tooltip";
            w.root.rectTransform.anchorMin = new Vector2(0f, 1f);
            w.root.rectTransform.anchorMax = new Vector2(0f, 1f);
            w.root.rectTransform.pivot = new Vector2(0f, 1f);
            w.root.rectTransform.anchoredPosition = Vector2.zero;

            w.background = TreeNodeRender.Spawn().SetParent(w.root);
            w.background.CacheImage(RenderHandler.current.whiteSquare, UISettings.panelBackground, false);
            w.background.rectTransform.anchorMin = new Vector2(0f, 1f);
            w.background.rectTransform.anchorMax = new Vector2(0f, 1f);
            w.background.rectTransform.pivot = new Vector2(0f, 1f);
            w.background.rectTransform.anchoredPosition = Vector2.zero;

            w.textNode = TreeNodeRender.SpawnText().SetParent(w.root);
            var tmp = w.textNode.text;
            if (tmp != null)
            {
                tmp.raycastTarget = false;
                tmp.fontSize = FontSize;
                tmp.alignment = TextAlignmentOptions.TopLeft;
                tmp.lineSpacing = 2f;
                tmp.text = string.Empty;
                // 富文本必须开：颜色、粗体、斜体全靠它
                tmp.richText = true;

                TMP_FontAsset font = PSFont.Resolve();
                if (font != null) tmp.font = font;
            }

            w.root.gameObject.SetActive(false);
            return w;
        }

        /// <summary>喂内容并定位。内容为空就直接藏起来。</summary>
        public void Show(TooltipContent content, Vector2 screenPosition)
        {
            if (root == null) return;

            if (content == null || content.isEmpty)
            {
                Hide();
                return;
            }

            // 必须先激活再测量：TMP 在 inactive 的节点上不会真的排版，
            // ForceMeshUpdate 会静默失效，preferredHeight 拿到的是上一份内容的旧值。
            if (!root.gameObject.activeSelf)
            {
                root.gameObject.SetActive(true);
                root.rectTransform.SetAsLastSibling();
            }

            ApplyContent(content);
            Place(screenPosition);

            visible = true;
        }

        public void Hide()
        {
            if (root == null) return;
            if (root.gameObject.activeSelf) root.gameObject.SetActive(false);
            visible = false;
        }

        public void Destroy()
        {
            if (root == null) return;
            Object.Destroy(root.gameObject);
            root = null;
            background = null;
            textNode = null;
            visible = false;
        }

        // ─────────── 排版 ───────────

        private void ApplyContent(TooltipContent content)
        {
            var tmp = textNode != null ? textNode.text : null;
            if (tmp == null) return;

            string rich = content.ToRichText();

            // 内容没变就不重排。悬停时每帧都会走到这里，而重排要两次 ForceMeshUpdate，
            // 那是 TMP 里最贵的操作之一，不做这个比较会白白烧掉一个可观的帧时间。
            if (rich == lastRichText && widthPixels > 0f) return;
            lastRichText = rich;

            tmp.text = rich;

            // 两步测量：
            // ① 先不折行，问「一行摊平要多宽」；
            // ② 超过上限才开折行，再问折完多高。
            // 少了 ① 就只能给死宽度，短 tooltip 会拖一大片空白底板。
            // 注意用 textWrappingMode 而不是 enableWordWrapping：后者在 Unity 6 的 TMP 里已废弃。
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.ForceMeshUpdate();

            Vector2 pref = tmp.GetPreferredValues();
            float width = Mathf.Ceil(Mathf.Min(pref.x, MaxWidthPx));
            if (width < 1f) width = 1f;

            bool wrap = pref.x > MaxWidthPx;
            tmp.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            textNode.rectTransform.sizeDelta = new Vector2(width, 0f);
            tmp.ForceMeshUpdate();

            float height = Mathf.Ceil(tmp.preferredHeight);
            if (height < 1f) height = 1f;

            widthPixels = width + PadX * 2;
            heightPixels = height + PadY * 2;

            textNode.rectTransform.sizeDelta = new Vector2(width, height);
            textNode.rectTransform.anchoredPosition = new Vector2(PadX, -PadY);

            if (background != null)
            {
                background.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
                background.image.color = UISettings.panelBackground;
            }
        }

        // ─────────── 定位 ───────────

        /// <summary>
        /// 放在鼠标右下方；右边放不下翻到左边，下边放不下翻到上边。
        /// 用 overlayRoot 的 rect 判边界而不是 Screen.width —— 画布是缩放过的
        /// （CanvasScaler 的 scaleFactor），屏幕像素和画布单位不是一个刻度。
        /// </summary>
        private void Place(Vector2 screenPosition)
        {
            var rh = RenderHandler.current;
            if (rh == null || rh.overlayRoot == null) return;

            RectTransform overlay = rh.overlayRoot.rectTransform;
            Canvas canvas = rh.windowUICanvas;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(overlay, screenPosition, cam, out local))
            {
                local = screenPosition;
            }

            const float offset = 14f;
            Rect area = overlay.rect;

            float x = local.x + offset;
            float y = local.y - offset;

            if (x + widthPixels > area.xMax) x = local.x - offset - widthPixels;
            if (y - heightPixels < area.yMin) y = local.y + offset + heightPixels;

            // 兜底：极端窄的 Game 视图下两边都放不下，至少别跑出左上角
            if (x < area.xMin) x = area.xMin;
            if (y > area.yMax) y = area.yMax;

            // 取整到整数像素，和整套像素 UI 的规则一致
            root.rectTransform.anchoredPosition = new Vector2(Mathf.Round(x), Mathf.Round(y));
        }
    }
}
