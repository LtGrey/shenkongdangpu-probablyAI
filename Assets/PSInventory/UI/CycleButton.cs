using PSInventory.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PSInventory.UI
{
    /// <summary>
    /// 顶栏上那颗「下一个周期」按钮。按一下 = 游戏里过一天。
    ///
    /// ── 为什么要有个按钮 ──
    /// 机器是实时跑的（<see cref="MachineRunner.Tick"/> 按秒攒进度），所以理论上
    /// 玩家干等着也行。但那是八秒一个周期、一株作物要两三个周期 —— 想看完一条
    /// 完整的化学链要等几分钟。等待不是玩法，是摩擦。这颗按钮把"等待"变成一次点击。
    ///
    /// ── 它算作弊吗 ──
    /// 不算，因为它不改任何规则：跑的是同一个 <see cref="MachineJobs.RunCycle"/>，
    /// 缺料就停、瓶子满了就停、电池没电就停，全部照旧。它只是把时间轴上的
    /// 指针往前拨一格。真正的"跳过"应该消耗点什么（比如体力/行动点），
    /// 那是后面接经济系统时的事，不在这一版里假装做了。
    ///
    /// ── 节点从哪来 ──
    /// 它**不是**独立生成的：作为子节点长在 <c>Resources/LevelUI/LevelHud.prefab</c> 里，
    /// 跟着顶栏一起实例化。所以这里没有自动生成、没有找 Canvas、没有自己摆位置 ——
    /// 位置由 prefab 的锚点决定，这个类只负责"按下去做什么"和"字写什么"。
    /// 顶栏隐藏时它跟着隐藏：没有关卡时"推进一个周期"本来也没有意义。
    /// </summary>
    [DisallowMultipleComponent]
    public class CycleButton : MonoBehaviour
    {
        /// <summary>点完之后那行反馈留多久（秒）。</summary>
        private const float FlashSeconds = 1.6f;

        /// <summary>prefab 里连好的引用。由 LevelUiPrefabBuilder 自动连。</summary>
        [Header("prefab 引用（由 LevelUiPrefabBuilder 自动连）")]
        [SerializeField] private Image background;
        [SerializeField] private TMP_Text label;

        private float flashUntil;
        private string flashText;

        private void Awake()
        {
            if (label == null)
            {
                Debug.LogError("[CycleButton] prefab 里的 Label 引用断了，「下一个周期」不会工作。" +
                               "重新跑一次 Tools/深空当铺/搭建关卡 UI 预制体。", this);
                enabled = false;
                return;
            }

            // 底色跟皮肤走：prefab 里存的是出厂色，UISettings 换过就重刷一遍
            if (background != null) background.color = UISettings.titleBarBackground;

            // 字体是运行时 SDF（序列化不进 prefab），统一在这里贴
            TMP_FontAsset font = PSFont.Resolve();
            if (font != null) label.font = font;

            var button = GetComponent<Button>();
            if (button != null)
            {
                button.onClick.RemoveListener(OnClicked);   // 防重复挂
                button.onClick.AddListener(OnClicked);
            }

            RefreshLabel();
        }

        private void Update()
        {
            RefreshLabel();
        }

        private void OnClicked()
        {
            InventoryPanel panel = InventoryPanel.current;
            if (panel == null) return;

            int produced = panel.AdvanceOneDay();

            // 点完必须有一句回话。没有回话的按钮，玩家会连点三次然后说"没反应"。
            // 三种情况都说清楚：真出货了 / 机器在跑但没出货 / 一台都没在跑。
            flashText = produced > 0
                ? GameClock.Describe() + " · " + produced + " 台出货"
                : GameClock.Describe() + " · 没有机器在跑";

            flashUntil = Time.unscaledTime + FlashSeconds;
            RefreshLabel();
        }

        private void RefreshLabel()
        {
            if (label == null) return;

            if (flashText != null && Time.unscaledTime < flashUntil)
            {
                label.text = flashText;
                label.color = UISettings.validHighlight;
                return;
            }

            flashText = null;
            label.text = GameClock.Describe() + " → 下一个周期";
            label.color = UISettings.textColor;
        }
    }
}
