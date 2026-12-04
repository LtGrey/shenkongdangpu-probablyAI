using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// **实例状态**的基类：这一件东西自己的、会变的那部分数据。
    ///
    /// 和 <see cref="ItemTrait"/> 是一对：
    ///
    ///   ItemTrait  → 挂在 <see cref="ItemDefinition"/> 上，一份定义全类共享，**只读**
    ///                 例：这个瓶子容量 25ml、有刻度、是透明的
    ///   ItemState  → 挂在 <see cref="GameItem"/> 上，每件一份，**可变**
    ///                 例：这一瓶里现在有 12ml、掺了 3ml 微塑料
    ///
    /// 为什么不直接往 GameItem 上加字段：液体之后还有真实纯度、滤芯剩余耐久、上次检测结果 ——
    /// 原版靠 tag 系统硬塞，结果一个容器挂 40 多个键。
    /// 每加一个域就往 GameItem 上加一个字段，同样会把它撑成第二个原版 GameItem（2599 行）。
    /// 开一个槽位，以后每个域一个子类，互不干扰。
    ///
    /// **不进 Unity 序列化**：存档走手写的 <see cref="SaveItemNode"/>（见那边的液体数组），
    /// 不指望 <c>[SerializeReference]</c> 在 JsonUtility 里工作。
    /// </summary>
    [Serializable]
    public abstract class ItemState
    {
        /// <summary>深拷贝。物品被复制 / 存档快照时会用到，浅拷贝会让两件物品共用同一份液体。</summary>
        public abstract ItemState Clone();
    }

    /// <summary>
    /// 容器里装了什么。挂在有 <see cref="LiquidContainerTrait"/> 的物品上，
    /// 容量在 trait 里（定义级），装量在这里（实例级）。
    ///
    /// 对应的原版是 36 个 <c>CURRENT_PART_*</c> tag，全预建、全置 0；
    /// 这里只存非零项，空容器就是一个空 List，零开销。
    /// </summary>
    [Serializable]
    public sealed class LiquidContainerState : ItemState
    {
        /// <summary>常温（°C）。没被加热过的容器就是这个温度。</summary>
        public const int RoomTempC = 20;

        /// <summary>非零的组分。不变量：没有 null、没有量 &lt;= 0 的项（<see cref="LiquidMix.Normalize"/> 维护）。</summary>
        public List<LiquidAmount> contents = new List<LiquidAmount>();

        /// <summary>
        /// 液体温度（°C）。原版是容器物品上的 <c>CONTAINER_TEMP_TAG</c>，
        /// 化学链的总开关 —— <c>ChemicalHelper</c> 里二十几处反应都拿它跟阈值比
        /// （沸腾 100、梦帽菇 40、梦魇 45~55…）。没有这个数，所有加热类反应都做不了。
        ///
        /// 为什么放在液体状态里、而不是单开一个 <see cref="ItemState"/> 子类：
        /// 温度只有"装了液体的容器"才有意义，空容器没有一个可以被加热的对象
        /// （原版也是先判体积为 0 就直接返回，不升温）。
        /// 真到了要加热一块金属 / 一支空试管那天，再把它拆成独立的 ItemState。
        ///
        /// 也不放在 <see cref="MachineState"/> 上：加热的是**容器**，不是机器。
        /// 加热器只有一个容器槽，但换个容器进来温度就跟着这只容器走 ——
        /// 端走一瓶 60°C 的热水，水温还是 60°C。
        /// </summary>
        public float tempC = RoomTempC;

        /// <summary>
        /// "这一秒它正被加热器烧着"（原版的 <c>HEATING_TAG</c>）。
        ///
        /// 它只干一件事：让降温那一步让路 —— <see cref="ChemicalReactions.CoolTowardAmbient"/>
        /// 一看见它就跳过这一跳并把它清掉（原版 <c>HandleAmbientTempDrop</c> 也是
        /// "看见就 DisableTag 然后 return"，不降温）。
        ///
        /// **为什么是个"每跳重打一次"的标记，而不是"温度是不是还在涨"**：
        /// 温度到目标之后加热器就不再升温了（<see cref="MachineJobs.HeatLiquidStep"/> 到温返回原值），
        /// 靠"有没有涨"判断的话，烧到 125°C 停在目标上的那瓶会被判定成"没在加热"，
        /// 于是每一秒掉一点、再被补回去，温度在目标附近来回抖。原版是每 tick 无条件打标记
        /// （见 <c>MachineHeatingPlate.HandleHeating</c> 末尾那句 EnableTag），就是这个道理。
        ///
        /// 不参与克隆：它是"这一刻谁在烧我"，不是这只瓶子自带的属性。
        /// </summary>
        [System.NonSerialized]
        public bool heatingFlag;

        /// <summary>
        /// 瓶口那个滤口槽（单格）。只有带滤口的容器才有，见 <see cref="LiquidContainerTrait.filter"/>。
        ///
        /// ── 这里曾经是一条 <c>GameItem</c> 引用 ──
        /// 第一版为了省事，直接存"卡在瓶口的那块布"。行为上等价（只能一块、只认滤材、
        /// 扣的是同一块布的耐久），但<b>交互不等价</b>：没有槽就没有落点，玩家没法把它
        /// 拖进拖出，只能靠"拖滤布到瓶子上"这种一次性动作，取下更只能靠双击这种隐式手势。
        /// 现在换成真槽：界面能把它摆出来，拖放能落进去，拔出来就是把物品拖走 —— 和机器槽一致。
        ///
        /// 标 [NonSerialized] 的理由和 <see cref="MachineState"/> 的槽一样：
        /// 这是活着的容器对象，手里捏着 UGUI 节点，序列化既存不下来也没意义。
        /// 需要时由 <see cref="LiquidFilter.EnsureSlot"/> 重新长出来。
        /// </summary>
        [NonSerialized]
        public GameSlotInventory filterSlot;

        /// <summary>
        /// "这一瓶变了"。渲染层订阅，逻辑层（<see cref="LiquidSystem"/>）只负责触发。
        ///
        /// 为什么不放 [Serializable]、为什么 Clone 不复制：
        ///  · 它是**订阅关系**，不是数据。存档存下来一个指向某个 MonoBehaviour 的委托毫无意义；
        ///  · 深拷贝出来的新状态属于另一件物品，它还没有渲染层，也就没有订阅者。
        ///    复制过去会让两个实例共用一个回调，谁被销毁都留下悬空引用。
        /// </summary>
        [NonSerialized]
        public Action onChanged;

        public override ItemState Clone()
        {
            var copy = new LiquidContainerState();
            copy.tempC = tempC;
            for (int i = 0; i < contents.Count; i++)
            {
                if (contents[i] != null) copy.contents.Add(contents[i].Clone());
            }
            // filterSlot 刻意不复制：滤材是**另一件实物**，克隆一个瓶子不该凭空多出一块布，
            // 更不该让两个瓶子共用一个槽。拆堆/快照出来的新瓶子上没有滤口槽，
            // 要用的调用方自己再 EnsureSlot。
            return copy;
        }

        /// <summary>总量（µl）。</summary>
        public int totalUl { get { return LiquidMix.TotalUl(contents); } }

        /// <summary>总量（ml，向下取整）。</summary>
        public int totalMl { get { return LiquidMix.TotalMl(contents); } }

        public bool isEmpty { get { return LiquidMix.IsEmpty(contents); } }

        /// <summary>混出来的颜色。渲染液体层时用。</summary>
        public UnityEngine.Color32 color { get { return LiquidMix.BlendColor(contents); } }

        public override string ToString()
        {
            return "液体 " + totalMl + "ml / " + contents.Count + " 组分";
        }
    }

    /// <summary>
    /// 成型产物的**实例成分**：这一颗药片里活性成分和杂质各占多少。
    ///
    /// 为什么必须是实例状态而不是定义字段：成型时按纯度掷骰（见 <see cref="Purity.RollComposition"/>），
    /// 每一批产出的成分都不一样 —— "这一颗比那一颗纯"是纯度玩法成立的前提。
    /// 写在 <see cref="ItemDefinition"/> 上就是全服共享，掷骰就没意义了。
    ///
    /// 定义上的 <c>ChemicalTrait.composition</c> 是"纯度系统落地前的兜底"：
    /// 手搓的原料、没走过成型的东西按它算；成型真产物一律用这里盖掉。
    /// 成分复用 <see cref="LiquidAmount"/>（id + µl）纯粹是省一个同构类型 ——
    /// 这不是液体，是固体成分表，别拿它去调液体那头的函数。
    ///
    /// 存档注意：目前 <c>SaveItemNode</c> 只认 <see cref="LiquidContainerState"/>，
    /// 这份状态还不进存档 —— 纯度会随读档回到兜底成分。接存档时要在那补一条。
    /// </summary>
    [Serializable]
    public sealed class ChemContentState : ItemState
    {
        /// <summary>不变量：没有 null、没有量 &lt;= 0 的项（<see cref="Purity.RollComposition"/> 维护）。</summary>
        public List<LiquidAmount> composition = new List<LiquidAmount>();

        public override ItemState Clone()
        {
            var copy = new ChemContentState();
            for (int i = 0; i < composition.Count; i++)
            {
                if (composition[i] != null) copy.composition.Add(composition[i].Clone());
            }
            return copy;
        }

        /// <summary>成分总量（µl）。一颗药就是它的成型投料量。</summary>
        public int totalUl { get { return LiquidMix.TotalUl(composition); } }

        public override string ToString()
        {
            return "成分 " + totalUl + "µl / " + composition.Count + " 项";
        }
    }
}
