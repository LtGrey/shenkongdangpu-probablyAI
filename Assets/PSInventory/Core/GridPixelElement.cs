using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 通用格子排布元素。对应原游戏 GridPixelElement（456 行）。
    ///
    /// 它不是「背包」，是一块按行列摆子元素的画布：
    /// 每格先建一个 inner 节点，子元素挂到对应 inner 上，位置全由整数像素算出来。
    /// 原版用它排快捷栏、排按钮、排属性表 —— 背包是 GameGridInventory，不是这个。
    ///
    /// 裁掉的：MachineryContainer（机器内部存储）、ButtonElement（隐藏态判定）。
    /// 保留的：列宽取该列最宽子元素（justifyWidth）、居中、空格子不占位、间距。
    /// </summary>
    public class GridPixelElement : PixelElement, GraphNodeStorage
    {
        public readonly int gridWidth;
        public readonly int gridHeight;
        public bool isCentered;
        public bool justifyWidth = true;

        private int xSpacing = -1;
        private int ySpacing = -1;
        private bool validateLock;

        private readonly TreeNodeRender[] childInners;
        private readonly PixelElement[] childElements;
        private readonly Vector2Int[] childMinimumSize;

        public TreeNodeRender handler { get; private set; }
        public TreeNodeRender inner { get; private set; }
        public RectTransform rectTransform { get { return handler != null ? handler.rectTransform : null; } }

        public int widthPixels { get; private set; }
        public int heightPixels { get; private set; }
        public bool canResize { get { return false; } }

        public GraphNodeStorage parent { get; private set; }

        public List<GraphNodeStorage> parents
        {
            get
            {
                var list = new List<GraphNodeStorage>();
                if (parent != null) list.Add(parent);
                return list;
            }
        }

        public List<GraphNodeStorage> children
        {
            get
            {
                var list = new List<GraphNodeStorage>();
                for (int i = 0; i < childElements.Length; i++)
                {
                    var storage = childElements[i] as GraphNodeStorage;
                    if (storage != null) list.Add(storage);
                }
                return list;
            }
        }

        public GridPixelElement(int gridWidth, int gridHeight, bool isCentered = false)
        {
            this.gridWidth = Mathf.Max(1, gridWidth);
            this.gridHeight = Mathf.Max(1, gridHeight);
            this.isCentered = isCentered;

            int count = this.gridWidth * this.gridHeight;
            childElements = new PixelElement[count];
            childMinimumSize = new Vector2Int[count];

            if (RenderHandler.current != null)
            {
                handler = TreeNodeRender.Spawn(this, "Grid");
                inner = TreeNodeRender.Spawn().SetParent(handler);
                childInners = new TreeNodeRender[count];
                for (int i = 0; i < count; i++)
                {
                    childInners[i] = TreeNodeRender.Spawn().SetParent(inner);
                }
            }

            Validate();
        }

        public GridPixelElement SetSpacing(int x, int y)
        {
            xSpacing = x;
            ySpacing = y;
            Validate();
            return this;
        }

        // ─────────── 排布 ───────────

        public void Validate()
        {
            if (validateLock || handler == null) return;
            validateLock = true;

            int grid = UISettings.gridSize;
            int[] columnWidth = new int[gridWidth];
            int[] rowHeight = new int[gridHeight];
            bool[] columnPad = new bool[gridWidth];
            bool[] rowPad = new bool[gridHeight];

            for (int x = 0; x < gridWidth; x++) columnWidth[x] = GetColumnWidth(x);
            for (int y = 0; y < gridHeight; y++) rowHeight[y] = GetRowHeight(y);
            for (int x = 0; x < gridWidth; x++) columnPad[x] = GetColumnPad(x);
            for (int y = 0; y < gridHeight; y++) rowPad[y] = GetRowPad(y);

            PixelWindow window = handler.FindParentWindow();
            int padX = xSpacing >= 0 ? xSpacing : (window != null ? window.xPadding : 0);
            int padY = ySpacing >= 0 ? ySpacing : (window != null ? window.yPadding : 0);

            int cursorY = 0;
            int maxWidth = 0;

            for (int y = 0; y < gridHeight; y++)
            {
                int cursorX = 0;
                for (int x = 0; x < gridWidth; x++)
                {
                    int index = y * gridWidth + x;
                    bool hidden = IsChildHidden(index);

                    int cellWidth = justifyWidth
                        ? columnWidth[x]
                        : (hidden ? 0 : Mathf.Max(Mathf.RoundToInt(SizeOf(childElements[index]).x), childMinimumSize[index].x));

                    var innerRect = childInners[index].rectTransform;
                    if (isCentered)
                    {
                        Vector2 childSize = SizeOf(childElements[index]);
                        innerRect.anchoredPosition = new Vector2(cursorX + (cellWidth - childSize.x) / 2f,
                                                                 -cursorY - (rowHeight[y] - childSize.y) / 2f);
                        innerRect.sizeDelta = childSize;
                    }
                    else
                    {
                        innerRect.anchoredPosition = new Vector2(cursorX, -cursorY);
                        innerRect.sizeDelta = new Vector2(cellWidth, rowHeight[y]);
                    }

                    cursorX += cellWidth + (columnPad[x] ? padX : 0);
                }

                cursorY += rowHeight[y] + (rowPad[y] ? padY : 0);
                maxWidth = Mathf.Max(maxWidth, cursorX);
            }

            widthPixels = maxWidth;
            heightPixels = cursorY;

            handler.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
            inner.rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);

            validateLock = false;
        }

        private static Vector2 SizeOf(PixelElement element)
        {
            return element == null ? Vector2.zero : new Vector2(element.widthPixels, element.heightPixels);
        }

        private bool IsChildHidden(int index)
        {
            PixelElement child = childElements[index];
            if (child == null) return true;
            if (child.handler != null && !child.handler.gameObject.activeSelf) return true;
            return false;
        }

        private int GetColumnWidth(int x)
        {
            if (x < 0 || x >= gridWidth) return 0;
            int width = 0;
            for (int y = 0; y < gridHeight; y++)
            {
                int index = y * gridWidth + x;
                if (IsChildHidden(index)) continue;
                width = Mathf.Max(width, Mathf.Max(childMinimumSize[index].x, childElements[index].widthPixels));
            }
            return width;
        }

        private int GetRowHeight(int y)
        {
            if (y < 0 || y >= gridHeight) return 0;
            int height = 0;
            for (int x = 0; x < gridWidth; x++)
            {
                int index = y * gridWidth + x;
                if (IsChildHidden(index)) continue;
                height = Mathf.Max(height, Mathf.Max(childMinimumSize[index].y, childElements[index].heightPixels));
            }
            return height;
        }

        private bool GetColumnPad(int x)
        {
            if (x < 0 || x >= gridWidth - 1) return false;
            for (int y = 0; y < gridHeight; y++)
            {
                if (!IsChildHidden(y * gridWidth + x)) return true;
            }
            return false;
        }

        private bool GetRowPad(int y)
        {
            if (y < 0 || y >= gridHeight - 1) return false;
            for (int x = 0; x < gridWidth; x++)
            {
                if (!IsChildHidden(y * gridWidth + x)) return true;
            }
            return false;
        }

        // ─────────── PixelElement ───────────

        public int WidthPixelsClamp(int width) { return widthPixels; }
        public int HeightPixelsClamp(int height) { return heightPixels; }
        public void ResizePixels(int width, int height) { }
        public int XClamp(int x) { return 0; }
        public int YClamp(int y) { return 0; }

        public bool Attach(PixelElement element)
        {
            for (int y = 0; y < gridHeight; y++)
            {
                for (int x = 0; x < gridWidth; x++)
                {
                    if (Attach(element, x, y)) return true;
                }
            }
            return false;
        }

        public bool AttachPos(PixelElement element, int x, int y)
        {
            return Attach(element, x, y);
        }

        public bool Attach(PixelElement element, int x, int y, int minimumWidth = 0, int minimumHeight = 0)
        {
            int index = y * gridWidth + x;
            if (index < 0 || index >= childElements.Length) return false;
            if (childElements[index] != null) return false;
            if (element == null) return false;

            var storage = element as GraphNodeStorage;
            if (storage != null && !AddParent(storage)) return false;

            childElements[index] = element;
            childMinimumSize[index] = new Vector2Int(minimumWidth, minimumHeight);
            element.handler.SetParent(childInners[index]);
            element.handler.rectTransform.anchoredPosition = Vector2.zero;

            Validate();
            return true;
        }

        public bool Detach(PixelElement element)
        {
            int index = Array.FindIndex(childElements, c => c == element);
            if (index < 0) return false;

            var storage = element as GraphNodeStorage;
            if (storage != null && !RemoveParent(storage)) return false;

            childElements[index] = null;
            childMinimumSize[index] = Vector2Int.zero;
            if (element.handler != null) element.handler.ResetParent();

            Validate();
            return true;
        }

        public void DetachAll()
        {
            for (int i = childElements.Length - 1; i >= 0; i--)
            {
                if (childElements[i] != null) Detach(childElements[i]);
            }
        }

        public PixelElement GetElement(int x, int y)
        {
            int index = y * gridWidth + x;
            if (index < 0 || index >= childElements.Length) return null;
            return childElements[index];
        }

        // ─────────── 图 ───────────

        public bool AddParent(GraphNodeStorage node)
        {
            if (parent != null) return false;
            parent = node;
            return true;
        }

        public bool RemoveParent(GraphNodeStorage node)
        {
            if (parent != node) return false;
            parent = null;
            return true;
        }

        public bool MayHaveValidInventorySlot(GameItem item)
        {
            return InventoryQuery.AnySlot(this, item);
        }

        public SlotMarker TryFindOneValidInventorySlot(GameItem item)
        {
            return InventoryQuery.FindSlot(this, item);
        }
    }
}
