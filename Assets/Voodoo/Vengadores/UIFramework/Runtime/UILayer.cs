using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Vengadores.UIFramework.Utils;
using Vengadores.Utility.LogWrapper;

namespace Vengadores.UIFramework
{
    /// <summary>
    /// UILayer is responsible for opening/closing screens
    /// If layerType is popup, it will add a dark background and control it.
    /// When layerType is popup, screens are set as last sibling when they are opening.
    /// </summary>
    public class UILayer : MonoBehaviour
    {
        public event Action RequestUIInteractionBlock;
        public event Action RequestUIInteractionUnblock;

        private readonly Dictionary<Type, UIScreenBase> _screensByType = new Dictionary<Type, UIScreenBase>();
        private readonly Dictionary<Type, ScreenInfo> _screenInfosByType = new Dictionary<Type, ScreenInfo>();
        
        private PopupBackgroundBlocker _backgroundBlocker;
        
        private LayerInfo _layerInfo;
        private UIFrame _uiFrame;

        private IUIInstantiator Instantiator => UIInstantiator.Instance;
        
        internal void InitializeLayer(UIFrame parent, LayerInfo layerInfo)
        {
            _uiFrame = parent;
            _layerInfo = layerInfo;

            if (layerInfo.UseSafeArea)
            {
                var safeArea = gameObject.AddComponent<SafeArea>();
            }
        
            // Instantiate screen objects
            foreach (var screenInfo in layerInfo.Screens)
            {
                AddScreenInfo(screenInfo);
            }

            // Create dark background if layer type is popup
            if (_layerInfo.LayerType == LayerType.Popup)
            {
                CreateBackgroundBlocker();
            }
        }

        internal void AddScreenInfo(ScreenInfo screenInfo)
        {
            Type screenType;

            if (screenInfo.Prefab != null)
            {
                // ---------- 直连模式：预制体在包里 ----------
                var screen = screenInfo.Prefab.GetComponent<UIScreenBase>();
                if (screen == null)
                {
                    GameLog.LogError(
                        "UIFrame",
                        $"UIScreenBase component not found on {screenInfo.Prefab.name} in layer {_layerInfo.Name}.",
                        this);
                    return;
                }

                screenType = screen.GetType();
            }
            else if (screenInfo.UsesAddress || screenInfo.UsesCodeOnly)
            {
                // ---------- 按地址 / 纯代码：包里只留一个类型名，没有预制体 ----------
                screenType = ResolveScreenType(screenInfo.ScreenTypeName);
                if (screenType == null)
                {
                    GameLog.LogError(
                        "UIFrame",
                        $"层 {_layerInfo.Name} 里的屏幕按类型名解析不到：{screenInfo.ScreenTypeName}",
                        this);
                    return;
                }

                if (!typeof(UIScreenBase).IsAssignableFrom(screenType))
                {
                    GameLog.LogError(
                        "UIFrame",
                        $"层 {_layerInfo.Name} 里注册的类型不是 UIScreenBase：{screenInfo.ScreenTypeName}",
                        this);
                    return;
                }
            }
            else
            {
                GameLog.LogError(
                    "UIFrame",
                    $"层 {_layerInfo.Name} 里有一个既没有 Prefab 也没有 Address 的屏幕，已跳过。",
                    this);
                return;
            }

            // Make sure it is not already added
            if (_screensByType.ContainsKey(screenType) || _screenInfosByType.ContainsKey(screenType))
            {
                GameLog.LogError(
                    "UIFrame", 
                    $"Screen {screenType.Name} already added to the layer!",
                    this);
                return;
            }

            // Initial lookup dict entry
            _screensByType.Add(screenType, null);
            _screenInfosByType.Add(screenType, screenInfo);

            // 地址模式天然按需，初始化时不实例化
            if (screenInfo.UsesAddress) return;

            if (!screenInfo.LoadOnDemand)
            {
                // Instantiate screen（预制体模式 / 纯代码模式）
                CreateScreen(screenType);
            }
        }

        private static Type ResolveScreenType(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            var type = Type.GetType(typeName);
            if (type != null) return type;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType(typeName);
                if (type != null) return type;
            }

            return null;
        }

        internal bool RemoveScreenInfo(Type screenType)
        {
            var screen = GetScreen(screenType);
            if (screen != null)
            {
                var screenState = screen.GetState();
                if (screenState != ScreenState.Closed)
                {
                    GameLog.LogError(
                        "UIFrame", 
                        "Screen should be in closed state.", 
                        screen);
                    return false;
                }
                else
                {
                    // Destroy screen game object
                    Destroy(screen.gameObject);
                }
            }
            
            // Clear lookups
            _screensByType.Remove(screenType);
            _screenInfosByType.Remove(screenType);
            return true;
        }

        private UIScreenBase CreateScreen(Type screenType)
        {
            var screenInfo = GetScreenInfo(screenType);

            if (screenInfo != null && screenInfo.UsesCodeOnly)
            {
                return CreateScreenFromCode(screenType);
            }

            return CreateScreen(screenInfo.Prefab);
        }

        /// <summary>
        /// 纯代码屏幕：new 一个带 RectTransform 的空对象铺满整层，挂上屏幕组件，
        /// 再走和预制体完全一样的登记流程，所以生命周期、过渡、关闭请求都一致。
        /// 界面视觉由屏幕自己的 OnCreated 搭出来。
        /// </summary>
        private UIScreenBase CreateScreenFromCode(Type screenType)
        {
            var screenObject = new GameObject(screenType.Name, typeof(RectTransform));
            screenObject.transform.SetParent(transform, false);

            var rect = (RectTransform)screenObject.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            screenObject.AddComponent(screenType);

            return RegisterScreenObject(screenObject);
        }
        
        private UIScreenBase CreateScreen(Component prefab)
        {
            // Instantiate screen
            var screenObject = Instantiator.InstantiatePrefab(prefab.gameObject, transform);
            return RegisterScreenObject(screenObject);
        }

        /// <summary>
        /// 按地址异步实例化（预制体在分包 / CDN 上）。
        /// 加载完才回调，期间调用方应该显示 loading。
        /// </summary>
        private void CreateScreenAsync(Type screenType, Action<UIScreenBase> onCreated)
        {
            var screenInfo = GetScreenInfo(screenType);

            if (screenInfo == null)
            {
                GameLog.LogError("UIFrame", "Screen info not found: " + screenType, this);
                onCreated?.Invoke(null);
                return;
            }

            if (!screenInfo.UsesAddress)
            {
                onCreated?.Invoke(CreateScreen(screenType));
                return;
            }

            Instantiator.LoadPrefabAsync(screenInfo.Address, prefab =>
            {
                // 加载期间层可能已经被销毁
                if (this == null) return;

                if (prefab == null)
                {
                    GameLog.LogError("UIFrame", "按地址加载屏幕失败：" + screenInfo.Address, this);
                    onCreated?.Invoke(null);
                    return;
                }

                var screenObject = Instantiator.InstantiatePrefab(prefab, transform);
                onCreated?.Invoke(RegisterScreenObject(screenObject));
            });
        }

        /// <summary>实例化之后的统一登记流程（同步和异步共用）。</summary>
        private UIScreenBase RegisterScreenObject(GameObject screenObject)
        {
            var screen = screenObject.GetComponent<UIScreenBase>();
            if (screen == null)
            {
                GameLog.LogError("UIFrame", "实例化出来的对象上没有 UIScreenBase：" + screenObject.name, this);
                Destroy(screenObject);
                return null;
            }

            var screenType = screen.GetType();

            // If it is active, disable it
            if (screenObject.activeSelf)
            {
                screenObject.SetActive(false);
            }

            // Add to lookup dict
            _screensByType[screenType] = screen;

            // Register close request
            screen.CloseRequest += OnCloseRequestedByScreen;

            // Register to screen events
            screen.OnScreenEvent += _uiFrame.OnScreenEventInternal;

            // Trigger created callback
            _uiFrame.OnScreenEventInternal(UIFramework.OnScreenEvent.Created, screen);

            screen.InitScreen();

            return screen;
        }
        
        private void CreateBackgroundBlocker()
        {
            // Create game object
            var backgroundBlockerObject = new GameObject("BackgroundBlocker");
            _backgroundBlocker = backgroundBlockerObject.AddComponent<PopupBackgroundBlocker>();
            _backgroundBlocker.Init(transform, _layerInfo.BackgroundBlockerColor);
            
            // Register to bg click
            _backgroundBlocker.OnBackgroundBlockerClick += OnBackgroundBlockerClick;
            
            // Disable the game object
            backgroundBlockerObject.SetActive(false);
        }
        
        private void OnBackgroundBlockerClick()
        {
            var visibleScreens = GetVisibleScreens();
            if (visibleScreens.Count == 0) return;
            
            // Get the foremost screen by sibling index
            var foremostScreen = visibleScreens.Find(s => s.transform.GetSiblingIndex() == transform.childCount - 1);

            // Get screen info
            var screenInfo = GetScreenInfo(foremostScreen.GetType());
            if (screenInfo.CloseWithBgClick)
            {
                CloseScreen(foremostScreen.GetType());
            }
        }
        
        private void OnCloseRequestedByScreen(Type screenType)
        {
            // It is a shortcut method
            // In screen implementations, UI_Close call will close itself
            CloseScreen(screenType);
        }
        
        internal T OpenScreen<T>(IScreenProperties properties = null) where T : UIScreenBase
        {
            return OpenScreen(typeof(T), properties) as T;
        }
        
        internal UIScreenBase OpenScreen(Type screenType, IScreenProperties properties = null)
        {
            var screenInfo = GetScreenInfo(screenType);
            if (screenInfo == null)
            {
                GameLog.LogError(
                    "UIFrame", 
                    "Screen info not found: " + screenType,
                    this);
                return null;
            }
            
            var screen = GetScreen(screenType);
            if (screen == null)
            {
                // 走地址加载的屏幕还没落到场上，同步开不了，提示换异步接口
                if (screenInfo.UsesAddress)
                {
                    GameLog.LogError(
                        "UIFrame",
                        $"屏幕 {screenType.Name} 注册的是地址(Address)，需要异步加载。请改用 UIFrame.OpenAsync<{screenType.Name}>()",
                        this);
                    return null;
                }

                // Screen is not instantiated, instantiate now
                screen = CreateScreen(screenType);
            }

            if (screen == null) return null;

            if (screen.GetState() != ScreenState.Closed)
            {
                GameLog.LogError(
                    "UIFrame", 
                    "Screen is not in 'Closed' state, can not open: " + screenType,
                    screen);
                return screen;
            }
            
            // Request ui interaction block before opening the screen
            RequestUIInteractionBlock?.Invoke();
            
            if (_layerInfo.LayerType == LayerType.Popup)
            {
                screen.Open(properties, () =>
                {
                    // Unblock ui interactions
                    RequestUIInteractionUnblock?.Invoke();
                });
                
                // Show background blocker as last sibling
                ShowBackgroundBlocker();
                
                // Set screen as last sibling so the bg is behind it
                screen.transform.SetAsLastSibling();
            }
            else
            {
                // Open the panel
                screen.Open(properties, () =>
                {
                    // Unblock ui interactions
                    RequestUIInteractionUnblock?.Invoke();
                });
            }

            return screen;
        }

        /// <summary>
        /// 异步打开：屏幕若在分包里，会先加载再打开；已加载过则等同于 OpenScreen。
        /// onOpened 在开屏动画结束后回调（screens 为 null 表示加载或打开失败）。
        /// </summary>
        internal void OpenScreenAsync(Type screenType, IScreenProperties properties = null,
                                      Action<UIScreenBase> onOpened = null)
        {
            var screenInfo = GetScreenInfo(screenType);
            if (screenInfo == null)
            {
                GameLog.LogError("UIFrame", "Screen info not found: " + screenType, this);
                onOpened?.Invoke(null);
                return;
            }

            var screen = GetScreen(screenType);
            if (screen != null || !screenInfo.UsesAddress)
            {
                onOpened?.Invoke(OpenScreen(screenType, properties));
                return;
            }

            // 加载期间锁住交互，和正常开屏一致
            RequestUIInteractionBlock?.Invoke();

            CreateScreenAsync(screenType, created =>
            {
                RequestUIInteractionUnblock?.Invoke();

                if (created == null)
                {
                    onOpened?.Invoke(null);
                    return;
                }

                onOpened?.Invoke(OpenScreen(screenType, properties));
            });
        }

        internal void TryCloseScreen<T>() where T : UIScreenBase
        {
            TryCloseScreen(typeof(T));
        }

        internal void TryCloseScreen(Type screenType)
        {
            var screen = GetScreen(screenType);
            if (screen == null)
            {
                return;
            }

            if (screen.GetState() == ScreenState.Opened)
            {
                CloseScreen(screenType);   
            }
        }

        internal void CloseScreen<T>() where T : UIScreenBase
        {
            CloseScreen(typeof(T));
        }
        
        internal void CloseScreen(Type screenType)
        {
            var screen = GetScreen(screenType);

            if (screen == null)
            {
                GameLog.LogError(
                    "UIFrame", 
                    "Screen is not instantiated, can not close: " + screenType,
                    this);
                return;
            }
            
            if (screen.GetState() != ScreenState.Opened)
            {
                GameLog.LogError(
                    "UIFrame", 
                    "Screen is not in 'Opened' state, can not close: " + screenType,
                    screen);
                return;
            }
            
            // Request ui interaction block while closing the screen
            RequestUIInteractionBlock?.Invoke();
            
            if (_layerInfo.LayerType == LayerType.Popup)
            {
                screen.Close(() =>
                {
                    screen.transform.SetAsFirstSibling();
                    
                    // Unblock ui interactions
                    RequestUIInteractionUnblock?.Invoke();
                    
                    CheckDestroyOnClose(screenType);
                    
                    // Refresh bg visibility
                    RefreshBackgroundBlocker();
                });
            }
            else
            {
                screen.Close(() =>
                {
                    // Unblock ui interactions
                    RequestUIInteractionUnblock?.Invoke();
                    
                    CheckDestroyOnClose(screenType);
                });
            }
        }

        private void CheckDestroyOnClose(Type screenType)
        {
            // Get screen info and check destroy on close option
            var screenInfo = GetScreenInfo(screenType);
            if(!screenInfo.DestroyOnClose) return;
            
            // Get screen
            var screen = GetScreen(screenType);
            
            // Destroy screen game object
            Destroy(screen.gameObject);
            
            // Set lookup entry to null
            _screensByType[screenType] = null;
        }

        private ScreenInfo GetScreenInfo(Type screenType)
        {
            return _screenInfosByType.TryGetValue(screenType, out var screenInfo) ? screenInfo : null;
        }
        
        private void ShowBackgroundBlocker()
        {
            _backgroundBlocker.gameObject.SetActive(true);
            _backgroundBlocker.gameObject.transform.SetAsLastSibling();
        }

        private void RefreshBackgroundBlocker()
        {
            var visibleScreens = GetVisibleScreens();

            if (visibleScreens.Count == 0) 
            {
                _backgroundBlocker.gameObject.SetActive(false);
                return;
            }

            _backgroundBlocker.gameObject.SetActive(true);

            // 取 sibling index 最大的可见屏幕，也就是最上层那个
            UIScreenBase foremost = null;
            var maxIndex = int.MinValue;
            for (var i = 0; i < visibleScreens.Count; i++)
            {
                var candidate = visibleScreens[i];
                if (candidate == null) continue;

                var index = candidate.transform.GetSiblingIndex();
                if (index <= maxIndex) continue;

                maxIndex = index;
                foremost = candidate;
            }

            if (foremost == null) return;

            // 先把遮罩挪到末尾，排除它自身位置对索引计算的干扰；
            // 再插到 foremost 当前所在位置，foremost 会被顶到下一格，遮罩正好落在它正下方。
            // 这样反复开关弹窗结果都一样（幂等），不会像原来那样一格一格往下漂。
            var blocker = _backgroundBlocker.transform;
            blocker.SetAsLastSibling();
            blocker.SetSiblingIndex(foremost.transform.GetSiblingIndex());
        }

        private UIScreenBase GetScreen(Type screenType)
        {
            return _screensByType.TryGetValue(screenType, out var screen) ? screen : null;
        }
        
        internal UIScreenBase GetScreen<T>() where T : UIScreenBase
        {
            return GetScreen(typeof(T));
        }

        internal List<Type> GetAllScreenTypes()
        {
            return _screensByType.Keys.ToList();
        }
        
        internal LayerInfo GetLayerInfo()
        {
            return _layerInfo;
        }
        
        public List<UIScreenBase> GetVisibleScreens()
        {
            return _screensByType.Values.Where(screen => screen != null && screen.GetState() != ScreenState.Closed).ToList();
        }

        public bool IsAnyScreenVisible()
        {
            return GetVisibleScreens().Count > 0;
        }
        
        public List<UIScreenBase> GetAllScreens()
        {
            return _screensByType.Values.Where(screen => screen != null).ToList();
        }
    }
}