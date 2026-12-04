using System.Collections.Generic;
using PSInventory.Core;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PSInventory.UI
{
    /// <summary>
    /// 关卡选择界面。读 <see cref="LevelCatalog"/> 动态生成关卡按钮 ——
    /// 加一关只在表里加一行，不用改场景、不用改代码。
    ///
    /// 场景节点（由 Editor 工具生成，都在 Canvas 下）：
    ///   Title                 标题文字
    ///   ButtonContainer       关卡按钮的父节点（VerticalLayoutGroup 自动排）
    ///   BackButton            返回开始页
    ///   EmptyHint             表为空时显示的提示
    ///
    /// 没美术图：按钮背景用 LevelDefinition.tint 的色块，文字用 TMP 默认字体。
    /// 渲染层和游戏内物品共用一条规矩 —— 没图就用颜色区分。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LevelSelectController : MonoBehaviour
    {
        [Header("场景 UI")]
        [SerializeField] private RectTransform buttonContainer;
        [SerializeField] private Button backButton;
        [SerializeField] private GameObject emptyHint;
        [SerializeField] private TextMeshProUGUI titleText;

        [Header("配置")]
        [Tooltip("开始页场景名，返回按钮用。")]
        [SerializeField] private string menuSceneName = "StartMenu";

        [Tooltip("关卡按钮预制体。留空则用代码造一个简易按钮（色块 + 两行文字）。")]
        [SerializeField] private GameObject levelButtonPrefab;

        private readonly List<GameObject> spawned = new List<GameObject>();

        private void Awake()
        {
            // 数据入口不依赖场景加载顺序：资产没被 Bootstrap 装过时，这里兜底装一次。
            if (LevelDirectory.All.Count == 0) LevelDirectory.Load(LevelCatalogSeed.Build());

            if (backButton != null) backButton.onClick.AddListener(BackToMenu);

            if (titleText != null) titleText.text = "选择关卡";
            BuildButtons();
        }

        private void OnDestroy()
        {
            for (int i = 0; i < spawned.Count; i++)
                if (spawned[i] != null) Destroy(spawned[i]);
            spawned.Clear();
        }

        private void BuildButtons()
        {
            for (int i = 0; i < spawned.Count; i++)
                if (spawned[i] != null) Destroy(spawned[i]);
            spawned.Clear();

            List<LevelDefinition> levels = LevelDirectory.Sorted();
            if (emptyHint != null) emptyHint.SetActive(levels.Count == 0);

            Layout(levels.Count);

            for (int i = 0; i < levels.Count; i++)
                SpawnButton(levels[i]);
        }

        // 卡片尺寸和间距都是写死的（见 BuildSimpleButton / SpawnButton），改一处就得两处一起改，
        // 所以提到这里当常量用。
        private const float CardWidth = 360f;
        private const float CardHeight = 74f;
        private const float CardStep = 82f;   // 卡片间距 = 高度 + 8 的缝
        private const float ColumnGap = 16f;
        private const int OneColumnMax = 5;   // 容器高 420 是照 5 张算的：14 + 4×82 + 74 = 416

        private int layoutColumns = 1;
        private int layoutRows = 1;

        /// <summary>
        /// 决定摆成几列。<b>一列装 5 张就是上限</b> —— 容器的 420 高度、返回按钮的 -300 位置
        /// 都是场景里写死的，第六张卡片会直接压在「返回开始页」上（而且不报错，纯粹难看）。
        ///
        /// 所以超过 5 关就排成两列：6 关 = 3 行 × 2 列，高度反而只用 240，
        /// 横向还有 1648 的余量（卡片 360 宽，两列 736）。
        /// 再往上（超过 10 关）两列也会顶到 5 行，到那时该换滚动列表了 —— 这里只做到双列。
        /// </summary>
        private void Layout(int count)
        {
            layoutColumns = count <= OneColumnMax ? 1 : 2;
            layoutRows = count <= 0 ? 1 : Mathf.CeilToInt(count / (float)layoutColumns);

            if (buttonContainer != null && layoutColumns > 1)
            {
                float width = layoutColumns * CardWidth + (layoutColumns - 1) * ColumnGap;
                buttonContainer.sizeDelta = new Vector2(width, buttonContainer.sizeDelta.y);
            }
        }

        /// <summary>
        /// 造一张关卡卡片。不用 prefab 也能跑 —— 这工具要的是"能选关"，不是精美 UI。
        /// 不用 LayoutGroup：按钮位置在这里按序号算 Y 坐标，省掉一个组件的 guid 依赖，
        /// 场景里只要一个空 RectTransform 当容器就行（手写场景 YAML 时少一类组件引用）。
        /// </summary>
        private void SpawnButton(LevelDefinition def)
        {
            GameObject go;
            if (levelButtonPrefab != null)
            {
                go = Instantiate(levelButtonPrefab, buttonContainer);
            }
            else
            {
                go = BuildSimpleButton(def);
            }

            // 按序号排行列：先填满一列再换列（列表顺序和 order 一致，读起来才不会跳）。
            // 一列时 column = 0，退化成原来的"往下每张退 82px"。
            RectTransform rt = go.GetComponent<RectTransform>();
            if (rt != null)
            {
                int index = spawned.Count;
                int column = layoutRows > 0 ? index / layoutRows : 0;
                int row = layoutRows > 0 ? index % layoutRows : index;

                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);

                // 列的横坐标以容器中心为 0 向两边摊开：两列时是 ±(360+16)/2。
                float x = (column - (layoutColumns - 1) * 0.5f) * (CardWidth + ColumnGap);
                rt.anchoredPosition = new Vector2(x, -14f - row * CardStep);
            }

            if (def.locked)
            {
                Button btn = go.GetComponent<Button>();
                if (btn != null) btn.interactable = false;
            }
            else
            {
                // 捕获局部变量：for 循环里直接闭包 def 会拿到最后一个关卡。
                LevelDefinition captured = def;
                Button btn = go.GetComponent<Button>();
                if (btn != null) btn.onClick.AddListener(delegate { EnterLevel(captured); });
            }

            spawned.Add(go);
        }

        private GameObject BuildSimpleButton(LevelDefinition def)
        {
            var go = new GameObject("Level_" + def.id, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(buttonContainer, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(CardWidth, CardHeight);

            var img = go.GetComponent<Image>();
            img.color = def.tint;

            // 现场 new 出来的 TMP 组件<b>没有字体</b> —— 它拿到的是 TMP 的默认字体
            // （LiberationSans），那个字体一个中文字形都没有。表现不是报错，是
            // "卡片上有色块、上面一个字也看不见"：中文全空白，只剩副标题里几个英文单词。
            // 和 LevelHud 一样，统一贴 PSFont（运行时 SDF，序列化不进 prefab，所以必须在这贴）。
            TMP_FontAsset font = PSFont.Resolve();

            var btn = go.GetComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.disabledColor = new Color(0.4f, 0.4f, 0.4f, 0.7f);
            colors.fadeDuration = 0.08f;
            btn.colors = colors;
            btn.targetGraphic = img;

            // 第一行的名字
            var nameGo = new GameObject("Name", typeof(RectTransform), typeof(TextMeshProUGUI));
            nameGo.transform.SetParent(go.transform, false);
            var nameRt = nameGo.GetComponent<RectTransform>();
            Stretch(nameRt, 14f, 44f, 8f, 6f);
            var nameTxt = nameGo.GetComponent<TextMeshProUGUI>();
            nameTxt.text = def.displayName;
            if (font != null) nameTxt.font = font;
            nameTxt.fontSize = 22f;
            nameTxt.color = new Color32(20, 26, 34, 255);
            nameTxt.alignment = TextAlignmentOptions.MidlineLeft;
            nameTxt.raycastTarget = false;
            nameTxt.textWrappingMode = TextWrappingModes.NoWrap;
            nameTxt.overflowMode = TextOverflowModes.Ellipsis;

            // 第二行的副标题
            var subGo = new GameObject("Subtitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            subGo.transform.SetParent(go.transform, false);
            var subRt = subGo.GetComponent<RectTransform>();
            Stretch(subRt, 14f, 24f, 8f, 32f);
            var subTxt = subGo.GetComponent<TextMeshProUGUI>();
            subTxt.text = def.locked ? "未解锁" : (def.subtitle ?? "");
            if (font != null) subTxt.font = font;
            subTxt.fontSize = 12f;
            subTxt.color = new Color32(40, 48, 58, 210);
            subTxt.alignment = TextAlignmentOptions.MidlineLeft;
            subTxt.raycastTarget = false;
            subTxt.textWrappingMode = TextWrappingModes.NoWrap;
            subTxt.overflowMode = TextOverflowModes.Ellipsis;

            // 第三行：这一关的阈值。没有阈值的关（沙盒）写"自由探索"。
            // 单独一行而不是塞进副标题：副标题是流程说明（长），阈值是判定条件（短），
            // 混在一行会被 360px 的宽度截掉后半截 —— 而截掉的正好是"要做什么"。
            var goalGo = new GameObject("Goal", typeof(RectTransform), typeof(TextMeshProUGUI));
            goalGo.transform.SetParent(go.transform, false);
            var goalRt = goalGo.GetComponent<RectTransform>();
            Stretch(goalRt, 14f, 6f, 8f, 52f);
            var goalTxt = goalGo.GetComponent<TextMeshProUGUI>();
            string goal = LevelGoal.Describe(def);
            goalTxt.text = goal != null ? "→ " + goal : "→ 自由探索";
            if (font != null) goalTxt.font = font;
            goalTxt.fontSize = 13f;
            goalTxt.color = new Color32(28, 36, 44, 255);
            goalTxt.alignment = TextAlignmentOptions.MidlineLeft;
            goalTxt.raycastTarget = false;
            goalTxt.textWrappingMode = TextWrappingModes.NoWrap;
            goalTxt.overflowMode = TextOverflowModes.Ellipsis;

            return go;
        }

        private static void Stretch(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private void EnterLevel(LevelDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.sceneName)) return;

            // 先记下"要进哪一关"，再切场景 —— 顺序反了的话，新场景的 OnCreated
            // 会在 id 还没写进去的时候就跑，那一关的配货单就套不上。
            // 这不是"传参"，切场景没有参数可传；它是跨场景的一块小黑板（见 LevelRuntime）。
            LevelRuntime.Enter(def.id);

            SceneManager.LoadScene(def.sceneName);
        }

        private void BackToMenu()
        {
            // 回菜单等于放弃这一关。不清的话，下次从编辑器直接按 Play、
            // 或者从别的入口进来，会带着上一关的配货单，看起来像"关卡内容串了"。
            LevelRuntime.Clear();

            if (string.IsNullOrEmpty(menuSceneName)) return;
            SceneManager.LoadScene(menuSceneName);
        }
    }
}
