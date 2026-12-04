using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using PSInventory.Core;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PSInventory.UI
{
    /// <summary>
    /// 关卡顶栏：一条从屏幕左缘横过来的通栏，写这一关叫什么、阈值是什么、达没达成；
    /// 右端带「返回选关」和「下一个周期」两颗按钮。
    ///
    /// ── 节点从哪来 ──
    /// 全部来自 <c>Resources/LevelUI/LevelHud.prefab</c>（Tools/深空当铺 里生成）。
    /// 代码**只做绑定**：挂到画布、贴字体、接按钮、刷文字。层级、锚点、颜色都在 prefab 里，
    /// 所以调位置不用改代码。以前还有一条"prefab 缺失就现场 new"的兜底，已经删掉 ——
    /// 两套布局必然漂移，而且兜底那份永远没人调、也没人测。现在缺 prefab 会明确报错。
    ///
    /// ── 为什么返回按钮长在这块顶栏上，而不是自己单独一颗 ──
    /// 它的显隐条件和顶栏完全同一条：<see cref="LevelRuntime.current"/> 为 null
    /// （编辑器里直接按 Play，没经过选关）就整块藏起 —— 单独一颗按钮就得把
    /// 这条判断抄一遍，两处迟早走岔。而且从布局上说，"这关是什么"和"离开这关"
    /// 本来就是同一块信息的一对出口。
    ///
    /// ── 为什么每 0.4 秒扫一次而不是实时 ──
    /// <see cref="LevelGoal.CountOf"/> 要遍历全场（背包 + 机器槽 + 嵌套背包）。
    /// 每帧扫是白烧 CPU：产物出现的那一刻玩家还得自己走过去看，差 0.4 秒无感。
    /// 但也不能更慢 —— 达成时顶栏要"立刻"变色，超过半秒就像卡住了。
    /// </summary>
    [DisallowMultipleComponent]
    public class LevelHud : MonoBehaviour
    {
        /// <summary>选关场景名。和 LevelSelectController 所在的场景、StartMenu 的 gameSceneName 同一个。</summary>
        private const string LevelSelectSceneName = "LevelSelect";

        /// <summary>预制体路径（Resources 下）。节点和锚点都在资产里。</summary>
        private const string PrefabPath = "LevelUI/LevelHud";

        private const float PollSeconds = 0.4f;

        // ── 开场动画 ──
        // 显示几秒 → 整块信息板向右滑出并淡出。用 DOTween（Plugins/Demigiant），
        // 不用 Feel 的 MMFeedbacks：一行 DOFade 搞定的事，不值得为一个 prefab 引一套反馈系统。
        private const float TitleHoldSeconds = 2.4f;
        private const float TitleSlideSeconds = 0.8f;
        private const float TitleSlideDistance = 90f;

        /// <summary>prefab 里连好的引用。缺任何一个都说明 prefab 没接好，见 <see cref="Awake"/>。</summary>
        [Header("prefab 引用（由 LevelUiPrefabBuilder 自动连）")]
        [SerializeField] private TMP_Text titleLabel;
        [SerializeField] private TMP_Text goalLabel;
        [SerializeField] private CanvasGroup titleGroup;
        [SerializeField] private Image background;
        [SerializeField] private Button backButton;

        private RectTransform titleRt;
        private RectTransform goalRt;

        /// <summary>
        /// 信息板 = <see cref="background"/> 所在的那个节点。prefab 里 Title / Goal 都长在它下面，
        /// 所以"整块向右抽走"只是移动这一个节点，标题和目标自动跟着走。
        /// </summary>
        private RectTransform panelRt;

        /// <summary>信息板整体的透明度。挂在板子上，标题和目标一次淡完，不用各自算。</summary>
        private CanvasGroup panelGroup;

        // 三个节点的 prefab 原位。动画的起点和终点都从这里算 ——
        // 以前是写死 (0,-3) / (0,-21)，prefab 一挪位置，进关瞬间就"啪"地跳到屏幕边上。
        private Vector2 panelHome;
        private Vector2 titleHome;
        private Vector2 goalHome;

        /// <summary>标题是不是长在信息板里。是 → 整块一起走；不是 → 退回"标题自己滑、目标补位"。</summary>
        private bool titleInsidePanel;

        /// <summary>这一关的标题动画播过没有。进新关卡（id 变了）会重播。</summary>
        private string titlePlayedForId;
        private Coroutine titleIntro;

        private float nextPoll;

        /// <summary>
        /// 视觉当前是开还是关。留意<b>不能</b>用 <c>gameObject.SetActive(false)</c> 来藏：
        /// 组件就挂在这块节点上，关掉它 Update 也停了，之后再进关就永远不会亮回来。
        /// 所以藏的是它的子节点（Background / Title / Goal / 两颗按钮）。
        /// </summary>
        private bool visualsOn = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoSpawn()
        {
            // 不能"只在启动时生成一次"，原因见 Attach()：
            // 挂到关卡画布之后它就变成场景对象的子节点，DontDestroyOnLoad 不再保护它，
            // 换场景会连它一起销毁 —— 于是第二关开始整块顶栏消失（第一关有、后面没有）。
            // 所以每次场景加载完都检查一遍，没了就补一个。
            // 先 -= 再 +=，防止编辑器里反复 Play / 域不重载时越挂越多。
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;

            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // 还在就别重复建：场景自己摆了一份、或上一次的实例没赶上销毁，都跳过
            if (FindAnyObjectByType<LevelHud>() != null) return;
            Spawn();
        }

        private static void Spawn()
        {
            var prefab = Resources.Load<GameObject>(PrefabPath);
            if (prefab == null)
            {
                Debug.LogError("[LevelHud] 找不到 " + PrefabPath + ".prefab，关卡顶栏不会出现。" +
                               "先在 Tools/深空当铺 里点「搭建关卡 UI 预制体」。");
                return;
            }

            var instance = Instantiate(prefab);
            instance.name = "LevelHud (关卡目标)";
            DontDestroyOnLoad(instance);
        }

        private void Awake()
        {
            if (titleLabel == null || goalLabel == null || backButton == null)
            {
                Debug.LogError("[LevelHud] prefab 引用没连全（关卡名 / 目标 / 返回按钮），" +
                               "顶栏不会工作。重新跑一次 Tools/深空当铺/搭建关卡 UI 预制体。", this);
                enabled = false;
                return;
            }

            titleRt = (RectTransform)titleLabel.transform;
            goalRt = (RectTransform)goalLabel.transform;
            if (titleGroup == null) titleGroup = titleLabel.GetComponent<CanvasGroup>();

            // 底色跟皮肤走：prefab 里存的是出厂色，UISettings 换过就重刷一遍。
            if (background != null)
            {
                background.color = UISettings.panelBackground;

                panelRt = background.rectTransform;
                panelHome = panelRt.anchoredPosition;

                // 板子上没有 CanvasGroup 就补一个：淡出要连标题和目标一起淡，
                // Image 的 DOFade 只作用于它自己，管不到子节点。
                panelGroup = background.GetComponent<CanvasGroup>();
                if (panelGroup == null) panelGroup = background.gameObject.AddComponent<CanvasGroup>();
            }

            titleHome = titleRt.anchoredPosition;
            goalHome = goalRt.anchoredPosition;
            titleInsidePanel = panelRt != null && titleRt.IsChildOf(panelRt);

            // 字体是运行时 SDF（PSFont.Resolve 里 CreateFontAsset 出来的对象，不是资产），
            // 序列化不进 prefab —— 所以 prefab 里 TMP 的 font 是空的，必须在这里统一贴。
            TMP_FontAsset font = PSFont.Resolve();
            if (font != null)
            {
                TMP_Text[] texts = GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < texts.Length; i++) texts[i].font = font;
            }

            backButton.onClick.RemoveListener(BackToLevelSelect);   // 防重复挂
            backButton.onClick.AddListener(BackToLevelSelect);
        }

        private void Start()
        {
            // 挂画布放在 Start：InventoryPanel 的 Canvas 在 Start 里才建，
            // 而本节点是场景加载时实例化的常驻对象，早一帧没有可挂的父节点。
            Attach();
        }

        private void Update()
        {
            // 画布可能比本节点晚建（或重建），没挂上就一直等 —— 代价是一次 SetParent 判断
            if (transform.parent == null)
            {
                Attach();
                if (transform.parent == null) return;
            }

            if (Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + PollSeconds;

            Refresh();
        }

        private void Attach()
        {
            InventoryPanel panel = InventoryPanel.current;
            if (panel == null || panel.canvas == null) return;

            // 留意：prefab 根节点上没有 Canvas，必须先挂到某个画布下才渲染。
            // 而 SetParent 之后它就不再是 DontDestroyOnLoad 根对象了（Unity 只保护根），
            // 换场景会跟着关卡一起被销毁 —— 所以 AutoSpawn 每次场景加载后都要重新补一个。
            transform.SetParent(panel.canvas.transform, false);
            Refresh();
        }

        private void BackToLevelSelect()
        {
            // 和 LevelSelectController.BackToMenu 同一条规矩：离开就是放弃这一关。
            // 不清的话，下一次不经选关进来的局会带着这一关的配货单，看着像"内容串了"。
            LevelRuntime.Clear();

            SceneManager.LoadScene(LevelSelectSceneName);
        }

        private void Refresh()
        {
            if (titleLabel == null || goalLabel == null) return;

            LevelDefinition level = LevelRuntime.current;

            // 不是从选关界面进来的（编辑器里直接按 Play 调这一关）：整块藏起来。
            // 显示一个"第 ? 关"没有任何意义，只会让人以为数据丢了。
            if (level == null)
            {
                // 顺手把"播过没有"清掉：出场动画结束时信息板是 SetActive(false) 的，
                // 不清这一位，再进同一关 id 没变、动画不重播，整块顶栏就再也亮不回来。
                titlePlayedForId = null;
                SetVisuals(false);
                return;
            }

            SetVisuals(true);

            titleLabel.text = level.displayName;
            titleLabel.color = UISettings.textColor;

            // 标题的开场动画：这一关还没播过就播一次 —— 显示几秒、滑向右侧淡出。
            // 放在 Refresh 而不是订阅 onEntered：进关那一刻 Canvas 还没建出来，
            // 在这里触发两条路（首次挂载 / 中途换关）都自然收敛到一个检查点。
            if (titlePlayedForId != LevelRuntime.currentId)
            {
                titlePlayedForId = LevelRuntime.currentId;
                PlayTitleIntro();
            }

            string goal = LevelGoal.Describe(level);
            if (goal == null)
            {
                // 没有阈值的关（沙盒）：明确说"没有目标"，而不是留空。
                goalLabel.text = "自由探索";
                goalLabel.color = UISettings.textColor;
                return;
            }

            int count = LevelGoal.CountOf(level.goalItemId, InventoryPanel.current != null
                ? InventoryPanel.current.Roots
                : (IReadOnlyList<GameInventory>)null);

            // 判据只看"有没有"，不看数量：现在每关的阈值都是"做出 1 个"。
            // 达成之后写"√"而不是把字变灰 —— 一屏像素 UI 里颜色差别不够醒目。
            // （✔ 没有字形：两套字体都没这个码位，用 √。）
            if (count > 0)
            {
                goalLabel.text = "√ " + goal;
                goalLabel.color = UISettings.validHighlight;
            }
            else
            {
                goalLabel.text = "□ " + goal;
                goalLabel.color = UISettings.textColor;
            }
        }

        /// <summary>只切子节点的显隐，本节点必须一直活着（否则 Update 停了，再进关亮不回来）。</summary>
        private void SetVisuals(bool on)
        {
            if (visualsOn == on) return;
            visualsOn = on;

            for (int i = 0; i < transform.childCount; i++)
                transform.GetChild(i).gameObject.SetActive(on);
        }

        // ─────────── 标题的开场动画 ───────────

        /// <summary>
        /// 开场点名：原位显示 2.4 秒 → 向右滑出 + 淡出。
        ///
        /// 现在的 prefab 里 Title 和 Goal 都挂在 Background 底下，所以这里移动的是<b>整块</b>
        /// 信息板：位移交给板子，透明度交给板子上的 CanvasGroup，标题和目标自然跟着走，
        /// 不用各算一份。滑 + 淡同时进行，看起来像整块被抽出屏幕右缘。
        ///
        /// 重播时先 Kill 掉上一轮的 tween 和协程 —— CanvasGroup/RectTransform 上挂着
        /// 半截动画再重置，位置和透明度都会打架。
        /// </summary>
        private void PlayTitleIntro()
        {
            if (titleRt == null || goalRt == null || titleGroup == null) return;

            if (titleIntro != null) StopCoroutine(titleIntro);
            titleGroup.DOKill();
            titleRt.DOKill();
            goalRt.DOKill();
            if (panelRt != null) panelRt.DOKill();
            if (panelGroup != null) panelGroup.DOKill();

            // 复位一律回到 prefab 里的原位，不从常量推
            if (panelRt != null)
            {
                panelRt.gameObject.SetActive(true);
                panelRt.anchoredPosition = panelHome;
            }
            if (panelGroup != null) panelGroup.alpha = 1f;

            titleGroup.gameObject.SetActive(true);
            titleGroup.alpha = 1f;
            titleRt.anchoredPosition = titleHome;
            goalRt.anchoredPosition = goalHome;

            titleIntro = StartCoroutine(TitleIntroSequence());
        }

        private IEnumerator TitleIntroSequence()
        {
            // unscaled：切场景瞬间 timeScale 可能是 0，开场点名不该被冻住
            yield return new WaitForSecondsRealtime(TitleHoldSeconds);

            // InCubic 的"先稳后加速"正好像"点完名就走"；滑 + 淡同时进行
            if (titleInsidePanel)
            {
                panelGroup.DOFade(0f, TitleSlideSeconds).SetEase(Ease.InCubic);
                yield return panelRt
                    .DOAnchorPosX(panelHome.x + TitleSlideDistance, TitleSlideSeconds)
                    .SetEase(Ease.InCubic)
                    .WaitForCompletion();

                // 整块收走。注意这会连目标一起藏起来 ——
                // 想让目标常驻，把 Goal 拖出 Background（这里会自动退回下面的分支）。
                panelRt.gameObject.SetActive(false);
            }
            else
            {
                // 旧布局：板子只托着目标，标题自己滑出去，目标上移补标题让出来的那一行
                titleGroup.DOFade(0f, TitleSlideSeconds).SetEase(Ease.InCubic);
                yield return titleRt
                    .DOAnchorPosX(titleHome.x + TitleSlideDistance, TitleSlideSeconds)
                    .SetEase(Ease.InCubic)
                    .WaitForCompletion();

                titleGroup.gameObject.SetActive(false);

                // 补位只在同一个父节点下才有意义：titleHome 是相对 Title 父节点的坐标，
                // 目标要是被拖到了别的层级，拿这个数去设就是跨坐标系乱飞，不如不动。
                if (goalRt.parent == titleRt.parent)
                    goalRt.DOAnchorPosY(titleHome.y, 0.35f).SetEase(Ease.OutCubic);
            }

            titleIntro = null;
        }
    }
}
