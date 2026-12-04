using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 游戏时间。现在只有一个刻度：<b>一个周期 = 一天</b>。
    ///
    /// ── 为什么需要它 ──
    /// 我们的机器本来就是"一个周期产出一份东西"（<see cref="MachineJobs.RunCycle"/>），
    /// 水培是"每周期涨 8 点进度"（<see cref="GrowthEngine"/>）。也就是说
    /// <b>时间早就存在了，只是没有人给它编号</b>：玩家看不见现在第几天、
    /// 也不知道自己刚刚跳过了一天。这个类只负责那个编号。
    ///
    /// ── 为什么不接真实时钟 ──
    /// 世界的真实性不来自"过了多少秒"，来自"过了多少轮"。一天 = 一个周期这条换算
    /// 一旦写死，将来想改成"一天 = 3 个周期"只改 <see cref="CyclesPerDay"/>；
    /// 想加昼夜、想加"夜里不能外出"，也都是在这一个数上做文章。
    /// 反过来，如果现在就按秒算，那些规则全得挤进一个 float 里。
    ///
    /// ── 它不推进任何东西 ──
    /// 这个类<b>只记数</b>。机器是 <see cref="MachineRunner.AdvanceOneCycle"/> 推的，
    /// 谁先谁后由调用方（<see cref="InventoryPanel.AdvanceOneDay"/>）定。
    /// 让时钟自己去跑机器，就是把"时间"和"机器"焊死在一起 —— 那正是这类系统
    /// 最后变得动不了的原因。
    /// </summary>
    public static class GameClock
    {
        /// <summary>
        /// 一天等于几个周期。现在 = 1：按一次「下一个周期」就是过一天。
        ///
        /// 改成 3 之后按钮的语义会变成"过 1/3 天"，那时按钮文案也得跟着改 ——
        /// 所以这个数只在这里定义一次，UI 读它来写文案。
        /// </summary>
        public const int CyclesPerDay = 1;

        /// <summary>第几天。从 1 开始 —— "第 0 天"读起来像出错。</summary>
        public static int day { get; private set; }

        /// <summary>总共推进过几个周期。</summary>
        public static int cycle { get; private set; }

        /// <summary>时间变了。UI 订阅它刷新读数 —— 时钟不认识任何界面。</summary>
        public static event Action onAdvanced;

        static GameClock()
        {
            day = 1;
        }

        /// <summary>推进一个周期。返回推进后的天数。</summary>
        public static int AdvanceCycle()
        {
            cycle++;
            if (CyclesPerDay > 0 && cycle % CyclesPerDay == 0) day++;
            if (onAdvanced != null) onAdvanced();
            return day;
        }

        /// <summary>回开局（重开关卡用）。</summary>
        public static void Reset(int startDay = 1)
        {
            day = startDay < 1 ? 1 : startDay;
            cycle = 0;
            if (onAdvanced != null) onAdvanced();
        }

        /// <summary>"第 3 天"这种给人看的写法。</summary>
        public static string Describe()
        {
            return "第 " + day + " 天";
        }
    }
}
