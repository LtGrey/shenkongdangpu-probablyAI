using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vengadores.UIFramework.Utils;

namespace Vengadores.UIFramework
{
    public class PopupBackgroundBlocker : MonoBehaviour, IPointerDownHandler
    {
        public event Action OnBackgroundBlockerClick;

        public void Init(Transform parent, Color color)
        {
            // Add rect transform and set anchors
            var rt = gameObject.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;

            if (color.a > 0)
            {
                // Add image and set color
                var image = gameObject.AddComponent<Image>();
                image.color = color;
            }
            else
            {
                // Add non-drawing graphic to reduce overdraw
                gameObject.AddComponent<NonDrawingGraphic>();
            }
            
            transform.SetParent(parent, false);
            
            // Set rect transform size delta to ensure full stretched
            // y-padding for parent with safe area
            rt.sizeDelta = new Vector2(0, 500);
        }
        
        public void OnPointerDown(PointerEventData eventData)
        {
            OnBackgroundBlockerClick?.Invoke();
        }
    }
}