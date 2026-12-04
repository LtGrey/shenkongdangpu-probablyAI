using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 水培关的初始配货单。<b>模板，不是存档</b>——和 <see cref="LevelPreset"/> 同一条纪律：
    /// 只读，运行时一个字都不往它身上写；会变的东西（水位、进度、健康）全在 <see cref="GameItem"/> 实例上。
    ///
    /// ── 为什么不直接塞进 LevelPreset ──
    /// LevelPreset 表达的是"某个 containerId 里摆什么"，是<b>按容器分组</b>的通用关卡描述。
    /// 水培有自己的语义：一台机器的水槽要预装什么水、种子槽放哪颗、收获展示什么。
    /// 把这些塞进 LevelPreset 就得靠一串约定俗成的 containerId（cargo / hydro_water / hydro_seed…），
    /// 既看不出"这几个格子是一台机器"，也没法给水槽单独配初始液体。
    ///
    /// 所以这里按<b>功能分组</b>：机器 / 水槽 / 种子 / 产物展示，每组直接用 ItemPlacement。
    /// 一个 SO = 一套可复用的水培开局，换难度就换一个引用。
    ///
    /// ── 没美术图怎么办 ──
    /// 每一项都不填 sprite，靠 ItemDefinition.tint 的色块显示（GameItemElement 已支持）。
    /// 种子浅色、产物深色，一一对应；等图进资产后，把 sprite 拖进 ItemCatalog 即可，这里不用改。
    /// </summary>
    [CreateAssetMenu(fileName = "HydroponicPreset", menuName = "PSInventory/水培预设", order = 20)]
    public class HydroponicPreset : ScriptableObject
    {
        [Tooltip("只是给人看的，日志和校验里会带上，不参与匹配。")]
        public string presetName = "水培演示关";

        [Tooltip("开局摆几台机器。第一条会被「装好水 + 装好种子」地造出来（BuildReadyMachine），\n" +
                 "其余按原样铺进同一个货舱 —— DNA 操作台这类不需要预装的机器就填在后面。")]
        public List<LevelPreset.ItemPlacement> machines = new List<LevelPreset.ItemPlacement>();

        [Tooltip("水槽（量筒/水瓶）和它们的初始装填。contents 填了就按这里装，留空用定义里的。")]
        public List<LevelPreset.ItemPlacement> waterContainers = new List<LevelPreset.ItemPlacement>();

        [Tooltip("可选种子。开局给玩家几种，剩下的让他自己探索。")]
        public List<LevelPreset.ItemPlacement> seeds = new List<LevelPreset.ItemPlacement>();

        [Tooltip("产物展示架：把 7 种收获物摆出来给玩家认色块，不参与生产。")]
        public List<LevelPreset.ItemPlacement> produceDisplay = new List<LevelPreset.ItemPlacement>();

        [Tooltip("工具与耗材（水分检测器、韧棉织物、能量电池）。检测器不消耗；滤布和电池是耗材。")]
        public List<LevelPreset.ItemPlacement> tools = new List<LevelPreset.ItemPlacement>();

        /// <summary>所有分组，给校验器和编辑器工具遍历用。</summary>
        public IEnumerable<LevelPreset.ItemPlacement> AllPlacements()
        {
            return Concat(machines, waterContainers, seeds, produceDisplay, tools);
        }

        private static IEnumerable<LevelPreset.ItemPlacement> Concat(
            params List<LevelPreset.ItemPlacement>[] groups)
        {
            for (int g = 0; g < groups.Length; g++)
            {
                List<LevelPreset.ItemPlacement> list = groups[g];
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null) yield return list[i];
                }
            }
        }

        /// <summary>
        /// 造一台已经装好水和种子的水培机。
        /// 水的装填从 <see cref="waterContainers"/> 里第一条有 contents 的取，
        /// 种子从 <see cref="seeds"/> 里第一条取 —— 演示关只配一套，取第一条就够。
        /// 想要"一台机一条配方"那是多机位的事，阶段一不做。
        /// </summary>
        public GameItem BuildReadyMachine()
        {
            if (machines == null || machines.Count == 0) return null;

            GameItem machine = LevelPreset.BuildItem(machines[0]);
            if (machine == null) return null;

            MachineState st = MachineJobs.EnsureState(machine);
            if (st == null) return machine;

            GameItem water = FirstBuildable(waterContainers);
            GameItem seed = FirstBuildable(seeds);

            if (water != null) MachineJobs.TryPut(machine, water);
            if (seed != null) MachineJobs.TryPut(machine, seed);

            // 吃电的机器还得预装一块电池，否则开局就是这样：
            // 水有了、种子有了，玩家按开始没反应，面板写着"电池格是空的"。
            // 优先用配货单 tools 里的那块（它就是为这台机器准备的），没有再造一块。
            MachineTrait trait = MachineJobs.TraitOf(machine);
            if (trait != null && trait.powerPerCycle > 0 && st.powerSlot != null && st.powerCell == null)
            {
                GameItem cell = FirstCell(tools);
                if (cell != null) MachineJobs.TryPut(machine, cell);
            }

            return machine;
        }

        /// <summary>从一组里挑第一块电池（按能力块认，不按 id）。</summary>
        private static GameItem FirstCell(List<LevelPreset.ItemPlacement> group)
        {
            if (group == null) return null;
            for (int i = 0; i < group.Count; i++)
            {
                GameItem item = LevelPreset.BuildItem(group[i]);
                if (item == null) continue;
                if (PowerCell.IsCell(item)) return item;
                item.Destroy();
            }
            return null;
        }

        private static GameItem FirstBuildable(List<LevelPreset.ItemPlacement> group)
        {
            if (group == null) return null;
            for (int i = 0; i < group.Count; i++)
            {
                GameItem item = LevelPreset.BuildItem(group[i]);
                if (item != null) return item;
            }
            return null;
        }
    }
}
