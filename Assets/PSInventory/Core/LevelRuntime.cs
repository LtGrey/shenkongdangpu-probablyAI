using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 「现在在打哪一关」。一个全局的、跨场景存活的小黑板。
    ///
    /// ── 为什么需要它 ──
    /// 之前进关卡只做了一件事：<c>SceneManager.LoadScene(def.sceneName)</c>。
    /// 关卡 id 在切场景的那一刻就丢了 —— 于是"这一关摆什么"只能写死在场景里的
    /// <c>UIBootstrap</c> 上。想要三关不同内容，就得复制三个场景，
    /// 而三个场景里那套像素窗口的布局、锚点、缩放参数会立刻开始各走各的。
    ///
    /// 有了这块黑板，一关 = <b>(场景, 配货单)</b> 两件事：
    /// 场景可以是同一个（窗口布局只维护一份），配货单按关卡 id 换。
    /// 手册里写几条配方，就是几张配货单，场景一个都不用加。
    ///
    /// ── 为什么是静态类而不是 SO / PlayerPrefs ──
    ///   · SO 是只读模板，写进去就脏了（见 LevelPreset 的"只读纪律"）；
    ///   · PlayerPrefs 会跨进程留下来 —— 上次玩的关卡会影响下次直接按 Play 的那次，
    ///     调关卡内容时这种"幽灵状态"最难查。
    /// 静态字段只活在这一次运行里：从编辑器直接按 Play（没经过选关）时它天然是空的，
    /// 场景就退回自己配的那套，不会莫名其妙变成上一关。
    ///
    /// ── 空值是什么都不代表，不是错误 ──
    /// <see cref="current"/> 为 null = "不是从选关界面进来的"。所有读它的地方都必须
    /// 能在这个前提下正常工作（现在是：用场景自己的配置）。
    /// </summary>
    public static class LevelRuntime
    {
        /// <summary>当前关卡 id。没经过选关时为 null。</summary>
        public static string currentId { get; private set; }

        /// <summary>当前关卡定义。没经过选关时为 null。</summary>
        public static LevelDefinition current { get; private set; }

        /// <summary>进关卡了。HUD 订阅它来换标题。</summary>
        public static event Action onEntered;

        /// <summary>
        /// 记下"要进哪一关"，然后调用方自己去 LoadScene。
        ///
        /// 顺序不能反：先记再切场景。切完场景这个静态类还是同一个实例，
        /// 新场景的 Awake / OnCreated 里才读得到。
        /// </summary>
        public static void Enter(string levelId)
        {
            currentId = levelId;
            current = LevelDirectory.Get(levelId);

            if (current == null && !string.IsNullOrEmpty(levelId))
            {
                // 走到这儿说明关卡表里没这一条，或者表还没装。不拦着进场景 ——
                // 场景自己那套配置照样能用，只是这一关的特殊内容不会生效。
                UnityEngine.Debug.LogWarning(
                    "[LevelRuntime] 关卡表里查不到 \"" + levelId + "\"，这一关会用场景自己的配置。");
            }

            if (onEntered != null) onEntered();
        }

        /// <summary>回菜单 / 重开时清掉。别让上一关的配置漏到下一次。</summary>
        public static void Clear()
        {
            currentId = null;
            current = null;
            if (onEntered != null) onEntered();
        }

        /// <summary>这一关的配货单路径（Resources 下，不含扩展名）。没有就是 null。</summary>
        public static string presetResource
        {
            get { return current != null ? current.presetResource : null; }
        }

        /// <summary>这一关要用的水培配货单路径。没有就是 null。</summary>
        public static string hydroponicResource
        {
            get { return current != null ? current.hydroponicResource : null; }
        }
    }
}
