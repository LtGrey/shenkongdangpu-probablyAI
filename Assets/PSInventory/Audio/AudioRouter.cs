using System.Collections.Generic;

namespace PSInventory.Core
{
    public enum AudioCmdKind
    {
        Play,
        Stop,
        /// <summary>停掉当前在播的那首（调用方不必知道 cue 名）。</summary>
        StopCurrent,
        SetState,
        SetBusVolume,
        SetBusMute,
    }

    /// <summary>
    /// 逻辑层产出、播放层消费的一条命令。
    ///
    /// ── 为什么要有命令队列 ──
    /// Wwise 那边游戏代码只 PostEvent，剩下的交给音频引擎。这里照这个分工：
    /// 逻辑层只决定"该干什么"，吐一串命令；真正的 Play/Stop 由 MusicPlayer 执行。
    /// 好处是逻辑层完全可测（pstest 里没有 AudioSource 也能验路由），
    /// 而且切场景、多播放器实例都不会重复触发。
    /// </summary>
    public struct AudioCommand
    {
        public AudioCmdKind kind;
        /// <summary>Play/Stop 的曲目 cue 名。</summary>
        public string cue;
        /// <summary>目标 Bus（Play 落在哪条总线 / SetBus* 改哪条）。</summary>
        public string bus;
        /// <summary>SetState 用的组名，如 "Music"。</summary>
        public string stateGroup;
        /// <summary>SetState 用的状态名，如 "Menu"。</summary>
        public string state;
        /// <summary>SetBusVolume 的目标音量；SetBusMute 时 1=mute、0=unmute。</summary>
        public float value;
        /// <summary>淡入淡出秒数；0 = 硬切。</summary>
        public float fadeSeconds;

        public static AudioCommand Play(string cue, string bus, float fadeSeconds = 0f)
        {
            return new AudioCommand { kind = AudioCmdKind.Play, cue = cue, bus = bus, fadeSeconds = fadeSeconds };
        }

        public static AudioCommand Stop(string cue, float fadeSeconds = 0f)
        {
            return new AudioCommand { kind = AudioCmdKind.Stop, cue = cue, fadeSeconds = fadeSeconds };
        }

        public static AudioCommand StopCurrent(float fadeSeconds = 0f)
        {
            return new AudioCommand { kind = AudioCmdKind.StopCurrent, fadeSeconds = fadeSeconds };
        }

        public static AudioCommand SetState(string group, string state)
        {
            return new AudioCommand { kind = AudioCmdKind.SetState, stateGroup = group, state = state };
        }

        public static AudioCommand SetBusVolume(string bus, float volume)
        {
            return new AudioCommand { kind = AudioCmdKind.SetBusVolume, bus = bus, value = volume };
        }

        public static AudioCommand SetBusMute(string bus, bool mute)
        {
            return new AudioCommand { kind = AudioCmdKind.SetBusMute, bus = bus, value = mute ? 1f : 0f };
        }
    }

    /// <summary>一个 Event = 一串动作。名字是唯一身份，和 Wwise 的 Event 名一个用法。</summary>
    public sealed class AudioEventDef
    {
        public readonly string name;
        public readonly List<AudioCommand> actions = new List<AudioCommand>();

        public AudioEventDef(string name) { this.name = name; }
    }

    /// <summary>
    /// 事件路由器：Event → 动作串；State → 该播哪首曲子。
    ///
    /// ── 两个入口，职责分开 ──
    /// Post("Play_Music_Menu")  游戏侧喊事件，和 Wwise 的 PostEvent 一样。
    /// SetState("Music","Menu") 切状态，路由器自己决定要不要换曲。
    ///
    /// ── 为什么要记 currentCue ──
    /// 连续 SetState 到同一状态不能重复起播一首歌（会叠出两轨、越播越响）。
    /// 所以状态映射查到新曲子后先跟 currentCue 比，一样就什么命令都不发。
    /// </summary>
    public sealed class AudioRouter
    {
        private readonly Dictionary<string, AudioEventDef> events = new Dictionary<string, AudioEventDef>();
        private readonly Dictionary<string, string> musicByState = new Dictionary<string, string>();
        private readonly Dictionary<string, string> currentStates = new Dictionary<string, string>();
        private readonly List<AudioCommand> pending = new List<AudioCommand>();

        /// <summary>切歌默认淡入淡出秒数。0 = 硬切。</summary>
        public float defaultFadeSeconds = 0.6f;

        public AudioGraph graph { get; private set; }
        public string currentMusicCue { get; private set; }

        public AudioRouter(AudioGraph graph)
        {
            this.graph = graph ?? new AudioGraph();
        }

        public AudioRouter AddEvent(string name, params AudioCommand[] actions)
        {
            if (string.IsNullOrEmpty(name)) return this;
            AudioEventDef def;
            if (!events.TryGetValue(name, out def))
            {
                def = new AudioEventDef(name);
                events[name] = def;
            }
            if (actions != null) def.actions.AddRange(actions);
            return this;
        }

        /// <summary>映射 "组/状态" → 曲目 cue。查不到映射的状态不算切歌。</summary>
        public AudioRouter MapMusic(string group, string state, string cue)
        {
            if (string.IsNullOrEmpty(group) || string.IsNullOrEmpty(state) || string.IsNullOrEmpty(cue)) return this;
            musicByState[group + "/" + state] = cue;
            return this;
        }

        /// <summary>喊一个事件。返回 false = 事件没登记（静默忽略，不抛异常）。</summary>
        public bool Post(string eventName)
        {
            AudioEventDef def;
            if (string.IsNullOrEmpty(eventName) || !events.TryGetValue(eventName, out def)) return false;

            for (int i = 0; i < def.actions.Count; i++)
            {
                AudioCommand a = def.actions[i];
                switch (a.kind)
                {
                    case AudioCmdKind.SetState:
                        SetState(a.stateGroup, a.state);
                        break;
                    case AudioCmdKind.StopCurrent:
                        // 解析成具体 cue，让队列里只留 Play/Stop —— 播放层不用知道"当前"这个概念。
                        if (!string.IsNullOrEmpty(currentMusicCue))
                        {
                            pending.Add(AudioCommand.Stop(currentMusicCue, a.fadeSeconds > 0f
                                ? a.fadeSeconds : defaultFadeSeconds));
                            currentMusicCue = null;
                        }
                        break;
                    case AudioCmdKind.SetBusVolume:
                        {
                            AudioBusDef bus = graph.Get(a.bus);
                            if (bus != null) bus.Volume(a.value);
                            break;
                        }
                    case AudioCmdKind.SetBusMute:
                        {
                            AudioBusDef bus = graph.Get(a.bus);
                            if (bus != null) bus.Mute(a.value > 0.5f);
                            break;
                        }
                    default:
                        pending.Add(a);
                        break;
                }
            }
            return true;
        }

        /// <summary>
        /// 切状态。返回 false = 没配这个状态映射（状态也不记，避免"记了却没切歌"的不一致）。
        /// 返回 true 不代表一定换了曲 —— 状态没变或曲子相同就是幂等成功。
        /// </summary>
        public bool SetState(string group, string state)
        {
            if (string.IsNullOrEmpty(group) || string.IsNullOrEmpty(state)) return false;
            string cue;
            if (!musicByState.TryGetValue(group + "/" + state, out cue)) return false;

            currentStates[group] = state;
            if (cue == currentMusicCue) return true;

            if (!string.IsNullOrEmpty(currentMusicCue))
                pending.Add(AudioCommand.Stop(currentMusicCue, defaultFadeSeconds));

            currentMusicCue = cue;
            pending.Add(AudioCommand.Play(cue, AudioBusName.Music, defaultFadeSeconds));
            return true;
        }

        public string State(string group)
        {
            string s;
            return group != null && currentStates.TryGetValue(group, out s) ? s : null;
        }

        /// <summary>取走并清空命令队列。播放层每帧调一次。</summary>
        public AudioCommand[] Drain()
        {
            if (pending.Count == 0) return new AudioCommand[0];
            AudioCommand[] result = pending.ToArray();
            pending.Clear();
            return result;
        }

        /// <summary>
        /// 默认骨架：Master / Music / SFX / UI / Reverb 五条总线，
        /// SFX 送 25% 到 Reverb；三个 UI 事件 + 两个音乐事件 + 两条曲映射。
        /// 曲名只是 cue 键，具体 AudioClip 由 MusicPlayer 的 cue 表拖引用填。
        /// </summary>
        public static AudioRouter CreateDefault(out AudioGraph graph)
        {
            graph = new AudioGraph()
                .Add(new AudioBusDef(AudioBusName.Master))
                .Add(new AudioBusDef(AudioBusName.Music, AudioBusName.Master))
                .Add(new AudioBusDef(AudioBusName.SFX, AudioBusName.Master).Send(AudioBusName.Reverb, 0.25f))
                .Add(new AudioBusDef(AudioBusName.UI, AudioBusName.Master))
                .Add(new AudioBusDef(AudioBusName.Reverb, AudioBusName.Master));

            AudioRouter router = new AudioRouter(graph)
                .AddEvent("UI_Click", AudioCommand.Play("ui_click", AudioBusName.UI))
                .AddEvent("UI_Hover", AudioCommand.Play("ui_hover", AudioBusName.UI))
                .AddEvent("UI_Toggle_On", AudioCommand.Play("ui_toggle", AudioBusName.UI))
                .AddEvent("UI_Toggle_Off", AudioCommand.Play("ui_toggle_off", AudioBusName.UI))
                .AddEvent("UI_Confirm", AudioCommand.Play("ui_confirm", AudioBusName.UI))
                .AddEvent("UI_Cancel", AudioCommand.Play("ui_cancel", AudioBusName.UI))
                .AddEvent("UI_Error", AudioCommand.Play("ui_error", AudioBusName.UI))
                .AddEvent("UI_Notify", AudioCommand.Play("ui_notify", AudioBusName.UI))
                .AddEvent("UI_Tick", AudioCommand.Play("ui_tick", AudioBusName.UI))
                // 物件交互走 SFX 而不是 UI：按下、归位、被拒绝是"世界里的声音"，
                // 该跟着音效滑条走；玩家把音效拖到 0 时这些也该一起静。
                .AddEvent("Item_Pick", AudioCommand.Play("item_pick", AudioBusName.SFX))
                .AddEvent("Item_Drop", AudioCommand.Play("item_drop", AudioBusName.SFX))
                .AddEvent("Item_Place", AudioCommand.Play("item_place", AudioBusName.SFX))
                .AddEvent("Item_Open", AudioCommand.Play("item_open", AudioBusName.SFX))
                .AddEvent("Item_Close", AudioCommand.Play("item_close", AudioBusName.SFX))
                .AddEvent("Item_Deny", AudioCommand.Play("item_deny", AudioBusName.SFX))
                .AddEvent("Play_Music_Main", AudioCommand.SetState("Music", "Main"))
                .AddEvent("Play_Music_Menu", AudioCommand.SetState("Music", "Menu"))
                .AddEvent("Play_Music_Game", AudioCommand.SetState("Music", "Game"))
                .AddEvent("Stop_Music", AudioCommand.StopCurrent())
                // 主 BGM：全流程同一首，切场景不重播（MusicPlayer 常驻）。
                .MapMusic("Music", "Main", "bgm_game")
                .MapMusic("Music", "Menu", "bgm_menu")
                .MapMusic("Music", "Game", "bgm_game");

            return router;
        }
    }
}
