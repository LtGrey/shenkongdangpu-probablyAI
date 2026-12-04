using System;
using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 一关的初始内容。<b>模板，不是存档</b>。
    ///
    /// 为什么需要它 —— 内容原来写在 prefab 的 <c>string[] initialItems</c> 上，有三个洞：
    ///
    ///   · <b>只表达得了"放什么"</b>。数量只有一个写死的魔法数；
    ///     瓶子里装什么只能靠 <see cref="ItemDefinition.initialContents"/>，而那是**定义级**的
    ///     —— 改一次，全世界所有这种瓶子出厂都变；机器里装了什么、温度多少干脆没有入口。
    ///   · <b>内容和 UI 布局锁在同一份 prefab 里</b>。做第二关只能复制整个 CargoScreen，
    ///     然后布局和内容各自漂移。
    ///   · <b>写错是静默的</b>。拼错一个 id，<c>if (def == null) continue;</c> 直接跳过，
    ///     物品凭空消失，没有一行日志。
    ///
    /// 一个 SO 装一关的全部容器，靠 <see cref="ContainerSetup.containerId"/> 和
    /// <see cref="InventoryWindow.containerId"/> 对上。换关卡只是换一个引用，
    /// 而且这一关有什么，点开一个文件就能看全。
    ///
    /// <b>只读纪律</b>：SO 是模板，运行时一个字都不往它身上写。所有会变的东西
    /// （倒了半瓶、被加热到 60°C、磨掉了一半）都长在 <see cref="GameItem"/> 实例上，进存档。
    /// 反过来也成立：<b>预置只在新建时跑一次</b>，读档时不能再灌一遍 —— 否则读一次档物品翻倍。
    /// 这条由调用方（<see cref="InventoryPanel"/> 的 SpawnItems）保证，它只在场景建起来时被调一次。
    /// </summary>
    [CreateAssetMenu(fileName = "LevelPreset", menuName = "PSInventory/关卡预设", order = 10)]
    public class LevelPreset : ScriptableObject
    {
        [Tooltip("只是给人看的。日志和校验报告里会带上它，不参与任何匹配。")]
        public string levelName = "第一关";

        [Tooltip("每个容器一组。containerId 要和场景里 InventoryWindow 上填的对上，对不上那个容器就是空的。")]
        public List<ContainerSetup> containers = new List<ContainerSetup>();

        /// <summary>按 containerId 找一组。找不到返回 null（调用方据此决定要不要回落到旧路径）。</summary>
        public ContainerSetup Find(string containerId)
        {
            return FindIn(containers, containerId);
        }

        /// <summary>
        /// 不依赖 SO 实例的版本。
        ///
        /// 拆出来不是为了好看：<c>ScriptableObject</c> 的构造函数走 native，
        /// 在 pstest 那种纯 .NET 进程里 <c>new</c> 不出来（SecurityException）。
        /// 把"查表"这件事变成只吃 <c>List</c> 的纯函数之后，核心逻辑才真的能测 ——
        /// SO 在这里只是"装表的文件"，不该成为测试的前置条件。
        /// </summary>
        public static ContainerSetup FindIn(List<ContainerSetup> containers, string containerId)
        {
            if (containers == null || string.IsNullOrEmpty(containerId)) return null;

            for (int i = 0; i < containers.Count; i++)
            {
                ContainerSetup c = containers[i];
                if (c != null && c.containerId == containerId) return c;
            }
            return null;
        }

        // ─────────── 建实例 ───────────

        /// <summary>
        /// 按一条摆放建出一件物品实例。查不到定义 / 建不出来时返回 null。
        ///
        /// **这里不报错、不兜底**：错的 id 应该在编辑器里被 <see cref="LevelPresetValidator"/>
        /// 拦下来，运行时只负责把对的东西建出来。兜底（"查不到就换成别的"）会让一个配置
        /// 错误变成一件看起来正常的物品，那比崩还难查。
        /// </summary>
        public static GameItem BuildItem(ItemPlacement placement)
        {
            if (placement == null || string.IsNullOrEmpty(placement.itemId)) return null;

            ItemDefinition def = ItemDirectory.Get(placement.itemId);
            if (def == null) return null;

            // 一条摆放建一件。要 N 件就写 N 条（或由调用方按 count 循环调本方法）——
            // 没有堆叠，"一叠 N 个"这个形态不存在了。
            GameItem item = def.Create(1);
            if (item == null) return null;

            // 液体覆盖。定义里那份出厂装填已经由 Create 灌进去了，所以先清空再按这里的装 ——
            // 不清的话就是"定义装的 + 这里装的"，容量会被夹，且结果取决于两边谁先到。
            if (placement.contents != null && placement.contents.Count > 0)
            {
                LiquidSystem.Clear(item);

                for (int i = 0; i < placement.contents.Count; i++)
                {
                    LiquidAmount a = placement.contents[i];
                    if (a == null || a.microLiters <= 0) continue;
                    LiquidSystem.Add(item, a.id, a.microLiters);
                }
            }

            return item;
        }

        /// <summary>
        /// 一条摆设要建几件。
        ///
        /// 没有堆叠，"数量"只能是<b>件数</b>：填 2 就是两件各自独立的物品，不是一叠两件。
        /// 填 0 或负数按 1 件算 —— 一条记录至少产出一件，否则这条记录等于没写。
        /// </summary>
        public static int ResolveCount(int wanted)
        {
            return wanted < 1 ? 1 : wanted;
        }

        // ─────────── 结构 ───────────

        /// <summary>一个容器里摆什么。containerId 为空或重复见校验器。</summary>
        [Serializable]
        public class ContainerSetup
        {
            [Tooltip("和 InventoryWindow 上的 containerId 一致，比如 cargo / equip / still。")]
            public string containerId = "cargo";

            public List<ItemPlacement> items = new List<ItemPlacement>();
        }

        /// <summary>一条摆放。物品 id + 数量 + 可选的液体装填。</summary>
        [Serializable]
        public class ItemPlacement
        {
            [Tooltip("对应 ItemDirectory 里的 id。写错会在「校验预设」里报错，不会静默消失。")]
            public string itemId;

            [Tooltip("件数。没有堆叠，填 2 就是两件各自独立的东西。填 0 或负数按 1 件算。")]
            public int count = 1;

            [Tooltip("留空 = 用物品定义里的 initialContents。\n" +
                     "填了 = 先清空定义装的那份，只按这里装（这才是「这瓶只装一半」的正确写法）。")]
            public List<LiquidAmount> contents = new List<LiquidAmount>();
        }
    }
}
