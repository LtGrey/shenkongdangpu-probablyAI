using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 落点票。对应原游戏 SlotMarker（124 行）。
    ///
    /// 这是整套代码里最重要的一条契约：判定（TryInventorySlot）只出票、不改数据，
    /// 提交（TryAcceptOnce）才真正写。拖拽时每帧都在出票，绝不能顺手改。
    /// </summary>
    public sealed class SlotMarker
    {
        public GameItem item;
        public GameInventory inventory;
        /// <summary>放进去之后的形状（含平移/旋转/翻转）。</summary>
        public GridShape itemGridShape;
        /// <summary>槽位容器里的下标；网格容器不用。</summary>
        public int index = -1;
        /// <summary>
        /// 非空表示「这一票针对这件物品」，而不是占一块新地方。
        /// 只配 <see cref="interaction"/> 用：倒液体、探针读数这类动作票的目标。
        /// </summary>
        public GameItem targetItem;
        /// <summary>
        /// 非空表示这一票是「对 targetItem 做一件事」，不是搬运物品。
        /// 现在有两种：倒液体（<see cref="PourLiquidInteraction"/>）、
        /// 用探针读数（<see cref="ProbeAnalyzeInteraction"/>）。
        ///
        /// 有了它，<see cref="numTransfer"/> 就没有意义了 —— 动作票不搬数量，
        /// 改成两件物品内部的数据。所以 <see cref="IsValid"/> 要单独认这种情况。
        /// </summary>
        public IItemInteraction interaction;
        /// <summary>能转移几个。0 = 不可行。</summary>
        public int numTransfer;
        public int priority;

        public bool IsValid()
        {
            // 动作票没有数量概念，能不能做在出票时已经由 CanApply 确认过
            if (interaction != null) return true;
            return numTransfer > 0;
        }

        public bool IsEquipmentSlot()
        {
            if (inventory == null) return false;
            var owner = GraphUtils.FindParentType<GameItem>(inventory);
            return owner != null && owner.isEquipment;
        }

        /// <summary>
        /// 提交一次。没有堆叠，所以「一部分」这个概念也不存在 —— 一张票搬一整件。
        /// 返回实际转移的数量，0 表示没成功。
        /// </summary>
        public int TryAcceptOnce(int amount = -1)
        {
            if (item == null) return 0;

            // 动作票（倒液体）：不搬物品，只改两件东西内部的数据，所以不走下面的数量判定。
            // 返回实际发生的量；0 表示没做成（比如目标在拖拽过程中被塞满了）。
            if (interaction != null) return interaction.Apply(item, targetItem);

            if (amount < 0) amount = numTransfer;
            if (amount > numTransfer) amount = numTransfer;
            int removable = item.MaxNumRemove();
            if (amount > removable) amount = removable;
            if (amount <= 0) return 0;

            if (inventory != null && itemGridShape != null)
            {
                GameItem moving = item;
                if (moving.parentInventory != null)
                {
                    moving.parentInventory.Expel(moving);
                }

                if (moving == null) return 0;

                moving.modifiedShape = new GridShapeBuilder(moving.modifiedShape)
                    .SetTransform(itemGridShape)
                    .Build();

                if (!inventory.UncheckedAccept(moving)) return 0;
                return amount;
            }
            return 0;
        }

        /// <summary>整体提交，不拆分、不再校验（调用方已确认过合法）。</summary>
        public int AcceptUnchecked()
        {
            if (item == null) return 0;
            if (inventory == null || itemGridShape == null) return 0;

            item.modifiedShape = new GridShapeBuilder(item.modifiedShape)
                .SetTransform(itemGridShape)
                .Build();
            if (!inventory.UncheckedAccept(item)) return 0;
            return 1;
        }

        public override string ToString()
        {
            return string.Format("SlotMarker({0} -> {1}{2})",
                item != null ? item.displayName : "null",
                inventory != null ? inventory.ToShortString() : "null",
                targetItem != null ? " on@" + targetItem.displayName : "");
        }
    }
}
