using PSInventory.Core;
using PSInventory.UI;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// UIBase 的 Inspector。
    ///
    /// 它只负责「位置 / 尺寸 / 保存」这一层 —— 也就是 UIBase 自己身上有的东西。
    /// 如果同一个节点还有 InventoryWindow，那套面板会把这段一起画掉（见
    /// InventoryWindowEditor），这里就只留一句提示，免得同一个值出现两个控件。
    /// </summary>
    [CustomEditor(typeof(UIBase), true)]
    [CanEditMultipleObjects]
    public class UIBaseEditor : UnityEditor.Editor
    {
        private UIBase Target { get { return target as UIBase; } }

        public override void OnInspectorGUI()
        {
            var ui = Target;
            if (ui == null) return;

            // 同节点上的 InventoryWindow 面板已经画过这段了，不重复
            if (ui.GetComponent<InventoryWindow>() != null)
            {
                EditorGUILayout.HelpBox(
                    "布局（位置 / 尺寸 / 保存）已并入上方的 InventoryWindow 面板，去那边调。",
                    MessageType.None);
                return;
            }

            DrawLayoutFields(ui);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("UIBase", EditorStyles.boldLabel);
            DrawDefaultInspector();
        }

        /// <summary>
        /// 画「位置 / 尺寸 / 锚点 / 还原 + 保存」。
        /// public static 是给 InventoryWindowEditor 复用的 —— 合并面板时调同一份实现，
        /// 不另抄一遍，免得两边行为分叉。
        /// </summary>
        public static void DrawLayoutFields(UIBase ui)
        {
            if (ui == null) return;
            var rt = ui.rect;
            if (rt == null)
            {
                EditorGUILayout.HelpBox("这个节点没有 RectTransform，UIBase 用不上。", MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField("位置与尺寸", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            Vector2 pos = EditorGUILayout.Vector2Field("位置（Anchored）", ui.position);
            Vector2 size = EditorGUILayout.Vector2Field("尺寸（Size Delta）", ui.size);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(rt, "调整 UI 布局");
                ui.SetLayout(pos, size);
                EditorUtility.SetDirty(rt);
            }

            // 锚点 / 轴心只读展示：它们决定「位置」的含义，乱改了位置就对不上，
            // 而像素 UI 这套里它们是固定的（左上锚 + 左上皮）。
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.Vector2Field("Anchor Min", rt.anchorMin);
                EditorGUILayout.Vector2Field("Anchor Max", rt.anchorMax);
                EditorGUILayout.Vector2Field("Pivot", rt.pivot);
            }

            EditorGUILayout.Space(2);

            var kind = UILayoutSaver.ResolveTarget(ui.gameObject, out string assetPath, out string relativePath);
            bool canSave = kind != PrefabTargetKind.None;

            using (new EditorGUILayout.HorizontalScope())
            {
                // 还原只在 Play 中有意义：编辑态改了直接 Ctrl+Z，Unity 自己记着。
                using (new EditorGUI.DisabledScope(!Application.isPlaying || !ui.isModified))
                {
                    if (GUILayout.Button("还原", GUILayout.Height(24)))
                    {
                        Undo.RecordObject(rt, "还原 UI 布局");
                        ui.Revert();
                        EditorUtility.SetDirty(rt);
                    }
                }

                using (new EditorGUI.DisabledScope(!canSave))
                {
                    var old = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.55f, 0.85f, 0.55f);
                    if (GUILayout.Button("保存到 Prefab", GUILayout.Height(24)))
                    {
                        UILayoutSaver.Save(ui, kind, assetPath, relativePath);
                    }
                    GUI.backgroundColor = old;
                }
            }

            DrawTargetHint(ui, kind, assetPath, relativePath);
        }

        /// <summary>「会写到哪 / 为什么不能写」那几行提示。合并面板时也复用。</summary>
        public static void DrawTargetHint(UIBase ui, PrefabTargetKind kind, string assetPath, string relativePath)
        {
            switch (kind)
            {
                case PrefabTargetKind.None:
                    EditorGUILayout.HelpBox(
                        "沿着父链一路往上都没找到这个节点所属的 prefab。\n" +
                        "Play 中这套 UI 是运行时 Instantiate 的，Unity 记不住来源，只能按名字对；\n" +
                        "所以父链上得有一层的名字和某个 .prefab 的**文件名**一样（比如 CargoScreen）。\n" +
                        "都不是的话，先把这个 UI 拖进 Project 存成 .prefab 再调。",
                        MessageType.Warning);
                    break;

                case PrefabTargetKind.Stage:
                    EditorGUILayout.HelpBox(
                        "正在 Prefab 编辑模式打开这一份 prefab。改动直接作用在 prefab 内容上，\n" +
                        "按 Ctrl+S（或保存按钮）就落盘，不需要「回写」那套。",
                        MessageType.Info);
                    break;

                case PrefabTargetKind.Runtime:
                    // 运行时克隆只有名字这条线索，命中是"推测"，必须说清楚，
                    // 否则用户会以为 Unity 真的认出了这个实例。
                    if (Application.isPlaying && ui != null && ui.isModified)
                    {
                        EditorGUILayout.HelpBox(
                            "Play 中这是运行时 Instantiate 出来的克隆，Unity 记不住它的来源。\n" +
                            "已按名字对上了 prefab —— 保存会写进这个资产：\n" +
                            UILayoutSaver.Describe(kind, assetPath, relativePath),
                            MessageType.Warning);
                    }
                    else
                    {
                        EditorGUILayout.HelpBox(
                            "Play 中的运行时克隆。按名字对上的 prefab：\n" +
                            UILayoutSaver.Describe(kind, assetPath, relativePath),
                            MessageType.None);
                    }
                    break;

                default:
                    if (Application.isPlaying && ui != null && ui.isModified)
                    {
                        EditorGUILayout.HelpBox(
                            "已改动，退出 Play 会丢。要留下来就按「保存到 Prefab」。\n会写到：" +
                            UILayoutSaver.Describe(kind, assetPath, relativePath),
                            MessageType.Warning);
                    }
                    else if (!Application.isPlaying)
                    {
                        EditorGUILayout.HelpBox(
                            "非 Play 状态下改的值 Unity 自己就会记成 prefab 覆盖（Inspector 里显示 + 号），\n" +
                            "不需要这个按钮。它是给 Play 中调参用的。", MessageType.None);
                    }
                    break;
            }
        }
    }
}
