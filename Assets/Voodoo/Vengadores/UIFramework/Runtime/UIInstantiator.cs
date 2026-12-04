using System;
using UnityEngine;

namespace Vengadores.UIFramework
{
    /// <summary>
    /// 只保留框架真正用到的实例化能力（对齐原版 Zenject.IInstantiator 的两个方法）。
    /// 想接对象池、Addressables 或自己的工厂，实现这个接口再 SetInstance 换掉即可。
    /// </summary>
    public interface IUIInstantiator
    {
        /// <summary>给已存在的 GameObject 挂组件（原 Zenject 的 InstantiateComponent）。</summary>
        T InstantiateComponent<T>(GameObject host) where T : Component;

        /// <summary>实例化屏幕预制体（原 Zenject 的 InstantiatePrefab）。</summary>
        GameObject InstantiatePrefab(GameObject prefab, Transform parent);

        /// <summary>
        /// 按「地址」异步取预制体，用于首包之外的分包资源。
        /// 加载完把预制体回调出来，框架负责实例化并挂到对应 Layer 下。
        /// </summary>
        void LoadPrefabAsync(string address, Action<GameObject> onLoaded);
    }

    /// <summary>
    /// 原框架用 Zenject 注入 IInstantiator，这里换成单例，去掉整个 DI 容器依赖。
    /// </summary>
    public class UIInstantiator : IUIInstantiator
    {
        private static IUIInstantiator _instance;

        public static IUIInstantiator Instance
        {
            get
            {
                if (_instance == null) _instance = new UIInstantiator();
                return _instance;
            }
        }

        /// <summary>替换实现（对象池 / AssetBundle / Addressables）。传 null 会退回默认实现。</summary>
        public static void SetInstance(IUIInstantiator instantiator)
        {
            _instance = instantiator;
        }

        public T InstantiateComponent<T>(GameObject host) where T : Component
        {
            return host.AddComponent<T>();
        }

        public GameObject InstantiatePrefab(GameObject prefab, Transform parent)
        {
            var go = UnityEngine.Object.Instantiate(prefab, parent);
            go.name = prefab.name;
            return go;
        }

        /// <summary>
        /// 默认实现走 Resources，仅用于本地把「按地址加载」这条链路跑通。
        ///
        /// 正式做微信小游戏分包时，请实现自己的 IUIInstantiator 并 SetInstance 换上，
        /// LoadPrefabAsync 里换成你的资源系统即可，框架其它代码一行都不用改：
        ///   · AssetBundle：UnityWebRequestAssetBundle.GetAssetBundle(url) → bundle.LoadAssetAsync&lt;GameObject&gt;(name)
        ///                  注意 bundle 要自己缓存 + 记引用计数，别每次开界面都重新下载
        ///   · Addressables：Addressables.LoadAssetAsync&lt;GameObject&gt;(address).Completed
        ///   · 团结引擎小游戏分包：走它生成的资源索引 / CDN 地址
        /// </summary>
        public void LoadPrefabAsync(string address, Action<GameObject> onLoaded)
        {
            if (string.IsNullOrEmpty(address))
            {
                onLoaded?.Invoke(null);
                return;
            }

            var request = Resources.LoadAsync<GameObject>(address);
            request.completed += _ => onLoaded?.Invoke(request.asset as GameObject);
        }
    }
}

