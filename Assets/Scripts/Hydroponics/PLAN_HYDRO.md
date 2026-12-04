# 水培系统复刻方案（阶段一）

> 目标：把《Probably Stolen》的水培（Hydroponic）搬进《深空当铺》，
> 并**直接复用已完成的化学系统**做水质判定 —— 这是两个系统唯一的接缝，也是最大价值。

---

## 移植到新架构后的现状（2026-11-29）

> 下面正文写的是**阶段一最初实现**时的设计（旧 `InventoryItem` + `ChemicalContent` 字典）。
> 项目主体后来换成了 `GameItem` + `Trait/State/System` + `MachineKind` 机器系统，
> 水培已从旧孤岛**移植进新骨架**。算法与验收数字一个字没改，只换了数据通道：

| 旧（本文正文） | 新（当前代码） |
|---|---|
| `InventoryItem.chem`（`ChemicalContent` 字典） | 液体容器 `GameItem` + `LiquidContainerState.contents`（`List<LiquidAmount>`） |
| `TrayWaterQuality.Concentration(ChemicalContent, …)` | `TrayWaterQuality.Concentration(List<LiquidAmount>, …)`，底层走 `LiquidMix.AmountUl` |
| `GrowthEngine.Tick(HydroponicTray)` | `GrowthEngine.Tick(GameItem machine)`，槽位从 `MachineState` 读 |
| 直接改 `chem.parts` 扣水扣矿 | 走 `LiquidSystem.RemoveOf`（容量夹取 + 液面通知） |
| `HydroponicTray` 状态对象 | `MachineKind.Hydroponic` 机器 + `MachineState`（水槽复用 containerSlot，新增 seedSlot） |
| `InventoryItem.growth` 字段 | `GrowthState : ItemState`，挂种子 `GameItem` 的状态槽 |
| `HydroDemo` 造假数据 | `HydroDemo` 造真 `GameItem`（`ItemCatalogSeed` → `Create` → `MachineJobs` 槽位） |

新增/改动文件：
- `Machine/MachineTraits.cs` —— `MachineKind.Hydroponic` + `HydroponicMachineTrait`（processingSpeed）
- `MachineState.cs` —— `seedSlot` / `seed` / `harvested`
- `MachineJobs.cs` —— 种子槽收料、`BlockedReason`、`RunHydroponic` 周期分发
- `MachinePanel.cs` —— `BuildHydroponic`（水槽 / 种子 / 生长 / 控制 / 收获 五栏）
- `ItemCatalogSeed.cs` —— 水培机 + 7 种种子定义
- `ItemDirectory.cs` —— `Create` 时按 `PlantTable` 自动挂 `GrowthState`
- `SaveItemNode.cs` —— 种子生长状态摊平存读
- `LiquidSystem.cs` —— 补 `AmountUlOf` 查询
- 已删除 `HydroponicTray.cs`（职责并入 `MachineState`）

验收：`HydroDemo.RunAll()` 的四个场景数字与本文第五节完全一致（场景 1 实测 健康 7100 / 进度 28 / 水 9600 / 产物 8+种子 1）。

---

## 一、和化学系统的关系（先讲清楚）

水培**不新建水质数据**，水槽里的水就是一个带 `ChemicalContent` 的物品。
所有水质判定（矿物浓度、6 种污染物）都从 `ChemicalContent.parts` 里读：

```
矿物浓度(万分比) = mineral 微升数 × 10000 / water 微升数
```

这就是参考游戏 `WaterHelper.GetContaminantPercentage` 的原式。
**注意口径：不是百分比，是万分比。** `mineral 150` = 浓度 1.5%，不是 150%。

这条衔接意味着：玩家往水槽里倒什么水，水培就长成什么样，不需要额外写"水质"系统。

---

## 二、数据模型（四层）

### 1. 植株定义 `PlantDef`（静态数据，7 种）

对应参考游戏 `PlantDefinition`。字段：

| 字段 | 类型 | 含义 |
|---|---|---|
| `id` | string | 如 `dream_cap_seed` |
| `displayName` | string | 中文名 |
| `harvestItemId` | string | 成熟后产出的液体/物品 id |
| `requiredProgress` | int | 需要积累的进度点 |
| `harvestQuantity` | int | 一次收获产出量 |
| `nutrimentLevel` | int | 理想矿物浓度（万分比） |
| `nutrimentRange` | int | 可容忍偏差 |
| `mineralUseRate` | int | 每生长步消耗矿物的量 |
| `waterUseRate` | int | 每周期消耗水量（**ml**，原版 `.Water(ml)` 同量纲；换 µl 在 `WaterUsePerCycle` 里做） |
| `contaminantEffect` | double | 污染伤害倍率（0 = 完全免疫） |
| `refruitProgress` | int | 多年生作物复果所需进度（0 = 一年生） |
| `returnsSeeds` | bool | 收获是否掉种子 |
| `producesDurableGoods` | bool | 产物是否耐用品 |
| `isPerennial` | bool | 是否多年生（由 refruitProgress > 0 推出） |

### 2. 植株表 `PlantTable`（静态，7 条数据，见附录 A）

### 3. 生长状态 `GrowthState`（挂在种子物品上）

对应参考游戏的 `GROWING_TAG` + `GROWING_PROGRESS` + `PLANT_HEALTH_INT` 等一堆 tag。
我们用独立对象，不污染物品：

```csharp
public sealed class GrowthState
{
    public string plantId;
    public int progress;           // 当前进度 0..requiredProgress
    public int requiredProgress;
    public int health;             // 0..10000（显示时 /100，即 0..100%）
    public bool growing;
    public bool perennialEstablished;   // 多年生是否已过首轮
    public const int HealthScale = 100; // 满血 = 100*100 = 10000
}
```

### 4. 水培槽 `HydroponicTray`（设备状态）

```csharp
public sealed class HydroponicTray
{
    public InventoryItem waterItem;   // 带 chem 的水容器（可为 null）
    public InventoryItem seedItem;    // 种子 + 其 GrowthState
    public int processingSpeed = 8;   // 每周期推进的进度点数（对应 BASE_PROCESSING_SPEED）
    public List<string> harvested;    // 已收获产物 id（输出格用列表简化）
    public bool powered = true;       // 阶段一先不做电力，默认为 true
}
```

**种子物品怎么挂 GrowthState**：跟化学一样，给 `InventoryItem` 加一个可选字段
`public GrowthState growth;`（`null` = 不是种子）。这是唯一一处对现有文件的改动。

---

## 三、生长引擎 `GrowthEngine`

参考游戏的循环（`MachineHydroponic.GrowOneCycle` → `HydroponicHelper.ContinueGrowing`）：

```
每周期:
  for (i = 0; i < processingSpeed; i++) {
      营养判定 -- 每步一次
      污染判定 -- 每步一次
  }
  扣水     -- 每周期一次（不是每步！）
  progress += processingSpeed（封顶 requiredProgress）
  若 progress 满 -> 收获
```

**这三级粒度必须分清楚**：速度 8 意味着每周期跑 8 次伤害结算，但只扣 1 次水、只加 1 次进度。

**引擎不变，攒周期的人换了**（2026-12-02）：上面这套循环一个字没改，改的是"谁决定跑几圈"。
以前 `MachineJobs.Tick` 按 `cycleSeconds` 一帧帧攒进度，面板上挂一根"运行中 43%"的条；
现在 `TryStart` 直接调 `RunHydroponicToResult`，一口气结到跑不动为止 ——
停在**熟 / 没水 / 没电 / 产出格满**，任一条件由 `BlockedReason` 给出，那句话本来就要显示在面板上。
所以每周期扣水、扣电、缺水掉血这些成本一分没少，只是不再摊在玩家眼前那几分钟里。
`Tick` 里仍留着一条水培分支，专门收老存档里 `running = true` 的半截生长。

### 判定一：营养 `NutrimentCheck`
条件：`plantDef != null` 且水槽有 mineral
```
low  = nutrimentLevel - nutrimentRange
high = nutrimentLevel + nutrimentRange
浓度 = mineral × 10000 / water      // 万分比，water<=0 时返回 1000000
if (浓度 < low)  health -= 100
else if (浓度 > high) health -= 50
// 然后无论如何都消耗矿物：
mineral -= min(mineral, mineralUseRate)
```
参考：`HydroponicHelper.HandleNutriment`

### 判定二：污染 `ContaminantCheck`
对 6 种污染物各算一次：`heavy_metal`、`chemical_contaminant`、`microbe`、`organic_waste`、`acid`、`base`
```
浓度 = 该污染物 × 10000 / water
num = min(1000000, round(浓度 × sensitivity))     // sensitivity 阶段一固定 1.0
查表得基础伤害：
    num <= 10   -> 0
    10 < n <= 15 -> 15
    15 < n <= 20 -> 20
    20 < n <= 25 -> 30
    25 < n <= 30 -> 40
    30 < n <= 40 -> 60
    40 < n <= 60 -> 80
    60 < n <= 100 -> 160
    100 < n <= 200 -> 320
    n > 200      -> 640
health -= 基础伤害 × contaminantEffect
```
参考：`HydroponicHelper.HandleContaminant` / `ApplyContaminantEffect`

### 判定三：水耗 `ConsumeWater`
```
waterItem.chem.Set("water", water - waterUseRate)
```
参考：`MachineHydroponic.HandleWaterConsumption`

### 收获 `Harvest`
- 进度满 → 产出 `harvestQuantity` 份 `harvestItemId`
- 若 `returnsSeeds` → 额外产出 1 份自身种子
- 若 `isPerennial` → 不清零重置，改为开启下一轮结果周期（`refruitProgress`），`perennialEstablished = true`
- 否则 → 本次结束，`growing = false`
参考：`PlantHarvest.DefaultHarvest` / `HydroponicHelper.FinishGrowing`

### 健康归零 `HealthDeath`
`health <= 0` → 植株死亡，进度清零、`growing = false`、不产出。
（参考游戏里没找到明确的死亡处理入口，这是**推断的最小补全**，标注在此。）

---

## 四、文件清单

```
Assets/Scripts/Hydroponics/
  PLAN_HYDRO.md              <- 本文件
  PlantDef.cs                <- 植株定义
  PlantTable.cs              <- 7 种作物静态表（附录 A）
  GrowthState.cs             <- 生长状态
  HydroponicTray.cs          <- 水培槽（水/种子/速度/产出）
  GrowthEngine.cs            <- 生长引擎（三级粒度循环）
  TrayWaterQuality.cs        <- 水质判定（矿物浓度 / 污染物查表）
  HydroDemo.cs               <- 可跑演示（纯 C#）
```

改动唯一一处：`InventoryItem.cs` 加 `public GrowthState growth;`。

---

## 五、验收标准

`HydroDemo.RunAll()` 要跑出三段，数值可核对。

**先说清楚 dream_cap 的营养窗口**：level 250 / range 75 → 理想区 `[175, 325]`。
浓度 = `mineral × 10000 / water`。水 10000、mineral 250 时浓度 = 250，正好在窗口正中。
但每生长步要耗 `mineralUseRate = 30` 矿物，**矿会一路被吃光**——这是真实机制（想稳产就得用高矿水或加模块）。

**场景 1 · 慢死但能熟**：dream_cap 种子，水 10000µL + mineral 250，速度 8。
- 前 3 步浓度分别是 250/220/190，都在窗口内，不扣血
- 第 4 步降到 160 < 175，开始每步扣 100 健康
- 4 个周期共 32 步，其中 29 步扣血 → 健康 `10000 - 2900 = 7100`（71%）
- 进度 ≥ 28 达成熟 → 产出 8 份 `dream_cap` + 1 份种子
- 水：每周期扣 **100ml**（=100000µl），所以水槽是"按升算"的 —— 一株填充草一个周期就要 450ml
- **预期：能收获，但健康掉到约 71%，证明"营养机制真的在跑"**

**场景 2 · 缺养（初稿推演错误，已修正）**：同种子，水 10000 但 mineral = 0，速度 8。
- 每步浓度 0 < 175 → 每步扣 100
- **但 dream_cap 只需 28 进度，速度 8 时第 4 周期（32 步）就成熟了**
- 32 步 × 100 = 3200 → 健康 `10000 - 3200 = 6800`，仍然活着，照常收获
- **真实结论：缺养不会绝收，只是把健康磨掉。要验证真正的枯死路径，必须用超长进度的夹具**

> 这是我初稿的推演漏洞：写"100 步枯死"时忘了"28 进度 4 周期就熟"。
> 实际所有 7 种作物进度都 ≤ 32，速度 8 下最多 4 周期，**永远比枯死先熟**。

**场景 2b · 枯死路径（隔离夹具）**：同样缺养，但把运行时 `requiredProgress` 临时设为 1000（不动作物表）。
- 健康在约 100 步归零，第 13 周期末跌破 0，第 14 周期开头判定死亡
- 进度清零、growing=false、**零产出**

**场景 3 · 污染致死**：水 10000 + mineral 250 + heavy_metal 500（浓度 = 500×10000/10000 = 500）。
- 查表：500 落在 `200 < n` 段 → 每步 640 × contaminantEffect(1.01) = 646
- 第 1 周期：8×646(污染) + 5×100(缺养) = 5668 → 健康 4332
- 第 2 周期：约 5968 → 健康 -1636
- 第 3 周期开头判定死亡，**零产出**
- **预期：比场景 1 早得多就死，一条产物都没有**

## 补充：健康到底影响什么（实测发现）

`HydroponicHelper.GetHarvestCount` 只用 `baseHarvestQuantity + 模块品质加成`，**完全不读 health**。
所以健康值是"生死开关"，不是"产量系数"：血在就照常收获，血光就整株没。
想做出"半死不活导致减产"的效果，需要在阶段二的 `onHarvest` 回调里自己加。

---

## 六、后续阶段

- ~~电力与进度条 UI~~ —— 已做：电池按"格"记（一块 8 格），`MachineTrait.powerPerCycle` 决定要不要电池槽
- ~~多年生复果完整循环~~ —— 已做：`GrowthEngine.Harvest` 里 `def.isPerennial` 退回
  `requiredProgress - refruitProgress`（按比例缩，见 `RefruitProgress`）
- ~~基因/特性系统~~ —— 阶段一、阶段二都已完成，见下
- ~~DNA 操作台~~ —— 已做：`MachineKind.DnaManipulator` + 写入/抽离两条流程 + 五栏面板
- 模块加成（`ApplyBonusModuleYield`）—— 我们没有模块系统，暂不适用

### 基因系统做到哪儿了

**阶段一（已完成）**
- `PlantTrait` / `PlantTraitRegistry` / `PlantTraitList` / `PlantGenetics`
- 13 条特性：速生/迟生、丰产/歉收、耐旱/费水、强韧/娇弱、多籽/少籽、简基因组/繁基因组、多年生
- 特性存在 `GrowthState.traits`（id + 等级），存档跟进（`SaveItemNode.growthTraitIds`）
- 结算全部改走 `PlantGenetics`：进度（除法）、产量、水耗、污染敏感度
- 回种继承父代全部等级（**克隆，不是随机变异** —— 原版就是这样）
- 作物天生特性照搬 `PlantList.Register`（见 `PlantTable`）
- 作物外观按 plantId 取图（`Resources/HydroponicCrop_{plantId}`，缺失回落通用图）

**阶段二（已完成）：DNA 操作台**

原版 `MachineDnaManipulator`（ps_decomp，710 行）搬过来，逐条对照过：

| 环节 | 原版 | 这里 |
|---|---|---|
| 耗时 | `20 + 4×有效复杂度` 周期 | **砍掉**：按一次就结算，不进 running（这台操作不接壤任何系统，留着周期只是让人等） |
| 成功率 | `clamp(95 - 5×复杂度 + 模块加成, 5, 100)` | `SuccessChance`，品质模组加成按比例 2 折半 |
| 发热 | `2 + |特性复杂度|`，**成败都加** | `PlantGenetics.AddHeat`，同式 |
| 写入 | `ApplyTrait` 加 `diskRank` 级，夹 `maxRank` | `ApplyRank` |
| 抽离 | 掉一级；没稳定器则**种子销毁** | `RemoveRank`；稳定器内建为 true |
| 磁盘次数 | 抽天生特性给"当前级数"次，否则 1 次 | `ExtractionUses`，同判据 |
| 扣次数 | **只有成功才扣**，用完销毁 | `DnaDisk.SpendUse` |
| 复杂度 | `Σ 复杂度×(当前级−天生级) + 基因组偏移` | `GetComplexity`，同式 |

配套落地的东西：
- `MachineKind.DnaManipulator = 5`、`DnaMachineTrait`（`hasStabilizer`）
- `MachineState`：`diskSlot` / `diskOutputSlot` / `dnaOperation` / `dnaTraitId` /
  `dnaSuccessChance` / `dnaPickTraitId`（没有周期字段了）
- `MachineJobs.PlanDna`（判定与内容一次算清）、`TryStart` 里的一次性分支、`RunDna`、
  `FinishDnaApply`、`FinishDnaExtract`
- `DnaDisk` / `DnaDiskTrait` / `DnaDiskState`：一块盘就是"特性 id + 等级 + 剩余次数"
- 面板五栏：种子 / 写入盘 / 抽取盘 / 计划 / 控制。计划栏显示这次要做什么、成功率、
  以及上一次的结果（成功失败都说话，不然"改了没改"看不出来）；控制栏是「执行」+ 无进度条

**三处刻意的偏离**（不是漏搬）：
1. **不吃电、也没有耗时**。原版每周期取电，一次操作要 20+ 周期；我们按一次就结算，
   连周期这个概念都没有了（`powerPerCycle = 0`，不长电池槽）。等电网系统落地再看要不要给它接电。
2. **稳定器归模组**。原版没插稳定器模块时，抽离会直接销毁种子。`hasStabilizer` 默认 false
   回归原版，稳定器是 `ModuleEffect.Stabilizer` 模组，DNA 关的配货单里配了一块；
   `hasStabilizer = true` 留作"出厂自带"的兼容开关。
3. **抽取目标可选**。原版靠"精度模块"指定抽哪条，我们把它做成面板上的"换一个"按钮
   （`MachineState.dnaPickTraitId`），但**能力仍归精度模组**：没插模组就退回随机。

**性能模组对操作台不换作用**：常规做法是"工作量 ÷ 每周期推进量 = 要跑几周期"，性能轴在
那条路上才有落点；这台机器没有周期结算，速度轴空着是正常状态，不另找用途（比如压发热）。
品质轴照常进成功率。

**还没有的东西**：正/负特性过滤器（原版两个模块）、模块品质加成、多台机器共享一块盘。
等模块系统落地一起补。完整清单见第七节。

---

## 七、现在的水培还差什么

2026-12-01 按代码现状盘了一遍，分三类。**"差"不等于"该做"** —— 每一项后面都写了它卡在哪儿。

### A. 断了闭环的（玩家会撞上，优先级最高）

| 缺口 | 现状 | 卡在哪 |
|---|---|---|
| DNA 操作台没有任何说明 | 手册（`GuideBook`）只有化学三章，水培和基因一行字都没有 | 面板能自解释"放什么、按什么"，但"改性会发热、热了更难改"这件事没地方读。目前靠关卡配货单的难度差分暗示 |
| 生长面板不显示热量 | 机器面板的"生长"栏只写特性和回种份数（`MachinePanel.cs:637-646`）。**背包 tooltip 已经补上**（见下） | `GrowthState.geneticHeat` 是真在用的（复杂度 = 裸复杂度 + 热量）。机器面板里仍然看不到，改过基因的种子丢进水培机之后，那一栏和没改过的一模一样 |
| 抽离会悄悄掉级 | `RemoveRank` 一次掉一级，面板不预告 | 面板"计划"栏写的是"抽取 XX"，没写"抽完这粒种子会少一级"。玩家拿一盘强韧 III 换来的是一粒变成强韧 II 的种子 |

### A-2. 已经补上的一段：背包 tooltip（`SeedSection` / `DiskSection`）

遗传系统落地后，两粒同 id 的种子可以完全不同 —— 一株天生四条，一株被抽过两级、写了脏东西、
还热着。在补这两段之前，它们在背包里**长得一模一样，连 tooltip 都一字不差**。

```
填充草种子
[种子]

特性  速生 II · 丰产 II · 费水 III · 强韧 III · 简基因组 II
      简基因组 只能天生带有：抽不出，也写不进
生长  进度 0/8　产量 5　水 451/周期　回种 ×1
基因  已改造　复杂度 -6　改造 20 周期 / 95%（其中发热 +5）
```

三行各回答一个问题：**带了什么**（正绿 / 负红 / 锁定灰）、**会长成什么样**（进度、产量、
水耗、回种）、**好不好改**（复杂度、周期、成功率）。

「隐形的基因」说的是 `simple_genome` / `complex_genome` 这两条：它们不动任何数值，
只改编辑难度，所以不出现在任何一条属性里 —— 但"为什么这颗改一次要 52 个周期"的答案就在这儿。
所以它们照常列进特性行（灰色），再单独补一句"抽不出、也写不进"。

磁盘同理：空白盘和写着「强韧 III　3 次」的盘是同一件物品（同一个 defId，只换图），
不写内容就只能靠认六张图 —— 而那六张里有一半长得很像。

### A-3. 已经补上的一段：水质判读（`WaterPurity` / 读数单 / 种子 tooltip）

检测这一层本来有个怪现象：**仪器能读，但没人替玩家判断**。
读数单列得出 `mineral 250 µl · 2.5%`，可它不说这算好水还是脏水；
种子身上写着它要「浓度 150±100」，可界面上一个字没有。
玩家只能拿两个不同单位的数自己做除法，然后看着健康百分比一路掉。

补了三处，都不改规则，只把已有的数翻译成人话：

| 位置 | 补了什么 | 依据 |
|---|---|---|
| `WaterPurity`（新文件） | 纯度 0–10000 + 六档命名 | 原版 `WaterHelper.GetWaterPurity` = 水 ÷ **总体积** × 10000；六档阈值 `{9990, 9900, 9800, 9600, 9000, 3500}`、档名与区间文案全部照抄 `WaterFeatureHelper` |
| 读数单 `AnalysisWindow` | 「共 12 ml」下面多一行 `水质　基础水 98.50%（98%–99%）` | 一个词替掉整张成分表 |
| 种子 tooltip `SeedSection` | 多一行 `水质　矿 0%–2%　免疫污染` | `PlantDef.nutrimentLevel/range` + `contaminantEffect × ContaminantSensitivity` |

两个口径的坑，写在这里免得下次踩：

- **纯度的分母是总体积，浓度的分母是水量。** 不是笔误：浓度问"水里溶了多少"，
  纯度问"这瓶东西里有几成是水"。水被抽干时一个爆表、一个归零，方向正好相反。
- **tooltip 里的矿物窗口用百分比，不用万分比。** 规则内部是万分比（`浓度 250`），
  但读数单的占比列是百分比（`mineral 2.5%`）。玩家没法拿两种口径的数比大小，
  所以界面层统一翻成百分比：`矿 0%–2%` 对上 `mineral 2.5%`，一眼就懂。

还有一处**没有做、但要记住**的：配货单三个关都给 `水 10000 + 矿物 250`（浓度 250），
而矿物是**每步**扣的 —— 科顿棉 `mineralUseRate = 75`，4 步就见底，一整株要 2400。
见底后每步 −100 血，整株掉两三成，而玩家完全不知道为什么。
关口里唯一能补矿的东西是梦帽菇（研磨成糊再倒进去），没有任何提示。
这是**配货单的数值问题**，不是检测问题；等 tuning 时一起处理，别在工具层打补丁。

### A-4. 已经补上的一段：健康归因（`GrowthDamage`）

A-3 之后还剩最后一个说不清的地方：面板上的健康百分比在掉，但**为什么掉**没有出处。
缺水、缺矿、水里长了微生物 —— 三种情况面板长得一模一样，玩家唯一的对策是倒掉换水，
既贵又可能白换。

补法是不改任何规则，只记账：伤害照旧照原版算，算完顺手记一笔它从哪来。

```
梦帽菇 进度 8/28，健康 92.4%
本周期 −3360：微生物 2584 · 缺矿 800
```

- **9 个桶**：缺水 / 缺矿 / 矿过量 / 六种污染物。定长数组不分配 —— 每周期要写 8 次 × 9 格，
  用字典会在花期里持续给 GC 添垃圾。
- **空桶不列、只列前三、按伤害从大到小**：玩家只来得及处理第一个。
- **只在"正在长、且真的掉了血"时显示**。健康的植株不需要每个周期被告知一次"你没掉血"——
  那行字一出现就意味着有事要处理。

**一处刻意的合并（只改标签，不改数值）**：水被抽干时，浓度会算成爆表，
于是"矿过量 −50 + 六种污染物全按最高档"一起砸下来（一周期约 31408 点，必死）。
数值上这是对的、原版就这样，但显示成"-50 矿过量 + 3840 污染"纯属误导 ——
玩家该做的是**加水**，不是去稀释矿物。所以旱情下所有伤害都并进"缺水"一桶。

**不进存档**：`cycleDamage` 是诊断信息，读档后为 null，`GrowthDamage` 那边懒建。
面板取 `Total(null)` 得 0，安全。

### B. 有数据没效果的（做了也看不出变化，得等下游系统）

- **特性里躺着的 6 条**：`purifying` / `polluting`（水质净化）只差最后一步 ——
  `LiquidSystem.RemoveOf` / 加液两条路早就有了（见 `ConsumeWater` / `NutrimentCheck`），
  缺的是 `Pollute` / `Purify` 这两个换算本身和它们的挂点（重构后的 `GrowthEngine`
  没有 `onGrowTick` 钩子）。**这一条已经从"等下游系统"变成"只等实现"**；
  `dense`（产物更耐久）需要收获物按特性调 `Durability.Max`；`edible` / `nutritious` /
  `delicious` 那一票需要卡路里和售价系统。理由逐条写在 `PlantTraitList` 的类注释里。
- **原版的 26 条只收了 13 条**，剩下的都在这条线上。
- **化学灌注**：咖啡原版靠 `production_caffeine` 那一组立命，我们没接，所以它天生一条特性都没有
  （副作用倒是正好：它成了"写入靶子"）。

### C. 没做的（属于新系统，不属于"补完"）

- **正/负特性过滤器**（原版两个模块）—— 空白盘现在靠面板上的"换一个"按钮循环选目标
  （随机 → 第 1 条 → 第 2 条 …），等于手动过滤。原版是插模块自动只抽正面/只抽负面
- **模块品质加成** —— 没有模块系统
- **多台机器共享一块盘** —— 盘是物品实例，同一时刻只在一个槽里
- **作物分阶段外观** —— `Resources/HydroponicCrop_{plantId}` 一种作物一张图，
  发芽/成熟不换样子。原版是按成长阶段切图的
- **电力**：操作台按插电处理（`powerPerCycle = 0`），等电网落地
- **三张磁盘图永远点不亮**（`DnaDisk.IconNameOf` 的死路）：
  「已写」要 `traitId` 有值但特性表查不到（只有手改存档才会）；「特殊」要 complexity == 0，
  而全表只有简/繁基因组是 0，那两条 `locked`，抽不出也写不进；「化学」对应原版那 5 条
  灌注特性，没搬进来。三张图留着，等对应系统落地就有主了 —— 现在重新定义"特殊"这张
  会更好（比如按 `IsNegative` 之外的正负中三分），但那是改图集的语义，得先问美术

### 附：DNA 编辑的两关（同一场景，只换配货单）

**15 · 基因工坊**（`HydroponicPreset_DnaLab.asset`）—— 正特性线。
种子按改造难度挑，一关里同时给出"随便改"和"贵到记牢"两端：

| 种子 | 基因组 | 复杂度 | 首改周期 / 成功率 |
|---|---|---|---|
| 填充草 | 简 II | −8 | 20 / 95% |
| 咖啡 | 无 | 0 | 20 / 95% |
| 水苇 | 无 | 0 | 20 / 95% |
| 营养果 | 繁 II | +8 | 52 / 55% |

**16 · 基因工坊 · 劣株**（`HydroponicPreset_DnaNegative.asset`）—— 负特性线。
第一关的填充草一条 negative 都没有，所以六张磁盘图里的「负面」那张在第一关根本出不来：

| 种子 | 天生特性 | 看点 |
|---|---|---|
| 科顿棉 | 丰产 III / 费水 II / 娇弱 II / 迟生 I | 四条里三条是 negative，抽出来是「负面」盘 |
| 蓝莓 | 多年生 I | 复杂度 +5，全表最高的正特性 |
| 营养果 | 繁基因组 II | +8 → 52 周期 / 55% |
| 咖啡 | 无 | 空靶子，专门用来接脏东西 |

顺带能摸到一个反直觉的机制：往咖啡里塞两条娇弱，复杂度变成 **−4**，
下次操作被 `max(0, …)` 夹回 0 —— 还是 20 周期 / 95%。
也就是说**改脏不增加编辑难度**，代价只在产量和用水上。这不是漏算，原版就这么写。

`pstest` 里这些数字是钉死的（`CheckDnaCost` + 负复杂度那两条），改了特性表会当场红。

---

## 附录 A：7 种作物数据（逐字照抄 PlantList.Register）

| id | 名称 | 产物 | 进度 | 产量 | 营养(level/range/use) | 污染倍率 | 水/周期 | 特性 |
|---|---|---|---|---|---|---|---|---|
| nutrifruit_seed | 营养果 | nutrifruit | 23 | 5 | 150/100/50 | 1.0 | 100 | 回种, 多年生无 |
| kotton_seed | 科顿棉 | kotton_fiber | 32 | 9 | 350/150/75 | 1.26 | 176 | 回种 |
| dream_cap_seed | 梦帽菇 | dream_cap | 28 | 8 | 250/75/30 | 1.01 | 100 | 回种 |
| coffee_bean | 咖啡 | coffee_bean | 21 | 8 | 250/75/30 | 1.01 | 100 | — |
| fillerweed_seed | 填充草 | fillerweed | 11 | 4 | 100/100/75 | 0.0 | 287 | 回种 |
| hydroreed_seed | 水苇 | hydroreed | 18 | 0 | 100/100/25 | 0.0 | 20 | 回种, 耐用品 |
| bloomberry_seed | 蓝莓花 | bloomberry | 18 | 8 | 200/75/50 | 1.25 | 100 | 多年生(refruit 10) |

> 注：waterUseRate 在参考游戏里构造函数默认 100，只有显式 `.Water(n)` 的才覆盖。
> **单位是 ml**（原版 `WaterHelper.RemoveMl` 会再乘 1000）：100 = 每周期 100ml。
> 曾经按 µl 读，结果整株只喝掉几毫升，"耗水"这条玩法等于不存在（2026-12-02 修的）。
> `coffee_bean` 和 `bloomberry_seed` 没调 `.Water()`，所以是默认 100。
