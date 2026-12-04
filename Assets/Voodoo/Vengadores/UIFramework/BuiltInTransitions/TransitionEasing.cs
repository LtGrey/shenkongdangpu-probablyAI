using UnityEngine;

namespace Vengadores.UIFramework
{
    /// <summary>
    /// 内置过渡用的缓动。原版用 DOTween 的 Ease，这里换成自带的几种，去掉对 DOTween 的依赖。
    /// 换成 DOTween 版时，把 EaseKind 换回 Ease 即可，其它调用点不用改。
    /// </summary>
    public enum EaseKind
    {
        Linear,
        InQuad,
        OutQuad,
        InCubic,
        OutCubic,
        InBack,
        OutBack
    }

    public static class TransitionEasing
    {
        public static float Evaluate(EaseKind kind, float t)
        {
            t = Mathf.Clamp01(t);

            switch (kind)
            {
                case EaseKind.InQuad:
                    return t * t;
                case EaseKind.OutQuad:
                    return 1f - (1f - t) * (1f - t);
                case EaseKind.InCubic:
                    return t * t * t;
                case EaseKind.OutCubic:
                    return 1f - Mathf.Pow(1f - t, 3f);
                case EaseKind.InBack:
                {
                    const float c1 = 1.70158f;
                    const float c3 = c1 + 1f;
                    return c3 * t * t * t - c1 * t * t;
                }
                case EaseKind.OutBack:
                {
                    const float c1 = 1.70158f;
                    const float c3 = c1 + 1f;
                    float p = t - 1f;
                    return 1f + c3 * p * p * p + c1 * p * p;
                }
                default:
                    return t;
            }
        }
    }
}
