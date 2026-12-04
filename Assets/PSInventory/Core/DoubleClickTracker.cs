using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 双击判定。对应原游戏 <c>CustomEventHandler.HandleDoubleClickEvent</c>（那个类是全局输入补丁，
    /// 每帧自己 Raycast 一次再决定派发给谁；我们没有那套补丁，判定就近放进节点里）。
    ///
    /// 判定三要素，和原版一致：**同一个目标** + **同一颗按键** + **0.5 秒内**。
    /// 这里少了按键那一条 —— UGUI 的 OnPointerClick 已经把右键挡在外面了
    /// （只有左键会派发 click），再存一颗按键只是重复一次同样的判断。
    ///
    /// 为什么键是 <c>object target</c> 而不是节点自身：
    /// 物品是十几二十个格子节点拼出来的，每格一个节点，但共用**同一份** MultiEventHandler
    /// （<see cref="TreeNodeRender.ShareEventHandler"/>）。用节点当键的话，第一下点在第 3 格、
    /// 第二下点在第 4 格就会被当成两个不同的目标 —— 手抖一格双击就失效。
    ///
    /// 单独抽成类（而不是 TreeNodeRender 里两个静态字段）是为了能在 pstest 里验：
    /// 时间推进、跨目标、连击重置，这几条用眼睛看不出来。
    /// </summary>
    public sealed class DoubleClickTracker
    {
        /// <summary>两下之间最长间隔（秒）。原版 <c>doubleClickTimeThreshold = 0.5f</c>。</summary>
        public float threshold = 0.5f;

        private object lastTarget;
        private float lastTime = float.NegativeInfinity;

        /// <summary>清掉上一次的记录（切窗口、拖拽开始这类"操作链断了"的时候调）。</summary>
        public void Reset()
        {
            lastTarget = null;
            lastTime = float.NegativeInfinity;
        }

        /// <summary>
        /// 喂一次点击，回答"这次算不算双击"。
        /// 返回 true 之后内部会清零：三连击算一次双击，不会在第一下和第三下之间再配一对。
        /// </summary>
        public bool ShouldFire(object target, float now)
        {
            if (target == null) { Reset(); return false; }

            bool isDouble = ReferenceEquals(target, lastTarget) && now - lastTime <= threshold;
            if (isDouble)
            {
                Reset();
                return true;
            }

            lastTarget = target;
            lastTime = now;
            return false;
        }
    }
}
