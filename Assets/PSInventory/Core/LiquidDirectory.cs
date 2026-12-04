using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 液体注册表。对应原游戏 <c>Liquid.Liquids</c> + <c>Liquid.LiquidDict</c>（两个静态字段）。
    ///
    /// 和 <see cref="ItemDirectory"/> 同一套契约，故意长得一样 —— 一块代码里如果有两种
    /// "查表"写法，读的人每次都要重新判断当前用的是哪一种：
    ///
    ///   Unity 运行时   → ItemsBootstrap 调 Load(Resources/LiquidCatalog)
    ///   编辑器工具     → 直接 Load(资产上的 list)
    ///   测试           → Load(LiquidSeed.Build()) 或自己造几条塞进来
    ///
    /// 原版的两个问题这里都堵住了：
    ///  · 表是 <c>public static List</c>，谁都能 .Add / .Remove / 改顺序 —— 现在只能 Load 整表替换；
    ///  · <c>GetLiquidFromId</c> 找不到就 <c>LogError</c> 然后返回 null，调用方接着就 NullReference。
    ///    现在 <see cref="Get"/> 返回 null 但 <see cref="Require"/> 直接抛，两种意图分开表达。
    /// </summary>
    public static class LiquidDirectory
    {
        /// <summary>水的 id。基准物，纯度、价格、"能不能喝"全以它为参照。</summary>
        public const string WaterId = "water";

        /// <summary>
        /// 微生物的 id。过滤里有个特例专认它：<b>滤材拦不住微生物，只有 UV 滤芯能</b>
        /// （原版 <c>WaterHelper.HandleFilter</c> 里 <c>identifier.Equals("microbe")</c> 那两处）。
        /// 提成常量是因为它出现在过滤算法里，写字符串容易拼错且拼错了不会报错。
        /// </summary>
        public const string MicrobeId = "microbe";

        private static readonly Dictionary<string, LiquidDefinition> byId =
            new Dictionary<string, LiquidDefinition>(StringComparer.Ordinal);

        private static readonly List<LiquidDefinition> all = new List<LiquidDefinition>();

        private static bool loaded;

        /// <summary>当前表里的全部定义（按注册顺序）。第一次访问时兜底加载种子表。</summary>
        public static IReadOnlyList<LiquidDefinition> All
        {
            get { EnsureLoaded(); return all; }
        }

        /// <summary>
        /// 装一张表。唯一的数据入口，重复调用是整表替换。
        ///
        /// id 为空或重复直接抛：液体的 id 会被写进存档，静默忽略一条意味着
        /// 读档时一瓶"酸液"变成另一种东西，而且不会报错。
        /// </summary>
        public static void Load(IEnumerable<LiquidDefinition> defs)
        {
            byId.Clear();
            all.Clear();

            if (defs != null)
            {
                foreach (LiquidDefinition def in defs)
                {
                    if (def == null) continue;

                    if (string.IsNullOrEmpty(def.id))
                    {
                        throw new ArgumentException(
                            "[LiquidDirectory] 有一条液体没有 id（displayName=\"" + def.displayName + "\"）。");
                    }
                    if (byId.ContainsKey(def.id))
                    {
                        throw new ArgumentException("[LiquidDirectory] id 重复：" + def.id + "。");
                    }

                    byId.Add(def.id, def);
                    all.Add(def);
                }
            }

            loaded = true;
        }

        public static void Reset()
        {
            byId.Clear();
            all.Clear();
            loaded = false;
        }

        /// <summary>还没人 Load 过就用种子表兜底，保证空工程不会拿到空表。</summary>
        public static void EnsureLoaded()
        {
            if (loaded) return;
            Load(LiquidSeed.Build());
        }

        /// <summary>查不到返回 null。只在"允许缺失"的地方用。</summary>
        public static LiquidDefinition Get(string id)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(id)) return null;

            LiquidDefinition def;
            return byId.TryGetValue(id, out def) ? def : null;
        }

        /// <summary>
        /// 查不到就抛。数据里写死了 id 的地方（配方、初始装填、存档还原）应该用这个 ——
        /// id 打错是**作者错误**，不是运行时的正常分支，越早炸越省事。
        /// </summary>
        public static LiquidDefinition Require(string id)
        {
            LiquidDefinition def = Get(id);
            if (def == null)
            {
                throw new ArgumentException("[LiquidDirectory] 没有 id 为 '" + id + "' 的液体。");
            }
            return def;
        }

        public static bool Has(string id)
        {
            EnsureLoaded();
            return !string.IsNullOrEmpty(id) && byId.ContainsKey(id);
        }

        /// <summary>水。36 条里唯一需要经常直接拿到的一条。</summary>
        public static LiquidDefinition Water { get { return Get(WaterId); } }
    }
}
