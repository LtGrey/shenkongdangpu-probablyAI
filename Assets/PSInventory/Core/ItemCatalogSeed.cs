using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 正式物品数据的起点。
    ///
    /// 为什么是代码而不是 .asset：现在还没法在无 Unity 的环境里生成资产文件，
    /// 而「数据可序列化 + 可注入」这两件事已经由 ItemDefinition / ItemCatalogAsset 保证了。
    /// 这份代码只是**种子** —— 菜单 Tools/PSInventory/物品/生成目录资产 会把它写进
    /// Resources/ItemCatalog.asset，之后就在 Inspector 里改，不再回头动这个文件。
    ///
    /// 现在 61 件：
    ///   容器 10（滴管 2、量筒 3、水瓶 2、还原剂瓶、芬太前体瓶、过滤瓶）、试剂/原料 6、水培产物 5、
    ///   耗材与文档 3（韧棉织物、化学入门指南、水培营养片）、机器 7、工具 2（水分检测器、斧头）、
    ///   成品 8（6 种药片/粉末 + 免疫宁注射器 + 管制化学用品箱）、种子 6、电池 1、磁盘 1、模组 12。
    /// 演示占位品已经全部删掉，表里每一条的数据都能在原版里找到出处
    /// （ps_decomp 的注释里标了函数名和行号）。
    /// </summary>
    public static class ItemCatalogSeed
    {
        /// <summary>整份种子表。生成资产、Play 时资产缺失兜底，都用它。</summary>
        public static List<ItemDefinition> Build()
        {
            var list = new List<ItemDefinition>();

            // 顺序 = 从"装东西的"往下走到"装进去的东西"：
            // 容器 → 试剂/原料 → 机器 → 工具 → 成品 → 种子。
            // 这个顺序不该有意义（查找全按 id 走），排成这样只是为了让 Inspector 里好找。
            AddLiquidContainers(list);
            AddReagents(list);
            AddHarvestProducts(list);
            AddSupplies(list);
            AddMachines(list);
            AddTools(list);
            AddChemicalProducts(list);
            AddSeeds(list);
            return list;
        }

        /// <summary>
        /// 滴管与量筒。数据逐条取自原版 FoodItemDirectory.cs:252-302。
        ///
        /// 原版每件的写法长这样（Dropper1ml）：
        /// <code>
        /// Empty().SetName(Loc("item_1ml_dropper_name")).SetSpriteAndShape("Items/water_container3", "1ml");
        /// gameItem.unitValue = 120L;
        /// gameItem.flavorText = Loc("item_1ml_dropper_flavor");
        /// WaterHelper.InitLiquidContainerItem(gameItem, 1, 120,
        ///     isFilterContainer: false, isGraduated: true, isDropper: true);
        /// AudioHelper.InitPlasticBottle(gameItem);
        /// </code>
        ///
        /// 对应关系：
        ///   unitValue 120        → unitBaseValue 120
        ///   capacityInMl 1       → LiquidContainerTrait.capacityMl
        ///   isGraduated          → graduated
        ///   isDropper            → dropper
        ///   isTransparentContainer → transparent（原版只有量筒设了，滴管没设）
        ///   basePrice 120        → LiquidContainerTrait.containerPrice（**单独存**，总价里是相加项）
        ///   InitPlasticBottle    → 音效，等音频系统接进来再挂
        ///
        /// 形状：<b>1×2，从图算出来的</b>。五张图都是 16×32 像素，gridSize=16，
        /// 所以 16/16=1 格宽、32/16=2 格高 —— 和原版 BuildShapeFromSprite 的算法一致
        /// （宽高除以 gridSize 取整，每 16×16 块只要有非透明像素就算占格）。
        /// 注意用的是<b>画布尺寸</b>而不是 sprite 切片 rect：这批图的切片是 8×20、
        /// 画布是 16×32，按切片算会得到 1×1 且采样位置落在透明区。
        ///
        /// spriteName 存的是 Assets/Art/Sprite 下的文件名（不含扩展名）。
        /// 正式做法是在 ItemCatalog.asset 里把 Sprite 直接拖到 ItemDefinition.sprite 上，
        /// 那样不依赖路径；spriteName 这条路是给"还没进资产"时看的。
        /// </summary>
        private static void AddLiquidContainers(List<ItemDefinition> list)
        {
            // ── 1ml 滴管 ── 唯一一件有 flavorText 的，也是唯一被刻意定贵的一件（120，5ml 的同款只要 10）
            list.Add(new ItemDefinition("1ml_dropper", "1ml 滴管", new[] { "1", "1" }, "1ml滴管_g4_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                // 原版 key：item_1ml_dropper_name（本地化表还没接，先给直译名）
                // 原版没设 shortDescription。这里的描述是按数据事实补的（容量/刻度/滴管口），
                // 不含任何世界观内容 —— 风味文本原版有 key，内容等本地化表补。
                description = "容量 1ml，带刻度，滴管口。",
                // 原版 key：item_1ml_dropper_flavor
                unitBaseValue = 120,
                tint = new Color32(200, 226, 240, 255),
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 120, capacityMl = 1, graduated = true, dropper = true, draws = true, transparent = false, liquidSpriteKey = "1ml" },
                },
            });

            // ── 5ml 滴管 ──
            list.Add(new ItemDefinition("5ml_dropper", "5ml 滴管", new[] { "1", "1" }, "5ml滴管_g3_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "容量 5ml，带刻度，滴管口。",
                unitBaseValue = 10,
                tint = new Color32(200, 226, 240, 255),
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 10, capacityMl = 5, graduated = true, dropper = true, draws = true, transparent = false, liquidSpriteKey = "5ml" },
                },
            });

            // ── 25ml 量筒 ──
            list.Add(new ItemDefinition("25ml_cylinder", "25ml 量筒", new[] { "1", "1" }, "25ml量筒_g2_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "容量 25ml，带刻度，透明筒身。",
                unitBaseValue = 7,
                tint = new Color32(185, 214, 232, 255),
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 7, capacityMl = 25, graduated = true, transparent = true, liquidSpriteKey = "25ml" },
                },
            });

            // ── 50ml 量筒 ──
            list.Add(new ItemDefinition("50ml_cylinder", "50ml 量筒", new[] { "1", "1" }, "50ml量筒_g0_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "容量 50ml，带刻度，透明筒身。",
                unitBaseValue = 10,
                tint = new Color32(185, 214, 232, 255),
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 10, capacityMl = 50, graduated = true, transparent = true, liquidSpriteKey = "50ml" },
                },
            });

            // ── 100ml 量筒 ──
            list.Add(new ItemDefinition("100ml_cylinder", "100ml 量筒", new[] { "1", "1" }, "100ml量筒_g1_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "容量 100ml，带刻度，透明筒身。",
                unitBaseValue = 15,
                tint = new Color32(178, 208, 228, 255),
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 15, capacityMl = 100, graduated = true, transparent = true, liquidSpriteKey = "100ml" },
                },
            });

            // ── 750ml 水瓶 ── 原版 bottled_water（FoodItemDirectory.cs:163-171）
            // unitValue 5 / 容量 750 / basePrice 5 / 透明、无刻度、非滴管。
            // 形状 1×3：图 16×48，gridSize 16 → 16/16=1 宽、48/16=3 高（和量筒同一套算法）。
            // liquidSpriteKey 留 "750ml"：液面图目前一张都没有，和前五件一样走占位色条兜底。
            list.Add(new ItemDefinition("bottled_water", "瓶装水 750ml", new[] { "1", "1", "1" }, "750ml_g22_0_16x48")
            {
                chemicalRole = ChemicalRole.Container,
                description = "容量 750ml，透明瓶身，无刻度。水培关配的是灌满的。",
                unitBaseValue = 5,
                tint = new Color32(150, 205, 225, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 5, capacityMl = 750, graduated = false, transparent = true, liquidSpriteKey = "750ml" },
                },
                // **定义上不装水**，装填写在配货单里（HydroponicPreset.waterContainers 的 contents）。
                //
                // 试过在定义里灌满，被测试当场打回来了：这件东西同时是"水源"和"空容器"——
                // 蒸发机拿它当馏出瓶、过滤实验拿它接滤液，灌满之后就装不下别的东西
                // （"馏出瓶已经满了"），32 条化学断言全红。
                //
                // 所以分工是：**定义 = 一只 750ml 的空瓶，关卡 = 开局给你一瓶满的**。
                // 玩家在货舱里看到的是满的，把它倒空之后还是一只正常瓶子。
            });

            // ── 2L 水瓶 ── 原版 large_bottled_water（FoodItemDirectory.cs:303-311）
            // unitValue 9 / 容量 2000 / basePrice 9 / 透明、无刻度、非滴管。
            // 形状 2×3：图 32×48 → 2 宽 3 高。
            list.Add(new ItemDefinition("large_bottled_water", "大瓶装水 2L", new[] { "11", "11", "11" }, "2l_g23_0_32x48")
            {
                chemicalRole = ChemicalRole.Container,
                description = "容量 2L，透明瓶身，无刻度。水培关配的是灌满的，一桶够一株作物长到头。",
                unitBaseValue = 9,
                tint = new Color32(145, 200, 222, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 9, capacityMl = 2000, graduated = false, transparent = true, liquidSpriteKey = "2l" },
                },
                // 定义空、关卡满，理由见瓶装水 750ml 那条注释。
                //
                // 2L 这个量是按水位算过的：填充草每周期喝 287µl、11 个周期 ≈ 3.2ml，
                // 科顿棉 176×32 ≈ 5.6ml。所以 2L 能供很久，750ml 是"够种一轮" ——
                // 两个规格不是随手配的，玩家会按"这株要长多久"来挑。
            });

            // ── 过滤瓶 ── 原版 water_pitcher（AmenitiesItemDirectory.cs:545-559）
            //
            // 原版那只叫「水瓶」，但它真正的身份是<b>带滤口的量杯</b>：
            //   InitLiquidContainerItem(gameItem, 3000, 25,
            //       isFilterContainer: true, isGraduated: true, isDropper: false,
            //       isTransparentContainer: true, 4);
            //   内容窗口只收 WATER_FILTER（`item.IsTag("WATER_FILTER") && identifier != "uv_filter"`），
            //   也就是<b>只塞得进滤材</b>，塞不进别的东西。
            //
            // 我们把它做成化学链上的过滤瓶，而不是喝水的壶：
            //   containerPrice 25、有刻度、透明、filter = true —— 这几项照原版；
            //   容量跟着贴图走，取了 2000ml（原版 3000ml，见下面的说明）。
            //
            // 为什么不叫 water_pitcher 而叫 filter_bottle：
            //   water_pitcher 在原版还担着"喝水/浇灌"那一摊（WaterFeatureHelper 的水质标签、
            //   家什系统的摆放），我们两个都没做。沿用那个 id 会让人以为那些功能也在。
            //   等水质/家什落地，再决定要不要合并成一个。
            //
            // 形状 2×3：贴图 32×48 px ÷ gridSize 16 = 2 列 3 行，一只竖着的锥形抽滤瓶
            // （瓶肩上一只漏斗）。和老瓶子那几张一样按"画布尺寸"算，不按切片 rect。
            // 容量按贴图上标的名字取 2L（2000ml）。原版 water_pitcher 是 3000ml ——
            // 这里跟图走，不是因为算错：图叫 2L、tooltip 写 3L 会更让人起疑。
            list.Add(new ItemDefinition("filter_bottle", "过滤瓶", new[] { "11", "11", "11" }, "过滤容器2L_g35_0_32x48")
            {
                chemicalRole = ChemicalRole.Container,
                description = "容量 2L 的抽滤瓶，瓶口能卡一块滤材。倒进去的液体会先过一遍滤布："
                            + "大颗粒留在布上，溶液进瓶里。双击打开滤口换布。",
                flavorText = "瓶肩有一圈磨白的旋口，看得出被拧开过很多次。",
                unitBaseValue = 25,
                tint = new Color32(170, 190, 186, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait
                    {
                        containerPrice = 25,
                        capacityMl = 2000,
                        graduated = true,
                        transparent = true,
                        filter = true,
                        liquidSpriteKey = "filter_bottle",
                    },
                },
            });
        }

        /// <summary>
        /// 药瓶与原料。贴图来自 2026-11-28 导入的那批。
        ///
        /// 原版造瓶子有两条路，我们走第一条：
        ///   ① 五只独立定义的药瓶（FoodItemDirectory.cs:196-250）：med_bottle_red / _blue /
        ///      _violet / _orange / _small_pink（150ml，唯一的小瓶）。瓶子本身是空的，
        ///      由 PreBuildChemHelper 的专用工厂（CreateAcidBottle 之类）灌满，
        ///      灌完再 SetImpurity 随机掺 2%~8% 杂质。
        ///   ② 通用兜底 PreBuiltItemHelper.CreateChemicalBottle(liquidId)：拿 mini_bottle
        ///      装任意 250ml 液体，名字动态拼成「化学瓶（液体名）」。
        /// 走 ① 是因为要独立图标、独立定价、tooltip 直读；② 那种动态命名在数据表里存不住，
        /// 一序列化就丢。
        ///
        /// 原版五只药瓶现在都齐了，后补的两只是：
        ///   还原剂瓶（橙，250ml reducing_agent）—— PreBuildChemHelper.CreateReducingAgentBottle
        ///   芬太前体瓶（紫，甲基醇 125ml + 稳定剂 125ml）—— CreateFantaPrecusorBottle
        /// 那两种液体在 LiquidSeed 里早就有，补物品只是加两条定义，不动别的。
        /// 这两只目前都没有独立贴图（原版的橙/紫瓶图没导进来），先用色块占位，
        /// 出图后只改 spriteName 一行，其余数据不用动。
        /// </summary>
        private static void AddReagents(List<ItemDefinition> list)
        {
            // ── 酸剂瓶 ── acid 的颜色 #7ab053，无色标的瓶子靠图的红标区分
            list.Add(new ItemDefinition("acid_bottle", "酸剂瓶", new[] { "1", "1" }, "酸_g17_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "250ml 酸液。腐蚀性，别用手接。",
                unitBaseValue = 3,
                tint = new Color32(122, 176, 83, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 3, capacityMl = 250, transparent = true },
                },
                initialContents = new List<LiquidAmount> { new LiquidAmount("acid", 250000) },
            });

            // ── 碱剂瓶 ── base 的颜色 #67aaa5
            list.Add(new ItemDefinition("base_bottle", "碱剂瓶", new[] { "1", "1" }, "碱_g18_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "250ml 碱液。和酸中和会放热。",
                unitBaseValue = 3,
                tint = new Color32(103, 170, 165, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 3, capacityMl = 250, transparent = true },
                },
                initialContents = new List<LiquidAmount> { new LiquidAmount("base", 250000) },
            });

            // ── 酒精溶液 ── 原版 CreateMiniAlcoholBottle：175ml 酒精 + 75ml 水，共 250ml
            // 酒精沸点 78.37，是可挥发液体，所以整瓶都算"湿"（蒸发器能抽干它）
            list.Add(new ItemDefinition("alcohol_bottle", "酒精溶液", new[] { "1", "1" }, "酒精溶液_g19_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "250ml，七成酒精。提取反应的溶剂。",
                unitBaseValue = 3,
                tint = new Color32(226, 232, 238, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 3, capacityMl = 250, transparent = true },
                },
                initialContents = new List<LiquidAmount>
                {
                    new LiquidAmount("alcohol", 175000),
                    new LiquidAmount("water", 75000),
                },
            });

            // ── 脂结剂瓶 ── 原版 med_bottle_small_pink（粉色小瓶），出厂满装 150ml 脂结剂。
            //
            // 数据来源两条：
            //   FoodItemDirectory.MedBottleSmallPink：unitValue 1，InitLiquidContainerItem(150, 3)
            //   PreBuildChemHelper.CreateLipobondAgentBottle：AddLiquid("lipobond_agent", 150000)
            // 注意容量是 150 不是 250 —— 五只药瓶里只有它是小瓶，别顺手改成 250。
            //
            // 贴图借的是那张 16×16：「琼脂」这个文件名下的图本来就是个矮胖带盖的小罐，
            // 和「粉色小瓶」的形状对得上，而原版又没有琼脂这件东西 —— 一张图不用编两件物品。
            // 文件名没改：改名要同步动 .meta 里的 GUID 引用，在编辑器里 Rename 更稳。
            // 物品的 id 和显示名已经和原版一致，贴图名只是个字符串。
            //
            // 脂结剂在原版有两个用途，都不是装饰：
            //   HandleLipobondAgentSedimentation  8µl 脂结剂吸附 1µl 脂肪 → 沉成 debris（不溶杂质）
            //   HandleNomoreReaction              梦帽提取液 + 还原剂 + 脂结剂 + 酒精(≤总量10%)，45~55°C → 停经剂
            // 所以它是容器（能装液体），但价值在瓶里那 150ml，不在瓶子本身。
            list.Add(new ItemDefinition("lipobond_bottle", "脂结剂瓶", new[] { "1" }, "琼脂_g20_1_16x16")
            {
                chemicalRole = ChemicalRole.Container,
                description = "150ml 脂结剂。把脂肪从液体里拽出来，沉成不溶杂质。",
                unitBaseValue = 1,
                tint = new Color32(204, 119, 85, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 3, capacityMl = 150, transparent = true },
                },
                initialContents = new List<LiquidAmount> { new LiquidAmount("lipobond_agent", 150000) },
            });

            // ── 还原剂瓶 ── 原版 med_bottle_orange，出厂满装 250ml 还原剂。
            //
            // 数据来源两条：
            //   FoodItemDirectory.MedBottleOrange：unitValue 3，InitLiquidContainerItem(250, 3)
            //   PreBuildChemHelper.CreateReducingAgentBottle：AddLiquid("reducing_agent", 250000)
            // 它是芬太那一步"向甲基醇提供电子"的必需品（见 HandleMethylolHeatReaction），
            // 所以它是消耗品，不是装饰 —— 反应里按反应量的 75% 扣掉。
            list.Add(new ItemDefinition("reducing_agent_bottle", "还原剂瓶", new[] { "1", "1" }, "还原剂瓶_g27_0_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "250ml 还原剂。向另一种物质提供电子，改变它的化学状态。",
                unitBaseValue = 3,
                tint = new Color32(214, 148, 78, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 3, capacityMl = 250, transparent = true },
                },
                initialContents = new List<LiquidAmount> { new LiquidAmount("reducing_agent", 250000) },
            });

            // ── 芬太前体瓶 ── 原版 med_bottle_violet，甲基醇与稳定剂各一半。
            //
            // 稳定剂在原版里是个"防降解但阻止反应"的双刃设计：
            //   HandleStabilizingAgentSedimentation：加酸或碱，每 tick 把 min(酸+碱, 稳定剂) 的
            //     20%（至少 1000µl）沉成 debris，同时扣掉 5% 的酸/碱；
            //   HandleMethylolHeatReaction：只有 methylol 多于 stabilizing_agent 的那部分能反应。
            // 所以"必须设法去除稳定剂"这句手册话，落到数据上就是这 125ml 得先沉掉一半。
            // 出厂就是 125 + 125，别顺手调成 250 满装一种 —— 那两条反应的判据会全错。
            list.Add(new ItemDefinition("fanta_precursor_bottle", "芬太前体瓶", new[] { "1", "1" }, "芬太前体瓶_g27_1_16x32")
            {
                chemicalRole = ChemicalRole.Container,
                description = "250ml，甲基醇与稳定剂各 125ml。稳定剂挡住反应，得先弄掉。",
                unitBaseValue = 3,
                tint = new Color32(150, 110, 170, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES", "CONTRABAND" },
                traits = new List<ItemTrait>
                {
                    new LiquidContainerTrait { containerPrice = 3, capacityMl = 250, transparent = true },
                },
                initialContents = new List<LiquidAmount>
                {
                    new LiquidAmount("methylol", 125000),
                    new LiquidAmount("stabilizing_agent", 125000),
                },
            });

            // ── 梦帽蘑菇 ── 原版 dream_cap：32.5g 一朵、价 23、违禁品等级 2。
            //
            // 成分逐条抄自 ps_decomp/ChemicalCompositionHelper.cs:19 SetDreamCapComposition，
            // 取 weightGrams = 32.5（= 原版 num 的基准，缩放系数此时为 1.0）：
            //   SetChemContentML("dream_cap_mush",         27.333f)  →  27333 µl
            //   SetChemContentML("water",                   4f    )  →   4000 µl
            //   SetChemContentML("protein",                 2f    )  →   2000 µl
            //   SetChemContentML("mineral",                 0.5f  )  →    500 µl
            //   SetChemContentML("microbe",                 2f    )  →   2000 µl
            //   SetChemContentML("physical_contaminant",    2f    )  →   2000 µl
            //                                                        ─────────
            //                                                        37833 µl ≈ 37.8ml
            // 注意体积（37.8ml）大于质量（32.5g）—— 原版的"毫升"其实是按近似密度换算的
            // 溶剂当量，不是真实体积。照抄即可，别去"修正"成 32.5。
            //
            // 原版同一个函数还设了 calories = 32.5 * 3 = 97（FoodItemHelper.InitFoodItem）。
            // 那属于食品系统，这里不搬 —— 将来有了 FoodTrait 再补，别硬塞进 ChemicalTrait。
            //
            // blendable 对应原版 InitChemItem(isBlendable: true)：研磨机能处理它。
            // soluble 原版没给（false）—— 蘑菇不能整个溶进瓶子，必须先研磨。
            list.Add(new ItemDefinition("dream_cap", "梦帽蘑菇", new[] { "1", "1" }, "蘑菇_g21_0_16x32")
            {
                chemicalRole = ChemicalRole.Raw,
                description = "含致幻成分的菌类。研磨后得到梦帽菇糊。",
                unitBaseValue = 23,
                tint = new Color32(198, 92, 72, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 32.5f,
                        blendable = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("dream_cap_mush",        27333),
                            new LiquidAmount("water",                  4000),
                            new LiquidAmount("protein",                2000),
                            new LiquidAmount("mineral",                 500),
                            new LiquidAmount("microbe",                2000),
                            new LiquidAmount("physical_contaminant",   2000),
                        },
                    },
                },
            });
        }

        /// <summary>
        /// 收获物 —— 水培产出来、又能直接进化学链的东西。现在只有咖啡豆。
        ///
        /// ── 为什么单独一个方法，而不是留在 <see cref="AddSeeds"/> 里 ──
        /// 咖啡豆在 <see cref="PlantTable"/> 里的 id 和它自己的 id 是同一个
        /// （<c>PlantDef("coffee_bean", "咖啡", "coffee_bean", …)</c>：种下去是它，收上来还是它，
        /// 所以原版没给它写 ReturnsSeeds —— 收成本身就是回种）。
        /// 于是它会同时出现在"种子表"和"原料表"两个视角里。定义只能有一条（id 重复会直接抛），
        /// 所以放在这里建：带成分、能研磨；种子的身份由 ItemDefinition.Create 按 PlantTable 自动挂，
        /// 一行都不用写。AddSeeds 那边会跳过这个 id。
        ///
        /// ── 数值来源 ──
        ///   HydroponicDirectory.CoffeeBean：unitValue 28、类型 SEED + HOUSEHOLD_GOOD、
        ///     InitChemItem(isBlendable: true)、SetCoffeeBeanComposition(item, 80f)
        ///   ChemicalCompositionHelper.SetCoffeeBeanComposition：
        ///     num = 80 / 50 = 1.6，六条成分 × num（括号内是乘完的结果，µl）：
        ///       water                2    →  3200
        ///       fat                  5    →  8000
        ///       coffee_mush          16.15→ 25840
        ///       caffeine             2.75 →  4400
        ///       physical_contaminant 5    →  8000
        ///       protein              5    →  8000
        /// 注意咖啡豆里本来就带 4.4ml 咖啡因 —— 研磨完已经有一点，萃取那两步是把
        /// coffee_mush 再转成更多咖啡因，不是从零开始。这条常被忽略，做配方时会算错产率。
        /// </summary>
        private static void AddHarvestProducts(List<ItemDefinition> list)
        {
            list.Add(new ItemDefinition("coffee_bean", "咖啡豆", new[] { "1" }, ProduceSprite("coffee_bean"))
            {
                chemicalRole = ChemicalRole.Raw,
                description = "一把烘焙过的咖啡豆。研磨后成糊，是提取咖啡因的起点。",
                unitBaseValue = 28,
                tint = ProduceTint("coffee_bean"),
                typeTags = new[] { "SEED", "HOUSEHOLD_GOOD" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 80f,
                        blendable = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("coffee_mush",           25840),
                            new LiquidAmount("fat",                    8000),
                            new LiquidAmount("physical_contaminant",   8000),
                            new LiquidAmount("protein",                8000),
                            new LiquidAmount("caffeine",               4400),
                            new LiquidAmount("water",                  3200),
                        },
                    },
                },
            });

            // ── 其余 5 种水培产物 ──
            // 这几种在原版只有"种下去→收上来"的数据（PlantList.Register 的 harvestItemId），
            // 没有像 dream_cap / coffee_bean 那样的化学成分表 —— 搜遍 ChemicalCompositionHelper
            // 也找不到它们的配方。所以这里只给身份/形状/占位色/价值，不硬编造成分。
            // 等将来要接食品或纤维系统时，再单独加 FoodTrait / 纤维 Trait，不动这几条。
            AddSimpleProduce(list, "nutrifruit",   "营养果",   12, new[] { "1", "1" });
            AddSimpleProduce(list, "kotton_fiber", "科顿纤维", 14, new[] { "1", "1" });
            AddSimpleProduce(list, "fillerweed",   "填充草",    3, new[] { "1", "1" });
            AddSimpleProduce(list, "hydroreed",    "水苇",     18, new[] { "1", "1", "1" });
            AddSimpleProduce(list, "bloomberry",   "蓝莓花",   16, new[] { "1", "1" });
        }

        /// <summary>造一条"只有外观没有成分"的收获物。占位色见 <see cref="ProduceTint"/>。</summary>
        private static void AddSimpleProduce(List<ItemDefinition> list, string id, string name,
            int value, string[] shape)
        {
            list.Add(new ItemDefinition(id, name, shape, ProduceSprite(id))
            {
                chemicalRole = ChemicalRole.None,
                description = "水培收获物。",
                unitBaseValue = value,
                tint = ProduceTint(id),
                typeTags = new[] { "PRODUCE" },
            });
        }

        /// <summary>
        /// 耗材与文档 —— 两件"不产不产、但缺了就说不通"的东西。
        ///
        /// ── 韧棉织物（也就是过滤布）──
        /// 出处：<c>AmenitiesItemDirectory.KottonFabric</c>（ps_decomp/AmenitiesItemDirectory.cs:407）。
        /// 原版它是 <b>MATERIAL + FILTER</b> 双类型、unitValue 65、<c>FILTER_SIZE_TAG</c> 150、
        /// 耐久 1000、带 <c>WATER_FILTER</c> 标签 —— 也就是说这块布本身就是化学链上的滤材，
        /// 不是随便一块布。手册三步流程里那句「（可选）用韧棉织物过滤上一步所得溶液，
        /// 以去除大颗粒污染物」说的正是它。
        ///
        /// <b>名字对不上的地方，摆在这里让人决定</b>：
        ///   手册正文（我们抓下来的 _book_chem.txt / _chem_text.txt 共 4 处）一律写「韧棉织物」；
        ///   用户给的贴图文件名叫「过滤布」。这里 displayName 取手册那个（玩家读到的就是它），
        ///   描述里补一句"也叫过滤布"，两种叫法都能对上。
        ///
        /// 另外它跟 <c>kotton_fiber</c>（科顿纤维）是<b>两件不同东西</b>，别合并：
        /// 纤维是水培机种出来的原料（HydroponicDirectory.KottonPlant，unitValue 46），
        /// 织物要在织机上把纤维织出来（ModuleDirectory.FarmModuleKottonLoom）。
        /// 织机我们没做，所以这块布现在是"没有来路的耗材" —— 缺口清单里记着。
        ///
        /// ── 化学入门指南 ──
        /// 出处：<c>MiscItemDirectory.ChemistryGuide</c>（ps_decomp/MiscItemDirectory.cs:521）。
        /// 原版是 <c>DOCUMENT</c> 类型 + <c>IMPORTANT_TAG</c> + <c>GUIDE_PAPER_TAG</c>、
        /// unitValue 50、双击调 <c>MultiPageUIManager.OpenUI(3)</c> 翻开那本手册。
        ///
        /// <b>它原版不是"造出来的"</b>：NewGameData.cs:294 开局直接发一本，
        /// NetworkUpgradeList.cs:391 与 StoreClientListSpec.cs:765 是商店/解锁给。
        /// 所以这里也只当文档物品挂上，没有把"用材料做一本书"的配方写进去 ——
        /// 一是原版没有，二是我们的制造（crafting）系统还没做，硬塞会造出一条
        /// 谁都用不了的假数据。等制造系统落地，再加一条 recipe 行就行。
        /// </summary>
        private static void AddSupplies(List<ItemDefinition> list)
        {
            // 形状 3×1：贴图 48×16 px ÷ gridSize 16 = 3 列 1 行。
            list.Add(new ItemDefinition("kotton_fabric", "韧棉织物", new[] { "111" }, "过滤布_g30_1_48x16")
            {
                // 它是化学链上的滤材，但 chemicalRole 里没有"滤材"这一档，
                // 也不该塞 Tool（Tool 的判据是挂 ProbeTrait，会把它认成探针）。
                // 它的身份由 typeTags 的 FILTER + FilterTrait 表达。
                chemicalRole = ChemicalRole.None,
                description = "一块粗织的棉布，也叫过滤布。垫在滤口上能拦下大块渣滓，拦不住溶在水里的东西。",
                flavorText = "边角起了毛。洗过太多次，孔比刚织出来时粗了一倍。",
                unitBaseValue = 65,
                tint = new Color32(150, 158, 136, 255),   // 灰绿，与贴图同调
                typeTags = new[] { "MATERIAL", "FILTER" },
                traits = new List<ItemTrait>
                {
                    // 150 / 1000 都是原版数值，见 AmenitiesItemDirectory.cs:418-425。
                    new FilterTrait { filterSize = 150, maxDurability = 1000 },
                },
            });

            // 形状 1×2：贴图 16×32 px ÷ 16 = 1 列 2 行。
            //
            // 这件东西原版没有对应物 —— 原版电力是 <c>POWER_SOURCE_ITEM_TAG</c> 那一套，
            // 电源是设备侧的东西，不在当铺的货里。我们把它做成一件可搬运的物品，
            // 因为这台蒸发器的电**要能被玩家看见和换掉**：装在格子里、跑一周期少一格、
            // 没电了取出来。做得看不见，玩家就只会看到"按了开始没反应"。
            //
            // 电量是**实例级**状态（存在 DurabilityState 里，见 PowerCell）。
            // 没有堆叠，一块电池就是格子里的一件东西，电量各算各的 ——
            // 合堆那种"两块剩 3 格和剩 7 格的电池只剩一个数值"的账，从根上不存在。
            // 关卡预设里要四块电池就写四条记录。
            list.Add(new ItemDefinition("energy_cell", "能量电池", new[] { "1", "1" }, "电池_g36_0_16x32")
            {
                chemicalRole = ChemicalRole.None,
                description = "给蒸发器用的电芯。一块能撑八个周期，用完就是废电池。",
                flavorText = "外壳上有一圈手写的刻痕，八道。数到第几道就知道还剩多少。",
                unitBaseValue = 45,
                tint = new Color32(58, 92, 86, 255),      // 墨绿，与贴图同调
                typeTags = new[] { "POWER" },
                traits = new List<ItemTrait>
                {
                    // 8 这个数是定出来的，不是抄的：一株作物 2~4 个周期成熟，
                    // 一段蒸发要跑十几个周期。8 让"一块电池不够跑完一瓶"这件事发生，
                    // 又不至于让玩家每两次点击就换一次电池。
                    new PowerCellTrait { maxCharge = 8 },
                },
            });

            // 形状 1×1：贴图 16×16 px。
            //
            // 空白盘和写入过的盘是**同一件物品** —— 原版也是（同一个 GameItem，
            // 靠 DNA_DISK_TRAIT_STRING 那组 tag 区分，再 SetSpriteAndShape 换图）。
            // 所以定义只有这一条，写了什么、还剩几次在 DnaDiskState 里。
            //
            // 内容和电池同一个道理：写在 DnaDiskState 里，是实例级状态。
            // "一次抽十张盘"要占十个格 —— 那是玩家自己要做的准备，不是数据问题。
            list.Add(new ItemDefinition("dna_disk", "DNA 磁盘", new[] { "1" }, "DNA磁盘_空_g38_0_16x16")
            {
                chemicalRole = ChemicalRole.None,
                description = "一块空白的数据载体。放进 DNA 操作台，能把种子的一条特性写下来。写完就带着那张脸的图。",
                flavorText = "边缘有一圈很浅的划痕，像是被人反复插进同一个槽里。",
                unitBaseValue = 120,
                tint = new Color32(96, 116, 148, 255),      // 冷蓝，与贴图同调
                typeTags = new[] { "TOOL", "DATA" },
                traits = new List<ItemTrait>
                {
                    new DnaDiskTrait(),
                },
            });

            // 形状 2×2：贴图 32×32 px ÷ 16 = 2×2。
            list.Add(new ItemDefinition("chemistry_guide", "化学入门指南", new[] { "11", "11" }, "通用书本_g33_0_32x32")
            {
                chemicalRole = ChemicalRole.None,
                description = "翻旧了的手册。写着梦尘、咖啡因药片、芬太片的完整制法。双击翻开，看这一关该怎么做。",
                flavorText = "封面没印作者。扉页边角有人用铅笔写过一句什么，又擦掉了。",
                unitBaseValue = 50,
                tint = new Color32(126, 92, 62, 255),     // 棕皮
                typeTags = new[] { "DOCUMENT", "IMPORTANT" },
                // 手册能力块。procedureId 留空 = 跟着关卡走：第一章翻到梦尘、第二章咖啡因、
                // 第三章芬太 —— 靠 LevelRuntime 的 goalItemId 反查，一本书讲三章。
                // 三关配货单里放的都还是这一件，所以配货单不用改。
                traits = new List<ItemTrait>
                {
                    new GuideBookTrait(),
                },
            });
        }

        /// <summary>
        /// 化学成品 —— 成型机做出来的那几件，加上装原料的管制化学用品箱。
        ///
        /// 七件成品的出处是 MedsItemDirectory 里各自的工厂函数；配方参数
        /// （需要多少体积、要不要干透、活性成分是谁、要多少纯度）在 ChemFinisherRecipe 里，
        /// 那份数据现在搬到了 <see cref="ChemProcedure"/>，这里只管"物品本身长什么样、值多少"。
        ///
        /// ── 成分表为什么是写死的代表值 ──
        /// 原版 ChemFinisherRecipe.SetCompositionStreetStandard 是<b>随机</b>的：
        /// 每次造出来按 60~80% 的纯度随机分配活性成分，剩下的三份均摊给
        /// physical_contaminant / chemical_contaminant / starch（见 SetCompositionByPurity）。
        /// 也就是说原版的成分是<b>实例级</b>的，同一张配方出来的两片药成分不一样。
        /// 我们的 ChemicalTrait 是定义级的（一份定义共享），搬不动随机数，所以：
        ///   · 统一取 70%（60~80 的中值）当代表值；
        ///   · 山奈德片按原版那段特殊覆盖 —— 它在 SetCompositionStreetStandard 之后
        ///     又调了 SetChemContentML("zyanide", 1.0) 把氰化物<b>改写成</b> 1000µl，
        ///     所以它的总量是 1180 而不是配方的 600；
        ///   · 免疫宁注射器按 SetNomoreInjectorPurity(45, 60) 取中值 52.5%。
        /// 等纯度系统（7 级分级）接进来，这七张表的成分会改成实例级数据，
        /// 定义里这几行就只作为"没标纯度时的兜底"。在那之前它们是有用的：
        /// 研磨机、成分探针、tooltip 都能读出东西，而不是一片空白。
        ///
        /// weightGrams 原版对这些成品一个都没设（InitPillItem 不管重量）。
        /// 这里按体积给个近似值，纯粹是让校验器别每件都提示"weightGrams 应该 > 0"；
        /// 接入负重/运输系统时按真实数值校正。
        /// </summary>
        private static void AddChemicalProducts(List<ItemDefinition> list)
        {
            // ── 梦尘 ── MedsItemDirectory.DreamDust：18、MEDICAL+NARCOTIC+SUBSTANCE、违禁等级 2
            // 配方：2000µl 干透，活性成分 dream_cap_extract
            list.Add(new ItemDefinition("dream_dust", "梦尘", new[] { "1" }, "梦尘_g27_0_16x16")
            {
                chemicalRole = ChemicalRole.Product,
                description = "下层区自制的一种廉价兴奋粉。被用来暂时忘却空间站里的现实。",
                unitBaseValue = 18,
                tint = new Color32(146, 110, 190, 255),
                typeTags = new[] { "MEDICAL", "NARCOTIC", "SUBSTANCE", "CONTRABAND" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 2f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("dream_cap_extract",      1400),
                            new LiquidAmount("physical_contaminant",    200),
                            new LiquidAmount("chemical_contaminant",    200),
                            new LiquidAmount("starch",                  200),
                        },
                    },
                },
            });

            // ── 梦魇尘 ── NightmareDust：36、POISON、违禁等级 3
            // 配方：4000µl 干透，活性成分 nightmare_extract
            list.Add(new ItemDefinition("nightmare_dust", "梦魇尘", new[] { "1" }, "梦魇尘_g27_1_16x16")
            {
                chemicalRole = ChemicalRole.Product,
                description = "兼具毒药和致幻剂作用的细粉末。大剂量可致命。",
                unitBaseValue = 36,
                tint = new Color32(120, 52, 62, 255),
                typeTags = new[] { "POISON", "CONTRABAND" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 4f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("nightmare_extract",      2800),
                            new LiquidAmount("physical_contaminant",    400),
                            new LiquidAmount("chemical_contaminant",    400),
                            new LiquidAmount("starch",                  400),
                        },
                    },
                },
            });

            // ── 咖啡因药片 ── CaffeinePill：10、MEDICAL+HOUSEHOLD_GOOD（不算违禁）
            // 配方：5000µl 干透，活性成分 caffeine
            list.Add(new ItemDefinition("caffeine_pill", "咖啡因药片", new[] { "1" }, "咖啡因药品_g27_2_16x16")
            {
                chemicalRole = ChemicalRole.Product,
                description = "用上层区咖啡厅的残渣提炼而成。长时间轮班的人靠它撑着。",
                unitBaseValue = 10,
                tint = new Color32(222, 214, 196, 255),
                typeTags = new[] { "MEDICAL", "HOUSEHOLD_GOOD" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 5f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("caffeine",               3500),
                            new LiquidAmount("physical_contaminant",    500),
                            new LiquidAmount("chemical_contaminant",    500),
                            new LiquidAmount("starch",                  500),
                        },
                    },
                },
            });

            // ── 山奈德片 ── ZyanidePill：33、POISON、违禁等级 2
            // 配方：600µl 干透，活性成分 zyanide —— 但造完之后原版把它改写成固定 1000µl，
            // 所以这里总量是 1000 + 180，而不是 600。这不是笔误，见方法头的说明。
            list.Add(new ItemDefinition("zyanide_pill", "山奈德片", new[] { "1" }, "山奈德片_g27_12_16x16")
            {
                chemicalRole = ChemicalRole.Product,
                description = "一种起效迅速且致命的化合物。请谨慎处理。",
                unitBaseValue = 33,
                tint = new Color32(96, 156, 128, 255),
                typeTags = new[] { "POISON", "CONTRABAND" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 0.6f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("zyanide",                1000),
                            new LiquidAmount("physical_contaminant",     60),
                            new LiquidAmount("chemical_contaminant",     60),
                            new LiquidAmount("starch",                   60),
                        },
                    },
                },
            });

            // ── 避孕药 ── BirthControlPill：15、MEDICAL
            // 配方：100µl 干透，活性成分 contraceptive —— 表里最小的一档
            list.Add(new ItemDefinition("birth_control_pill", "避孕药", new[] { "1" }, "避孕药_g27_15_16x16")
            {
                chemicalRole = ChemicalRole.Product,
                description = "防止怀孕的药片。雌激素和孕激素的结合体。",
                unitBaseValue = 15,
                tint = new Color32(226, 186, 200, 255),
                typeTags = new[] { "MEDICAL" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 0.1f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("contraceptive",            70),
                            new LiquidAmount("physical_contaminant",     10),
                            new LiquidAmount("chemical_contaminant",     10),
                            new LiquidAmount("starch",                   10),
                        },
                    },
                },
            });

            // ── 芬太片 ── FentanylPill：12、MEDICAL+NARCOTIC+SUBSTANCE、违禁等级 3
            // 配方：500µl 干透，活性成分 fanta
            list.Add(new ItemDefinition("fanta_pill", "芬太片", new[] { "1" }, "芬太片_oxycodone_16x16")
            {
                chemicalRole = ChemicalRole.Product,
                description = "极易成瘾、极度危险且廉价的合成阿片类药物。",
                unitBaseValue = 12,
                tint = new Color32(162, 114, 172, 255),
                typeTags = new[] { "MEDICAL", "NARCOTIC", "SUBSTANCE", "CONTRABAND" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 0.5f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("fanta",                   350),
                            new LiquidAmount("physical_contaminant",     50),
                            new LiquidAmount("chemical_contaminant",     50),
                            new LiquidAmount("starch",                   50),
                        },
                    },
                },
            });

            // ── 免疫宁注射器 ── 原版 pink_alt_injector（PinkAlt 配色）。
            //
            // 名字容易搞混，先说清：真正叫"免疫宁注射器"的是 large_purple_injector
            // （MedsItemDirectory.ImmunivaxInjector，160）；这一支是它的<b>仿制品</b>，
            // 装的是停经剂，所以有"免疫宁检测指南"这件道具用来验真。
            // 数据：Injector(InjectorColor.PinkAlt) → unitValue 50、MEDICAL、
            //   InitChemItem(blendable, soluble)、SetNomoreInjectorPurity(45, 60)
            //   → 配方体积 4000µl、活性成分 nomore、纯度 45~60%。
            // 形状 1×4：图 16×64，gridSize 16 → 1 宽 4 高（和量筒同一套算法）。
            list.Add(new ItemDefinition("pink_alt_injector", "免疫宁注射器", new[] { "1", "1", "1", "1" }, "免疫宁注射器_g26_0_16x64")
            {
                chemicalRole = ChemicalRole.Product,
                description = "一次性的免疫调节注射器。这支的封口有点不对劲。",
                unitBaseValue = 50,
                tint = new Color32(226, 168, 190, 255),
                typeTags = new[] { "MEDICAL" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 4f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("nomore",                 2100),
                            new LiquidAmount("physical_contaminant",    633),
                            new LiquidAmount("chemical_contaminant",    633),
                            new LiquidAmount("starch",                  634),
                        },
                    },
                },
            });

            // ── 化学用品（管制）── 原版 restricted_chemical，MaterialDirectory.RestrictedChemicalSupplies
            //
            // 它是一个<b>箱子</b>，不是容器：拆开得到 2 支芬太前体瓶 + 1 支还原剂瓶
            // （PreBuiltItemHelper 里的两处 TryAdd 走的是同一条拆包路径）。
            // 拆包这个动作我们还没做（需要对物品用"激活"，交互层还没有这一层），
            // 所以它现在只能卖钱，不能拆 —— 这也正是它 100 的定价在原版里的意义：
            // 管制品当期货囤着。
            //
            // 没有 chemicalRole：它不装液体、不含成分、不加工，是纯粹的"货"。
            // 硬塞进 Container 会因为缺 LiquidContainerTrait 被校验器判错，那是对的。
            //
            // 形状 2×2：图 32×32，gridSize 16 → 2 宽 2 高。
            list.Add(new ItemDefinition("restricted_chemical", "化学用品（管制）", new[] { "11", "11" }, "化学试剂_g28_0_32x32")
            {
                chemicalRole = ChemicalRole.None,
                description = "一批用于制造麻醉品或炸药的管制化学用品。拆开能得到前体与还原剂。",
                unitBaseValue = 100,
                tint = new Color32(178, 150, 96, 255),
                typeTags = new[] { "CHEMICAL_SUPPLIES", "CONTRABAND" },
            });
        }

        /// <summary>
        /// 五台机器。都是 48×48（3×3 格）。
        ///
        /// 这里给"是什么、值多少"和"跑什么循环"。五台都挂着机器能力块：
        /// 研磨机有损耗率、蒸发机有每周期抽取量，加热器和提取机只有种类和周期 ——
        /// 它们的循环要提取反应表 / 药片配方，那两个系统还没有，所以面板会如实说"跑不了"。
        /// 水培机走的是生长结算（GrowthEngine），不吃"周期产出一份东西"那套。
        ///
        /// 水分检测器不在这里 —— 它是工具，见 <see cref="AddTools"/>。
        /// </summary>
        private static void AddMachines(List<ItemDefinition> list)
        {
            // ── 加热器 ── heating_plate，原版 250。提取反应 40°C 起，60°C 开始降解产物
            list.Add(new ItemDefinition("heating_plate", "加热器", new[] { "111", "111", "111" }, "加热器_g5_0_48x48")
            {
                chemicalRole = ChemicalRole.Machine,
                // 旧描述写的是「工作温度 40~60°C，再高产物会坏」—— 那是照抄原版梦尘一条配方写的，
                // 可这台机器实际能烧到 160，芬太那条要 110~130。玩家拿着手册做到第三章，
                // tooltip 却告诉他"再高就坏"，等于手册和物品在对骂。
                description = "给容器加热。旋钮 26~160°C 可调 —— 配方要的温度差很远："
                            + "梦尘 40~60°C，咖啡因 80°C 以上，芬太 110~130°C。",
                unitBaseValue = 250,
                tint = new Color32(150, 152, 158, 255),
                typeTags = new[] { "MACHINE" },
                traits = new List<ItemTrait>
                {
                    // 加热器不吃"周期"这一套：它按秒推进（原版 onOneSecondItemFunc）。
                    // cycleSeconds 只是能力块上的通用字段，这里填 1 表示"一秒一跳"，
                    // 实际推进看 MachineJobs.TickHeater。
                    new HeatingMachineTrait
                    {
                        kind = MachineKind.Heater,
                        cycleSeconds = 1f,
                        modeOneFactor = 10f,
                        modeTwoFactor = 30f,
                    },
                },
            });

            // ── 研磨机 ── blender，原版 200
            list.Add(new ItemDefinition("blender", "研磨机", new[] { "111", "111", "111" }, "研磨机_g8_0_48x48")
            {
                chemicalRole = ChemicalRole.Machine,
                description = "把原料打碎，成分全部倒进接着的容器。",
                unitBaseValue = 200,
                tint = new Color32(140, 145, 152, 255),
                typeTags = new[] { "MACHINE" },
                traits = new List<ItemTrait>
                {
                    // 损耗 35% 是原版 0 级（没有化学模块）的数值：GetLoss 0→35 / 1→20 / 2→10 / 3→5
                    new BlendingMachineTrait { kind = MachineKind.Blender, cycleSeconds = 8f, lossPercent = 35f },
                },
            });

            // ── 蒸发器 ── evaporator，原版 300。每周期抽 300000µl 可挥发液体
            list.Add(new ItemDefinition("evaporator", "蒸发器", new[] { "111", "111", "111" }, "蒸发器_g11_0_48x48")
            {
                chemicalRole = ChemicalRole.Machine,
                description = "抽走可挥发的液体，剩下的留在瓶里。要接电和馏出瓶。",
                unitBaseValue = 300,
                tint = new Color32(160, 165, 172, 255),
                typeTags = new[] { "MACHINE" },
                traits = new List<ItemTrait>
                {
                    // 每周期 300000µl = 300ml，原版 MachineEvaporator 的硬编码值
                    new EvaporatingMachineTrait { kind = MachineKind.Evaporator, cycleSeconds = 8f, ulPerCycle = 300000, powerPerCycle = 1 },
                },
            });

            // ── 化学品提取机 ── chem_finisher，原版 300。
            // 原版 tooltip：「将化学品加工成药片，或灌装进药剂瓶等容器。」
            // 「引入污染物 12%」来自升级等级 0（GetLoss：0→12 / 1→6 / 2→3 / 3→1）
            list.Add(new ItemDefinition("chem_finisher", "化学品提取机", new[] { "111", "111", "111" }, "化学品提取机_g14_0_48x48")
            {
                chemicalRole = ChemicalRole.Machine,
                description = "将化学品加工成药片，或灌装进药剂瓶等容器。破旧的机器会掺入 12% 污染物。",
                unitBaseValue = 300,
                tint = new Color32(155, 158, 165, 255),
                typeTags = new[] { "MACHINE" },
                traits = new List<ItemTrait>
                {
                    new MachineTrait { kind = MachineKind.ChemFinisher, cycleSeconds = 8f },
                },
            });

            // ── 水培机 ── hydroponic。原版 MachineHydroponic，3×3 格。
            // 一周期 8 步（BASE_PROCESSING_SPEED），每步结算营养 + 污染，每周期扣一次水。
            list.Add(new ItemDefinition("hydroponic", "水培机", new[] { "111", "111", "111" }, "水培机_g34_0_48x48")
            {
                chemicalRole = ChemicalRole.Machine,
                description = "加水加种子，按周期培育作物。水质决定长势。",
                unitBaseValue = 250,
                tint = new Color32(120, 175, 130, 255),
                typeTags = new[] { "MACHINE" },
                traits = new List<ItemTrait>
                {
                    new HydroponicMachineTrait
                    {
                        kind = MachineKind.Hydroponic,
                        cycleSeconds = 8f,
                        processingSpeed = 8,
                        // 原版 BASE_POWER_USAGE = 8，那是"一个周期耗电点数"；我们的电池按格记
                        // （一块 8 格撑八个周期），所以这里是 1 格/周期。
                        powerPerCycle = 1,
                    },
                },
            });

            // ── DNA 操作台 ── dna_manipulator。原版 MachineDnaManipulator，3×3 格。
            //
            // 稳定器 / 精度 / 正负过滤都归模组系统管（见 ModuleTrait 与 MachineJobs 的
            // DNA 段）：这台机器的模组格收 MODULE_TYPE_DNA_MANIPULATOR 和通用模组，
            // 插什么决定抽离安不安全、能不能指定抽、池子被谁筛。机器本身不带这些能力。
            //
            // cycleSeconds = 1：一次操作 20 + 4×复杂度 个周期，20 秒起步。
            // 看着慢，但这台机器的产物是"这一株以后每一代都带着的东西"，
            // 让它一秒出结果会把整套遗传的重量感抹掉。
            list.Add(new ItemDefinition("dna_manipulator", "DNA 操作台", new[] { "111", "111", "111" }, "DNA操作台_g37_0_48x48")
            {
                chemicalRole = ChemicalRole.Machine,
                description = "把磁盘上的特性写进种子，或者从种子抽一条出来。改造会让种子发热，越改越难。",
                flavorText = "台面上有一圈被磨白的圆痕，是种子盘反复放上去留下的。",
                unitBaseValue = 400,
                tint = new Color32(120, 150, 190, 255),
                typeTags = new[] { "MACHINE" },
                traits = new List<ItemTrait>
                {
                    new DnaMachineTrait
                    {
                        kind = MachineKind.DnaManipulator,
                        // cycleSeconds 留着不参与任何计算：操作台按一次就结算，没有周期。
                        cycleSeconds = 1f,
                        // 不吃电池：它按一次就完事，没有"每周期耗电"这回事。
                        powerPerCycle = 0,
                        // hasStabilizer 保持默认 false：稳定器由模组提供，
                        // 没插模组的抽离会毁种子（原版行为）。配货单里配了稳定器模组。
                    },
                },
            });

            // ── 净水器 ── water_purifier。原版 MachinePurifier，48×64 图上那个三滤芯机身。
            //
            // 它不是药物提纯机：除水以外的任何液体（活性成分也一样）都按颗粒大小从大到小
            // 被抽走、补回等体积水，直到纯度上限。水质管理工具 —— 洗脏瓶子、配水培进水。
            // 矿物/化学污染/重金属最后才动（水培水里的矿物是养分）。
            //
            // 模组格只收通用模组：性能抬每周期除杂预算、品质抬纯度上限（9901 → 10000）。
            // 吃电（原版 InitMachinery 传 4，咱们按格记 1 格/周期）。
            list.Add(new ItemDefinition("water_purifier", "净水器", new[] { "111", "111", "111", "111" }, "净水器_48x64")
            {
                chemicalRole = ChemicalRole.Machine,
                description = "把水里的杂质按颗粒大小一层层抽掉。除到 99% 就到头了，想更纯得靠品质模组。",
                flavorText = "三根滤芯，两根是真的。",
                unitBaseValue = 250,
                tint = new Color32(140, 170, 190, 255),
                typeTags = new[] { "MACHINE" },
                traits = new List<ItemTrait>
                {
                    new MachineTrait
                    {
                        kind = MachineKind.WaterPurifier,
                        cycleSeconds = 8f,
                        powerPerCycle = 1,
                    },
                },
            });

            // ── 机器模组 ── ModuleDirectory 的最小复刻。
            //
            // 三轴加成（性能/效率/品质）照原版数值；附加效果（产量/稳定器/过滤器/精度）
            // 用 ModuleEffect 枚举声明，机器周期里消费。收货规矩见 MachineJobs.AcceptsModuleSlot：
            // 通用模组哪台都插，专属模组只进自己的机器（研磨收化学、水培收水培、DNA 收 DNA）。
            //
            // 效率模组现在只有展示没有消费方（咱们的电池按格记，"省电"还没接线），
            // 先给出来是为了把三轴的样子摆全 —— 插上没效果别当成 bug，看 ModuleTrait.efficiencyBonus 的注释。
            //
            // ── 形状必须等于贴图像素 ÷ 16，这不是排版偏好 ──
            // 通用/化学是 32×32 的方块 → 2×2；水培/DNA 是 16×64 的长条（原版就长这样，
            // 像一根立着的内存条）→ 1×4。写成 1×1 / 2×1 的后果不是"图看着别扭"：
            // GameItemElement.LayoutIcon 按**图标自身像素**摆图，而命中格按 shape 铺 ——
            // 图比格子大 2~4 倍时，鼠标点在图上（人眼看到的范围内）落不进格子，
            // 表现就是"拖不动、也悬不出 tooltip"。校验器里有一条专门盯这个（贴图 × 形状）。

            // ── 通用 3 件 ── 原版 system_module_performance / efficiancy / quality。
            list.Add(new ItemDefinition("module_performance", "性能模组", new[] { "11","11" }, "模组_性能_16x16")
            {
                description = "通用模组。处理速度 +16%。什么机器都收。",
                unitBaseValue = 70,
                tint = new Color32(206, 92, 92, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Universal, performanceBonus = 16 } },
            });

            list.Add(new ItemDefinition("module_efficiency", "效率模组", new[] { "11","11" }, "模组_效率_16x16")
            {
                description = "通用模组。能耗 −16%。什么机器都收。",
                unitBaseValue = 70,
                tint = new Color32(122, 176, 118, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Universal, efficiencyBonus = 16 } },
            });

            list.Add(new ItemDefinition("module_quality", "品质模组", new[] { "11","11" }, "模组_品质_16x16")
            {
                description = "通用模组。品质 +8%（DNA 操作台上折算为成功率 +4%）。什么机器都收。",
                unitBaseValue = 70,
                tint = new Color32(214, 196, 108, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Universal, qualityBonus = 8 } },
            });

            // ── 化学模组 ── 原版 chem_module，研磨机的专属模组。
            // 它不加三轴，只改变研磨损耗档位：插 0/1/2/3 件 → 损耗 35/20/10/5%（见 MachineJobs.BlendLoss）。
            list.Add(new ItemDefinition("chem_module", "化学模组", new[] { "11","11" }, "模组_化学_16x16")
            {
                description = "研磨机专属。每插一件，研磨损耗 35% → 20% → 10% → 5% 一档。",
                unitBaseValue = 250,
                tint = new Color32(120, 140, 190, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Chem } },
            });

            // ── 水培模组 4 件 ── 原版 farm_module 系列，加成值照抄原版常量。
            list.Add(new ItemDefinition("farm_module_nutrifruit", "营养果增产模组", new[] { "1","1","1","1" }, "模组_水培_营养果")
            {
                description = "水培机专属。收获营养果时额外多产 1 件。",
                unitBaseValue = 150,
                tint = new Color32(150, 190, 130, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Hydroponic, effect = ModuleEffect.YieldBonus, yieldBonus = 1, targetHarvestId = "nutrifruit" } },
            });

            list.Add(new ItemDefinition("farm_module_fillerweed", "填充草增产模组", new[] { "1","1","1","1" }, "模组_水培_填充草")
            {
                description = "水培机专属。收获填充草时额外多产 4 件。",
                unitBaseValue = 115,
                tint = new Color32(170, 178, 120, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Hydroponic, effect = ModuleEffect.YieldBonus, yieldBonus = 4, targetHarvestId = "fillerweed" } },
            });

            list.Add(new ItemDefinition("farm_module_hydroreed", "水苇增产模组", new[] { "1","1","1","1" }, "模组_水培_水苇")
            {
                description = "水培机专属。收获水苇时额外多产 1 件。",
                unitBaseValue = 105,
                tint = new Color32(118, 176, 172, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Hydroponic, effect = ModuleEffect.YieldBonus, yieldBonus = 1, targetHarvestId = "hydroreed" } },
            });

            list.Add(new ItemDefinition("farm_module_dreamcap", "梦帽菇增产模组", new[] { "1","1","1","1" }, "模组_水培_梦帽菇")
            {
                description = "水培机专属。收获梦帽菇时额外多产 2 件。",
                unitBaseValue = 150,
                tint = new Color32(168, 140, 190, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.Hydroponic, effect = ModuleEffect.YieldBonus, yieldBonus = 2, targetHarvestId = "dream_cap" } },
            });

            // ── DNA 模组 4 件 ── 原版 dna_manipulator_module_* 系列（同一张长条图，靠名字分）。
            list.Add(new ItemDefinition("dna_module_stabilizer", "稳定器模组", new[] { "1","1","1","1" }, "模组_DNA_稳定器")
            {
                description = "DNA 操作台专属。插着它，抽离失败也只是失败；没插，抽离成败都会销毁种子。",
                unitBaseValue = 500,
                tint = new Color32(130, 150, 200, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.DnaManipulator, effect = ModuleEffect.Stabilizer } },
            });

            list.Add(new ItemDefinition("dna_module_positive_filter", "正过滤模组", new[] { "1","1","1","1" }, "模组_DNA_正过滤")
            {
                description = "DNA 操作台专属。抽离池只留非负面特性。和负过滤同时插着什么都抽不出来。",
                unitBaseValue = 500,
                tint = new Color32(120, 190, 130, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.DnaManipulator, effect = ModuleEffect.PositiveFilter } },
            });

            list.Add(new ItemDefinition("dna_module_negative_filter", "负过滤模组", new[] { "1","1","1","1" }, "模组_DNA_负过滤")
            {
                description = "DNA 操作台专属。抽离池只留负面特性（专收坏盘子）。和正过滤同时插着什么都抽不出来。",
                unitBaseValue = 500,
                tint = new Color32(196, 110, 110, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.DnaManipulator, effect = ModuleEffect.NegativeFilter } },
            });

            list.Add(new ItemDefinition("dna_module_precision", "精度模组", new[] { "1","1","1","1" }, "模组_DNA_精度")
            {
                description = "DNA 操作台专属。插着它，面板上的特性选择器才会生效（指定抽取）。",
                unitBaseValue = 1000,
                tint = new Color32(120, 130, 210, 255),
                typeTags = new[] { "MODULE" },
                traits = new List<ItemTrait> { new ModuleTrait { moduleType = ModuleKind.DnaManipulator, effect = ModuleEffect.Precision } },
            });
        }

        /// <summary>
        /// 工具。现在只有一支探针。
        ///
        /// 工具和机器的区别不在于"哪个更复杂"，而在于**有没有状态**：
        /// 机器有槽、有进度、有旋钮，那些都要存；工具什么也不留，用完还是那一件。
        /// 所以它不挂 MachineTrait，行为全在物品间交互上（ProbeAnalyzeInteraction）。
        /// </summary>
        private static void AddTools(List<ItemDefinition> list)
        {
            // ── 水分检测器 ── analyzer。原版没有这件东西：原版 tooltip 只给容量，
            // 想知道瓶里有什么只能靠喝一口或者记配方。我们补一支探针，让"化验"成为一步操作。
            // 它的成本很便宜（350），因为它是让化学链可玩的基础设施，不该是奢侈品。
            //
            // **它不是机器**：没有槽、没有周期、双击不弹机器面板。用法是拿它去点容器
            // （见 ProbeAnalyzeInteraction），弹一张一次性的读数单。所以这里挂的是
            // ProbeTrait 而不是 MachineTrait —— 一挂机器能力块，它就会长出收容器的槽，
            // 玩家得先把瓶子拖进笔里，那就不是探针了。
            //
            // 形状 1×3（16×48）：一支竖着放的探针笔。
            list.Add(new ItemDefinition("analyzer", "水分检测器", new[] { "1", "1", "1" }, "水分检测器_g25_0_16x48")
            {
                // 工具是化学链上的独立角色：不装液体、不是原料、不干活加工，
                // 但探针确实是"化验"这一环。塞进 None 就再也按角色筛不出来了。
                chemicalRole = ChemicalRole.Tool,
                description = "拿它点一下容器，读出里面的成分与含量。不消耗任何东西。",
                unitBaseValue = 350,
                tint = new Color32(200, 196, 178, 255),
                typeTags = new[] { "TOOL" },
                traits = new List<ItemTrait>
                {
                    new ProbeTrait(),
                },
            });

            // ── 斧头 ── hatchet。原版 MeleeWeaponItemDirectory.CreateHatchetWeapon：
            // unitValue 55、TOOL + WEAPON + MELEE_WEAPON 三型、挂 HydroponicHelper.InitHatchetPlantRemoval。
            //
            // 我们只做它在水培这一侧的用途 —— 砍掉机器里的植株。战斗系统没有，
            // 所以不给伤害值（给了也没人读，反而会让人以为能拿去打架）。
            //
            // 形状 1×3（16×48）：竖着放的一把手斧。和水分检测器同规格，包里不占地方。
            //
            // **它是玩家清多年生植株的唯一手段**：一年生收完会自动清槽，
            // 多年生收完留在槽里继续结果 —— 想换作物、或者植株死了，就得拿斧头砍。
            list.Add(new ItemDefinition("hatchet", "斧头", new[] { "1", "1", "1" }, "斧头_g40_0_16x48")
            {
                chemicalRole = ChemicalRole.Tool,
                description = "把它拖到水培机上，砍掉里面的植株。植株不返还任何东西。",
                flavorText = "刃口有几处卷了，砍植株还是够用的。",
                unitBaseValue = 55,
                tint = new Color32(154, 168, 160, 255),
                typeTags = new[] { "TOOL", "WEAPON" },
                traits = new List<ItemTrait>
                {
                    new HatchetTrait(),
                },
            });

            // ── 水培营养片 ── nutrient_tablet。原版 AmenitiesItemDirectory.HydroponicNutrientTablet：
            // FARMING_SUPPLIES、unitValue 5、NUTRIENT_TABLET 标签，成分是 mineral 15ml，
            // 可研磨 + 可溶解（DissolveInto 那条路）。
            //
            // 它补的是水培最要命的一段闭环：种子每步都在吸矿，而在此之前**没有任何办法往水里加矿**——
            // 玩家只能眼睁睁看着浓度掉到下限、健康一格一格掉。原版靠这片药，
            // 我们照搬：拖到装水的容器上，15ml 矿物溶进去（装不下就挤掉等量的水）。
            //
            // 15ml 这个数是原版的，跟"一瓶 750ml 水"配在一起正好是 2%（万分比 200），
            // 落在填充草 [0,200] / 营养果 [50,250] 的窗口里。别随手调大，
            // 加多了会直接把水变"矿物过量"，那是另一种掉血。
            list.Add(new ItemDefinition("nutrient_tablet", "水培营养片", new[] { "1" }, "营养片_16x16")
            {
                chemicalRole = ChemicalRole.Product,
                description = "一片能溶进水的矿物盐。拖到装水的容器上，水里就多 15ml 矿物。水培的庄稼靠它吃饭。",
                flavorText = "铝箔里剩最后两片，边角被压成了粉。",
                unitBaseValue = 5,
                tint = new Color32(206, 210, 178, 255),
                typeTags = new[] { "FARMING_SUPPLIES" },
                traits = new List<ItemTrait>
                {
                    new ChemicalTrait
                    {
                        weightGrams = 2f,
                        blendable = true,
                        soluble = true,
                        composition = new List<LiquidAmount>
                        {
                            new LiquidAmount("mineral", 15000),
                        },
                    },
                },
            });
        }

        /// <summary>
        /// 7 种种子。id/displayName/产物/价格全部照 <see cref="PlantTable"/>，一字不改 ——
        /// 种子定义和水培机收料判据靠 defId 对齐（见 MachineJobs.AcceptsSeedSlot），
        /// 这里写错一个字符，那颗种子就会变成"拖不进机器"的死物。
        ///
        /// 自动挂 GrowthState 的逻辑在 <see cref="ItemDefinition.Create"/>，判据同样是
        /// PlantTable.Get(id) != null —— 所以加一种作物只要改 PlantTable 一行 + 这里一行。
        /// 形状统一 1×1、无 sprite（色块占位），正式美术进资产后再补。
        ///
        /// **咖啡豆不在这个循环里生成**：它的 id 同时是作物 id 和产物 id，
        /// 定义已经由 <see cref="AddHarvestProducts"/> 建好了（带成分、能研磨）。
        /// 这里再生成一条会让 ItemDirectory.Load 直接抛 id 重复 —— 那是刻意的设计，
        /// 但"故意复制一份"显然不是。它会自动带上种子身份，因为 Create 按 PlantTable 挂 GrowthState。
        /// </summary>
        private static void AddSeeds(List<ItemDefinition> list)
        {
            IReadOnlyList<PlantDef> plants = PlantTable.All;
            for (int i = 0; i < plants.Count; i++)
            {
                PlantDef p = plants[i];
                if (p.id == CoffeeBeanId) continue;   // 见上：由 AddHarvestProducts 建

                list.Add(new ItemDefinition(p.id, p.displayName + "种子", new[] { "1" }, SeedSprite(p.id))
                {
                    chemicalRole = ChemicalRole.None,
                    // 数量写"基础"：实际产量 = 基础 × 基因乘数（丰产/歉收），
                    // 直接写"产出 ×5"会让带丰产的种子当场对不上号。
                    description = "可种进水培机。基础产出 " + p.harvestItemId + " ×" + p.harvestQuantity
                                + "（实际数量随基因浮动）"
                                + (p.returnsSeeds ? "，收获时回种" : "") + "。",
                    unitBaseValue = 10,
                    // 种子袋的色相和产物色是一套（浅一档），摆在一起能看出"这是种子不是成品"。
                    tint = SeedTint(p.id),
                    typeTags = new[] { "SEED" },
                });
            }
        }

        /// <summary>
        /// 那个"id 既是作物又是产物"的特例。写成常量而不是两处硬编码字符串，
        /// 是因为它同时出现在 <see cref="AddHarvestProducts"/> 和 <see cref="AddSeeds"/> 里，
        /// 抄错一个字符就会得到"咖啡豆种子"和"咖啡豆"两件东西，而两者都查得到，
        /// 表现是水培收上来的豆子磨不出糊 —— 那种 bug 要查很久。
        /// </summary>
        private const string CoffeeBeanId = "coffee_bean";

        // ─────────── 占位配色（美术未到位前用色块区分） ───────────
        //
        // 渲染层规则（GameItemElement.ApplyCellAppearance）：没图标就用 tint 画格块。
        // 所以"没图"不是缺陷 —— 只要每件颜色不同，玩家在背包里就能一眼分清 7 种种子/产物。
        //
        // 约定：种子 = 浅色（偏白、饱和低），产物 = 同色系的深色（饱和高）。
        // 一对作物（如 dream_cap_seed / dream_cap）用同一色相，摆在一起能看出对应关系。

        private static Color32 SeedTint(string plantId)
        {
            switch (plantId)
            {
                case "nutrifruit_seed": return new Color32(196, 226, 150, 255); // 浅黄绿
                case "kotton_seed":     return new Color32(226, 222, 208, 255); // 米白
                case "dream_cap_seed":  return new Color32(206, 178, 224, 255); // 浅紫
                case "fillerweed_seed": return new Color32(178, 210, 196, 255); // 浅青绿
                case "hydroreed_seed":  return new Color32(168, 214, 226, 255); // 浅湖蓝
                case "bloomberry_seed": return new Color32(232, 176, 196, 255); // 浅粉
                default:                return new Color32(150, 190, 110, 255); // 兜底旧绿
            }
        }

        /// <summary>
        /// 产物的占位色。放在这里而不是 PlantDef 里，是因为颜色是<b>渲染</b>的事，
        /// 不该污染生长算法的数据定义；等美术进资产后，这些色块会被 sprite 顶掉。
        /// </summary>
        public static Color32 ProduceTint(string harvestItemId)
        {
            switch (harvestItemId)
            {
                case "nutrifruit":   return new Color32(150, 200, 84, 255);   // 黄绿
                case "kotton_fiber": return new Color32(238, 234, 222, 255);  // 棉白
                case "dream_cap":    return new Color32(158, 110, 198, 255);  // 紫菇
                case "coffee_bean":  return new Color32(110, 74, 52, 255);    // 咖啡棕（已有定义同色）
                case "fillerweed":   return new Color32(108, 168, 142, 255);  // 深青绿
                case "hydroreed":    return new Color32(92, 158, 184, 255);   // 湖蓝
                case "bloomberry":   return new Color32(200, 96, 132, 255);   // 莓红
                default:             return new Color32(150, 190, 110, 255);
            }
        }

        /// <summary>
        /// 产物的图。和 <see cref="ProduceTint"/> 一样，颜色和图标都是<b>渲染</b>的事，
        /// 放在这里而不是 PlantDef 里，免得污染生长算法的数据定义。
        /// 文件名对应 Assets/Art/Sprite 下的 png；尺寸跟着 shape 的格子数走（1x2 → 16x32，1x3 → 16x48）。
        /// 没列进来的（将来新加的作物）返回 null，渲染层自动回落成 <see cref="ProduceTint"/> 的色块。
        /// </summary>
        public static string ProduceSprite(string harvestItemId)
        {
            switch (harvestItemId)
            {
                case "nutrifruit":   return "营养果_g34_1_16x32";
                case "kotton_fiber": return "科顿纤维_g34_2_16x32";
                case "dream_cap":    return "蘑菇_g21_0_16x32";      // 原项目的图，现成可用
                case "coffee_bean":  return "咖啡豆_g34_6_16x16";
                case "fillerweed":   return "填充草_g34_3_16x32";
                case "hydroreed":    return "水苇_g34_4_16x48";
                case "bloomberry":   return "蓝莓花_g34_5_16x32";
                default:             return null;
            }
        }

        /// <summary>
        /// 种子的图。六种种子共用同一个袋型、只换颜色 —— 摆在一起一眼能看出"都是种子"，
        /// 靠袋子的色相区分是哪一种，色相和 <see cref="SeedTint"/> 是同一套（种子比产物浅一档）。
        /// </summary>
        public static string SeedSprite(string plantId)
        {
            switch (plantId)
            {
                case "nutrifruit_seed": return "营养果种子_g35_0_16x16";
                case "kotton_seed":     return "科顿棉种子_g35_1_16x16";
                case "dream_cap_seed":  return "梦帽菇种子_g35_2_16x16";
                case "coffee_bean":     return "咖啡豆_g34_6_16x16";   // 咖啡的"种子"就是豆，共用一张
                case "fillerweed_seed": return "填充草种子_g35_3_16x16";
                case "hydroreed_seed":  return "水苇种子_g35_4_16x16";
                case "bloomberry_seed": return "蓝莓花种子_g35_5_16x16";
                default:                return null;
            }
        }
    }
}
