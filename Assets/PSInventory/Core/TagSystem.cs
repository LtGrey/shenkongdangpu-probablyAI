using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 通用状态袋。对应原游戏 TagSystem（189 行，内部就是 Dictionary&lt;string, TagState&gt;）。
    /// 容器和物品都继承它，所以任何东西都能挂任意状态，不用改类。
    /// </summary>
    public class TagSystem
    {
        public Dictionary<string, TagState> dict { get; private set; }

        public TagSystem()
        {
            dict = new Dictionary<string, TagState>();
        }

        public TagSystem(TagSystem other)
        {
            dict = new Dictionary<string, TagState>();
            if (other == null) return;
            foreach (var kv in other.dict) dict[kv.Key] = kv.Value.Clone();
        }

        public TagSystem Clear()
        {
            dict.Clear();
            return this;
        }

        public TagSystem Clone()
        {
            return new TagSystem(this);
        }

        public bool IsTag(string tag)
        {
            TagState s;
            return dict.TryGetValue(tag, out s) && s.IsEnabled();
        }

        public int Get(string tag, int fallback = 0)
        {
            TagState s;
            return dict.TryGetValue(tag, out s) ? s.value : fallback;
        }

        /// <summary>写数值状态。传 0 等于关掉。</summary>
        public TagSystem Set(string tag, int value)
        {
            TagState s;
            if (!dict.TryGetValue(tag, out s))
            {
                s = new TagState(tag);
                dict[tag] = s;
            }
            s.value = value;
            s.enabled = value != 0;
            return this;
        }

        public TagSystem SetFlag(string tag, bool on = true)
        {
            TagState s;
            if (!dict.TryGetValue(tag, out s))
            {
                s = new TagState(tag);
                dict[tag] = s;
            }
            s.enabled = on;
            return this;
        }

        public TagSystem Remove(string tag)
        {
            dict.Remove(tag);
            return this;
        }
    }
}
