using UnityEngine;
using PSInventory.Core;
using VUI = Vengadores.UIFramework;

namespace PSInventory.UI
{
    /// <summary>
    /// 把 Voodoo UIFramework 拉起来的那个入口，挂在场景里的 [UI] 节点上。
    ///
    /// 框架原本靠 Zenject 注入，这份移植版改成了单例 + 纯代码构造：
    ///   UISettings.CreateDefault()  →  登记屏幕  →  BuildUIFrame()  →  Initialize()
    /// 之后所有界面都走 UIFrame.Instance.Open&lt;T&gt;() / Close&lt;T&gt;()，层级、开关、
    /// 交互锁、弹窗背景遮罩、Esc/点背景关闭都由框架负责。
    ///
    /// 注意这里用的是别名 VUI —— 工程里有两套 UISettings：
    ///   · Vengadores.UIFramework.UISettings  → 框架自己的层/画布配置
    ///   · PSInventory.Core.UISettings        → 我们像素 UI 的尺度与配色
    /// 同时 using 两个命名空间会撞名，所以框架那一侧统一走 VUI 前缀。
    /// </summary>
    [DisallowMultipleComponent]
    public class UIBootstrap : MonoBehaviour
    {
        [Header("屏幕")]
        [Tooltip("背包屏幕的预制体（根节点挂 CargoScreen）。留空则不登记，Open 会报错。")]
        [SerializeField] private CargoScreen cargoScreenPrefab;

        [Header("画布")]
        [Tooltip("参考分辨率。必须和像素 UI 的基准一致（960×540），否则整数倍缩放算出来的 k 会偏。")]
        [SerializeField] private Vector2 referenceResolution = new Vector2(960f, 540f);

        [Header("关卡内容")]
        [Tooltip("勾上 = 用本场景这两个字段替换预制体上的关卡内容；不勾 = 沿用预制体默认那一套。\n" +
                 "为什么要有这个开关：CargoScreen 预制体是两个关卡共用的，里面的 hydroponicPreset\n" +
                 "写死在资产上 —— 不覆盖的话，进「货舱沙盒」摆出来的还是整套水培设备。")]
        [SerializeField] private bool overrideLevelContent;

        [Tooltip("覆盖用的水培配货单。留空 + 勾了覆盖 = 这一关不摆水培设备。")]
        [SerializeField] private HydroponicPreset hydroponicPreset;

        [Tooltip("覆盖用的普通配货单。")]
        [SerializeField] private LevelPreset levelPreset;

        [Tooltip("排序层。工程 TagManager 里没有自定义 UI 层时用 Default。")]
        [SerializeField] private string sortingLayerName = "Default";

        [Tooltip("打开容器（Temp 层）时压暗场景的遮罩颜色。alpha = 0 时改用不绘制的遮挡块（省 overdraw）。")]
        [SerializeField] private Color backgroundBlockerColor = new Color(0f, 0f, 0f, 0.75f);

        [Tooltip("进入 Play 就打开主背包（常驻，之后不会自己关）。关掉的话由别的脚本调 OpenCargo()。")]
        [SerializeField] private bool openOnStart = true;

        public static UIBootstrap Instance { get; private set; }

        /// <summary>
        /// 本场景是否要覆盖预制体上的关卡内容。CargoScreen 在 OnCreated 里读它 ——
        /// 那个时机比 UIBootstrap.Start 早，所以这里只做直读，不依赖初始化顺序。
        /// </summary>
        public bool hasLevelContentOverride { get { return overrideLevelContent; } }

        /// <summary>覆盖用的水培配货单（可能为空 = 这一关不摆水培设备）。</summary>
        public HydroponicPreset levelHydroponicPreset { get { return hydroponicPreset; } }

        /// <summary>覆盖用的普通配货单（可能为空）。</summary>
        public LevelPreset levelLevelPreset { get { return levelPreset; } }

        /// <summary>框架入口。没初始化成功时为 null。</summary>
        public VUI.UIFrame Frame { get; private set; }

        private VUI.UISettings voodooSettings;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            BuildFrame();
        }

        private void Start()
        {
            if (openOnStart) OpenCargo();
        }

        private void BuildFrame()
        {
            // 框架的 UISettings 是 ScriptableObject，这里用代码造一份 ——
            // 免得又多一个 .asset 要维护。里面的三层是 Main / Sub / Temp，见 CreateDefault 的注释。
            voodooSettings = VUI.UISettings.CreateDefault();
            voodooSettings.name = "UISettings(Voodoo, Runtime)";
            voodooSettings.referenceResolution = referenceResolution;
            voodooSettings.sortingLayerName = sortingLayerName;
            voodooSettings.backgroundBlockerColor = backgroundBlockerColor;

            if (cargoScreenPrefab != null)
            {
                // 主背包 = 常驻内容 → Main 层（最下，Panel 型，没有背景遮罩）。
                // 打开容器时容器在 Temp 层叠在它上面，主背包本身不动、不关。
                voodooSettings.RegisterPrefabScreen(VUI.ELayerId.Main, cargoScreenPrefab);
            }
            else
            {
                Debug.LogError("[UIBootstrap] 没有指定 CargoScreen 预制体，背包打不开。", this);
            }

            Frame = voodooSettings.BuildUIFrame();
            Frame.name = "Canvas (UIFrame)";
            Frame.transform.SetParent(transform, false);
            Frame.Initialize();
        }

        public void OpenCargo()
        {
            if (Frame == null) return;
            Frame.Open<CargoScreen>();
        }

        public void CloseCargo()
        {
            if (Frame == null) return;
            Frame.Close<CargoScreen>();
        }

        public bool IsCargoOpen
        {
            get { return Frame != null && Frame.IsOpen<CargoScreen>(); }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;

            // CreateDefault 造出来的 SO 不在场景里，不销毁会随每次进 Play 累积
            if (voodooSettings != null)
            {
                Destroy(voodooSettings);
                voodooSettings = null;
            }
        }
    }
}
