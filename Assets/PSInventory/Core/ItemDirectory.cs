using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 物品定义。对应原游戏那 44 个 XxxItemDirectory 里的数据部分。
    /// 原版一个类别一个类（FoodItemDirectory / GunsItemDirectory / ModItemDirectory …），
    /// 我们只有一种"货舱物品"，所以压成一张表。
    ///
    /// ── 它在整套数据里处于最底层的第一层 ──
    ///   ① 定义（本类）：一份，静态，可序列化 —— 描述文本、形状、基础价值都在这
    ///   ② 实例（GameItem）：N 份，运行时造，进存档
    ///   ③ 状态（GameItem.modifiedState）：运行时可叠加、可被父级修正
    /// 原版把 ① 的文本整份拷进 ②（GameItem.cs:260-267 逐字段拷贝），是历史包袱。
    /// 这里保留拷贝（存档回填、目录里查不到时的兜底），但加一条 def 引用，
    /// 让上层能直接问到"权威定义"，而不是散落在实例上的副本。
    ///
    /// ── 为什么形状存字符画而不是 GridShape ──
    /// GridShape 内部是 byte[] data + width/height 手工同步。直接塞进 ScriptableObject，
    /// 在 Inspector 里改 width 不会重算 data 长度，序列化回来就是错位的数组 —— 而且不报错，
    /// 只是形状变乱。所以对外只暴露 string[]（["111","101","111"]），需要 GridShape 时
    /// 由 Shape 惰性构造并缓存。
    /// </summary>
    [Serializable]
    public sealed class ItemDefinition
    {
        // ── 身份 ──
        public string id;
        public string displayName;

        // ── 文本（第一层：静态，不随状态变）──
        /// <summary>一行功能性描述。tooltip 里排在动态信息之后。</summary>
        public string description;
        /// <summary>风味文本：氛围/背景故事。灰色斜体，排最后一行。</summary>
        public string flavorText;
        /// <summary>长描述。原版声明了但几乎没人用（早期残留），这里留给"检视模式"。</summary>
        public string longDescription;

        // ── 外观 ──
        /// <summary>图标资源名（不含扩展名）。渲染层找不到就用色块代替。</summary>
        public string spriteName;
        /// <summary>
        /// 图集里切好的那一片。填了它，将来形状可以由图算出（原版的做法）；留空则只用 shapeRows。
        /// 现在还没接图集，所以这个字段暂时不参与任何计算，只是把位置留好。
        /// </summary>
        public Sprite sprite;
        public Color32 tint = new Color32(150, 200, 220, 255);

        // ── 内容 ──
        /// <summary>
        /// 字符画：'1' 占格，'2' 第二材质，其它为空。["111","101","111"] 就是 3×3 中间空一格。
        /// 这个格式是给人看的、能在 Inspector 里手改、能 diff，而且不会像 byte[] 那样错位。
        /// </summary>
        public string[] shapeRows;
        public int unitBaseValue = 1;
        public bool isEquipment;

        // ── 分类 ──
        /// <summary>
        /// 类型标签，对应原版 GetGameItemType()。tooltip 里显示成 [标签]。
        /// 命名沿用原版：全大写下划线（CONTRABAND / LUXURY_ITEM / TOOL）。
        /// 和 modifiedState 的区别：这里是"它是什么"，那边是"它现在怎么样"。
        /// </summary>
        public string[] typeTags;
        /// <summary>制造商。原版 DisplayManufacturer 那一步用的。</summary>
        public string manufacturer;

        /// <summary>
        /// 化学角色：这件东西在化学链里是什么（原料 / 容器 / 产物 / 机器）。
        ///
        /// 和 <see cref="typeTags"/> 不是一回事，别合并：
        ///   typeTags 是"卖场分类"（CHEMICAL_SUPPLIES / MACHINE），字符串，给 tooltip 和商店标签用
        ///   chemicalRole 是"功能角色"，枚举，给程序判断用
        /// 一件东西可以同时是 CHEMICAL_SUPPLIES 和容器（酸剂瓶），
        /// 也可以是 CHEMICAL_SUPPLIES 但还没接进化学链（chemicalRole 仍是 None）。
        ///
        /// 默认 None = 跟化学无关。取值和判据见 <see cref="ChemicalRoles"/>。
        /// </summary>
        public ChemicalRole chemicalRole = ChemicalRole.None;

        // ── 能力 ──
        /// <summary>
        /// 这件物品"能做什么"。原版是每个物品一个工厂函数、里面直接调各种 Helper，
        /// 这里改成可序列化的能力对象：加一种能力 = 加一个 ItemTrait 子类，
        /// 已有物品的定义一行都不用改。
        ///
        /// [SerializeReference] 是 Unity 的多态序列化 —— 没有它，List&lt;ItemTrait&gt;
        /// 只会存成基类，所有子类字段都会丢。
        /// </summary>
        [SerializeReference]
        public List<ItemTrait> traits = new List<ItemTrait>();

        /// <summary>
        /// 出厂装填：用这条定义建出来的容器，一开始装着什么。
        ///
        /// 和 <see cref="LiquidContainerState"/> 的分工别搞混：
        ///   这里   = 定义级、只读 —— "从货架上拿下来时瓶里有什么"（250ml 酸剂瓶就是满酸）
        ///   State  = 实例级、可变 —— "这一瓶现在剩多少"
        ///
        /// 原版靠 <c>PreBuiltItemHelper.CreateChemicalBottle(id)</c> 这类工厂函数在创建时调
        /// <c>AddLiquid</c>，做法一样，只是藏进了代码。这里把它变成数据，新增一种试剂瓶是加一行。
        /// </summary>
        public List<LiquidAmount> initialContents = new List<LiquidAmount>();

        /// <summary>取第一个 T 类型的能力，没有则 null。</summary>
        public T GetTrait<T>() where T : class
        {
            if (traits == null) return null;

            for (int i = 0; i < traits.Count; i++)
            {
                T hit = traits[i] as T;
                if (hit != null) return hit;
            }
            return null;
        }

        public bool HasTrait<T>() where T : class
        {
            return GetTrait<T>() != null;
        }

        /// <summary>容器类能力（现在只有液体容器）。没有就当它不是容器。</summary>
        public LiquidContainerTrait LiquidContainer { get { return GetTrait<LiquidContainerTrait>(); } }

        /// <summary>
        /// 容器裸价（原版 basePrice）。非容器为 0。
        ///
        /// 和 unitBaseValue 是相加关系，别再合成一个字段：
        ///   原版 GameItem.GetNegociatedValue → ComposeStagedValue(
        ///       unitValue + 液体价值, innate, market, finalFactor, misc, 容器裸价)
        /// 乘数全为 0/1（没有 ItemFeature 修正）时退化成
        ///   unitBaseValue + liquidValue + ContainerPrice
        /// </summary>
        public long ContainerPrice
        {
            get
            {
                LiquidContainerTrait container = LiquidContainer;
                return container != null ? container.containerPrice : 0;
            }
        }

        // ── 形状缓存（不进序列化，改了 shapeRows 记得 InvalidateShape）──
        [NonSerialized] private GridShape shapeCache;

        /// <summary>
        /// 字符画解析出来的形状。惰性构造一次，之后所有实例共享
        /// （GameItem 构造时只 Clone 出 modifiedShape / tempShape，shape 本身是只读共享的）。
        /// </summary>
        public GridShape Shape
        {
            get
            {
                if (shapeCache != null) return shapeCache;

                shapeCache = (shapeRows != null && shapeRows.Length > 0)
                    ? GridShapeBuilder.Shape(shapeRows)
                    // 没填形状等于 1×1 —— 比返回 null 好，后者会让整条放置链路空引用。
                    : GridShapeBuilder.Shape("1");

                return shapeCache;
            }
        }

        /// <summary>改过 shapeRows（或资产重新导入）之后丢掉缓存。</summary>
        public void InvalidateShape()
        {
            shapeCache = null;
        }

        /// <summary>Unity 序列化需要无参构造。</summary>
        public ItemDefinition() { }

        /// <summary>代码里快速造一条（示例数据、测试夹具用）。正式数据走 ItemCatalog 资产。</summary>
        public ItemDefinition(string id, string displayName, string[] shapeRows, string spriteName = null)
        {
            this.id = id;
            this.displayName = displayName;
            this.shapeRows = shapeRows;
            this.spriteName = spriteName;
        }

        /// <summary>按定义建一件物品实例。</summary>
        public GameItem Create(int count = 1)
        {
            var item = new GameItem(id, displayName, Shape, count)
            {
                def = this,
                shortDescription = description,
                flavorText = flavorText,
                spritePath = spriteName,
                unitBaseValue = this.unitBaseValue,
                isEquipment = this.isEquipment,
                tint = this.tint,
            };

            // 出厂装填。走 LiquidSystem.Add 而不是直接改 contents：
            // 容量夹取、液面刷新、氧化（以后）都在那一层，绕过它等于每种都自己再实现一遍。
            if (initialContents != null && initialContents.Count > 0)
            {
                for (int i = 0; i < initialContents.Count; i++)
                {
                    LiquidAmount a = initialContents[i];
                    if (a != null && a.microLiters > 0) LiquidSystem.Add(item, a.id, a.microLiters);
                }
            }

            // 种子自动挂生长状态。判据是"defId 在作物表里查得到"——
            // 和机器收种子的判据（MachineJobs.AcceptsSeedSlot）是同一个，两处必须一致。
            // 挂在这里而不是 ItemCatalogSeed 手写：加一种作物只改 PlantTable 一行。
            PlantDef plant = PlantTable.Get(id);
            if (plant != null)
            {
                GrowthState g = item.GetOrCreateState<GrowthState>();
                g.plantId = plant.id;

                // 先写天生特性，再按特性算进度 —— 顺序反了的话速生/迟生这一条会被
                // 后面的赋值盖掉，种子看着有特性、实际按裸值长。
                PlantGenetics.InitInnate(g, plant);
                g.requiredProgress = PlantGenetics.RequiredProgress(g, plant);

                g.health = GrowthState.HealthScale * GrowthState.HealthScale;
                g.growing = true;
            }

            // 耗损品自动挂耐久。判据是"定义上有 FilterTrait 且满值 > 0"——
            // 和 <see cref="Durability.EnsureState"/> 用的是同一个判据，不会造出"有状态但没满值"的物品。
            //
            // 挂在这里的理由和种子一样：耐久是**出厂就有**的东西，不该让每处 new 出来之后
            // 各自记得调一次初始化。将来加"会钝的刀""会掉的锁"时，它们各自带一个 trait，
            // 这条一行都不用改。
            Durability.EnsureState(item);

            return item;
        }
    }

    /// <summary>
    /// 物品注册表。原版是 DirectoryMaster + 各 Directory 的合集 ——
    /// 那套是 MonoBehaviour + RuntimeInitializeOnLoadMethod，离开 Unity 运行时就拿不到数据，
    /// 导出工具、单元测试、纯数据校验全都用不了。这里改成一张可以注入的静态表：
    ///
    ///   Unity 运行时   → ItemsBootstrap 调 Load(Resources/ItemCatalog)
    ///   编辑器工具     → 直接 Load(资产上的 list)
    ///   测试（pstest） → 自己造几条塞进来
    ///
    /// 三种入口同一个函数，不依赖引擎启动流程。
    /// </summary>
    public static class ItemDirectory
    {
        private static readonly Dictionary<string, ItemDefinition> byId = new Dictionary<string, ItemDefinition>();
        private static readonly List<ItemDefinition> all = new List<ItemDefinition>();

        private static bool loaded;

        /// <summary>当前表里的全部定义（按注册顺序）。第一次访问时会兜底加载种子表。</summary>
        public static IReadOnlyList<ItemDefinition> All
        {
            get { EnsureLoaded(); return all; }
        }

        /// <summary>
        /// 装一张表。这是唯一的数据入口 —— 重复调用是整表替换，不是追加。
        ///
        /// id 为空或重复直接抛。原版是 LogWarning 然后静默忽略新条目，
        /// 结果"为什么这件物品不对"要查半天；这里让它在加载那一刻就炸。
        /// </summary>
        public static void Load(IEnumerable<ItemDefinition> defs)
        {
            byId.Clear();
            all.Clear();

            if (defs != null)
            {
                foreach (ItemDefinition def in defs)
                {
                    if (def == null) continue;

                    if (string.IsNullOrEmpty(def.id))
                    {
                        throw new ArgumentException(
                            "[ItemDirectory] 有一条物品没有 id（displayName=\"" + def.displayName + "\"）。");
                    }
                    if (byId.ContainsKey(def.id))
                    {
                        throw new ArgumentException(
                            "[ItemDirectory] id 重复：" + def.id +
                            "。原版这里是 LogWarning 然后忽略，两个条目只有一个生效 —— 这里直接抛。");
                    }

                    // 资产重新导入 / 热重载后，之前解析过的形状可能已经过时
                    def.InvalidateShape();

                    byId.Add(def.id, def);
                    all.Add(def);
                }
            }

            loaded = true;
        }

        /// <summary>清空。编辑器里重新导入资产、Play 重启时用。</summary>
        public static void Reset()
        {
            byId.Clear();
            all.Clear();
            loaded = false;
        }

        /// <summary>还没人 Load 过就用种子表兜底，保证空工程不会拿到空表。</summary>
        public static void EnsureLoaded()
        {
            if (loaded) return;
            Load(ItemCatalogSeed.Build());
        }

        public static ItemDefinition Get(string id)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(id)) return null;

            ItemDefinition def;
            return byId.TryGetValue(id, out def) ? def : null;
        }

        public static bool Has(string id)
        {
            EnsureLoaded();
            return !string.IsNullOrEmpty(id) && byId.ContainsKey(id);
        }

        public static GameItem Create(string id, int count = 1)
        {
            ItemDefinition def = Get(id);
            return def != null ? def.Create(count) : null;
        }
    }
}
