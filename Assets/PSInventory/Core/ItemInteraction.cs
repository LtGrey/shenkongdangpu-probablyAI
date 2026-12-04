using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 「一件物品对另一件物品做点什么」。对应原版 GameItem 上那两个委托字段：
    /// <code>
    /// item.canThisTargetItemFunc = (s, t) => t.IsTag("LIQUID_CONTAINER_TAG") && owned;
    /// item.onItemTargetItemFunc  = (s, t) => { if (t.IsTag(...)) DissolveInto(item, t); };
    /// </code>
    /// 原版把这对委托挂在**每一件物品**身上（谁能对谁做什么，跟着物品走）。
    /// 这里换成全局按顺序问：拖拽时挨个问 <see cref="CanApply"/>，第一个说行的就赢。
    ///
    /// 为什么不用委托字段：
    ///   · 委托挂在实例上，就没法序列化、没法在数据里看见，且每件物品都要重复挂一遍；
    ///   · 判定和执行分在两个字段，忘配一个就是"亮了但点不动"；
    ///   · 顺序不确定 —— 一件物品能对目标做两件事时，谁先谁后取决于谁后赋值。
    /// 换成列表之后，顺序就是注册顺序，想插队就 Register 到前面。
    ///
    /// 为什么只做"物品对物品"、不做"物品对格子"：
    /// 落在空格子上的那套（占位、旋转）已经由 SlotMarker 负责了。这里是它的补充：
    /// 落在**别的物品身上**时能干什么。
    /// </summary>
    public interface IItemInteraction
    {
        /// <summary>名字。调试和日志用，别拿它做逻辑判断。</summary>
        string Name { get; }

        /// <summary>
        /// 能不能做。拖拽时每帧都会调，**必须无副作用、不分配**。
        ///
        /// 这里只该判断"类型上成立不成立"（两个都是液体容器）。至于"现在做得了吗"
        /// （源是空的、目标是满的）也要在这里挡住 —— 因为返回 true 就会亮绿色高亮，
        /// 亮着却什么都不会发生比不亮更让人困惑。
        /// </summary>
        bool CanApply(GameItem source, GameItem target);

        /// <summary>做一次。返回实际发生的量（倒液体 = 转移了多少 µl），0 表示没做成。</summary>
        int Apply(GameItem source, GameItem target);
    }

    /// <summary>
    /// 物品间动作的注册表。按注册顺序问，第一个 <see cref="IItemInteraction.CanApply"/> 为真的获胜。
    ///
    /// 现在有四个实现（检测成分、倒液体、溶入液体、装机器、砍植株）。
    /// 以后会来的：把药瓶装进注射器、给武器涂毒。加它们不用改网格层任何一行。
    /// </summary>
    public static class ItemInteractions
    {
        private static readonly List<IItemInteraction> all = new List<IItemInteraction>();

        static ItemInteractions()
        {
            Reset();
        }

        /// <summary>恢复默认注册。测试里想清干净就调它，再自己 Register。</summary>
        public static void Reset()
        {
            all.Clear();
            all.Add(new ProbeAnalyzeInteraction());
            all.Add(new PourLiquidInteraction());
            all.Add(new DissolveItemInteraction());
            all.Add(new ChopPlantInteraction());
            all.Add(new LoadMachineInteraction());
        }

        public static IReadOnlyList<IItemInteraction> All { get { return all; } }

        /// <summary>插到最前面 —— 后注册的优先，这样新增的规则可以覆盖默认行为。</summary>
        public static void Register(IItemInteraction interaction)
        {
            if (interaction == null) return;
            all.Insert(0, interaction);
        }

        public static bool Remove(IItemInteraction interaction)
        {
            return all.Remove(interaction);
        }

        /// <summary>
        /// 找出这两件之间能做的动作，没有就 null。
        /// 拖拽时高频调用，所以只做字段读取和类型判断，不分配。
        /// </summary>
        public static IItemInteraction Find(GameItem source, GameItem target)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].CanApply(source, target)) return all[i];
            }
            return null;
        }
    }

    /// <summary>
    /// 拿探针点一个液体容器：读出成分，弹一张只读的读数单（<see cref="AnalysisWindow"/>）。
    ///
    /// **为什么排在第一个**：探针和"装进机器"在同一个目标上会打架 —— 探针本身不该有槽、
    /// 也不该被当成"能收容器的机器"。把它放最前面，并且只在 source 挂着
    /// <see cref="ProbeTrait"/> 时才认，交集就清空了。另一方面它跟倒液体没有交集
    /// （探针不是液体容器），顺序对这两条无所谓，放在最前面只是为了先问"最具体的动作"。
    ///
    /// **返回值语义**：1 = 这张单子开出来了。0 不是"出错了"，是"开不出来"
    /// （UI 还没就绪、或者根本没绑定窗口），拖拽层会把探针弹回原处 —— 那是对的：
    /// 什么都没发生，就不该让它留在目标上。
    ///
    /// 注意它<b>不改任何状态</b>：不消耗探针、不动液体、不留记录。
    /// 检测是纯读，读几次都该是同一个结果。
    /// </summary>
    public sealed class ProbeAnalyzeInteraction : IItemInteraction
    {
        public string Name { get { return "检测成分"; } }

        public bool CanApply(GameItem source, GameItem target)
        {
            if (source == null || target == null) return false;
            if (ReferenceEquals(source, target)) return false;
            if (!ProbeTrait.IsProbe(source)) return false;
            // 只能对装液体的东西用。空瓶子也允许 —— 读数单上写着"瓶里没有可读的东西"，
            // 这比"拖上去什么都不亮"更像是这台仪器在工作。
            return LiquidSystem.IsContainer(target);
        }

        public int Apply(GameItem source, GameItem target)
        {
            return AnalysisWindow.Request(target) ? 1 : 0;
        }
    }

    /// <summary>
    /// 把整块能溶的东西溶进液体容器：营养片、药片、粉末。
    ///
    /// 行为照原版 <c>ChemicalHelper.DissolveInto</c>，三条都在：
    ///   ① 容量够 → 直接把成分表里的每一样加进去；
    ///   ② 容量不够 → <b>先挤掉等量的液体</b>（按原配比倒掉），再把整片加进去。
    ///      不做这个的话，满水的瓶子就吃不下任何药片，而水培机的水槽永远是满的；
    ///   ③ 溶完销毁物品 —— 药片化在水里，拿不回来。
    ///
    /// 为什么通吃「所有 soluble 物品」而不是只认营养片：
    /// 原版这条规则挂在 <c>SOLUBLE_TAG</c> 上，任何可溶化学品拖到容器上都走它。
    /// 写成 <c>if (defId == "nutrient_tablet")</c> 的话，以后每加一味可溶物都要回来改一次，
    /// 而且"能溶"这件事就会有两处真理（数据里写 soluble，代码里又认 id）。
    ///
    /// 顺序排在倒液体之后：药片不是容器，和转移液体没有交集；排后面只是为了让
    /// "两瓶液体之间倒来倒去"永远先走那条更常用的路径。
    /// </summary>
    public sealed class DissolveItemInteraction : IItemInteraction
    {
        public string Name { get { return "溶入液体"; } }

        public bool CanApply(GameItem source, GameItem target)
        {
            if (source == null || target == null) return false;
            if (ReferenceEquals(source, target)) return false;
            if (!LiquidSystem.IsContainer(target)) return false;
            if (LiquidSystem.CapacityUl(target) <= 0) return false;

            ChemicalTrait chem = ChemicalOf(source);
            if (chem == null || !chem.soluble) return false;
            return chem.TotalUl > 0;
        }

        public int Apply(GameItem source, GameItem target)
        {
            if (!CanApply(source, target)) return 0;

            ChemicalTrait chem = ChemicalOf(source);
            int total = (int)chem.TotalUl;

            // 先腾地方：装不下就把等量的液体挤出去（原版 Remove(容器, 总成分 - 剩余容量)）。
            // 注意这里挤掉的是"配比里的一切"，包括水 —— 药片进了水，水就少一点，总量守恒。
            int free = LiquidSystem.CapacityUl(target) - LiquidSystem.TotalUl(target);
            if (total > free) LiquidSystem.Remove(target, total - free);

            int added = 0;
            for (int i = 0; i < chem.composition.Count; i++)
            {
                LiquidAmount part = chem.composition[i];
                if (part == null || part.microLiters <= 0) continue;
                added += LiquidSystem.Add(target, part.id, part.microLiters);
            }

            if (added <= 0) return 0;   // 加不进去就留着这片药，别白白销毁

            source.Destroy();
            return added;
        }

        private static ChemicalTrait ChemicalOf(GameItem item)
        {
            return item != null && item.def != null ? item.def.GetTrait<ChemicalTrait>() : null;
        }
    }

    /// <summary>
    /// 液体在容器之间转移，受接收方剩余容量限制。
    ///
    /// 行为照原版 <c>WaterHelper.TransferLiquid</c>：
    ///   · 一次倒到底 —— 接收方装满，或者给方倒空，两者取其先；
    ///   · 按原配比倒 —— 不是"先倒空某一种"（那样倒两次就分层了，玩家会发现
    ///     倒出来的和瓶里剩的不是一回事）；
    ///   · 目标满了 / 源空了 → 什么都不做，不报错。
    ///
    /// 有一处是原版没有的<b>方向反转</b>：拖的是滴管（<see cref="LiquidContainerTrait.draws"/>）
    /// 且它是空的时候，液体从对方<b>吸进</b>滴管，而不是倒出去。规则见 <see cref="ShouldDraw"/>。
    ///
    /// 原版这一步还有两件事我们暂时没做，都是因为依赖的系统还不存在：
    ///   · <b>过滤</b>：目标带滤芯时先过滤再收（HandleFilter）。滤芯系统还没做。
    ///   · <b>水质标签</b>：把"这水从哪来"记到目标上（OnLiquidContainerPourInto），
    ///     就是 tooltip 里那个 [沟渠水]。tooltip 那三件还没补。
    /// 两者的插入点都在 <see cref="LiquidSystem.Pour"/> 里，留了注释。
    /// </summary>
    public sealed class PourLiquidInteraction : IItemInteraction
    {
        public string Name { get { return "转移液体"; } }

        public bool CanApply(GameItem source, GameItem target)
        {
            if (source == null || target == null) return false;
            if (ReferenceEquals(source, target)) return false;
            if (!LiquidSystem.IsContainer(source) || !LiquidSystem.IsContainer(target)) return false;

            // ① 吸水型（滴管）且自己是空的、对方有液体 —— 方向反过来，从对方吸进自己
            if (ShouldDraw(source, target)) return true;

            // ② 正常的倒：自己有液体、对方有空间。
            //    源空 / 目标满都不出票 —— 原版是在 TransferLiquid 里算完 free/available
            //    为 0 就静默 return，我们把这一步提前到出票阶段，好处是拖到满瓶上不会亮绿。
            if (LiquidSystem.IsEmpty(source)) return false;
            if (LiquidSystem.IsFull(target)) return false;

            return true;
        }

        public int Apply(GameItem source, GameItem target)
        {
            // 方向和 CanApply 走同一个判断，不允许出现"亮的是吸、做的是倒"
            return ShouldDraw(source, target) ? LiquidSystem.Pour(target, source) : LiquidSystem.Pour(source, target);
        }

        /// <summary>
        /// 这次交互是不是「从对方吸进自己」。
        ///
        /// 只认一种组合：<b>自己是吸水型 + 自己是空的 + 对方有液体</b>。
        ///
        /// 为什么不用"模式开关"（拿一个 bool 记住当前是吸还是倒）：
        /// 转移是一次倒到底的 —— 滴管吸一次就满了，满了之后自己不再是空的，
        /// 下一次拖动自然退回"倒"。玩家不用切模式，也不会出现"吸满了倒不出去"的死结。
        ///
        /// 代价：半满的滴管拖到有水的瓶子上会被判成"倒"而不是"继续吸"。
        /// 但半满这个状态只会在"倒进一个装不下的容器"时出现，
        /// 而那一刻玩家想要的恰恰也是倒。
        /// </summary>
        private static bool ShouldDraw(GameItem source, GameItem target)
        {
            if (source == null || target == null) return false;

            LiquidContainerTrait c = source.def != null ? source.def.LiquidContainer : null;
            if (c == null || !c.draws) return false;

            return LiquidSystem.IsEmpty(source) && !LiquidSystem.IsEmpty(target);
        }
    }

    /// <summary>
    /// 把一件东西装进机器：原料进进料口，液体容器进槽位。
    ///
    /// 为什么走"拖到机器身上"而不是"拖进机器窗口里的格子"：
    /// 我们还没有机器内部的容器（原版是窗口里一堆 GameInventory），
    /// 而落在别的物品身上这条通道已经为倒液体建好了，判定和提交都在这里收口。
    /// 等机器窗口里真长出槽位格子，这个交互自然退化成它的补充（那时候槽位优先）。
    ///
    /// 返回值语义：<b>1 = 收下了一件</b>。不是 µl ——
    /// 拖拽层只关心"这次提交有没有改变什么"，0 会让它认为落空。
    /// </summary>
    public sealed class LoadMachineInteraction : IItemInteraction
    {
        public string Name { get { return "装进机器"; } }

        public bool CanApply(GameItem source, GameItem target)
        {
            if (source == null || target == null) return false;
            if (ReferenceEquals(source, target)) return false;
            return MachineJobs.CanPut(target, source);
        }

        public int Apply(GameItem source, GameItem target)
        {
            return MachineJobs.TryPut(target, source) ? 1 : 0;
        }
    }

    /// <summary>
    /// 拿斧头砍水培机里的植株。原版这条路的形状是"工具带动作"：
    /// <c>MeleeWeaponItemDirectory.CreateHatchetWeapon</c> 里调
    /// <c>HydroponicHelper.InitHatchetPlantRemoval</c>，给斧头挂上
    /// <c>mayThisTargetItemFunc / canThisTargetItemFunc / onThisTargetItemFunc</c> 三个回调 ——
    /// 也就是"拿这件东西去点那件东西"。
    ///
    /// 我们没有"手持物品点目标"那套（那是场景里对着物件点击的交互），
    /// 等价动作是<b>把斧头拖到水培机上</b>：落点就是那台机器，松手即砍。
    /// 拖拽层已经为倒液体/探针/装机器建好了这条通道，这里只是第四个动作。
    ///
    /// <b>为什么排在 LoadMachineInteraction 之前</b>：装机器问的是
    /// <c>MachineJobs.CanPut</c>（容器/电池/种子/磁盘/模组/进料），斧头哪一类都不是，
    /// 现在其实不冲突。但顺序上先问"最具体、最有破坏性的动作"更安全 ——
    /// 将来 CanPut 放宽（比如收"任何工具"）时，砍不会被顺手吃掉。
    ///
    /// 返回值语义：<b>1 = 砍掉了</b>。0 表示槽里其实没有植株（拖拽过程中被别处清掉了），
    /// 拖拽层会把斧头弹回原位 —— 什么都没发生，就不该让它留在机器上。
    /// </summary>
    public sealed class ChopPlantInteraction : IItemInteraction
    {
        public string Name { get { return "砍掉植株"; } }

        public bool CanApply(GameItem source, GameItem target)
        {
            if (source == null || target == null) return false;
            if (ReferenceEquals(source, target)) return false;
            if (!HatchetTrait.IsHatchet(source)) return false;
            return MachineJobs.HasPlantToChop(target);
        }

        public int Apply(GameItem source, GameItem target)
        {
            return MachineJobs.RemovePlant(target) ? 1 : 0;
        }
    }

}
