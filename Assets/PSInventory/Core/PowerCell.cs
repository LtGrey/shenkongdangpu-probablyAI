namespace PSInventory.Core
{
    /// <summary>
    /// 电池电量的读写入口。和 <see cref="Durability"/> 是同一层的东西（都是
    /// "某件物品身上一个会往下掉的计数"），分开写是因为<b>满值的来源和语义不同</b>。
    ///
    /// ── 为什么复用 DurabilityState，不另开一个 PowerCellState ──
    /// 差一点就开了一个。两份状态的字段形状完全一样（current / max / ratio / isBroken），
    /// 分开只会得到两套一模一样的读、写、夹取、判活代码。
    /// 所以共用一份状态，把差别推到边界上：
    ///   · <b>满值从哪来</b> —— <see cref="Durability.EnsureState"/> 里分（滤材取 maxDurability，
    ///     电池取 maxCharge）；
    ///   · <b>界面叫什么</b> —— <see cref="DurabilitySection"/> 里分（"耐久" / "电量"）。
    /// 中间所有"扣一点、夹到 [0,max]、问还剩不剩"的逻辑一行都不用重写。
    ///
    /// ── 语义上真不一样的两处（记在这儿，别哪天顺手统一了）──
    ///   · 耐久是<b>磨损</b>：可以修（<see cref="Durability.Repair"/>），磨光只是"这件东西不行了"。
    ///   · 电量是<b>耗尽</b>：修不回来，光就是废电池。所以这里<b>不提供</b> Repair，
    ///     也不该有人在电池上调它。
    /// </summary>
    public static class PowerCell
    {
        /// <summary>这块电池是电池（挂了 <see cref="PowerCellTrait"/>）。</summary>
        public static bool IsCell(GameItem cell)
        {
            return PowerCellTrait.IsCell(cell);
        }

        /// <summary>还剩几格电。不是电池、或者状态没建，都是 0。</summary>
        public static int Charge(GameItem cell)
        {
            return Durability.Get(cell);
        }

        /// <summary>满电几格。不是电池就是 0。</summary>
        public static int MaxCharge(GameItem cell)
        {
            return Durability.Max(cell);
        }

        /// <summary>
        /// 还有没有电。<b>判"能不能跑"一律用它</b>，别直接比 <see cref="Charge"/> ——
        /// 和 <see cref="Durability.IsAlive"/> 同一条纪律。
        /// </summary>
        public static bool HasPower(GameItem cell)
        {
            return Durability.IsAlive(cell);
        }

        /// <summary>
        /// 耗电。<paramref name="cycles"/> 是周期数，正数。返回实际扣掉几格 ——
        /// 只剩 1 格却要扣 2 格时，调用方需要知道"只扣掉 1"，否则会以为还有余量。
        /// </summary>
        public static int Consume(GameItem cell, int cycles)
        {
            if (cycles <= 0) return 0;
            return -Durability.Change(cell, -cycles);
        }

        /// <summary>充满（换新电池 / 读档回填）。电量是耗尽的玩意儿，这个入口只给存档用。</summary>
        public static void Recharge(GameItem cell)
        {
            Durability.Repair(cell);
        }
    }
}
