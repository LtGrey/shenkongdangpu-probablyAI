using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 存档节点。对应原游戏 SaveItemNode（79 行）。
    ///
    /// 原版的取舍值得抄：
    ///  · 子物品存 uuid 引用，不存嵌套结构 —— 读档先全部反序列化，再按 uuid 重建父子；
    ///  · 状态（TagSystem 的 dict）不能直接序列化，靠 ISerializationCallbackReceiver
    ///    在序列化前压成两个平行 list（_keys / _values）；
    ///  · 形状存成“字符画 + 位置 + 朝向 + 翻转”，不存 byte[]（Unity 不爱裸数组）。
    ///
    /// 唯一改动：原版条目里的 itemType / unitValue / lateUnitValue 等估价缓存字段，
    /// 我们这套没有经济系统，删掉。
    /// </summary>
    [Serializable]
    public class SaveItemNode : ISerializationCallbackReceiver
    {
        public string identifier;          // defId
        public string displayName;
        public string shortDescription;
        /// <summary>风味文本。跟着存档走 —— 它属于"这件东西是什么"，不随状态变。</summary>
        public string flavorText;
        /// <summary>玩家改的名字。不和 displayName 合并：要能还原"原名 + 改名"两层。</summary>
        public string customName;
        public string spritePath;

        public int unitCount;
        public int unitBaseValue;
        public bool isEquipment;

        public long uuid;
        public long parentUuid;

        public TagSystem itemState = new TagSystem();

        /// <summary>原型形状（字符画）。</summary>
        public string[] shapeRows;
        /// <summary>当前形状（字符画）+ 位置姿态。</summary>
        public string[] modifiedShapeRows;
        public int minX;
        public int minY;
        public int orientation;
        public bool flipped;

        /// <summary>嵌套子物品的 uuid。</summary>
        public List<long> childItems = new List<long>();

        // ── 液体 ──
        // 存成两个平行 list 而不是 List&lt;LiquidAmount&gt;：和上面 _keys/_values 同一个理由 ——
        // JsonUtility 对"对象套 List 套对象"一向不稳，平行数组它一定吃得下。
        // 只有容器才有内容，非容器这两个 list 就是空的，不占地方。
        /// <summary>液体 id，与 <see cref="liquidMicroLiters"/> 一一对应。</summary>
        public List<string> liquidIds = new List<string>();
        /// <summary>对应液体的量，单位 µl。</summary>
        public List<int> liquidMicroLiters = new List<int>();

        /// <summary>
        /// 容器温度（°C）。原版这个数是 <c>CONTAINER_TEMP_TAG</c>，跟着物品一起存档。
        /// 缺省 0 当作"没存过"，读档时按常温补 —— 不能把 0 当成真温度，
        /// 那会读出一瓶冻住的液体。
        /// </summary>
        public float liquidTempC;

        // ── 种子生长 ──
        // 只有种子才填这些字段。摊平成标量而不是存 GrowthState 对象 ——
        // 和上面液体存两个平行 list 同一个理由：JsonUtility 对嵌套对象不稳。
        /// <summary>植株 id。空 = 这件不是种子（或没长过）。</summary>
        public string growthPlantId = "";
        public int growthProgress;
        public int growthRequiredProgress;
        public int growthHealth;
        public bool growthGrowing;
        public bool growthPerennialEstablished;

        /// <summary>
        /// 种子的特性（id 与等级两个平行 list，和上面液体那一对同一个套路）。
        /// 存 id 不存下标：特性表以后加一条、删一条，老档也不会错位。
        /// </summary>
        public List<string> growthTraitIds = new List<string>();
        public List<int> growthTraitRanks = new List<int>();

        /// <summary>遗传热量（改造过一次涨一点，见 <see cref="GrowthState.geneticHeat"/>）。</summary>
        public int growthGeneticHeat;

        // ── DNA 磁盘 ──
        // 只有磁盘才填。空白盘三个字段都是默认值，等于"没写过" —— 不需要额外的"是不是磁盘"标记，
        // 那件事由定义上的 DnaDiskTrait 回答。
        /// <summary>盘上写的特性 id。空 = 空白盘。</summary>
        public string diskTraitId = "";
        public int diskRank;
        public int diskUses;

        [SerializeField] private List<string> _keys = new List<string>();
        [SerializeField] private List<TagState> _values = new List<TagState>();

        // ─────────── 状态打包 ───────────

        public void OnBeforeSerialize()
        {
            _keys.Clear();
            _values.Clear();
            if (itemState == null) return;

            foreach (KeyValuePair<string, TagState> kv in itemState.dict)
            {
                TagState v = kv.Value;
                if (v == null) continue;
                if (v.enabled || v.value != 0)
                {
                    _keys.Add(kv.Key);
                    _values.Add(v);
                }
            }
        }

        public void OnAfterDeserialize()
        {
            itemState = new TagSystem();
            int n = Mathf.Min(_keys.Count, _values.Count);
            for (int i = 0; i < n; i++) itemState.dict[_keys[i]] = _values[i];
        }

        // ─────────── 转换 ───────────

        public static SaveItemNode FromItem(GameItem item, long uuid)
        {
            if (item == null) return null;

            var node = new SaveItemNode
            {
                identifier = item.defId,
                displayName = item.displayName,
                shortDescription = item.shortDescription,
                flavorText = item.flavorText,
                customName = item.customName,
                spritePath = item.spritePath,
                unitCount = item.unitCount,
                unitBaseValue = item.unitBaseValue,
                isEquipment = item.isEquipment,
                uuid = uuid,
                itemState = item.Clone(),
            };

            if (item.shape != null)
            {
                node.shapeRows = GridShapeBuilder.ToRows(item.shape);
            }
            if (item.modifiedShape != null)
            {
                node.modifiedShapeRows = GridShapeBuilder.ToRows(item.modifiedShape);
                node.minX = item.modifiedShape.minX;
                node.minY = item.modifiedShape.minY;
                node.orientation = item.modifiedShape.orientation;
                node.flipped = item.modifiedShape.flipped;
            }

            LiquidContainerState liquid = LiquidSystem.State(item);
            if (liquid != null && liquid.contents.Count > 0)
            {
                // 只有装过东西的容器会走到这里；温度跟着它一起存。
                // 空容器不存液体也不存温度（没有可加热的对象，温度对它没意义）。
                node.liquidTempC = liquid.tempC;
                for (int i = 0; i < liquid.contents.Count; i++)
                {
                    LiquidAmount a = liquid.contents[i];
                    if (a == null || a.microLiters <= 0) continue;
                    node.liquidIds.Add(a.id);
                    node.liquidMicroLiters.Add(a.microLiters);
                }
            }

            GrowthState growth = item.GetState<GrowthState>();
            if (growth != null)
            {
                node.growthPlantId = growth.plantId ?? "";
                node.growthProgress = growth.progress;
                node.growthRequiredProgress = growth.requiredProgress;
                node.growthHealth = growth.health;
                node.growthGrowing = growth.growing;
                node.growthPerennialEstablished = growth.perennialEstablished;
                node.growthGeneticHeat = growth.geneticHeat;

                List<PlantTraitRank> traits = PlantGenetics.TraitsOf(growth);
                node.growthTraitIds.Clear();
                node.growthTraitRanks.Clear();
                for (int i = 0; i < traits.Count; i++)
                {
                    node.growthTraitIds.Add(traits[i].id);
                    node.growthTraitRanks.Add(traits[i].rank);
                }
            }

            DnaDiskState disk = DnaDisk.StateOf(item);
            if (disk != null)
            {
                node.diskTraitId = disk.traitId ?? "";
                node.diskRank = disk.rank;
                node.diskUses = disk.uses;
            }
            return node;
        }

        /// <summary>还原成数据物品（不带渲染）。渲染子类由调用方按需包一层。</summary>
        public GameItem ToItem()
        {
            GridShape shape = shapeRows != null && shapeRows.Length > 0
                ? GridShapeBuilder.Shape(shapeRows)
                : GridShapeBuilder.Shape("1");

            var item = new GameItem(identifier, displayName, shape, unitCount)
            {
                // 目录里还有这个 id 就把权威定义接回去；没有（mod 物品 / 改过 id）就留 null，
                // 靠下面这几行缓存字段兜底 —— 存档不存 def 本身，只存 id 和快照。
                def = ItemDirectory.Get(identifier),
                shortDescription = shortDescription,
                flavorText = flavorText,
                customName = customName,
                spritePath = spritePath,
                unitBaseValue = unitBaseValue,
                isEquipment = isEquipment,
            };

            if (modifiedShapeRows != null && modifiedShapeRows.Length > 0)
            {
                GridShape modified = GridShapeBuilder.Shape(modifiedShapeRows);
                modified.SetTransform(minX, minY, flipped, orientation);
                item.modifiedShape = modified;
            }

            item.modifiedState = itemState != null ? itemState.Clone() : new TagSystem();

            if (liquidIds != null && liquidIds.Count > 0)
            {
                LiquidContainerState liquid = LiquidSystem.EnsureState(item);
                if (liquid != null)
                {
                    int n = Mathf.Min(liquidIds.Count, liquidMicroLiters.Count);
                    for (int i = 0; i < n; i++)
                    {
                        // 液体表里被删掉的 id 跳过而不是抛：读档不能因为作者改过数据就整个崩。
                        // 这类"数据演进"是存档的常态，ItemDirectory 那边同理。
                        if (!LiquidDirectory.Has(liquidIds[i])) continue;
                        LiquidMix.SetUl(liquid.contents, liquidIds[i], liquidMicroLiters[i]);
                    }
                    LiquidMix.Normalize(liquid.contents);
                }
            }

            // 温度单独补一层：老存档里根本没有这个字段，反序列化出来是 0。
            // 0°C 是个合法但错误的温度（会被当成冻住的液体），所以只在正数时才写回去。
            if (liquidTempC > 0f)
            {
                LiquidContainerState saved = LiquidSystem.EnsureState(item);
                if (saved != null) saved.tempC = liquidTempC;
            }

            // 种子生长状态。Create 已经按 defId 挂好了一份，这里只回填数值；
            // 没有 def（mod 种子）时补一份，免得读回来的种子长不了。
            if (!string.IsNullOrEmpty(growthPlantId) && PlantTable.Get(growthPlantId) != null)
            {
                GrowthState growth = item.GetOrCreateState<GrowthState>();
                growth.plantId = growthPlantId;
                growth.progress = growthProgress;
                growth.requiredProgress = growthRequiredProgress;
                growth.health = growthHealth;
                growth.growing = growthGrowing;
                growth.perennialEstablished = growthPerennialEstablished;
                growth.geneticHeat = growthGeneticHeat;

                // 特性列表：以存档为准。存档里没有（老档）就保留 Create 写进去的天生特性 ——
                // 空列表和老档要区分开，否则读一次旧档就把天性抹了。
                if (growthTraitIds != null && growthTraitIds.Count > 0)
                {
                    PlantGenetics.ClearTraits(growth);
                    int n = Math.Min(growthTraitIds.Count, growthTraitRanks != null ? growthTraitRanks.Count : 0);
                    for (int i = 0; i < n; i++)
                    {
                        PlantGenetics.SetTraitRank(growth, growthTraitIds[i], growthTraitRanks[i]);
                    }
                }
            }

            // 磁盘内容。空 id 不建状态 —— 空白盘本来就没有状态，凭空建一个
            // traitId="" 的空状态会让"有没有写过"多出一个判断分支。
            if (!string.IsNullOrEmpty(diskTraitId))
            {
                DnaDiskState disk = DnaDisk.EnsureState(item);
                if (disk != null)
                {
                    disk.traitId = diskTraitId;
                    disk.rank = diskRank;
                    disk.uses = diskUses;
                }
            }
            return item;
        }
    }

    /// <summary>
    /// 容器存档。原版没有单独这个类（容器自己实现存档接口），
    /// 但「轮廓 + 物品列表」这两样拆出来更省事，和 SaveItemNode 配套用。
    /// </summary>
    [Serializable]
    public class SaveInventoryNode
    {
        public string identifier;
        public string[] shapeRows;

        /// <summary>0 = 网格容器，1 = 单格容器。</summary>
        public int kind;
        public int slotWidth = 1;
        public int slotHeight = 1;
        public int slotOrientation;

        public List<SaveItemNode> items = new List<SaveItemNode>();
    }
}
