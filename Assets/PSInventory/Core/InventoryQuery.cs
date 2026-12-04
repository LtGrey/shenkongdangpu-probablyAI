using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 顺着渲染树 / 数据图找落点。对应原游戏 GraphNodeStorage 上那对
    /// MayHaveValidInventorySlot / TryFindOneValidInventorySlot（原版把它们写在接口上）。
    ///
    /// 我们的 GraphNodeStorage 只留 parents / children（纯图结构），
    /// 查找逻辑因此单独放这里，用扩展式的静态方法调，避免接口被渲染细节污染。
    /// </summary>
    public static class InventoryQuery
    {
        private const int MaxDepth = 8;

        /// <summary>这棵子树里有没有任何容器能装下 item（只回答能不能，不做装箱）。</summary>
        public static bool AnySlot(GraphNodeStorage node, GameItem item, int depth = 0)
        {
            if (node == null || depth > MaxDepth) return false;

            var inventory = node as GameInventory;
            if (inventory != null) return inventory.MayHaveValidInventorySlot(item);

            List<GraphNodeStorage> children = node.children;
            if (children == null) return false;

            for (int i = 0; i < children.Count; i++)
            {
                if (AnySlot(children[i], item, depth + 1)) return true;
            }
            return false;
        }

        /// <summary>
        /// 在子树里找优先级最高的落点。原版 GridPixelElement 就是这个策略：
        /// 不是「第一个能装的」，而是「priority 最大的」——所以快捷栏能赢过背包。
        /// </summary>
        public static SlotMarker FindSlot(GraphNodeStorage node, GameItem item, int depth = 0)
        {
            if (node == null || depth > MaxDepth) return null;

            var inventory = node as GameInventory;
            if (inventory != null) return inventory.TryFindOneValidSlot(item);

            List<GraphNodeStorage> children = node.children;
            if (children == null) return null;

            SlotMarker best = null;
            for (int i = 0; i < children.Count; i++)
            {
                SlotMarker slot = FindSlot(children[i], item, depth + 1);
                if (slot != null && slot.numTransfer > 0 &&
                    slot.priority >= (best != null ? best.priority : int.MinValue))
                {
                    best = slot;
                }
            }
            return best;
        }
    }
}
