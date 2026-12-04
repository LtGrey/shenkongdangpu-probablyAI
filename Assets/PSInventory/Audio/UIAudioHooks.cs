using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PSInventory.Core
{
    /// <summary>
    /// UI 音效接入桥：自动给场景里的 Button / Toggle 绑上音效事件。
    ///
    /// ── 为什么不是改 UIScreen / 写进每个按钮 ──
    /// UIFramework 只有屏幕级生命周期（OnOpening/OnOpened…），没有按钮点击钩子；
    /// 项目的 StartMenu 也是逐个 AddListener 手绑。两种都不适合塞音频逻辑：
    /// 前者要改第三方源码，后者要在每个按钮脚本里加一行 Audio.Post。
    /// 这里用"启动后扫一遍已加载场景"的办法，零侵入 —— 加音效不用碰 UI 代码。
    ///
    /// ── 为什么挂在常驻对象上还要扫"所有"场景 ──
    /// DontDestroyOnLoad 会把对象挪进特殊场景，gameObject.scene 不再是 UI 所在场景，
    /// 只扫自己场景会什么都绑不到。所以按 SceneManager 遍历全部已加载场景。
    ///
    /// ── 为什么还要低频补扫 ──
    /// UIFramework 的界面（CargoScreen 等）是运行时 Instantiate 出来的，
    /// 而且 UIBootstrap 在 Start 里才 OpenCargo。Unity 启动顺序是
    /// Awake → RuntimeInitializeOnLoadMethod(AfterSceneLoad) → Start，
    /// 所以首次扫描发生在背包存在之前 —— 背包里的按钮一个都绑不到。
    /// 低频补扫兜底：无论界面什么时候创建，最多 rescanInterval 秒内都能绑上。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UIAudioHooks : MonoBehaviour
    {
        [Header("事件名（对应 AudioRouter 里登记的 Event）")]
        [SerializeField] private string clickEvent = "UI_Click";
        [SerializeField] private string hoverEvent = "UI_Hover";
        [SerializeField] private string toggleOnEvent = "UI_Toggle_On";
        [SerializeField] private string toggleOffEvent = "UI_Toggle_Off";
        [SerializeField] private string tickEvent = "UI_Tick";

        [Header("悬停 / 刻度")]
        [Tooltip("是否给按钮绑悬停音。悬停音很轻，不想要可以关掉。")]
        [SerializeField] private bool bindHover = true;
        [Tooltip("滑条响一次的刻度间隔（按 0~1 归一化算）。太小会连成一片噪音。")]
        [SerializeField] private float sliderStep = 0.1f;

        [Tooltip("补扫间隔（秒）。运行时实例化的界面靠它兜底，设 0 关闭补扫。")]
        [SerializeField] private float rescanInterval = 0.5f;

        // 已绑过的组件不再绑，避免反复 AddListener 导致一次点击响好几声。
        private readonly HashSet<Selectable> bound = new HashSet<Selectable>();
        private float rescanTimer;

        /// <summary>启动入口：建常驻对象，立即扫一遍，之后每个新场景加载再补扫。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<UIAudioHooks>() != null) return;

            GameObject host = new GameObject("[Audio] UI Hooks");
            DontDestroyOnLoad(host);
            UIAudioHooks hooks = host.AddComponent<UIAudioHooks>();
            hooks.BindAllLoadedScenes();

            // 场景切换后新界面的按钮要重新绑；bound 里指向已销毁对象的引用顺手清掉。
            SceneManager.sceneLoaded += delegate (Scene scene, LoadSceneMode mode)
            {
                hooks.bound.RemoveWhere(delegate (Selectable s) { return s == null; });
                hooks.BindAll(scene);
            };
        }

        private void Start()
        {
            BindAllLoadedScenes();
        }

        /// <summary>
        /// 低频补扫：UI 是运行时建的（UIFramework 的 Instantiate），首次扫描必然扫不到。
        /// 半秒一次成本可以忽略，却能把"后来才出现的界面"全兜住。
        /// </summary>
        private void Update()
        {
            if (rescanInterval <= 0f) return;
            rescanTimer += Time.unscaledDeltaTime;
            if (rescanTimer < rescanInterval) return;
            rescanTimer = 0f;

            // 指向已销毁对象的引用顺手清掉，免得 HashSet 越攒越大。
            bound.RemoveWhere(delegate (Selectable s) { return s == null; });
            BindAllLoadedScenes();
        }

        /// <summary>扫全部已加载场景。可重复调用，不会重复绑。</summary>
        public void BindAllLoadedScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                BindAll(SceneManager.GetSceneAt(i));
        }

        /// <summary>只扫指定场景，给动态打开界面后补调用用。</summary>
        public void BindAll(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null) continue;

                Button[] buttons = roots[i].GetComponentsInChildren<Button>(true);
                for (int j = 0; j < buttons.Length; j++) BindButton(buttons[j]);

                Toggle[] toggles = roots[i].GetComponentsInChildren<Toggle>(true);
                for (int j = 0; j < toggles.Length; j++) BindToggle(toggles[j]);

                Slider[] sliders = roots[i].GetComponentsInChildren<Slider>(true);
                for (int j = 0; j < sliders.Length; j++) BindSlider(sliders[j]);
            }
        }

        private void BindButton(Button button)
        {
            if (button == null || bound.Contains(button)) return;
            bound.Add(button);

            string evt = clickEvent;
            button.onClick.AddListener(delegate { Audio.Post(evt); });

            // 悬停：Button 自身没有 hover 回调，靠 EventTrigger 补一个 PointerEnter。
            // 注意 EventTrigger 是"附加监听"，不会吃掉 Button 自己的 onClick。
            if (bindHover)
            {
                EventTrigger trigger = button.GetComponent<EventTrigger>();
                if (trigger == null) trigger = button.gameObject.AddComponent<EventTrigger>();
                EventTrigger.Entry enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
                string hover = hoverEvent;
                enter.callback.AddListener(delegate { Audio.Post(hover); });
                trigger.triggers.Add(enter);
            }
        }

        private void BindToggle(Toggle toggle)
        {
            if (toggle == null || bound.Contains(toggle)) return;
            bound.Add(toggle);

            string on = toggleOnEvent;
            string off = toggleOffEvent;
            toggle.onValueChanged.AddListener(delegate (bool isOn) { Audio.Post(isOn ? on : off); });
        }

        /// <summary>
        /// 滑条拖动按"跨格"响：每移动 sliderStep（归一化 0~1）才响一次。
        /// 不做节流的话，拖动时 onValueChanged 每帧触发，会变成连续的"突突突"。
        /// </summary>
        private void BindSlider(Slider slider)
        {
            if (slider == null || bound.Contains(slider)) return;
            bound.Add(slider);

            // 归一化到 0~1，这样不管 min/max 怎么设都能按格算。
            float span = slider.maxValue - slider.minValue;
            string tick = tickEvent;
            float lastNormalized = span > 0f ? (slider.value - slider.minValue) / span : 0f;

            slider.onValueChanged.AddListener(delegate (float v)
            {
                float norm = span > 0f ? (v - slider.minValue) / span : 0f;
                if (Mathf.Abs(norm - lastNormalized) < sliderStep) return;
                lastNormalized = norm;
                Audio.Post(tick);
            });
        }
    }
}
