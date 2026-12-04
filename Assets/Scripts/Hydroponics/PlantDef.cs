using System.Collections.Generic;

/// <summary>
/// 植株定义（静态只读数据）。对应参考游戏的 <c>PlantDefinition</c>。
///
/// 为什么用链式配置方法而不是超长构造函数：参考游戏注册作物时就是这个形状
/// （<c>new PlantDefinition(...).Nutriment(...).Water(...).ReturnsSeeds()</c>），
/// 照着写能让附录 A 的表格几乎逐行直译过来，少一层翻译出错的余地。
/// 数值本身一律留在 <see cref="PlantTable"/> 里，这里只提供容器和默认值。
/// 刻意不引用 UnityEngine：脱离 Unity 也能编译。
///
/// 移植说明：命名空间从全局收进 <c>PSInventory.Core</c>，让水培和物品/机器系统同处一个
/// 命名空间（数据本身一个字没改）。
/// </summary>
namespace PSInventory.Core
{
    public sealed class PlantDef
    {
        /// <summary>唯一 id，如 "dream_cap_seed"。收获回种时掉的也是这个 id。</summary>
        public string id;

        /// <summary>中文显示名。</summary>
        public string displayName;

        /// <summary>成熟后产出的液体/物品 id（例如 "dream_cap"）。</summary>
        public string harvestItemId;

        /// <summary>需要积累的进度点。加工速度 8 时，28 点 = 4 个周期。</summary>
        public int requiredProgress;

        /// <summary>一次收获的产出份数。</summary>
        public int harvestQuantity;

        /// <summary>理想矿物浓度（万分比）。</summary>
        public int nutrimentLevel;

        /// <summary>可容忍偏差。理想区 = [level-range, level+range]。</summary>
        public int nutrimentRange;

        /// <summary>每生长步消耗的矿物量（注意是"每步"，不是每周期）。</summary>
        public int mineralUseRate;

        /// <summary>
        /// 每周期消耗水量，<b>单位 ml</b>（原版 <c>PlantDefinition.Water(int mlPerCycle)</c> 就是这个量纲：
        /// 默认 100 = 100ml，再经 <c>WaterHelper.RemoveMl</c> 换成 µl 扣掉）。
        ///
        /// 这里曾经按 µl 读，结果每周期只掉 100µl —— 一株填满草的整个生长周期只喝掉几毫升，
        /// 10ml 的量筒能养它几十轮，"耗水"这条玩法等于不存在。跟着原版走 ml，换算在
        /// <see cref="PlantGenetics.WaterUsePerCycle"/> 里做一次，别在调用点各写一遍。
        /// </summary>
        public int waterUseRate = 100;

        /// <summary>污染伤害倍率。0 = 完全免疫（填充草、水苇）。</summary>
        public double contaminantEffect = 1.0;

        /// <summary>多年生作物复果所需进度。0 = 一年生。</summary>
        public int refruitProgress;

        /// <summary>收获是否额外掉 1 份自身种子。</summary>
        public bool returnsSeeds;

        /// <summary>产物是否耐用品（水苇）。阶段一只做标记，不影响产出逻辑。</summary>
        public bool producesDurableGoods;

        /// <summary>
        /// 天生特性（id → 等级）。对应原版 <c>PlantDefinition.innateTraits</c>。
        ///
        /// 这是"遗传"的起点：种子出厂时按这张表写上特性，之后靠 DNA 操作台改，
        /// 回种时父子之间照抄。原版把每种作物的性格全写在这里 ——
        /// 例如营养果天生 <c>bountiful 2</c>（丰产），科顿棉天生 <c>thirsty 2</c>（费水）。
        ///
        /// 注意它会让"实际产量/速度"偏离附录 A 的裸值：表里写 5 件，带上 bountiful 2
        /// 之后实际收 5 × (1+0.20×2^0.75) ≈ 7 件。这是原版行为，不是抄错。
        /// </summary>
        public Dictionary<string, int> innateTraits = new Dictionary<string, int>();


        public PlantDef(string id, string displayName, string harvestItemId,
                        int requiredProgress, int harvestQuantity)
        {
            this.id = id;
            this.displayName = displayName;
            this.harvestItemId = harvestItemId;
            this.requiredProgress = requiredProgress;
            this.harvestQuantity = harvestQuantity;
        }

        /// <summary>
        /// 是否多年生。由 refruitProgress &gt; 0 推出，不单独存字段——否则表里两处
        /// 写不一致就会养出"标注多年生但复果进度为 0"的怪物数据。
        /// </summary>
        public bool isPerennial
        {
            get { return refruitProgress > 0; }
        }

        /// <summary>营养窗口：矿物浓度、容忍偏差、每步耗矿。</summary>
        public PlantDef Nutriment(int level, int range, int useRate)
        {
            nutrimentLevel = level;
            nutrimentRange = range;
            mineralUseRate = useRate;
            return this;
        }

        /// <summary>污染伤害倍率。0 表示对这种作物完全免疫。</summary>
        public PlantDef Contaminant(double effect)
        {
            contaminantEffect = effect;
            return this;
        }

        /// <summary>每周期耗水量。不调用则沿用默认 100。</summary>
        public PlantDef Water(int useRate)
        {
            waterUseRate = useRate;
            return this;
        }

        /// <summary>标记多年生，并给出复果所需进度。</summary>
        public PlantDef Refruit(int progress)
        {
            refruitProgress = progress;
            return this;
        }

        /// <summary>收获额外掉 1 份种子。</summary>
        public PlantDef ReturnsSeeds()
        {
            returnsSeeds = true;
            return this;
        }

        /// <summary>产物是耐用品（阶段一仅作标记）。</summary>
        public PlantDef DurableProduce()
        {
            producesDurableGoods = true;
            return this;
        }

        /// <summary>写一条天生特性。等级默认 1。</summary>
        public PlantDef Innate(string traitId, int rank = 1)
        {
            if (!string.IsNullOrEmpty(traitId)) innateTraits[traitId] = rank;
            return this;
        }

        /// <summary>这条作物的天生等级。没有就 0（= 天生不带）。</summary>
        public int GetInnateRank(string traitId)
        {
            int rank;
            if (traitId != null && innateTraits.TryGetValue(traitId, out rank)) return rank;
            return 0;
        }

        public override string ToString()
        {
            return id + "(" + displayName + ")";
        }
    }
}
