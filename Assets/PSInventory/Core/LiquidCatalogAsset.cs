using System.Collections.Generic;
using UnityEngine;

namespace PSInventory.Core
{
    /// <summary>
    /// 液体总表。<b>一个资产装全部 36 条定义</b>，和 <see cref="ItemCatalogAsset"/> 同一套约定。
    ///
    /// 为什么液体也要能进资产、而不是永远写死在 <see cref="LiquidSeed"/> 里：
    /// 液体是会被反复调数值的东西（净化去除量、颜色权重、致死量），
    /// 调这些的时候不该顺手改一遍代码再等编译。
    ///
    /// 位置：Assets/PSInventory/Resources/LiquidCatalog.asset
    /// 资产不存在时 <see cref="LiquidDirectory"/> 会用种子表兜底，所以空工程照样能跑。
    /// </summary>
    [CreateAssetMenu(fileName = "LiquidCatalog", menuName = "PSInventory/Liquid Catalog")]
    public class LiquidCatalogAsset : ScriptableObject
    {
        /// <summary>Resources.Load 用的名字。改文件名要同步改这里。</summary>
        public const string ResourceName = "LiquidCatalog";

        public List<LiquidDefinition> liquids = new List<LiquidDefinition>();
    }
}
