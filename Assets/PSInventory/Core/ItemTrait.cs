using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 物品能力。定义里声明"它有哪些能力"，而不是在工厂函数里堆
    /// <c>AudioHelper.InitXxx()</c> / <c>WaterHelper.InitYyy()</c> 这类调用。
    ///
    /// 原版的写法（FoodItemDirectory.BeisIcecream）是：
    /// <code>
    /// gameItem.flavorText = Loc(...);
    /// gameItem.unitValue = 40L;
    /// gameItem.SetGameItemType("FOOD");
    /// AudioHelper.InitCartonBox(gameItem);
    /// FoodItemHelper.InitFoodItem(gameItem, 1500, isCanned: false);
    /// </code>
    /// 数据和行为的初始化混在一个函数里 —— 想给"另一件会腐烂的食品"复用这段，
    /// 只能复制粘贴。改成 Trait 之后，加一种新能力 = 加一个类，已有的物品一行都不用动。
    ///
    /// Unity 侧靠 [SerializeReference] 做多态序列化，所以子类可以是普通 C# 类，
    /// 不需要 ScriptableObject（那会让每个能力变成一个资产文件）。
    /// </summary>
    [Serializable]
    public abstract class ItemTrait
    {
        /// <summary>给人看的名字，编辑器里列 traits 时用。</summary>
        public virtual string DisplayName { get { return GetType().Name; } }
    }

    /// <summary>
    /// 液体容器。对应原版 WaterHelper.InitLiquidContainerItem 那一整段：
    /// <code>
    /// item.EnableTag("LIQUID_CONTAINER_TAG");
    /// item.ModifyTag("LIQUID_CONTAINER_BASE_PRICE_TAG", s => s.Enable().SetInt(basePrice));
    /// item.ModifyTag("LIQUID_CONTAINER_CAPACITY", s => s.Enable().SetInt(capacityInMl * 1000));
    /// if (isGraduated) item.EnableTag("GRADUATED_CONTAINER_TAG");
    /// if (isDropper)   item.EnableTag("LIQUID_CONTAINER_DROPPER_TAG");
    /// ChemicalFeedbackHelper.InitChemicalIntentItem(item, ChemicalIntent.HYDRATION);
    /// </code>
    ///
    /// 注意价格被拆成两个字段，这不是冗余，别合并：
    ///   ItemDefinition.unitBaseValue → 原版 unitValue，物品本身值多少
    ///   LiquidContainerTrait.containerPrice → 原版 basePrice，容器空壳值多少
    /// 两者在总价公式里是相加项，详见 containerPrice 的注释。
    /// </summary>
    [Serializable]
    public sealed class LiquidContainerTrait : ItemTrait
    {
        /// <summary>
        /// 容器裸价（原版 basePrice → TagSystem 的 LIQUID_CONTAINER_BASE_PRICE_TAG）。
        ///
        /// <b>它和 ItemDefinition.unitBaseValue 是相加关系，不是重复。</b>
        /// 原版算最终价（GameItem.GetNegociatedValue）：
        /// <code>
        /// totalBaseValue = unitValue + 液体价值;
        /// ComposeStagedValue(totalBaseValue, innate, market, finalFactor, misc, 容器裸价);
        /// // 内部 = ((totalBaseValue * (1+innate/100)) + 容器裸价) * (1+market/100) + misc) * finalFactor
        /// </code>
        /// 空容器时液体价值为 0，所以 1ml 滴管的裸成本就是 120(unitValue) + 120(容器裸价)。
        /// 装液体之后 unitValue 不动、容器裸价不动，涨的是中间那个"液体价值"项
        /// （原版 LiquidContainerHelper: LIQUID_CONTAINER_CURRENT / 100）。
        /// </summary>
        public long containerPrice = 120;

        /// <summary>容量（毫升）。这是**作者填的数**；内部一律用 µl，见 CapacityUl。</summary>
        public int capacityMl = 1;

        /// <summary>
        /// 有刻度。原版 GRADUATED_CONTAINER_TAG。
        ///
        /// **现在不影响 tooltip 怎么写** —— 容量读数对所有容器统一成 `25/750ml`
        /// （见 <see cref="LiquidSection"/>）。留着是因为原版拿它区分"能不能精确配比"，
        /// 将来接"机器按刻度取液"时要用；现在它只是定义上的一个事实。
        /// </summary>
        public bool graduated = true;

        /// <summary>滴管 —— 按滴投加，最小计量单位远小于 1ml。</summary>
        public bool dropper;

        /// <summary>
        /// 这件容器是不是<b>吸水型</b>的。滴管 = true，量筒和瓶子 = false。
        ///
        /// ── 它解决什么 ──
        /// 倒液体的方向本来由"拖谁"决定：拖 A 到 B 上，就是 A 的液体进 B。
        /// 但用滴管时的直觉是"拿滴管去瓶子那里吸"，不是"把瓶子拖到滴管上"。
        /// 这个字段让滴管拖到瓶子上的时候，方向反过来。
        ///
        /// ── 为什么不用上面那个 dropper ──
        /// dropper 描述的是<b>形态</b>（有没有滴管口，影响 tooltip 和液面图），
        /// draws 描述的是<b>行为</b>（拖上去是吸还是倒）。现在两者恰好重合，但这是两件事 ——
        /// 将来完全可能有一件"带滴管口、但主要用来往外倒"的东西。
        ///
        /// ── 方向规则（实现在 PourLiquidInteraction）──
        ///   本瓶是空的 + 对方有液体   → 吸（从对方吸进本瓶）
        ///   本瓶有液体 + 对方有空间   → 倒
        /// 用"空不空"而不是"模式开关"来判断，是因为转移是<b>一次倒到底</b>的：
        /// 滴管吸一次就满了，满了之后这份数据自己就不再是"空的"，下一次拖动自动退回"倒"。
        /// 不需要玩家切模式，也不会出现"吸满了倒不出去"的死结。
        ///
        /// 原版没有这个概念 —— 它的 isDropper 只用于渲染和工具盒判定，方向永远由拖动方决定。
        /// 所以这个字段是新增设计，不是抄来的。
        /// </summary>
        public bool draws;

        /// <summary>透明容器 —— 能看见里面液体的颜色和液面。</summary>
        public bool transparent;

        /// <summary>过滤容器（原版 isFilterContainer）。这五件滴管量筒都不是。</summary>
        public bool filter;

        /// <summary>
        /// 液体渲染的材质页。原版 InitLiquidContainerItem 的 sheetPage 参数，默认 3。
        /// 一行格子切一片液面，靠这个页码去找图。
        /// </summary>
        public int sheetPage = 3;

        /// <summary>
        /// 液面层贴图的名字前缀。图放 Assets/Art/Sprite/{liquidSpriteKey}_fill.png（灰阶液面剪影）
        /// 和 {liquidSpriteKey}_hl.png（高光/玻璃反光，可选）。
        ///
        /// 为什么是"名字前缀"而不是直接挂 Sprite 引用：液面层是按型号复用的，
        /// 5 件滴管量筒将来会长到十几件，而液面图只有几个型号。写名字比在每件物品上
        /// 拖一次引用更好维护，也让"这张图还没画"这件事表现为一句 warning 而不是一屏空槽。
        ///
        /// 留空就退回用 ItemDefinition.id 当前缀（例如 "25ml_cylinder_fill"）。
        /// </summary>
        public string liquidSpriteKey = "";

        /// <summary>
        /// 容量，单位微升（µl）= 整个液体系统的内部单位。
        ///
        /// 原版叫 parts（1ml = 1000 parts），名字看不出来是什么；
        /// 改成 µl 之后就一个意思，而且和 <see cref="LiquidAmount.microLiters"/> 对得上。
        /// 单条 int32 上限 ≈ 2147 L，超过就溢出了 —— 原版也是同一个天花板。
        /// </summary>
        public int CapacityUl { get { return capacityMl * LiquidMix.UlPerMl; } }

        public override string DisplayName
        {
            get
            {
                return "液体容器 " + capacityMl + "ml" +
                       (dropper ? " · 滴管" : "") +
                       (draws ? " · 吸水" : "") +
                       (graduated ? " · 刻度" : "");
            }
        }
    }
}
