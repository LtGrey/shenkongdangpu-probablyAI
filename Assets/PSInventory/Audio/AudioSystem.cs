using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 音乐系统的全局门面 —— 游戏代码只需要这一个入口。
    ///
    /// 用法：
    ///   Audio.Post("UI_Click");                  // 和 Wwise 的 PostEvent 一样
    ///   Audio.Post("Play_Music_Game");           // 切到游戏曲
    ///   Audio.SetState("Music", "Menu");         // 直接切状态也行
    ///   Audio.SetVolume(0.5f);                   // 总音量（设置页用）
    ///   Audio.SetMusicVolume(0.3f);              // 只压低音乐
    ///   Audio.SetSfxVolume(0f);                  // 音效 + UI 一起静音
    ///
    /// ── 总音量和总线音量为什么不重复 ──
    /// 总音量走 AudioListener.volume，那是"整台机器"级别的，连以后接的环境音、
    /// 语音都一起管。总线音量走 AudioGraph，只管我们自己经手的 cue。
    /// 两者相乘，所以设置页放三个滑条不会互相打架。
    ///
    /// ── 为什么要自动引导 ──
    /// 场景 YAML 手写出过问题（缺 CanvasRenderer、父子指针断），所以不让 MusicPlayer
    /// 依赖场景里手动摆节点。场景加载后自动建一个常驻对象，跨场景不销毁，
    /// 音乐就不会因为切场景断掉。
    /// </summary>
    public static class Audio
    {
        // 存档键放这儿，StartMenu 和 Bootstrap 共用一份，免得两边字面量写不一致。
        public const string PrefMaster = "PSInventory.MasterVolume";
        public const string PrefMusic = "PSInventory.MusicVolume";
        public const string PrefSfx = "PSInventory.SfxVolume";

        /// <summary>喊一个 Event。播放器还没起来时静默忽略（比如编辑器里 Early Awake）。</summary>
        public static void Post(string eventName)
        {
            if (MusicPlayer.Instance != null) MusicPlayer.Instance.Post(eventName);
        }

        /// <summary>切 Game State。</summary>
        public static void SetState(string group, string state)
        {
            if (MusicPlayer.Instance != null) MusicPlayer.Instance.SetState(group, state);
        }

        /// <summary>总音量。设置页的主滑条接这个。</summary>
        public static void SetVolume(float value)
        {
            AudioListener.volume = Mathf.Clamp01(value);
        }

        /// <summary>音乐总线音量。</summary>
        public static void SetMusicVolume(float value)
        {
            SetBus(AudioBusName.Music, value);
        }

        /// <summary>
        /// 音效音量。UI 点击声也算音效 —— 玩家把音效拖到 0 时，
        /// 按钮还在"咔哒"响是最容易漏掉的体验 bug，所以这里两条总线一起动。
        /// </summary>
        public static void SetSfxVolume(float value)
        {
            SetBus(AudioBusName.SFX, value);
            SetBus(AudioBusName.UI, value);
        }

        private static void SetBus(string bus, float value)
        {
            MusicPlayer player = MusicPlayer.Instance;
            if (player == null || player.Router == null) return;
            AudioBusDef def = player.Router.graph.Get(bus);
            if (def != null) def.Volume(value);
        }

        /// <summary>
        /// 场景加载后自动建播放器，并从 Resources/Audio 装填 cue。
        /// 已有 MusicPlayer（场景里手动摆的）就不重复建。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (MusicPlayer.Instance == null)
            {
                GameObject host = new GameObject("[Audio] MusicPlayer");
                Object.DontDestroyOnLoad(host);
                MusicPlayer player = host.AddComponent<MusicPlayer>();
                player.LoadFromResources();

                // 启动即放主 BGM（全流程同一首，切场景不重播）。
                // 没放音频文件时静默跳过，不影响游戏。
                player.Post("Play_Music_Main");
            }

            // 注意顺序：Awake 早于 AfterSceneLoad，所以 StartMenu 里调 SetMusicVolume
            // 时播放器还不存在，是空转的。存档音量在这里补一次，
            // 这样直接从别的场景进游戏（不走开始菜单）也是上次调好的音量。
            ApplySavedVolumes();
        }

        private static void ApplySavedVolumes()
        {
            AudioListener.volume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefMaster, 0.8f));
            SetMusicVolume(PlayerPrefs.GetFloat(PrefMusic, 0.8f));
            SetSfxVolume(PlayerPrefs.GetFloat(PrefSfx, 0.8f));
        }
    }
}
