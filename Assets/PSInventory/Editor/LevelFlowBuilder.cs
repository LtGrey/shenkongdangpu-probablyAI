#if UNITY_EDITOR
using System.Collections.Generic;
using PSInventory.Core;
using PSInventory.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PSInventory.Editor
{
    /// <summary>
    /// 一键搭好"开始页 → 选关 → 关卡"这条流程：
    ///   ① Resources/LevelCatalog.asset        关卡表（选关界面的数据源）
    ///   ② Assets/Scenes/LevelSelect.unity      选关场景（读表动态生成关卡按钮）
    ///   ③ Assets/Scenes/HydroponicScene.unity  独立水培场景（挂 UIBootstrap + 水培预设背包）
    ///   ④ Build Settings 登记上面两个场景
    ///   ⑤ StartMenu 的 gameSceneName 改成 LevelSelect
    ///
    /// 为什么用 Editor API 而不是手写 YAML：手写 .unity 的 Transform 父子指针极容易出错，
    /// Unity 打开会刷 "Restored Transform child parent pointer from NULL"，且外部改写的文件
    /// 编辑器不自动重载。交给 API 生成，父子关系由 Unity 自己维护。
    /// </summary>
    public static class LevelFlowBuilder
    {
        private const string LevelScenePath = "Assets/Scenes/LevelSelect.unity";
        private const string HydroScenePath = "Assets/Scenes/HydroponicScene.unity";
        private const string MenuScenePath = "Assets/Scenes/StartMenu.unity";
        private const string CatalogAssetPath = "Assets/PSInventory/Resources/LevelCatalog.asset";
        private const string CargoPrefabPath = "Assets/PSInventory/Prefabs/CargoScreen.prefab";

        private static readonly Color BaseColor = new Color32(12, 16, 24, 255);
        private static readonly Color TitleColor = new Color32(226, 232, 240, 255);
        private static readonly Color SubColor = new Color32(144, 158, 178, 255);
        private static readonly Color BtnNormal = new Color32(48, 62, 82, 255);

        [MenuItem("Tools/深空当铺/搭建关卡选择流程")]
        public static void BuildAll()
        {
            if (!EditorUtility.DisplayDialog(
                    "搭建关卡选择流程",
                    "会做这几件事：\n" +
                    "· 生成/覆盖 Resources/LevelCatalog.asset\n" +
                    "· 新建 LevelSelect.unity（选关场景）\n" +
                    "· 新建 HydroponicScene.unity（独立水培场景）\n" +
                    "· 把两个场景加进 Build Settings\n" +
                    "· 开始页的「开始游戏」改为进入选关\n\n" +
                    "继续？", "搭建", "取消"))
                return;

            BuildCatalog();
            BuildSelectScene();
            BuildHydroScene();
            RegisterBuildSettings();
            PatchStartMenu();

            AssetDatabase.SaveAssets();
            Debug.Log("[LevelFlow] 关卡选择流程搭建完成：开始页 → 选关 → 水培关。");
        }

        // ── ① 关卡表资产 ──

        private static void BuildCatalog()
        {
            var asset = AssetDatabase.LoadAssetAtPath<LevelCatalog>(CatalogAssetPath);
            var seed = LevelCatalogSeed.Build();

            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<LevelCatalog>();
                AssetDatabase.CreateAsset(asset, CatalogAssetPath);
            }
            else
            {
                Undo.RecordObject(asset, "重建关卡表");
            }

            asset.levels = seed;
            EditorUtility.SetDirty(asset);
            Debug.Log("[LevelFlow] 关卡表已生成：" + CatalogAssetPath + "（" + seed.Count + " 关）");
        }

        // ── ② 选关场景 ──

        private static void BuildSelectScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject root = new GameObject("[Level Select]");
            var controller = root.AddComponent<LevelSelectController>();

            GameObject canvasGo = NewCanvas(root.transform);

            // 底色
            RectTransform baseRt = MakeStretch("Base", canvasGo.transform);
            AddImage(baseRt.gameObject, BaseColor, false);

            // 标题
            RectTransform titleRt = MakeRect("Title", canvasGo.transform, new Vector2(0.5f, 0.86f),
                Vector2.zero, new Vector2(600, 80));
            TextMeshProUGUI title = MakeText(titleRt.gameObject, "选择关卡", 48, TitleColor,
                TextAlignmentOptions.Center);

            // 关卡按钮容器：控制器按序号算 Y 坐标排按钮，不需要 LayoutGroup 组件。
            RectTransform listRt = MakeRect("ButtonContainer", canvasGo.transform, new Vector2(0.5f, 0.5f),
                new Vector2(0, -20), new Vector2(420, 420));

            // 表为空时的提示
            RectTransform hintRt = MakeRect("EmptyHint", canvasGo.transform, new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(500, 60));
            TextMeshProUGUI hint = MakeText(hintRt.gameObject, "关卡表是空的 —— 用 Tools/深空当铺 生成关卡表", 20,
                SubColor, TextAlignmentOptions.Center);
            hintRt.gameObject.SetActive(false);

            // 返回按钮
            Button backBtn = MakeButton("BackButton", canvasGo.transform, "返回开始页",
                new Vector2(0, -300), new Vector2(240, 56));

            // EventSystem
            NewEventSystem(root.transform);

            // 填控制器引用
            var so = new SerializedObject(controller);
            so.FindProperty("buttonContainer").objectReferenceValue = listRt;
            so.FindProperty("backButton").objectReferenceValue = backBtn;
            so.FindProperty("emptyHint").objectReferenceValue = hintRt.gameObject;
            so.FindProperty("titleText").objectReferenceValue = title;
            so.FindProperty("menuSceneName").stringValue = "StartMenu";
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, LevelScenePath);
            Debug.Log("[LevelFlow] 选关场景已生成：" + LevelScenePath);
        }

        // ── ③ 独立水培场景 ──
        // 场景本身只放 UIBootstrap，它运行时实例化 CargoScreen.prefab。
        // 那个 prefab 已经挂了 HydroponicPreset（上一步做的），所以进去就是整套水培货物。

        private static void BuildHydroScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 相机：uGUI ScreenSpaceOverlay 不需要相机也能画，但留一个防止别的系统报错
            GameObject camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.position = new Vector3(0, 0, -10);
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 5;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color32(12, 16, 24, 255);

            // UI 节点：挂 UIBootstrap，引用 CargoScreen prefab
            GameObject uiGo = new GameObject("[UI]");
            var bootstrap = uiGo.AddComponent<UIBootstrap>();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CargoPrefabPath);
            if (prefab == null)
            {
                Debug.LogError("[LevelFlow] 找不到 CargoScreen.prefab，水培场景打不开背包：" + CargoPrefabPath);
            }
            else
            {
                var so = new SerializedObject(bootstrap);
                so.FindProperty("cargoScreenPrefab").objectReferenceValue = prefab;
                so.FindProperty("referenceResolution").vector2Value = new Vector2(960, 540);
                so.FindProperty("openOnStart").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            EditorSceneManager.SaveScene(scene, HydroScenePath);
            Debug.Log("[LevelFlow] 水培场景已生成：" + HydroScenePath);
        }

        // ── ④ Build Settings ──

        private static void RegisterBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);

            // 已有的不动，只补缺的。顺序：StartMenu(0) → LevelSelect → HydroponicScene → SampleScene
            AddScene(scenes, MenuScenePath, 0);
            AddScene(scenes, LevelScenePath, 1);
            AddScene(scenes, HydroScenePath, 2);
            AddScene(scenes, "Assets/Scenes/SampleScene.unity", 3);

            EditorBuildSettings.scenes = scenes.ToArray();
            Debug.Log("[LevelFlow] Build Settings 已登记 " + scenes.Count + " 个场景。");
        }

        private static void AddScene(List<EditorBuildSettingsScene> scenes, string path, int order)
        {
            for (int i = 0; i < scenes.Count; i++)
                if (scenes[i].path == path) { scenes[i].enabled = true; return; }

            // 没登记过的插到指定位置（超出就追加）
            int at = order < scenes.Count ? order : scenes.Count;
            scenes.Insert(at, new EditorBuildSettingsScene(path, true));
        }

        // ── ⑤ 改开始页的目标场景 ──

        private static void PatchStartMenu()
        {
            Scene scene = EditorSceneManager.OpenScene(MenuScenePath, OpenSceneMode.Single);
            StartMenu[] menus = Object.FindObjectsByType<StartMenu>(FindObjectsSortMode.None);
            if (menus.Length == 0)
            {
                Debug.LogWarning("[LevelFlow] StartMenu 场景里没找到 StartMenu 组件，" +
                                 "「开始游戏」仍指向原场景。请手动把 gameSceneName 改成 LevelSelect。");
                return;
            }
            for (int i = 0; i < menus.Length; i++)
            {
                Undo.RecordObject(menus[i], "改开始游戏目标场景");
                var so = new SerializedObject(menus[i]);
                so.FindProperty("gameSceneName").stringValue = "LevelSelect";
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(menus[i]);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[LevelFlow] 开始页的 gameSceneName 已改为 LevelSelect（" + menus.Length + " 处）。");
        }

        // ── 工具 ──

        private static GameObject NewCanvas(Transform parent)
        {
            GameObject go = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1648, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            return go;
        }

        private static void NewEventSystem(Transform parent)
        {
            GameObject es = new GameObject("EventSystem", typeof(EventSystem));
            es.transform.SetParent(parent, false);
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }

        private static RectTransform MakeStretch(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        private static RectTransform MakeRect(string name, Transform parent, Vector2 anchor,
            Vector2 anchoredPos, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            rt.pivot = new Vector2(0.5f, 0.5f);
            return rt;
        }

        private static Image AddImage(GameObject go, Color color, bool raycast)
        {
            var img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        private static TextMeshProUGUI MakeText(GameObject go, string content, int size, Color color,
            TextAlignmentOptions align)
        {
            var txt = go.AddComponent<TextMeshProUGUI>();
            txt.text = content;
            txt.fontSize = size;
            txt.color = color;
            txt.alignment = align;
            txt.raycastTarget = false;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            txt.overflowMode = TextOverflowModes.Overflow;
            return txt;
        }

        private static Button MakeButton(string name, Transform parent, string label, Vector2 pos, Vector2 size)
        {
            var rt = MakeRect(name, parent, new Vector2(0.5f, 0.5f), pos, size);
            Image img = AddImage(rt.gameObject, BtnNormal, true);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.highlightedColor = new Color32(70, 92, 120, 255);
            colors.pressedColor = new Color32(36, 48, 64, 255);
            colors.fadeDuration = 0.08f;
            btn.colors = colors;
            MakeText(rt.gameObject, label, 24, TitleColor, TextAlignmentOptions.Center);
            return btn;
        }
    }
}
#endif
