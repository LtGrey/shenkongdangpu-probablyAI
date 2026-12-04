using PSInventory.Core;
using PSInventory.UI;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// InventoryWindow 的 Inspector —— 一个窗口的「全部可调项」都在这一块里。
    ///
    /// 默认 Inspector 就是一排裸字段（title / canMove / skeletonOnly / kind / gridWidth /
    /// gridHeight / autoSize / initialItems），改格数的时候看不出窗口会变成多大，
    /// 也分不清哪些是样子、哪些是内容。这里按「样子 / 格子 / 位置与尺寸 / 内容」分组，
    /// 把算出来的像素尺寸直接显示出来 —— 改一个数字就能看到框变成多大。
    ///
    /// 同时它接管了 UIBase 的布局段（位置、尺寸、保存）：这两个组件永远挂在同一个节点上，
    /// 分成两块面板改完还要跑到另一块去点保存，纯属给自己找事。
    /// 具体实现在 UIBaseEditor.DrawLayoutFields，两个面板调同一份，不会分叉。
    ///
    /// 用 SerializedObject 而不是直接改字段：
    ///  · 自动处理 Undo（Ctrl+Z 能撤）；
    ///  · 自动记成 prefab 覆盖（Inspector 里那个 + 号），不会悄悄改坏 prefab；
    ///  · 多选时能一起改。
    /// </summary>
    [CustomEditor(typeof(InventoryWindow))]
    public class InventoryWindowEditor : UnityEditor.Editor
    {
        private static readonly int WindowPadding = 4;

        public override void OnInspectorGUI()
        {
            var win = (InventoryWindow)target;
            var so = serializedObject;

            so.Update();

            var titleProp = so.FindProperty("title");
            var canMoveProp = so.FindProperty("canMove");
            var skeletonProp = so.FindProperty("skeletonOnly");
            var kindProp = so.FindProperty("kind");
            var wProp = so.FindProperty("gridWidth");
            var hProp = so.FindProperty("gridHeight");
            var autoProp = so.FindProperty("autoSize");
            var itemsProp = so.FindProperty("initialItems");

            // ─────────── 样子 ───────────
            EditorGUILayout.LabelField("样子", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(titleProp, new GUIContent("标题"));
            EditorGUILayout.PropertyField(canMoveProp, new GUIContent("可拖动"));
            EditorGUILayout.PropertyField(skeletonProp, new GUIContent("骨架模式"));

            if (skeletonProp.boolValue)
            {
                EditorGUILayout.HelpBox(
                    "只画格子：不画标题栏、不画物品。搭布局时开着，物品不会挡住格线。\n" +
                    "数据不受影响（物品照样占格），只是不渲染。", MessageType.Info);
            }

            EditorGUILayout.Space(4);

            // ─────────── 格子 ───────────
            EditorGUILayout.LabelField("格子", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(kindProp, new GUIContent("容器类型"));

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(wProp, new GUIContent("宽（格）"));
            EditorGUILayout.PropertyField(hProp, new GUIContent("高（格）"));
            if (EditorGUI.EndChangeCheck())
            {
                // 格数不能是 0 或负数，否则容器尺寸算出来是 0、格线一根都排不出来
                if (wProp.intValue < 1) wProp.intValue = 1;
                if (hProp.intValue < 1) hProp.intValue = 1;
            }

            EditorGUILayout.PropertyField(autoProp, new GUIContent("尺寸跟随格子"));

            // 算出来的像素尺寸。格宽直接从 Resources 里那份 UISettings 读，
            // 不依赖 UISettings.current（编辑态下 Bootstrap 不一定跑过）。
            // 窗口尺寸走 PreviewSizeFor，跟运行时是同一套算法，不再手抄一遍。
            int cell = ResolveCellSize();
            int titleH = skeletonProp.boolValue ? 0 : ResolveTitleHeight();
            int innerW = wProp.intValue * cell;
            int innerH = hProp.intValue * cell;
            Vector2 outer = win.PreviewSizeFor(cell);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("算出来", EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField("格子区", innerW + " × " + innerH + " px");
                EditorGUILayout.LabelField("窗口", outer.x.ToString("0") + " × " + outer.y.ToString("0") + " px");
                EditorGUILayout.LabelField("构成",
                    wProp.intValue + "×" + hProp.intValue + " 格 × " + cell + "px" +
                    " + 内边距 " + WindowPadding + "×2" +
                    (titleH > 0 ? " + 标题栏 " + titleH : "（无标题栏）"));
            }

            if (!autoProp.boolValue)
            {
                if (GUILayout.Button("按格子重算窗口尺寸（" + outer.x.ToString("0") + " × " + outer.y.ToString("0") + "）"))
                {
                    Undo.RecordObject(win.transform, "按格子重算尺寸");
                    win.FitSizeToGrid();
                    EditorUtility.SetDirty(win.transform);
                }
            }

            so.ApplyModifiedProperties();

            EditorGUILayout.Space(4);

            // ─────────── 位置与尺寸（UIBase 那一段）───────────
            var ui = win.GetComponent<UIBase>();
            if (ui != null)
            {
                UIBaseEditor.DrawLayoutFields(ui);
                EditorGUILayout.Space(4);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "这个节点没有 UIBase，位置和「保存到 Prefab」用不了。\n" +
                    "要调位置并回写 prefab，给它加一个 UIBase 组件。", MessageType.None);
            }

            // ─────────── 内容 ───────────
            EditorGUILayout.LabelField("内容", EditorStyles.boldLabel);

            var idProp = so.FindProperty("containerId");
            EditorGUILayout.PropertyField(idProp, new GUIContent("容器标识"));

            // 这一扇窗的内容到底从哪来：能当场说清就别让人猜。
            // 面板本身不持有 preset 引用（那在总装 InventoryPanel 上），只能顺着父级找一次。
            DrawPresetSource(win, idProp.stringValue);

            EditorGUILayout.Space(2);
            EditorGUILayout.PropertyField(itemsProp, new GUIContent("物品 id（旧路径）"), true);
            EditorGUILayout.HelpBox(
                "对应 ItemDirectory 里的 id，留空就是空容器。\n" +
                "挂了关卡预设且 containerId 对得上时，这个数组不会被读 —— 内容以预设为准。\n" +
                "要把它搬进 SO：Tools/PSInventory/关卡/从选中 Prefab 生成预设。", MessageType.None);

            so.ApplyModifiedProperties();

            // ─────────── 运行时提示 ───────────
            if (Application.isPlaying)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(
                    "Play 中：标题 / 骨架模式 / 可拖动 / 位置尺寸 / 宽高格数 都会即时生效。\n" +
                    "改格数不会动已有物品的位置（放不下的会被裁掉，调大就回来）。\n" +
                    "只有容器类型（Grid ↔ Slot）不会 —— 那是换一个容器，得退出 Play 重建。\n" +
                    "改完记得按上面的「保存到 Prefab」，否则退出 Play 就丢了。",
                    MessageType.Info);
            }
        }

        /// <summary>
        /// 这扇窗的内容到底从哪来 —— 能当场说清就别让人猜。
        ///
        /// 面板本身不持有预设引用（那在总装的 InventoryPanel 上），所以顺着父级找一次。
        /// 找不到总装就是"这扇窗不在任何总装下面"，那它连 Build 都不会被调，也一并说明。
        /// </summary>
        private static void DrawPresetSource(InventoryWindow win, string containerId)
        {
            var panel = win.GetComponentInParent<InventoryPanel>();
            LevelPreset preset = panel != null ? panel.levelPreset : null;

            if (panel == null)
            {
                EditorGUILayout.HelpBox(
                    "这个节点不在任何 InventoryPanel 下面 —— 运行时不会有总装来灌内容，\n" +
                    "窗口也不会被建出来（InventoryWindow.Start / 总装 Build 两条路都要有总装参与）。",
                    MessageType.Warning);
                return;
            }

            if (preset == null)
            {
                EditorGUILayout.HelpBox(
                    "总装上没挂关卡预设 —— 内容来自下面那个旧的「物品 id」数组（一个 id 一件）。\n" +
                    "要改成 SO 驱动：选中总装节点，在「关卡内容」里挂上预设。",
                    MessageType.None);
                return;
            }

            LevelPreset.ContainerSetup setup = preset.Find(containerId);
            if (setup == null)
            {
                EditorGUILayout.HelpBox(
                    "预设「" + preset.levelName + "」里没有 containerId = \"" + containerId + "\" 的组 —— " +
                    "这扇窗进去会是空的。", MessageType.Warning);
                return;
            }

            int n = setup.items != null ? setup.items.Count : 0;
            EditorGUILayout.HelpBox(
                "内容来自预设「" + preset.levelName + "」· 组 \"" + containerId + "\"（" + n + " 条）。\n" +
                "下面那个旧数组不会被读。", MessageType.Info);

            if (GUILayout.Button("选中这份预设"))
            {
                Selection.activeObject = preset;
                EditorGUIUtility.PingObject(preset);
            }
        }

        private static int ResolveCellSize()
        {
            var s = Resources.Load<UISettingsAsset>("UISettings");
            return s != null ? Mathf.Max(1, s.gridSize) : 16;
        }

        private static int ResolveTitleHeight()
        {
            var s = Resources.Load<UISettingsAsset>("UISettings");
            return s != null ? Mathf.Max(0, s.titleHeight) : 18;
        }
    }
}
