using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 关卡表的代码种子。和 ItemCatalogSeed / ChemProcedureSeed 同一条路：
    /// 没有 .asset 时用它兜底，让空工程第一次打开也能选关；有资产时以资产为准。
    ///
    /// ── 2026-12-01 改版：关卡 = 手册里的一条 ──
    /// 之前这里是"一个场景一张卡"，所以想加一关就得复制一个场景。
    /// 现在 <see cref="LevelDefinition.presetResource"/> 把"摆什么"从场景里拆了出来，
    /// 于是**同一个场景能挂好几关**：手册写了几条配方，就是几张卡，
    /// 差别只在配货单。场景（窗口布局、锚点、缩放）永远只维护一份。
    ///
    /// 加一关 = 这里加一行 + 做一份配货单资产（Resources/Levels/xxx.asset）。
    /// 不需要动场景，也不需要动 Build Settings —— 场景名复用已有的那个。
    ///
    /// ── 文件里的先后 ≠ 选关里的先后 ──
    /// 选关界面按 <see cref="LevelDefinition.order"/> 升序排（见 <see cref="LevelDirectory.Sorted"/>），
    /// 和 list.Add 的顺序无关。当前编排：第一/二/三章 = 10/20/30，水培线 = 40/50/60，沙盒 = 90。
    /// </summary>
    public static class LevelCatalogSeed
    {
        public static List<LevelDefinition> Build()
        {
            var list = new List<LevelDefinition>();

            // ── 水培线 1：水培工坊（order 40）──
            // 走 HydroponicPreset 的两关之一（另一关是下面的基因工坊）——
            // 要"机器已经装好水和种子"，那是装配逻辑，不是摆货。
            list.Add(new LevelDefinition
            {
                id = "hydroponic_demo",
                displayName = "水培工坊",
                subtitle = "HYDROPONICS · 水质决定长势",
                sceneName = "HydroponicScene",
                hydroponicResource = "Hydroponics/HydroponicPreset_Demo",
                tint = new Color32(120, 175, 130, 255),
                order = 40,
            });

            // ── 水培线 2：基因工坊（order 50）──
            // 水培工坊的下一站，只差一台 DNA 操作台：同一套生长系统，但种子不再是"天生什么就是什么"。
            // 配货单里的四样种子是按<b>改造难度</b>选的，不是随手凑的：
            //   （数字 = 复杂度 → 成功率，公式见 PlantGenetics.SuccessChance）
            //   填充草  天生 5 条 + 简基因组 II → 复杂度 -8 → 95%，随便改
            //   咖啡    一条特性都没有（原版那三条靠化学灌注，我们没接）→ 0 → 95，最好的写入靶子
            //   水苇    只有强韧 I → 0 → 95
            //   营养果  繁基因组 II → +8 → 55%，摆一颗让人知道"不是所有种子都好改"
            // 所以这一关不需要教学文本：先拿填充草抽一条，再写进咖啡，两下就看懂复杂度是什么了。
            //
            // 磁盘给 12 片。一块盘 = 同时只能记一条特性（写进去时带 N 次，天生几级就几次），
            // 所以「磁盘数」实际就是「手上能同时摊开几条特性」：抽 4 条就得占 4 块。
            // 6 片的时候抽完两颗种子就满了，想回头做对比得先消耗掉一批；12 片够三颗种子的
            // 特性全抽出来摊在桌上，边看边挑。
            // 模组是稳定器（降发热）+ 精度（提成功率），这一关不碰过滤器：抽的是"全部特性"。
            list.Add(new LevelDefinition
            {
                id = "hydroponic_dnalab",
                displayName = "基因工坊",
                subtitle = "DNA · 抽离 → 写入 → 回种洗热",
                sceneName = "HydroponicScene",
                hydroponicResource = "Hydroponics/HydroponicPreset_DnaLab",
                tint = new Color32(146, 132, 196, 255),
                order = 50,
            });

            // ── 水培线 3：基因工坊（劣株）（order 60）──
            // 上一关是正特性线：填充草天生四条好本事，抽出来写进空靶子，一路顺。
            // 这一关反过来，只有一件事可看：**负特性长什么样**。
            //
            //   科顿棉  丰产 III / 费水 II / 娇弱 II / 迟生 I —— 四条里三条是 negative
            //   蓝莓    多年生 I（复杂度 +5，全表最高，抽出来是"正面"盘的极限值）
            //   营养果  繁基因组 II → +8 → 52 周期 / 55%（唯一一只要跑一分钟才出结果的）
            //   咖啡    空靶子，写脏东西专用
            //
            // 抽出来是"负面"那张盘。六张磁盘图里，负特性这张只有这一关能看到 ——
            // 上一个关卡的填充草一条 negative 都没有。
            //
            // 模组只给稳定器 + **负过滤器**，正过滤器拿掉了：
            // PlanDna 里正负过滤器同时生效会把抽离池筛空（"拔掉一个再试"），
            // 而这关的核心玩法就是抽负特性 —— 两个都塞进去等于一进关就玩不了。
            // 磁盘同样 12 片，理由和上一关一样。
            //
            // 顺带能看到一个反直觉的机制：往咖啡里写一条负数特性，下一次操作的复杂度
            // 会变负（-2×2），被 max(0, …) 夹回 0 —— 也就是说**改脏不会让种子更难改**。
            // 这不是漏算，原版就这么写的：代价在产量上，不在编辑难度上。
            list.Add(new LevelDefinition
            {
                id = "hydroponic_dnaneg",
                displayName = "基因工坊 · 劣株",
                subtitle = "DNA · 负特性与它的盘",
                sceneName = "HydroponicScene",
                hydroponicResource = "Hydroponics/HydroponicPreset_DnaNegative",
                tint = new Color32(168, 118, 128, 255),
                order = 60,
            });

            // ── 第一章：梦尘 ──
            // 手册第一篇，也是现在唯一能从头跑到尾的一条：
            //   研磨 → 加酒精 40~60°C 萃取 → 蒸发抽干 → 成型
            list.Add(new LevelDefinition
            {
                id = "chem_dream_dust",
                displayName = "第一章 · 梦尘",
                subtitle = "化学入门指南 · 研磨 → 萃取 → 蒸发 → 成型",
                sceneName = "HydroponicScene",
                presetResource = "Levels/L1_DreamDust",
                goalItemId = "dream_dust",
                goalText = "做出 1 份梦尘",
                tint = new Color32(146, 110, 190, 255),
                order = 10,
            });

            // ── 第二章：咖啡因药片 ──
            // 温度高得多（手册写"至少 80°C"），而且多了一条"用水也行"的替代路线。
            list.Add(new LevelDefinition
            {
                id = "chem_caffeine",
                displayName = "第二章 · 咖啡因药片",
                subtitle = "化学入门指南 · 高温萃取，两条路线",
                sceneName = "HydroponicScene",
                presetResource = "Levels/L2_Caffeine",
                goalItemId = "caffeine_pill",
                goalText = "做出 1 片咖啡因药片",
                tint = new Color32(222, 214, 196, 255),
                order = 20,
            });

            // ── 第三章：芬太片 ──
            // 手册里唯一一条"配方保密、只整理公开资料"的流程：多一步去稳定剂，
            // 前体转化率只有 10%，而温度一过 130 就开始倒扣。
            list.Add(new LevelDefinition
            {
                id = "chem_fanta",
                displayName = "第三章 · 芬太片",
                subtitle = "化学入门指南 · 去稳定剂 → 控温转化 → 成型",
                sceneName = "HydroponicScene",
                presetResource = "Levels/L3_Fanta",
                goalItemId = "fanta_pill",
                goalText = "做出 1 片芬太片",
                tint = new Color32(196, 96, 104, 255),
                order = 30,
            });

            // ── 沙盒（暂时下线）──
            // 2026-12-02 按需求先关掉：选关界面只留三个章节 + 水培线三关。
            // 代码和数据（Resources/Levels/L0_Sandbox.asset）都还留着，
            // 要恢复就把下面这块解开，同时记得在 LevelCatalog.asset 里补回 cargo_sandbox 一条
            // （资产优先，只解注释不补资产的话选关里仍然看不到）。
            //
            // 不设目标，也不摆化学链的东西：给玩家一个空货舱自由摆弄。
            // 注意它**必须有配货单**（哪怕是空的）—— 没有配货单会回落到预制体上
            // 那串 initialItems（1ml滴管…检测器那一套旧清单），那就不是"空"了。
            //
            // list.Add(new LevelDefinition
            // {
            //     id = "cargo_sandbox",
            //     displayName = "货舱沙盒",
            //     subtitle = "CARGO · 自由摆弄物品与机器",
            //     sceneName = "SampleScene",
            //     presetResource = "Levels/L0_Sandbox",
            //     tint = new Color32(150, 190, 220, 255),
            //     order = 90,
            // });

            return list;
        }
    }
}
