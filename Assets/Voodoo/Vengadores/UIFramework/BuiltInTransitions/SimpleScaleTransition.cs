using System;
using System.Collections;
using UnityEngine;
using Vengadores.UIFramework;

namespace Vengadores.BuiltInTransitions
{
    /// <summary>
    /// 缩放进出。原版基于 DOTween，这里改成协程实现，接口与行为保持一致。
    /// </summary>
    public class SimpleScaleTransition : UITransition
    {
        [Header("Open")]
        [SerializeField] private float openDuration = 0.25f;
        [SerializeField] private EaseKind openEase = EaseKind.OutBack;

        [Header("Close")]
        [SerializeField] private float closeDuration = 0.15f;
        [SerializeField] private EaseKind closeEase = EaseKind.InBack;

        private Coroutine _running;

        public override void AnimateOpen(Transform target, Action onTransitionCompleteCallback)
        {
            Play(target, 1f, openDuration, openEase, onTransitionCompleteCallback);
        }

        public override void AnimateClose(Transform target, Action onTransitionCompleteCallback)
        {
            Play(target, 0f, closeDuration, closeEase, onTransitionCompleteCallback);
        }

        private void Play(Transform target, float to, float duration, EaseKind ease, Action done)
        {
            if (!isActiveAndEnabled || duration <= 0f)
            {
                target.localScale = Vector3.one * to;
                Complete(done);
                return;
            }

            if (_running != null) StopCoroutine(_running);
            _running = StartCoroutine(CoScale(target, to, duration, ease, done));
        }

        private IEnumerator CoScale(Transform target, float to, float duration, EaseKind ease, Action done)
        {
            float from = target.localScale.x;
            float time = 0f;

            while (time < duration)
            {
                time += Time.unscaledDeltaTime;
                float k = TransitionEasing.Evaluate(ease, time / duration);
                float s = Mathf.LerpUnclamped(from, to, k);
                target.localScale = new Vector3(s, s, 1f);
                yield return null;
            }

            target.localScale = new Vector3(to, to, 1f);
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
