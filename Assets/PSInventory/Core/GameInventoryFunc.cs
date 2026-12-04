using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 容器的规则钩子。对应原游戏 GameInventoryFunc（73 行，33 个委托，实测计数）。
    ///
    /// 这是原版最「反直觉」的一层：容器自己不知道能不能放、能放几个、放完干什么，
    /// 全部由外部装配时注入。好处是货架/任务容器/只收液体的箱子都不用写子类。
    /// 代价是「规则在哪」变成考古题，所以这里每个钩子都写了用途。
    /// </summary>
    public abstract class GameInventoryFunc : TagSystem
    {
        // ── 整个容器能不能收 / 能不能给 ──
        public Func<GameItem, GameInventory, bool> mayInventoryAddItemFunc { get; set; }
        public Func<GameItem, GameInventory, bool> mayInventoryRemoveItemFunc { get; set; }

        // ── 单个落点最多 / 最少能给几个 ──
        public Func<GameItem, GameInventory, SlotMarker, int> maxSlotAddItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, int> maxSlotRemoveItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, int> maxSlotAmountItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, int> minSlotAmountItemFunc { get; set; }

        // ── 放入的三阶段回调：开始 / 结束 / 收尾 ──
        public Action<GameItem, GameInventory, SlotMarker> onSlotAddItemFunc { get; set; }
        public Action<GameItem, GameInventory, SlotMarker> onSlotAddItemEndFunc { get; set; }
        public Action<GameItem, GameInventory, SlotMarker> onSlotAddItemLateFunc { get; set; }

        // ── 取出的三阶段回调 ──
        public Action<GameItem, GameInventory, SlotMarker> onSlotRemoveItemFunc { get; set; }
        public Action<GameItem, GameInventory, SlotMarker> onSlotRemoveItemEndFunc { get; set; }
        public Action<GameItem, GameInventory, SlotMarker> onSlotRemoveItemLateFunc { get; set; }

        // ── 内容变化（液体、耐久这类逐件状态）──
        public Action<GameItem, GameInventory, SlotMarker> onSlotChangeAmountItemFunc { get; set; }

        // ── 多个候选落点时的排序 / 穿透规则 ──
        public Func<GameItem, GameInventory, SlotMarker, int> slotPriorityFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, GameItem, bool> slotSearchPassthroughForItemFunc { get; set; }

        // ── 父级（嵌套背包 / 装备栏）修正 ──
        public Func<GameItem, GameInventory, SlotMarker, GridShape, TagSystem, GameItem, GridShape> parentItemShapeModifierForItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, GridShape, TagSystem, GameItem, string> parentItemSpriteModifierForItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, GridShape, TagSystem, GameItem, int> parentItemStateModifierForItemFunc { get; set; }

        // ── 物品状态是否允许放在这里（温度、液体兼容、锁定…）──
        public Func<GameItem, GameInventory, SlotMarker, GridShape, TagSystem, bool> isItemStateValidFunc { get; set; }

        // ── 选中 / 使用 / 开关 ──
        public Func<GameItem, GameInventory, SlotMarker, bool> maySelectSlotItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, bool> canSelectSlotItemFunc { get; set; }

        // ── 物品 → 物品（把 A 拖到 B 上）──
        public Func<GameItem, GameInventory, SlotMarker, GameItem, bool> maySlotItemTargetItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, GameItem, bool> canSlotItemTargetItemFunc { get; set; }
        public Action<GameItem, GameInventory, SlotMarker, GameItem> onSlotItemTargetItemFunc { get; set; }

        // ── 物品 → 槽位（把 A 塞进 B 的某个格）──
        public Func<GameItem, GameItem, GameInventory, SlotMarker, bool> mayItemTargetSlotItemFunc { get; set; }
        public Func<GameItem, GameItem, GameInventory, SlotMarker, bool> canItemTargetSlotItemFunc { get; set; }
        public Action<GameItem, GameItem, GameInventory, SlotMarker> onItemTargetSlotItemFunc { get; set; }

        // ── 激活 ──
        public Func<GameItem, GameInventory, SlotMarker, bool> mayActivateSlotItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, bool> canActivateSlotItemFunc { get; set; }
        public Action<GameItem, GameInventory, SlotMarker> onActivateSlotItemFunc { get; set; }

        // ── 开关（手电、机器）──
        public Func<GameItem, GameInventory, SlotMarker, bool> mayToggleSlotItemFunc { get; set; }
        public Func<GameItem, GameInventory, SlotMarker, bool> canToggleSlotItemFunc { get; set; }
        public Action<GameItem, GameInventory, SlotMarker> onToggleSlotItemFunc { get; set; }

        /// <summary>把另一套钩子整体接上（做容器预设时用）。</summary>
        public void CopyFuncsFrom(GameInventoryFunc other)
        {
            if (other == null) return;
            mayInventoryAddItemFunc = other.mayInventoryAddItemFunc;
            mayInventoryRemoveItemFunc = other.mayInventoryRemoveItemFunc;
            maxSlotAddItemFunc = other.maxSlotAddItemFunc;
            maxSlotRemoveItemFunc = other.maxSlotRemoveItemFunc;
            maxSlotAmountItemFunc = other.maxSlotAmountItemFunc;
            minSlotAmountItemFunc = other.minSlotAmountItemFunc;
            onSlotAddItemFunc = other.onSlotAddItemFunc;
            onSlotAddItemEndFunc = other.onSlotAddItemEndFunc;
            onSlotAddItemLateFunc = other.onSlotAddItemLateFunc;
            onSlotRemoveItemFunc = other.onSlotRemoveItemFunc;
            onSlotRemoveItemEndFunc = other.onSlotRemoveItemEndFunc;
            onSlotRemoveItemLateFunc = other.onSlotRemoveItemLateFunc;
            onSlotChangeAmountItemFunc = other.onSlotChangeAmountItemFunc;
            slotPriorityFunc = other.slotPriorityFunc;
            slotSearchPassthroughForItemFunc = other.slotSearchPassthroughForItemFunc;
            parentItemShapeModifierForItemFunc = other.parentItemShapeModifierForItemFunc;
            parentItemSpriteModifierForItemFunc = other.parentItemSpriteModifierForItemFunc;
            parentItemStateModifierForItemFunc = other.parentItemStateModifierForItemFunc;
            isItemStateValidFunc = other.isItemStateValidFunc;
            maySelectSlotItemFunc = other.maySelectSlotItemFunc;
            canSelectSlotItemFunc = other.canSelectSlotItemFunc;
            maySlotItemTargetItemFunc = other.maySlotItemTargetItemFunc;
            canSlotItemTargetItemFunc = other.canSlotItemTargetItemFunc;
            onSlotItemTargetItemFunc = other.onSlotItemTargetItemFunc;
            mayItemTargetSlotItemFunc = other.mayItemTargetSlotItemFunc;
            canItemTargetSlotItemFunc = other.canItemTargetSlotItemFunc;
            onItemTargetSlotItemFunc = other.onItemTargetSlotItemFunc;
            mayActivateSlotItemFunc = other.mayActivateSlotItemFunc;
            canActivateSlotItemFunc = other.canActivateSlotItemFunc;
            onActivateSlotItemFunc = other.onActivateSlotItemFunc;
            mayToggleSlotItemFunc = other.mayToggleSlotItemFunc;
            canToggleSlotItemFunc = other.canToggleSlotItemFunc;
            onToggleSlotItemFunc = other.onToggleSlotItemFunc;
        }
    }
}
