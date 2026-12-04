using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 一关的"选关卡片"数据：叫什么、进哪个场景、什么颜色、排第几。
    ///
    /// ── 和 LevelPreset 的分工 ──
    /// 两者都叫"关卡"，但不是一回事，别合并：
    ///   LevelCatalog   = 选关界面<b>看得见的卡片</b>（名字/场景/色块），玩家在菜单上点的那张。
    ///   LevelPreset / HydroponicPreset = 进关后<b>摆什么物品</b>（模板数据）。
    /// 一个管"去哪"，一个管"到了摆什么"。关卡表里只存场景名这个字符串，
    /// 不直接引用场景资产 —— 场景在 Build Settings 里靠名字加载，存引用反而会在打包时丢。
    ///
    /// ── 为什么一张总表 ──
    /// 和 ItemCatalog / ChemProcedureCatalog 同构：一张表能在 Inspector 里顺序读完、
    /// 一眼看出 id / 场景名有没有撞；一关一个文件要跨文件比对，diff 时满屏新增删除。
    /// </summary>
    [CreateAssetMenu(fileName = "LevelCatalog", menuName = "PSInventory/关卡表", order = 30)]
    public class LevelCatalog : ScriptableObject
    {
        /// <summary>Resources.Load 用的名字。改文件名要同步改这里。</summary>
        public const string ResourceName = "LevelCatalog";

        public List<LevelDefinition> levels = new List<LevelDefinition>();
    }

    /// <summary>选关界面上的一张卡片。</summary>
    [Serializable]
    public sealed class LevelDefinition
    {
        [Tooltip("唯一 id。重复会在 LevelDirectory.Load 里抛错，不会静默覆盖。")]
        public string id;

        [Tooltip("按钮上显示的名字。")]
        public string displayName;

        [Tooltip("副标题，显示在名字下面一行。可留空。")]
        public string subtitle;

        [Tooltip("SceneManager.LoadScene 用的场景名。必须在 Build Settings 里登记。")]
        public string sceneName;

        // ── 这一关摆什么 ──
        //
        // 两个字段二选一，都留空 = 用场景 / 预制体自己配的那套。
        // 为什么分成两个而不是一个，因为两种配货单的语义不同：
        //   LevelPreset       = 往里摆东西（散装货物）
        //   HydroponicPreset  = 摆一台"装好水和种子的机器"（有装配逻辑）
        // 硬合并成一个就得在运行时判类型，那比多一个字段难读。

        [Tooltip("这一关的配货单：Resources 下的路径，不含扩展名（例如 Levels/L1_梦尘）。\n" +
                 "填了这个，场景里摆什么就完全由它决定，场景自己那套不再生效。")]
        public string presetResource;

        [Tooltip("这一关的水培配货单路径（Resources 下，不含扩展名）。和 presetResource 二选一。")]
        public string hydroponicResource;

        // ── 这一关的「阈值」──
        //
        // 手册关上，"过关"只有一件事可判：**做出那件东西**。
        // 所以阈值就是一个物品 id —— 背包里出现它就算达标。
        // 不判纯度、不判数量：那两样现在都还没有可信的数据（纯度分级没做、
        // 产量取决于玩家投多少料），硬判会变成"看着有分其实随便"。

        [Tooltip("阈值：背包里出现这件物品就算达标（填 ItemDirectory 的 id）。留空 = 这一关没有目标。")]
        public string goalItemId;

        [Tooltip("阈值的人话，显示在顶栏。留空则用目标物品的名字自动生成。")]
        public string goalText;

        [Tooltip("没图时的色块。选关按钮和关卡卡片都用它，和实际游戏里的物品配色呼应。")]
        public Color32 tint = new Color32(120, 175, 130, 255);

        [Tooltip("排序。小的排前面。")]
        public int order;

        [Tooltip("灰掉不可选。阶段一先用它占位，解锁逻辑还没接。")]
        public bool locked;

        public LevelDefinition() { }

        public LevelDefinition(string id, string displayName, string subtitle, string sceneName,
            Color32 tint, int order, bool locked = false)
        {
            this.id = id;
            this.displayName = displayName;
            this.subtitle = subtitle;
            this.sceneName = sceneName;
            this.tint = tint;
            this.order = order;
            this.locked = locked;
        }
    }

    /// <summary>
    /// 关卡注册表。和 ItemDirectory / ChemProcedureDirectory 同构：
    ///   Unity 运行时 → LevelSelectController.Awake 里 Load(Resources/LevelCatalog)
    ///   编辑器工具   → 直接 Load(资产上的 list)
    ///   测试         → 直接 Load(LevelCatalogSeed.Build())
    /// 三个入口同一个函数，不依赖引擎启动流程。
    /// </summary>
    public static class LevelDirectory
    {
        private static readonly Dictionary<string, LevelDefinition> byId =
            new Dictionary<string, LevelDefinition>(StringComparer.Ordinal);
        private static readonly List<LevelDefinition> all = new List<LevelDefinition>();
        private static bool loaded;

        public static IReadOnlyList<LevelDefinition> All
        {
            get { EnsureLoaded(); return all; }
        }

        /// <summary>整表替换，不是追加。空 id / 重复 id 直接抛，和 ItemDirectory 同一条规矩。</summary>
        public static void Load(IEnumerable<LevelDefinition> levels)
        {
            byId.Clear();
            all.Clear();

            if (levels != null)
            {
                foreach (LevelDefinition def in levels)
                {
                    if (def == null) continue;
                    if (string.IsNullOrEmpty(def.id))
                        throw new ArgumentException("[LevelDirectory] 有一关没有 id。");
                    if (byId.ContainsKey(def.id))
                        throw new ArgumentException("[LevelDirectory] 关卡 id 重复：" + def.id);
                    if (string.IsNullOrEmpty(def.sceneName))
                        throw new ArgumentException("[LevelDirectory] 关卡 \"" + def.id + "\" 没填 sceneName。");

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

        public static void EnsureLoaded()
        {
            if (loaded) return;
            Load(LevelCatalogSeed.Build());
        }

        public static LevelDefinition Get(string id)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(id)) return null;
            LevelDefinition def;
            return byId.TryGetValue(id, out def) ? def : null;
        }

        /// <summary>按 order 升序返回，给选关界面用。</summary>
        public static List<LevelDefinition> Sorted()
        {
            EnsureLoaded();
            var list = new List<LevelDefinition>(all);
            list.Sort(delegate(LevelDefinition a, LevelDefinition b)
            {
                if (a.order != b.order) return a.order.CompareTo(b.order);
                return string.CompareOrdinal(a.id, b.id);
            });
            return list;
        }
    }
}
