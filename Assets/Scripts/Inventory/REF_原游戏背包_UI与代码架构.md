# 原游戏背包：UI 与代码架构（参考整理）

来源：《Probably Stolen》（`D:\XD15458\Probably Stolen`）`Assembly-CSharp.dll` 反编译。
本文所有结论都来自实际代码，凡是从代码推断而未经运行验证的，标注 **(推论)**。
反编译中间产物在 `C:\Users\A\AppData\Local\Temp\ps_decomp\`。

---

## 0. 一句话

**它没有格子数组。** 背包只持有一个 `List<GameItem>`；每个物品自带一张 `GridShape`（像素位图 + 偏移 + 朝向 + 翻转），
放置合法性的判定是"两张位图做位运算"，UI 侧则是"一棵整数像素布局的 RectTransform 树 + 射线反查"。

我们之前做的 `int[,]` 二维数组方案，和它是两条路：数组是"地图告诉你哪里有东西"，它是"东西告诉你它占哪里"。

---

## 1. 全景：三层

```
┌──────────────────────────── 交互层 ────────────────────────────┐
│ ItemMouseDragHandler   拖放状态机（StartDrag / Drag / EndDrag）  │
│ ItemQuickTransferHandler  双击 / 快捷键快速转移                  │
│ ItemMouseHandler / ItemTooltipHandler  悬停、点击、tooltip       │
└───────────────────────────────┬────────────────────────────────┘
                                │  只调判定 + 提交，不碰渲染树
┌───────────────────────────────▼────────────────────────────────┐
│ 数据层  GameInventory（抽象）                                    │
│   ├ GameGridInventory          自由摆放网格（矩形/异形）         │
│   ├ GameGridScrollableInventory 带滚动条的网格（可 alwaysStack） │
│   └ GameSlotInventory          固定格位（装备栏、快捷键栏）      │
│                                                                 │
│   GameItem（抽象）── 持有 GridShape + TagSystem 状态 + unitCount │
│   SlotMarker  ── 「落点票」：可转移数量 + 提交方法               │
└───────────────────────────────┬────────────────────────────────┘
                                │  每个数据对象持有一个渲染节点引用
┌───────────────────────────────▼────────────────────────────────┐
│ 渲染层  RenderHandler（全局服务）                                │
│   TreeNodeRender   一个 UGUI 节点，实现 15 个指针接口            │
│   PixelElement     整数像素布局协议（X/Y/W/H 全是 int）         │
│   纯色 Sprite 调色板（whiteSquare / fill / redBorder…）          │
└─────────────────────────────────────────────────────────────────┘
```

关键点：数据层和渲染层是**双向弱绑定**——数据对象持有 `TreeNodeRender handler`，渲染节点持有 `PixelElement element`。
射线命中节点后顺着 `element` 反查数据对象，不靠名字、不靠索引。

---

## 2. 数据层

### 2.1 类继承

```csharp
public abstract class GameInventory : GameInventoryFunc, GraphNodeStorage
public class GameGridInventory : GameInventory, PixelElement
public class GameGridScrollableInventory : GameInventory, PixelElement
public class GameSlotInventory : GameInventory, PixelElement, TooltipListener
public abstract class GameItem : GameItemFunc, GraphNodeStorage, DirectoryEntry, CombatAbility
```

三个信息：

1. `GameInventoryFunc : TagSystem` —— 背包**同时是一个 Tag 字典**（可挂任意状态）。
2. 继承 `GraphNodeStorage` —— 背包是图节点，**可以嵌套**（背包里放箱子，箱子里再放背包）。
3. 同时实现 `PixelElement` —— **背包自己就是渲染元素**，不是"数据 + 一个 UI 面板"，而是同一个对象两副面孔。

### 2.2 `GameInventory` 抽象接口（放的什么、谁来决定）

| 方法 | 作用 | 谁实现 |
|---|---|---|
| `TryInventorySlot(item, requestedNum, itemCenter, tempShape, state)` | **纯查询**：能不能放、放几个、放哪 | 各子类 |
| `CheckInventorySlotStillValid` | 变换后原地是否还合法 | 各子类 |
| `UncheckedAccept(item)` / `Expel(item)` | 真正写入 / 取出 | 各子类 |
| `HighlightSlot(slot, color, doReplace)` | 返回一批需要染色的渲染节点 | 各子类 |
| `ClearHighlight` | 清染色 | 各子类 |
| `IsAdjacent(slotA, slotB)` | 两个落点是否相邻（相邻才能合并） | 各子类 |
| `Validate()` | 重算尺寸、重建背景、递归子物品 | 各子类 |
| `LockInv / UnlockInv` | 整体禁止插入/取出 | 基类 |

**判定与提交严格分离**：`TryInventorySlot` 无副作用，只生成 `SlotMarker`；真正改数据的是 `SlotMarker.TryAcceptOnce()`。
这条是整套代码里最重要的一条纪律——拖放过程中每帧都在问"能不能放"，绝不能顺手改数据。

### 2.3 `GameInventoryFunc`：规则外置

基类上挂了 **33 个**委托钩子（实测计数），全是 `Func<...>` / `Action<...>`：

```csharp
mayInventoryAddItemFunc / mayInventoryRemoveItemFunc
maxSlotAddItemFunc / maxSlotRemoveItemFunc / maxSlotAmountItemFunc / minSlotAmountItemFunc
onSlotAddItemFunc / onSlotAddItemEndFunc / onSlotAddItemLateFunc     // 三阶段回调
onSlotRemoveItemFunc / onSlotRemoveItemEndFunc / onSlotRemoveItemLateFunc
slotPriorityFunc / slotSearchPassthroughForItemFunc
parentItemShapeModifierForItemFunc / parentItemSpriteModifierForItemFunc / parentItemStateModifierForItemFunc
maySlotItemTargetItemFunc / canSlotItemTargetItemFunc / onSlotItemTargetItemFunc   // 物品→物品
mayItemTargetSlotItemFunc / canItemTargetSlotItemFunc / onItemTargetSlotItemFunc   // 物品→格位
mayActivateSlotItemFunc / mayToggleSlotItemFunc  ...
```

意义：**背包本身不知道"能不能放"**。规则由外部注入——商店货架禁止拿取、任务物品禁止丢弃、
某个容器只收液体，都是在装配时给 `mayInventoryAddItemFunc` 换个委托，不改背包子类。

副作用：这一层很容易变成"谁都能改行为、谁都找不到规则在哪"。原项目靠构造背包的那几个 Helper 集中注入来兜住。

### 2.4 `SlotMarker`：落点票

```csharp
public class SlotMarker {
    public GameItem item;            // 要放的物品
    public GameInventory inventory;  // 目标容器
    public GridShape itemGridShape;  // 放置后的形状（含平移/旋转/翻转）
    public int index = -1;           // 在 List 里的位置（槽位背包用）
    public GameItem targetItem;      // 堆叠目标（非空表示"并到这件物品上"）
    public int numTransfer;          // 能转移几个（0 = 不可行，>0 = 可行数量）
    public int priority;             // 多个候选位时的排序依据
    public bool IsValid() => numTransfer > 0;
    public int  TryAcceptOnce(int amount = -1);  // 提交：可拆分、可堆叠
    public int  AcceptUnchecked();               // 提交：整体，不校验
}
```

`numTransfer` 是唯一判定依据。`TryAcceptOnce` 内部按 `numTransfer` / `MaxNumRemove` 取小值，
数量不足时调 `item.GetSplitItem(amount)` 分裂成两个物品对象再放。

### 2.5 放置判定：四步

`GameGridInventory.TryInventorySlot` 的实际顺序（第 639–692 行）：

```
1. MayHaveValidInventorySlot(item)                  // 这个容器类型要不要这件东西
2. shape.FullyIntersects(inventoryShape, (b, bo) => b != 1 || bo == 0)
                                                    // 形状整体落在容器轮廓内
3. items.All(o => !tempShape.Intersects(o.modifiedShape))
                                                    // 不和已放置物品重叠
4. item.CheckIsStateValid(...)                      // 物品自身状态校验（温度、液体兼容…）
5. CheckAcceptParentShapeStateModifier(...)         // 父级（嵌套背包/装备栏）还装得下吗
6. numTransfer = min(item.MaxNumRemove(), item.MaxNumAdd(slot), requestedNum)
```

第 2 步的谓词是关键：**容器 `inventoryShape` 里的 1 是障碍格**，物品的实体格（值 1）必须落在容器的 0 上。
所以矩形背包的 shape 是全 0，"挖空 / 边框 / 异形柜"用 1 画。（此语义由该谓词反推，**(推论)** 未跑运行时验证。）

第 4、5 步容易被忽略但很值钱：**物品状态和父级容量也参与"放不放得下"的判定**，不是只看几何。

### 2.6 坐标换算：拖到哪就放哪

```csharp
private GridShape GetGridPosition(Vector2 position, GridShape shape) {
    float u = UISettings.current.gridSize;                 // = 16
    float w = (shape.maxX - shape.minX + 1) * u;
    float h = (shape.maxY - shape.minY + 1) * u;
    position = rectTransform.InverseTransformPoint(position);  // 屏幕 → 容器本地
    position.y = -position.y;                                   // UGUI y 轴翻转
    position.x -= w / 2f;                                       // 减去物品中心 → 左上角
    position.y -= h / 2f;
    return new GridShapeBuilder(shape)
        .SetPosition((int)Math.Round(position.x / u), (int)Math.Round(position.y / u))
        .Build();
}
```

物品是"中心跟随鼠标"，再减半宽半高换到左上角，除 `gridSize` 四舍五入。**没有磁吸到格心**，
所以 1×1 物品也会落在离鼠标最近的格子，手感是连续的。

### 2.7 `GridShape`：位图 + 变换

```csharp
public interface GridShape {
    int  minX, minY;            // 左上角在容器坐标系里的位置（可为负）
    int  width, height;         // 位图尺寸
    byte GetLocal(int x, int y);// 局部像素值
    byte Get(int globalX, int globalY);  // 全局坐标 → 反变换 → GetLocal
    int  orientation;           // 0..3，90° 步进
    bool flipped;               // 水平镜像
    (int,int) ForwardTransform(int localX, int localY);  // 局部 → 全局
    (int,int) InverseTransform(int globalX, int globalY); // 全局 → 局部
}
```

**旋转和翻转不重写像素数据**，只改 `orientation` / `flipped`，读取时做坐标映射。
`ForwardTransform` 先 `flipped` 镜像，再按 `orientation % 4` 转 90°。

形状的字面定义是字符串，`GridShapeBuilder` 里 `data[i] = (byte)(newData[i] - 48)`（ASCII 减 48），
即 `"0110" / "1111" / "0110"` 这种直接写进代码或配置。

像素值语义：

| 值 | 含义 | 碰撞行为 |
|---|---|---|
| 0 | 空 / 不占位 | 默认谓词下永远通过 |
| 1 | 实体 | 默认 `Intersects` 只和 1 相交 |
| 2 | 另一类占位 | 默认 `Intersects` 只和 2 相交（1 与 2 互不碰撞） |

默认谓词（`GridShape.cs`）：

```csharp
Intersects       : (b, bo) => b > 0 && b == bOther    // 同值且非零才算撞
FullyIntersects  : (b, bo) => b == 0 || b == bOther   // 只要有空格就放过
```

默认值 2 的用途在代码里没直接看到调用点，**(推论)** 是给"液体层 / 可覆盖装饰层"留的第二材质通道。

### 2.8 物品：`GameItem`

```csharp
public abstract class GameItem : GameItemFunc, GraphNodeStorage, DirectoryEntry, CombatAbility
{
    public List<ItemFeature> itemFeatures;
    public List<string>         itemTypes;
    public GameInventory        parentInventory { get; set; }  // 单向归属
    public GridShape            modifiedShape   { get; set; }  // 当前形状（含 pos/rot/flip）
    public TagSystem            modifiedState   { get; set; }  // 当前状态（化学成分、温度…）
    public int                  unitCount       { get; set; }  // 数量
}
```

- `modifiedShape` 由**物品自己的 `shape` + 父级修正 + 状态修正**算出来（`ComputeModifiedShapeState`），
  也就是说"同一件物品在不同容器里形状可能不同"（大箱子里的背包会被压成小形状之类）。
- 拖拽时会另存一份 `tempShape` 作为"飞行中形状"，松手才提交。
- `parentInventory` 是**单向**的：物品知道自己在哪个背包，背包只维护 `List<GameItem>`。
  反向靠 `GraphUtils.FindParentsType<GameItem>` 沿图走。这个设计让"物品同时属于多处"变成可能，也是嵌套背包的基础。

### 2.9 嵌套与图

`GraphNodeStorage` + `GraphUtils`（651 行）提供：

```
FindParentsType<T> / FindAllChildrenType<T> / FindChildrenType<T>(predicate)
FindChildEqualsIgnoreType<T> / TryAcceptAll / ...
```

实际效果：**"把整个箱子放进背包"和"把箱子里的东西倒出来"是同一套代码**——遍历图节点而已。
`GetTotalValue` 直接用 `FindAllChildrenType<GameItem>(this)` 求和，连"是否嵌套"都不用判断。

代价：没有索引，全靠遍历。原项目的容器层数很浅（1–2 层），规模上撑得住。

### 2.10 存档

`SaveItemNode` 是扁平的 DTO：

```csharp
public string identifier; public int unitCount; public long uuid;
public TagSystem itemState; public GridShapeBuilder itemShape, itemModifiedShape;
public string itemType, name, spriteAtlasPath, spritePath;
public List<string> itemTypes; public List<long> childItems;   // 子物品 uuid
```

存的是 **uuid 引用**，不是嵌套结构。读档时先反序列化全部节点，再按 uuid 重建父子关系。
`ISerializationCallbackReceiver` 用来在序列化前后补/拆列表。

---

## 3. 渲染层

### 3.1 它不是"背包面板"，是一套自绘 UI 系统

`RenderHandler`（全局单例 `current`）持有：

| 字段 | 作用 |
|---|---|
| `windowUICanvas` / `windowUICanvasObject` | 全局 UI Canvas |
| `renderNodePrefab` / `renderNodeTextPrefab` | **唯一两种节点 prefab**（图 / 文字） |
| `windowRoot` / `tempRoot` / `overlayRoot` / `scenesRoot` | 四个父级根：窗口、临时（拖拽中）、遮罩、场景层 |
| 调色板枚举 `ColorPalette` / `BackgroundColor` / `BackgroundType` | 所有颜色走枚举，不走 Color 硬编码 |
| Sprite 库 | `whiteSquare` / `blackSquare` / `fill` / `redBorder` / `healthBar`… 全是纯色块 |

整个游戏的 UI 只有两种节点 prefab。窗口、按钮、格子、进度条、tooltip 全是 **Image + 颜色 + 整数尺寸** 拼出来的。
这就是为什么它看起来是像素风、且没有一张九宫格图：**没有贴图，只有色块**。

### 3.2 `TreeNodeRender`

一个 MonoBehaviour，同时实现 **15 个指针接口**：

```
IDragHandler, IBeginDragHandler, IEndDragHandler, IDropHandler,
IInitializePotentialDragHandler, IPointerClick/Down/Up/Move/Enter/Exit,
IPointerDoubleClickHandler, ISelectHandler, IDeselectHandler,
IUpdateSelectedHandler, IScrollHandler
```

事件不分发到业务类，而是丢给 `MultiEventHandler` 的委托列表，**`Any(...)` 短路**：

```csharp
public void OnPointerClick(PointerEventData e) =>
    eventHandler?.mouseClickFunc?.Any(f => f(e));
```

即"第一个返回 true 的处理器吃掉这个事件"。好处是同一个节点可以临时挂"拖拽中"的处理器，
叠加在原有处理器前面；坏处是**事件顺序即隐式优先级**，调试时得靠断点看列表内容。

节点还缓存四个组件引用：`rectTransform` / `image` / `mask`（RectMask2D）/ `text`（TMP）。

### 3.3 `PixelElement`：整数像素协议

```csharp
public interface PixelElement {
    int widthPixels, heightPixels;
    TreeNodeRender handler;       // 承载节点
    TreeNodeRender inner;         // 内容节点（用于嵌套父子）
    int XClamp(int x) / YClamp(int y);
    int WidthPixelsClamp / HeightPixelsClamp;
    void ResizePixels(int w, int h);
    void Validate();
    bool Attach(PixelElement) / Detach(PixelElement);
}
```

所有默认实现都是"改 `rectTransform.anchoredPosition` / 尺寸 + `Validate()`"。
布局单位就是像素，没有 LayoutGroup、没有锚点运算，位置全由代码算。

### 3.4 `GameGridInventory` 的渲染树

一个背包在场景里长这样（由代码在构造函数里建）：

```
handler（外层，透明，负责射线）
└─ inner
   ├─ background          整体底色
   ├─ insideBorder        内描边
   ├─ dynamicBackgroundBase + dynamicBackgrounds[]   每行/每块的动态底纹
   ├─ dynamicR0..R3       四层动态边框（左/右/上/下）
   ├─ cellBackdrops[]     单格底图（SetCellBackdrop(x, y, sprite)）
   └─ highlightSquares[]  高亮方块（复用的池，不是每次 new）
```

格子**不是** GameObject。`cellBackdrops` 是"某些格子要特殊底图"时才创建；
`highlightSquares` 是拖拽时按需染色的方块池。空的格子在屏幕上什么都不存在，只是一片底色。

尺寸一律由 `gridSize = 16` 推导：

```csharp
public override void Validate() {
    int g = UISettings.current.gridSize;      // 16
    widthPixels  = inventoryShape.width  * g;
    heightPixels = inventoryShape.height * g;
    ValidateBackground(); ValidateCellBackdrops();
    foreach (var it in items) it.Validate();  // 递归
}
```

配套常量：`gridSize=16`、`fontWidth=8`、`fontHeight=16`、`snapAnimationSpeed=20`、`dragOpacity=0.7`。

重绘是**脏检查 + 重建**，不是每帧：`_lastShapeWidth / _lastShapeHeight / _lastShapeHash / _lastRenderDynamicBackground`
四个缓存字段，形状没变就跳过。

### 3.5 射线反查：命中的是元素，不是格子

```csharp
public static T RaycastElement<T>(Vector2 screenPos, TreeNodeRender ignore = null) {
    var data = new PointerEventData(EventSystem.current) { position = screenPos };
    var hits = new List<RaycastResult>();
    EventSystem.current.RaycastAll(data, hits);           // 标准 UGUI 射线
    foreach (var h in hits) {
        var node = h.gameObject.GetComponent<TreeNodeRender>();
        if (node != null && node != ignore)
            return node.FindParentElement() is T t ? t : default;
    }
    return default;
}
```

**这是整套 UI 能没有格子数组的根本原因**：鼠标下面是哪个物品，靠 UGUI 射线打在物品自己的 Image 上，
再顺着 `element` 反查数据对象。想知道"落进了哪个背包"，用 `RaycastFindParentElement<GameInventory>`
沿父链往上找最近的背包元素。

代价：**命中精度 = 图形精度**。物品的 Image 必须和 `GridShape` 严格对齐，否则射线打在空处。
原代码里有 `warnedMisalignedSprites` 这个集合，就是在运行时抓"贴图和 shape 不匹配"的资源，可见这是实际痛点。

---

## 4. 交互层：拖放状态机

`ItemMouseDragHandler`（693 行）是背包手感的全部来源。

### 4.1 状态与入口

```
Idle ──按下(OnEventPress)──► Dragging ──松开(OnEventRelease)──► EndDrag ──► Idle
                                │
                                ├─ OnEventMouseMove  → Drag(delta)
                                ├─ OnEventMouseScroll → 改 currentRemove（1 / 10 / 100）
                                ├─ 键盘 rotate_cw / rotate_ccw / flip / reset → 改 tempShape
                                └─ 失焦/异常 → AbortDrag / Cancel
```

### 4.2 StartDrag

```
1. 关掉当前物品的内容窗口 / 检视窗口，把相关窗口 SetAsLastSibling
2. MayRemove() + MaxNumRemove() 双重校验（拿不出来就不许拖）
3. currentRemove 初值 = maxRemove；Alt → 1；Shift → ceil(max/2)
4. currentItem.UpdateFakeReal(currentRemove)      // 生成"飞行副本"
5. ToggleFakeBackground(true, dragOpacity=0.7)    // 原位置变半透明影子
6. tempShape.Set(modifiedShape)                   // 飞行中形状独立
7. 扫所有可见窗口，把"可接收它的物品"HighlightSlot(Blue)   // 蓝色 = 可以放进去
8. isDragging = true；播 soundDragStart
```

第 7 步是"拖起来就能看见哪里能放"，靠一次图遍历 + 染色，不是每帧算。

### 4.3 Drag：每帧的落点解析

```
A. currentItem.MovePosition(delta)                 // 飞行副本跟手
B. 射线找物品：RaycastElement<GameItem>(mouse, fakeBackground)
   └ 命中自己 → 当作 null
C. 没物品就找容器：RaycastFindParentElement<GameInventory>
D. 目标变了（gameItem != lastItem）才做重算，避免每帧刷高亮
   ├ 物品可插入：HighlightSlot(该物品所在格, Green/Red)   // 绿=放得进，红=放不进
   ├ 可堆叠：同上，走 GetStackSlot
   └ 可定向使用：Green
```

**高亮颜色的语义就是 UI 的"可放置提示"**：蓝 = 这是可接收的容器，绿 = 当前落点有效，红 = 当前落点无效。
判定结果直接来自 `SlotMarker.numTransfer > 0`。

### 4.4 EndDrag：五种提交，顺序固定

```
1. 都没命中 → 查 MachineryTabs.FindDropInventoryAt（机器页签的投放区）
2. lastInventory：TryInventorySlot(...) → lastSlot.TryAcceptOnce()
   （alwaysStack 容器走 AcceptUnchecked）
3. lastItem 且可插入：for i in 0..40 { TryFindOneValidSlot → TryAcceptOnce }
   —— 40 次上限，一件一件塞进箱子里能塞的位置
4. lastItem 且可堆叠：GetStackSlot → TryAcceptOnce(currentRemove)
5. lastItem 且可定向使用：ItemBehaviourManager.Target(...)
6. 收尾：清高亮、关 fakeBackground、Validate、parentInventory == null 就 Destroy、隐藏 tooltip、播 soundDragEnd
```

第 3 步那个 `for (i < 40)` 是实用主义：不追求"最优装箱"，只保证"能塞就塞，塞不动就停"。

### 4.5 边界处理

| 情况 | 处理 |
|---|---|
| 拖拽中目标被销毁 | `IsDragTargetDestroyed()` → `AbortDrag()` |
| 窗口失焦 | `OnApplicationFocus(false)` → 取消 |
| 飞出窗口松手 | `parentInventory == null` → 物品 `Destroy()` |
| 一次拖多个 | `currentRemove` + 滚轮 1/10/100 倍率，`GetSplitItem` 分裂 |
| 旋转/翻转 | 只改 `tempShape` 的 `orientation` / `flipped`，不改像素 |

---

## 5. 三个容器实现的差异

| | `GameGridInventory` | `GameGridScrollableInventory` | `GameSlotInventory` |
|---|---|---|---|
| 布局 | 自由网格，异形轮廓 | 自由网格 + 滚动视口 | 固定格位列表 |
| 摆放 | 任意位置 + 旋转翻转 | 同左（`alwaysStack=true` 时禁止自由摆放） | 只能进空槽 |
| 滚动 | 无 | 自绘 `scrollBar` + `scrollButton`，`mouseScrollFunc → Scroll(delta)`，`scrollPadding=3` | 无 |
| 高亮 | 按 shape 覆盖的格子 | 同左 | 单个格位 |
| 典型用途 | 背包、箱子、货架 | 长列表背包、商店列表 | 装备栏、快捷栏 |
| `SupportsGroupPlacement` | `true` | `!alwaysStack` | — |

`alwaysStack` 是给"拾取栏 / 出货箱"这类只堆叠不摆放的容器用的开关。

---

## 6. 这套设计的取舍

**赚到的**

1. 物品形状是数据，加一件 3×5 的猎枪不用改任何 UI 代码。
2. 容器可以是任意形状（圆形药箱、L 形柜子），因为容器轮廓也是 `GridShape`。
3. 判定与提交分离，拖拽每帧查询无副作用，逻辑不会互相污染。
4. 嵌套背包零成本：图遍历替代了"多级数组坐标换算"。
5. 存档扁平化：uuid 引用 + 形状位图，读档不需要重建层级结构。

**付出的**

1. 每次落点判定是 O(物品数 × 形状面积) 的位图比对，没有空间索引。容器一大就慢。
2. 射线决定一切：贴图与 shape 不对齐就点不到，需要运行时校验（`warnedMisalignedSprites`）。
3. 33 个委托钩子让"规则在哪"变成考古工作。
4. `MultiEventHandler.Any` 短路让事件顺序变成隐式状态机。
5. 整数像素布局没有 LayoutGroup，所有位置手算，改一个间距要改多处。

---

## 7. 和我们当前实现的对照

我们现在（`Assets/Scripts/Inventory/`）：

| 项 | 我们 | 原游戏 |
|---|---|---|
| 容器 | `GridInventory`：`List<InventoryItem>` + 轮廓 `GridShape` | 同构（我们已按它的思路做） |
| 形状 | `GridShape`：`byte[] data` + minX/minY + orientation + flipped | 一致 |
| 变换 | `ForwardTransform` / `InverseTransform` 坐标映射 | 一致 |
| 判定 | `Intersects` / `FullyIntersects` | 一致 |
| 规则注入 | 无（直接写在容器里） | 33 个委托钩子 |
| 落点票 | 无（直接返回 bool） | `SlotMarker` + `numTransfer` |
| 渲染 | UGUI prefab：210 个格子 GameObject | 节点树 + 整数像素 + 色块，格子不落地 |
| 拾取 | 无 | `EventSystem.RaycastAll` + `FindParentElement<T>` |
| 拖放 | 无 | 693 行状态机 + 三色高亮 + 40 次循环装箱 |
| 嵌套 | 无 | 图结构（`GraphNodeStorage`） |

### 移植优先级建议

| 优先级 | 做什么 | 理由 |
|---|---|---|
| **P0** | `SlotMarker`（判定/提交分离） | 现在的 bool 判定一旦加上"拖拽中预览"就会被写数据污染，改起来最贵 |
| **P0** | 射线反查（`RaycastElement<T>`） | 决定 UI 走"格子 prefab"还是"色块自绘"，走错要重写 |
| **P1** | 三色高亮语义（蓝/绿/红） | 这是"能放 / 不能放"的全部反馈，缺了拖放不可用 |
| **P1** | `GetGridPosition` 中心换算 | 手感关键：不磁吸、跟手 |
| **P2** | 委托钩子（先做 4 个：may/max Add/Remove） | 别一次上 33 个 |
| **P2** | 嵌套 + `GraphUtils` | 只有真需要"箱子装背包"才做 |
| **P3** | 滚动容器、`alwaysStack` | 列表长了再说 |

---

## 8. 附录

### 8.1 关键常量

| 常量 | 值 | 位置 |
|---|---|---|
| `gridSize` | 16 | `UISettings` |
| `fontWidth` / `fontHeight` | 8 / 16 | `UISettings` |
| `snapAnimationSpeed` | 20 | `UISettings` |
| `dragOpacity` | 0.7 | `UISettings` |
| `floorLootGridHeight` | 16 | `UISettings` |
| 装箱循环上限 | 40 | `ItemMouseDragHandler.EndDrag` |
| `scrollPadding` | 3 | `GameGridScrollableInventory` |

### 8.2 文件清单（反编译产物，`ps_decomp\`）

| 文件 | 行数 | 内容 |
|---|---|---|
| `GameInventory.cs` | 257 | 抽象容器 |
| `GameInventoryFunc.cs` | 73 | 33 个委托钩子 |
| `GameGridInventory.cs` | 1023 | 自由网格容器（核心） |
| `GameGridScrollableInventory.cs` | 880 | 滚动容器 |
| `GameSlotInventory.cs` | 667 | 槽位容器 |
| `GameItem.cs` | 2599 | 物品基类 |
| `GridShape.cs` | 265 | 形状位图 / 碰撞 |
| `GridShapeBuilder.cs` | 345 | 形状构造 / 变换 |
| `SlotMarker.cs` | 124 | 落点票 |
| `InventorySortHelper.cs` | 489 | 排序 / 自动整理 |
| `ItemMouseDragHandler.cs` | 693 | 拖放状态机 |
| `ItemQuickTransferHandler.cs` | 160 | 快速转移 |
| `GraphUtils.cs` | 651 | 图遍历 |
| `RenderHandler.cs` | 603 | 全局渲染服务 |
| `TreeNodeRender.cs` | 318 | UI 节点 |
| `PixelElement.cs` | 103 | 像素布局协议 |
| `PixelWindow.cs` | 1087 | 窗口 |
| `GridPixelElement.cs` | 458 | 格子视觉元素 |
| `SaveItemNode.cs` | 81 | 存档 DTO |

---

## 9. 我们的复刻（档 2：数据 + 渲染）

代码位置：`Assets/PSInventory/Core/`，命名空间 `PSInventory.Core`，25 个文件 5085 行，与 `Assets/Scripts/Inventory/`（旧的贴图版，全局命名空间）完全隔离。

### 9.1 逐文件对应

| 复刻文件 | 行数 | 原版 | 原版行数 | 改动 |
|---|---|---|---|---|
| `GridShape.cs` | 212 | `GridShape` | 265 | 补 `InverseTransform` / `GetOutsideBounds`；`Intersects` 默认谓词照抄 `b>0 && b==o` |
| `GridShapeBuilder.cs` | 158 | `GridShapeBuilder` | 345 | 去掉图集取样，只留字符画构造 + 变换 |
| `TagState` / `TagSystem` | 44 / 80 | 同名 | — | 强类型字段换成 `tag/value/enabled` |
| `GraphNodeStorage` / `GraphUtils` | 14 / 116 | 同名 | 20 / 651 | 只留带环检测的四个查找 |
| `SlotMarker.cs` | 124 | `SlotMarker` | 124 | 1:1 |
| `GameInventoryFunc.cs` | 112 | 同名 | 73 | **33 个钩子一个不少**（已用反射验证） |
| `GameInventory.cs` | 214 | 同名 | 257 | 父级容量修正简化为三条 |
| `GameItem.cs` | 240 | `GameItem` | 2599 | 裁掉战斗/估价/器官/机器 DNA，结构与契约不变；`CloneItem` 改虚 |
| `GameGridInventory.cs` | 615 | 同名 | 1023 | 数据 1:1；渲染用「格线 + 墙块 + 高亮池」代替九宫格贴图 |
| `GameSlotInventory.cs` | 334 | 同名 | 665 | 去掉 stealUI；判定逻辑照抄 |
| `PixelElement.cs` | 107 | 同名 | 103 | 默认实现从 default interface methods 挪到扩展方法（Unity Mono 兼容） |
| `TreeNodeRender.cs` | 345 | 同名 | 318 | 15 个指针接口全实现；工厂改名 `Spawn`（原名与 `Object.Instantiate` 撞） |
| `MultiEventHandler.cs` | 63 | 同名 | — | 16 个委托列表 + 短路 `Fire` |
| `RenderHandler.cs` | 353 | 同名 | 603 | 色块改成运行时生成 Texture2D；调色板枚举照抄 |
| `PixelWindow.cs` | 298 | `PixelWindow` | 1087 | 只留 handler/inner/padding/ToFront，去掉停靠系统 |
| `GridPixelElement.cs` | 325 | 同名 | 456 | 去掉 Machinery 相关，保留列宽/居中/间距排布 |
| `GameItemElement.cs` | 432 | 同名 | 1187 | 色块代替精灵；保留 handler→middle→rotator→background 四层与 pivot 旋转技巧 |
| `SaveItemNode.cs` | 160 | 同名 | 81 | 补 `SaveInventoryNode`；uuid 引用 + `_keys/_values` 打包照抄 |
| `ItemDragHandler.cs` | 334 | `ItemMouseDragHandler` | 693 | 保留出票/染色/提交纪律，砍掉窗口开合与音效 |
| `InventoryQuery.cs` | 61 | 接口上的查找方法 | — | 抽成静态工具，避免污染 `GraphNodeStorage` |
| `InventoryPanel.cs` | 168 | — | — | Prefab 宿主：按数据把窗口/容器/拖拽装配起来 |

未复刻：`GameGridScrollableInventory`（滚动窗口，属窗口系统）、`InventorySortHelper`（整理算法）、`ItemQuickTransferHandler`（Shift 快转）。

### 9.2 三处必须记牢的「原版语义」

1. **旋转不改坐标**：`rotator` 的 `sizeDelta` 永远是**未旋转**的宽高，旋转靠 `pivot` 换角 + `localEulerAngles`，翻转靠 `localScale.x = -1`。若把 `globalWidth/globalHeight` 写进 `sizeDelta`，转 90° 会二次补偿、位置飘。
2. **位置在 `middle`，不在 `handler`**：`middle.anchoredPosition = (minX × 16, −minY × 16)`，`handler.anchoredPosition` 恒为 0。换父节点后必须清零，否则 `worldPositionStays` 留下的补偿值会把物品顶歪。
3. **判定出票、提交写数据**：拖拽每帧 `TryInventorySlot` 只产出 `SlotMarker`，一次都不改数据；松手才 `TryAcceptOnce`。所以「落空」不需要回滚代码。

### 9.3 怎么跑起来

**用 prefab（推荐）**：把 `Assets/PSInventory/Prefabs/InventoryPanel.prefab` 拖进场景，运行。
它就是原版的 `RenderHandler` 预制体：

```
InventoryCanvas            Canvas + CanvasScaler(960×540) + GraphicRaycaster + InventoryPanel
└─ RenderHandler           windowUICanvas / renderNodePrefab / renderNodeTextPrefab / 四个根
   ├─ Root (Scenes)        ← 场景层
   ├─ Root (Windows)       ← 窗口层（货舱、装备窗挂这里）
   ├─ Root (Temp)          ← 临时层（新建节点的落脚地）
   └─ Root (Overlay)       ← 遮罩层（拖拽副本挂这里）
```

打开 prefab 只看到这几个空节点是**正常的**：原版也是这样——窗口、格子、物品全部由代码在运行时生成，
prefab 只负责「画布 + 四个层级 + 两种节点预制体（`RenderNode` / `RenderNodeText`）」。
按 Play 才会看到 10×21 的货舱和物品。

也可以不用 prefab：
- 任意脚本调 `InventoryPanel.Install()`；
- 自己搭：`RenderHandler.EnsureCurrent(canvas)` → `new PixelWindow("货舱")` → `new GameGridInventory(10,21)` → 用 `GameItemElement` 包一层数据物品 → `TryAcceptAll` → `ItemDragHandler.HookInventory(inv)`。

操作：拖动物品；`R` 顺时针、`T` 逆时针、`F` 左右翻、`Esc` 取消；滚轮改拿取数量。

### 9.4 已验证

`dotnet` 离线编译 0 错误 0 警告；另有一套不启 Unity 的数据层测试（`pstest`，32 项）全通过：
轮廓/越界、1 与 2 材质不互撞、出票不改数据、五步判定、自动摆放 8/8、堆叠到上限、单格容器拒收、存档往返、33 个钩子计数、无渲染时高亮返回空表。
