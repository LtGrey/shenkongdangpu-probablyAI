using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// 物品的渲染子类。对应原游戏 GameItemElement（1187 行）。
    ///
    /// 这是「数据 / 渲染父子拆分」的落点：GameItem 一行 UI 代码都没有，
    /// GameItemElement 才持节点。数据层只认 GameItem，渲染层向下转型。
    ///
    /// 节点结构（和原版一致，别改顺序：
    /// handler                     ← 物品根节点（挂 element，射线反查靠它）
    /// └─ middle                   ← 平移（anchoredPosition = minX/minY × gridSize）
    ///    ├─ rotator               ← 旋转 + 镜像（pivot 挪到对应角，localEulerAngles 转 90°×n）
    ///    │  ├─ background         ← 视觉：每格一个色块，形状即碰撞体
    ///    │  └─ inner              ← 嵌套容器挂这里
    ///    └─ fakeMiddle            ← 拖拽副本（拖起来时挂到 overlayRoot）
    ///       ├─ fakeRotator
    ///       │  ├─ fakeBackground
    ///       │  └─ fakeInner
    ///
    /// 关键点：旋转/翻转不动任何坐标数据，只动 rotator 的 pivot + localEulerAngles + localScale.x。
    /// 这就是为什么拖拽时转来转去，落位计算永远只读 GridShape。
    /// </summary>
    public class GameItemElement : GameItem, PixelElement
    {
        public TreeNodeRender handler { get; private set; }
        public TreeNodeRender inner { get; private set; }
        public TreeNodeRender middle { get; private set; }
        public TreeNodeRender rotator { get; private set; }
        public TreeNodeRender background { get; private set; }
        public TreeNodeRender spriteLayer { get; private set; }

        /// <summary>液面层：灰阶剪影 + Image.Filled 按比例裁 + 混色染色。</summary>
        public TreeNodeRender liquidLayer { get; private set; }

        /// <summary>液面之上的高光 / 玻璃反光层。没画图就不显示。</summary>
        public TreeNodeRender liquidHighlightLayer { get; private set; }

        /// <summary>
        /// 作物外观层：水培机生长中在机器上显示那株植物。
        ///
        /// 对应原版的 <c>getItemSpriteModifierForItemFunc</c> —— 那边返回一张
        /// <c>items_hydroponic_plant</c> 图集里的 <c>{作物}_p</c>，叠在机器图标上。
        /// 我们只有一张通用作物图（<c>Resources/HydroponicCrop</c>），不按作物换 ——
        /// 要按作物换就把 Resources.Load 的名字改成 <c>HydroponicCrop_{defId}</c> 再退回通用。
        ///
        /// 只在 spriteLayer 之上、inner 之下：机器身上不该被容器里的东西盖住，
        /// 但作物也不该盖住玩家放进机器格的东西。
        /// </summary>
        public TreeNodeRender cropLayer { get; private set; }

        public TreeNodeRender fakeMiddle { get; private set; }
        public TreeNodeRender fakeRotator { get; private set; }
        public TreeNodeRender fakeBackground { get; private set; }
        public TreeNodeRender fakeSpriteLayer { get; private set; }
        public TreeNodeRender fakeCropLayer { get; private set; }
        public TreeNodeRender fakeLiquidLayer { get; private set; }
        public TreeNodeRender fakeLiquidHighlightLayer { get; private set; }
        public TreeNodeRender fakeInner { get; private set; }

        private readonly List<TreeNodeRender> cellNodes = new List<TreeNodeRender>();
        private readonly List<TreeNodeRender> fakeCellNodes = new List<TreeNodeRender>();

        private bool nodeDestroyed;
        private bool fakeVisible;
        private int lastGridSize = -1;

        private Sprite icon;
        private bool iconResolved;
        private int lastIconGridSize = -1;

        /// <summary>作物图只解析一次；没找到就一直空着，下次 Validate 再试（图往往是后导入的）。</summary>
        private Sprite cropIcon;
        private bool cropResolved;
        private bool cropShown;

        /// <summary>作物图在 Resources 里的名字前缀（不带扩展名）。按作物拼成 <c>HydroponicCrop_{plantId}</c>。</summary>
        private const string CropSpriteName = "HydroponicCrop";

        /// <summary>上一次解析用的作物图名。换种子之后要重新解析，靠它发现"该换图了"。</summary>
        private string lastCropSpriteName;

        /// <summary>磁盘图标按状态换（空白 / 正面 / 负面 / 特殊），这是上次用的那张。</summary>
        private string lastDiskIconName;

        /// <summary>当前用的图标（null = 还没解析或没找到，正在用色块占位）。</summary>
        public Sprite currentIcon { get { return icon; } }

        public bool canResize { get { return false; } }
        public int widthPixels { get { return UISettings.gridSize * (shape != null ? shape.width : 1); } }
        public int heightPixels { get { return UISettings.gridSize * (shape != null ? shape.height : 1); } }
        public RectTransform rectTransform { get { return middle != null ? middle.rectTransform : null; } }

        /// <summary>拖拽副本是否正挂在外层（拖拽中）。</summary>
        public bool isDraggingPreview { get { return fakeVisible; } }

        public GameItemElement(GameItem source)
        {
            CopyFrom(source);
            BuildNodes();
            Validate();

            // 液面订阅放在 Validate 之后：Validate 末尾已经画过一遍液面，回调这会儿挂上才安全
            // （挂早了 UpdateLiquidLayer 会去碰还没建出来的节点）。
            //
            // **必须先 EnsureState 再订阅**，这是这段唯一容易写错的地方：
            // 空瓶子身上没有 LiquidContainerState（懒创建），只订阅"已经存在的那一个"的话，
            // 玩家第一次往里装水时状态是新建的、没人订阅，液面就永远不刷新 ——
            // 以前靠基类虚方法调用所以不存在这个问题，改成回调之后它就成了真 bug。
            // 代价是每个渲染出来的容器多一个空 List；换掉"第一次装水看不见"，值。
            if (LiquidSystem.IsContainer(this))
            {
                LiquidContainerState liquid = LiquidSystem.EnsureState(this);
                if (liquid != null) liquid.onChanged += UpdateLiquidLayer;
            }
        }

        private void CopyFrom(GameItem s)
        {
            if (s == null) return;
            def = s.def;
            defId = s.defId;
            displayName = s.displayName;
            shortDescription = s.shortDescription;
            flavorText = s.flavorText;
            customName = s.customName;
            spritePath = s.spritePath;
            unitBaseValue = s.unitBaseValue;
            isEquipment = s.isEquipment;
            tint = s.tint;
            shape = s.shape;
            modifiedShape = s.modifiedShape != null ? s.modifiedShape.Clone() : null;
            tempShape = s.tempShape != null ? s.tempShape.Clone() : (modifiedShape != null ? modifiedShape.Clone() : null);
            modifiedState = s.modifiedState != null ? s.modifiedState.Clone() : new TagSystem();
            unitCount = s.unitCount;
            foreach (var kv in s.dict) dict[kv.Key] = kv.Value.Clone();
            CopyStatesFrom(s);   // 复制出来的那一份要带着自己的液体，不能是空瓶
        }

        // ─────────── 建节点 ───────────

        private void BuildNodes()
        {
            if (RenderHandler.current == null) return;   // 纯数据模式：只算不放

            handler = TreeNodeRender.Spawn(this, "Item " + defId);
            handler.InitEventHandler();
            handler.CacheImage(null, Color.clear, false);

            middle = TreeNodeRender.Spawn().SetParent(handler);
            rotator = TreeNodeRender.Spawn().SetParent(middle);
            background = TreeNodeRender.Spawn().SetParent(rotator);
            background.CacheImage(null, Color.clear, false);

            // 整图图标。盖在格块之上：格块只负责"形状即碰撞体"，看得见的是这张图。
            spriteLayer = TreeNodeRender.Spawn().SetParent(rotator);
            spriteLayer.CacheImage(null, Color.clear, false);   // 透明起步，等 ApplyIcon 拿到图再显示

            // 作物外观层。压在机器图标上、液体和 inner 之下 —— 顺序照类注释里那张表。
            // 水培机出厂是空槽，种下去才长出这一株；见 UpdateCropLayer。
            cropLayer = TreeNodeRender.Spawn().SetParent(rotator);
            cropLayer.CacheImage(null, Color.clear, false);

            // 液面层。压在图标之上、inner 之下 —— 顺序就是"玻璃瓶 → 里面的液体 → 瓶里装的东西"。
            liquidLayer = TreeNodeRender.Spawn().SetParent(rotator);
            liquidLayer.CacheImage(null, Color.clear, false);
            liquidHighlightLayer = TreeNodeRender.Spawn().SetParent(rotator);
            liquidHighlightLayer.CacheImage(null, Color.clear, false);

            inner = TreeNodeRender.Spawn().SetParent(rotator);

            BuildCells(background, cellNodes);

            fakeMiddle = TreeNodeRender.Spawn().SetParent(handler);
            fakeRotator = TreeNodeRender.Spawn().SetParent(fakeMiddle);
            fakeBackground = TreeNodeRender.Spawn().SetParent(fakeRotator);
            fakeBackground.CacheImage(null, Color.clear, false);
            fakeSpriteLayer = TreeNodeRender.Spawn().SetParent(fakeRotator);
            fakeSpriteLayer.CacheImage(null, Color.clear, false);
            fakeCropLayer = TreeNodeRender.Spawn().SetParent(fakeRotator);
            fakeCropLayer.CacheImage(null, Color.clear, false);
            fakeLiquidLayer = TreeNodeRender.Spawn().SetParent(fakeRotator);
            fakeLiquidLayer.CacheImage(null, Color.clear, false);
            fakeLiquidHighlightLayer = TreeNodeRender.Spawn().SetParent(fakeRotator);
            fakeLiquidHighlightLayer.CacheImage(null, Color.clear, false);
            fakeInner = TreeNodeRender.Spawn().SetParent(fakeRotator);

            BuildCells(fakeBackground, fakeCellNodes);

            fakeMiddle.gameObject.SetActive(false);
        }

        /// <summary>每格一个节点：形状就是碰撞体，射线落在格里才算点到这件物品。</summary>
        private void BuildCells(TreeNodeRender parent, List<TreeNodeRender> sink)
        {
            if (shape == null || parent == null) return;
            int g = UISettings.gridSize;
            lastGridSize = g;

            for (int y = 0; y < shape.height; y++)
            {
                for (int x = 0; x < shape.width; x++)
                {
                    if (shape.data[y * shape.width + x] == 0) continue;

                    var cell = TreeNodeRender.Spawn().SetParent(parent);
                    cell.CacheImage(RenderHandler.current.whiteSquare, CellColor(1f), true);
                    cell.ShareEventHandler(handler);
                    cell.rectTransform.sizeDelta = new Vector2(g, g);
                    cell.rectTransform.anchoredPosition = new Vector2(x * g, -y * g);
                    sink.Add(cell);
                }
            }
        }

        /// <summary>
        /// 解析图标并铺上去。优先级：
        ///   ① def.sprite —— 资产里直接拖的对象引用，打包后不依赖任何路径
        ///   ② spritePath 按名字找 —— 给"图还没进资产"和快速试图用
        /// 都没有就保持色块，不影响拖放。
        /// </summary>
        private void ApplyIcon()
        {
            if (iconResolved) return;

            icon = (def != null && def.sprite != null) ? def.sprite : RenderHandler.TryLoadSprite(spritePath);

            // 没找到就下次再试：图往往是后导入的，一次失败不能定终身
            // （TryLoadSprite 内部有缓存，重试只是一次字典查找）
            if (icon == null) return;
            iconResolved = true;

            if (spriteLayer != null) spriteLayer.CacheImage(icon, Color.white, false);
            if (fakeSpriteLayer != null) fakeSpriteLayer.CacheImage(icon, Color.white, false);

            // 有图之后格块只当碰撞体，颜色必须清成全透明 —— 否则图的空白处会漏出 tint，
            // 滴管这种细长件两侧全是透明像素，看起来就像一根彩色棒冰。
            // 注意：不能直接 CacheImage(null, Color.clear, ...)，那样 Validate 里的
            // ToggleBackground 下一帧又会把颜色染回来。统一的出口是 ApplyCellAppearance。
            ApplyCellAppearance(cellNodes, unitCount > 0, 1f);
            ApplyCellAppearance(fakeCellNodes, fakeVisible, UISettings.dragOpacity);

            // 拿到图之后要按图的像素尺寸重摆一次（LayoutIcon 不再用形状框当尺寸）。
            // 置 -1 让 Validate 里那个 g != lastIconGridSize 的判断成立。
            lastIconGridSize = -1;
        }

        /// <summary>
        /// 磁盘按内容换图标。空白 / 正面 / 负面 / 特殊，四张图 —— 原版同样是在
        /// <c>WriteDisk</c> 之后调 <c>UpdateDiskDisplay</c> 换 sprite。
        ///
        /// 为什么放在 Validate 里轮询，而不是写盘时推一次：
        /// 一块盘可能同时被三个地方持有（槽里、背包里、拖拽副本），写盘那一刻
        /// 只有槽里那一个实例会被调 Validate，背包里另外两个不知道。轮询一个字符串比较
        /// 比维护一份"谁订阅了这张盘"的名单便宜得多，也不会漏。
        /// </summary>
        private void UpdateDiskIcon()
        {
            if (spriteLayer == null) return;
            if (!DnaDisk.IsDisk(this)) return;

            string wanted = DnaDisk.IconNameOf(this);
            if (wanted == lastDiskIconName) return;

            Sprite sprite = RenderHandler.TryLoadSprite(wanted, warn: false);
            if (sprite == null) return;   // 图还没导进来：下帧再试，别把色块占位也弄没

            lastDiskIconName = wanted;
            icon = sprite;
            iconResolved = true;

            spriteLayer.CacheImage(sprite, Color.white, false);
            if (fakeSpriteLayer != null) fakeSpriteLayer.CacheImage(sprite, Color.white, false);
        }

        /// <summary>
        /// 格块外观的唯一出口。显隐、染色全部走这里。
        ///
        /// 规则只有一条：
        ///   有图标 → 格块完全透明，只保留 raycastTarget 当碰撞体（看得见的只有图本身）
        ///   没图标 → 用 tint 当占位色块（图还没进来的兜底形态，让形状仍然可见）
        ///
        /// 之前 ToggleBackground 无条件染 CellColor，把 ApplyIcon 清掉的透明又盖回去了，
        /// 于是每件有图物品的格子后面都透着一层 tint。合并到一处就不会再打架。
        /// </summary>
        private void ApplyCellAppearance(List<TreeNodeRender> cells, bool visible, float opacity)
        {
            Color32 color = icon != null ? new Color32(0, 0, 0, 0) : CellColor(opacity);

            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i] == null || cells[i].image == null) continue;
                cells[i].image.enabled = visible;
                cells[i].image.color = color;
            }
        }

        /// <summary>
        /// 图标按其<b>自身像素尺寸</b>摆放，不按形状框拉伸。用的是未旋转的宽高 —— 旋转交给 rotator。
        ///
        /// 为什么不用 shape.width×gridSize 当尺寸：那样一旦字符画和图标对不上（形状改大了、
        /// 或者图换了尺寸），Image 就会把图拉扁填满，看起来就是"膨胀/变形"。
        /// 按像素尺寸摆，1 个美术像素永远等于 1 个画布单位，拉伸率恒为 1。
        ///
        /// 现状：形状 1×2 = 16×32 画布单位，图标也是 16×32 像素 —— 两者相等，
        /// 所以图正好铺满物品格，一个像素对一格像素。
        /// （原版是 background.image.SetNativeSize()，同一个思路。）
        /// </summary>
        private void LayoutIcon(GridShape s, int g)
        {
            var size = icon != null
                ? new Vector2(icon.rect.width, icon.rect.height)
                : new Vector2(s.width * g, s.height * g);

            SetLayerRect(spriteLayer, size);
            SetLayerRect(fakeSpriteLayer, size);

            // 作物图和机器图标同框。两张都是 48×48、同一个中心，叠上去才落进玻璃舱；
            // 若按形状框摆，机器一旦换个更大的形状，植株就跟着被拉歪。
            SetLayerRect(cropLayer, size);
            SetLayerRect(fakeCropLayer, size);

            // 液面层跟图标同一个框：液面剪影是按瓶子的外轮廓画的，
            // 和图标不共框就会偏移（瓶子是一个位置，液体在里面另一个位置）。
            SetLayerRect(liquidLayer, size);
            SetLayerRect(liquidHighlightLayer, size);
            SetLayerRect(fakeLiquidLayer, size);
            SetLayerRect(fakeLiquidHighlightLayer, size);
        }

        private static void SetLayerRect(TreeNodeRender node, Vector2 size)
        {
            if (node == null) return;
            node.rectTransform.sizeDelta = size;
            node.rectTransform.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// 机器上那株作物：该不该显示。
        ///
        /// 判据只有一条 —— <b>这是水培机，且种子槽里那株还在长</b>。
        /// 空机器、种子死了、收完的一年生，全都该是空槽；留一株假植株在那儿，
        /// 玩家会以为机器里还有东西没拿出来。多年生复果那一段（<c>perennialEstablished</c>）
        /// 眼下不影响这个判断：复果也是"还在长"，<c>growing</c> 会重新置 true。
        /// </summary>
        private bool IsCropGrowing()
        {
            if (def == null) return false;

            MachineTrait machine = def.GetTrait<MachineTrait>();
            if (machine == null || machine.kind != MachineKind.Hydroponic) return false;

            MachineState state = GetState<MachineState>();
            if (state == null || state.seed == null) return false;

            GrowthState growth = state.seed.GetState<GrowthState>();
            return growth != null && growth.growing;
        }

        /// <summary>
        /// 作物层的显隐 + 该显示哪一种作物。
        ///
        /// 原版是按 <c>{作物}_p</c> 取图并分生长阶段。我们按作物换图（<c>HydroponicCrop_{plantId}</c>），
        /// 但不分阶段 —— 一台水培机上能看出"种的是营养果还是蓝莓花"已经够用了，
        /// 分阶段要多出三倍图，而玻璃舱里那点像素根本分辨不出苗和成株。
        ///
        /// 找不到该作物的图就退回通用那张 <c>HydroponicCrop</c>：
        /// 加一种新作物时不会先出现一块空白，等图补上自然就换过去。
        /// </summary>
        private void UpdateCropLayer()
        {
            if (cropLayer == null || fakeCropLayer == null) return;

            if (!IsCropGrowing())
            {
                if (!cropShown) return;
                cropLayer.gameObject.SetActive(false);
                fakeCropLayer.gameObject.SetActive(false);
                cropShown = false;
                return;
            }

            string wanted = CropSpriteOf();
            if (!cropResolved || wanted != lastCropSpriteName)
            {
                // 先试这一种作物的专属图，没有再用通用图。两张都没有就下帧再试
                // （图往往是后导入的，一次失败不能定终身）。
                Sprite next = RenderHandler.TryLoadSprite(wanted, warn: false);
                if (next == null && wanted != CropSpriteName) next = RenderHandler.TryLoadSprite(CropSpriteName, warn: false);
                if (next == null) return;

                cropIcon = next;
                lastCropSpriteName = wanted;
                cropResolved = true;
                cropLayer.CacheImage(cropIcon, Color.white, false);
                fakeCropLayer.CacheImage(cropIcon, Color.white, false);
            }

            if (cropShown) return;
            cropLayer.gameObject.SetActive(true);
            fakeCropLayer.gameObject.SetActive(true);
            cropShown = true;
        }

        /// <summary>当前该显示哪张作物图。取不到作物就返回通用名。</summary>
        private string CropSpriteOf()
        {
            MachineState state = GetState<MachineState>();
            if (state == null || state.seed == null) return CropSpriteName;

            GrowthState growth = state.seed.GetState<GrowthState>();
            if (growth == null || string.IsNullOrEmpty(growth.plantId)) return CropSpriteName;

            return CropSpriteName + "_" + growth.plantId;
        }

        /// <summary>
        /// 液面层刷新。三件事：装了多少（比例）、什么颜色（混色）、有没有图。
        ///
        /// 装量为 0 就直接关掉整个层 —— 空的瓶子不该有液面。原版也是这么处理的
        /// （<c>GetCurrentCapacity() == 0</c> 时返回 null modifier）。
        /// </summary>
        private void UpdateLiquidLayer()
        {
            float ratio = LiquidSystem.FillRatio(this);

            Sprite fill = ratio > 0f ? LiquidSprites.Fill(def) : null;

            // 没画专用液面图就直接拿物品图标当蒙版。图标是实心的，着色器会把它的 alpha
            // 向内腐蚀 N px 得到内腔，外面那圈留在原处正好当玻璃 —— 于是"没画液面图"
            // 不再等于"只能看占位色条"，每个容器天然就有液面形状。
            if (ratio > 0f && fill == null) fill = icon;

            // 连图标都没有（图还没导进来）才退到白块：这时候没有形状可言，
            // 只能给一条能看出"装了多少、什么颜色"的色条。
            if (ratio > 0f && fill == null && RenderHandler.current != null) fill = RenderHandler.current.whiteSquare;

            LiquidContainerState state = LiquidSystem.State(this);
            Color32 tint = state != null
                ? LiquidMix.BlendColor(state.contents)
                : new Color32(0, 0, 0, 0);

            Sprite highlight = ratio > 0f ? LiquidSprites.Highlight(def) : null;

            ApplyFill(liquidLayer, fill, tint, ratio);
            ApplyFill(fakeLiquidLayer, fill, tint, ratio);
            ApplyHighlight(liquidHighlightLayer, highlight);
            ApplyHighlight(fakeLiquidHighlightLayer, highlight);
        }

        /// <summary>
        /// 液面统一透明度。0.5 —— 液体是"染色"不是"遮挡"：透过去还能看见瓶子自己的
        /// 高光、标签、玻璃厚薄，同时又能一眼读出里面是什么颜色的东西。
        /// 调到 1 就变成一块实色，瓶子只剩外圈那 2px；调到 0.25 淡得像没装。
        /// </summary>
        private const byte LiquidAlpha = 128;

        /// <summary>
        /// 一层液面。用 Image.Filled(Vertical, Bottom) 从底往上裁 ——
        /// 这样一张图就能表示任何液位，不需要每个档位一张图。
        ///
        /// 材质是「alpha 蒙版 + 向内腐蚀」那份：图标的 RGB 被丢掉，只留 alpha 当形状，
        /// 于是实心彩色瓶子也能当蒙版用，液体颜色完全由 tint（顶点色）决定。
        /// 拿不到 shader 时 material 会是 null，退回默认材质 —— 形状按整张图算，不内缩。
        /// </summary>
        private static void ApplyFill(TreeNodeRender node, Sprite sprite, Color32 tint, float ratio)
        {
            if (node == null || node.image == null) return;

            if (sprite == null || ratio <= 0f)
            {
                node.image.enabled = false;
                return;
            }

            node.image.enabled = true;
            node.image.sprite = sprite;
            node.image.type = Image.Type.Filled;
            node.image.fillMethod = Image.FillMethod.Vertical;
            node.image.fillOrigin = (int)Image.OriginVertical.Bottom;
            node.image.fillAmount = ratio;

            Color32 c = tint;
            c.a = LiquidAlpha;
            node.image.color = c;

            // 只在真的变了才赋值：Graphics.material 的 setter 会标脏重建，
            // 每帧无脑写一次等于让液面层每帧重建一遍。
            Material mask = LiquidSprites.MaskMaterial();
            if (node.image.material != mask) node.image.material = mask;

            // 液面不参与拾取：物品的命中判定是那一堆格块，不是液体。
            node.image.raycastTarget = false;
        }

        private static void ApplyHighlight(TreeNodeRender node, Sprite sprite)
        {
            if (node == null || node.image == null) return;

            if (sprite == null)
            {
                node.image.enabled = false;
                return;
            }

            node.image.enabled = true;
            node.image.sprite = sprite;
            node.image.type = Image.Type.Simple;
            node.image.color = Color.white;
            node.image.raycastTarget = false;
        }

        /// <summary>
        /// 强制重画液面。<see cref="LiquidSystem"/> 里那批写操作会自己喊 this 这一份的 onChanged，
        /// 正常不用手动调；只有"数据在这一份上改了、但渲染层订阅的是另一份"那种情况才需要补一声
        /// （见 ItemState 里关于双 state 的说明）。
        /// </summary>
        public void RefreshLiquid()
        {
            UpdateLiquidLayer();
        }

        /// <summary>换过图（或在编辑器里刚把 sprite 拖进定义）之后强制重新解析。</summary>
        public void ReloadIcon()
        {
            iconResolved = false;
            icon = null;
            lastIconGridSize = -1;

            if (spriteLayer != null && spriteLayer.image != null) spriteLayer.image.sprite = null;
            if (fakeSpriteLayer != null && fakeSpriteLayer.image != null) fakeSpriteLayer.image.sprite = null;

            // 作物图也一起忘掉：换了图之后不重解析，机器上还挂着上一张
            cropIcon = null;
            cropResolved = false;

            Validate();
        }

        /// <summary>
        /// 格宽变了之后重摆每格的位置和大小。格子节点是建好就复用的，
        /// 不重摆的话：容器撑大了，物品还是老尺寸，一拖就错位。
        /// </summary>
        private void LayoutCells(TreeNodeRender parent, List<TreeNodeRender> sink)
        {
            if (shape == null || parent == null || sink.Count == 0) return;
            int g = UISettings.gridSize;
            int i = 0;

            for (int y = 0; y < shape.height; y++)
            {
                for (int x = 0; x < shape.width; x++)
                {
                    if (shape.data[y * shape.width + x] == 0) continue;
                    if (i >= sink.Count) return;

                    sink[i].rectTransform.sizeDelta = new Vector2(g, g);
                    sink[i].rectTransform.anchoredPosition = new Vector2(x * g, -y * g);
                    i++;
                }
            }
        }

        private Color32 CellColor(float alpha)
        {
            var c = tint;
            c.a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f);
            return c;
        }

        // ─────────── 同步 ───────────

        public override void Validate()
        {
            base.Validate();
            if (handler == null || modifiedShape == null) return;

            ApplyTransform(rotator, middle, modifiedShape);
            handler.rectTransform.anchoredPosition = Vector2.zero;

            int g = UISettings.gridSize;

            // 图标和液体各自刷新。液体每次 Validate 都重算一遍 —— 几个字段读取加一次
            // fillAmount 赋值，比维护"内容变了没有"的脏标记便宜，也不会漏刷。
            ApplyIcon();
            UpdateDiskIcon();
            if (g != lastIconGridSize)
            {
                lastIconGridSize = g;
                LayoutIcon(modifiedShape, g);
            }
            UpdateLiquidLayer();
            UpdateCropLayer();

            if (g != lastGridSize)
            {
                lastGridSize = g;
                LayoutCells(background, cellNodes);
                LayoutCells(fakeBackground, fakeCellNodes);
            }

            if (!fakeVisible)
            {
                SyncFakeFromReal();
                // 已经不属于任何容器的残留不能继续画在屏幕上
                ToggleBackground(unitCount > 0);
            }
        }

        private static void ApplyTransform(TreeNodeRender rot, TreeNodeRender mid, GridShape s)
        {
            int g = UISettings.gridSize;

            rot.rectTransform.localScale = new Vector3(s.flipped ? -1f : 1f, 1f, 1f);
            rot.rectTransform.anchorMin = new Vector2(0f, 1f);
            rot.rectTransform.anchorMax = new Vector2(0f, 1f);

            float pivotX = s.flipped ? 1f : 0f;
            switch (s.orientation)
            {
                case 1: rot.rectTransform.pivot = new Vector2(1f - pivotX, 1f); break;
                case 2: rot.rectTransform.pivot = new Vector2(1f - pivotX, 0f); break;
                case 3: rot.rectTransform.pivot = new Vector2(pivotX, 0f); break;
                default: rot.rectTransform.pivot = new Vector2(pivotX, 1f); break;
            }
            rot.rectTransform.localEulerAngles = 90f * s.orientation * Vector3.forward;

            // 尺寸必须是「未旋转」的宽高：旋转靠 pivot + euler 完成，
            // 若这里写 globalWidth/globalHeight，转 90° 时会被二次补偿，位置就飘了。
            var size = new Vector2(s.width * g, s.height * g);
            mid.rectTransform.anchoredPosition = new Vector2(s.minX * g, -s.minY * g);
            mid.rectTransform.sizeDelta = size;
            rot.rectTransform.sizeDelta = size;
        }

        /// <summary>把拖拽副本的姿态对齐到本体（未拖拽时每帧跟随）。</summary>
        private void SyncFakeFromReal()
        {
            if (fakeMiddle == null || rotator == null) return;

            fakeRotator.rectTransform.localScale = rotator.rectTransform.localScale;
            fakeRotator.rectTransform.anchorMin = rotator.rectTransform.anchorMin;
            fakeRotator.rectTransform.anchorMax = rotator.rectTransform.anchorMax;
            fakeRotator.rectTransform.pivot = rotator.rectTransform.pivot;
            fakeRotator.rectTransform.localEulerAngles = rotator.rectTransform.localEulerAngles;
            fakeMiddle.rectTransform.anchoredPosition = middle.rectTransform.anchoredPosition;
            fakeMiddle.rectTransform.sizeDelta = middle.rectTransform.sizeDelta;
            fakeRotator.rectTransform.sizeDelta = rotator.rectTransform.sizeDelta;
        }

        // ─────────── PixelElement ───────────

        public int WidthPixelsClamp(int width) { return widthPixels; }
        public int HeightPixelsClamp(int height) { return heightPixels; }
        public void ResizePixels(int width, int height) { }
        public int XClamp(int x) { return x; }
        public int YClamp(int y) { return y; }

        public bool Attach(PixelElement element) { return false; }
        public bool Detach(PixelElement element) { return false; }

        // ─────────── 显隐 ───────────

        /// <summary>本体显隐。整件被拖走后本体要隐藏，留位置的是「影子」那一半由调用方决定。</summary>
        public void ToggleBackground(bool enabled, float opacity = 1f)
        {
            ApplyCellAppearance(cellNodes, enabled, opacity);
        }

        /// <summary>拖拽副本显隐。挂到 overlayRoot 上，透明度 = UISettings.dragOpacity。</summary>
        public void ToggleFake(bool enabled, float opacity = 1f)
        {
            if (fakeMiddle == null) return;

            if (enabled)
            {
                fakeMiddle.SetParent(RenderHandler.current.overlayRoot, true);
                fakeVisible = true;
            }
            else
            {
                fakeVisible = false;
                fakeMiddle.SetParent(handler, true);
            }

            fakeMiddle.gameObject.SetActive(enabled);
            ApplyCellAppearance(fakeCellNodes, enabled, opacity);

            // 拖拽痕迹的透明度落在图上，不落在格块上：格块永远是透明的。
            if (fakeSpriteLayer != null && fakeSpriteLayer.image != null)
                fakeSpriteLayer.image.color = new Color(1f, 1f, 1f, enabled ? Mathf.Clamp01(opacity) : 0f);

            // 作物层跟图标一起淡 —— 不一起淡的话，整台机器拖起来是半透明的，
            // 只有那株植株实心贴在上面。
            if (fakeCropLayer != null && fakeCropLayer.image != null)
                fakeCropLayer.image.color = new Color(1f, 1f, 1f, enabled ? Mathf.Clamp01(opacity) : 1f);

            if (!enabled) SyncFakeFromReal();
        }

        /// <summary>
        /// 拿起之后本体和副本各显示多少。
        ///
        /// 没有堆叠，所以 numPickedUp 只有两个值：0（没拿）和 1（整件拿起来了）。
        /// 参数留着是因为拖拽状态机用它表达"手上有没有东西"。
        /// </summary>
        public void UpdateFakeReal(int numPickedUp)
        {
            ToggleBackground(numPickedUp <= 0);
            ToggleFake(numPickedUp > 0, UISettings.dragOpacity);
        }

        // ─────────── 旋转 / 翻转（拖拽预览）───────────

        public void GridFlipX()
        {
            if (fakeRotator == null || tempShape == null) return;
            var rt = fakeRotator.rectTransform;
            rt.pivot = new Vector2(1f - rt.pivot.x, rt.pivot.y);
            rt.localScale = new Vector3(-rt.localScale.x, 1f, 1f);
            tempShape.flipped = !tempShape.flipped;
        }

        public void GridFlipY()
        {
            if (fakeRotator == null || tempShape == null) return;
            var rt = fakeRotator.rectTransform;
            rt.pivot = new Vector2(rt.pivot.x, 1f - rt.pivot.y);
            rt.localScale = new Vector3(-rt.localScale.x, 1f, 1f);
            rt.localEulerAngles += 180f * Vector3.forward;
            tempShape.flipped = !tempShape.flipped;
            tempShape.orientation = (tempShape.orientation + 2) % 4;
        }

        public void GridRotCCW()
        {
            if (fakeRotator == null || tempShape == null) return;
            var rt = fakeRotator.rectTransform;
            rt.pivot = tempShape.flipped
                ? new Vector2(1f - rt.pivot.y, rt.pivot.x)
                : new Vector2(rt.pivot.y, 1f - rt.pivot.x);
            rt.localEulerAngles += 90f * Vector3.forward;
            tempShape.orientation = (tempShape.orientation + 1) % 4;
        }

        public void GridRotCW()
        {
            if (fakeRotator == null || tempShape == null) return;
            var rt = fakeRotator.rectTransform;
            rt.pivot = tempShape.flipped
                ? new Vector2(rt.pivot.y, 1f - rt.pivot.x)
                : new Vector2(1f - rt.pivot.y, rt.pivot.x);
            rt.localEulerAngles -= 90f * Vector3.forward;
            tempShape.orientation = (tempShape.orientation + 3) % 4;
        }

        public void GridRot180()
        {
            if (fakeRotator == null || tempShape == null) return;
            var rt = fakeRotator.rectTransform;
            rt.pivot = new Vector2(1f - rt.pivot.x, 1f - rt.pivot.y);
            rt.localEulerAngles += 180f * Vector3.forward;
            tempShape.orientation = (tempShape.orientation + 2) % 4;
        }

        // 带「保持中心不跳」的包装：原版就是这五个。

        public void FlipX() { Vector2 c = GetCenteredPosition(); GridFlipX(); SetCenteredPosition(c); }
        public void FlipY() { Vector2 c = GetCenteredPosition(); GridFlipY(); SetCenteredPosition(c); }
        public void RotCCW() { Vector2 c = GetCenteredPosition(); GridRotCCW(); SetCenteredPosition(c); }
        public void RotCW() { Vector2 c = GetCenteredPosition(); GridRotCW(); SetCenteredPosition(c); }
        public void Rot180() { Vector2 c = GetCenteredPosition(); GridRot180(); SetCenteredPosition(c); }

        /// <summary>副本当前的「中心点」（相对父节点）。旋转前取、旋转后设，视觉上就不跳。</summary>
        public Vector2 GetCenteredPosition()
        {
            if (fakeMiddle == null) return Vector2.zero;
            float w = fakeMiddle.rectTransform.sizeDelta.x;
            float h = fakeMiddle.rectTransform.sizeDelta.y;
            if (tempShape != null && tempShape.orientation % 2 != 0)
            {
                float t = w; w = h; h = t;
            }
            Vector2 p = fakeMiddle.rectTransform.anchoredPosition;
            return new Vector2(p.x + w / 2f, p.y - h / 2f);
        }

        public void SetCenteredPosition(Vector2 center)
        {
            if (fakeMiddle == null) return;
            float w = fakeMiddle.rectTransform.sizeDelta.x;
            float h = fakeMiddle.rectTransform.sizeDelta.y;
            if (tempShape != null && tempShape.orientation % 2 != 0)
            {
                float t = w; w = h; h = t;
            }
            fakeMiddle.rectTransform.anchoredPosition = new Vector2(center.x - w / 2f, center.y + h / 2f);
        }

        /// <summary>屏幕位移（像素）。原版是直接加在世界坐标上的。</summary>
        public void MovePosition(Vector2 screenDelta)
        {
            if (fakeMiddle == null) return;
            fakeMiddle.rectTransform.position += new Vector3(screenDelta.x, screenDelta.y, 0f);
        }

        /// <summary>副本中心的屏幕坐标 —— 落位判定要传的就是它。</summary>
        public Vector2 GetFakeCenteredWorldPosition()
        {
            if (fakeMiddle == null) return Vector2.zero;
            float w = fakeMiddle.rectTransform.sizeDelta.x;
            float h = fakeMiddle.rectTransform.sizeDelta.y;
            if (tempShape != null && tempShape.orientation % 2 != 0)
            {
                float t = w; w = h; h = t;
            }
            return fakeMiddle.rectTransform.TransformPoint(new Vector3(w * 0.5f, -h * 0.5f, 0f));
        }

        /// <summary>本体中心的屏幕坐标。</summary>
        public Vector2 GetRotatorCenteredPosition()
        {
            if (middle == null) return Vector2.zero;
            float w = middle.rectTransform.sizeDelta.x;
            float h = middle.rectTransform.sizeDelta.y;
            return middle.rectTransform.TransformPoint(new Vector3(w * 0.5f, -h * 0.5f, 0f));
        }

        // ─────────── 销毁 ───────────

        /// <summary>复制出来的那一份也必须是渲染对象，否则拖出来的那份会变成隐形数据。</summary>
        public override GameItem CloneItem()
        {
            return new GameItemElement(this);
        }

        public override void Destroy()
        {
            if (!nodeDestroyed && handler != null)
            {
                nodeDestroyed = true;
                Object.Destroy(handler.gameObject);
                handler = null;
            }
            base.Destroy();
        }
    }
}
