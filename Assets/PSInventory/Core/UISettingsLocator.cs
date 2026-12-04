using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 场景里的配置入口。
    ///
    /// 为什么要有它：UISettings 是 ScriptableObject，躺在 Assets/PSInventory/Resources 里，
    /// 想在 Play 中调参得先在 Project 窗口翻到那个文件 —— 这套 UI 的层级和资产是两条线，
    /// 来回切很烦。这里在场景里放一个具名节点，Inspector 上挂一次引用，
    /// 之后点一下节点就能 Ping 到资产，不用再翻目录。
    ///
    /// 它同时是运行时的配置来源：Awake 里把 settings 交给 UISettings.Use()，
    /// 优先级高于 Resources/UISettings。所以想换一套配色，改这里的引用就行。
    ///
    /// 挂在场景根节点下，不参与渲染，也不需要 Canvas。
    /// </summary>
    [DisallowMultipleComponent]
    public class UISettingsLocator : MonoBehaviour
    {
        [Tooltip("整套像素 UI 的尺度和配色。留空则自动用 Resources/UISettings。")]
        public UISettingsAsset settings;

        private void Awake()
        {
            if (settings != null) UISettings.Use(settings);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            // 忘拖了就在编辑器里自动补一份，省得「看起来配了其实没配」
            if (settings == null) settings = Resources.Load<UISettingsAsset>("UISettings");
        }
#endif

        /// <summary>在 Inspector 上右键这一项，能直接看到当前真正生效的那套值。</summary>
        [ContextMenu("打印当前生效的配置")]
        public void PrintActiveSettings()
        {
            var s = UISettings.current;
            if (s == null)
            {
                Debug.Log("[UISettings] 没有资产在生效，正在用代码里的默认值。", this);
                return;
            }

            Debug.Log(string.Format(
                "[UISettings] {0}\n  格子 {1}px  标题栏 {2}px  字号 {3}\n  窗口底 {4}  标题栏 {5}\n  格背景 {6}  格线 {7}  轮廓 {8}",
                s.name, s.gridSize, s.titleHeight, s.titleFontSize,
                s.panelBackground, s.titleBarBackground,
                s.cellBackground, s.cellBorder, s.cellWall), s);
        }
    }
}
