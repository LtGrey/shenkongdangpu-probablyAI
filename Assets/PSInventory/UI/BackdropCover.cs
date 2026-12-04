using UnityEngine;
using UnityEngine.UI;

namespace PSInventory.UI
{
    /// <summary>
    /// 背景插画铺满父容器，保持原始比例（多出来的部分裁掉，而不是被拉扁）。
    ///
    /// ── 为什么需要这个 ──
    /// 场景里的 BackGround 原本是 sizeDelta 3840.6384×1504 配 localScale 0.78，
    /// 合起来 2995×1173 画布单位。它的画布是 ConstantPixelSize + scaleFactor 1，
    /// 也就是「1 画布单位 = 1 屏幕像素」—— 这个数字写死了，屏幕一大就盖不满：
    /// 1920×1080 上宽溢出 1.56 倍（铺满、看着正常），
    /// 3840×2160 上只占 78%×54%（缩在中间、四周露底）。
    /// 所以不能手调 scale，得跟着父容器算。
    ///
    /// ── 为什么不用锚点撑满 ──
    /// 锚点撑满会把 RectTransform 拉成屏幕比例，贴图跟着非等比缩放。
    /// 这张图 3840×1504 是 2.55:1 的超宽构图，压进 16:9 会横向挤扁，
    /// 卷帘门和柜台都会明显走形。
    /// 所以尺寸钉死成贴图原始像素，只改 localScale，取两个方向里更大的比例（cover）。
    ///
    /// 16:9 下横向裁掉约 30%，但任何分辨率看到的构图完全一致。
    /// </summary>
    [RequireComponent(typeof(Image))]
    [DisallowMultipleComponent]
    public class BackdropCover : MonoBehaviour
    {
        private RectTransform rt;
        private Image image;
        private RectTransform host;
        private Vector2 lastHostSize;

        private void Awake()
        {
            rt = (RectTransform)transform;
            image = GetComponent<Image>();
        }

        private void OnEnable()
        {
            // 重新启用时父容器可能已经换过，清缓存逼一次重算
            host = null;
            lastHostSize = Vector2.zero;
            Fit();
        }

        // 父容器尺寸变化不会触发自身的 OnRectTransformDimensionsChange
        // （自己是居中 + 固定尺寸，锚点不跟父级走），所以这里每帧比一下。
        // 比较的是 Vector2，没变就直接 return，开销可以忽略。
        private void LateUpdate()
        {
            Fit();
        }

        private void Fit()
        {
            if (rt == null) rt = (RectTransform)transform;
            if (image == null) image = GetComponent<Image>();
            if (host == null) host = rt.parent as RectTransform;
            if (host == null) return;

            Sprite sprite = image != null ? image.sprite : null;
            if (sprite == null) return;

            Vector2 hostSize = host.rect.size;
            if (hostSize.x <= 0f || hostSize.y <= 0f) return;
            // 只在真正算成功之后才记下这次尺寸，否则首次取不到画布就永久不再重算了
            if (hostSize == lastHostSize) return;

            // 贴图在画布单位下的原生尺寸。
            // 不能直接拿 sprite.rect.size —— 那是像素数，PPU 不是 100 时会被 Image 缩放。
            Canvas hostCanvas = image.canvas;
            if (hostCanvas == null) return;   // 画布还没挂上，下一帧再来
            float ppu = Mathf.Max(0.01f, sprite.pixelsPerUnit);
            Vector2 spriteSize = sprite.rect.size / ppu * hostCanvas.referencePixelsPerUnit;
            if (spriteSize.x <= 0f || spriteSize.y <= 0f) return;

            lastHostSize = hostSize;

            // 尺寸钉在贴图原始像素，锚点/位置全部归零，避免和场景里手调的值打架
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = spriteSize;

            // cover：取两个方向里更大的比例，保证两边都不留空
            float cover = Mathf.Max(hostSize.x / spriteSize.x, hostSize.y / spriteSize.y);
            rt.localScale = new Vector3(cover, cover, 1f);
        }
    }
}
