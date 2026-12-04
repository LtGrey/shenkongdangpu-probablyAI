using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 液体系统的**唯一入口**：读、加、倒、抽、清、温度，全在这里。
    ///
    /// 这个类是一条架构决定的落点：**容器只是物品的一种能力，不是所有物品的能力。**
    /// 原版把液体方法直接写在 GameItem（2599 行）上，于是每造一件东西（芯片、食物、机器）
    /// 都背着两百行液体代码；温度、纯度、滤芯耐久照同一条路加下去，GameItem 就会长成第二个原版。
    ///
    /// 职责三分 —— 和机器那套一模一样（见 <see cref="MachineJobs"/>），不是新发明的形状：
    ///
    ///   <see cref="ItemTrait"/> / <see cref="LiquidContainerTrait"/>  → 规则：容量、刻度、透明、滴管、吸水（只读、全类共享）
    ///   <see cref="LiquidContainerState"/>                            → 这一瓶现在装了什么 + 一个"变了"的回调
    ///   本类                                                          → 算法：容量夹取、按配比扣、触发通知
    ///   <see cref="GameItem"/>                                        → 只剩通用状态槽 GetState&lt;T&gt;()，不认识"液体"这个词
    ///
    /// 为什么不用"能力对象自带方法"（那样调用方写成 <c>item.Liquid.Add(...)</c>）：
    /// 基类还得留一个 <c>public LiquidContainer Liquid</c> 入口，GameItem 就仍然知道液体存在。
    /// 这里连那个入口都不要 —— GameItem.cs 里搜不到 liquid。
    ///
    /// 全部是静态纯逻辑，不碰节点、不碰 MonoBehaviour，所以 pstest 里能整条跑完。
    /// </summary>
    public static class LiquidSystem
    {
        // ─────────── 查询 / 判定（无副作用）───────────

        /// <summary>这件的定义上挂了液体容器能力吗（<see cref="LiquidContainerTrait"/>）。</summary>
        public static bool IsContainer(GameItem item)
        {
            return item != null && item.def != null && item.def.LiquidContainer != null;
        }

        /// <summary>容器容量（µl）。不是容器就是 0。</summary>
        public static int CapacityUl(GameItem item)
        {
            if (!IsContainer(item)) return 0;
            return item.def.LiquidContainer.CapacityUl;
        }

        /// <summary>
        /// 容器里装了什么。**还没装过就是 null，不是空列表** —— 懒创建是刻意的：
        /// 一屋子空瓶子不该每个都挂一张空表。要写数据请先 <see cref="EnsureState"/>。
        /// </summary>
        public static LiquidContainerState State(GameItem item)
        {
            return item != null ? item.GetState<LiquidContainerState>() : null;
        }

        /// <summary>
        /// 取状态，没有就建一个。**只在这一件确实是容器时才建**，否则返回 null。
        ///
        /// 这个判断必须留着：去掉它，任何芯片、任何机器都能被塞进液体。
        /// </summary>
        public static LiquidContainerState EnsureState(GameItem item)
        {
            if (!IsContainer(item)) return null;
            return item.GetOrCreateState<LiquidContainerState>();
        }

        /// <summary>当前装量（µl）。不是容器或没装过就是 0。</summary>
        public static int TotalUl(GameItem item)
        {
            LiquidContainerState s = State(item);
            return s != null ? s.totalUl : 0;
        }

        public static bool IsEmpty(GameItem item)
        {
            return TotalUl(item) <= 0;
        }

        /// <summary>容器里某一种液体有多少 µl。没装过 / 没有这种组分就是 0。</summary>
        public static int AmountUlOf(GameItem item, string liquidId)
        {
            LiquidContainerState s = State(item);
            return s != null ? LiquidMix.AmountUl(s.contents, liquidId) : 0;
        }

        /// <summary>装满了。不是容器也算"满"（没有空间可以再装）—— 别拿它单独判容器身份。</summary>
        public static bool IsFull(GameItem item)
        {
            int capacity = CapacityUl(item);
            return capacity <= 0 || TotalUl(item) >= capacity;
        }

        /// <summary>
        /// 液面高度，0~1。液面图用 Image.Filled 按这个比例从底部裁 ——
        /// 所以给的是**连续比例**，不是原版那种 0/10/25/50/75/100 的六档离散值。
        /// </summary>
        public static float FillRatio(GameItem item)
        {
            int capacity = CapacityUl(item);
            if (capacity <= 0) return 0f;

            float ratio = TotalUl(item) / (float)capacity;
            if (ratio < 0f) return 0f;
            if (ratio > 1f) return 1f;   // 灌爆了也只画满，不溢出容器外
            return ratio;
        }

        /// <summary>容器现在的温度（°C）。没有液体状态 / 不是容器就按常温算。</summary>
        public static float TemperatureOf(GameItem item)
        {
            LiquidContainerState s = State(item);
            return s != null ? s.tempC : LiquidContainerState.RoomTempC;
        }

        // ─────────── 写操作（自己负责触发通知，返回实际发生量 µl）───────────
        //
        // 这些是唯一入口。外面**不要**摸 EnsureState().contents 去改：那样会漏掉容量夹取、
        // 液面刷新，以后还会漏掉氧化、温度。漏一件就是"数据变了但画面没变"，
        // 而且事后很难看出是谁改的。

        /// <summary>
        /// 加液体。返回**实际加进去的量**（µl）—— 想加 500 只装得下 120 就返回 120。
        ///
        /// 返回 0 有四种情况：不是容器 / 液体 id 不存在 / 已经满了 / 装不下 1µl。
        /// 要区分的话自己先查 <see cref="IsContainer"/> 和 <c>LiquidDirectory.Has(id)</c>。
        ///
        /// 返回实际量而不是 bool：调用方几乎总得拿这个数去扣来源。
        /// 原版 <c>WaterHelper.AddLiquid</c> 是 void，装不下的部分悄悄消失，账对不上也没人知道。
        /// </summary>
        public static int Add(GameItem item, string liquidId, int microLiters)
        {
            if (!IsContainer(item) || microLiters <= 0) return 0;
            if (!LiquidDirectory.Has(liquidId)) return 0;

            LiquidContainerState s = EnsureState(item);
            if (s == null) return 0;

            int actual = LiquidMix.AddUl(s.contents, liquidId, microLiters, CapacityUl(item));
            if (actual > 0) Notify(s);
            return actual;
        }

        /// <summary>
        /// 加液体，按 ml 给。返回的仍然是 **µl**，不换量纲 ——
        /// 同一套 API 混两种单位是原版 <c>GetCurrentCapacity</c> / <c>...ML</c> 的老毛病，不重复。
        /// </summary>
        public static int AddMl(GameItem item, string liquidId, float ml)
        {
            if (ml <= 0f) return 0;
            return Add(item, liquidId, (int)Math.Round(ml * LiquidMix.UlPerMl));
        }

        /// <summary>
        /// 按原配比倒出。返回实际倒出的量（µl）；要的比有的多就全倒出去。
        ///
        /// "按比例"是硬要求：倒一半，每种组分都少一半。若先把某个组分倒空，
        /// 倒两次就分层了，玩家会发现倒出来的和瓶里剩的不是一回事。
        /// </summary>
        public static int Remove(GameItem item, int microLiters)
        {
            if (microLiters <= 0) return 0;

            LiquidContainerState s = State(item);
            if (s == null) return 0;

            int actual = LiquidMix.RemoveUl(s.contents, microLiters);
            if (actual > 0) Notify(s);
            return actual;
        }

        /// <summary>
        /// 只抽走某一种组分（蒸发机用）。返回**实际抽走的量**（µl）；没有这种组分就是 0。
        ///
        /// 和 <see cref="Remove"/> 的区别：那个按原配比等比扣，这个只动点名的那一种。
        /// 混合液里抽酒精时水必须原地不动，用等比扣会把水一起带走。
        /// </summary>
        public static int RemoveOf(GameItem item, string liquidId, int microLiters)
        {
            if (microLiters <= 0) return 0;

            LiquidContainerState s = State(item);
            if (s == null) return 0;

            int actual = LiquidMix.ExtractUl(s.contents, liquidId, microLiters);
            if (actual > 0)
            {
                // 抽走最后一滴，这瓶就回常温 —— 见 ResetTempIfEmpty
                ResetTempIfEmpty(s);
                Notify(s);
            }
            return actual;
        }

        /// <summary>倒空。返回倒掉了多少 µl。</summary>
        public static int Clear(GameItem item)
        {
            LiquidContainerState s = State(item);
            if (s == null) return 0;

            int had = s.totalUl;
            if (had <= 0) return 0;

            LiquidMix.Clear(s.contents);

            // 倒空 = 没有可热的东西，温度回常温（原版 HandleEmptyContainerTemp）。
            // 只在真倒空时生效：Clear 已经是"全没了"，所以这里无条件调。
            ResetTempIfEmpty(s);

            Notify(s);
            return had;
        }

        /// <summary>
        /// 把 <paramref name="from"/> 里的液体倒进 <paramref name="to"/>。返回**实际转移的量**（µl）。
        ///
        /// 一次倒到底：目标装满或源瓶倒空，两者取其先。按原配比倒，不分层。
        /// 返回 0 的情况：任一方不是容器 / 源瓶是空的 / 目标已经满了 / 传的是同一件。
        ///
        /// 两边都要通知：倒出去的那瓶液面下降，接住的那瓶液面上升，
        /// 漏掉任何一边都是"数据变了画面没变"。以前靠 <c>GameItem.OnLiquidChanged</c> 虚方法
        /// 才能让 <c>target.OnLiquidChanged()</c> 这种跨实例调用成立，现在两边都只是
        /// 各自 state 上的一个回调，谁订阅了谁自己刷。
        /// </summary>
        public static int Pour(GameItem from, GameItem to)
        {
            if (from == null || to == null || ReferenceEquals(from, to)) return 0;
            if (!IsContainer(from) || !IsContainer(to)) return 0;

            // 没装过（state 为 null）就是空瓶，连状态都不用建
            LiquidContainerState src = State(from);
            if (src == null || src.totalUl <= 0) return 0;

            // 目标那边要建状态：倒进去才算"装过"
            LiquidContainerState dst = EnsureState(to);
            if (dst == null) return 0;

            // 温度按体积加权要用「倒之前」的目标量和两边温度，所以先记下来。
            // 记晚一步就变成"用倒完的量去算倒进来的温度"，热水会被自己算冷。
            int dstUlBefore = dst.totalUl;
            float dstTempBefore = dst.tempC;
            float srcTempBefore = src.tempC;

            // 目标瓶口上有没有滤材，决定走哪条路。
            // 没滤材 = 老路径（LiquidMix.Transfer，一次算完），有滤材才逐组分过一遍 ——
            // 绝大多数倒液都在这条快路径上，别为了统一把过滤判空塞进 Transfer 里。
            GameItem filter = LiquidFilter.FilterOf(to);
            bool srcTouched = false;
            int moved = filter == null
                ? LiquidMix.Transfer(src.contents, dst.contents, CapacityUl(to))
                : PourThroughFilter(src, dst, to, filter, out srcTouched);

            // 为什么不能只判 moved > 0：整份被滤光时 moved == 0（目标一滴没收到），
            // 但源瓶确实少了 —— 渣留在滤布上了。只按 moved 判会让源瓶的液面停在旧值，
            // 玩家看到"没倒成功"，再去点一下，又倒一次。所以 srcTouched 要单独带出来。
            if (moved > 0 || srcTouched)
            {
                // 温度跟着液体走：倒进去多少，就按体积把源瓶的温度摊进目标瓶。
                // 60°C 的 10ml 倒进 20°C 的 90ml → 24°C，不是各留各的。
                // 对应原版 ChemicalHelper.HandleReceiveLiquidTemp（每次 TransferLiquid 都调）。
                //
                // 只写目标瓶：源瓶少了液体，剩下的那些温度没变，物理上也不该变。
                if (moved > 0)
                    dst.tempC = MixTemp(dstUlBefore, dstTempBefore, moved, srcTempBefore);

                // 倒空的那一瓶回常温（原版 HandleEmptyContainerTemp）——
                // 空瓶不该还留着 60°C，否则塞进加热器会从 60 开始算。
                ResetTempIfEmpty(src);

                Notify(src);
                Notify(dst);

                // TODO 水质标签：原版 WaterFeatureHelper.OnLiquidContainerPourInto(target, source, wasEmpty)
                //      把"这水从哪来"记到目标上，tooltip 里显示成 [沟渠水] / [雨水] 那一行。
                //      tooltip 还没补这块，等 realCondition/fakeCondition 落地再接。
            }
            return moved;
        }

        /// <summary>
        /// 有滤材的倒液。逐组分过一遍 <see cref="LiquidFilter.Handle"/>。
        ///
        /// 返回值是<b>目标实际收到</b>的量，不是源瓶倒出的量 —— 两者不等，而且这是重点：
        /// 滤布截下来的那些渣是不进任何地方的（原版也一样，源瓶按原量扣、目标只收过滤后的）。
        /// 所以"倒 10ml 进去、只多出来 3ml"是正常现象，不是丢数据。
        ///
        /// <paramref name="srcTouched"/> 回答的是另一个问题："源瓶动过没有"。
        /// 整份被滤光时返回 0 但源瓶少了，这两件事必须分开告诉调用方，否则界面不知道怎么刷。
        ///
        /// 为什么必须逐组分切：<see cref="LiquidFilter.Handle"/> 是按<b>某一味液体</b>算的 ——
        /// 同一块棉布对菇肉（拦，全滤光）和酒精（不拦，原样过）的判断完全不同。
        /// 拿总量过一遍再摊回去，等于假设"所有组分颗粒一样粗"，那正好把这个系统最有意思的
        /// 那部分抹平了。
        /// </summary>
        private static int PourThroughFilter(LiquidContainerState src, LiquidContainerState dst,
            GameItem to, GameItem filter, out bool srcTouched)
        {
            srcTouched = false;

            int capacity = CapacityUl(to);
            int free = capacity - dst.totalUl;
            if (free <= 0) return 0;

            int amount = Math.Min(free, src.totalUl);
            if (amount <= 0) return 0;

            // 按原配比切出"要倒的那一份"：倒一半就是每味都少一半。
            // 切出来之后再逐组分过滤 —— 顺序不能反，先滤再切会让滤掉的量也参与比例分配。
            List<LiquidAmount> parts = LiquidMix.SplitProportionally(src.contents, amount);

            int received = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                LiquidAmount part = parts[i];
                if (part == null || part.microLiters <= 0) continue;

                int pass = LiquidFilter.Handle(part.id, part.microLiters, filter);

                // 源瓶扣掉**全部**（含被滤材截下的那部分）—— 渣离开了源瓶，只是没进目标瓶。
                int took = LiquidMix.ExtractUl(src.contents, part.id, part.microLiters);
                if (took > 0) srcTouched = true;

                if (pass <= 0) continue;
                received += LiquidMix.AddUl(dst.contents, part.id, pass, capacity);
            }
            return received;
        }

        /// <summary>
        /// 两份液体混到一起后的温度。<b>按体积加权</b> —— 逐字对应原版
        /// <c>ChemicalHelper.MixTemperature</c>：
        /// <code>
        /// (接收方体积 × 接收方温度 + 进入体积 × 进入温度) / (两者之和)
        /// </code>
        ///
        /// 两边都空（总容积 ≤ 0）时返回接收方原来的温度，返回 0 会让"空瓶"显示成 0°C。
        /// 原版这一步返回 0.0，但它只在 volume &gt; 0 时被调用，所以碰不到。
        /// </summary>
        public static float MixTemp(int receiverUl, float receiverTempC, int incomingUl, float incomingTempC)
        {
            long total = (long)receiverUl + incomingUl;
            if (total <= 0) return receiverTempC;
            return (float)(((double)receiverUl * receiverTempC + (double)incomingUl * incomingTempC) / total);
        }

        /// <summary>
        /// 液体没了就把温度打回常温（原版 <c>HandleEmptyContainerTemp</c>）。
        /// 顺手清掉"正在被烧"的标记 —— 瓶子都空了，火还在烧谁。
        /// </summary>
        private static void ResetTempIfEmpty(LiquidContainerState state)
        {
            if (state == null || state.totalUl > 0) return;
            state.tempC = LiquidContainerState.RoomTempC;
            state.heatingFlag = false;
        }

        /// <summary>
        /// 写温度（°C）。
        ///
        /// **不触发通知**：液面图还不吃温度，每跳一秒喊一声只会让渲染层白算一遍。
        /// 等 tooltip 要显示温度、或者液面要按温度变色时，再决定要不要喊 —— 那是个渲染决定，
        /// 不该由加热器替它做。
        ///
        /// 空容器没有状态也就没有温度：这里不建状态（没有液体可加热，原版同样先判体积）。
        /// </summary>
        public static void SetTempC(GameItem item, float tempC)
        {
            LiquidContainerState s = State(item);
            if (s == null) return;
            s.tempC = tempC;
        }

        /// <summary>
        /// 打 / 清"这一跳它正被加热器烧着"的标记（原版 <c>HEATING_TAG</c>）。
        ///
        /// 和温度放同一个入口，理由一样：这两件事是一对，而且都只属于"装了液体的容器"。
        /// 加热器每秒打一次（<see cref="MachineJobs.TickHeater"/>），降温那一步读到就清掉
        /// （<see cref="ChemicalReactions.CoolTowardAmbient"/>）—— 谁都不用自己去摸 state。
        /// </summary>
        public static void SetHeating(GameItem item, bool heating)
        {
            LiquidContainerState s = State(item);
            if (s == null) return;
            s.heatingFlag = heating;
        }

        /// <summary>它这一跳是不是正被烧着。读温度的那一侧用。</summary>
        public static bool IsHeating(GameItem item)
        {
            LiquidContainerState s = State(item);
            return s != null && s.heatingFlag;
        }

        // ─────────── 通知 ───────────

        /// <summary>
        /// 喊一声"这一瓶变了"。订阅者是渲染层（<see cref="GameItemElement"/>），
        /// 逻辑层只负责触发，不认识谁在听 —— 这就是它比"基类挂一个虚方法"好的地方：
        /// 基类彻底没有钩子，纯数据物品（机器里那种 GameItem）根本没人订阅，一次判空就过去了。
        /// </summary>
        private static void Notify(LiquidContainerState state)
        {
            if (state == null || state.onChanged == null) return;
            state.onChanged();
        }
    }
}
