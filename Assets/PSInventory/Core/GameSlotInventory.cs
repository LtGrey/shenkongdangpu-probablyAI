using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// 单格容器。对应原游戏 GameSlotInventory（665 行）。
    ///
    /// 它是「装备栏 / 快捷栏 / 输入输出口」那类只装一件东西的槽。
    /// 和 GameGridInventory 的差别只有三条：
    ///  1. 只持有一件（currentItem），新东西进不来除非先拿走；
    ///  2. 不接受自由落位 —— 装进去就摆在 (0,0) 的固定朝向上，这是 defaultOrientation 的意义；
    ///  3. 没有碰撞判定，只有「鼠标在不在框里」。
    ///
    /// 裁掉的：stealUI（把别的窗口的 UI 借过来渲染）、MachineryStorageOwner。
    /// </summary>
    public class GameSlotInventory : GameInventory, PixelElement
    {
        /// <summary>放进去时强制用的朝向（0..3）。装备栏一般固定 0。</summary>
        public readonly int defaultOrientation;

        private GameItem currentItem;
        private int defaultGridWidth;
        private int defaultGridHeight;

        public TreeNodeRender handler { get; private set; }
        public TreeNodeRender inner { get; private set; }
        private TreeNodeRender background;
        private TreeNodeRender highlight;

        public int widthPixels { get; private set; }
        public int heightPixels { get; private set; }
        public bool canResize { get { return false; } }
        public RectTransform rectTransform { get { return handler != null ? handler.rectTransform : null; } }

        public GameItem childItem { get { return currentItem; } }

        public override List<GameItem> childItems
        {
            get
            {
                var list = new List<GameItem>();
                if (currentItem != null) list.Add(currentItem);
                return list;
            }
        }

        public override List<GraphNodeStorage> children
        {
            get
            {
                var list = new List<GraphNodeStorage>();
                if (currentItem != null) list.Add(currentItem);
                return list;
            }
        }

        public GameSlotInventory() : this(1, 1, 0) { }

        public GameSlotInventory(int defaultGridWidth, int defaultGridHeight, int defaultOrientation = 0)
        {
            this.defaultGridWidth = Mathf.Max(1, defaultGridWidth);
            this.defaultGridHeight = Mathf.Max(1, defaultGridHeight);
            this.defaultOrientation = ((defaultOrientation % 4) + 4) % 4;
            identifier = "slot " + this.defaultGridWidth + "x" + this.defaultGridHeight;

            BuildNodes();
            Validate();
        }

        private void BuildNodes()
        {
            if (RenderHandler.current == null) return;

            handler = TreeNodeRender.Spawn(this, "Slot");
            handler.InitEventHandler();
            handler.CacheImage(null, Color.clear, false);

            background = TreeNodeRender.Spawn().SetParent(handler);
            background.CacheImage(RenderHandler.current.whiteSquare, UISettings.cellBackground, true);
            background.InitEventHandler();
            background.eventHandler.mouseDownFunc.Add(delegate
            {
                PixelWindow w = background.FindParentWindow();
                if (w != null) w.ToFront();
                return true;
            });

            highlight = TreeNodeRender.Spawn().SetParent(background);
            highlight.CacheImage(RenderHandler.current.whiteSquare, UISettings.mayHighlight, false);
            highlight.image.enabled = false;

            inner = TreeNodeRender.Spawn().SetParent(handler);
            ApplyItemVisibility();
        }

        /// <summary>骨架模式关掉物品层（inner）。背景、边框、高亮仍在 background 下，照画。</summary>
        protected override void ApplyItemVisibility()
        {
            if (inner == null) return;
            if (inner.gameObject.activeSelf == hideItems) inner.gameObject.SetActive(!hideItems);
        }

        // ─────────── 尺寸 ───────────

        /// <summary>
        /// 换槽的格数（Play 中改「宽/高（格）」走这条路）。槽的尺寸还会被装进去的物品撑开，
        /// 这里换的只是「空着时的底线尺寸」。
        /// </summary>
        public bool SetGridSize(int w, int h)
        {
            w = Mathf.Max(1, w);
            h = Mathf.Max(1, h);
            if (defaultGridWidth == w && defaultGridHeight == h) return false;

            defaultGridWidth = w;
            defaultGridHeight = h;
            identifier = "slot " + w + "x" + h;
            Validate();
            return true;
        }

        public override void Validate()
        {
            if (handler == null) return;
            int g = UISettings.gridSize;

            int w = Mathf.Max(defaultGridWidth, currentItem != null ? currentItem.modifiedShape.globalWidth : 0);
            int h = Mathf.Max(defaultGridHeight, currentItem != null ? currentItem.modifiedShape.globalHeight : 0);

            widthPixels = w * g;
            heightPixels = h * g;

            handler.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            background.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            inner.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            highlight.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            highlight.rectTransform.anchoredPosition = Vector2.zero;

            if (currentItem != null) currentItem.Validate();
        }

        /// <summary>尺度和配色改过之后重刷（配合 UISettings 的在线调参）。</summary>
        public void RefreshStyle()
        {
            if (handler == null) return;
            Validate();
            if (background != null && background.image != null)
                background.image.color = UISettings.cellBackground;
        }

        // ─────────── PixelElement ───────────

        public int WidthPixelsClamp(int width) { return widthPixels; }
        public int HeightPixelsClamp(int height) { return heightPixels; }
        public void ResizePixels(int width, int height) { }
        public int XClamp(int x) { return 0; }
        public int YClamp(int y) { return 0; }
        public bool Attach(PixelElement element) { return false; }
        public bool Detach(PixelElement element) { return false; }

        public Vector2 ScreenToContainerLocal(Vector2 screenPosition)
        {
            if (handler == null) return screenPosition;
            Canvas canvas = RenderHandler.current != null ? RenderHandler.current.windowUICanvas : null;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPosition, cam, out local))
                return local;
            return screenPosition;
        }

        // ─────────── 判定 ───────────

        public override bool MayHaveValidInventorySlot(GameItem item)
        {
            if (item == null) return false;
            if (IsInsertLocked()) return false;
            if (mayInventoryAddItemFunc != null && !mayInventoryAddItemFunc(item, this)) return false;
            return true;
        }

        public override SlotMarker TryInventorySlot(GameItem item, int requestedNum, Vector2 itemGraphicsCenterPosition,
                                                    GridShape tempShape, TagSystem itemState)
        {
            var slot = new SlotMarker { item = item, inventory = this, itemGridShape = tempShape };
            if (item == null) return slot;

            if (tempShape == null) tempShape = item.modifiedShape;
            if (itemState == null) itemState = item.modifiedState;

            if (currentItem != null && currentItem != item) return slot;
            if (!MayHaveValidInventorySlot(item)) return slot;

            // 槽不认形状落位，只认「鼠标在不在框里」
            if (background != null && float.IsFinite(itemGraphicsCenterPosition.x) &&
                !background.rectTransform.rect.Contains(ScreenToContainerLocal(itemGraphicsCenterPosition)))
            {
                return slot;
            }

            slot.itemGridShape = new GridShapeBuilder(tempShape)
                .SetTransform(0, 0, false, defaultOrientation)
                .Build();

            if (!item.CheckIsStateValid(this, slot, tempShape, itemState)) return slot;
            if (!CheckAcceptParentShapeStateModifier(item, slot, tempShape, itemState)) return slot;

            int canGive = item.MaxNumRemove();
            int canTake = item.MaxNumAdd(slot);
            slot.numTransfer = Mathf.Min(Mathf.Min(canGive, canTake), requestedNum);
            if (slot.numTransfer < 1) return slot;

            int priority = 0;
            if (slotPriorityFunc != null) priority = Mathf.Max(priority, slotPriorityFunc(item, this, slot));
            if (item.parentInventory != null && item.parentInventory.slotPriorityFunc != null)
                priority = Mathf.Max(priority, item.parentInventory.slotPriorityFunc(item, this, slot));
            slot.priority = priority;

            return slot;
        }

        public override bool CheckInventorySlotStillValid(GameItem item, GridShape tempShape, TagSystem tempState)
        {
            if (item == null) return false;
            if (tempShape == null) tempShape = item.modifiedShape;
            if (tempState == null) tempState = item.modifiedState;
            if (!MayHaveValidInventorySlot(item)) return false;
            if (currentItem != null && currentItem != item) return false;

            var probe = new SlotMarker
            {
                item = item,
                inventory = this,
                itemGridShape = new GridShapeBuilder(tempShape).SetTransform(0, 0, false, defaultOrientation).Build(),
            };

            if (!item.CheckIsStateValid(this, probe, tempShape, tempState)) return false;
            if (!CheckChangeParentShapeStateModifier(item, probe, tempShape, tempState)) return false;
            if (item.MaxNumAdd(probe) < 1) return false;
            return true;
        }

        public override SlotMarker TryFindOneValidSlot(GameItem item)
        {
            if (item == null) return null;
            var slot = TryInventorySlot(item, item.unitCount, new Vector2(float.NegativeInfinity, 0f), null, null);
            return slot != null && slot.numTransfer > 0 ? slot : null;
        }

        public override SlotMarker GetItemInventorySlot(GameItem item)
        {
            if (item == null) return null;
            var slot = TryInventorySlot(item, item.unitCount, new Vector2(float.NegativeInfinity, 0f), null, null);
            if (slot == null) slot = new SlotMarker { item = item, inventory = this, itemGridShape = item.modifiedShape };
            slot.index = currentItem == item ? 0 : -1;
            return slot;
        }

        public override SlotMarker GetIncompleteItemInventorySlot(GameItem item)
        {
            if (item == null) return null;
            return new SlotMarker
            {
                item = item,
                inventory = this,
                itemGridShape = item.modifiedShape,
                index = currentItem == item ? 0 : -1,
            };
        }

        // ─────────── 提交 ───────────

        public override bool UncheckedAccept(GameItem item)
        {
            if (item == null) return false;
            if (currentItem == item) return false;
            if (currentItem != null) return false;
            if (item.parentInventory != null && item.parentInventory != this) return false;

            if (onSlotAddItemFunc != null) onSlotAddItemFunc(item, this, GetIncompleteItemInventorySlot(item));

            currentItem = item;
            item.parentInventory = this;

            var element = item as PixelElement;
            if (element != null && inner != null) element.SetRenderingParent(this);

            if (onSlotAddItemEndFunc != null) onSlotAddItemEndFunc(item, this, GetIncompleteItemInventorySlot(item));
            item.Validate();
            Validate();
            if (onSlotAddItemLateFunc != null) onSlotAddItemLateFunc(item, this, GetIncompleteItemInventorySlot(item));
            return true;
        }

        public override bool Expel(GameItem item)
        {
            if (item == null || currentItem != item) return false;

            if (onSlotRemoveItemFunc != null) onSlotRemoveItemFunc(item, this, GetIncompleteItemInventorySlot(item));

            var element = item as PixelElement;
            if (element != null && element.handler != null) element.handler.ResetParent();

            currentItem = null;
            item.parentInventory = null;

            if (onSlotRemoveItemEndFunc != null) onSlotRemoveItemEndFunc(item, this, null);
            Validate();
            if (onSlotRemoveItemLateFunc != null) onSlotRemoveItemLateFunc(item, this, null);
            return true;
        }

        // ─────────── 杂项 ───────────

        public override bool IsAdjacent(SlotMarker slot, SlotMarker other)
        {
            return true;
        }

        public override bool AddParent(GraphNodeStorage node)
        {
            parent = node;
            return true;
        }

        public override bool RemoveParent(GraphNodeStorage node)
        {
            if (parent == node) { parent = null; return true; }
            return false;
        }

        public override bool CheckShapePlacement(GameItem item, GridShape shape, List<GameItem> ignoredItems)
        {
            return currentItem == null || currentItem == item;
        }

        // ─────────── 高亮 ───────────

        public override List<TreeNodeRender> HighlightSlot(SlotMarker slot, RenderHandler.BackgroundColor color, bool doReplace)
        {
            var list = new List<TreeNodeRender>();
            if (highlight == null || slot == null) return list;
            if (highlight.image.enabled && !doReplace) return list;

            RenderHandler.current.SetHighlightColor(highlight.image, color, RenderHandler.BackgroundType.Smooth);
            list.Add(highlight);
            return list;
        }

        public override void ClearHighlight()
        {
            if (highlight != null) highlight.image.enabled = false;
        }

        public override List<TreeNodeRender> HighlightWholeInventory(RenderHandler.BackgroundColor color)
        {
            return HighlightSlot(new SlotMarker { inventory = this }, color, true);
        }

        public override string ToShortString()
        {
            return string.Format("{0}[{1}]", string.IsNullOrEmpty(identifier) ? "SlotInventory" : identifier,
                currentItem != null ? currentItem.displayName : "empty");
        }
    }
}
