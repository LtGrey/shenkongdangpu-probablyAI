using System.Collections.Generic;
using System.IO;
using PSInventory.Core;
using PSInventory.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>这个节点能往哪儿存。</summary>
    public enum PrefabTargetKind
    {
        /// <summary>整棵树都是场景裸对象，没地方可写。</summary>
        None,
        /// <summary>场景里某个 prefab 实例的一份子。</summary>
        Instance,
        /// <summary>正在 Prefab 编辑模式打开的那份 prefab 内容本身。</summary>
        Stage,
        /// <summary>Play 中运行时 Instantiate 出来的克隆 —— 靠名字对上的 prefab，不是真正的实例。</summary>
        Runtime,
    }

    /// <summary>
    /// 布局的「往哪儿存 / 怎么存」。
    ///
    /// 从 UIBaseEditor 抽出来的原因：UIBase 和 InventoryWindow 两个面板现在都能调布局，
    /// 保存逻辑要是各写一份，迟早两边行为不一致。这里只有一处实现，两边都调。
    /// </summary>
    public static class UILayoutSaver
    {
        static UILayoutSaver()
        {
            // 进/出 Play 会换掉整棵场景树，名字对不对得上得重算；
            // 顺手把路径核对也清掉，免得某次核对失败被永久记住。
            EditorApplication.playModeStateChanged += _ =>
            {
                nameCache.Clear();
                pathCache.Clear();
            };
        }

        /// <summary>
        /// 找出「这个节点在哪个 prefab 里、在里面的哪条路径上」。
        ///
        /// 四种情形，顺序不能反：
        ///  · Prefab 编辑模式：节点本身就是 prefab 内容，没有"实例"这回事。
        ///    必须最先判断 —— 这个模式下 GetOutermostPrefabInstanceRoot 返回 null，
        ///    GetCorrespondingObjectFromSource 也返回 null（它就是原型），
        ///    不单独处理会误判成"没找到 prefab"。
        ///  · 场景里的 prefab 实例：GetOutermostPrefabInstanceRoot 直接给实例根。
        ///  · 被 Unpack 过 / 在实例里但更深层新建的节点：沿父链逐级问"你有没有 prefab 原型"。
        ///  · Play 中运行时 Instantiate 的克隆：上面三条全是空的，只能按名字对（见 ④）。
        /// </summary>
        public static PrefabTargetKind ResolveTarget(GameObject go, out string assetPath, out string relativePath)
        {
            assetPath = null;
            relativePath = null;
            if (go == null) return PrefabTargetKind.None;

            // ① Prefab 编辑模式
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null)
            {
                var root = stage.prefabContentsRoot.transform;
                if (go.transform == root || go.transform.IsChildOf(root))
                {
                    assetPath = stage.assetPath;
                    relativePath = RelativePath(root, go.transform);
                    return PrefabTargetKind.Stage;
                }
            }

            // ② 自己在某个 prefab 实例里
            GameObject instanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            if (instanceRoot != null)
            {
                string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instanceRoot);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab"))
                {
                    assetPath = path;
                    relativePath = RelativePath(instanceRoot.transform, go.transform);
                    return PrefabTargetKind.Instance;
                }
            }

            // ③ 自己不在实例里：往上找有 prefab 原型的祖先
            Transform t = go.transform;
            while (t != null)
            {
                GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                if (source != null)
                {
                    string path = AssetDatabase.GetAssetPath(source);
                    if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab"))
                    {
                        assetPath = path;
                        relativePath = Combine(RelativePath(source.transform.root, source.transform),
                                               RelativePath(t, go.transform));
                        return PrefabTargetKind.Instance;
                    }
                }
                t = t.parent;
            }

            // ④ Play 中的运行时克隆：按名字对
            if (TryResolveRuntimeClone(go.transform, out assetPath, out relativePath))
            {
                return PrefabTargetKind.Runtime;
            }

            return PrefabTargetKind.None;
        }

        // ─────────── ④ 运行时克隆 ───────────
        //
        // 为什么单开一条路：UILayer 是用 Object.Instantiate(prefab) 现造屏幕的。
        // 运行时造出来的对象不是"prefab 实例"——
        //   GetOutermostPrefabInstanceRoot      → null（场景里没有 PrefabInstance 记录）
        //   GetCorrespondingObjectFromSource    → null（没有 m_CorrespondingSourceObject）
        // 上面 ②③ 两条在 Play 里必然扑空，面板就报"找不到 prefab"。
        //
        // 能用的唯一线索是名字：Instantiate 出来的根叫「CargoScreen(Clone)」，
        // 而资产就叫 CargoScreen.prefab。所以从目标往上一层层试，
        // 哪一层的名字能对上某个 .prefab 的**文件名**，就打开那个 prefab 核对
        // 里面是否真有同样的相对路径 —— 核对通过才算命中，避免同名不同物写错地方。

        /// <summary>名字 → prefab 资产路径。只缓存命中结果，新建的 prefab 立刻能被找到。</summary>
        private static readonly Dictionary<string, string> nameCache = new Dictionary<string, string>();

        /// <summary>"资产路径 + 路径" → 这个 prefab 里到底有没有这条路径。避免每帧重开 prefab。</summary>
        private static readonly Dictionary<string, bool> pathCache = new Dictionary<string, bool>();

        private static bool TryResolveRuntimeClone(Transform target, out string assetPath, out string relativePath)
        {
            assetPath = null;
            relativePath = null;

            for (Transform t = target; t != null; t = t.parent)
            {
                string name = CleanCloneName(t.name);
                if (string.IsNullOrEmpty(name)) continue;

                string candidate = FindPrefabByName(name);
                if (string.IsNullOrEmpty(candidate)) continue;

                // 相对这一层的路径。t 本身就是目标时是空串，代表"就是这个 prefab 的根"。
                string inner = RelativePath(t, target);
                if (!PrefabHasPath(candidate, inner)) continue;

                assetPath = candidate;
                relativePath = inner;
                return true;
            }

            return false;
        }

        /// <summary>把 Instantiate 加的「(Clone)」后缀去掉，可能叠了好几层。</summary>
        private static string CleanCloneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            const string suffix = "(Clone)";
            name = name.Trim();
            while (name.EndsWith(suffix))
            {
                name = name.Substring(0, name.Length - suffix.Length).Trim();
            }
            return name;
        }

        private static string FindPrefabByName(string name)
        {
            string cached;
            if (nameCache.TryGetValue(name, out cached)) return cached;

            string found = null;
            // FindAssets 的关键字是模糊匹配（会命中路径、子串），所以拿到之后必须
            // 复核文件名，否则「Cargo」会误命中「CargoScreen」。
            foreach (string guid in AssetDatabase.FindAssets(name + " t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab")) continue;
                if (Path.GetFileNameWithoutExtension(path) != name) continue;
                found = path;
                break;
            }

            if (found != null) nameCache[name] = found;
            return found;
        }

        /// <summary>
        /// prefab 资产里的 transform 层级是"没展开"的，`asset.transform.Find` 永远找不到子节点，
        /// 必须 LoadPrefabContents 开一份真副本才能查。结果按「资产 + 路径」缓存住。
        /// </summary>
        private static bool PrefabHasPath(string assetPath, string relativePath)
        {
            string key = assetPath + "\n" + relativePath;
            bool cached;
            if (pathCache.TryGetValue(key, out cached)) return cached;

            bool ok = false;
            GameObject contents = PrefabUtility.LoadPrefabContents(assetPath);
            if (contents != null)
            {
                try
                {
                    ok = string.IsNullOrEmpty(relativePath)
                        ? contents.transform is RectTransform
                        : contents.transform.Find(relativePath) is RectTransform;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }

            pathCache[key] = ok;
            return ok;
        }

        public static void Save(UIBase ui, PrefabTargetKind kind, string assetPath, string relativePath)
        {
            if (kind == PrefabTargetKind.Stage) SaveFromStage(ui, assetPath);
            else SaveToPrefab(ui, assetPath, relativePath);
        }

        /// <summary>提示「会写到哪儿」的一行字。</summary>
        public static string Describe(PrefabTargetKind kind, string assetPath, string relativePath)
        {
            if (kind == PrefabTargetKind.None) return "（没有可写的目标）";
            return assetPath + "\n→ " + (string.IsNullOrEmpty(relativePath) ? "<prefab 根>" : relativePath);
        }

        /// <summary>
        /// Prefab 编辑模式下的保存。
        ///
        /// 这里不能走 LoadPrefabContents —— 那条路读的是磁盘上的版本，
        /// 会把编辑模式里还没落盘的改动覆盖掉。stage.prefabContentsRoot 才是
        /// 当前正在编辑的那份内容，直接把它写回资产。
        /// </summary>
        public static void SaveFromStage(UIBase ui, string assetPath)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage == null || stage.prefabContentsRoot == null)
            {
                EditorUtility.DisplayDialog("保存失败", "Prefab 编辑模式已经关掉了。", "好");
                return;
            }

            string path = string.IsNullOrEmpty(stage.assetPath) ? assetPath : stage.assetPath;
            PrefabUtility.SaveAsPrefabAsset(stage.prefabContentsRoot, path);
            AssetDatabase.SaveAssets();

            if (ui != null) ui.CaptureBaseline();
            Debug.Log("[UIBase] prefab 已保存 → " + path, ui);
        }

        /// <summary>
        /// 把当前布局写回 prefab 资产（场景实例 → prefab）。
        ///
        /// 不直接改场景里那个实例 —— 改了也留不下来。走这条路：
        ///   找到对应的 prefab 资产 → LoadPrefabContents 开一份独立副本
        ///   → 在副本里按同名路径定位同一个节点 → 改它的 RectTransform
        ///   → SaveAsPrefabAsset 覆盖资产 → UnloadPrefabContents 收工
        /// 副本不在场景里，所以 Play 中操作是安全的，不会碰到任何运行中的对象。
        /// </summary>
        public static void SaveToPrefab(UIBase ui, string assetPath, string relativePath)
        {
            var rt = ui != null ? ui.rect : null;
            if (rt == null) return;

            if (string.IsNullOrEmpty(assetPath))
            {
                EditorUtility.DisplayDialog("保存失败", "找不到这个节点所属的 prefab。", "好");
                return;
            }

            var contents = PrefabUtility.LoadPrefabContents(assetPath);
            if (contents == null)
            {
                EditorUtility.DisplayDialog("保存失败", "打开 prefab 失败：\n" + assetPath, "好");
                return;
            }

            try
            {
                Transform target = string.IsNullOrEmpty(relativePath)
                    ? contents.transform
                    : contents.transform.Find(relativePath);

                var targetRect = target as RectTransform;
                if (targetRect == null)
                {
                    // 常见原因：这个节点是运行时 new 出来的，prefab 里根本没有它。
                    EditorUtility.DisplayDialog("保存失败",
                        "在 prefab 里找不到这个节点：\n" + relativePath +
                        "\n\n如果它是运行时才创建的，prefab 里没有它 —— 布局无处可存。", "好");
                    return;
                }

                Undo.RegisterFullObjectHierarchyUndo(contents, "保存 UI 布局");

                targetRect.anchoredPosition = rt.anchoredPosition;
                targetRect.sizeDelta = rt.sizeDelta;
                targetRect.anchorMin = rt.anchorMin;
                targetRect.anchorMax = rt.anchorMax;
                targetRect.pivot = rt.pivot;

                // 顺手把 InventoryWindow 上的参数一起带过去。
                // 只写 RectTransform 的话，格数还是 prefab 里的旧值 —— 下次 Play 时容器按旧格数
                // 重新算一遍尺寸，窗口又被 FitToChild 撑回去，等于这轮调参白调。
                var live = ui.GetComponent<InventoryWindow>();
                var saved = target.GetComponent<InventoryWindow>();
                if (live != null && saved != null) EditorUtility.CopySerialized(live, saved);

                PrefabUtility.SaveAsPrefabAsset(contents, assetPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            ui.CaptureBaseline();
            Debug.Log("[UIBase] 布局已保存 → " + assetPath + "  /  " +
                      (string.IsNullOrEmpty(relativePath) ? "<根>" : relativePath), ui);
        }

        /// <summary>从 root 到 target 的名字路径，不含 root 自己。root == target 时返回空串。</summary>
        private static string RelativePath(Transform root, Transform target)
        {
            if (root == null || target == null || target == root) return string.Empty;

            var parts = new List<string>();
            Transform t = target;
            while (t != null && t != root)
            {
                parts.Add(t.name);
                t = t.parent;
            }
            if (t == null) return string.Empty;   // 不在同一棵树下
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string Combine(string head, string tail)
        {
            if (string.IsNullOrEmpty(head)) return tail ?? string.Empty;
            if (string.IsNullOrEmpty(tail)) return head;
            return head + "/" + tail;
        }
    }
}
