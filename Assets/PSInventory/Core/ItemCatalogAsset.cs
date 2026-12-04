using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 物品总表。<b>一个资产装全部物品定义</b>，不是一物一资产。
    ///
    /// 为什么不是一物一个 .asset：
    ///   - 一物一资产 = 几百个文件，找不到东西，diff 时满屏新增删除；
    ///   - 一张表能在 Inspector 里顺序浏览、能一眼看出 id 有没有撞；
    ///   - 整表替换（ItemDirectory.Load）语义干净，不用管增删。
    ///
    /// 为什么不是 JSON：
    ///   - 定义里有 Sprite 引用，JSON 只能存路径字符串，图集一挪就断；
    ///   - 这张表要在 Play 里改完立刻看到效果，JSON 得写一遍重新加载的代码。
    ///
    /// 位置：Assets/PSInventory/Resources/ItemCatalog.asset
    /// 放 Resources 下是为了让 ItemsBootstrap 能靠名字直接加载，不用在场景里挂引用。
    /// </summary>
    [CreateAssetMenu(fileName = "ItemCatalog", menuName = "PSInventory/Item Catalog")]
    public class ItemCatalogAsset : ScriptableObject
    {
        /// <summary>Resources.Load 用的名字。改文件名要同步改这里。</summary>
        public const string ResourceName = "ItemCatalog";

        public List<ItemDefinition> items = new List<ItemDefinition>();

        private void OnEnable()
        {
            // 资产被加载 / 在 Inspector 里改动后重建形状缓存。
            // 不改这里的话，Play 中改完 shapeRows 看不到变化 —— 缓存的还是老形状。
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null) items[i].InvalidateShape();
            }
        }
    }
}
