using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Vengadores.UIFramework
{
    [Serializable] public class ScreenInfo
    {
        [Tooltip("直接引用预制体。会被构建进当前包，适合首包里的界面。与 Address 二选一。")]
        public UIScreenBase Prefab;

        [Tooltip("资源地址。填了就走异步按需加载，该屏幕不会被打进首包（走分包 / CDN）。")]
        public string Address;

        [Tooltip("Address 模式必填：屏幕类型的完整名称，例如 CocLifeline.Chat.ChapterScreen")]
        public string ScreenTypeName;

        public bool LoadOnDemand;
        public bool DestroyOnClose;
        public bool CloseWithEscape;
        public bool CloseWithBgClick;

        /// <summary>true = 走地址异步加载（Prefab 留空，不进首包）。</summary>
        public bool UsesAddress => Prefab == null && !string.IsNullOrEmpty(Address);

        /// <summary>
        /// true = 纯代码模式：没有预制体也不走地址，打开时按 ScreenTypeName 现场 new 一个空对象再挂组件。
        /// 界面的视觉全部由 OnCreated 里的代码搭出来时用这个，工程里连 .prefab 都不用产出。
        /// </summary>
        public bool UsesCodeOnly =>
            Prefab == null && string.IsNullOrEmpty(Address) && !string.IsNullOrEmpty(ScreenTypeName);
    }

    /// <summary>
    /// 层的枚举顺序 = 渲染顺序（先建的在下层）。深空当铺按「归属」分三层，
    /// 见 <see cref="UISettings.CreateDefault"/> 里的说明。
    /// </summary>
    public enum ELayerId
    {
        /// <summary>主场景层（最下）。常驻内容：货舱 / 主背包 / 玩家身上的东西。永远存在。</summary>
        Main,

        /// <summary>副场景层（中间）。出门后的内容。暂不实现，位置先留着。</summary>
        Sub,

        /// <summary>临时层（最上）。打开容器后的内容：带背景遮罩，关掉就销毁。</summary>
        Temp,
    }

    [Serializable] public class LayerInfo
    {
        [HideInInspector] public string Name;
        public ELayerId LayerId;
        public LayerType LayerType;
        public bool UseSafeArea = true;

        [NonSerialized] public Color BackgroundBlockerColor;
        
        public List<ScreenInfo> Screens;
    }

    public enum LayerType
    {
        Panel = 0,
        Popup = 1,
    }
    
    [CreateAssetMenu(fileName = "UISettings", menuName = "Voodoo/UI Settings")]
    public class UISettings : ScriptableObject
    {
        [Header("Canvas Settings")]
        public RenderMode renderMode = RenderMode.ScreenSpaceOverlay;
        public string sortingLayerName = "UI";
        public int orderInLayer = 10000;
        
        [Header("CanvasScaler Settings")]
        public CanvasScaler.ScreenMatchMode screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        public Vector2 referenceResolution = new Vector2(1080, 1920);
        public float referencePixelsPerUnit = 100;
        [Range(0f, 1f)] public float matchWidthOrHeight;

        [Header("Background Blocker")] 
        public Color backgroundBlockerColor = new Color(0f, 0f, 0f, 0.75f);

        [Header("Layers")]
        public List<LayerInfo> layers = new List<LayerInfo>();

        /// <summary>
        /// 运行时代码构造一套默认设置，不依赖磁盘上的 .asset。
        ///
        /// 三层按「东西归谁」分，不是按「长什么样」分 —— 这决定了它渲染在哪一层：
        ///   Main（Panel，最下） 常驻。货舱/主背包、玩家身上的东西。打开别的容器时它还在，
        ///                       只是被压在下面。没有背景遮罩，不拦截窗口外的点击。
        ///   Sub （Panel，中间） 出门后的内容。暂时空着，等出门玩法定了再往里放。
        ///   Temp（Popup，最上） 打开容器后的内容。带背景遮罩、可以点外面关掉，关掉即销毁。
        ///
        /// 添加顺序就是渲染顺序，所以顺序不能调：Main → Sub → Temp。
        /// </summary>
        public static UISettings CreateDefault()
        {
            var settings = CreateInstance<UISettings>();
            settings.name = "UISettings(Runtime)";
            settings.sortingLayerName = "Default";

            settings.layers.Add(MakeLayer("Main", ELayerId.Main, LayerType.Panel));
            settings.layers.Add(MakeLayer("Sub", ELayerId.Sub, LayerType.Panel));
            settings.layers.Add(MakeLayer("Temp", ELayerId.Temp, LayerType.Popup));

            return settings;
        }

        private static LayerInfo MakeLayer(string name, ELayerId id, LayerType type)
        {
            return new LayerInfo
            {
                Name = name,
                LayerId = id,
                LayerType = type,
                // 真机上必须避让刘海和底部手势条，否则顶栏被切、选项条被压住。
                // 之前这里是 false，等于在全面屏手机上放弃了安全区。
                UseSafeArea = true,
                Screens = new List<ScreenInfo>(),
            };
        }

        /// <summary>往指定层里登记一个「纯代码屏幕」。层不存在时返回 false。</summary>
        public bool RegisterCodeScreen(ELayerId layerId, Type screenType)
        {
            var layer = layers.Find(l => l.LayerId == layerId);
            if (layer == null) return false;

            if (layer.Screens == null) layer.Screens = new List<ScreenInfo>();

            layer.Screens.Add(new ScreenInfo
            {
                ScreenTypeName = screenType.FullName,
                LoadOnDemand = false,
            });

            return true;
        }

        /// <summary>往指定层里登记一个「预制体屏幕」。层不存在时返回 false。</summary>
        public bool RegisterPrefabScreen(ELayerId layerId, UIScreenBase prefab)
        {
            if (prefab == null) return false;

            var layer = layers.Find(l => l.LayerId == layerId);
            if (layer == null) return false;

            if (layer.Screens == null) layer.Screens = new List<ScreenInfo>();

            layer.Screens.Add(new ScreenInfo
            {
                Prefab = prefab,
                LoadOnDemand = false,
            });

            return true;
        }

        public UIFrame BuildUIFrame()
        {
            var root = new GameObject("UI");
            root.layer = LayerMask.NameToLayer("UI");;
            
            // Canvas
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = renderMode;
            canvas.sortingOrder = orderInLayer;
            canvas.sortingLayerName = sortingLayerName;
            canvas.sortingLayerID = SortingLayer.NameToID(sortingLayerName);

            // Canvas scaler
            var canvasScaler = root.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasScaler.referenceResolution = referenceResolution;
            canvasScaler.screenMatchMode = screenMatchMode;
            canvasScaler.referencePixelsPerUnit = referencePixelsPerUnit;
            canvasScaler.matchWidthOrHeight = matchWidthOrHeight;
            // Canvas Group
            var canvasGroup = root.AddComponent<CanvasGroup>();
            
            // Graphic raycaster
            var graphicRaycaster = root.AddComponent<GraphicRaycaster>();

            // UI Frame
            var uiFrame = root.AddComponent<UIFrame>();
            uiFrame.Construct(this, canvas,canvasGroup);
            return uiFrame;
        }

        private void OnValidate()
        {
            if (layers == null) layers = new List<LayerInfo>();

            var typeSet = new HashSet<Type>();

            foreach (var layerInfo in layers)
            {
                if (layerInfo == null || layerInfo.Screens == null) continue;

                foreach (var screenInfo in layerInfo.Screens)
                {
                    if (screenInfo.Prefab != null)
                    {
                        var screenType = screenInfo.Prefab.GetType();
                        if(typeSet.Contains(screenType))
                        {
                            screenInfo.Prefab = null;
                            screenInfo.LoadOnDemand = false;
                            screenInfo.DestroyOnClose = false;
                            screenInfo.CloseWithEscape = false;
                            screenInfo.CloseWithBgClick = false;
                        }
                        else
                        {
                            typeSet.Add(screenType);
                        }
                    }
                }
            }
        }
    }
}
