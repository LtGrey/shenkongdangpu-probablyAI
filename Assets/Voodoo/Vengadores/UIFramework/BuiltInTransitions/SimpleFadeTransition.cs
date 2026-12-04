using System;
using System.Collections;
using UnityEngine;
using Vengadores.UIFramework;

namespace Voodoo.BuiltInTransitions
{
    /// <summary>
    /// 淡入淡出。原版基于 DOTween，这里改成协程实现，接口与行为保持一致。
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public class SimpleFadeTransition : UITransition
    {
        [Header("Open")]
        [SerializeField] private float openDuration = 0.15f;
        [SerializeField] private EaseKind openEase = EaseKind.OutQuad;

        [Header("Close")]
        [SerializeField] private float closeDuration = 0.15f;
        [SerializeField] private EaseKind closeEase = EaseKind.InQuad;

        private Coroutine _running;

        public override void AnimateOpen(Transform target, Action onTransitionCompleteCallback)
        {
            var group = target.GetComponent<CanvasGroup>();
            if (group == null)
            {
                Complete(onTransitionCompleteCallback);
                return;
            }

            Play(group, 1f, openDuration, openEase, onTransitionCompleteCallback);
        }

        public override void AnimateClose(Transform target, Action onTransitionCompleteCallback)
        {
            var group = target.GetComponent<CanvasGroup>();
            if (group == null)
            {
                Complete(onTransitionCompleteCallback);
                return;
            }

            Play(group, 0f, closeDuration, closeEase, onTransitionCompleteCallback);
        }

        private void Play(CanvasGroup group, float to, float duration, EaseKind ease, Action done)
        {
            if (!isActiveAndEnabled || duration <= 0f)
            {
                group.alpha = to;
                Complete(done);
                return;
            }

            if (_running != null) StopCoroutine(_running);
            _running = StartCoroutine(CoFade(group, to, duration, ease, done));
        }

        private IEnumerator CoFade(CanvasGroup group, float to, float duration, EaseKind ease, Action done)
        {
            float from = group.alpha;
            float time = 0f;

            while (time < duration)
            {
                time += Time.unscaledDeltaTime;
                float k = TransitionEasing.Evaluate(ease, time / duration);
                group.alpha = Mathf.LerpUnclamped(from, to, k);
                yield return null;
            }

            group.alpha = to;
            _running = null;
            done?.Invoke();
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
