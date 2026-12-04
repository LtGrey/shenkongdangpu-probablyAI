using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>cue 名 → AudioClip。在 Inspector 里拖引用填，代码只认 cue 字符串。</summary>
    [Serializable]
    public struct AudioCueClip
    {
        public string cue;
        public AudioClip clip;
    }

    /// <summary>
    /// 播放层：吃 AudioRouter 吐出来的命令，真正让喇叭响。
    ///
    /// ── 为什么音乐用两条 AudioSource 轮换 ──
    /// 切歌要交叉淡入淡出：一首在淡出、另一首同时淡入。单条 source 换 clip 会"啪"一下硬切。
    /// 两条轮流用（A 播→B 淡入→A 淡出→停），不需要第三条，够用且好懂。
    ///
    /// ── 音量从哪来 ──
    /// 每条 source 的 volume = 淡入淡出系数 × Bus 有效音量。
    /// Bus 音量来自 AudioGraph（Master 一调全调），全局音量仍沿用 StartMenu 的
    /// AudioListener.volume —— 那个是系统主音量，不重复造轮子。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MusicPlayer : MonoBehaviour
    {
        [Header("音乐槽（留空运行时自动建两条）")]
        [SerializeField] private AudioSource musicSlotA;
        [SerializeField] private AudioSource musicSlotB;
        [Header("音效槽（留空自动建）")]
        [SerializeField] private AudioSource fxSlot;

        [Header("曲目表：cue 名 → 音频片段")]
        [SerializeField] private List<AudioCueClip> musicCues = new List<AudioCueClip>();
        [SerializeField] private List<AudioCueClip> fxCues = new List<AudioCueClip>();

        [Header("默认淡入淡出（秒）")]
        [SerializeField] private float defaultFade = 0.6f;

        private AudioRouter router;
        private AudioGraph graph;
        private readonly AudioSource[] slots = new AudioSource[2];
        private readonly float[] targets = new float[2];
        private int active = -1;
        private string activeCue;
        private float currentFade;

        /// <summary>全局播放器实例，由 AudioBootstrap 在场景加载后建好。</summary>
        public static MusicPlayer Instance { get; private set; }

        public AudioRouter Router { get { return router; } }
        public string CurrentCue { get { return activeCue; } }

        private void Awake()
        {
            Instance = this;
            router = AudioRouter.CreateDefault(out graph);
            router.defaultFadeSeconds = defaultFade;
            EnsureSources();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// 从 Resources/Audio 按 cue 名自动装填：bgm_menu.wav / bgm_game.wav /
        /// ui_click.wav / ui_hover.wav。找不到只警告一次，不会让游戏起不来。
        /// 这样加音乐只要往 Resources 里丢文件，不用改代码、不用改场景。
        /// </summary>
        public void LoadFromResources()
        {
            musicCues.Clear();
            fxCues.Clear();
            AddIfExists(musicCues, "bgm_menu", "Audio/bgm_menu");
            AddIfExists(musicCues, "bgm_game", "Audio/bgm_game");
            AddIfExists(fxCues, "ui_click", "Audio/ui_click");
            AddIfExists(fxCues, "ui_hover", "Audio/ui_hover");
            AddIfExists(fxCues, "ui_toggle", "Audio/ui_toggle");
            AddIfExists(fxCues, "ui_toggle_off", "Audio/ui_toggle_off");
            AddIfExists(fxCues, "ui_confirm", "Audio/ui_confirm");
            AddIfExists(fxCues, "ui_cancel", "Audio/ui_cancel");
            AddIfExists(fxCues, "ui_error", "Audio/ui_error");
            AddIfExists(fxCues, "ui_notify", "Audio/ui_notify");
            AddIfExists(fxCues, "ui_tick", "Audio/ui_tick");
            AddIfExists(fxCues, "item_pick", "Audio/item_pick");
            AddIfExists(fxCues, "item_drop", "Audio/item_drop");
            AddIfExists(fxCues, "item_place", "Audio/item_place");
            AddIfExists(fxCues, "item_open", "Audio/item_open");
            AddIfExists(fxCues, "item_close", "Audio/item_close");
            AddIfExists(fxCues, "item_deny", "Audio/item_deny");
        }

        private static void AddIfExists(List<AudioCueClip> table, string cue, string resourcePath)
        {
            AudioClip clip = Resources.Load<AudioClip>(resourcePath);
            if (clip == null)
            {
                Debug.LogWarning("[MusicPlayer] Resources/" + resourcePath + " 不存在，cue '" + cue + "' 暂时不会响。");
                return;
            }
            table.Add(new AudioCueClip { cue = cue, clip = clip });
        }

        private void Update()
        {
            if (router == null) return;

            DrainNow();
            StepFades(Time.unscaledDeltaTime);
        }

        // ─────────────────────── 对外入口 ───────────────────────

        /// <summary>游戏侧只需要喊事件名。和 Wwise 的 PostEvent 一个用法。</summary>
        public void Post(string eventName)
        {
            if (router == null) return;
            if (!router.Post(eventName)) return;

            // ── 为什么当场消费，不等 Update ──
            // UGUI 派发指针事件本身就压着一帧，队列再压一帧，按下去到听见就 30ms 出头，
            // 手感发钝（人耳对点击反馈的容忍线大概 20ms）。音乐切歌无所谓，音效不行。
            // 命令队列照样存在（逻辑层还是只 Post 不执行），只是这里顺手清一下。
            DrainNow();
        }

        /// <summary>直接切状态（不经过 Event），给菜单/关卡切换用。</summary>
        public void SetState(string group, string state)
        {
            if (router == null) return;
            router.SetState(group, state);
            DrainNow();
        }

        private void DrainNow()
        {
            AudioCommand[] commands = router.Drain();
            for (int i = 0; i < commands.Length; i++) Apply(commands[i]);
        }

        // ─────────────────────── 命令执行 ───────────────────────

        private void Apply(AudioCommand cmd)
        {
            switch (cmd.kind)
            {
                case AudioCmdKind.Play:
                    PlayCue(cmd.cue, cmd.bus, cmd.fadeSeconds);
                    break;
                case AudioCmdKind.Stop:
                    if (cmd.cue == activeCue) FadeOut(active);
                    break;
                case AudioCmdKind.StopCurrent:
                    FadeOut(active);
                    break;
                // Bus 音量/mute 改的是 graph，StepFades 每帧从 graph 重算目标音量，
                // 所以下一帧自然跟上，这里不用额外做事。
            }
        }

        private void PlayCue(string cue, string bus, float fade)
        {
            if (string.IsNullOrEmpty(cue)) return;

            AudioClip music = Find(musicCues, cue);
            if (music == null && bus == AudioBusName.Music)
            {
                // 音乐是可选的：没往 Resources/Audio 丢 bgm 就该安静，不该每次启动刷警告。
                // （真正的缺文件提示在 LoadFromResources 里已经打过一次了。）
                return;
            }
            if (music != null)
            {
                int next = active == 0 ? 1 : 0;
                AudioSource src = slots[next];
                src.Stop();
                src.clip = music;
                src.loop = true;
                src.volume = 0f;
                src.Play();

                string busName = string.IsNullOrEmpty(bus) ? AudioBusName.Music : bus;
                targets[next] = graph.EffectiveVolume(busName);
                if (active >= 0 && active != next) targets[active] = 0f;

                active = next;
                activeCue = cue;
                currentFade = fade > 0f ? fade : defaultFade;
                return;
            }

            // 音效走 PlayOneShot：不占轮换槽，同一 cue 连点也能叠着响。
            AudioClip fx = Find(fxCues, cue);
            if (fx != null)
            {
                if (fxSlot != null)
                    fxSlot.PlayOneShot(fx, graph.EffectiveVolume(
                        string.IsNullOrEmpty(bus) ? AudioBusName.SFX : bus));
                return;
            }

            Debug.LogWarning("[MusicPlayer] cue '" + cue + "' 没有对应的 AudioClip（音乐表和音效表都没找到）。", this);
        }

        private void FadeOut(int slot)
        {
            if (slot < 0 || slot > 1) return;
            targets[slot] = 0f;
            if (slot == active) activeCue = null;
        }

        private void StepFades(float deltaTime)
        {
            if (deltaTime <= 0f) return;
            float step = deltaTime / Mathf.Max(0.01f, currentFade);

            for (int i = 0; i < 2; i++)
            {
                AudioSource src = slots[i];
                if (src == null || !src.isPlaying) continue;

                // 在播的那条每帧从 graph 取音量：调 Master / Music 总线马上生效。
                float target = (i == active && !string.IsNullOrEmpty(activeCue))
                    ? graph.EffectiveVolume(AudioBusName.Music)
                    : targets[i];

                float v = Mathf.MoveTowards(src.volume, target, step);
                src.volume = v;

                // 只有"淡出结束"才停。正在播的那条即使因为总线静音/主音量归零而到 0，
                // 也要留着 isPlaying —— 否则音量调回来时它已经 Stop 了，BGM 永久哑掉。
                if (v <= 0f && target <= 0f && (i != active || string.IsNullOrEmpty(activeCue)))
                    src.Stop();
            }
        }

        // ─────────────────────── 辅助 ───────────────────────

        private void EnsureSources()
        {
            if (musicSlotA == null) musicSlotA = gameObject.AddComponent<AudioSource>();
            if (musicSlotB == null) musicSlotB = gameObject.AddComponent<AudioSource>();
            if (musicSlotA == musicSlotB) musicSlotB = gameObject.AddComponent<AudioSource>();
            if (fxSlot == null) fxSlot = gameObject.AddComponent<AudioSource>();

            slots[0] = musicSlotA;
            slots[1] = musicSlotB;
            for (int i = 0; i < 2; i++)
            {
                slots[i].playOnAwake = false;
                slots[i].loop = true;
                slots[i].volume = 0f;
            }
            fxSlot.playOnAwake = false;
            fxSlot.loop = false;
        }

        private static AudioClip Find(List<AudioCueClip> table, string cue)
        {
            for (int i = 0; i < table.Count; i++)
            {
                if (table[i].cue == cue && table[i].clip != null) return table[i].clip;
            }
            return null;
        }
    }
}
