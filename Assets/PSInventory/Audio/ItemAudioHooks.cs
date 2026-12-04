using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 把物品拖拽的动作接上音效。
    ///
    /// ── 为什么不直接写在 ItemDragHandler 里 ──
    /// ItemDragHandler 是整个 Core 里唯一能跑单元测试的状态机（pstest 只编 Core/**，
    /// 不引 UnityEngine.Audio）。在它里面调 Audio.Post，pstest 立刻 CS0103。
    /// 所以它只留一个 Action&lt;string&gt; 钩子，真正的声音由这里挂上去 ——
    /// 和 onItemDoubleClick 是同一套思路：逻辑层不认"声音"这回事。
    ///
    /// ── 为什么要补扫 ──
    /// ItemDragHandler 是 InventoryPanel 在运行时 AddComponent 出来的，
    /// 而本类的引导跑在 AfterSceneLoad，那会儿背包还不存在。
    /// 一秒补扫一次，界面什么时候建好都能挂上（和 UIAudioHooks 一个套路）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ItemAudioHooks : MonoBehaviour
    {
        [Tooltip("补扫间隔（秒）。拖拽处理器是运行时建的，靠它兜底。设 0 关闭补扫。")]
        [SerializeField] private float rescanInterval = 0.5f;

        private readonly HashSet<ItemDragHandler> hooked = new HashSet<ItemDragHandler>();
        private float rescanTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<ItemAudioHooks>() != null) return;

            GameObject host = new GameObject("[Audio] Item Hooks");
            DontDestroyOnLoad(host);
            host.AddComponent<ItemAudioHooks>();
        }

        private void Start()
        {
            BindAll();
        }

        private void Update()
        {
            if (rescanInterval <= 0f) return;
            rescanTimer += Time.unscaledDeltaTime;
            if (rescanTimer < rescanInterval) return;
            rescanTimer = 0f;
            BindAll();
        }

        private void BindAll()
        {
            // 背包关掉再打开会建新的处理器，旧的那批已经销毁 —— 先把死引用清掉。
            hooked.RemoveWhere(delegate (ItemDragHandler h) { return h == null; });

            ItemDragHandler[] all = FindObjectsByType<ItemDragHandler>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || !hooked.Add(all[i])) continue;
                all[i].onAudioEvent = Audio.Post;
            }
        }
    }
}
