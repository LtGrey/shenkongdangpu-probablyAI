using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 检测探针：能对着一个液体容器读成分。
    ///
    /// **它刻意不是机器**。机器那套是"把东西塞进机身、机器按周期处理"（<see cref="MachineTrait"/>），
    /// 而探针是"拿起来戳一下目标、当场给结果"，中间没有槽位也没有周期 —— 硬套机器会让它
    /// 长出一个收容器的槽，玩家得先把瓶子拖进笔里才能测，这显然不是一支探针该有的用法。
    ///
    /// 所以它的行为挂在物品间交互上（<see cref="ProbeAnalyzeInteraction"/>）：
    /// 拖着探针落到容器身上 = 读一次，弹一个只读窗口（<see cref="AnalysisWindow"/>）。
    /// 那个窗口不属于探针也不属于容器，关掉就没了 —— 检测结果是一次性的读数，不是状态。
    /// </summary>
    [Serializable]
    public sealed class ProbeTrait : ItemTrait
    {
        public override string DisplayName { get { return "检测探针"; } }

        public static ProbeTrait Of(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<ProbeTrait>() : null;
        }

        public static bool IsProbe(GameItem item)
        {
            return Of(item) != null;
        }
    }
}
