using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 一株正在生长的植株状态。对应参考游戏里挂在种子物品上的
    /// <c>GROWING_TAG</c> + <c>GROWING_PROGRESS</c> + <c>PLANT_HEALTH_INT</c> 等一堆 tag。
    ///
    /// ── 移植后的身份 ──
    /// 旧版它是挂在 <c>InventoryItem.growth</c> 上的一个普通引用字段。项目主体换成
    /// <c>GameItem</c> 之后，可变实例状态统一走 <see cref="ItemState"/> 槽（和
    /// <see cref="LiquidContainerState"/> / <see cref="MachineState"/> 同构），所以这里
    /// 改成 <see cref="ItemState"/> 的子类：
    ///   · 取：<c>seed.GetState&lt;GrowthState&gt;()</c>
    ///   · 建：<c>seed.GetOrCreateState&lt;GrowthState&gt;()</c>（只在确实是种子时建）
    ///   · 判断是不是种子：<c>PlantTable.Get(item.defId) != null</c>
    /// 好处和液体那次一样 —— GameItem 基类不再为"种子"多一个字段。
    /// </summary>
    [Serializable]
    public sealed class GrowthState : ItemState
    {
        /// <summary>对应的植株 id（查 <see cref="PlantTable"/>）。</summary>
        public string plantId;

        /// <summary>当前进度 0..requiredProgress。</summary>
        public int progress;

        /// <summary>成熟所需进度。从 PlantDef 抄一份，方便单株单独调（演示夹具会用到）。</summary>
        public int requiredProgress;

        /// <summary>健康 0..10000。显示时 /100，即 0..100%。</summary>
        public int health;

        /// <summary>是否在生长。收获一年生作物或死亡后置 false。</summary>
        public bool growing;

        /// <summary>多年生是否已过首轮。阶段一仅记录状态，完整复果循环后续再做。</summary>
        public bool perennialEstablished;

        /// <summary>
        /// 这株/这粒种子带的特性（id + 等级），见 <see cref="PlantGenetics"/>。
        ///
        /// 原版把它摊在物品的 tag 表里（<c>PLANT_TRAIT_{id}</c> = 等级），我们没有通用 tag，
        /// 所以挂在 GrowthState 上 —— 特性只对"会长的东西"有意义，而种子的 GrowthState
        /// 是出厂就挂好的。
        ///
        /// 顺序不保证有意义：读的时候一律走 <see cref="PlantGenetics.TraitsOf"/>（按特性表排）。
        /// </summary>
        public List<PlantTraitRank> traits = new List<PlantTraitRank>();

        /// <summary>
        /// 遗传热量。每做一次 DNA 改造涨一点，直接加到编辑难度上。
        /// 阶段一（还没有 DNA 操作台）只有读写、没有增长点，但字段先留着：
        /// 存档结构一次定型，比事后加字段再兼容老档省事。
        /// </summary>
        public int geneticHeat;

        /// <summary>
        /// 本周期（最近一次结算）各来源扣了多少血。下标见 <see cref="GrowthDamage"/>。
        ///
        /// 这是<b>诊断信息，不是玩法状态</b>：不进存档、不参与任何判定，只用来回答
        /// "健康为什么在掉"。为 null 或缺字段（老存档 / 从没结算过）都是正常状态，
        /// <see cref="GrowthDamage"/> 那边会懒建。
        /// </summary>
        public int[] cycleDamage;


        /// <summary>
        /// 健康刻度。满血 = HealthScale * HealthScale = 10000，
        /// 这样每步 100 点伤害恰好等于"1% 血"，读起来直观。
        /// </summary>
        public const int HealthScale = 100;

        public override ItemState Clone()
        {
            var copy = new GrowthState
            {
                plantId = plantId,
                progress = progress,
                requiredProgress = requiredProgress,
                health = health,
                growing = growing,
                perennialEstablished = perennialEstablished,
                geneticHeat = geneticHeat,
            };

            // 特性要深拷：拆堆出来的那一半改了自己的种子，不能把原来那半也改了。
            if (traits != null)
            {
                copy.traits = new List<PlantTraitRank>(traits.Count);
                for (int i = 0; i < traits.Count; i++) copy.traits.Add(traits[i]);
            }

            // 账本也拷一份，但不必深究：它下一刻就会被下一次结算整表覆盖。
            if (cycleDamage != null) copy.cycleDamage = (int[])cycleDamage.Clone();

            return copy;
        }

        public override string ToString()
        {
            return "生长 " + plantId + " " + progress + "/" + requiredProgress +
                   " 健康 " + health + " 特性[" + PlantGenetics.DescribeTraits(this) + "]";
        }
    }
}
