using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 化学流程总表。<b>一张资产装全部流程</b>，不是一条流程一个 .asset。
    ///
    /// 同样的理由已经用在 <see cref="ItemCatalogAsset"/> 和 <see cref="LiquidCatalogAsset"/> 上：
    /// 一张表能在 Inspector 里顺序读完、能一眼看出 id 有没有撞；一条一个文件则要跨文件比对，
    /// diff 时满屏新增删除。
    ///
    /// 位置：Assets/PSInventory/Resources/ChemProcedureCatalog.asset
    /// 放 Resources 下是为了让运行时靠名字直接加载，不用在场景里挂引用。
    /// </summary>
    [CreateAssetMenu(fileName = "ChemProcedureCatalog", menuName = "PSInventory/化学流程表", order = 20)]
    public class ChemProcedureCatalog : ScriptableObject
    {
        /// <summary>Resources.Load 用的名字。改文件名要同步改这里。</summary>
        public const string ResourceName = "ChemProcedureCatalog";

        public List<ChemProcedure> procedures = new List<ChemProcedure>();
    }

    /// <summary>
    /// 流程注册表。和 <see cref="ItemDirectory"/> / <see cref="LiquidDirectory"/> 同构：
    ///
    ///   Unity 运行时   → ChemRunner 之类在上电时 Load(Resources/ChemProcedureCatalog)
    ///   编辑器工具     → 直接 Load(资产上的 list)
    ///   测试（pstest） → 直接 Load(ChemProcedureSeed.Build())
    ///
    /// 三个入口同一个函数，不依赖引擎启动流程 —— 否则纯数据校验又得开 Unity。
    /// </summary>
    public static class ChemProcedureDirectory
    {
        private static readonly Dictionary<string, ChemProcedure> byId =
            new Dictionary<string, ChemProcedure>(StringComparer.Ordinal);

        private static readonly List<ChemProcedure> all = new List<ChemProcedure>();
        private static bool loaded;

        /// <summary>当前表里的全部流程（按注册顺序）。第一次访问时兜底加载种子表。</summary>
        public static IReadOnlyList<ChemProcedure> All
        {
            get { EnsureLoaded(); return all; }
        }

        /// <summary>
        /// 装一张表。重复调用是整表替换，不是追加。
        /// id 为空或重复直接抛 —— 和 ItemDirectory 同一条规矩：
        /// 静默忽略的结果是"为什么这条配方不生效"要查半天。
        /// </summary>
        public static void Load(IEnumerable<ChemProcedure> procedures)
        {
            byId.Clear();
            all.Clear();

            if (procedures != null)
            {
                foreach (ChemProcedure p in procedures)
                {
                    if (p == null) continue;

                    if (string.IsNullOrEmpty(p.id))
                    {
                        throw new ArgumentException(
                            "[ChemProcedureDirectory] 有一条流程没有 id（displayName=\"" + p.displayName + "\"）。");
                    }
                    if (byId.ContainsKey(p.id))
                    {
                        throw new ArgumentException("[ChemProcedureDirectory] 流程 id 重复：" + p.id + "。");
                    }

                    byId.Add(p.id, p);
                    all.Add(p);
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

        /// <summary>还没人 Load 过就用种子表兜底。</summary>
        public static void EnsureLoaded()
        {
            if (loaded) return;
            Load(ChemProcedureSeed.Build());
        }

        public static ChemProcedure Get(string id)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(id)) return null;

            ChemProcedure p;
            return byId.TryGetValue(id, out p) ? p : null;
        }

        /// <summary>
        /// 按产物反查流程。成型机的"选配方"就是这张表：
        /// 玩家手里那瓶液体能做什么，由产物 id 决定不了，得挨条试
        /// <see cref="ChemProcedureRules.BlockedReason"/> —— 但 UI 上先列出全部可能的产物。
        /// </summary>
        public static ChemProcedure ByProduct(string productItemId)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(productItemId)) return null;

            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i].productItemId == productItemId) return all[i];
            }
            return null;
        }

        /// <summary>
        /// 这一瓶液体现在能做成的产物（第一条能过的流程），没有就 null。
        /// 成型机在"玩家没选配方"时拿它给个默认答案。
        /// </summary>
        public static ChemProcedure FindReady(IList<LiquidAmount> contents)
        {
            EnsureLoaded();

            for (int i = 0; i < all.Count; i++)
            {
                ChemProcedure p = all[i];
                if (p != null && ChemProcedureRules.CanFinish(contents, p)) return p;
            }
            return null;
        }
    }
}
