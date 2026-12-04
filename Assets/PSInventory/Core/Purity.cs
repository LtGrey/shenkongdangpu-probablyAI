using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 成型产物的纯度：活性成分占成分总量的比例，和它对应的 7 档评价。
    ///
    /// ── 纯度从哪来 ──
    /// 手册的分级表（"化学制品纯度分级"）按**成分比例**说话：
    /// 纯品级 99% 以上、药用级 90~99、近药用级 80~90、街头标准级 60~80、
    /// 掺兑级 45~60、垃圾级 30~45、淀粉级低于 30。
    ///
    /// ── 产物成分从哪来 ──
    /// 原版成型回调（MachineChemFinisher）的真实顺序：造产物（掷一份街头标准配比）
    /// → <b>RemoveAllLiquid 清零</b> → TransferLiquidToChem 把瓶子里的真实成分搬进产物
    /// → IntroduceImpurity 掺机器损耗 → GradeProduct 按成分比例定档。
    /// 也就是说<b>产物纯度 = 瓶子里液体的成分比例</b> —— 那一掷只是"商店直接买的成品"
    /// 的出厂值（<see cref="RollComposition"/> 留着就是给这条路用的，成型机不走它）。
    /// 想要高纯度，去提纯原料，别指望机器开恩。
    ///
    /// ── 为什么成分写在实例上 ──
    /// 原版 SetChemContentUL 写的是那一件物品。写在定义上就全服共享，
    /// "这一颗比那一颗纯"就不成立了。所以配 <see cref="ChemContentState"/>：
    /// 定义上的 composition 是"纯度系统落地前的兜底"，成型真产物一律盖掉它。
    ///
    /// 本类是纯函数 + 一个共享 Random，不碰 Unity —— pstest 直接测。
    /// </summary>
    public static class Purity
    {
        /// <summary>
        /// 手册里点名的那三种杂质，顺序就是原版 list 的顺序 ——
        /// 分余量的随机顺序跟着它走，换了顺序同样的随机串会切出不同的配比。
        /// </summary>
        internal static readonly string[] Impurities =
        {
            "physical_contaminant", "chemical_contaminant", "starch",
        };

        private static Random random;

        /// <summary>
        /// 活性成分占比（**原始比例**，不取整）。原版 GradeProduct 用的就是这个 double ——
        /// 档位边界必须拿原始比例去卡：89.77% 是近药用级，四舍五入成 90 就窜进药用级了。
        /// 没有活性成分 / 总量为 0 返回 0（落进淀粉级，语义正确）。
        /// </summary>
        public static double RatioPercent(List<LiquidAmount> composition, string activeId)
        {
            if (composition == null || composition.Count == 0 || string.IsNullOrEmpty(activeId)) return 0.0;

            int total = LiquidMix.TotalUl(composition);
            if (total <= 0) return 0.0;

            int active = LiquidMix.AmountUl(composition, activeId);
            return active * 100.0 / total;
        }

        /// <summary>手册的 7 档，边界含下不含上（照原版 GradeProduct 的 double 比较）：99 是纯品级，90~99（含 90）是药用级。</summary>
        public static string GradeName(double percent)
        {
            if (percent >= 99.0) return "纯品级";
            if (percent >= 90.0) return "药用级";
            if (percent >= 80.0) return "近药用级";
            if (percent >= 60.0) return "街头标准级";
            if (percent >= 45.0) return "掺兑级";
            if (percent >= 30.0) return "垃圾级";
            return "淀粉级";
        }

        /// <summary>
        /// 手册那栏价值修正：纯品级 +135% …… 淀粉级 -95%。
        /// 估价系统落地前只是个展示数 —— 别拿它去改 unitValue，那是后面"估价验货"的活。
        /// </summary>
        public static int ValueModifierPercent(double percent)
        {
            if (percent >= 99.0) return 135;
            if (percent >= 90.0) return 85;
            if (percent >= 80.0) return 40;
            if (percent >= 60.0) return 0;
            if (percent >= 45.0) return -45;
            if (percent >= 30.0) return -75;
            return -95;
        }

        /// <summary>
        /// 街头标准出厂配比（原版 SetCompositionByPurity）：<b>商店直接买的成品</b>用这条路。
        /// 成型机不走它 —— 那边的成分继承瓶子（见 MachineJobs.Finish），掷了也会被清零。
        /// 活性 = [ceil(V·minP/100), floor(V·maxP/100)) 里随机（上限开区间），
        /// 余量按 <see cref="Impurities"/> 顺序随机切两刀，最后一刀兜底拿走全部剩余。
        /// 量为 0 的杂质不进表（和液体状态同一条不变量：没有零量项）。
        /// </summary>
        public static List<LiquidAmount> RollComposition(int requiredVolumeUl, string activeId,
            int minPercent = 60, int maxPercent = 80, Random rng = null)
        {
            var result = new List<LiquidAmount>();
            if (requiredVolumeUl <= 0 || string.IsNullOrEmpty(activeId)) return result;
            if (rng == null) rng = random ?? (random = new Random());

            int minInclusive = (int)Math.Ceiling(requiredVolumeUl * (minPercent / 100.0));
            int maxExclusive = (int)Math.Floor(requiredVolumeUl * (maxPercent / 100.0));
            // 小体积时区间可能为空（V=2 时是 [2,1)），夹一下别让 Next 抛异常。
            // 正常配方最小 100µl，碰不到；守住纯函数的边界比指望调用方小心便宜。
            if (maxExclusive <= minInclusive) maxExclusive = minInclusive + 1;

            int active = rng.Next(minInclusive, maxExclusive);
            result.Add(new LiquidAmount(activeId, active));

            int left = requiredVolumeUl - active;
            for (int i = 0; i < Impurities.Length; i++)
            {
                int share = i != Impurities.Length - 1 ? rng.Next(0, left + 1) : left;
                left -= share;
                if (share > 0) result.Add(new LiquidAmount(Impurities[i], share));
            }
            return result;
        }

        /// <summary>
        /// 成品上的一句话："89.8% · 近药用级"。
        /// 活性成分按谁算由流程表说（产物 id → 唯一一条配方的 activeLiquidId）；
        /// 没有实例成分 / 查不到配方的物品返回 null —— 兜底定义不标纯度，标了是噪音。
        /// 显示用原始比例（一位小数），和档位判断同一个数，不出现"写着 90% 却是近药用级"的分裂。
        /// </summary>
        public static string Describe(GameItem item)
        {
            ChemContentState chem = item != null ? item.GetState<ChemContentState>() : null;
            if (chem == null || chem.composition == null || chem.composition.Count == 0) return null;

            ChemProcedure procedure = ChemProcedureDirectory.ByProduct(item.defId);
            if (procedure == null || string.IsNullOrEmpty(procedure.activeLiquidId)) return null;

            double percent = RatioPercent(chem.composition, procedure.activeLiquidId);
            return percent.ToString("0.#") + "% · " + GradeName(percent);
        }
    }
}
