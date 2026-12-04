using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 化学链里的角色。回答一个问题：<b>"这件东西在化学这条线上是什么"</b>。
    ///
    /// ── 为什么它不能由已有的能力块推出来 ──
    /// 现在表里有两套化学能力块：
    ///   <see cref="LiquidContainerTrait"/> = 能装液体（滴管、量筒、酸剂瓶…）
    ///   <see cref="ChemicalTrait"/>        = 含哪些成分、能不能研磨（梦帽蘑菇）
    /// 但「它是什么」不等于「它能做什么」：
    ///   · 脂结剂瓶是容器，但它在反应里当的是「料」（溶剂），不是装东西的器具；
    ///   · 梦帽蘑菇标着原料，能不能被研磨却是另一个开关（blendable）——
    ///     「是原料但只能加热不能磨」这种东西随时可能出现；
    ///   · 将来的药片是产物，它既不是容器也不含成分表，两套能力块都套不上。
    /// 所以分类得单独记一笔，而不是从能力块反推。
    ///
    /// ── 为什么是 ItemDefinition 上的一个字段，而不是又一个 ItemTrait ──
    /// trait 是给"能做什么"用的：一个能力 = 一个类，可以叠加、可以带自己的字段。
    /// 分类只有一个值，没有字段、没有行为，做成 trait 就是往每件物品的 traits 列表里
    /// 塞一个只有枚举的壳子，然后在几十处调用点写 GetTrait&lt;ChemicalRoleTrait&gt;()。
    /// 直接放字段，查询走 <see cref="ChemicalRoles.Of(ItemDefinition)"/> —— 只有一处取值，
    /// 将来真要挪进 trait，改那一个方法就够了。
    ///
    /// ── 它现在被谁消费 ──
    ///   ① CatalogValidator：把"标了容器却没容量"、"标了原料却没成分"这类错在加载时报出来
    ///   ② 查询入口：按角色筛出全表的原料 / 容器（配方表、商店、提取机取料都要用）
    /// 注意<b>它不是行为门</b>：研磨机收不收一件东西由
    /// <see cref="ChemicalTrait.blendable"/> 决定，不是 role。role 描述身份，
    /// blendable 描述能力 —— "可研磨的药片"这种以后可能出现，那时两者就会分叉。
    /// </summary>
    public enum ChemicalRole
    {
        /// <summary>没登记。化学无关的物品（枪、衣服、家具）都是这个。</summary>
        None = 0,

        /// <summary>
        /// 原料：固体，含成分，要靠机器加工才能用。梦帽蘑菇、矿料。
        /// 判据是"它自己不动，得别人来处理"。
        /// </summary>
        Raw = 1,

        /// <summary>
        /// 容器：能装液体。滴管、量筒、酸剂瓶、碱剂瓶、酒精溶液瓶、脂结剂瓶。
        /// 出厂装没装液体不影响它的角色 —— 装着的酸属于数据（initialContents），
        /// 不属于分类。所以这里<b>没有</b>单独的"试剂"角色。
        /// </summary>
        Container = 2,

        /// <summary>
        /// 产物：化学加工出来、直接能用的东西。药片、灌装好的药剂瓶。
        /// 现在表里还没有这种物品（提取机的配方没接），先把位置占住 ——
        /// 否则第一批药片做出来时又要改一次枚举。
        /// </summary>
        Product = 3,

        /// <summary>机器：干活的设备。判据必须同时挂着机器能力块，见校验器。</summary>
        Machine = 4,

        /// <summary>
        /// 工具：不装液体、不是原料、不加工，但能对别的物品施加一次操作。水分检测器。
        ///
        /// 和机器的分界是**有没有状态**：机器有槽、有进度、要存盘；工具什么也不留，
        /// 用完还是那一件。也不该塞进 None —— None 的意思是"跟化学无关"（枪、衣服），
        /// 而探针恰恰是化学链上的一环，混进 None 就再也筛不出来了。
        /// </summary>
        Tool = 5,
    }

    /// <summary>
    /// 角色查询。<b>唯一</b>的取值入口 —— 不要在别处直接读 <c>def.chemicalRole</c> 做判断，
    /// 否则将来分类改成 trait 就得满项目找。
    /// </summary>
    public static class ChemicalRoles
    {
        public static ChemicalRole Of(ItemDefinition def)
        {
            return def != null ? def.chemicalRole : ChemicalRole.None;
        }

        public static ChemicalRole Of(GameItem item)
        {
            return item != null ? Of(item.def) : ChemicalRole.None;
        }

        /// <summary>是不是化学链上的东西。None 表示"跟化学无关"。</summary>
        public static bool IsChemistry(ItemDefinition def)
        {
            return Of(def) != ChemicalRole.None;
        }

        public static bool IsChemistry(GameItem item)
        {
            return Of(item) != ChemicalRole.None;
        }

        /// <summary>这台机器能不能进化学链的料。机器拿错物品时用它出提示。</summary>
        public static bool IsFeedstock(ItemDefinition def)
        {
            return Of(def) == ChemicalRole.Raw;
        }

        /// <summary>能不能当容器用。判的是<b>分类</b>；真正的装液体能力要另外问 LiquidContainerTrait。</summary>
        public static bool IsContainer(ItemDefinition def)
        {
            return Of(def) == ChemicalRole.Container;
        }

        /// <summary>给人看的中文名。空角色返回空串，方便直接拼进 tooltip 而不用先判空。</summary>
        public static string Name(ChemicalRole role)
        {
            switch (role)
            {
                case ChemicalRole.Raw: return "原料";
                case ChemicalRole.Container: return "容器";
                case ChemicalRole.Product: return "产物";
                case ChemicalRole.Machine: return "机器";
                case ChemicalRole.Tool: return "工具";
                default: return "";
            }
        }

        public static string Name(ItemDefinition def)
        {
            return Name(Of(def));
        }

        /// <summary>全表里所有某个角色的物品。配方表、商店筛选走这个，别自己写 foreach。</summary>
        public static System.Collections.Generic.List<ItemDefinition> Filter(
            System.Collections.Generic.IEnumerable<ItemDefinition> items, ChemicalRole role)
        {
            var list = new System.Collections.Generic.List<ItemDefinition>();
            if (items == null) return list;

            foreach (ItemDefinition def in items)
            {
                if (def != null && def.chemicalRole == role) list.Add(def);
            }
            return list;
        }
    }
}
