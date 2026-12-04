using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PSInventory.Core
{
    /// <summary>
    /// 一个节点上的事件袋。对应原游戏 MultiEventHandler。
    /// 每个事件是一串委托，按注册顺序调用，第一个返回 true 的吃掉事件（Any 短路）。
    /// </summary>
    public sealed class MultiEventHandler
    {
        public readonly List<Func<PointerEventData, bool>> mouseClickFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseDownFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseUpFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseMoveFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseEnterFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseExitFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseDragFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseBeginDragFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseEndDragFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mousePotentialDragFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseDropFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseScrollFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<PointerEventData, bool>> mouseDoubleClickFunc = new List<Func<PointerEventData, bool>>();
        public readonly List<Func<BaseEventData, bool>> selectFunc = new List<Func<BaseEventData, bool>>();
        public readonly List<Func<BaseEventData, bool>> deselectFunc = new List<Func<BaseEventData, bool>>();
        public readonly List<Func<BaseEventData, bool>> updateSelectedFunc = new List<Func<BaseEventData, bool>>();

        public static bool Fire(List<Func<PointerEventData, bool>> list, PointerEventData e)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                if (f != null && f(e)) return true;
            }
            return false;
        }

        public static bool Fire(List<Func<BaseEventData, bool>> list, BaseEventData e)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                if (f != null && f(e)) return true;
            }
            return false;
        }

        public void ClearAll()
        {
            mouseClickFunc.Clear(); mouseDownFunc.Clear(); mouseUpFunc.Clear();
            mouseMoveFunc.Clear(); mouseEnterFunc.Clear(); mouseExitFunc.Clear();
            mouseDragFunc.Clear(); mouseBeginDragFunc.Clear(); mouseEndDragFunc.Clear();
            mousePotentialDragFunc.Clear(); mouseDropFunc.Clear(); mouseScrollFunc.Clear();
            mouseDoubleClickFunc.Clear(); selectFunc.Clear(); deselectFunc.Clear();
            updateSelectedFunc.Clear();
        }
    }
}
