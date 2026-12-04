using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 关卡预设的静态校验。和 <see cref="CatalogValidator"/> 一个思路：
    /// 能在编辑器里查出来的错，绝不留给运行时去静默跳过。
    ///
    /// 为什么单独一个类而不是塞进 CatalogValidator：
    /// CatalogValidator 校验的是"定义"（这世上有哪些物品、它们对不对），
    /// 这里校验的是"摆放"（这一关在哪个容器里放什么）。两者的输入不同
    /// —— 前者只看物品表，后者还要看物品表和液体表在不在。
    ///
    /// 复用 <see cref="CatalogValidator.Issue"/> 而不是再造一个 Issue 类型：
    /// 报告要打在同一个 Console 里，两套 Issue 只会多一层转换。
    /// </summary>
    public static class LevelPresetValidator
    {
        public static List<CatalogValidator.Issue> Validate(LevelPreset preset)
        {
            if (preset == null)
            {
                var issues = new List<CatalogValidator.Issue>();
                issues.Add(new CatalogValidator.Issue("(预设)", "预设是空的。", true));
                return issues;
            }

            string name = string.IsNullOrEmpty(preset.levelName) ? "(未命名)" : preset.levelName;
            return Validate(preset.containers, name);
        }

        /// <summary>
        /// 不依赖 SO 实例的重载。
        ///
        /// 和 <see cref="LevelPreset.FindIn"/> 一个理由：<c>ScriptableObject</c> 在纯 .NET 里
        /// 根本 new 不出来，而校验逻辑只认识这张表。拆开之后 pstest 能直接对着
        /// <c>List&lt;ContainerSetup&gt;</c> 跑，不用绕过引擎。
        /// </summary>
        public static List<CatalogValidator.Issue> Validate(List<LevelPreset.ContainerSetup> containers, string levelName)
        {
            var issues = new List<CatalogValidator.Issue>();

            if (containers == null || containers.Count == 0)
            {
                issues.Add(new CatalogValidator.Issue(levelName,
                    "一个容器都没配 —— 这一关进去会是空的。", false));
                return issues;
            }

            // containerId 撞车：Find 只返回第一个，第二个容器会永远拿不到自己的内容，
            // 而界面上看不出任何异常（那扇窗就是空的）。这类错必须报。
            var seen = new Dictionary<string, int>();

            for (int i = 0; i < containers.Count; i++)
            {
                LevelPreset.ContainerSetup setup = containers[i];
                if (setup == null)
                {
                    issues.Add(new CatalogValidator.Issue(levelName, "第 " + (i + 1) + " 组是空的（null）。", true));
                    continue;
                }

                if (string.IsNullOrEmpty(setup.containerId))
                {
                    issues.Add(new CatalogValidator.Issue(levelName, "第 " + (i + 1) + " 组的 containerId 是空的，对不上任何窗口。", true));
                    continue;
                }

                int dup;
                if (seen.TryGetValue(setup.containerId, out dup))
                {
                    issues.Add(new CatalogValidator.Issue(setup.containerId,
                        "containerId 重复（第 " + dup + " 组和第 " + (i + 1) + " 组）。运行时只认第一组，后一组的内容不会出现。", true));
                }
                else
                {
                    seen.Add(setup.containerId, i + 1);
                }

                if (setup.items == null || setup.items.Count == 0)
                {
                    issues.Add(new CatalogValidator.Issue(setup.containerId, "这组里一件东西都没有。", false));
                    continue;
                }

                for (int j = 0; j < setup.items.Count; j++)
                {
                    ValidatePlacement(setup.containerId, setup.items[j], j + 1, issues);
                }
            }

            return issues;
        }

        private static void ValidatePlacement(string containerId, LevelPreset.ItemPlacement p, int index,
                                              List<CatalogValidator.Issue> issues)
        {
            string where = "第 " + index + " 条";

            if (p == null)
            {
                issues.Add(new CatalogValidator.Issue(containerId, where + "是空的（null）。", true));
                return;
            }

            if (string.IsNullOrEmpty(p.itemId))
            {
                issues.Add(new CatalogValidator.Issue(containerId, where + "没填 itemId。", true));
                return;
            }

            ItemDefinition def = ItemDirectory.Get(p.itemId);
            if (def == null)
            {
                // 这一条就是原来最痛的地方：prefab 里拼错一个 id，运行到 SpawnItems
                // 直接被 continue 掉，物品凭空消失还不报错。在这里变成红字。
                issues.Add(new CatalogValidator.Issue(containerId,
                    where + "引用了不存在的物品 \"" + p.itemId + "\"。", true));
                return;
            }

            if (p.contents == null || p.contents.Count == 0) return;

            // ── 液体覆盖 ──
            LiquidContainerTrait container = def.GetTrait<LiquidContainerTrait>();
            if (container == null)
            {
                issues.Add(new CatalogValidator.Issue(containerId,
                    where + "（" + p.itemId + "）写了 contents，但这件东西不是液体容器 —— 装不进去，会被静默丢弃。", true));
                return;
            }

            if (p.count > 1)
            {
                // 一份 contents 会被每一份实例各灌一遍，看着像是"整堆共用一瓶的量"。
                // 真要这么写也不是不行，但得先说清，所以给条提示。
                issues.Add(new CatalogValidator.Issue(containerId,
                    where + "（" + p.itemId + "）count=" + p.count + "，contents 会分别灌进每一份（每份都一样），不是总量。", false));
            }

            long sum = 0;
            for (int k = 0; k < p.contents.Count; k++)
            {
                LiquidAmount a = p.contents[k];
                if (a == null) continue;

                if (string.IsNullOrEmpty(a.id))
                {
                    issues.Add(new CatalogValidator.Issue(containerId, where + "的 contents 里有空 id。", true));
                    continue;
                }

                if (a.microLiters <= 0)
                {
                    issues.Add(new CatalogValidator.Issue(containerId,
                        where + "的 contents 里 " + a.id + " 的量是 " + a.microLiters + "µl。", false));
                    continue;
                }

                if (!LiquidDirectory.Has(a.id))
                {
                    issues.Add(new CatalogValidator.Issue(containerId,
                        where + "的 contents 引用了不存在的液体 \"" + a.id + "\"。", true));
                }

                sum += a.microLiters;
            }

            if (sum > container.CapacityUl)
            {
                issues.Add(new CatalogValidator.Issue(containerId,
                    where + "（" + p.itemId + "）contents 总量 " + (sum / 1000f).ToString("0.#") + "ml 超过容量 " +
                    container.capacityMl + "ml，多出来的会被 LiquidSystem.Add 夹掉。", true));
            }
        }
    }
}
