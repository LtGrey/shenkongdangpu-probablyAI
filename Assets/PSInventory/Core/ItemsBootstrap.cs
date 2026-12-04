using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 把 Resources 下的三张表装进各自的注册表：物品 → <see cref="ItemDirectory"/>、
    /// 液体 → <see cref="LiquidDirectory"/>、化学流程 → <see cref="ChemProcedureDirectory"/>。
    ///
    /// 顺序有讲究：流程表最后装。它引用的机器 id、液体 id、产物 id 都要拿前两张表核对，
    /// 反过来装会让启动时的校验满屏"不存在"，而那是假警报。
    ///
    /// 只在 Unity 运行时生效：pstest / psverify 这类校验工程没有引擎启动流程，
    /// 这个特性不会被调用，它们自己调 Load()。
    /// 这是有意的 —— 数据入口不能依赖引擎生命周期，否则工具和测试全得假装 Unity 存在。
    ///
    /// 时机选 BeforeSceneLoad：InventoryPanel.Awake 里可能就要用到物品表，
    /// 等 AfterSceneLoad 就晚了。
    /// </summary>
    public static class ItemsBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            LoadItems();
            LoadLiquids();
            LoadProcedures();
            LoadLevels();
            ValidateCatalog();
        }

        /// <summary>
        /// 数据体检。只在编辑器 / 开发构建里跑。
        ///
        /// 为什么不进正式包：数据在出包那一刻就冻结了，Release 里跑校验零收益，
        /// 而它要遍历全表拼字符串，纯粹是白花启动时间。
        ///
        /// 为什么在启动时跑而不是等出问题再查：物品定义里全是字符串引用（液体 id、
        /// 贴图名、字符画），写错编译器一声不吭。启动时报出来，比让玩家看到 unknown 图标好。
        /// </summary>
        private static void ValidateCatalog()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            List<CatalogValidator.Issue> issues = CatalogValidator.Validate(ItemDirectory.All);
            if (issues == null || issues.Count == 0) return;

            bool hasError = false;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].isError) { hasError = true; break; }
            }

            string report = CatalogValidator.Report(issues);
            if (hasError) Debug.LogError(report);
            else Debug.LogWarning(report);

            // 流程表也要体检。它查的是"这条配方引用的机器/液体/产物对不对" ——
            // 和物品表那套是两个输入，共用一种 Issue。分开报，免得两种错混在一段日志里。
            List<CatalogValidator.Issue> procIssues = ChemProcedureValidator.Validate(ChemProcedureDirectory.All);
            if (procIssues == null || procIssues.Count == 0) return;

            bool procError = false;
            for (int i = 0; i < procIssues.Count; i++)
            {
                if (procIssues[i].isError) { procError = true; break; }
            }

            string procReport = CatalogValidator.Report(procIssues);
            if (procError) Debug.LogError(procReport);
            else Debug.LogWarning(procReport);
#endif
        }

        /// <summary>
        /// 装化学流程表。和物品表同一条路：有资产用资产，没资产用种子。
        ///
        /// 顺序必须在物品和液体<b>之后</b>：流程表里的引用（机器 id、液体 id、产物 id）
        /// 是拿另外两张表去核对的，反过来装会让校验在启动时满屏"不存在"。
        /// </summary>
        private static void LoadProcedures()
        {
            ChemProcedureCatalog asset = Resources.Load<ChemProcedureCatalog>(ChemProcedureCatalog.ResourceName);

            if (asset != null && asset.procedures != null && asset.procedures.Count > 0)
            {
                ChemProcedureDirectory.Load(asset.procedures);
                return;
            }

            List<ChemProcedure> seed = ChemProcedureSeed.Build();
            ChemProcedureDirectory.Load(seed);

            Debug.LogWarning(
                "[PSInventory] 没找到 Resources/" + ChemProcedureCatalog.ResourceName + "（或表是空的），" +
                "正在用代码里的流程种子（" + seed.Count + " 条）。" +
                "要改成可编辑的资产，用菜单 Tools/PSInventory/化学/生成流程资产。");
        }

        /// <summary>
        /// 装关卡表。选关界面用它列按钮。没有资产就用种子表，
        /// 空工程第一次打开也能看到关卡列表（点进去的场景得在 Build Settings 里才行）。
        /// </summary>
        private static void LoadLevels()
        {
            LevelCatalog asset = Resources.Load<LevelCatalog>(LevelCatalog.ResourceName);
            if (asset != null && asset.levels != null && asset.levels.Count > 0)
            {
                LevelDirectory.Load(asset.levels);
                return;
            }

            LevelDirectory.Load(LevelCatalogSeed.Build());
        }

        private static void LoadItems()
        {
            ItemCatalogAsset asset = Resources.Load<ItemCatalogAsset>(ItemCatalogAsset.ResourceName);

            if (asset != null && asset.items != null && asset.items.Count > 0)
            {
                ItemDirectory.Load(asset.items);
                return;
            }

            // 走到这说明资产还没建。不报错，用种子表先跑起来 ——
            // 空工程第一次打开就是这个状态，报 Error 只会让人以为工程坏了。
            // 这里显式 Load 是为了让日志能报出件数，也避免和 ItemDirectory 的兜底逻辑走岔。
            List<ItemDefinition> seed = ItemCatalogSeed.Build();
            ItemDirectory.Load(seed);

            Debug.LogWarning(
                "[PSInventory] 没找到 Resources/" + ItemCatalogAsset.ResourceName + "（或表是空的），" +
                "正在用代码里的种子数据（" + seed.Count + " 件）。功能正常，但图标走的是「按文件名找图」那条兜底路——" +
                "它依赖 AssetDatabase，打包后不存在，出包会变成一片色块。" +
                "要修：菜单 Tools/PSInventory/物品/重建并绑定贴图（编辑器空闲时也会自动建一次）。");
        }

        private static void LoadLiquids()
        {
            LiquidCatalogAsset asset = Resources.Load<LiquidCatalogAsset>(LiquidCatalogAsset.ResourceName);

            if (asset != null && asset.liquids != null && asset.liquids.Count > 0)
            {
                LiquidDirectory.Load(asset.liquids);
                return;
            }

            // 液体表缺失不值得警告：正常情况下它就是一条都不会缺，
            // 缺了也是"还没建资产"，和物品那边一个道理，只是这里更不该刷日志。
            LiquidDirectory.Load(LiquidSeed.Build());
        }
    }
}
