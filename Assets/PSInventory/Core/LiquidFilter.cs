using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 过滤：把液体里的大颗粒拦下来。
    ///
    /// 逐字对应原版 <c>WaterHelper.HandleFilter</c>（ps_decomp/WaterHelper.cs:333-400）。
    /// 那个函数的签名是 <c>(string identifier, int amount, GameItem sourceContainer, GameItem filter)</c>
    /// 返回"过滤后还能过去多少 µl"—— 拦下来的部分<b>凭空消失</b>，不落在任何地方
    /// （原版也是：源瓶按原量扣，目标瓶只收到过滤后的量，中间的差额就是滤材上留下的渣）。
    ///
    /// ── 三条判据，缺一不可 ──
    /// 1. <b>有没有滤材</b>：没有就原样放行（<c>filter == null</c>）。
    /// 2. <b>滤材还有没有耐久</b>：用光了也原样放行。这条容易漏 ——
    ///    一块报废的滤布不是"什么都滤不掉"，它等于不存在。（原版 realDurability == 0 直接 return amount）
    /// 3. <b>孔比颗粒细不细</b>：<c>filterSize &gt; particleSize</c> 就拦不住，原样放行。
    ///    这条是反直觉的：数值越大孔越粗。所以 150 的棉布拦不住 100 的物理杂质，
    ///    但拦得住 200 的菇肉纤维 —— 正好是手册说的「去除<b>大颗粒</b>污染物」。
    ///
    /// ── 拦下来之后怎么算 ──
    /// 原版是一个 while 循环，每轮扣一份 <c>filterVolumeRemoved</c>（这味液体"一次能处理多少"）
    /// 和一份 <c>filterDurabilityUsage</c>（滤材掉多少耐久），直到：
    ///   · 剩量降到地板 <c>amount × filterMinimumPurity</c>（这味液体"至少要留多少"），或
    ///   · 滤材耐久见底，或
    ///   · 跑满 10000 轮（防数据写错导致死循环）。
    ///
    /// 地板的实际效果分两种，两种都对得上原版手感：
    ///   · 地板 = 0（debris / dream_cap_mush / plant_matter 这类大块悬浮物）→ <b>滤光</b>。
    ///     拿棉布滤一瓶菇糊，糊会整份消失 —— 玩家不该这么干，这也是手册让他在
    ///     "上一步所得溶液"上过滤、而不是在糊上过滤的原因。
    ///   · 地板 &gt; 0（physical_contaminant 1.6‰ / microplastic 2‰）→ 削到只剩一丝。
    ///     这类地板是给滤芯（孔 22）用的，棉布的孔太粗，压根到不了这一步。
    /// </summary>
    public static class LiquidFilter
    {
        /// <summary>原版那个 10000 轮上限。放这里是因为它属于"算法的一部分"，不是魔法数字。</summary>
        private const int MaxRoundsPerLiquid = 10000;

        /// <summary>
        /// 过滤一份液体，返回能通过的量（µl）。
        /// 返回值 ≤ <paramref name="amountUl"/>，永远不为负。
        /// </summary>
        public static int Handle(string liquidId, int amountUl, GameItem filter)
        {
            if (amountUl <= 0) return 0;
            if (filter == null || string.IsNullOrEmpty(liquidId)) return amountUl;

            FilterTrait trait = FilterTrait.Of(filter);
            if (trait == null) return amountUl;          // 不是滤材（一张纸、一块石头）
            if (!Durability.IsAlive(filter)) return amountUl;  // 用光了，等于没装

            // 微生物不归滤材管 —— 原版这里直接放行，只有 uv_filter 能拦（那件东西我们没做）。
            // 别为了"看起来更合理"把它改成能滤：微生物会往水里繁殖，
            // 一旦滤材能拦住，整条水质玩法就废了。
            if (liquidId == LiquidDirectory.MicrobeId) return amountUl;

            LiquidDefinition liquid = LiquidDirectory.Get(liquidId);
            if (liquid == null) return amountUl;

            // 孔比颗粒粗 → 拦不住。注意方向：filterSize 越大孔越粗。
            if (trait.filterSize > liquid.particleSize) return amountUl;

            // 一次能处理多少 / 至少留多少。数据写错（≤0）就别进循环：
            // filterVolumeRemoved 为 0 会让 left 永远不动，白转 10000 轮。
            if (liquid.filterVolumeRemoved <= 0) return amountUl;

            int floor = (int)(amountUl * liquid.filterMinimumPurity);
            int left = amountUl;
            int rounds = 0;

            // 每轮都重读耐久：原版就是这么写的，所以一块只剩 1 点耐久的布
            // 只能挤掉最后一份，然后 next 轮因为耐久 0 停下。
            while (Durability.IsAlive(filter) && left > floor && rounds < MaxRoundsPerLiquid)
            {
                int used = Durability.Change(filter, -liquid.filterDurabilityUsage);
                if (used == 0) break;      // 耐久没动（已见底），别空转
                left -= liquid.filterVolumeRemoved;
                rounds++;
            }

            // 原版：amount = Mathf.Clamp(amount, num2, num)。上界是原量 ——
            // 循环里扣多了（filterVolumeRemoved 比剩量还大）要拉回来，
            // 不然会返回一个负数或一个"比进去的还多"的数。
            left = Mathf.Clamp(left, floor, amountUl);
            return Mathf.Max(0, left);
        }

        /// <summary>这只瓶子的滤口槽，没有就 null（= 还不是带滤口的容器）。</summary>
        public static GameSlotInventory SlotOf(GameItem container)
        {
            if (container == null) return null;
            LiquidContainerState s = LiquidSystem.State(container);
            return s != null ? s.filterSlot : null;
        }

        /// <summary>
        /// 拿到滤口槽，没有就建一个。
        ///
        /// 为什么空瓶子也要建液体状态：槽挂在 <see cref="LiquidContainerState"/> 上（那是最自然的
        /// 归属 —— 它是容器身上的东西），而空瓶本来没有这个状态。所以"打开滤口面板"这一步
        /// 会顺手把状态建出来。代价只是一个空 List + 一个默认温度，可以接受。
        ///
        /// 槽的接收判据就一条：**带 FilterTrait 的才收**。对应原版那个只收 <c>WATER_FILTER</c>
        /// 的 <c>mayInventoryAddItemFunc</c>。拖别的东西过来会直接不亮，而不是"塞进去了但没用"。
        /// </summary>
        public static GameSlotInventory EnsureSlot(GameItem container)
        {
            if (!IsFilterContainer(container)) return null;

            LiquidContainerState s = LiquidSystem.EnsureState(container);
            if (s == null) return null;

            if (s.filterSlot == null)
            {
                var slot = new GameSlotInventory(1, 1);
                slot.identifier = "滤口";
                slot.mayInventoryAddItemFunc = AcceptsFilterMaterial;
                s.filterSlot = slot;
            }
            return s.filterSlot;
        }

        private static bool AcceptsFilterMaterial(GameItem item, GameInventory _)
        {
            return FilterTrait.Of(item) != null;
        }

        /// <summary>
        /// 卡在瓶口的那块滤材，没有就 null。
        /// 对应原版 <c>WaterHelper.GetFilterItem</c> —— 那个也是"有滤容器就取第一个滤材"。
        /// 我们是单格槽，天然只有一块。
        /// </summary>
        public static GameItem FilterOf(GameItem container)
        {
            GameSlotInventory slot = SlotOf(container);
            return slot != null ? slot.childItem : null;
        }

        /// <summary>这块瓶子现在能不能过滤（有滤口、装了滤材、滤材还有耐久）。</summary>
        public static bool CanFilter(GameItem container)
        {
            GameItem filter = FilterOf(container);
            return filter != null && Durability.IsAlive(filter);
        }

        /// <summary>这个容器能不能装滤材（原版 FILTER_CONTAINER_TAG）。</summary>
        public static bool IsFilterContainer(GameItem container)
        {
            if (container == null) return false;
            LiquidContainerTrait c = container.def != null ? container.def.LiquidContainer : null;
            return c != null && c.filter;
        }

        /// <summary>
        /// 把一块滤材放进滤口槽。成功返回 true。
        ///
        /// 移交由槽自己完成（<c>TryAcceptAll</c> 里会 Expel 掉原来的背包），所以这里不再手写
        /// <c>parentInventory.Expel</c> —— 上一版存的是裸引用，才需要自己补那一步。
        /// </summary>
        public static bool Insert(GameItem container, GameItem filter)
        {
            if (FilterTrait.Of(filter) == null) return false;

            GameSlotInventory slot = EnsureSlot(container);
            if (slot == null) return false;
            if (slot.childItem != null) return false;   // 已经有一块，先拔出来

            Durability.EnsureState(filter);             // 老布也要有耐久才谈得上耗损
            slot.TryAcceptAll(filter);
            return ReferenceEquals(slot.childItem, filter);
        }

        /// <summary>把滤材从槽里拔出来，交给调用方放回背包。没有就返回 null。</summary>
        public static GameItem Remove(GameItem container)
        {
            GameSlotInventory slot = SlotOf(container);
            if (slot == null || slot.childItem == null) return null;

            GameItem taken = slot.childItem;
            return slot.Expel(taken) ? taken : null;
        }

        /// <summary>
        /// 把滤材拔出来、放回这只瓶子所在的背包。拔成了返回那块布，否则 null。
        ///
        /// ← 说明：面板做出来之后，玩家在面板里把布拖回背包就行，这个方法退成"无 UI 场合的便捷入口"
        /// （测试、脚本、以后的快捷操作）。顺序照旧是"先放进背包再拔"——
        /// 反过来的话背包一满，布就成了一个谁也不拥有的裸对象。
        /// </summary>
        public static GameItem EjectToInventory(GameItem container)
        {
            GameItem cloth = FilterOf(container);
            if (cloth == null || container == null) return null;

            GameInventory bag = container.parentInventory;
            if (bag == null) return null;

            // TryAcceptAll 永远返回 this，成功与否要看落位结果
            bag.TryAcceptAll(cloth);
            if (!ReferenceEquals(cloth.parentInventory, bag)) return null;

            Remove(container);
            return cloth;
        }
    }
}
