using System;
using System.Collections;
using UnityEngine;
using Vengadores.UIFramework;

namespace Voodoo.BuiltInTransitions
{
    /// <summary>
    /// 整屏滑入滑出。原版基于 DOTween，这里改成协程实现，接口与行为保持一致。
    /// </summary>
    public class ScreenSlideTransition : UITransition
    {
        private enum Direction
        {
            Left = 1,
            Right = 2,
            Top = 3,
            Bottom = 4,
        }

        [Header("Open")]
        [SerializeField] private Direction openDirection = Direction.Left;
        [SerializeField] private EaseKind openEase = EaseKind.OutCubic;
        [SerializeField] private float openDuration = 0.25f;

        [Header("Close")]
        [SerializeField] private Direction closeDirection = Direction.Left;
        [SerializeField] private EaseKind closeEase = EaseKind.InCubic;
        [SerializeField] private float closeDuration = 0.25f;

        private Coroutine _running;

        public override void AnimateOpen(Transform target, Action onTransitionCompleteCallback)
        {
            var rect = target as RectTransform;
            if (rect == null)
            {
                Complete(onTransitionCompleteCallback);
                return;
            }

            // 从屏幕外滑回原位
            var origin = rect.anchoredPosition;
            Play(rect, origin, origin + GetDiff(openDirection, rect), openDuration, openEase, true,
                onTransitionCompleteCallback);
        }

        public override void AnimateClose(Transform target, Action onTransitionCompleteCallback)
        {
            var rect = target as RectTransform;
            if (rect == null)
            {
                Complete(onTransitionCompleteCallback);
                return;
            }

            var origin = rect.anchoredPosition;
            Play(rect, origin, origin + GetDiff(closeDirection, rect), closeDuration, closeEase, false,
                onTransitionCompleteCallback);
        }

        private void Play(RectTransform rect, Vector2 visiblePos, Vector2 hiddenPos, float duration,
                          EaseKind ease, bool isOpening, Action done)
        {
            if (!isActiveAndEnabled || duration <= 0f)
            {
                rect.anchoredPosition = visiblePos;
                Complete(done);
                return;
            }

            if (_running != null) StopCoroutine(_running);
            _running = StartCoroutine(CoSlide(rect, visiblePos, hiddenPos, duration, ease, isOpening, done));
        }

        private IEnumerator CoSlide(RectTransform rect, Vector2 visiblePos, Vector2 hiddenPos, float duration,
                                    EaseKind ease, bool isOpening, Action done)
        {
            Vector2 from = isOpening ? hiddenPos : visiblePos;
            Vector2 to = isOpening ? visiblePos : hiddenPos;
            float time = 0f;

            rect.anchoredPosition = from;

            while (time < duration)
            {
                time += Time.unscaledDeltaTime;
                float k = TransitionEasing.Evaluate(ease, time / duration);
                rect.anchoredPosition = Vector2.LerpUnclamped(from, to, k);
                yield return null;
            }

            // 无论是开还是关，结束后都归位到可见位置，下次动画才能算出正确起点
            rect.anchoredPosition = visiblePos;
            _running = null;
            done?.Invoke();
        }

        private Vector2 GetDiff(Direction direction, RectTransform rectTransform)
        {
            switch (direction)
            {
                case Direction.Left:
                    return new Vector2(-rectTransform.rect.width, 0f);
                case Direction.Right:
                    return new Vector2(rectTransform.rect.width, 0f);
                case Direction.Top:
                    return new Vector2(0f, rectTransform.rect.height);
                case Direction.Bottom:
                    return new Vector2(0f, -rectTransform.rect.height);
            }
            return Vector2.zero;
        }

        private void Complete(Action done)
        {
            if (_running != null)
            {
                StopCoroutine(_running);
                _running = null;
            }

            done?.Invoke();
        }
    }
}
