using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PSInventory.Core
{
    /// <summary>
    /// 悬停出 tooltip。对应原游戏 ItemTooltipHandler（OnEventUpdate）。
    ///
    /// 为什么用「每帧射线」而不是给物品挂 IPointerEnter/Exit：
    /// 物品是一堆格子节点拼出来的（形状即碰撞体），鼠标在物品内部从一格移到另一格，
    /// UGUI 会连续发 exit + enter —— 挂 enter/exit 会收到一串假的"离开再进来"，tooltip 就抖。
    /// 原版也是每帧自己 RaycastAll 一次，取最上面那个物品。
    ///
    /// 不按「鼠标动了才查」做节流，是有意的：物品可能被别的东西移走/销毁，
    /// 那时鼠标根本没动，但 tooltip 必须消失。一次 RaycastAll 打几十个节点，
    /// 相对于 UGUI 本身每帧的布局开销可以忽略，换来的是一整类 bug 不会出现。
    /// </summary>
    public class ItemTooltipHandler : MonoBehaviour
    {
        [Tooltip("拖拽中要隐藏 tooltip。留空则不会自动屏蔽。")]
        public ItemDragHandler dragHandler;

        /// <summary>悬停到这个时长才弹出（秒）。0 = 立即。</summary>
        public float hoverDelay = 0.1f;

        private TooltipWindow window;
        private GameItemElement current;
        private TooltipContent content;
        private float targetChangedAt;

        /// <summary>
        /// 悬停高亮。照原版 ItemMouseHandler 的做法：点亮物品占的那几格，
        /// 而不是在物品自己身上盖一层色块 —— 色块盖上去会糊掉图标，
        /// 而格子高亮就在图标底下，物品长什么样还是什么样。
        /// </summary>
        private readonly HighlightManager highlight = new HighlightManager();

        private readonly List<RaycastResult> hits = new List<RaycastResult>();
        private PointerEventData pointerData;

        public void Init(ItemDragHandler drag)
        {
            if (drag != null) dragHandler = drag;
        }

        private void EnsureWindow()
        {
            if (window != null) return;
            window = TooltipWindow.Create();
        }

        private void OnDisable()
        {
            // 面板关掉时手里还指着某件东西，高亮得一起熄掉 —— 否则下次打开时
            // 那件物品自己亮着，像被选中了一样。
            highlight.Clear();
            current = null;
            content = null;
            if (window != null) window.Hide();
        }

        private void OnDestroy()
        {
            if (window != null) window.Destroy();
            window = null;
        }

        private void Update()
        {
            Tick();
        }

        public void Tick()
        {
            if (RenderHandler.current == null) return;

            // 手上正拿着东西时不弹：弹出来正好挡在要放的位置上
            if (dragHandler != null && dragHandler.isDragging)
            {
                Forget();
                return;
            }

            Vector2 pointer;
            if (!TryGetPointer(out pointer))
            {
                Forget();
                return;
            }

            GameItemElement item = RaycastItem(pointer);
            if (item != current)
            {
                // 高亮立刻跟着换，**不吃 hoverDelay**：tooltip 等 0.1 秒是怕弹窗乱闪，
                // 而"指着哪件东西"是即时的 —— 延迟 0.1 秒才亮看起来像掉帧。
                //
                // 颜色只在原版一处用过：没按下 = White，按住鼠标 = Green（能拿）/ Red（不能拿）。
                // 这里只管悬停（不碰鼠标键），所以固定 White；按住那套等做「选择/激活」时再接。
                current = item;
                highlight.Try(item != null ? item.GetIncompleteSlotInInventory() : null,
                              RenderHandler.BackgroundColor.White);

                targetChangedAt = Time.unscaledTime;
                content = item != null ? ItemTooltip.Build(item) : null;
            }

            if (current == null || current.handler == null || content == null || content.isEmpty)
            {
                if (window != null) window.Hide();
                return;
            }

            if (hoverDelay > 0f && Time.unscaledTime - targetChangedAt < hoverDelay) return;

            EnsureWindow();
            if (window == null) return;
            window.Show(content, pointer);
        }

        private void Forget()
        {
            highlight.Clear();
            current = null;
            content = null;
            if (window != null) window.Hide();
        }

        // ─────────── 射线 ───────────

        private GameItemElement RaycastItem(Vector2 screenPosition)
        {
            var es = EventSystem.current;
            if (es == null) return null;

            if (pointerData == null) pointerData = new PointerEventData(es);
            pointerData.position = screenPosition;

            hits.Clear();
            es.RaycastAll(pointerData, hits);

            for (int i = 0; i < hits.Count; i++)
            {
                var node = hits[i].gameObject.GetComponent<TreeNodeRender>();
                if (node == null) continue;

                var item = node.FindParentElement<GameItemElement>();
                if (item != null) return item;
            }
            return null;
        }

        // ─────────── 鼠标位置 ───────────

        private static bool TryGetPointer(out Vector2 position)
        {
            position = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return false;
            position = mouse.position.ReadValue();
            return true;
#elif ENABLE_LEGACY_INPUT_MANAGER
            position = Input.mousePosition;
            return true;
#else
            return false;
#endif
        }
    }
}
