using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 物品。对应原游戏 GameItem（2599 行），这里只保留背包/拖放真正用到的部分。
    ///
    /// 原版 2599 行里混了战斗、估价、走私、器官、机器 DNA、特性词条……
    /// 这些跟《深空当铺》无关，全部裁掉；结构和契约一条没少：
    ///  · 形状是数据（shape 原型 + modifiedShape 当前）
    ///  · 位置在 modifiedShape.minX/minY，不是数组下标
    ///  · 状态走 TagSystem，可被父级修正
    ///  · parentInventory 单向，反向靠 GraphUtils 走图
    ///  · **不认识任何具体能力**：液体归 <see cref="LiquidSystem"/>，机器归 <see cref="MachineJobs"/>，
    ///    这里只留一个通用的 <see cref="ItemState"/> 槽位（GetState / GetOrCreateState）。
    ///    这条是刻意守的 —— 每往这里加一个"某某能干什么"，它就往原版那个 2599 行靠近一步。
    /// </summary>
    public class GameItem : TagSystem, GraphNodeStorage
    {
        // ── 定义（通常来自 ItemDirectory）──
        /// <summary>
        /// 权威定义。可能为 null（运行时手搓的物品、或目录里查不到）。
        /// 下面的字段是它的「缓存」：存档回填要用、没有 def 时靠它们兜底。
        /// 别把 def 里的东西当唯一真相往实例上抄 —— 抄了就会有两份不同步的值。
        /// </summary>
        /// <summary>
        /// "把一份数据包成能显示的东西"。null = 原样返回。
        ///
        /// 为什么需要这个钩子：<see cref="GameItem"/> 是纯数据，一行 UI 代码都没有，
        /// 真正能画出来的是子类 <see cref="GameItemElement"/>。关卡装填那条路
        /// （InventoryPanel.Place）显式包了一层，但**运行中造出来的东西** ——
        /// 成型机产出的药片、水培收获的作物 —— 走的是数据层，那里 new 出来的是裸
        /// GameItem：它进得了格子、数得到件数，就是画不出来。玩家看到的就是
        /// "产出 1 件、格子里空的"。
        ///
        /// 用注入口而不是在数据层直接 new GameItemElement：数据层不该认识渲染类；
        /// 而且 pstest 跑在没有 Unity 的环境里，工厂为 null 时行为必须和以前完全一致。
        /// </summary>
        public static Func<GameItem, GameItem> visualFactory;

        /// <summary>按需包一层渲染子类。没装工厂（测试 / 无 UI 环境）就原样返回。</summary>
        public static GameItem WithVisual(GameItem data)
        {
            if (data == null || visualFactory == null) return data;
            return visualFactory(data);
        }

        public ItemDefinition def;
        public string defId = "";        public string displayName = "";
        public string shortDescription = "";
        /// <summary>风味文本（氛围/背景故事）。灰色斜体，tooltip 最后一行。</summary>
        public string flavorText = "";
        public string spritePath = "";
        public int unitBaseValue = 1;
        /// <summary>渲染色。原版这里放的是图集里的切片；我们没有美术资源，用纯色块代替。</summary>
        public Color32 tint = new Color32(150, 200, 220, 255);
        /// <summary>是否装在装备栏里（SlotMarker.IsEquipmentSlot 用它）。</summary>
        public bool isEquipment;
        /// <summary>
        /// 玩家自己起的名字（原版 customText）。空表示没改过，显示 def 的 displayName。
        /// 单独一个字段而不是覆盖 displayName：存档要能还原"原名 + 改名"两层。
        /// </summary>
        public string customName = "";

        // ── 形状 ──
        /// <summary>原型形状，永远不动。</summary>
        public GridShape shape;
        /// <summary>当前形状：位置/旋转/翻转都在这里。</summary>
        public GridShape modifiedShape;
        /// <summary>拖拽中的飞行形状，松手才提交。</summary>
        public GridShape tempShape;

        // ── 状态 ──
        /// <summary>当前生效状态（基类 dict 是固有状态，这里是叠加后的）。</summary>
        public TagSystem modifiedState = new TagSystem();

        // ── 数量与归属 ──
        public int unitCount = 1;
        public GameInventory parentInventory { get; set; }
        public bool destroyed { get; private set; }

        // ── 钩子（原版 GameItemFunc 里的一部分，按需保留）──
        public Action<GameItem> onChangeAmountItemFunc { get; set; }
        public Func<GameItem, bool> mayRemoveItemFunc { get; set; }
        public Func<GameItem, GameInventory, bool> mayInsertIntoFunc { get; set; }

        /// <summary>嵌套在物品里的子物品（箱子里装东西）。</summary>
        public List<GameItem> containedItems = new List<GameItem>();
        /// <summary>如果这件物品本身是个容器（背包物品），指向内部容器。</summary>
        public GameInventory innerInventory;

        // ── 实例状态槽 ──
        /// <summary>
        /// 这一件自己的可变数据（液体、机器档位…）。懒创建：绝大多数物品没有状态，列表就是空的。
        /// 具体有哪些子类、各自归谁管，见 <see cref="ItemState"/>。
        /// </summary>
        private List<ItemState> states;

        /// <summary>取一个状态，没有就是 null。不要用它来"顺手创建"，那样满背包都是空槽。</summary>
        public T GetState<T>() where T : class
        {
            if (states == null) return null;

            for (int i = 0; i < states.Count; i++)
            {
                T hit = states[i] as T;
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>取一个状态，没有就建一个。第一次往瓶子里装东西时用。</summary>
        public T GetOrCreateState<T>() where T : ItemState, new()
        {
            T existing = GetState<T>();
            if (existing != null) return existing;

            if (states == null) states = new List<ItemState>();
            var created = new T();
            states.Add(created);
            return created;
        }

        /// <summary>移掉一个状态（比如把瓶子倒空并清掉容器身份）。</summary>
        public bool RemoveState<T>() where T : class
        {
            if (states == null) return false;

            for (int i = 0; i < states.Count; i++)
            {
                if (states[i] is T)
                {
                    states.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 把另一件的状态深拷贝过来。克隆、存档快照、渲染子类构造时都要调 ——
        /// 漏了这一步，复制出来的那一份会是一个空瓶子（或者更糟：和原件共用同一份状态）。
        /// </summary>
        public void CopyStatesFrom(GameItem source)
        {
            if (source == null || source.states == null || source.states.Count == 0) return;

            states = new List<ItemState>(source.states.Count);
            for (int i = 0; i < source.states.Count; i++)
            {
                if (source.states[i] != null) states.Add(source.states[i].Clone());
            }
        }

        public List<GraphNodeStorage> parents
        {
            get
            {
                var list = new List<GraphNodeStorage>();
                if (parentInventory != null) list.Add(parentInventory);
                return list;
            }
        }

        public List<GraphNodeStorage> children
        {
            get
            {
                var list = new List<GraphNodeStorage>();
                if (innerInventory != null) list.Add(innerInventory);
                for (int i = 0; i < containedItems.Count; i++) list.Add(containedItems[i]);
                return list;
            }
        }

        public GameItem() { }

        public GameItem(string defId, string displayName, GridShape shape, int unitCount = 1)
        {
            this.defId = defId;
            this.displayName = displayName;
            this.shape = shape;
            this.modifiedShape = shape.Clone();
            this.tempShape = shape.Clone();
            this.unitCount = unitCount;
        }

        /// <summary>深拷贝一件（分裂、存档快照用）。新物品不继承归属。</summary>
        public virtual GameItem CloneItem()
        {
            var copy = new GameItem
            {
                def = def,
                defId = defId,
                displayName = displayName,
                shortDescription = shortDescription,
                flavorText = flavorText,
                customName = customName,
                spritePath = spritePath,
                unitBaseValue = unitBaseValue,
                isEquipment = isEquipment,
                tint = tint,
                shape = shape,
                modifiedShape = modifiedShape.Clone(),
                tempShape = tempShape.Clone(),
                modifiedState = modifiedState.Clone(),
                unitCount = unitCount,
            };
            foreach (var kv in dict) copy.dict[kv.Key] = kv.Value.Clone();
            copy.CopyStatesFrom(this);
            return copy;
        }

        /// <summary>按容器修正后的形状（父级是装备栏/背包物品时会改）。</summary>
        public GridShape GetParentShapeModifier(GameItem newItem, SlotMarker slot, GridShape newShape, TagSystem newState)
        {
            if (parentInventory == null || parentInventory.parentItemShapeModifierForItemFunc == null) return null;
            return parentInventory.parentItemShapeModifierForItemFunc(newItem, parentInventory, slot, newShape, newState, this);
        }

        public bool CheckIsStateValid(GameInventory inventory, SlotMarker slot, GridShape shape, TagSystem state)
        {
            if (inventory == null) return true;
            if (inventory.isItemStateValidFunc == null) return true;
            return inventory.isItemStateValidFunc(this, inventory, slot, shape, state);
        }

        /// <summary>
        /// 这一件最多能搬几个。
        ///
        /// 没有堆叠：一次永远搬整件（1）。锁和 <c>mayRemoveItemFunc</c> 仍然拦得住。
        /// </summary>
        public int MaxNumRemove()
        {
            if (mayRemoveItemFunc != null && !mayRemoveItemFunc(this)) return 0;
            if (parentInventory != null && parentInventory.IsRemoveLocked()) return 0;
            return 1;
        }

        /// <summary>
        /// 这里最多能接下几个。
        ///
        /// 没有堆叠：一次只接一件。容器想拒绝，走 <c>mayInventoryAddItemFunc</c> 那道判定，
        /// 不靠数量协商 —— 数量恒 1，谈不出别的结果。
        /// </summary>
        public int MaxNumAdd(SlotMarker slot)
        {
            return 1;
        }

        public long GetValue()
        {
            return (long)unitBaseValue * unitCount;
        }

        /// <summary>
        /// 显示名。玩家改过名就用改过的（原版 preferCustomName 语义）。
        /// 三级兜底：customName → displayName → def.displayName → defId。
        /// </summary>
        public string GetDisplayName(bool preferCustomName = true)
        {
            if (preferCustomName && !string.IsNullOrEmpty(customName)) return customName;
            if (!string.IsNullOrEmpty(displayName)) return displayName;
            if (def != null && !string.IsNullOrEmpty(def.displayName)) return def.displayName;
            return defId;
        }

        public SlotMarker GetIncompleteSlotInInventory()
        {
            if (parentInventory == null)
            {
                return new SlotMarker { item = this, itemGridShape = modifiedShape };
            }
            return parentInventory.GetIncompleteItemInventorySlot(this);
        }

        /// <summary>位置/姿态变了之后调。渲染子类覆写它来刷新节点。</summary>
        public virtual void Validate()
        {
            if (modifiedShape == null) modifiedShape = shape != null ? shape.Clone() : null;
        }

        public virtual void Destroy()
        {
            if (destroyed) return;
            destroyed = true;
            if (parentInventory != null)
            {
                parentInventory.Expel(this);
                parentInventory = null;
            }
        }

        public override string ToString()
        {
            return string.Format("{0} x{1} {2}", displayName, unitCount, modifiedShape);
        }
    }
}
