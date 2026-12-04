using PSInventory.UI;
using UnityEditor;
using UnityEngine;
using Vengadores.UIFramework;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 在 Scene 视图里给 UI 画边框 —— 未选中也画，Prefab 编辑模式下同样生效。
    ///
    /// 为什么需要它：这套像素 UI 的可见内容（格子、底色、物品、标题栏）全是运行时用代码
    /// 现生成的，prefab 里只剩几个空节点。不跑 Play 的话，Scene 里什么都看不见 ——
    /// 想调窗口位置、对格子、看两个框有没有撞上，全靠猜坐标。有了这圈框就直观了。
    ///
    /// 用 [DrawGizmo] 静态方法而不是往类里塞 OnDrawGizmos：
    ///  · 不用改 Vengadores 框架的源码（那边是导入包，改了下版本会被覆盖）；
    ///  · 只在编辑器编译，不进运行时程序集。
    ///
    /// 颜色：屏幕（UIScreen）蓝、可调节点（UIBase）橙、参考屏幕灰白、静止 UI 区青绿。
    /// 未选中是半透明，选中/在选中层级里会变实 —— 多个框叠在一起时能认出当前在动哪个。
    ///
    /// 另外每个 UIScreen 还会多画两圈"参考屏幕"：
    ///   外圈 1920 × 1080 —— 目标分辨率，用来判断窗口是不是打到了边缘；
    ///   内圈 1820 × 980 —— 往里缩进 50px，静止 UI 应该待的区域。
    /// 这两圈纯粹是画出来看的参考线：不参与任何布局计算，也不做任何限制，
    /// 窗口照样可以拖到线外面去。之所以画在最前面，是因为 Prefab 编辑模式下
    /// 没有 Canvas 撑开、屏幕根节点是 0×0，光看 prefab 完全不知道画面到底多大。
    /// </summary>
    internal static class UILayoutGizmo
    {
        private static readonly Color ScreenColor = new Color(0.33f, 0.72f, 1f);
        private static readonly Color NodeColor = new Color(1f, 0.68f, 0.16f);

        // 参考屏幕的尺寸写死在这里，不进 UISettings：
        // 它是"这一版 UI 面向的分辨率"，是一个设计前提，不是可调参数。
        // 哪天要换基准，改这两个常量就行，改错了也只影响画出来的线。
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;
        private const float StaticInset = 50f;

        [DrawGizmo(GizmoType.NonSelected | GizmoType.Selected | GizmoType.InSelectionHierarchy)]
        private static void DrawScreenGizmo(UIScreenBase screen, GizmoType type)
        {
            var rt = screen != null ? screen.transform as RectTransform : null;
            bool active = IsActive(type);

            DrawReferenceScreen(rt, active);
            DrawFrame(rt, ScreenColor, active, false);
        }

        [DrawGizmo(GizmoType.NonSelected | GizmoType.Selected | GizmoType.InSelectionHierarchy)]
        private static void DrawNodeGizmo(UIBase node, GizmoType type)
        {
            DrawFrame(node != null ? node.rect : null,
                      NodeColor, IsActive(type), true);
        }

        private static bool IsActive(GizmoType type)
        {
            return (type & (GizmoType.Selected | GizmoType.InSelectionHierarchy)) != 0;
        }

        private static void DrawFrame(RectTransform rt, Color color, bool active, bool markOrigin)
        {
            if (rt == null) return;

            // 尺寸为 0 的节点（比如 prefab 里还没被画布撑开的屏幕根）画个点，
            // 至少让人知道它在哪儿 —— 顺带暴露"这个节点其实没尺寸"这件事。
            if (rt.rect.width < 0.01f || rt.rect.height < 0.01f)
            {
                Gizmos.color = new Color(color.r, color.g, color.b, active ? 1f : 0.35f);
                Gizmos.DrawWireSphere(rt.position, HandleUtility.GetHandleSize(rt.position) * 0.06f);
                return;
            }

            // 左下 / 左上 / 右上 / 右下
            var c = new Vector3[4];
            rt.GetWorldCorners(c);

            float alpha = active ? 1f : 0.3f;
            Gizmos.color = new Color(color.r, color.g, color.b, alpha);
            for (int i = 0; i < 4; i++) Gizmos.DrawLine(c[i], c[(i + 1) % 4]);

            if (!markOrigin) return;

            // 左上角标一个小折角：像素坐标就是以这个点为原点的，
            // 调 anchoredPosition 时心里有个参照。
            Vector3 tl = c[1];
            float s = HandleUtility.GetHandleSize(tl) * 0.07f;
            Gizmos.DrawLine(tl, tl + Vector3.right * s * 2f);
            Gizmos.DrawLine(tl, tl + Vector3.down * s * 2f);

            if (!active) return;

            // 选中时把尺寸标出来。只在选中时画，否则一堆标签糊在屏幕上。
            var style = new GUIStyle(EditorStyles.miniLabel);
            style.normal.textColor = color;
            Handles.Label(tl + Vector3.up * s * 2.5f,
                          rt.rect.width.ToString("0") + " × " + rt.rect.height.ToString("0"),
                          style);
        }

        // ─────────── 参考屏幕 ───────────

        /// <summary>
        /// 从屏幕左上角起，画 1920×1080 的参考框和往里缩 50px 的静止 UI 区。
        ///
        /// 参照系怎么来的：
        ///  · 运行时屏幕根节点的锚点是 (0,0)-(1,1)、pivot 是 (0,1)，也就是它的 position
        ///    正好落在画布左上角 —— 这一版 UI 的像素坐标全是从那个点往右下数出来的。
        ///  · 所以这里优先拿 Canvas 当参照（TransformPoint 能自动吃下画布的缩放和旋转），
        ///    Prefab 编辑模式下 prefab 是独立打开的、根本没有 Canvas，就退回屏幕根节点本身，
        ///    以它的位置当左上角。两种情况下画出来的框和真实画面是同一种对齐方式。
        /// </summary>
        private static void DrawReferenceScreen(RectTransform screen, bool active)
        {
            if (screen == null) return;

            var canvas = screen.GetComponentInParent<Canvas>();
            var frame = canvas != null ? canvas.transform as RectTransform : screen;
            if (frame == null) return;

            float inset = Mathf.Min(StaticInset, ReferenceHeight * 0.25f);
            float innerWidth = ReferenceWidth - inset * 2f;
            float innerHeight = ReferenceHeight - inset * 2f;

            Vector3[] outer = Corners(frame, 0f, 0f, ReferenceWidth, ReferenceHeight);
            Vector3[] inner = Corners(frame, inset, inset, innerWidth, innerHeight);

            // 1 参考像素 = 多少世界单位。拿上边那条边量出来，Canvas 缩放变了它跟着变，
            // 所以标签和短刻度在任何缩放下都保持"看起来一样多"。
            float px = Vector3.Distance(outer[0], outer[1]) / ReferenceWidth;
            if (px <= 0f) px = 1f;

            float k = active ? 1f : 0.55f;
            var frameColor = new Color(0.78f, 0.82f, 0.90f, 0.60f * k);
            var safeColor = new Color(0.42f, 0.86f, 0.72f, 0.90f * k);

            // 静止 UI 区给一层极淡的填充：一眼能看出"哪块是安全区"，又不至于糊住底下的像素。
            Handles.DrawSolidRectangleWithOutline(inner, new Color(0.42f, 0.86f, 0.72f, 0.035f * k), safeColor);
            Outline(outer, frameColor);

            // 四个角各拉两条臂，把"内缩 50px"这件事量出来 ——
            // 内框本身已经有自己的线，这里只补上外角到内角之间的那两段。
            Vector3 up = (outer[0] - outer[3]).normalized;
            Vector3 right = (outer[1] - outer[0]).normalized;
            if (up.sqrMagnitude < 0.5f) up = Vector3.up;
            if (right.sqrMagnitude < 0.5f) right = Vector3.right;

            Gizmos.color = safeColor;
            float arm = inset * px;
            CornerArms(outer[0], right, -up, arm);   // 左上
            CornerArms(outer[1], -right, -up, arm);  // 右上
            CornerArms(outer[2], -right, up, arm);   // 右下
            CornerArms(outer[3], right, up, arm);    // 左下

            // 标签往线段上方挪 14px，不压在框线上。
            Vector3 nudge = up * (14f * px);

            var frameStyle = new GUIStyle(EditorStyles.miniLabel);
            frameStyle.normal.textColor = frameColor;
            Handles.Label(outer[0] + nudge,
                          "参考屏幕 " + ReferenceWidth.ToString("0") + " × " + ReferenceHeight.ToString("0"),
                          frameStyle);

            var safeStyle = new GUIStyle(EditorStyles.miniLabel);
            safeStyle.normal.textColor = safeColor;
            Handles.Label(inner[0] + nudge,
                          "静止 UI 区 " + innerWidth.ToString("0") + " × " + innerHeight.ToString("0")
                          + "（内缩 " + inset.ToString("0") + "）",
                          safeStyle);
        }

        /// <summary>
        /// 取一个矩形在"左上角为原点、x 向右、y 向下"这套坐标里的四个世界角点。
        ///
        /// 不直接用 GetWorldCorners 的原因：参考屏幕是个凭空的 1920×1080，
        /// 背后根本没有对应的 RectTransform。把局部坐标换算交给 TransformPoint，
        /// 等于让 Unity 自己处理 pivot / 缩放 / 旋转，这里只管算偏移。
        /// </summary>
        private static Vector3[] Corners(RectTransform frame, float x, float y, float width, float height)
        {
            Rect r = frame.rect;
            float pivotX = r.width * frame.pivot.x;
            float pivotY = r.height * frame.pivot.y;

            Vector3 At(float dx, float dy)
            {
                return frame.TransformPoint(new Vector3(-pivotX + x + dx, pivotY - y - dy, 0f));
            }

            return new[] { At(0f, 0f), At(width, 0f), At(width, height), At(0f, height) };
        }

        private static void Outline(Vector3[] corners, Color color)
        {
            Gizmos.color = color;
            for (int i = 0; i < 4; i++) Gizmos.DrawLine(corners[i], corners[(i + 1) % 4]);
        }

        /// <summary>从外框角点沿两条边各走 <paramref name="arm"/>，把一格内缩量标成折角。</summary>
        private static void CornerArms(Vector3 corner, Vector3 alongX, Vector3 alongY, float arm)
        {
            Gizmos.DrawLine(corner, corner + alongX * arm);
            Gizmos.DrawLine(corner, corner + alongY * arm);
        }
    }
}
