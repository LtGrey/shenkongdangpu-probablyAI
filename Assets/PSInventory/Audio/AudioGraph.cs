using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// Bus 名。和 Wwise 的 Bus 树对应，代码只认这几个字符串，
    /// 不认 AudioSource —— 换设备/换混音方案不用动调用方。
    /// </summary>
    public static class AudioBusName
    {
        public const string Master = "Master";
        public const string Music = "Music";
        public const string SFX = "SFX";
        public const string UI = "UI";
        /// <summary>Send 的目标总线：所有总线把混响送到这里，只挂一个效果器。</summary>
        public const string Reverb = "Reverb";
    }

    /// <summary>
    /// 一条 Bus 的定义。纯数据，不碰 UnityEngine.Audio —— 这样 pstest 能真测路由。
    /// </summary>
    public sealed class AudioBusDef
    {
        public string name;
        /// <summary>父 Bus 名；null 表示根。</summary>
        public string parent;
        public float volume;
        public bool mute;
        public bool solo;
        /// <summary>目标 Bus 名 → 发送量 0~1。只算路由，不做 DSP。</summary>
        public readonly Dictionary<string, float> sends = new Dictionary<string, float>();

        public AudioBusDef(string name, string parent = null)
        {
            this.name = name;
            this.parent = parent;
            volume = 1f;
        }

        public AudioBusDef Volume(float v) { volume = Clamp01(v); return this; }
        public AudioBusDef Mute(bool value) { mute = value; return this; }
        public AudioBusDef Solo(bool value) { solo = value; return this; }

        /// <summary>加一条 Send。重复加同名目标按覆盖算（后写胜出）。</summary>
        public AudioBusDef Send(string target, float amount)
        {
            if (!string.IsNullOrEmpty(target)) sends[target] = Clamp01(amount);
            return this;
        }

        internal static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
    }

    /// <summary>
    /// Bus 图：管音量层级、mute/solo、Send 路由。
    ///
    /// ── 为什么有效音量是"沿父链相乘" ──
    /// Wwise 就是这么算的：Master 降一半，Music 再降一半，最终 1/4。
    /// 这样设置页调一个 Master，所有子总线一起动，不用挨个找 AudioSource。
    ///
    /// ── Send 只算量，不挂效果 ──
    /// 轻量版没有真正的混响 DSP。Send 表达的是"这条总线的信号有多少送到了 Reverb"，
    /// 播放层将来拿到这个量去接 AudioMixer 的 Reverb 总线即可；现在先把它算准，
    /// 免得以后要接混响时发现路由数据没地方放。
    /// </summary>
    public sealed class AudioGraph
    {
        private readonly Dictionary<string, AudioBusDef> defs = new Dictionary<string, AudioBusDef>();

        public AudioGraph Add(AudioBusDef def)
        {
            if (def != null && !string.IsNullOrEmpty(def.name)) defs[def.name] = def;
            return this;
        }

        public AudioBusDef Get(string name)
        {
            AudioBusDef d;
            return name != null && defs.TryGetValue(name, out d) ? d : null;
        }

        public bool Exists(string name) { return Get(name) != null; }

        /// <summary>
        /// 实际出声音量：自己 × 所有祖先，任一环 mute 归零；
        /// 有 bus 开了 solo 时，只有 solo 总线及其祖先链听得到。
        /// </summary>
        public float EffectiveVolume(string name)
        {
            AudioBusDef d = Get(name);
            if (d == null || d.mute || !HeardUnderSolo(name)) return 0f;

            float v = d.volume;
            string p = d.parent;
            int guard = 0;
            while (p != null && guard++ < 32)
            {
                AudioBusDef parent = Get(p);
                if (parent == null) break;
                if (parent.mute) return 0f;
                v *= parent.volume;
                p = parent.parent;
            }
            return AudioBusDef.Clamp01(v);
        }

        /// <summary>from 直达 to 的发送量（不乘音量，就是配置值）。</summary>
        public float Send(string from, string to)
        {
            AudioBusDef d = Get(from);
            if (d == null || to == null) return 0f;
            float amount;
            return d.sends.TryGetValue(to, out amount) ? amount : 0f;
        }

        /// <summary>
        /// 所有总线送进 target 的信号总量（各自乘过有效音量）。
        /// 将来 Reverb 总线挂效果器时，这个数就是它的输入强度。
        /// </summary>
        public float SendInto(string target)
        {
            if (string.IsNullOrEmpty(target)) return 0f;
            float sum = 0f;
            foreach (KeyValuePair<string, AudioBusDef> kv in defs)
            {
                if (kv.Key == target) continue;
                float amount;
                if (kv.Value.sends.TryGetValue(target, out amount))
                    sum += amount * EffectiveVolume(kv.Key);
            }
            return AudioBusDef.Clamp01(sum);
        }

        private bool HeardUnderSolo(string name)
        {
            bool anySolo = false;
            foreach (KeyValuePair<string, AudioBusDef> kv in defs)
            {
                if (kv.Value.solo) { anySolo = true; break; }
            }
            if (!anySolo) return true;

            foreach (KeyValuePair<string, AudioBusDef> kv in defs)
            {
                if (!kv.Value.solo) continue;
                string cur = kv.Key;
                int guard = 0;
                while (cur != null && guard++ < 32)
                {
                    if (cur == name) return true;
                    AudioBusDef d = Get(cur);
                    cur = d == null ? null : d.parent;
                }
            }
            return false;
        }
    }
}
