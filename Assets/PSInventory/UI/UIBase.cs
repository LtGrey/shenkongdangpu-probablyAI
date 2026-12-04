using UnityEngine;

namespace PSInventory.UI
{
    /// <summary>
    /// UI 节点的布局基座。挂在任何一个想让「位置 / 尺寸」可调的 UI 根节点上。
    ///
    /// 它本身几乎不含逻辑 —— 真正的调节面板在 Editor 侧的 UIBaseEditor 里。
    /// 之所以要这个组件，是因为 Unity 的 Inspector 没法「只对某些节点」加东西：
    /// 加了这个标记，Editor 才知道哪些节点该画调参面板、该给「保存到 Prefab」按钮。
    ///
    /// 运行时它只做一件事：在 Awake 的时候把 prefab 里的原始值记下来，
    /// 这样 Play 中调乱了可以一键还原，也能判断「有没有被改过」。
    ///
    /// 为什么不做成继承基类（UIBase : MonoBehaviour 然后让 CargoScreen 继承它）：
    /// CargoScreen 已经继承了框架的 UIScreen，C# 单继承装不下。
    /// 也不该为了这个把框架的继承链改掉 —— 组合比继承划算。
    /// </summary>
    [DisallowMultipleComponent]
    public class UIBase : MonoBehaviour
    {
        /// <summary>本节点自己的 RectTransform。挂错到非 UI 节点上时为 null。</summary>
        public RectTransform rect { get { return transform as RectTransform; } }

        public Vector2 position
        {
            get { return rect != null ? rect.anchoredPosition : Vector2.zero; }
            set { if (rect != null) rect.anchoredPosition = value; }
        }

        public Vector2 size
        {
            get { return rect != null ? rect.sizeDelta : Vector2.zero; }
            set { if (rect != null) rect.sizeDelta = value; }
        }

        /// <summary>
        /// 进入 Play 时记下的原始布局。还原和「已改动」判断都靠它。
        /// </summary>
        public Vector2 baselinePosition { get; private set; }
        public Vector2 baselineSize { get; private set; }

        /// <summary>当前值和进 Play 时不一样。</summary>
        public bool isModified
        {
            get
            {
                if (rect == null) return false;
                return rect.anchoredPosition != baselinePosition || rect.sizeDelta != baselineSize;
            }
        }

        private void Awake()
        {
            // 只在 Play 中记录：编辑态不需要这个基准（撤销走 Ctrl+Z），
            // 而且编辑态 Awake 跑到一半的域重载会让基准变得不可信。
            if (Application.isPlaying) CaptureBaseline();
        }

        /// <summary>把当前值当作新的原始值。</summary>
        public void CaptureBaseline()
        {
            if (rect == null) return;
            baselinePosition = rect.anchoredPosition;
            baselineSize = rect.sizeDelta;
        }

        /// <summary>回到进 Play 时的位置和尺寸。</summary>
        public void Revert()
        {
            if (rect == null) return;
            rect.anchoredPosition = baselinePosition;
            rect.sizeDelta = baselineSize;
        }

        /// <summary>位置和尺寸一次性写进去。</summary>
        public void SetLayout(Vector2 pos, Vector2 sz)
        {
            if (rect == null) return;
            rect.anchoredPosition = pos;
            rect.sizeDelta = sz;
        }
    }
}
