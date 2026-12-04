using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 单个状态。对应原游戏 TagState（207 行）。
    /// 原版还带显示名本地化、字符串↔int 解析；这里只保留数据本身，
    /// 显示文案交给上层的 InventoryItemDefinition 处理。
    /// </summary>
    public sealed class TagState
    {
        public string tag;
        /// <summary>数值型状态：温度、液体量、耐久…</summary>
        public int value;
        /// <summary>开关型状态：是否已鉴定、是否锁死…</summary>
        public bool enabled;

        public TagState(string tag) { this.tag = tag; }

        public TagState(string tag, int value, bool enabled = true)
        {
            this.tag = tag;
            this.value = value;
            this.enabled = enabled;
        }

        /// <summary>原版 IsEnabled() 的语义：显式开关或非零数值都算"有"。</summary>
        public bool IsEnabled()
        {
            return enabled || value != 0;
        }

        public TagState Clone()
        {
            return new TagState(tag, value, enabled);
        }

        public override string ToString()
        {
            if (!IsEnabled()) return tag + "=off";
            return value != 0 ? tag + "=" + value : tag + "=on";
        }
    }
}
