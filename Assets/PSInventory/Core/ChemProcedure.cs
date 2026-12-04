using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 一条流程里的一个步骤。回答的问题是：<b>「手册上这一步，我们用哪台机器、什么条件、把什么变成什么」</b>。
    ///
    /// ── 为什么不复用 MachineTrait ──
    /// MachineTrait 描述的是「这台机器能干什么」（周期、损耗率、每周期抽多少），
    /// 而这里是「这条配方要机器干哪件事」。同一台加热器，梦尘要 40~60°C，
    /// 咖啡因要 80°C 以上，芬太要 110~130°C —— 温度属于<b>配方</b>，不属于机器。
    /// 把温度塞进机器，一台加热器就只能做一种东西。
    ///
    /// ── 它不重算任何化学 ──
    /// 反应速率、产出比例全部还在 <see cref="ChemicalReactions"/> 里（那是唯一真相）。
    /// 这里只记"手册要求的条件"和"应该出现什么"，用途三个：
    ///   ① 校验 —— 引用的机器/液体/物品是否真的存在，缺哪一步一眼看出来；
    ///   ② 提示 —— 面板上照着手册念给玩家听，不用他去翻书；
    ///   ③ 成型判据 —— <see cref="ChemProcedure"/> 末尾那三个成型参数。
    /// 一句话：这里是<b>说明书</b>，不是发动机。
    /// </summary>
    [Serializable]
    public sealed class ChemStep
    {
        /// <summary>这一步属于哪一类。判据见 <see cref="ChemProcedureRules.ExpectedMachineKind"/>。</summary>
        public ChemStepKind kind = ChemStepKind.React;

        /// <summary>
        /// 用哪台机器（<see cref="ItemDefinition.id"/>，如 "heating_plate"）。
        /// 留空表示<b>这一步我们还没有对应机器</b>（现在只有"用韧棉织物过滤"这一种情况），
        /// 这类步骤必须同时标 <see cref="required"/> = false，否则校验器会报错。
        /// </summary>
        public string machineItemId;

        /// <summary>手册里标了"（可选）"的步骤。可选步骤缺失不影响流程走完。</summary>
        public bool required = true;

        /// <summary>手册原文的一句话，直接显示给玩家。别在这里写实现细节，写玩家看得懂的。</summary>
        public string note;

        // ── 加热类参数（只有 React 用；其它步骤留 0）──

        /// <summary>温度下限（°C）。低于它这一步不反应。</summary>
        public float tempMinC;

        /// <summary>温度上限（°C）。0 = 不设上限。手册里"过热就毁"的那些数字填这里。</summary>
        public float tempMaxC;

        // ── 萃取类参数（只有 React 用）──

        /// <summary>溶剂（液体 id）。梦尘/咖啡因都是酒精；芬太那两步不需要溶剂，留空。</summary>
        public string solventLiquidId;

        /// <summary>溶剂用量的下限倍数（相对被萃取物的体积）。手册写"3 至 6 倍"就是 3 / 6。</summary>
        public float solventFactorMin;

        /// <summary>溶剂用量的上限倍数。0 = 不限。</summary>
        public float solventFactorMax;

        // ── 这一步吃什么、出什么（液体 id，用于校验和提示）──

        /// <summary>这一步消耗的主要液体。可以是空（比如加酸/碱那种"辅料"写在 note 里）。</summary>
        public string inputLiquidId;

        /// <summary>
        /// 这一步应该产出的液体。空 = 这一步不产新液体（例如只把稳定剂沉成杂质）。
        ///
        /// <b>成型步骤不填这个字段</b>：成型产出的是物品（药片），不是液体，
        /// 产物 id 记在 <see cref="ChemProcedure.productItemId"/> 上。填在这里会被校验器
        /// 当成"引用了一个不存在的液体"—— 那不是笔误，是两套 id 空间被混用。
        /// </summary>
        public string outputLiquidId;

        /// <summary>一行中文摘要，给面板/日志用。</summary>
        public string Describe()
        {
            string head = ChemProcedureRules.StepKindName(kind);
            var sb = new System.Text.StringBuilder(head);

            if (!string.IsNullOrEmpty(machineItemId)) sb.Append("（").Append(machineItemId).Append("）");

            if (tempMinC > 0f || tempMaxC > 0f)
            {
                sb.Append("　");
                if (tempMaxC > 0f) sb.Append(tempMinC.ToString("0")).Append("~").Append(tempMaxC.ToString("0")).Append("°C");
                else sb.Append("≥").Append(tempMinC.ToString("0")).Append("°C");
            }

            if (solventFactorMin > 0f)
            {
                sb.Append("　溶剂 ×").Append(solventFactorMin.ToString("0.#"));
                if (solventFactorMax > 0f) sb.Append("~").Append(solventFactorMax.ToString("0.#"));
            }

            if (!string.IsNullOrEmpty(inputLiquidId) || !string.IsNullOrEmpty(outputLiquidId))
            {
                sb.Append("　")
                  .Append(string.IsNullOrEmpty(inputLiquidId) ? "—" : inputLiquidId)
                  .Append(" → ")
                  .Append(string.IsNullOrEmpty(outputLiquidId) ? "—" : outputLiquidId);
            }

            if (!required) sb.Append("（可选）");
            return sb.ToString();
        }
    }

    /// <summary>
    /// 一条完整流程 = 手册里的一篇配方。梦尘、咖啡因片、芬太片各一条。
    ///
    /// 为什么是"一条流程一个对象"而不是"一步一个对象"：
    ///   步骤之间有顺序和上下文（第 3 步蒸发，蒸的是第 2 步萃出来的那瓶），
    ///   拆成独立资产就得靠一堆引用把它们串起来，diff 时看不出"这条流程长什么样"。
    ///   现在一条流程在 Inspector 里是一段从上往下读的列表，和手册的排版同构。
    ///
    /// 为什么不是一流程一个 .asset：和 <see cref="ItemCatalogAsset"/> 同一个理由 ——
    /// 三条配方分散成三个文件，改 id 时要跨文件对；一张表能一眼看出重名。
    /// </summary>
    [Serializable]
    public sealed class ChemProcedure
    {
        /// <summary>流程 id。和成型产物保持一致（"dream_dust" 既是流程也是产物），少一层映射。</summary>
        public string id;

        /// <summary>显示名，和产物同名。</summary>
        public string displayName;

        /// <summary>出处。手册里的标题，或者"原版 ChemFinisherRecipe 有、手册没写"。</summary>
        public string sourceNote;

        // ── 成型（最后一步）的参数，等价于原版 ChemFinisherRecipe 那四个字段 ──

        /// <summary>成型需要的液体总量（µl）。原版 requiredVolume：梦尘 2000 / 咖啡因 5000 / 芬太 500。</summary>
        public int requiredVolumeUl;

        /// <summary>成型前必须干透（原版 isRequireDry）。水和酒精都是可挥发液体，总量 &gt; 100µl 就算湿。</summary>
        public bool requireDry = true;

        /// <summary>必须在场的活性成分（液体 id）。原版 activeIngredientId。</summary>
        public string activeLiquidId;

        /// <summary>成型产物（物品 id）。</summary>
        public string productItemId;

        /// <summary>步骤表，按手册顺序。</summary>
        public List<ChemStep> steps = new List<ChemStep>();

        /// <summary>第一个成型步骤。</summary>
        public ChemStep FinishStep
        {
            get
            {
                if (steps == null) return null;
                for (int i = 0; i < steps.Count; i++)
                {
                    if (steps[i] != null && steps[i].kind == ChemStepKind.Finish) return steps[i];
                }
                return null;
            }
        }

        /// <summary>缺机器对应的步骤数（"还没有实现"的计数）。0 表示这条流程的每一步都有机器承接。</summary>
        public int UnavailableStepCount
        {
            get
            {
                if (steps == null) return 0;
                int n = 0;
                for (int i = 0; i < steps.Count; i++)
                {
                    if (steps[i] == null) continue;
                    if (string.IsNullOrEmpty(steps[i].machineItemId)) n++;
                }
                return n;
            }
        }

        /// <summary>一行摘要：「梦尘　研磨 → 加热萃取 → 蒸发 → 成型」。面板和日志都用它。</summary>
        public string Describe()
        {
            var sb = new System.Text.StringBuilder(displayName);
            sb.Append("　");
            if (steps != null)
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    if (steps[i] == null) continue;
                    if (sb.Length > displayName.Length + 1) sb.Append(" → ");
                    sb.Append(ChemProcedureRules.StepKindName(steps[i].kind));
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 流程的纯函数部分：判据、摘要、成型条件。
    ///
    /// 全部是静态方法，入参只有 <see cref="LiquidAmount"/> 这类可序列化的普通数据 ——
    /// 和 <see cref="LevelPreset"/> 拆 <c>FindIn</c> 的理由一样：
    /// <see cref="ScriptableObject"/> 在纯 .NET（pstest）里 new 不出来，逻辑留在 SO 里就一行都测不到。
    /// </summary>
    public static class ChemProcedureRules
    {
        /// <summary>原版 WetHelper.IsWet 的判据：所有可挥发组分加起来超过 100µl 就算"湿"。</summary>
        public const int WetThresholdUl = 100;

        /// <summary>步骤种类的中文名。</summary>
        public static string StepKindName(ChemStepKind kind)
        {
            switch (kind)
            {
                case ChemStepKind.Grind: return "研磨";
                case ChemStepKind.React: return "加热反应";
                case ChemStepKind.Evaporate: return "蒸发";
                case ChemStepKind.Finish: return "成型";
                default: return "未知";
            }
        }

        /// <summary>这一步应该由哪种机器承接。校验器用它判断"填的机器是不是跑这活的"。</summary>
        public static MachineKind ExpectedMachineKind(ChemStepKind kind)
        {
            switch (kind)
            {
                case ChemStepKind.Grind: return MachineKind.Blender;
                case ChemStepKind.React: return MachineKind.Heater;
                case ChemStepKind.Evaporate: return MachineKind.Evaporator;
                default: return MachineKind.ChemFinisher;
            }
        }

        /// <summary>容器里可挥发液体的总量（µl）。"干不干"只看这一类。</summary>
        public static int WetUl(IList<LiquidAmount> contents)
        {
            if (contents == null) return 0;

            int sum = 0;
            for (int i = 0; i < contents.Count; i++)
            {
                LiquidAmount a = contents[i];
                if (a == null || a.microLiters <= 0) continue;

                LiquidDefinition def = LiquidDirectory.Get(a.id);
                if (def != null && def.isEvaporative) sum += a.microLiters;
            }
            return sum;
        }

        /// <summary>里面有没有这一种液体，有多少（µl）。</summary>
        public static int AmountUlOf(IList<LiquidAmount> contents, string liquidId)
        {
            if (contents == null || string.IsNullOrEmpty(liquidId)) return 0;

            for (int i = 0; i < contents.Count; i++)
            {
                LiquidAmount a = contents[i];
                if (a != null && a.id == liquidId && a.microLiters > 0) return a.microLiters;
            }
            return 0;
        }

        /// <summary>
        /// 这一瓶能不能被化学品提取机做成 <paramref name="procedure"/> 的产物。
        ///
        /// 三条判据照抄原版 <c>ChemFinisherRecipe.CanOutput</c>，只多一条"活性成分必须在场"：
        ///   ① 液体总量 ≥ requiredVolume（原版：量不够根本不出货）
        ///   ② 要求干透时不能湿（原版 IsWet：水和酒精没蒸干就成型，得到的是废渣）
        ///   ③ 活性成分 &gt; 0（原版这里不判，因为它靠配方里那份成分表反查；
        ///      我们没把成分表搬到实例上，所以直接问"那一味在不在"）
        ///
        /// 返回 null 表示能成型，否则返回一句人能读懂的原因（面板直接用）。
        /// </summary>
        public static string BlockedReason(IList<LiquidAmount> contents, ChemProcedure procedure)
        {
            if (procedure == null) return "没有选配方";
            if (contents == null) return "容器里没有液体";

            long total = 0;
            for (int i = 0; i < contents.Count; i++)
            {
                LiquidAmount a = contents[i];
                if (a != null && a.microLiters > 0) total += a.microLiters;
            }

            if (total < procedure.requiredVolumeUl)
            {
                return "液体不够：" + (total / 1000f).ToString("0.#") + " / " +
                       (procedure.requiredVolumeUl / 1000f).ToString("0.#") + "ml";
            }

            if (procedure.requireDry)
            {
                int wet = WetUl(contents);
                if (wet > WetThresholdUl)
                {
                    return "还没干透：可挥发液体还剩 " + (wet / 1000f).ToString("0.##") + "ml（先过蒸发器）";
                }
            }

            if (!string.IsNullOrEmpty(procedure.activeLiquidId) &&
                AmountUlOf(contents, procedure.activeLiquidId) <= 0)
            {
                LiquidDefinition def = LiquidDirectory.Get(procedure.activeLiquidId);
                string name = def != null ? def.displayName : procedure.activeLiquidId;
                return "里面没有「" + name + "」—— 成型要的是这一步的产物，不是原料";
            }

            return null;
        }

        /// <summary>能成型吗。</summary>
        public static bool CanFinish(IList<LiquidAmount> contents, ChemProcedure procedure)
        {
            return BlockedReason(contents, procedure) == null;
        }
    }

    /// <summary>
    /// 步骤类型。只有四种，因为机器只有四台能被"一条配方"指挥的：
    /// 研磨机、加热器、蒸发器、化学品提取机。
    ///
    /// 原版那 22 条反应看着热闹，落到玩家操作上全是在加热器前等温度 ——
    /// 所以萃取、中和、沉稳定剂、甲基醇转化统统归成 <see cref="React"/>，
    /// 差别写在温度区间和 note 里，而不是给每条反应造一个步骤类型。
    /// </summary>
    public enum ChemStepKind
    {
        /// <summary>研磨机：原料 → 糊。</summary>
        Grind = 1,

        /// <summary>加热器：液体之间按温度反应（萃取 / 中和 / 沉杂质 / 前体转化）。</summary>
        React = 2,

        /// <summary>蒸发器：抽走可挥发组分（水、酒精）。</summary>
        Evaporate = 3,

        /// <summary>化学品提取机：按本流程的成型参数产出成品。</summary>
        Finish = 4,
    }
}
