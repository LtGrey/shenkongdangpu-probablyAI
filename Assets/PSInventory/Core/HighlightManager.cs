using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 临时高亮。对应原游戏 HighlightManager（31 行），逐条对齐。
    ///
    /// 为什么要有这个东西，而不是直接调 <c>inventory.ClearHighlight()</c>：
    ///   容器的 highlight 节点是**一块共享池**（GameGridInventory.highlightNodes），
    ///   拖拽落点、悬停、多选全往同一批节点上画。ClearHighlight() 会把整个池子清空 ——
    ///   那会把别人正亮着的落点一起抹掉。所以要记住"我点亮了哪几个"，只关自己那几个。
    ///
    /// 配套约定：调用方一律 <c>doReplace: false</c>（见 <see cref="Try"/>）。
    /// 池子里已经被别人占着的格子，Try 拿不到节点，也就不会在 Clear 时误伤。
    ///
    /// 谁用：<see cref="ItemTooltipHandler"/>（鼠标指着哪件物品就点亮它占的几格）。
    /// </summary>
    public sealed class HighlightManager
    {
        private readonly List<TreeNodeRender> highlighted = new List<TreeNodeRender>();

        /// <summary>点亮一票对应的格子。会先关掉上一次的，所以连续调是「换」不是「叠」。</summary>
        public void Try(SlotMarker slot, RenderHandler.BackgroundColor color)
        {
            Clear();
            if (slot == null || slot.inventory == null || slot.itemGridShape == null) return;

            List<TreeNodeRender> nodes = slot.inventory.HighlightSlot(slot, color, false);
            if (nodes != null) highlighted.AddRange(nodes);
        }

        public void Clear()
        {
            for (int i = 0; i < highlighted.Count; i++)
            {
                TreeNodeRender node = highlighted[i];
                if (node == null || node.image == null) continue;
                // 只关绘制，不销毁节点：它们属于容器的高亮池，下次还要复用。
                node.image.enabled = false;
            }
            highlighted.Clear();
        }
    }
}
