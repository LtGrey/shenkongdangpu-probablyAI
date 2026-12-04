using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

namespace PSInventory.Core
{
    /// <summary>
    /// 一个 UGUI 节点。对应原游戏 TreeNodeRender（316 行）。
    ///
    /// 它是整套 UI 唯一的「事件入口」：同时实现 15 个指针接口，
    /// 但自己不做任何业务判断 —— 收到事件就丢给 MultiEventHandler 的委托列表，
    /// 第一个返回 true 的处理器吃掉它（Any 短路）。
    ///
    /// 所以同一个节点可以在不同阶段挂不同处理器（平时是拖拽、拖拽中插入「取消」），
    /// 顺序即优先级，这也是原版调试困难的地方。
    ///
    /// 命名改动：原版静态工厂叫 Instantiate（与 Object.Instantiate 撞名），
    /// 这里统一改名 Spawn，语义不变。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class TreeNodeRender : MonoBehaviour,
        IDragHandler, IBeginDragHandler, IEndDragHandler, IDropHandler,
        IInitializePotentialDragHandler, IPointerClickHandler, IPointerDownHandler,
        IPointerUpHandler, IPointerMoveHandler, IPointerEnterHandler, IPointerExitHandler,
        ISelectHandler, IDeselectHandler, IUpdateSelectedHandler, IScrollHandler
    {
        public MultiEventHandler eventHandler;

        /// <summary>这个节点属于哪个窗口（窗口根节点才有）。</summary>
        public PixelWindow window { get; internal set; }

        /// <summary>这个节点承载哪个元素。拖拽反查就靠它。</summary>
        public PixelElement element { get; internal set; }

        public TreeNodeRender parent { get; private set; }

        public RectTransform rectTransform { get; private set; }
        public Image image { get; private set; }
        public RectMask2D mask { get; private set; }
        public TextMeshProUGUI text { get; private set; }

        // ─────────── 创建 ───────────

        /// <summary>把节点组件的四个缓存引用抓下来（原版每个工厂方法里都做一遍）。</summary>
        public TreeNodeRender CacheComponents()
        {
            rectTransform = GetComponent<RectTransform>();
            image = GetComponent<Image>();
            mask = GetComponent<RectMask2D>();
            text = GetComponent<TextMeshProUGUI>();
            return this;
        }

        public static TreeNodeRender InstantiateAsRoot(Transform parent)
        {
            return InstantiateAsRoot(parent, false);
        }

        public static TreeNodeRender InstantiateAsRoot(Transform parent, bool isText)
        {
            var rh = RenderHandler.current;
            GameObject prefab = null;
            if (rh != null) prefab = isText ? rh.renderNodeTextPrefab : rh.renderNodePrefab;

            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, parent);
                go.name = isText ? "Node (Text)" : "Node";
            }
            else
            {
                go = BuildProcedural(parent, isText);
            }

            var node = go.GetComponent<TreeNodeRender>();
            if (node == null)
            {
                Destroy(go);
                return null;
            }
            node.CacheComponents();

            // 文字节点如果预制体里没挂 TMP（比如工程还没导入 TMP Essentials），运行时代补一个。
            // 注意：TMP 资源缺失时 TMP_Settings.defaultFontAsset 自己会抛空引用（不是返回 null），
            // 所以补建过程必须 fail-soft —— 文字只是装饰，不能把整棵 UI 树带崩。
            if (isText && node.text == null)
            {
                if (AddText(go) != null) node.CacheComponents();
            }
            return node;
        }

        /// <summary>
        /// 取 TMP 默认字体。工程没导入 TMP Essentials 时这个属性内部会抛空引用，
        /// 而不是老老实实返回 null —— 所以必须 try 住，否则一个标题节点就能中断整个 Build。
        /// </summary>
        private static TMP_FontAsset TryGetDefaultFont()
        {
            try { return TMP_Settings.defaultFontAsset; }
            catch (Exception) { return null; }
        }

        private static bool warnedNoFont;

        /// <summary>补一个文字组件。没有可用字体就不补 —— 宁可暂时没有数字，也不要 TMP 每帧刷红字。</summary>
        private static TextMeshProUGUI AddText(GameObject go)
        {
            TMP_FontAsset font = TryGetDefaultFont();
            if (font == null)
            {
                if (!warnedNoFont)
                {
                    warnedNoFont = true;
                    Debug.LogWarning("[PSInventory] TMP 默认字体不可用（多半是 TMP Essentials 没导入成功）：标题与数量暂不显示，其余功能不受影响。退出 Play 后执行 Window > TextMeshPro > Import TMP Essential Resources，再 Play 一次即可。");
                }
                return null;
            }

            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.raycastTarget = false;
            tmp.fontSize = 12f;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.font = font;
            return tmp;
        }

        /// <summary>没有预制体时的等价物：RectTransform + Image（文字节点再加 TMP）。</summary>
        private static GameObject BuildProcedural(Transform parent, bool isText)
        {
            var go = new GameObject(isText ? "Node (Text)" : "Node", typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;

            // 图节点才加 Image；文字节点只能有 TMP —— 两者都会抢同一个 CanvasRenderer，
            // 挂在同一个 GameObject 上会互相覆盖（原版也是两个独立 prefab）。
            if (!isText)
            {
                var image = go.AddComponent<Image>();
                image.raycastTarget = false;
                image.color = new Color(1f, 1f, 1f, 0f);
                if (RenderHandler.current != null && RenderHandler.current.whiteSquare != null)
                {
                    image.sprite = RenderHandler.current.whiteSquare;
                }
            }
            else
            {
                AddText(go);
            }

            return go;
        }

        /// <summary>临时节点（默认挂到 tempRoot 下）。</summary>
        public static TreeNodeRender Spawn()
        {
            return InstantiateAsRoot(RenderHandler.current.tempRoot.rectTransform, false);
        }

        public static TreeNodeRender SpawnText()
        {
            return InstantiateAsRoot(RenderHandler.current.tempRoot.rectTransform, true);
        }

        /// <summary>承载某个元素的节点。</summary>
        public static TreeNodeRender Spawn(PixelElement element, string editorObjectName = "Element")
        {
            var node = InstantiateAsRoot(RenderHandler.current.tempRoot.rectTransform, false);
            node.gameObject.name = editorObjectName + " Node";
            node.element = element;
            return node;
        }

        /// <summary>窗口根节点。</summary>
        public static TreeNodeRender Spawn(PixelWindow window, string editorObjectName = "Window")
        {
            var node = InstantiateAsRoot(RenderHandler.current.windowRoot.rectTransform, false);
            node.gameObject.name = editorObjectName + " Node";
            node.window = window;
            return node;
        }

        /// <summary>一次性设好图片的精灵、颜色与射线开关（节点没有 Image 时静默跳过）。</summary>
        public TreeNodeRender CacheImage(Sprite sprite, Color color, bool raycastTarget)
        {
            if (image == null) return this;
            if (sprite != null) image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.color = color;
            image.raycastTarget = raycastTarget;
            return this;
        }

        /// <summary>打开接收射线，并建一张新的事件表。</summary>
        public TreeNodeRender InitEventHandler()
        {
            if (image != null) image.raycastTarget = true;
            if (text != null) text.raycastTarget = true;
            eventHandler = new MultiEventHandler();
            return this;
        }

        /// <summary>
        /// 借用别人的事件表。物品的每个格子都这么干：
        /// 格子各自是独立节点（这样射线只在实际占用的格子上命中），
        /// 但事件全部汇到物品那一份表里，业务侧只注册一次。
        /// 注意：enter/exit 会因为穿过格子而反复触发，只适合挂 down/drag/up 这类。
        /// </summary>
        public TreeNodeRender ShareEventHandler(TreeNodeRender other)
        {
            if (other != null) eventHandler = other.eventHandler;
            return this;
        }

        // ─────────── 父子 ───────────

        public TreeNodeRender SetParentOverlayRoot()
        {
            return SetParent(RenderHandler.current.overlayRoot);
        }

        public TreeNodeRender SetParentTempRoot()
        {
            return SetParent(RenderHandler.current.tempRoot);
        }

        public TreeNodeRender SetParentWindowRoot()
        {
            return SetParent(RenderHandler.current.windowRoot);
        }

        public TreeNodeRender SetParent(TreeNodeRender newParent)
        {
            return SetParent(newParent, false);
        }

        public TreeNodeRender SetParent(TreeNodeRender newParent, bool worldPositionStays)
        {
            if (newParent == null) return this;

            rectTransform.SetParent(newParent.rectTransform, worldPositionStays);
            if (worldPositionStays)
            {
                Vector3 lp = rectTransform.localPosition;
                if (lp.z != 0f)
                {
                    lp.z = 0f;
                    rectTransform.localPosition = lp;
                }
            }
            parent = newParent;
            return this;
        }

        public TreeNodeRender ResetParent()
        {
            return SetParent(RenderHandler.current.tempRoot, true);
        }

        public TreeNodeRender RemoveParent()
        {
            rectTransform.SetParent(RenderHandler.current.tempRoot.rectTransform);
            parent = null;
            return this;
        }

        // ─────────── 反查 ───────────

        public PixelWindow FindParentWindow()
        {
            if (window != null) return window;
            if (parent == null) return null;
            return parent.FindParentWindow();
        }

        public PixelElement FindParentElement()
        {
            if (element != null) return element;
            if (parent == null) return null;
            return parent.FindParentElement();
        }

        /// <summary>沿父链找最近的 T。窗口先于元素，和原版一致。</summary>
        public T FindParentElement<T>()
        {
            if (window is T) return (T)(object)window;
            if (element is T) return (T)element;
            if (parent == null) return default(T);
            return parent.FindParentElement<T>();
        }

        // ─────────── 事件转发（第一个返回 true 的吃掉）───────────

        /// <summary>
        /// 全局一份的双击判定。挂在静态上而不是每个节点一份：判定本身就要求"跨两次点击"，
        /// 每节点一份等于每次都是第一次点击。
        /// </summary>
        private static readonly DoubleClickTracker doubleClick = new DoubleClickTracker();

        /// <summary>拖动、切窗口时把双击记录断掉，免得"拖完松手恰好隔得很近"被认成双击。</summary>
        public static void ResetDoubleClickTracking()
        {
            doubleClick.Reset();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            // 双击优先。判定键是事件表而不是节点：一件物品的所有格子共用一份事件表，
            // 点在相邻格子上仍然是"同一个目标"。
            if (doubleClick.ShouldFire(eventHandler, Time.unscaledTime))
            {
                if (MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseDoubleClickFunc : null, eventData))
                    return;
            }

            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseClickFunc : null, eventData);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseDownFunc : null, eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseUpFunc : null, eventData);
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseMoveFunc : null, eventData);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseEnterFunc : null, eventData);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseExitFunc : null, eventData);
        }

        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mousePotentialDragFunc : null, eventData);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseBeginDragFunc : null, eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseDragFunc : null, eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseEndDragFunc : null, eventData);
        }

        public void OnDrop(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseDropFunc : null, eventData);
        }

        public void OnScroll(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseScrollFunc : null, eventData);
        }

        public void OnSelect(BaseEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.selectFunc : null, eventData);
        }

        public void OnDeselect(BaseEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.deselectFunc : null, eventData);
        }

        public void OnUpdateSelected(BaseEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.updateSelectedFunc : null, eventData);
        }

        /// <summary>
        /// 手动派发一次双击。正常路径已经由 <see cref="OnPointerClick"/> 自动判定并派发了，
        /// 这个入口留给"想绕过时间判定、直接触发一次双击"的地方（快捷键、自动化测试）。
        /// </summary>
        public void FireDoubleClick(PointerEventData eventData)
        {
            MultiEventHandler.Fire(eventHandler != null ? eventHandler.mouseDoubleClickFunc : null, eventData);
        }
    }
}
