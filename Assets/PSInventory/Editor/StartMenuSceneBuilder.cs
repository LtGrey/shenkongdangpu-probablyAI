#if UNITY_EDITOR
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
    /// 用 Unity Editor API 重建开始菜单场景。
    /// 
    /// 为什么用脚本生成而不是手写 .unity YAML：
    /// 手写 YAML 的 Transform 父子指针极容易出错，Unity 打开时会刷
    /// "Restored Transform child parent pointer from NULL"，而且外部改写的文件
    /// 编辑器不会自动重载。交给 Editor API 生成，父子关系由 Unity 自己维护，
    /// 生成完直接就是编辑器内存里的正确场景，不用关掉重开。
    /// 
    /// 用法：菜单 Tools / 深空当铺 / 重建开始菜单场景
    /// </summary>
    public static class StartMenuSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/StartMenu.unity";
        private const string BgPath = "Assets/Art/UI/StartMenuBackground.png";

        private static readonly Color TitleColor = new Color32(226, 232, 240, 255);
        private static readonly Color SubColor = new Color32(144, 158, 178, 255);
        private static readonly Color AccentColor = new Color32(122, 196, 186, 255);
        private static readonly Color PanelColor = new Color32(26, 32, 44, 255);
        private static readonly Color BaseColor = new Color32(12, 16, 24, 255);
        private static readonly Color BtnNormal = new Color32(48, 62, 82, 255);

        [MenuItem("Tools/深空当铺/重建开始菜单场景")]
        public static void Build()
        {
            if (!EditorUtility.DisplayDialog(
                    "重建开始菜单场景",
                    "这会重新生成 StartMenu.unity，覆盖当前场景。\n场景里手动调过的位置会丢失。\n\n继续？",
                    "重建", "取消"))
                return;

            // 新空场景
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject root = new GameObject("[Start Menu]");
            var startMenu = root.AddComponent<PSInventory.UI.StartMenu>();

            // ── Canvas ──
            GameObject canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.layer = 5;
            canvasGo.transform.SetParent(root.transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1648, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // ── Base 底色 ──
            RectTransform baseRt = MakeStretch("Base", canvasGo.transform);
            AddImage(baseRt.gameObject, BaseColor, null, false);

            // ── Background 背景图 ──
            RectTransform bgRt = MakeStretch("Background", canvasGo.transform);
            Sprite bgSprite = AssetDatabase.LoadAssetAtPath<Sprite>(BgPath);
            if (bgSprite == null)
            {
                Debug.LogError("[StartMenuBuilder] 找不到背景图 Sprite: " + BgPath);
                return;
            }
            AddImage(bgRt.gameObject, Color.white, bgSprite, false);
            var fitter = bgRt.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = bgSprite.rect.width / bgSprite.rect.height;

            // ── Menu 整列容器：标题/副标题/按钮/页脚共用这一节点 ──
            // anchor 固定在右侧空区，pivot 居中；内部用局部坐标排。
            RectTransform menuRt = MakeRect("Menu", bgRt, new Vector2(0.909f, 0.5f),
                Vector2.zero, new Vector2(300, 640));
            TextMeshProUGUI title = MakeText("Title", menuRt, "深空当铺", 44, TitleColor,
                new Vector2(0, 270), new Vector2(300, 74), TextAlignmentOptions.Center);
            MakeText("Subtitle", menuRt, "D E E P   S P A C E   P A W N", 14, SubColor,
                new Vector2(0, 226), new Vector2(300, 34), TextAlignmentOptions.Center);

            var startBtn = MakeButton("Btn_Start", menuRt, "开始游戏", new Vector2(0, 187));
            var settingsBtn = MakeButton("Btn_Settings", menuRt, "设置", new Vector2(0, 105));
            var quitBtn = MakeButton("Btn_Quit", menuRt, "退出游戏", new Vector2(0, 23));
            MakeText("Footer", menuRt, "v0.1 · 货舱原型", 13, SubColor,
                new Vector2(0, -310), new Vector2(300, 30), TextAlignmentOptions.Center);

            // ── Settings 遮罩 ──
            RectTransform settingsRt = MakeStretch("Settings", canvasGo.transform);
            AddImage(settingsRt.gameObject, new Color(0, 0, 0, 0.78f), null, true);
            settingsRt.gameObject.SetActive(false);

            RectTransform panelRt = MakeRect("Panel", settingsRt, new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(480, 320));
            AddImage(panelRt.gameObject, PanelColor, null, true);

            MakeText("Title", panelRt, "设置", 30, TitleColor, new Vector2(0, 118),
                new Vector2(400, 50), TextAlignmentOptions.Center);
            MakeText("VolumeLabel", panelRt, "主音量", 18, TitleColor, new Vector2(-170, 48),
                new Vector2(120, 34), TextAlignmentOptions.Left);
            TextMeshProUGUI volReadout = MakeText("VolumeValue", panelRt, "80%", 18, AccentColor,
                new Vector2(170, 48), new Vector2(80, 34), TextAlignmentOptions.Right);

            // ── 音量滑条 ──
            RectTransform sliderRt = MakeRect("VolumeSlider", panelRt, new Vector2(0.5f, 0.5f),
                new Vector2(0, 20), new Vector2(340, 24));
            RectTransform sBg = MakeStretch("Background", sliderRt);
            AddImage(sBg.gameObject, BaseColor, null, false);
            RectTransform fillArea = MakeRect("Fill Area", sliderRt, Vector2.zero, Vector2.zero, new Vector2(-20, 0));
            SetAnchors(fillArea, new Vector2(0, 0.25f), new Vector2(1, 0.75f));
            RectTransform fill = MakeRect("Fill", fillArea, Vector2.zero, Vector2.zero, new Vector2(10, 0));
            fill.pivot = new Vector2(0, 0.5f);
            SetAnchors(fill, new Vector2(0, 0), new Vector2(0, 1));
            Image fillImg = AddImage(fill.gameObject, AccentColor, null, false);
            RectTransform handleArea = MakeStretch("Handle Slide Area", sliderRt);
            SetAnchors(handleArea, new Vector2(0, 0), new Vector2(1, 1));
            handleArea.sizeDelta = new Vector2(-20, 0);
            RectTransform handle = MakeRect("Handle", handleArea, new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(18, 26));
            Image handleImg = AddImage(handle.gameObject, TitleColor, null, true);
            Slider slider = sliderRt.gameObject.AddComponent<Slider>();
            slider.targetGraphic = handleImg;
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
            slider.value = 0.8f;
            var colors = slider.colors;
            colors.normalColor = BtnNormal;
            slider.colors = colors;

            // ── 全屏开关 ──
            RectTransform toggleRt = MakeRect("FullscreenToggle", panelRt, new Vector2(0.5f, 0.5f),
                new Vector2(-150, -45), new Vector2(200, 34));
            RectTransform box = MakeRect("Box", toggleRt, new Vector2(0, 0.5f),
                new Vector2(12, 0), new Vector2(24, 24));
            Image boxImg = AddImage(box.gameObject, BaseColor, null, true);
            RectTransform check = MakeStretch("Checkmark", box);
            check.sizeDelta = new Vector2(-8, -8);
            Image checkImg = AddImage(check.gameObject, AccentColor, null, false);
            MakeText("Label", toggleRt, "全屏", 18, TitleColor, new Vector2(38, 0),
                new Vector2(140, 34), TextAlignmentOptions.Left, new Vector2(0.5f, 0.5f));
            Toggle toggle = toggleRt.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = checkImg;
            toggle.isOn = true;

            // ── 返回按钮 ──
            var backBtn = MakeButton("Btn_Back", panelRt, "返回", new Vector2(0, -112), new Vector2(220, 48));

            // ── EventSystem ──
            GameObject es = new GameObject("EventSystem", typeof(EventSystem));
            es.transform.SetParent(root.transform, false);
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            // 若项目没装 InputSystem UI 模块，回退到 Standalone
            if (es.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>() == null)
                es.AddComponent<StandaloneInputModule>();

            // ── 填引用 ──
            var so = new SerializedObject(startMenu);
            so.FindProperty("startButton").objectReferenceValue = startBtn;
            so.FindProperty("settingsButton").objectReferenceValue = settingsBtn;
            so.FindProperty("quitButton").objectReferenceValue = quitBtn;
            so.FindProperty("settingsPanel").objectReferenceValue = settingsRt.gameObject;
            so.FindProperty("backButton").objectReferenceValue = backBtn;
            so.FindProperty("volumeSlider").objectReferenceValue = slider;
            so.FindProperty("volumeReadout").objectReferenceValue = volReadout;
            so.FindProperty("fullscreenToggle").objectReferenceValue = toggle;
            so.ApplyModifiedPropertiesWithoutUndo();

            // ── 保存 ──
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[StartMenuBuilder] 场景已重建并保存: " + ScenePath);
        }

        // ── 工具方法 ──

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

        private static void SetAnchors(RectTransform rt, Vector2 min, Vector2 max)
        {
            Vector2 pos = rt.anchoredPosition;
            Vector2 size = rt.sizeDelta;
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static Image AddImage(GameObject go, Color color, Sprite sprite, bool raycast)
        {
            var img = go.AddComponent<Image>();
            img.color = color;
            img.sprite = sprite;
            img.raycastTarget = raycast;
            return img;
        }

        private static TextMeshProUGUI MakeText(string name, Transform parent, string content,
            int size, Color color, Vector2 pos, Vector2 rect, TextAlignmentOptions align)
        {
            return MakeText(name, parent, content, size, color, pos, rect, align, new Vector2(0.5f, 0.5f));
        }

        private static TextMeshProUGUI MakeText(string name, Transform parent, string content,
            int size, Color color, Vector2 pos, Vector2 rect, TextAlignmentOptions align, Vector2 anchor)
        {
            var rt = MakeRect(name, parent, anchor, pos, rect);
            var txt = rt.gameObject.AddComponent<TextMeshProUGUI>();
            txt.text = content;
            txt.fontSize = size;
            txt.color = color;
            txt.alignment = align;
            txt.raycastTarget = false;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            txt.overflowMode = TextOverflowModes.Overflow;
            return txt;
        }

        private static Button MakeButton(string name, Transform parent, string label, Vector2 pos)
        {
            return MakeButton(name, parent, label, pos, new Vector2(220, 58));
        }

        private static Button MakeButton(string name, Transform parent, string label, Vector2 pos, Vector2 size)
        {
            var rt = MakeRect(name, parent, new Vector2(0.5f, 0.5f), pos, size);
            Image img = AddImage(rt.gameObject, Color.white, null, true);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = BtnNormal;
            colors.highlightedColor = new Color32(70, 92, 120, 255);
            colors.pressedColor = new Color32(36, 48, 64, 255);
            colors.selectedColor = BtnNormal;
            colors.fadeDuration = 0.08f;
            btn.colors = colors;

            RectTransform labRt = MakeStretch("Label", rt);
            MakeTextOn(labRt, label, 24, TitleColor, TextAlignmentOptions.Center);
            return btn;
        }

        private static TextMeshProUGUI MakeTextOn(RectTransform rt, string content, int size,
            Color color, TextAlignmentOptions align)
        {
            var txt = rt.gameObject.AddComponent<TextMeshProUGUI>();
            txt.text = content;
            txt.fontSize = size;
            txt.color = color;
            txt.alignment = align;
            txt.raycastTarget = false;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            txt.overflowMode = TextOverflowModes.Overflow;
            return txt;
        }
    }
}
#endif
