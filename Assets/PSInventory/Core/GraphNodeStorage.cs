using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 图节点。对应原游戏 GraphNodeStorage（20 行）。
    /// 背包和物品都实现它，所以「容器套容器」不需要额外类型，遍历图就够了。
    /// </summary>
    public interface GraphNodeStorage
    {
        List<GraphNodeStorage> parents { get; }
        List<GraphNodeStorage> children { get; }
    }
}
