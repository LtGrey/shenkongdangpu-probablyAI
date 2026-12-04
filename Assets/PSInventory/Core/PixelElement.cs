using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 整数像素布局协议。对应原游戏 PixelElement（103 行）。
    ///
    /// 原版用 C# 8 的 default interface methods 写默认实现（SetXClamp 之类）。
    /// Unity 的 Mono 对这个支持不稳，这里拆成「接口只留成员 + 扩展方法提供默认实现」，
    /// 语义一致，兼容性更好。
    /// </summary>
    public interface PixelElement
    {
        bool canResize { get; }
        int widthPixels { get; }
        int heightPixels { get; }
        TreeNodeRender handler { get; }
        TreeNodeRender inner { get; }
        RectTransform rectTransform { get; }

        int XClamp(int x);
        int YClamp(int y);
        int WidthPixelsClamp(int width);
        int HeightPixelsClamp(int height);
        void ResizePixels(int width, int height);
        void Validate();

        bool Attach(PixelElement element);
        bool Detach(PixelElement element);
    }

    public static class PixelElementExtensions
    {
        /// <summary>改 X 位置并夹紧，同时写回 RectTransform。</summary>
        public static int SetXClamp(this PixelElement e, int x)
        {
            x = e.XClamp(x);
            TreeNodeRender h = e.handler;
            if (h != null)
            {
                Vector2 p = h.rectTransform.anchoredPosition;
                h.rectTransform.anchoredPosition = new Vector2(x, p.y);
            }
            e.Validate();
            return x;
        }

        public static int SetYClamp(this PixelElement e, int y)
        {
            y = e.YClamp(y);
            TreeNodeRender h = e.handler;
            if (h != null)
            {
                Vector2 p = h.rectTransform.anchoredPosition;
                h.rectTransform.anchoredPosition = new Vector2(p.x, y);
            }
            e.Validate();
            return y;
        }

        public static int SetWidthPixelsClamp(this PixelElement e, int width)
        {
            e.ResizePixels(e.WidthPixelsClamp(width), e.heightPixels);
            return e.widthPixels;
        }

        public static int SetHeightPixelsClamp(this PixelElement e, int height)
        {
            e.ResizePixels(e.widthPixels, e.HeightPixelsClamp(height));
            return e.heightPixels;
        }

        /// <summary>挂到另一个元素的 inner 节点下。</summary>
        public static bool SetRenderingParent(this PixelElement e, PixelElement parent)
        {
            if (parent == null || parent.inner == null || e.handler == null) return false;
            e.handler.SetParent(parent.inner);
            // 换父节点后把自身偏移清零：位置由元素自己（如 GameItemElement 的 middle）负责，
            // 不清零的话 worldPositionStays 留下的补偿值会把物品顶歪。
            e.handler.rectTransform.anchoredPosition = Vector2.zero;
            return true;
        }

        public static bool IsRenderingChildOf(this PixelElement e, PixelElement parent)
        {
            if (parent == null || parent.inner == null) return false;
            return e.handler.parent == parent.inner;
        }

        public static bool RemoveRenderingParent(this PixelElement e, PixelElement parent)
        {
            if (!e.IsRenderingChildOf(parent)) return false;
            e.handler.ResetParent();
            return true;
        }

        public static void ToFront(this PixelElement e)
        {
            if (e.handler != null) e.handler.rectTransform.SetAsLastSibling();
        }

        public static void ToBack(this PixelElement e)
        {
            if (e.handler != null) e.handler.rectTransform.SetAsFirstSibling();
        }
    }
}
