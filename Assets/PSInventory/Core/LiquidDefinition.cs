using System;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 一种液体（或一种可溶物）的静态定义。对应原游戏 <c>Liquid</c>（580 行，其中 480 行是 36 条数据）。
    ///
    /// 和 <see cref="ItemDefinition"/> 是同一套思路：**一份定义，所有实例共享**。
    /// 装了多少在 <see cref="LiquidContainerState"/> 里，不在这里 —— 那是个体差异。
    ///
    /// 原版对照（<c>ps_decomp/Liquid.cs</c>）的字段几乎全保留了，只做了三件事：
    ///  · <c>part</c> / <c>currentPart</c> 两个字符串常量派生字段删掉 —— 那是给 tag 系统用的，
    ///    我们现在按 id 存，不需要预先拼 "CURRENT_PART_WATER" 这种键；
    ///  · <c>color</c> 从十六进制字符串改成 Color32（原版每次混色都要 TryParseHtmlString）；
    ///  · <c>OnEnterSystem</c> / <c>OnLeftSystem</c> 两个 Action 挪出去 —— 它们改的是动物基因，
    ///    和"背包里有瓶液体"这件事无关，等牲畜系统真做进来再挂。
    /// </summary>
    [Serializable]
    public sealed class LiquidDefinition
    {
        /// <summary>唯一 id。存档只认它，不认显示名。</summary>
        public string id;

        /// <summary>显示名。原版走 <c>LocHelper.GetLocalizedMechanic("liquid_xxx")</c>，本地化表还没接。</summary>
        public string displayName;

        /// <summary>一句话说明这是什么。tooltip 里用。</summary>
        public string description;

        // ── 表现 ──

        /// <summary>混色用的基色。原版默认 "67aaa5"（青绿）。</summary>
        public Color32 color = new Color32(0x67, 0xAA, 0xA5, 255);

        /// <summary>
        /// 混色权重。原版 <c>colorMultiplier</c>：同样是 1ml，重金属会把整瓶水染暗，
        /// 因为它权重是 4。没有这个系数，一丁点污染物会被主液体彻底稀释掉，看不出来。
        /// </summary>
        public int colorWeight = 1;

        // ── 过滤 ──

        /// <summary>
        /// 颗粒尺寸。滤芯按这个判能不能拦住 —— 数值越小越难滤（原版 2 是化学污染物，200 是植物纤维）。
        /// </summary>
        public int particleSize = 10;

        /// <summary>净化机对它的最高提纯上限。</summary>
        public int maxPurityFromMachine;

        /// <summary>净化机单次能去除多少（µl）。</summary>
        public int purifierRemoveAmount;

        /// <summary>能不能被净化机去除。水是基准，设 false。</summary>
        public bool canBeRemovedByPurifier = true;

        /// <summary>低于这个浓度滤芯就不管了。</summary>
        public double filterMinimumPurity;

        /// <summary>过滤 1 次消耗的滤芯耐久。</summary>
        public int filterDurabilityUsage = 2;

        /// <summary>过滤 1 次能处理多少 µl。</summary>
        public int filterVolumeRemoved = 1000;

        // ── 物理 ──

        /// <summary>沸点（摄氏度）。0 表示不挥发。</summary>
        public double boilingPoint;

        /// <summary>会不会挥发。原版是 <c>SetBoilingPoint()</c> 的副作用，这里拆成独立字段更好读。</summary>
        public bool isEvaporative;

        // ── 生理 ──

        /// <summary>致死量系数。0 = 无毒。</summary>
        public double lethality;

        /// <summary>成瘾性。</summary>
        public int addictiveness;

        /// <summary>欣快感。</summary>
        public double euphoria;

        /// <summary>每日代谢量。大于 0 才算"能喝的东西"（原版 <c>IngestableLiquids</c> 就是这个过滤条件）。</summary>
        public int metabolismRatePerDay;

        public LiquidDefinition() { }

        public LiquidDefinition(string id, string displayName, string colorHex)
        {
            this.id = id;
            this.displayName = displayName;
            color = ParseHex(colorHex);
        }

        /// <summary>是不是纯水。原版 <c>LIQUID_WATER</c> 那条的唯一特殊之处。</summary>
        public bool isWater { get { return id == LiquidDirectory.WaterId; } }

        /// <summary>能不能喝。原版按 <c>metabolismRatePerDay &gt; 0</c> 筛。</summary>
        public bool isIngestable { get { return metabolismRatePerDay > 0; } }

        public bool isToxic { get { return lethality > 0.0; } }

        /// <summary>
        /// 原版存的是不带 # 的六位十六进制串，36 条里写错了也发现不了（<c>TryParseHtmlString</c> 失败只在混色时静默跳过）。
        /// 这里在构造期就解析，写错立刻是黑色，一眼能看出来。
        /// </summary>
        public static Color32 ParseHex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return new Color32(0x67, 0xAA, 0xA5, 255);
            string h = hex[0] == '#' ? hex.Substring(1) : hex;
            if (h.Length != 6) return new Color32(0, 0, 0, 255);

            int r = HexPair(h, 0), g = HexPair(h, 2), b = HexPair(h, 4);
            if (r < 0 || g < 0 || b < 0) return new Color32(0, 0, 0, 255);
            return new Color32((byte)r, (byte)g, (byte)b, 255);
        }

        private static int HexPair(string s, int i)
        {
            int hi = HexDigit(s[i]), lo = HexDigit(s[i + 1]);
            return hi < 0 || lo < 0 ? -1 : hi * 16 + lo;
        }

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        public override string ToString()
        {
            return id + "(" + displayName + ")";
        }
    }
}
