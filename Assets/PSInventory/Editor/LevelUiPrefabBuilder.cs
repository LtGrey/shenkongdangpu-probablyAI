#if UNITY_EDITOR
using PSInventory.Core;
using PSInventory.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace PSInventory.Editor
{
    /// <summary>
    /// 关卡顶栏的预制体工具，两个入口：
    ///
    ///   ① <b>搭建关卡 UI 预制体</b> —— 整份重建（出厂布局，覆盖手调位置）。
    ///      产出 <c>Resources/LevelUI/LevelHud.prefab</c>：关卡名 + 目标行 + 返回选关 + 下一个周期。
    ///   ② <b>把「下一个周期」加进关卡顶栏预制体</b> —— 只追加一个子节点，其他节点一根不动。
    ///      给"顶栏已经调好了、只差这颗按钮"的情况用。
    ///
    /// ── 层级：节点管布局，子节点管视觉 ──
    /// 容器本身不挂 Image，它只负责锚点、尺寸和逻辑：
    ///   LevelHud                  纯 RectTransform + LevelHud
    ///   ├ Background              Image（底色，raycast 关）
    ///   ├ Title / Goal            TMP
    ///   ├ BackButton              Button → Background(Image) + Label(TMP)
    ///   └ CycleButton             Button → Background(Image) + Label(TMP)
    ///
    /// ── 为什么按钮长在顶栏里，而不是自己一颗 ──
    /// 它和「返回选关」是同一排的操作，锚点又都贴着屏幕右上角；挂在顶栏上就只有一个
    /// 位置来源（顶栏右端），挪顶栏时按钮自动跟着走。代价是顶栏隐藏时按钮一起隐藏 ——
    /// 没有关卡时"推进一个周期"本来也没有意义。
    ///
    /// ── 为什么用 Editor API 而不是手写 .prefab YAML ──
    /// 同 LevelFlowBuilder：手写 YAML 的 RectTransform 父子指针、fileID 极易出错，
    /// 且编辑器不会自动重载外部改写的资产。
    /// </summary>
    public static class LevelUiPrefabBuilder
    {
        private const string PrefabDir = "Assets/PSInventory/Resources/LevelUI";
        private const string HudPrefabPath = PrefabDir + "/LevelHud.prefab";

        /// <summary>旧版独立按钮资产。按钮并进顶栏后它就没用了，重建时顺手清掉。</summary>
        private const string LegacyCyclePrefabPath = PrefabDir + "/CycleButton.prefab";

        // ── 出厂布局：和 LevelHud / CycleButton 代码兜底里的常量是同一组数 ──
        private const int HudHeight = 40;
        private const float MarginX = 8f;
        private const float MarginY = 8f;
        private const float CycleReserve = 174f;
        private const int BackButtonWidth = 88;
        private const int BackButtonHeight = 24;
        private const float BackGap = 6f;

        private const int CycleWidth = 158;
        private const int CycleHeight = 24;

        /// <summary>
        /// 按钮右端相对顶栏右端的偏移：顶栏在屏幕右边留了 174（CycleReserve），
        /// 按钮自己只要 8 的边距，差值就是它挂在顶栏右侧的横坐标。
        /// </summary>
        private const float CycleOffsetFromHud = CycleReserve - MarginX;

        private const string CycleNodeName = "CycleButton";

        // ─────────── ① 整份重建 ───────────

        [MenuItem("Tools/深空当铺/搭建关卡 UI 预制体")]
        public static void BuildAll()
        {
            if (!EditorUtility.DisplayDialog(
                    "搭建关卡 UI 预制体",
                    "会重建这个资产：\n" +
                    "· " + HudPrefabPath + "\n" +
                    "   （关卡名 + 目标行 + 返回选关 + 下一个周期）\n\n" +
                    "已经手调过的位置会被出厂布局覆盖。\n" +
                    "只想补一颗按钮、不想动现有布局 → 用另一个菜单「把「下一个周期」加进关卡顶栏预制体」。",
                    "重建", "取消"))
                return;

            EnsureFolder();
            BuildLevelHud();

            RemoveLegacyCyclePrefab();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[LevelUI] prefab 已生成：" + HudPrefabPath);
        }

        private static void BuildLevelHud()
        {
            // 根：纯布局节点，不带 Image
            var root = new GameObject("LevelHud", typeof(RectTransform));
            var rt = (RectTransform)root.transform;

            // 通栏：从屏幕左缘横过来。右边不再给周期按钮留位（那颗已下线），直接收到边距。
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.offsetMin = new Vector2(MarginX, -(MarginY + HudHeight));
            rt.offsetMax = new Vector2(-MarginX, -MarginY);

            Image bg = MakeBackground(root.transform, UISettings.panelBackground, false);

            TextMeshProUGUI title = MakeLine(root.transform, "Title", 3f, true, "关卡名");
            TextMeshProUGUI goal = MakeLine(root.transform, "Goal", 21f, false, "目标");

            // 标题的 CanvasGroup 在 prefab 里就挂好：淡出走 alpha，不动 text.color
            var titleGroup = title.gameObject.AddComponent<CanvasGroup>();

            Button back = BuildBackButton(root.transform);

            // 「下一个周期」已按需求下线（2026-12-02）：机器是每帧按秒自己攒进度的
            // （InventoryPanel.Update → MachineRunner.Tick），玩家不需要手动快进一天，
            // 顶栏上多这一颗反而误导。
            // 想加回来 → 菜单「Tools/深空当铺/把「下一个周期」加进关卡顶栏预制体」，那条路没动。
            // AppendCycleButtonNode(root.transform);

            var hud = root.AddComponent<LevelHud>();
            var so = new SerializedObject(hud);
            so.FindProperty("titleLabel").objectReferenceValue = title;
            so.FindProperty("goalLabel").objectReferenceValue = goal;
            so.FindProperty("titleGroup").objectReferenceValue = titleGroup;
            so.FindProperty("background").objectReferenceValue = bg;
            so.FindProperty("backButton").objectReferenceValue = back;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, HudPrefabPath);
            Object.DestroyImmediate(root);
        }

        // ─────────── ② 只追加「下一个周期」───────────

        /// <summary>
        /// 往**现有**的 LevelHud.prefab 里追加一颗「下一个周期」。
        ///
        /// 走 <c>LoadPrefabContents</c>：拿一份可编辑的临时副本，只往里加节点，
        /// 其余节点的锚点、颜色、文字一个字节都不碰，最后整体写回。
        /// 已经有一颗了就什么都不做 —— 这个菜单可以放心连点。
        /// </summary>
        [MenuItem("Tools/深空当铺/把「下一个周期」加进关卡顶栏预制体")]
        public static void AppendCycleButtonToHud()
        {
            if (!AssetDatabase.LoadAssetAtPath<GameObject>(HudPrefabPath))
            {
                EditorUtility.DisplayDialog("找不到顶栏预制体",
                    "还没有 " + HudPrefabPath + "\n先点「搭建关卡 UI 预制体」。", "好");
                return;
            }

            GameObject contents = PrefabUtility.LoadPrefabContents(HudPrefabPath);
            if (contents == null)
            {
                EditorUtility.DisplayDialog("打开预制体失败", HudPrefabPath, "好");
                return;
            }

            try
            {
                if (contents.transform.Find(CycleNodeName) != null)
                {
                    EditorUtility.DisplayDialog("已经有了",
                        "顶栏里已经有一颗 " + CycleNodeName + "，不用再加。", "好");
                    return;
                }

                Undo.RegisterFullObjectHierarchyUndo(contents, "追加下一个周期按钮");
                Button button = AppendCycleButtonNode(contents.transform);

                PrefabUtility.SaveAsPrefabAsset(contents, HudPrefabPath);
                Debug.Log("[LevelUI] 已把「下一个周期」加进顶栏预制体：" + HudPrefabPath, button);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        /// <summary>建那颗按钮（节点 + Background + Label + CycleButton 组件），返回 Button。</summary>
        private static Button AppendCycleButtonNode(Transform parent)
        {
            var go = new GameObject(CycleNodeName, typeof(RectTransform), typeof(Button));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);

            // 锚在顶栏右端外侧：右端对齐屏幕右边距，顶对齐顶栏上沿
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(CycleWidth, CycleHeight);
            rt.anchoredPosition = new Vector2(CycleOffsetFromHud, 0f);

            Image bg = MakeBackground(go.transform, UISettings.titleBarBackground, true);

            Button button = go.GetComponent<Button>();
            button.targetGraphic = bg;
            ApplyPixelButtonColors(button);

            TMP_Text text = MakeButtonLabel(go.transform, "第 1 天 → 下一个周期");

            var cycle = go.AddComponent<CycleButton>();
            var so = new SerializedObject(cycle);
            so.FindProperty("background").objectReferenceValue = bg;
            so.FindProperty("label").objectReferenceValue = text;
            so.ApplyModifiedPropertiesWithoutUndo();

            return button;
        }

        // ─────────── 零件 ───────────

        /// <summary>一块铺满父节点的纯色底。容器不加它，视觉才和布局分开。</summary>
        private static Image MakeBackground(Transform parent, Color color, bool raycast)
        {
            var go = new GameObject("Background", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        /// <summary>一行字：上沿对齐、左对齐，纵向位置由 top 决定。</summary>
        private static TextMeshProUGUI MakeLine(Transform parent, string name, float top, bool bold, string placeholder)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(6f, 0f);
            rt.offsetMax = new Vector2(-6f, 0f);
            rt.sizeDelta = new Vector2(-12f, 16f);
            rt.anchoredPosition = new Vector2(0f, -top);

            var text = go.AddComponent<TextMeshProUGUI>();
            text.alignment = TextAlignmentOptions.Left;
            text.fontSize = bold ? 12f : 11f;
            text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            text.color = UISettings.textColor;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;

            // 占位文字：prefab 里能看见一块东西、方便对位置。运行时 Refresh 会覆盖它。
            // 字体故意不设：中文 SDF 是运行时 CreateFontAsset 出来的对象，序列化不进 prefab，
            // 由 LevelHud.AttachPrefabInstance 统一贴。
            text.text = placeholder;

            return text;
        }

        /// <summary>「返回选关」：节点只挂 Button，背景和文字都是子节点。</summary>
        private static Button BuildBackButton(Transform parent)
        {
            var go = new GameObject("BackButton", typeof(RectTransform), typeof(Button));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(BackButtonWidth, BackButtonHeight);
            rt.anchoredPosition = new Vector2(-BackGap, -2f);

            Image bg = MakeBackground(go.transform, UISettings.titleBarBackground, true);

            Button button = go.GetComponent<Button>();
            button.targetGraphic = bg;
            ApplyPixelButtonColors(button);

            MakeButtonLabel(go.transform, "返回选关");

            return button;
        }

        /// <summary>按钮上的字：铺满、居中、不接射线。</summary>
        private static TMP_Text MakeButtonLabel(Transform parent, string content)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4f, 0f);
            rt.offsetMax = new Vector2(-4f, 0f);

            var text = go.AddComponent<TextMeshProUGUI>();
            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = 12f;
            text.color = UISettings.textColor;
            text.raycastTarget = false;   // 点击要落到按钮上
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.text = content;

            return text;
        }

        /// <summary>像素 UI 的悬停/按下反馈：整体透明度，不引贴图（和运行时一致）。</summary>
        private static void ApplyPixelButtonColors(Button button)
        {
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.82f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.62f);
            colors.selectedColor = Color.white;
            colors.fadeDuration = 0.06f;
            button.colors = colors;
        }

        /// <summary>旧版的独立按钮资产，重建时清掉（按钮已经并进顶栏）。</summary>
        private static void RemoveLegacyCyclePrefab()
        {
            if (!AssetDatabase.LoadAssetAtPath<GameObject>(LegacyCyclePrefabPath)) return;
            AssetDatabase.DeleteAsset(LegacyCyclePrefabPath);
            Debug.Log("[LevelUI] 已删除旧版独立按钮：" + LegacyCyclePrefabPath +
                      "（按钮并进顶栏预制体）。");
        }

        private static void EnsureFolder()
        {
            if (AssetDatabase.IsValidFolder(PrefabDir)) return;
            if (!AssetDatabase.IsValidFolder("Assets/PSInventory/Resources"))
                AssetDatabase.CreateFolder("Assets/PSInventory", "Resources");
            AssetDatabase.CreateFolder("Assets/PSInventory/Resources", "LevelUI");
        }
    }
}
#endif
