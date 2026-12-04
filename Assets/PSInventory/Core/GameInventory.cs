using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 容器抽象。对应原游戏 GameInventory（257 行）。
    ///
    /// 三个身份叠在一起（原版就是这样）：
    ///  · GraphNodeStorage —— 可嵌套，箱子能装进背包；
    ///  · TagSystem       —— 容器自己也能挂状态；
    ///  · 一堆抽象判定方法 —— 具体交由 GameGridInventory / GameSlotInventory。
    ///
    /// 注意 HighlightSlot 返回 TreeNodeRender：原版数据层直接依赖渲染层，
    /// 这里照抄不洗白，因为拖拽高亮确实需要拿到具体节点才能染色。
    /// </summary>
    public abstract class GameInventory : GameInventoryFunc, GraphNodeStorage
    {
        public string identifier = "";
        public bool overrideLockInsert;
        public bool overrideLockRemove;

        /// <summary>是否支持「一次性摆一组」（整理、批量装填）。</summary>
        public virtual bool SupportsGroupPlacement { get { return false; } }

        // ─────────── 骨架模式 ───────────
        //
        // 「只画骨架」：容器自己的节点（底色、格线、墙块、轮廓）照常画，
        // 物品一律藏起来。搭布局、量格子的时候用 —— 物品会挡住格线，
        // 但对位恰恰需要看清每一条线落在哪。
        //
        // 实现上是关掉容器自己的 inner（它就是物品层，SetRenderingParent 把物品挂在这）。
        // 数据一点没动：items 还在、槽位判定照常，只是不画。

        /// <summary>隐藏本容器的所有物品渲染。数据不受影响。</summary>
        public bool hideItems { get { return hideItemsValue; } protected set { hideItemsValue = value; } }
        private bool hideItemsValue;

        /// <summary>设置骨架模式。子类负责把它落到自己的 inner 节点上。</summary>
        public void SetHideItems(bool value)
        {
            if (hideItemsValue == value) return;
            hideItemsValue = value;
            ApplyItemVisibility();
        }

        /// <summary>把 hideItems 落到渲染节点上。子类实现。</summary>
        protected abstract void ApplyItemVisibility();

        public GraphNodeStorage parent { get; protected set; }

        public abstract List<GameItem> childItems { get; }
        public abstract List<GraphNodeStorage> children { get; }

        public List<GraphNodeStorage> parents
        {
            get
            {
                var list = new List<GraphNodeStorage>();
                if (parent != null) list.Add(parent);
                return list;
            }
        }

        /// <summary>最近的属于物品的祖先（装备栏、背包物品）。没有就 null。</summary>
        public GameItem GetParentItem()
        {
            var list = GraphUtils.FindParentsType<GameItem>(this);
            return list.Count > 0 ? list[0] : null;
        }

        // ─────────── 父级容量修正 ───────────
        // 原版把「形状修正」「精灵修正」「状态修正」打成一个四元组来回传，
        // 这里做了简化：形状修正走钩子，状态修正合并进 same 判定。
        // 机制（父容器装不下就否决）保持不变。

        public bool CheckAcceptParentShapeStateModifier(GameItem newItem, SlotMarker newSlot, GridShape newShape, TagSystem newState)
        {
            GameItem parentItem = GetParentItem();
            if (parentItem == null || parentItem.parentInventory == null) return true;

            GridShape modified = parentItem.GetParentShapeModifier(newItem, newSlot, newShape, newState);
            if (modified == null) return true;

            SlotMarker slot = parentItem.parentInventory.TryInventorySlot(
                parentItem, parentItem.unitCount, Vector2.negativeInfinity, modified, parentItem.modifiedState);
            return slot != null && slot.numTransfer > 0;
        }

        public bool CheckChangeParentShapeStateModifier(GameItem newItem, SlotMarker newSlot, GridShape newShape, TagSystem newState)
        {
            GameItem parentItem = GetParentItem();
            if (parentItem == null || parentItem.parentInventory == null) return true;

            GridShape modified = parentItem.GetParentShapeModifier(newItem, newSlot, newShape, newState);
            if (modified == null) return true;

            return parentItem.parentInventory.CheckInventorySlotStillValid(parentItem, modified, parentItem.modifiedState);
        }

        public bool CheckRemoveParentShapeModifier(GameItem item)
        {
            if (item == null || item.parentInventory != this) return true;

            GameItem parentItem = GetParentItem();
            if (parentItem == null || parentItem.parentInventory == null) return true;

            GridShape modified = parentItem.GetParentShapeModifier(null, null, null, null);
            if (modified == null) return true;

            SlotMarker slot = parentItem.parentInventory.TryInventorySlot(
                parentItem, parentItem.unitCount, Vector2.negativeInfinity, modified, parentItem.modifiedState);
            return slot != null && slot.numTransfer > 0;
        }

        // ─────────── 判定：出票，不改数据 ───────────

        public abstract bool CheckInventorySlotStillValid(GameItem item, GridShape tempShape, TagSystem tempState);

        public SlotMarker TryInventorySlot(GameItem item, GridShape tempShape, TagSystem itemState = null)
        {
            if (item == null) return new SlotMarker { inventory = this, itemGridShape = tempShape };
            if (itemState == null) itemState = item.modifiedState;
            return TryInventorySlot(item, item.unitCount, Vector2.negativeInfinity, tempShape, itemState);
        }

        public SlotMarker TryInventorySlot(GameItem item, int requestedNum, GridShape tempShape, TagSystem itemState = null)
        {
            if (item == null) return new SlotMarker { inventory = this, itemGridShape = tempShape };
            if (itemState == null) itemState = item.modifiedState;
            return TryInventorySlot(item, requestedNum, Vector2.negativeInfinity, tempShape, itemState);
        }

        public abstract SlotMarker TryInventorySlot(GameItem item, int requestedNum, Vector2 itemGraphicsCenterPosition,
                                                    GridShape tempShape, TagSystem itemState);

        public abstract SlotMarker TryFindOneValidSlot(GameItem item);
        public abstract SlotMarker GetItemInventorySlot(GameItem item);
        public abstract SlotMarker GetIncompleteItemInventorySlot(GameItem item);
        public abstract bool MayHaveValidInventorySlot(GameItem item);

        // ─────────── 提交 ───────────

        public abstract bool UncheckedAccept(GameItem item);
        public abstract bool Expel(GameItem item);

        public GameInventory UncheckedAcceptAll(List<GameItem> items)
        {
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++) UncheckedAccept(items[i]);
            }
            return this;
        }

        public GameInventory TryAcceptAll(GameItem item)
        {
            if (item == null) return this;
            for (int guard = 0; guard < 40; guard++)
            {
                if (item.unitCount <= 0) break;
                SlotMarker slot = TryFindOneValidSlot(item);
                if (slot == null) break;
                if (slot.TryAcceptOnce() < 1) break;
                // 整件已经进到本容器，就没必要再给它找下一个位置了
                // （原版这里靠 unitCount 归零退出，但 GameItem 落位后数量不变）
                if (item.parentInventory == this) break;
            }
            return this;
        }

        public GameInventory ExpelAll()
        {
            var snapshot = new List<GameItem>(childItems);
            for (int i = 0; i < snapshot.Count; i++) Expel(snapshot[i]);
            return this;
        }

        // ─────────── 高亮（渲染层）───────────

        public abstract List<TreeNodeRender> HighlightSlot(SlotMarker slot, RenderHandler.BackgroundColor color, bool doReplace);
        public abstract void ClearHighlight();

        public virtual List<TreeNodeRender> HighlightWholeInventory(RenderHandler.BackgroundColor color)
        {
            return new List<TreeNodeRender>();
        }

        // ─────────── 杂项 ───────────

        public virtual bool CheckShapePlacement(GameItem item, GridShape shape, List<GameItem> ignoredItems)
        {
            return false;
        }

        public abstract bool IsAdjacent(SlotMarker slot, SlotMarker other);
        public abstract void Validate();

        public abstract bool AddParent(GraphNodeStorage node);
        public abstract bool RemoveParent(GraphNodeStorage node);

        public long GetTotalValue()
        {
            var all = GraphUtils.FindAllChildrenType<GameItem>(this);
            long sum = 0;
            for (int i = 0; i < all.Count; i++) sum += all[i].GetValue();
            return sum;
        }

        public bool IsInsertLocked()
        {
            return overrideLockInsert;
        }

        public bool IsRemoveLocked()
        {
            return overrideLockRemove;
        }

        public void LockInv()
        {
            overrideLockInsert = true;
            overrideLockRemove = true;
        }

        public void UnlockInv()
        {
            overrideLockInsert = false;
            overrideLockRemove = false;
        }

        public virtual string ToShortString()
        {
            return (string.IsNullOrEmpty(identifier) ? GetType().Name : identifier)
                   + "[" + childItems.Count + "]";
        }
    }
}
