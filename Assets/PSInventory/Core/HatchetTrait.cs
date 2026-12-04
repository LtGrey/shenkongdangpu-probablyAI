namespace PSInventory.Core
{
    /// <summary>
    /// 斧头。原版在 <c>MeleeWeaponItemDirectory.CreateHatchetWeapon</c> 里干的事，除了
    /// 武器本体的数值，最要紧的是挂一行 <c>HydroponicHelper.InitHatchetPlantRemoval(gameItem)</c> ——
    /// 树也好、水培机里的植株也好，"砍掉"这个动作是靠<b>工具本身</b>携带的，
    /// 不是机器面板上的一个按钮。
    ///
    /// 为什么这件事值得单开一个能力块，而不是在交互里写 <c>defId == "hatchet"</c>：
    /// 以后会有第二把能砍的东西（柴刀、园艺剪、锯子），它们的区别只是数值和名字，
    /// 判据都是"能砍"。写上 id 就得在三个地方各加一行，还迟早漏一个。
    ///
    /// 它<b>不是</b>机器（<see cref="MachineTrait"/>），也不是探针：斧头没有槽、没有周期、
    /// 双击不弹面板。用法只有一个 —— 拖到水培机上（见 <see cref="ChopPlantInteraction"/>）。
    /// </summary>
    public sealed class HatchetTrait : ItemTrait
    {
        public override string DisplayName { get { return "斧头"; } }

        public static HatchetTrait Of(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<HatchetTrait>() : null;
        }

        public static bool IsHatchet(GameItem item)
        {
            return Of(item) != null;
        }
    }
}
