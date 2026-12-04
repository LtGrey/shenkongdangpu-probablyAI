using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 图遍历工具。对应原游戏 GraphUtils（651 行），只保留背包真正用到的六件事。
    /// 全部带环检测——嵌套容器很容易出现父子互相引用。
    /// </summary>
    public static class GraphUtils
    {
        /// <summary>沿 parents 向上，收集所有类型为 T 的祖先（含自身）。</summary>
        public static List<T> FindParentsType<T>(GraphNodeStorage node) where T : class
        {
            var result = new List<T>();
            if (node == null) return result;
            var visited = new HashSet<GraphNodeStorage>();
            WalkUp(node, visited, result);
            return result;
        }

        private static void WalkUp<T>(GraphNodeStorage node, HashSet<GraphNodeStorage> visited, List<T> result) where T : class
        {
            if (node == null || !visited.Add(node)) return;
            T self = node as T;
            if (self != null) result.Add(self);

            var parents = node.parents;
            if (parents == null) return;
            for (int i = 0; i < parents.Count; i++) WalkUp<T>(parents[i], visited, result);
        }

        /// <summary>最近的一个类型为 T 的祖先（含自身）。</summary>
        public static T FindParentType<T>(GraphNodeStorage node) where T : class
        {
            var list = FindParentsType<T>(node);
            return list.Count > 0 ? list[0] : null;
        }

        /// <summary>向下收集所有类型为 T 的后代（含自身），深度优先。</summary>
        public static List<T> FindAllChildrenType<T>(GraphNodeStorage node) where T : class
        {
            var result = new List<T>();
            if (node == null) return result;
            var visited = new HashSet<GraphNodeStorage>();
            WalkDown(node, visited, result, null);
            return result;
        }

        /// <summary>向下收集满足条件的 T 后代（含自身）。</summary>
        public static List<T> FindChildrenType<T>(GraphNodeStorage node, Func<T, bool> predicate) where T : class
        {
            var result = new List<T>();
            if (node == null) return result;
            var visited = new HashSet<GraphNodeStorage>();
            WalkDown(node, visited, result, predicate);
            return result;
        }

        private static void WalkDown<T>(GraphNodeStorage node, HashSet<GraphNodeStorage> visited,
                                        List<T> result, Func<T, bool> predicate) where T : class
        {
            if (node == null || !visited.Add(node)) return;

            T self = node as T;
            if (self != null && (predicate == null || predicate(self))) result.Add(self);

            var children = node.children;
            if (children == null) return;
            for (int i = 0; i < children.Count; i++) WalkDown<T>(children[i], visited, result, predicate);
        }

        /// <summary>某个方向上的后代里是否包含指定对象（不看类型）。</summary>
        public static bool FindChildEqualsIgnoreType<T>(GraphNodeStorage node, T target) where T : class
        {
            if (node == null || target == null) return false;
            var visited = new HashSet<GraphNodeStorage>();
            return ContainsDown(node, target as GraphNodeStorage, visited);
        }

        private static bool ContainsDown(GraphNodeStorage node, GraphNodeStorage target, HashSet<GraphNodeStorage> visited)
        {
            if (node == null || !visited.Add(node)) return false;
            if (ReferenceEquals(node, target)) return true;
            var children = node.children;
            if (children == null) return false;
            for (int i = 0; i < children.Count; i++)
            {
                if (ContainsDown(children[i], target, visited)) return true;
            }
            return false;
        }

        /// <summary>
        /// 尽量把物品整批塞进容器（原版同名方法）。
        /// 返回实际塞进去的数量；塞不进的留在原处。
        /// </summary>
        public static int TryAcceptAll(GameInventory inventory, GameItem item, int amount = -1)
        {
            if (inventory == null || item == null) return 0;
            if (amount < 0) amount = item.unitCount;

            int moved = 0;
            // 原版 EndDrag 里也是「反复找位、一个个塞」，上限 40 次防死循环。
            for (int guard = 0; guard < 40 && moved < amount; guard++)
            {
                SlotMarker slot = inventory.TryFindOneValidSlot(item);
                if (slot == null || slot.numTransfer < 1) break;
                int took = slot.TryAcceptOnce(amount - moved);
                if (took < 1) break;
                moved += took;
            }
            return moved;
        }
    }
}
