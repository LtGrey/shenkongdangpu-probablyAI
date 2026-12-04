using PSInventory.Core;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 场景里那个 [UI Settings] 节点用的 Inspector。
    ///
    /// 默认的 Inspector 只能看引用、不能跳转 —— 要改配置还得自己去 Project 窗口翻。
    /// 这里补两个按钮：选中资产、回落到 Resources；再补一段当前值摘要，
    /// 省得为了确认「现在到底是 16 还是 20」来回切窗口。
    /// </summary>
    [CustomEditor(typeof(UISettingsLocator))]
    public class UISettingsLocatorEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var locator = (UISettingsLocator)target;

            EditorGUILayout.HelpBox(
                "整套像素 UI 的尺度和配色都在这一个资产上。\n" +
                "进 Play 后直接改它的 Inspector，UI 会立刻跟着变，不用重进。",
                MessageType.Info);

            EditorGUI.BeginChangeCheck();
            var asset = (UISettingsAsset)EditorGUILayout.ObjectField(
                "配置资产", locator.settings, typeof(UISettingsAsset), false);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(locator, "Set UISettings");
                locator.settings = asset;
                EditorUtility.SetDirty(locator);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("选中并定位资产"))
                {
                    var target = locator.settings != null
                        ? (Object)locator.settings
                        : Resources.Load<UISettingsAsset>("UISettings");

                    if (target == null)
                    {
                        EditorUtility.DisplayDialog("找不到配置",
                            "Resources 下没有 UISettings.asset。\n" +
                            "右键 Create > PSInventory > UI Settings 建一个，放到 Resources 目录里。", "好");
                    }
                    else
                    {
                        Selection.activeObject = target;
                        EditorGUIUtility.PingObject(target);
                    }
                }

                if (GUILayout.Button("用 Resources 那份"))
                {
                    var fromResources = Resources.Load<UISettingsAsset>("UISettings");
                    if (fromResources == null)
                    {
                        EditorUtility.DisplayDialog("找不到配置", "Resources 下没有 UISettings.asset。", "好");
                    }
                    else
                    {
                        Undo.RecordObject(locator, "Fill UISettings");
                        locator.settings = fromResources;
                        EditorUtility.SetDirty(locator);
                        EditorGUIUtility.PingObject(fromResources);
                    }
                }
            }

            EditorGUILayout.Space();
            DrawSummary(locator.settings);
        }

        private static void DrawSummary(UISettingsAsset s)
        {
            if (s == null)
            {
                EditorGUILayout.HelpBox("没有指定资产，运行时会用代码里的默认值（格子 16px）。", MessageType.Warning);
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("当前配置", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("格子", s.gridSize + " px");
                EditorGUILayout.LabelField("标题栏", s.titleHeight + " px");
                EditorGUILayout.LabelField("标题字号", s.titleFontSize.ToString("0.#"));
                EditorGUILayout.LabelField("拖拽透明度", s.dragOpacity.ToString("0.##"));

                using (new EditorGUILayout.HorizontalScope())
                {
                    Swatch("窗口底", s.panelBackground);
                    Swatch("标题栏", s.titleBarBackground);
                    Swatch("格背景", s.cellBackground);
                    Swatch("格线", s.cellBorder);
                    Swatch("轮廓", s.cellWall);
                }
            }
        }

        private static void Swatch(string label, Color32 color)
        {
            using (new EditorGUILayout.VerticalScope())
            {
                var rect = GUILayoutUtility.GetRect(28f, 18f, GUILayout.ExpandWidth(true));
                EditorGUI.DrawRect(rect, color);
                EditorGUILayout.LabelField(label, EditorStyles.miniLabel);
            }
        }
    }
}
