using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// 全局渲染服务。对应原游戏 RenderHandler（603 行）。
    ///
    /// 原版的两个前提我们没有：
    ///  1. 它从 Resources 图集里取色块（grid_red / border_white / inside…），我们一张图都没有；
    ///  2. 它有 renderNodePrefab / renderNodeTextPrefab 两个预制体。
    ///
    /// 处理方式：
    ///  · 色块 —— 运行时用 Texture2D 生成（16×16 点采样、Point 过滤），效果等价；
    ///  · 预制体 —— 允许留空，留空时用代码建节点（结构一致，仍然只有「图节点 / 文字节点」两种）。
    ///
    /// 四个根节点（windowRoot / tempRoot / overlayRoot / scenesRoot）与绘制顺序一致，
    /// 拖拽时把元素挂到 overlayRoot 就压在所有窗口之上，这是原版的做法。
    /// </summary>
    public class RenderHandler : MonoBehaviour
    {
        /// <summary>原版调色板，数值就是 0xRRGGBB（十进制写法照抄，改颜色请按十六进制换算）。</summary>
        public enum ColorPalette
        {
            None = -1,
            White = 12895408,
            VeryLightGray = 11058895,
            LightGray = 8624059,
            Gray = 8950922,
            DarkGray = 5198736,
            VeryDarkGray = 4275576,
            Black = 2297671,
            LightPurple = 11567781,
            Purple = 10312861,
            DarkPurple = 8407419,
            VeryLightRed = 12822958,
            LightRed = 12615037,
            Red = 12472652,
            DarkRed = 9454675,
            VeryDarkRed = 6502234,
            LightOrange = 12092762,
            Orange = 11362567,
            DarkOrange = 8932401,
            LightYellow = 9672266,
            Yellow = 8877056,
            DarkYellow = 6511905,
            VeryLightGreen = 10533268,
            LightGreen = 8035658,
            Green = 5538048,
            DarkGreen = 4875297,
            VeryDarkGreen = 4212545,
            LightTurquoise = 4366987,
            Turquoise = 35154,
            DarkTurquoise = 1206625,
            VeryLightCyan = 8699076,
            LightCyan = 4367018,
            Cyan = 35216,
            DarkCyan = 1206656,
            VeryDarkCyan = 2378096,
            LightBlue = 4365501,
            Blue = 31927,
            DarkBlue = 1204883,
            EGreen = 8698449,
            ERed = 10177085,
        }

        /// <summary>高亮语义色。原版就这六种，红＝收回/不可放，绿＝可用，蓝＝可放入其它容器。</summary>
        public enum BackgroundColor
        {
            None = -1,
            Red,
            Green,
            Blue,
            White,
            Black,
            Tan,
        }

        /// <summary>同一种色的三种画法：格状、整块、只描边。</summary>
        public enum BackgroundType
        {
            Grid,
            Smooth,
            Border,
        }

        public static RenderHandler current;

        [Header("可选：留空则用代码建节点 / 生成色块")]
        public Canvas windowUICanvas;
        public GameObject renderNodePrefab;
        public GameObject renderNodeTextPrefab;

        [Header("可选：文字用的中文字体（留空则自动找 Resources/PSFont）")]
        [Tooltip("TMP 的默认字体没有中文字形，不换就是一片豆腐块。这里拖一个 TMP_FontAsset 进来即可；" +
                 "或者把 ttf 放到 Assets/PSInventory/Resources/ 下改名 PSFont，代码会运行时生成动态 SDF。")]
        public TMPro.TMP_FontAsset uiFont;

        [Header("四个父级根：留空则运行时代建；prefab 里指定则直接用场景节点")]
        public GameObject scenesRootObject;
        public GameObject windowRootObject;
        public GameObject tempRootObject;
        public GameObject overlayRootObject;

        public TreeNodeRender windowRoot { get; private set; }
        public TreeNodeRender tempRoot { get; private set; }
        public TreeNodeRender overlayRoot { get; private set; }
        public TreeNodeRender scenesRoot { get; private set; }

        public Color textColorWhite = new Color32(168, 190, 207, 255);
        public Color textColorRed = new Color32(213, 210, 184, 255);
        public Color textColorDarkRed = new Color32(99, 55, 90, 255);

        /// <summary>1×1 纯白：所有纯色块都用它 + Image.color 上色。</summary>
        public Sprite whiteSquare { get; private set; }
        /// <summary>16×16 一格：底色 + 1px 描边，做网格背景用。</summary>
        public Sprite gridCell { get; private set; }
        /// <summary>16×16 空心中框：只画四条边，做容器内描边用。</summary>
        public Sprite frameCell { get; private set; }

        private static readonly HashSet<string> warnedSprites = new HashSet<string>();

        // ─────────── 生命周期 ───────────

        private void Awake()
        {
            current = this;
            BuildSprites();
            BuildRoots();
        }

        /// <summary>场景里没有 RenderHandler 时，按 Canvas 现场搭一个。</summary>
        public static RenderHandler EnsureCurrent(Canvas canvas)
        {
            if (current != null)
            {
                // 从 prefab 来的 RenderHandler 是「先于 Canvas 存在」的（Awake 时还不知道
                // 自己最终挂在哪个画布下，比如现在这个画布是 UIFrame 运行时建的），
                // 这里顺手把引用补上。
                if (current.windowUICanvas == null) current.windowUICanvas = canvas;
                return current;
            }
            if (canvas == null) return null;

            var go = new GameObject("RenderHandler", typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var rh = go.AddComponent<RenderHandler>();
            rh.windowUICanvas = canvas;
            rh.BuildSprites();
            rh.BuildRoots();
            current = rh;
            return rh;
        }

        /// <summary>
        /// 四个父级根。原版是挂在 RenderHandler 预制体下面的四个空节点（截图里能看到层级），
        /// 所以这里优先「绑定 prefab 里已经摆好的节点」；没有才现场建。
        /// 绑定不改变它们的父级与 RectTransform —— 层级与顺序由 prefab 决定。
        /// </summary>
        private void BuildRoots()
        {
            if (tempRoot != null) return;

            scenesRoot = BindRoot("Root (Scenes)", scenesRootObject);
            windowRoot = BindRoot("Root (Windows)", windowRootObject);
            tempRoot = BindRoot("Root (Temp)", tempRootObject);
            overlayRoot = BindRoot("Root (Overlay)", overlayRootObject);

            if (scenesRoot == null || windowRoot == null || tempRoot == null || overlayRoot == null)
            {
                Debug.LogError("[PSInventory] 四个根节点没有建起来，UI 不会显示。");
            }
        }

        private TreeNodeRender BindRoot(string name, GameObject host)
        {
            if (host != null)
            {
                var existing = host.GetComponent<TreeNodeRender>();
                if (existing == null) existing = host.AddComponent<TreeNodeRender>();
                return existing.CacheComponents();
            }

            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0f, 1f);

            var node = go.AddComponent<TreeNodeRender>();
            return node.CacheComponents();
        }

        // ─────────── 色块 ───────────

        private int builtGridSize = -1;

        private void BuildSprites()
        {
            int g = Mathf.Max(4, UISettings.gridSize);
            if (whiteSquare != null && builtGridSize == g) return;
            builtGridSize = g;

            // whiteSquare 是 1×1，和格宽无关，建一次就够 —— 而且重建它会让已经
            // 引用旧 sprite 的 Image 全部失效，所以只在没有的时候建。
            if (whiteSquare == null)
                whiteSquare = MakeSprite(1, 1, new Color32(255, 255, 255, 255), new Color32(0, 0, 0, 0), 0, "ps_white");

            // frameCell 是按 g×g 画的 1px 边框，格宽变了必须重画，否则被拉伸成 1.5px。
            // 旧的不销毁：可能有 Image 还挂着它，销毁会渲染成白块。这类贴图很小
            // （g×g×4 字节），而且是编辑器调参才会触发，漏一点比画面出错划算。
            gridCell = MakeSprite(g, g, UISettings.cellBackground, UISettings.cellBorder, 1, "ps_grid_cell");
            // 九宫格边框：border 四边各 1px，配合 Image.Type.Sliced 拉伸时边框永远是 1px，
            // 不会被拉成 20px 粗。拖拽高亮的描边（BackgroundType.Border）就用它。
            frameCell = MakeSprite(g, g, new Color32(0, 0, 0, 0), UISettings.cellBorder, 1, "ps_frame_cell",
                                   new Vector4(1f, 1f, 1f, 1f));
        }

        /// <summary>Play 中改 gridSize 之后重画色块贴图。由 InventoryPanel 调，别自己乱调。</summary>
        public void RebuildSprites()
        {
            BuildSprites();
        }

        private static Sprite MakeSprite(int w, int h, Color32 fill, Color32 border, int borderPx, string name,
                                         Vector4 spriteBorder = default(Vector4))
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;

            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool onBorder = borderPx > 0 &&
                                    (x < borderPx || y < borderPx || x >= w - borderPx || y >= h - borderPx);
                    px[y * w + x] = onBorder ? border : fill;
                }
            }
            tex.SetPixels32(px);
            tex.Apply();

            Sprite sprite;
            if (spriteBorder == default(Vector4))
            {
                sprite = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f, 0,
                                       SpriteMeshType.FullRect);
            }
            else
            {
                // 带 border 的 sprite 才能被 Image.Type.Sliced 正确拉伸
                sprite = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f, 0,
                                       SpriteMeshType.FullRect, spriteBorder);
            }
            sprite.name = name;
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }

        // ─────────── 图标资源 ───────────

        /// <summary>名字 → Sprite。找不到也缓存（value 为 null），免得每次都去 AssetDatabase 里翻。</summary>
        private static readonly Dictionary<string, Sprite> spriteCache = new Dictionary<string, Sprite>();

        /// <summary>
        /// 按名字找一张 Sprite。查找顺序：
        ///   ① Resources/{name}
        ///   ② Resources/ItemIcons/{name}
        ///   ③ 编辑器：在整个 Assets 里找同名的 png（AssetDatabase.FindAssets 是模糊匹配，
        ///      所以拿到路径后必须复核文件名，否则 "1ml" 会命中 "1ml_alt"）
        /// 都找不到返回 null，调用方回落成色块。
        ///
        /// 正式项目里图标应该挂在 ItemDefinition.sprite 上（对象引用，打包后不依赖任何路径），
        /// 这条路只是给"图还没拖进资产"和快速试图用的。
        /// </summary>
        public static Sprite TryLoadSprite(string name)
        {
            return TryLoadSprite(name, warn: true);
        }

        /// <param name="warn">
        /// 找不到时要不要打 warning。液面层那种"图还没画"的正常缺失传 false ——
        /// 每件容器刷一条 warning 会把 Console 变成噪音，真正的错误反而被淹掉。
        /// </param>
        public static Sprite TryLoadSprite(string name, bool warn)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (spriteCache.TryGetValue(name, out Sprite cached)) return cached;

            Sprite found = Resources.Load<Sprite>(name);
            if (found == null) found = Resources.Load<Sprite>("ItemIcons/" + name);

#if UNITY_EDITOR
            if (found == null) found = LoadSpriteFromAssetDatabase(name);
#endif

            spriteCache[name] = found;

            if (found == null && warn && warnedSprites.Add("icon:" + name))
            {
                Debug.LogWarning("[PSInventory] 找不到图标 '" + name + "'。核对一下 " + IconHint + name +
                                 ".png 在不在、有没有导入成 Sprite。找不到就会一直显示成色块。");
            }
            return found;
        }

        /// <summary>只是给上面那条日志用的路径提示。</summary>
        private const string IconHint = "Assets/Art/Sprite/";

        /// <summary>清缓存。编辑器里换过图之后调一下。</summary>
        public static void ClearSpriteCache()
        {
            spriteCache.Clear();
            warnedSprites.Clear();
        }

#if UNITY_EDITOR
        /// <summary>工程里放图标的目录。改目录要同步改 IconHint。</summary>
        private const string EditorIconFolder = IconHint;

        private static Sprite LoadSpriteFromAssetDatabase(string name)
        {
            // 先按约定目录直连 —— 比 FindAssets 快，也不受中文文件名模糊匹配的影响
            Sprite direct = LoadSpriteAt(EditorIconFolder + name + ".png", name);
            if (direct != null) return direct;

            string[] guids = UnityEditor.AssetDatabase.FindAssets(name + " t:Sprite");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);

                // FindAssets 是模糊匹配："1ml" 会命中 "1ml_alt"，所以必须复核文件名
                if (System.IO.Path.GetFileNameWithoutExtension(path) != name) continue;

                Sprite hit = LoadSpriteAt(path, name);
                if (hit != null) return hit;
            }
            return null;
        }

        private static Sprite LoadSpriteAt(string path, string name)
        {
            // 情况一：Single 模式。LoadAssetAtPath 直接给出整张画布的 sprite —— 最理想的情形。
            Sprite sprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite != null && IsWholeTexture(sprite))
            {
                ForcePointFilter(sprite);
                return sprite;
            }

            // 情况二：Multiple 模式。主资产是 Texture2D，sprite 是子资源，得翻出来。
            // 注意有的 Unity 版本里 LoadAssetAtPath 会顺带返回第一片切片 —— 上面那个
            // IsWholeTexture 判断就是为了挡住它：拿 8×20 的切片去填 16×32 的格子，
            // 横竖各被拉伸一次，画面就又"膨胀"回原样了。
            UnityEngine.Object[] all = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path);
            Sprite only = null;
            int count = 0;
            for (int j = 0; j < all.Length; j++)
            {
                Sprite s = all[j] as Sprite;
                if (s == null) continue;
                count++;
                only = s;
            }

            // 一张 png 里只有一片 —— 那它就是个单图标，切片框只是导出工具顺手画的
            if (count == 1 && only != null)
            {
                ForcePointFilter(only);
                return ExpandToWholeTexture(only, name);
            }
            return null;
        }

        /// <summary>sprite 的 rect 是不是就等于整张贴图。是 → 显示时不会被拉伸。</summary>
        private static bool IsWholeTexture(Sprite s)
        {
            if (s == null || s.texture == null) return false;
            Rect r = s.rect;
            return r.x == 0f && r.y == 0f
                && Mathf.Approximately(r.width, s.texture.width)
                && Mathf.Approximately(r.height, s.texture.height);
        }

        /// <summary>
        /// 像素画必须点采样。贴图的 filterMode 在 .meta 里配（这批都改成了 Point/不压缩），
        /// 这里再兜一次：如果哪天有人把图重新导成 Bilinear，画面会立刻糊成一团，
        /// 而且在 Inspector 里很难一眼看出来是采样问题。
        /// </summary>
        private static void ForcePointFilter(Sprite s)
        {
            if (s != null && s.texture != null && s.texture.filterMode != FilterMode.Point)
                s.texture.filterMode = FilterMode.Point;
        }

        /// <summary>
        /// 把"被切过片的单张图"还原成整张画布。
        ///
        /// 现场情况：Assets/Art/Sprite 下那批 16×32 的图标被导出工具切成了 8×20 的内容框
        /// （rect x=5 y=3 w=8 h=20）。直接拿来显示只会画出那 8×20 的一小块，
        /// 再被 Image 拉伸到 16×32 —— 又变形又丢边距。物品图标要的是整张画布。
        ///
        /// 只在"这张图里只有一片 sprite"时走这条路；真正的图集（多片）不碰。
        /// 注意：Sprite.Create 出来的对象不属于任何资产，存不进 ScriptableObject，
        /// 所以「绑定贴图」要能持久化就必须先把图导成 Single 模式（现在是 Single）。
        /// </summary>
        private static Sprite ExpandToWholeTexture(Sprite slice, string name)
        {
            Texture2D tex = slice.texture;
            if (tex == null) return slice;

            var sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                                       new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        }
#endif

        public static Sprite LoadFromAtlas(string atlasPath, string name)
        {
            Sprite found = TryLoadSprite(name);
            if (found != null) return found;

            if (warnedSprites.Add(atlasPath + "/" + name))
            {
                Debug.LogWarning("[PSInventory] 找不到图标 '" + name + "'（图集参数 '" + atlasPath +
                                 "' 只作日志用），先用白色块代替。");
            }
            return current != null ? current.whiteSquare : null;
        }

        public static Sprite TryLoadFromAtlas(string atlasPath, string name)
        {
            return TryLoadSprite(name);
        }

        // ─────────── 高亮 ───────────

        public void SetHighlightColor(Image image, BackgroundColor color, BackgroundType type)
        {
            if (image == null) return;
            if (color == BackgroundColor.None)
            {
                image.enabled = false;
                return;
            }

            image.sprite = type == BackgroundType.Border ? frameCell : whiteSquare;
            image.type = Image.Type.Simple;
            image.color = GetBackgroundColor(color, type);
            image.enabled = true;
        }

        public static Color32 GetBackgroundColor(BackgroundColor color, BackgroundType type)
        {
            byte a = type == BackgroundType.Smooth ? (byte)210
                   : type == BackgroundType.Border ? (byte)255
                   : (byte)140;

            switch (color)
            {
                case BackgroundColor.Red: return new Color32(232, 84, 84, a);
                case BackgroundColor.Green: return new Color32(110, 200, 130, a);
                case BackgroundColor.Blue: return new Color32(92, 148, 214, a);
                case BackgroundColor.White: return new Color32(226, 232, 240, a);
                case BackgroundColor.Black: return new Color32(12, 14, 18, a);
                case BackgroundColor.Tan: return new Color32(200, 180, 140, a);
                default: return new Color32(0, 0, 0, 0);
            }
        }

        // ─────────── 射线反查：命中的是元素，不是格子 ───────────

        /// <summary>沿父链找最近的 T 类型元素（窗口也算）。</summary>
        public static T RaycastFindParentElement<T>(Vector2 screenPosition, TreeNodeRender ignore = null)
        {
            if (EventSystem.current == null) return default(T);

            var eventData = new PointerEventData(EventSystem.current) { position = screenPosition };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);

            for (int i = 0; i < hits.Count; i++)
            {
                var node = hits[i].gameObject.GetComponent<TreeNodeRender>();
                if (node != null && node != ignore) return node.FindParentElement<T>();
            }
            return default(T);
        }

        /// <summary>只认节点自己挂的元素，不再往上找。</summary>
        public static T RaycastElement<T>(Vector2 screenPosition, TreeNodeRender ignore = null)
        {
            if (EventSystem.current == null) return default(T);

            var eventData = new PointerEventData(EventSystem.current) { position = screenPosition };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);

            for (int i = 0; i < hits.Count; i++)
            {
                var node = hits[i].gameObject.GetComponent<TreeNodeRender>();
                if (node == null || node == ignore) continue;

                var element = node.FindParentElement();
                if (element is T) return (T)element;
            }
            return default(T);
        }

        // ─────────── 临时根（拖拽用）───────────

        public RectTransform GetTempTransform()
        {
            return tempRoot.rectTransform;
        }

        public void ResetTempTransform()
        {
            var rt = tempRoot.rectTransform;
            rt.sizeDelta = Vector2.zero;
            rt.pivot = new Vector2(0f, 1f);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
        }

        // ─────────── 富文本上色（tooltip 用）───────────

        public static string GetStringFromColorPalette(ColorPalette color)
        {
            return "#" + ((int)color).ToString("x6");
        }

        public static Color32 GetColorFromPalette(ColorPalette color)
        {
            int v = (int)color;
            byte r = (byte)((v >> 16) & 0xFF);
            byte g = (byte)((v >> 8) & 0xFF);
            byte b = (byte)(v & 0xFF);
            return new Color32(r, g, b, 255);
        }

        public static string ApplyRichTextColorTag(string text, ColorPalette color)
        {
            if (color == ColorPalette.None) return text;
            return "<color=" + GetStringFromColorPalette(color) + ">" + text + "</color>";
        }
    }
}
