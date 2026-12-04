using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// 自由网格容器。对应原游戏 GameGridInventory（1023 行）。
    ///
    /// 和原版一样，它自己就是渲染元素（GameInventory + PixelElement 双身份）：
    /// 数据只有「一个 List + 一张轮廓」，没有任何格子数组；
    /// 屏幕上的格子是算出来的、按需创建的节点。
    ///
    ///   handler
    ///   ├─ background          ← 底 + 格线 + 墙块 + 高亮池（全部是它的子节点）
    ///   └─ inner               ← 物品挂这里（带 RectMask2D，超出容器就裁掉）
    ///
    /// 高亮池按「格序号 = y * width + x」复用，不是每次拖拽都 new，
    /// 这是原版的做法，也让「ClearHighlight 只关 enabled」成为可能。
    ///
    /// 没有 RenderHandler 时自动降级成纯数据容器（handler == null，渲染全跳过），
    /// 方便不启 Unity 就跑逻辑测试。
    /// </summary>
    public class GameGridInventory : GameInventory, PixelElement
    {
        protected readonly List<GameItem> items = new List<GameItem>();

        /// <summary>容器可用区：1 = 墙/不可用，0 = 可放。越界也是墙。</summary>
        public GridShape inventoryShape { get; protected set; }

        // ─────────── 渲染 ───────────
        //
        //   handler
        //   ├─ background    ← 格子底 + 格线
        //   └─ inner         ← 物品层
        //
        // 容器只有格子，没有墙、没有边框。width × height 全部可放，
        // 外面要加什么（框、黑边、装饰）由上层自己决定。

        public TreeNodeRender handler { get; private set; }
        public TreeNodeRender inner { get; private set; }
        private TreeNodeRender background;
        private RectMask2D innerMask;

        private readonly List<TreeNodeRender> gridLines = new List<TreeNodeRender>();
        private readonly List<TreeNodeRender> highlightNodes = new List<TreeNodeRender>();

        private int lastShapeHash;
        private int lastGridSize = -1;
        private float transparency = 1f;

        public int widthPixels { get; private set; }
        public int heightPixels { get; private set; }
        public bool canResize { get { return false; } }
        public RectTransform rectTransform { get { return handler != null ? handler.rectTransform : null; } }

        public override bool SupportsGroupPlacement { get { return true; } }

        public override List<GameItem> childItems { get { return items; } }
        public override List<GraphNodeStorage> children { get { return new List<GraphNodeStorage>(items); } }

        public int width { get { return inventoryShape.width; } }
        public int height { get { return inventoryShape.height; } }

        // ─────────── 构造 ───────────

        protected GameGridInventory()
        {
            BuildNodes();
        }

        public GameGridInventory(int width, int height) : this()
        {
            // 全是格子，没有墙 —— width × height 一律可放。
            // 越界仍然不可放（SetOutside），那是几何边界，不是"墙"。
            inventoryShape = new GridShape(Mathf.Max(1, width), Mathf.Max(1, height));
            inventoryShape.SetOutside(1);
            identifier = "grid " + width + "x" + height;
            Validate();
        }

        private void BuildNodes()
        {
            if (RenderHandler.current == null) return;

            handler = TreeNodeRender.Spawn(this, "Inventory");
            handler.InitEventHandler();
            handler.CacheImage(null, Color.clear, false);

            // 格子底。只是一块纯色 —— 不描边、不铺黑底，边界靠格线自己说清楚。
            background = TreeNodeRender.Spawn().SetParent(handler);
            background.CacheImage(RenderHandler.current.whiteSquare, UISettings.cellBackground, true);
            background.InitEventHandler();
            background.eventHandler.mouseDownFunc.Add(delegate
            {
                PixelWindow w = background.FindParentWindow();
                if (w != null) w.ToFront();
                return true;
            });

            inner = TreeNodeRender.Spawn().SetParent(handler);
            innerMask = inner.gameObject.AddComponent<RectMask2D>();
            innerMask.padding = new Vector4(-UISettings.gridSize, -UISettings.gridSize,
                                            -UISettings.gridSize, -UISettings.gridSize);
            ApplyItemVisibility();
        }

        /// <summary>
        /// 骨架模式就是把物品层（inner）关掉。
        /// 格子底、格线在 background 下，一根都不受影响 —— 这正是要的效果。
        /// </summary>
        protected override void ApplyItemVisibility()
        {
            if (inner == null) return;
            if (inner.gameObject.activeSelf == hideItems) inner.gameObject.SetActive(!hideItems);
        }

        // ─────────── 渲染同步 ───────────

        public override void Validate()
        {
            ValidateShape();
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null) items[i].Validate();
            }
        }

        /// <summary>只重算容器自己的视觉（尺寸、格线）。格宽没变就只挪尺寸，不重建线。</summary>
        public void ValidateShape()
        {
            if (handler == null || inventoryShape == null) return;

            int g = UISettings.gridSize;
            widthPixels = inventoryShape.width * g;
            heightPixels = inventoryShape.height * g;

            int hash = ComputeShapeHash(inventoryShape);
            if (hash != lastShapeHash || g != lastGridSize)
            {
                lastShapeHash = hash;
                lastGridSize = g;
                RebuildStatic();
            }

            // 遮罩是按格宽外扩一格的（物品贴边时不该被切），格宽变了这圈外扩也得跟着变，
            // 否则大格宽下边缘那一圈物品会被裁掉一条。
            if (innerMask != null && innerMask.padding.x != -g)
            {
                innerMask.padding = new Vector4(-g, -g, -g, -g);
            }

            handler.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            inner.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);

            // 格子铺满整个容器，没有内缩
            background.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            background.rectTransform.anchoredPosition = Vector2.zero;

            Color32 c = UISettings.cellBackground;
            c.a = (byte)Mathf.RoundToInt(Mathf.Clamp01(transparency) * 255f);
            background.image.color = c;

            ApplyGridVisibility();
        }

        /// <summary>
        /// 格子底 + 格线一起显示/隐藏。关掉之后容器只剩物品：
        /// 底图是一块透明矩形（仍然接收点击，用来把窗口提到最前），格线整条禁用。
        /// </summary>
        private void ApplyGridVisibility()
        {
            bool show = UISettings.showGrid;

            if (background != null && background.image != null)
                background.image.enabled = show;

            for (int i = 0; i < gridLines.Count; i++)
            {
                if (gridLines[i] != null && gridLines[i].image != null)
                    gridLines[i].image.enabled = show;
            }
        }

        public GameGridInventory SetTransparency(float value)
        {
            transparency = Mathf.Clamp01(value);
            ValidateShape();
            return this;
        }

        /// <summary>
        /// 换容器的格数（Play 中改「宽/高（格）」走这条路）。
        ///
        /// 数据一件都不挪：格坐标是绝对的，(x,y) 就是 (x,y)。缩小以后跑到新边界外的物品
        /// 会被 RectMask2D 裁掉，再调大就原样回来 —— 调参时最不希望的就是「一改尺寸东西全被搬走」。
        /// 返回 false 表示格数没变，什么都没做。
        /// </summary>
        public bool ResizeGrid(int w, int h)
        {
            w = Mathf.Max(1, w);
            h = Mathf.Max(1, h);
            if (inventoryShape != null && inventoryShape.width == w && inventoryShape.height == h) return false;

            // 全是格子，没有墙 —— 和构造时保持一致，只留几何边界
            inventoryShape = new GridShape(w, h);
            inventoryShape.SetOutside(1);
            identifier = "grid " + w + "x" + h;

            Validate();
            return true;
        }

        /// <summary>
        /// 配色改过之后重刷一遍。底板、格线、墙块、高亮块的贴图与尺寸都挂在节点上，
        /// 建好之后各自记着自己的颜色，所以必须显式重走一遍 —— Validate() 只管尺寸。
        /// </summary>
        public void RefreshStyle()
        {
            if (handler == null) return;
            int g = UISettings.gridSize;

            byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(transparency) * 255f);

            if (background != null && background.image != null)
            {
                Color32 c = UISettings.cellBackground;
                c.a = alpha;
                background.image.color = c;
                background.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            }

            for (int i = 0; i < gridLines.Count; i++)
            {
                var line = gridLines[i];
                if (line == null || line.image == null) continue;
                line.image.color = UISettings.cellBorder;
            }

            for (int i = 0; i < highlightNodes.Count; i++)
            {
                var node = highlightNodes[i];
                if (node == null) continue;
                node.rectTransform.sizeDelta = new Vector2(g, g);
            }

            ApplyGridVisibility();
        }

        private void RebuildStatic()
        {
            int g = UISettings.gridSize;
            int w = inventoryShape.width;
            int h = inventoryShape.height;

            // 格线：w 条竖线 + h 条横线，挂在 background 下，从左上角起算。
            // 线数是「格数」而不是「格数+1」—— 最后一条落在容器外 1px 上会溢出去，
            // 而且最外框本来就该由上层画，不该由格线兼任。
            int needed = Mathf.Max(0, w + h);
            while (gridLines.Count < needed)
            {
                var line = TreeNodeRender.Spawn().SetParent(background);
                line.CacheImage(RenderHandler.current.whiteSquare, UISettings.cellBorder, false);
                gridLines.Add(line);
            }

            int index = 0;
            for (int x = 0; x < w; x++)
            {
                var line = gridLines[index++];
                line.gameObject.SetActive(true);
                line.rectTransform.sizeDelta = new Vector2(1f, heightPixels);
                line.rectTransform.anchoredPosition = new Vector2(x * g, 0f);
            }
            for (int y = 0; y < h; y++)
            {
                var line = gridLines[index++];
                line.gameObject.SetActive(true);
                line.rectTransform.sizeDelta = new Vector2(widthPixels, 1f);
                line.rectTransform.anchoredPosition = new Vector2(0f, -y * g);
            }
            for (int i = index; i < gridLines.Count; i++) gridLines[i].gameObject.SetActive(false);

            ClearAllHighlights();
        }

        private void ClearAllHighlights()
        {
            for (int i = 0; i < highlightNodes.Count; i++)
                if (highlightNodes[i] != null && highlightNodes[i].image != null)
                    highlightNodes[i].image.enabled = false;
        }

        private static int ComputeShapeHash(GridShape s)
        {
            unchecked
            {
                int hash = s.width * 73856093 ^ s.height * 19349663;
                for (int i = 0; i < s.data.Length; i++) hash = hash * 31 + s.data[i];
                return hash;
            }
        }

        // ─────────── PixelElement ───────────

        public int WidthPixelsClamp(int width) { return widthPixels; }
        public int HeightPixelsClamp(int height) { return heightPixels; }
        public void ResizePixels(int width, int height) { }
        public int XClamp(int x) { return 0; }
        public int YClamp(int y) { return 0; }
        public bool Attach(PixelElement element) { return false; }
        public bool Detach(PixelElement element) { return false; }

        // ─────────── 判定 ───────────

        /// <summary>
        /// 屏幕坐标 → 容器本地坐标（原点是左上角，x 向右，y 向下）。
        /// 原版直接用 InverseTransformPoint，要求调用方给世界坐标；
        /// 这里用 ScreenPointToLocalPointInRectangle，Scale With Screen Size 的画布也能对。
        /// </summary>
        public Vector2 ScreenToContainerLocal(Vector2 screenPosition)
        {
            if (handler == null) return screenPosition;

            Canvas canvas = RenderHandler.current != null ? RenderHandler.current.windowUICanvas : null;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPosition, cam, out local))
                return local;
            return screenPosition;
        }

        /// <summary>
        /// 屏幕位置 → 物品新形状。
        /// 这是「拖到哪就放哪」的手感来源：以物品中心对齐鼠标，再除以格宽四舍五入，
        /// 不磁吸到格心，所以小物品也是连续落位。
        /// </summary>
        public GridShape GetGridPosition(Vector2 screenPosition, GridShape shape)
        {
            float u = UISettings.gridSize;
            float w = (shape.maxX - shape.minX + 1) * u;
            float h = (shape.maxY - shape.minY + 1) * u;

            Vector2 local = ScreenToContainerLocal(screenPosition);
            local.y = -local.y;
            local.x -= w / 2f;
            local.y -= h / 2f;

            return new GridShapeBuilder(shape)
                .SetPosition(Mathf.RoundToInt(local.x / u), Mathf.RoundToInt(local.y / u))
                .Build();
        }

        public override SlotMarker TryInventorySlot(GameItem item, int requestedNum, Vector2 itemGraphicsCenterPosition,
                                                    GridShape tempShape, TagSystem itemState)
        {
            var slot = new SlotMarker
            {
                item = item,
                inventory = this,
                itemGridShape = tempShape,
            };

            if (item == null) return slot;
            if (!MayHaveValidInventorySlot(item)) return slot;

            if (tempShape == null) tempShape = item.modifiedShape;
            if (itemState == null) itemState = item.modifiedState;

            bool hasPointer = float.IsFinite(itemGraphicsCenterPosition.x);
            if (hasPointer)
            {
                tempShape = GetGridPosition(itemGraphicsCenterPosition, tempShape);
            }
            slot.itemGridShape = tempShape;

            // 0) 落点正压在某件物品身上？先问这两件之间有没有事可做（倒液体）。
            //
            //    这一条必须排在「形状落在容器内」之前：倒液体不需要拖拽物落位。
            //    滴管比瓶子长，靠在容器角落时拖拽物的形状会出界，但压上去的位置是一清二楚的 ——
            //    按形状判的话，玩家把滴管拖到角落那瓶水上面就倒不进去了。
            //
            //    认「压在哪件身上」用的是**中心格**而不是求交：求交会把"擦边"也算进去，
            //    玩家想把瓶子放在旁边，结果一挨着就触发了倒液体。中心格压在谁的格子上才算压上。
            if (hasPointer)
            {
                int cx = tempShape.minX + tempShape.globalWidth / 2;
                int cy = tempShape.minY + tempShape.globalHeight / 2;

                for (int i = 0; i < items.Count; i++)
                {
                    GameItem other = items[i];
                    if (other == item) continue;
                    if (other.modifiedShape == null || other.modifiedShape.Get(cx, cy) == 0) continue;

                    // 中心格被这件占着 —— 这一格不可能再放东西，最多是"对它做点什么"
                    IItemInteraction interaction = ItemInteractions.Find(item, other);
                    if (interaction == null) break;

                    slot.interaction = interaction;
                    slot.targetItem = other;
                    // 高亮照着目标的外轮廓画：HighlightSlot 只认 itemGridShape，
                    // 换成目标形状就自动亮起来了，不用给渲染层加任何分支
                    slot.itemGridShape = other.modifiedShape;
                    slot.priority = 1;   // 压到物品上时，优先于"放回旁边的空格"
                    return slot;
                }
            }

            // 1) 形状整体落在容器可用区
            if (!tempShape.FullyIntersects(inventoryShape, (itemCell, invCell) => itemCell != 1 || invCell == 0))
                return slot;

            // 2) 不和已放置物品重叠（允许忽略自己）
            for (int i = 0; i < items.Count; i++)
            {
                GameItem other = items[i];
                if (other == item && requestedNum >= item.unitCount) continue;
                if (tempShape.Intersects(other.modifiedShape)) return slot;
            }

            // 3) 物品状态是否允许
            if (!item.CheckIsStateValid(this, slot, tempShape, itemState)) return slot;

            // 4) 父级（嵌套容器）还装得下吗
            if (!CheckAcceptParentShapeStateModifier(item, slot, tempShape, itemState)) return slot;

            // 5) 能转移几个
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

            if (!tempShape.FullyIntersects(inventoryShape, (itemCell, invCell) => itemCell != 1 || invCell == 0))
                return false;

            for (int i = 0; i < items.Count; i++)
            {
                GameItem other = items[i];
                if (other == item) continue;
                if (tempShape.Intersects(other.modifiedShape)) return false;
            }

            var probe = new SlotMarker { item = item, inventory = this, itemGridShape = tempShape };
            if (!item.CheckIsStateValid(this, probe, tempShape, tempState)) return false;
            if (!CheckChangeParentShapeStateModifier(item, probe, tempShape, tempState)) return false;
            if (item.MaxNumAdd(probe) < 1) return false;
            return true;
        }

        public override bool CheckShapePlacement(GameItem item, GridShape shape, List<GameItem> ignoredItems)
        {
            if (item == null || shape == null) return false;
            if (!shape.FullyIntersects(inventoryShape, (itemCell, invCell) => itemCell != 1 || invCell == 0))
                return false;

            for (int i = 0; i < items.Count; i++)
            {
                GameItem other = items[i];
                if (other == item) continue;
                if (ignoredItems != null && ignoredItems.Contains(other)) continue;
                if (shape.Intersects(other.modifiedShape)) return false;
            }

            var probe = new SlotMarker { item = item, inventory = this, itemGridShape = shape };
            return item.CheckIsStateValid(this, probe, shape, item.modifiedState);
        }

        /// <summary>
        /// 找第一个能放的位置。顺序：逐格 → 4 种朝向 → 2 种翻转。
        /// 原版同名方法就是这么扫的，不做装箱优化。
        /// </summary>
        public override SlotMarker TryFindOneValidSlot(GameItem item)
        {
            if (item == null) return null;
            GridShape original = item.modifiedShape;

            for (int ori = 0; ori < 4; ori++)
            {
                for (int flip = 0; flip < 2; flip++)
                {
                    GridShape probe = original.Clone();
                    probe.orientation = ori;
                    probe.flipped = flip == 1;

                    int w = probe.globalWidth;
                    int h = probe.globalHeight;

                    for (int y = 0; y + h <= inventoryShape.height; y++)
                    {
                        for (int x = 0; x + w <= inventoryShape.width; x++)
                        {
                            probe.SetPosition(x, y);
                            if (!probe.FullyIntersects(inventoryShape, (a, b) => a != 1 || b == 0)) continue;

                            bool blocked = false;
                            for (int i = 0; i < items.Count; i++)
                            {
                                if (items[i] == item) continue;
                                if (probe.Intersects(items[i].modifiedShape)) { blocked = true; break; }
                            }
                            if (blocked) continue;

                            var slot = new SlotMarker
                            {
                                item = item,
                                inventory = this,
                                itemGridShape = probe.Clone(),
                            };
                            slot.numTransfer = Mathf.Min(item.MaxNumRemove(), Mathf.Max(1, item.MaxNumAdd(slot)));
                            if (slot.numTransfer < 1) continue;
                            return slot;
                        }
                    }
                }
            }
            return null;
        }

        public override bool MayHaveValidInventorySlot(GameItem item)
        {
            if (item == null) return false;
            if (IsInsertLocked()) return false;
            if (mayInventoryAddItemFunc != null && !mayInventoryAddItemFunc(item, this)) return false;
            return true;
        }

        // ─────────── 提交 ───────────

        public override bool UncheckedAccept(GameItem item)
        {
            if (item == null) return false;
            if (item.parentInventory != null && item.parentInventory != this)
            {
                item.parentInventory.Expel(item);
            }
            if (!items.Contains(item)) items.Add(item);
            item.parentInventory = this;

            // 渲染挂载：物品节点挪到 inner 下，坐标由 item.modifiedShape 决定
            var element = item as PixelElement;
            if (element != null && inner != null) element.SetRenderingParent(this);

            if (onSlotAddItemFunc != null) onSlotAddItemFunc(item, this, null);
            if (onSlotAddItemEndFunc != null) onSlotAddItemEndFunc(item, this, null);
            item.Validate();
            Validate();
            if (onSlotAddItemLateFunc != null) onSlotAddItemLateFunc(item, this, null);
            return true;
        }

        public override bool Expel(GameItem item)
        {
            if (item == null) return false;
            bool removed = items.Remove(item);
            if (removed)
            {
                if (onSlotRemoveItemFunc != null) onSlotRemoveItemFunc(item, this, null);

                var element = item as PixelElement;
                if (element != null && element.handler != null) element.handler.ResetParent();

                item.parentInventory = null;
                if (onSlotRemoveItemEndFunc != null) onSlotRemoveItemEndFunc(item, this, null);
                Validate();
                if (onSlotRemoveItemLateFunc != null) onSlotRemoveItemLateFunc(item, this, null);
            }
            return removed;
        }

        public override SlotMarker GetItemInventorySlot(GameItem item)
        {
            if (item == null) return null;
            var slot = new SlotMarker
            {
                item = item,
                inventory = this,
                itemGridShape = item.modifiedShape,
                index = items.IndexOf(item),
            };
            slot.numTransfer = item.unitCount;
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
                index = items.IndexOf(item),
            };
        }

        public override bool IsAdjacent(SlotMarker slot, SlotMarker other)
        {
            if (slot == null || other == null || slot.itemGridShape == null || other.itemGridShape == null) return false;
            GridShape a = slot.itemGridShape;
            GridShape b = other.itemGridShape;
            bool overlapX = a.minX <= b.maxX + 1 && a.maxX + 1 >= b.minX;
            bool overlapY = a.minY <= b.maxY + 1 && a.maxY + 1 >= b.minY;
            return overlapX && overlapY;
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

        // ─────────── 高亮 ───────────

        private void InitHighlightSquare()
        {
            var node = TreeNodeRender.Spawn().SetParent(background);
            node.CacheImage(RenderHandler.current.whiteSquare, UISettings.mayHighlight, false);
            node.rectTransform.sizeDelta = new Vector2(UISettings.gridSize, UISettings.gridSize);
            node.image.enabled = false;
            highlightNodes.Add(node);
        }

        private TreeNodeRender SetHighlightSquare(int x, int y, RenderHandler.BackgroundColor color, bool doReplace)
        {
            int grid = UISettings.gridSize;
            int index = y * inventoryShape.width + x;
            while (index >= highlightNodes.Count) InitHighlightSquare();

            var node = highlightNodes[index];
            node.rectTransform.anchoredPosition = new Vector2(x * grid, -y * grid);

            if (!node.image.enabled || doReplace)
            {
                RenderHandler.current.SetHighlightColor(node.image, color, RenderHandler.BackgroundType.Grid);
                return node;
            }
            return null;
        }

        /// <summary>
        /// 把一张形状染到格子上：只染「物品占格 ∩ 容器可用格」。
        /// 拖拽时每帧调，但只有颜色变化的那几格真的写 Image。
        /// </summary>
        public List<TreeNodeRender> HighlightShape(GridShape shape, RenderHandler.BackgroundColor color, bool doReplace)
        {
            var result = new List<TreeNodeRender>();
            if (handler == null || shape == null || inventoryShape == null) return result;

            for (int ly = 0; ly < shape.height; ly++)
            {
                for (int lx = 0; lx < shape.width; lx++)
                {
                    if (shape.data[ly * shape.width + lx] == 0) continue;

                    int gx, gy;
                    shape.ForwardTransform(lx, ly, out gx, out gy);
                    if (gx < 0 || gy < 0 || gx >= inventoryShape.width || gy >= inventoryShape.height) continue;
                    if (inventoryShape.Get(gx, gy) != 0) continue;

                    TreeNodeRender node = SetHighlightSquare(gx, gy, color, doReplace);
                    if (node != null) result.Add(node);
                }
            }
            return result;
        }

        public override List<TreeNodeRender> HighlightSlot(SlotMarker slot, RenderHandler.BackgroundColor color, bool doReplace)
        {
            if (slot == null) return new List<TreeNodeRender>();
            return HighlightShape(slot.itemGridShape, color, doReplace);
        }

        public override void ClearHighlight()
        {
            for (int i = 0; i < highlightNodes.Count; i++) highlightNodes[i].image.enabled = false;
        }

        public override List<TreeNodeRender> HighlightWholeInventory(RenderHandler.BackgroundColor color)
        {
            if (inventoryShape == null) return new List<TreeNodeRender>();
            var full = new GridShape(inventoryShape.width, inventoryShape.height, 1);
            return HighlightShape(full, color, true);
        }

        public override string ToShortString()
        {
            return string.Format("{0} {1}x{2}[{3}]",
                string.IsNullOrEmpty(identifier) ? "GridInventory" : identifier,
                width, height, items.Count);
        }
    }
}
