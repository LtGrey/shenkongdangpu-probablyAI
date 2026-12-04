using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Vengadores.Utility.LogWrapper;

namespace Vengadores.UIFramework
{
    public enum OnScreenEvent
    {
        Created,
        Opening,
        Opened,
        Closing,
        Closed,
        Destoryed,
        MAX
    }

    public enum UiLayers
    {
        Screens,
        Popups,
        Toasts,
    }

    /// <summary>
    /// This is the centralized access point for all things UI.
    /// All your calls should be directed at this.
    /// </summary>
    public class UIFrame : MonoBehaviour
    {
        /// <summary>全局唯一入口。原来由 Zenject 注入，现在改成单例。</summary>
        public static UIFrame Instance { get; private set; }

        public Canvas MainCanvas => _mainCanvas;
        public Camera UICamera => MainCanvas.worldCamera;
        public CanvasGroup CanvasGroup => _CanvasGroup;

        private Canvas _mainCanvas;

        private UISettings _uiSettings;

        // Lookup dictionaries
        private readonly Dictionary<string, UILayer> _layersByName = new Dictionary<string, UILayer>();
        private readonly Dictionary<ELayerId, UILayer> _layersById = new Dictionary<ELayerId, UILayer>();
        private readonly Dictionary<Type, UILayer> _layersByScreenType = new Dictionary<Type, UILayer>();

        private const int _maxScreenEvents = (int) OnScreenEvent.MAX;
        private Dictionary<Type, Action>[] _onSpecificScreenEvent = new Dictionary<Type, Action>[_maxScreenEvents];
        private Action<UIScreenBase>[] _onScreenEvent = new Action<UIScreenBase>[_maxScreenEvents];

        private int _screenBlockCount;

        private bool _isInitialized;

        readonly List<LayerInfo> m_Layers = new List<LayerInfo>();
        CanvasGroup _CanvasGroup;
        
        internal void Construct(UISettings uiSettings, Canvas canvas, CanvasGroup canvasGroup)
        {
            _uiSettings = uiSettings;
            _mainCanvas = canvas;
            _CanvasGroup = canvasGroup;
            Instance = this;
            CloneLayerInfos(_uiSettings.layers);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Initialize(Camera cam = null)
        {
            if (_isInitialized) return;

            for (int i = 0; i < (int) OnScreenEvent.MAX; i++)
            {
                _onSpecificScreenEvent[i] = new Dictionary<Type, Action>();
            }

            if (cam != null)
            {
                // For having the same scene view with the game view
                MainCanvas.worldCamera = cam;
                // Assigning a camera to the canvas changes sorting values, we have set them again
                MainCanvas.sortingOrder = _uiSettings.orderInLayer;
                MainCanvas.sortingLayerName = _uiSettings.sortingLayerName;
                MainCanvas.sortingLayerID = SortingLayer.NameToID(_uiSettings.sortingLayerName);
            }
            
            // Create layers, screens will be created by layers
            foreach (var layerInfo in m_Layers)
            {
                layerInfo.BackgroundBlockerColor = _uiSettings.backgroundBlockerColor;
                CreateLayer(layerInfo);
            }

            // Add screens to lookup dict
            foreach (var layer in GetAllLayers())
            {
                foreach (var screenType in layer.GetAllScreenTypes())
                {
                    _layersByScreenType.Add(screenType, layer);
                }
            }

            _isInitialized = true;
        }

        private UILayer CreateLayer(LayerInfo layerInfo)
        {
            // Create gameObject
            var layerObject = new GameObject(layerInfo.Name);

            // Add UILayer component
            var layer = UIInstantiator.Instance.InstantiateComponent<UILayer>(layerObject);
            // layerObject.AddComponent<UILayer>();

            // Add rect transform and set to full stretched
            var layerRT = layerObject.AddComponent<RectTransform>();
            layerRT.anchorMin = new Vector2(0, 0);
            layerRT.anchorMax = new Vector2(1, 1);

            // Move layer to UIFrame
            layerObject.transform.SetParent(transform, false);

            // Set rect transform size delta to ensure full stretched
            layerRT.sizeDelta = Vector3.zero;

            // Add to lookup dict
            _layersByName.Add(layerInfo.Name, layer);
            _layersById.Add(layerInfo.LayerId, layer);

            // Initialize layer, this will create the screens
            layer.InitializeLayer(this, layerInfo);

            // Register screen block requests
            layer.RequestUIInteractionBlock += RequestUIInteractionBlock;
            layer.RequestUIInteractionUnblock += RequestUIInteractionUnblock;
            return layer;
        }

        // 深空当铺：本工程 Active Input Handling 是 "Input System Package (New)"，
        // 该模式下 UnityEngine.Input 一读就抛 InvalidOperationException，而这段在
        // UNITY_EDITOR 下每帧都跑，会刷满异常。故加 ENABLE_LEGACY_INPUT_MANAGER 守卫，
        // 只有工程启用旧输入（Both / Old）时才编译进来。
        // 代价：新输入模式下 Esc 关弹窗失效，弹窗退化为「点背景 / 点关闭按钮」关闭。
        // 要恢复 Esc，见 README 末尾「新输入系统下的 Escape」一节。
        #if (UNITY_ANDROID || UNITY_EDITOR) && ENABLE_LEGACY_INPUT_MANAGER
        // Back button listener for android
        private void Update()
        {
            if (!_isInitialized)
                return;

            // KeyCode.Escape is back button on android
            if (!Input.GetKeyDown(KeyCode.Escape))
                return;

            // if it is not enabled, opening or closing animation is active
            if (_screenBlockCount> 0)
                return;

            // Get popup layers
            var popupLayers = _layersByName.Values.ToList()
                                           .Where(l => l.GetLayerInfo().LayerType == LayerType.Popup);

            // Reverse the list to get front layers first
            var sortedPopupLayers = popupLayers.ToList();
            sortedPopupLayers.Reverse();

            // Iterate all layers
            foreach (var uiLayer in sortedPopupLayers)
            {
                // Get visible popups
                var visiblePopups = uiLayer.GetVisibleScreens();

                // Discard the layer if no popup visible
                if (visiblePopups.Count <= 0)
                    continue;

                // Sort the list by sibling index
                visiblePopups.Sort((a, b) =>
                    b.transform.GetSiblingIndex().CompareTo(a.transform.GetSiblingIndex()));

                // Close the top most popup
                var popupTypeToClose = visiblePopups[0].GetType();
                var screenInfo = uiLayer.GetLayerInfo().Screens.ToList().Find(
                    li => li.Prefab != null && li.Prefab.GetType() == popupTypeToClose);

                if (screenInfo.CloseWithEscape)
                {
                    uiLayer.CloseScreen(popupTypeToClose);
                }

                return;
            }
        }
        #endif
        public UILayer AddLayer(string newLayerName, LayerType newLayerType, string beforeThisLayerName)
        {
            LayerInfo layerInfo = new LayerInfo
            {
                Name = newLayerName,
                LayerType = newLayerType,
                Screens = new List<ScreenInfo>()
            };

            layerInfo.BackgroundBlockerColor = _uiSettings.backgroundBlockerColor;
            var layerCreated = CreateLayer(layerInfo);

            var siblingLayer = GetLayerByName(beforeThisLayerName);
            if (siblingLayer != null)
            {
                layerCreated.transform.SetSiblingIndex(siblingLayer.transform.GetSiblingIndex());
            }

            return layerCreated;
        }

        public void AddScreenInfo(UILayer layer, ScreenInfo screenInfo)
        {
            if (layer != null)
            {
                layer.AddScreenInfo(screenInfo);
                _layersByScreenType.Add(screenInfo.Prefab.GetType(), layer);
            }
        }

        public void RemoveScreenInfo<T>()
        {
            RemoveScreenInfo(typeof(T));
        }

        public void RemoveScreenInfo(Type screenType)
        {
            var layer = GetLayerByScreenType(screenType);
            if (layer == null)
            {
                GameLog.LogError(
                    "UIFrame",
                    "Layer not found for the screen type of " + screenType.Name,
                    this);

                return;
            }

            if (layer.RemoveScreenInfo(screenType))
            {
                _layersByScreenType.Remove(screenType);
            }
        }

        public UILayer GetLayerByName(string layerName)
        {
            return _layersByName.TryGetValue(layerName, out var layer) ? layer : null;
        }
        
        public UILayer GetLayerById(ELayerId layerId)
        {
            return _layersById.TryGetValue(layerId, out var layer) ? layer : null;
        }

        public UILayer GetLayerByScreenType<T>()
        {
            return GetLayerByScreenType(typeof(T));
        }

        public UILayer GetLayerByScreenType(Type screenType)
        {
            return _layersByScreenType.TryGetValue(screenType, out var layer) ? layer : null;
        }

        public List<UILayer> GetAllLayers()
        {
            return _layersByName.Values.ToList();
        }

        public T GetScreen<T>() where T : UIScreenBase
        {
            var layer = GetLayerByScreenType<T>();
            return layer != null ? layer.GetScreen<T>() as T : null;
        }

        public T Open<T>(IScreenProperties properties = null) where T : UIScreenBase
        {
            var layer = GetLayerByScreenType<T>();
            if (layer == null)
            {
                Debug.LogAssertion($"You are trying to open the screen {typeof(T)} without register to a layer");
                return null;
            }
            return layer.OpenScreen<T>(properties);
        }

        public UIScreenBase Open(Type screenType, IScreenProperties properties = null)
        {
            return GetLayerByScreenType(screenType)?.OpenScreen(screenType, properties);
        }

        /// <summary>
        /// 异步打开。屏幕若注册在分包里（ScreenInfo.Address），会先下载/加载再打开，
        /// 已加载过则退化成同步打开。onOpened 在开屏动画结束后回调，失败时参数为 null。
        /// </summary>
        public void OpenAsync<T>(IScreenProperties properties = null, Action<T> onOpened = null)
            where T : UIScreenBase
        {
            var layer = GetLayerByScreenType<T>();
            if (layer == null)
            {
                Debug.LogAssertion($"You are trying to open the screen {typeof(T)} without register to a layer");
                onOpened?.Invoke(null);
                return;
            }

            layer.OpenScreenAsync(typeof(T), properties, screen => onOpened?.Invoke(screen as T));
        }

        public void Close<T>() where T : UIScreenBase
        {
            GetLayerByScreenType<T>()?.CloseScreen<T>();
        }

        public void Close(Type screenType)
        {
            var layer = GetLayerByScreenType(screenType);
            if (layer != null)
            {
                layer.CloseScreen(screenType);
            }
        }
        
        public void TryClose<T>() where T : UIScreenBase
        {
            TryClose(typeof(T));
        }
        
        public void TryClose(Type screenType)
        {
            var layer = GetLayerByScreenType(screenType);
            if (layer != null)
            {
                layer.TryCloseScreen(screenType);
            }
        }

        public bool IsInitialized()
        {
            return _isInitialized;
        }

        /// <summary>
        /// A screen is visible when it is opening, opened or closing
        /// </summary>
        public bool IsVisible<T>() where T : UIScreenBase
        {
            var screen = GetScreen<T>();
            return screen != null && screen.GetState() != ScreenState.Closed;
        }

        /// <summary>
        /// A screen is shown when it has completed opening transition
        /// </summary>
        public bool IsOpen<T>() where T : UIScreenBase
        {
            var screen = GetScreen<T>();
            return screen != null && screen.GetState() == ScreenState.Opened;
        }

        public void RequestUIInteractionBlock()
        {
            _screenBlockCount++;
        }

        public void RequestUIInteractionUnblock()
        {
            _screenBlockCount--;
            if (_screenBlockCount <= 0)
            {
                _screenBlockCount = 0;
            }
        }

        public bool IsInteractable()
        {
            return _screenBlockCount == 0;
        }

        internal void OnScreenEventInternal(OnScreenEvent ev, UIScreenBase screen)
        {
            var actionDict = _onSpecificScreenEvent[(int) ev];
            var t = screen.GetType();
            if (actionDict.ContainsKey(t))
            {
                actionDict[t]?.Invoke();
            }

            _onScreenEvent[(int) ev]?.Invoke(screen);
        }

        public void AddEventForAllScreens(OnScreenEvent ev, Action<UIScreenBase> cb)
        {
            _onScreenEvent[(int) ev] += cb;
        }

        public void RemoveEventForAllScreens(OnScreenEvent ev, Action<UIScreenBase> cb)
        {
            _onScreenEvent[(int) ev] -= cb;
        }

        public void AddEventForScreen<T>(OnScreenEvent ev, Action cb)
        {
            var actionDict = _onSpecificScreenEvent[(int) ev];
            var screen = typeof(T);
            if (!actionDict.ContainsKey(screen))
            {
                actionDict[screen] = cb;
            }
            else
            {
                actionDict[screen] += cb;
            }
        }

        public void RemoveEventForScreen<T>(OnScreenEvent ev, Action cb)
        {
            var actionDict = _onSpecificScreenEvent[(int) ev];
            var screen = typeof(T);
            if (actionDict.ContainsKey(screen))
            {
                actionDict[screen] -= cb;
            }
        }
        
        public void TryCloseAllScreens(ELayerId layerId)
        {
            var layer = GetLayerById(layerId);
            if (layer == null)
            {
                Debug.LogError($"Screen layer name {layerId} not found on UI system, review your settings");
                return;
            }
            
            foreach (var screen in layer.GetAllScreens())
            {
                TryClose(screen.GetType());
            }
        }

        void CloneLayerInfos(List<LayerInfo> screens)
        {
            foreach (var layerInfo in screens)
            {
                m_Layers.Add(Clone(layerInfo));
            }
        }

        public void AddLayerInfos(List<LayerInfo> screens)
        {
            foreach (var layerInfo in screens)
            {
                var existingLayerInfo = m_Layers.Find((e) => e.LayerId == layerInfo.LayerId);
                if (existingLayerInfo == null)
                {
                    Debug.LogError($"Screen layer name {layerInfo.Name} not found on UI system, review your settings");
                    continue;
                }

                foreach (var screenInfo in layerInfo.Screens)
                {
                    existingLayerInfo.Screens.Add(screenInfo);
                }
            }
        }

        private LayerInfo Clone(LayerInfo layerInfo)
        {
            var result = new LayerInfo
            {
                Name = layerInfo.Name,
                LayerId = layerInfo.LayerId,
                LayerType = layerInfo.LayerType,
                UseSafeArea = layerInfo.UseSafeArea,
                BackgroundBlockerColor = layerInfo.BackgroundBlockerColor,
                Screens = new List<ScreenInfo>(layerInfo.Screens),
            };

            return result;
        }

        
    }
}
