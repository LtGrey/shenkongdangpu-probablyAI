using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PSInventory.Core
{
    /// <summary>
    /// 拖放状态机。对应原游戏 ItemMouseDragHandler（693 行）的精简版。
    ///
    /// 状态机：
    ///   Idle ──按下──► Pressed ──移动超过阈值──► Dragging ──松开──► EndDrag ──► Idle
    ///                     │                          ├─ 拖动 → 跟随鼠标 + 实时出票 + 染色
    ///                     └─松开（没动）→ 什么都不做   ├─ 滚轮 → 改拿取数量
    ///                        = 这是一次点击            └─ 键盘 → 旋转 / 翻转（只改 tempShape）
    ///
    /// **为什么按下不直接起拖**：
    /// 起拖会把本体藏起来、换成跟随鼠标的副本，于是抬起的瞬间指针下面已经不是原来那个节点了，
    /// UGUI 判定"按下和抬起不在同一个对象上"就不发 click —— 双击、右键菜单这类
    /// 靠 click 派生的东西全部失效。所以按下只记候选，等指针真的移动了（UGUI 的
    /// EventSystem.pixelDragThreshold，默认 10px）再由 OnBeginDrag 起拖。
    /// 阈值不用自己算：IBeginDragHandler 本来就是"超过阈值才发"的。
    ///
    /// 裁掉的：检视窗口/内容窗口的开合、音效、拖拽时的 tooltip、
    ///         「拖到窗口边缘自动滚动」、Alt/Shift 修饰键（改成 public 方法）。
    ///
    /// 一个细节值得注意：拖拽时**每帧都重新调 TryInventorySlot 出票**，
    /// 但一次都不写数据；只有松手才 TryAcceptOnce。这是原版最核心的一条纪律。
    /// </summary>
    public class ItemDragHandler : MonoBehaviour
    {
        /// <summary>候选落点容器（通常一个货舱 + 若干装备槽）。</summary>
        public readonly List<GameInventory> targets = new List<GameInventory>();

        /// <summary>绿色 = 可放，红色 = 不可放，蓝色 = 拖起时可接收的其它容器。</summary>
        public RenderHandler.BackgroundColor validColor = RenderHandler.BackgroundColor.Green;
        public RenderHandler.BackgroundColor invalidColor = RenderHandler.BackgroundColor.Red;

        /// <summary>
        /// 双击一件物品时问一次。返回 true 表示这次双击被处理掉了（机器出面板之类）。
        ///
        /// 挂在这里而不是写死在某个具体功能里：物品的事件表只有 Register 这一处统一装配，
        /// 双击和按下/拖动/滚轮是同一层的东西。具体做什么由外面决定，
        /// 拖拽处理器不需要知道"机器面板"这回事。
        /// </summary>
        public Func<GameItemElement, bool> onItemDoubleClick;

        /// <summary>
        /// 拿起 / 归位 / 被拒绝时喊一声事件名，谁关心谁接（音效就是这么接的）。
        ///
        /// 不直接调 Audio.Post 的原因：这个类是整个 Core 里唯一能跑单元测试的状态机，
        /// 一旦 import 音频门面就把 UnityEngine.Audio 拖进来了，pstest 立刻编不过。
        /// 留个 Action 出去，表现层在 Audio/ItemAudioHooks 里挂上就行。
        /// </summary>
        public Action<string> onAudioEvent;

        /// <summary>
        /// 一次「倒液体」提交成功时喊一声：被拖的那件物品 + 实际转移的 µl。
        ///
        /// 和 onAudioEvent 是同一个套路：Core 不认识 Feel（pstest 只编 Core，引不进
        /// MMF_Player），只把事件递出去，表现层在 Scripts/LiquidFeedbackHooks 里接。
        /// 只在 PourLiquidInteraction 上触发 —— 探针读数、装机器也是「成功」，
        /// 但它们不该让物品弹一下。
        /// </summary>
        public Action<GameItemElement, int> onTransferApplied;

        private readonly HashSet<GameItemElement> registered = new HashSet<GameItemElement>();

        /// <summary>
        /// HookInventory 之前那个 onSlotAddItemFunc。
        ///
        /// 接进来的时候把钩子包了一层（放东西进来 → 顺手注册成可拖拽），
        /// 摘出去的时候必须还原成原样：不还原的话，重新接回来会套第二层包装，
        /// 一件物品被注册两次 —— 拖起来每帧跑两遍。
        /// </summary>
        private readonly Dictionary<GameInventory, Action<GameItem, GameInventory, SlotMarker>> hookOriginals
            = new Dictionary<GameInventory, Action<GameItem, GameInventory, SlotMarker>>();

        private GameItemElement dragging;
        private SlotMarker currentSlot;
        private int pickAmount;
        private bool active;
        private Vector2 lastPointer;

        /// <summary>
        /// 按下但还没开始拖的那一件。松手时若它还在，说明这是一次点击，不是拖拽。
        /// </summary>
        private GameItemElement pressed;

        /// <summary>
        /// 指针正压着的那件物品（不是被拖的那件）。只在拖拽中有效，
        /// 用来出「对它做点什么」的票，比如把量筒装进机器、把水倒进瓶子。
        /// </summary>
        private GameItemElement hoverItem;

        public bool isDragging { get { return active; } }
        public SlotMarker hoverSlot { get { return currentSlot; } }

        // ─────────── 装配 ───────────

        /// <summary>
        /// 把一个容器接进来：既作为落点候选，也顺手挂上 onSlotAddItemFunc，
        /// 让「放进来的物品」自动获得拖拽能力（原版就是靠这套钩子装配的，不写子类）。
        /// </summary>
        public void HookInventory(GameInventory inventory)
        {
            if (inventory == null || targets.Contains(inventory)) return;

            targets.Add(inventory);

            var previous = inventory.onSlotAddItemFunc;
            hookOriginals[inventory] = previous;
            inventory.onSlotAddItemFunc = delegate (GameItem item, GameInventory inv, SlotMarker slot)
            {
                if (previous != null) previous(item, inv, slot);
                Register(item as GameItemElement);
            };

            // 容器里已经有的东西也要能拖（Hook 可能晚于装填）
            var existing = inventory.childItems;
            for (int i = 0; i < existing.Count; i++) Register(existing[i] as GameItemElement);
        }

        /// <summary>
        /// 把一个容器摘出去：不再是落点，里面的物品也不再由这里接管。
        ///
        /// 机器面板每次关掉都要摘 —— 它的槽位是活的容器（机器自己的），
        /// 面板只是把它们摆出来。不摘的话，关掉的面板上那几个格子还在候选表里，
        /// 指针扫过它们原来的屏幕位置就会出一张"落点"的票，而那里早就什么都没有了。
        /// </summary>
        public void UnhookInventory(GameInventory inventory)
        {
            if (inventory == null) return;
            if (!targets.Remove(inventory)) return;

            Action<GameItem, GameInventory, SlotMarker> original;
            if (hookOriginals.TryGetValue(inventory, out original))
            {
                inventory.onSlotAddItemFunc = original;
                hookOriginals.Remove(inventory);
            }

            var existing = inventory.childItems;
            for (int i = 0; i < existing.Count; i++) Unregister(existing[i] as GameItemElement);
        }

        public void Register(GameItemElement element)
        {
            if (element == null || element.handler == null) return;
            if (element.handler.eventHandler == null) element.handler.InitEventHandler();
            if (!registered.Add(element)) return;

            element.handler.eventHandler.mouseDownFunc.Add(OnPress);
            element.handler.eventHandler.mouseBeginDragFunc.Add(OnBeginDrag);
            element.handler.eventHandler.mouseDragFunc.Add(OnDrag);
            element.handler.eventHandler.mouseUpFunc.Add(OnRelease);
            element.handler.eventHandler.mouseDoubleClickFunc.Add(OnDoubleClick);
        }

        public void Unregister(GameItemElement element)
        {
            if (element == null || element.handler == null || element.handler.eventHandler == null) return;
            var eh = element.handler.eventHandler;
            eh.mouseDownFunc.Remove(OnPress);
            eh.mouseBeginDragFunc.Remove(OnBeginDrag);
            eh.mouseDragFunc.Remove(OnDrag);
            eh.mouseUpFunc.Remove(OnRelease);
            eh.mouseDoubleClickFunc.Remove(OnDoubleClick);
            registered.Remove(element);
        }

        // ─────────── 状态机 ───────────

        private bool OnPress(PointerEventData e)
        {
            // 状态不一致就自愈：上一次的 mouseUp 丢了（切窗口 / 松手在窗口外 / 目标被销毁），
            // active 会永久停在 true，之后每次 OnPress 都 return false —— 表现是"鼠标彻底没反应"。
            if (DragStateBroken()) CancelDrag();
            if (active) return false;

            lastPointer = e.position;

            // 只记候选，不起拖。起拖要等 OnBeginDrag（指针真的移动了）。
            // 理由见类注释：按下就起拖会让 click 永远发不出来。
            pressed = ResolveItem(HitObject(e));
            if (pressed != null && pressed.handler == null) pressed = null;

            // 按下仍然要"吃掉"：否则下层处理器会以为没人管这次按下。
            // 音效也在这儿：按到东西就响"拿起"，按到空地不出声。
            if (pressed != null) PlayAudio("Item_Pick");
            return pressed != null;
        }

        /// <summary>
        /// 指针移动超过 UGUI 的拖拽阈值（EventSystem.pixelDragThreshold，默认 10px）才会到这里。
        /// 这就是"点住不松手再拖"与"点一下"的分界线 —— 阈值交给引擎算，不用自己盯像素。
        /// </summary>
        private bool OnBeginDrag(PointerEventData e)
        {
            if (active) return false;

            GameItemElement item = pressed;
            pressed = null;

            if (item == null || item.handler == null) return false;

            lastPointer = e.position;
            StartDrag(item, e);

            // 起拖失败（一件都不许拿）时不要把状态留在半空：
            // 返回 false 让后续的 drag 事件直接走空，松手也不会误提交。
            return active;
        }

        private bool OnDrag(PointerEventData e)
        {
            if (!active || dragging == null) return false;

            lastPointer = e.position;
            MoveTo(e.position);
            RefreshSlot(e.position);
            return true;
        }

        private bool OnRelease(PointerEventData e)
        {
            if (!active)
            {
                // 按下之后没移动过就松手 = 一次点击。
                // 这里什么都不做，让 UGUI 照常派发 OnPointerClick（双击也从它来）。
                pressed = null;
                return false;
            }

            EndDrag();
            return true;
        }

        /// <summary>
        /// 双击。注意双击是"按下→松开→按下→松开"两次完整循环：
        /// 中间必然已经走过一轮 StartDrag/EndDrag，所以这里状态机是空闲的，不用管 active。
        /// </summary>
        private bool OnDoubleClick(PointerEventData e)
        {
            if (onItemDoubleClick == null) return false;

            GameItemElement item = ResolveItem(HitObject(e));
            if (item == null) return false;

            return onItemDoubleClick(item);
        }

        private static GameItemElement ResolveItem(GameObject pressed)
        {
            if (pressed == null) return null;
            var node = pressed.GetComponent<TreeNodeRender>();
            if (node == null) return null;
            return node.FindParentElement<GameItemElement>();
        }

        /// <summary>
        /// 取「按下那一刻射线打到的物体」。
        ///
        /// 不能用 e.pointerPress：UGUI 是在 pointerDownHandler 派发【之后】才给它赋值的
        /// （InputSystemUIInputModule.cs:685，StandaloneInputModule 同理），
        /// 所以在本函数所处的 OnPointerDown 里读它永远是 null（或上一次的残留）——
        /// 拖拽起不来就是这个原因。
        /// 按下时刻的正确来源是 pointerPressRaycast：模块在派发前就把它设好了。
        /// </summary>
        private static GameObject HitObject(PointerEventData e)
        {
            if (e == null) return null;
            if (e.pointerPressRaycast.gameObject != null) return e.pointerPressRaycast.gameObject;
            if (e.pointerCurrentRaycast.gameObject != null) return e.pointerCurrentRaycast.gameObject;
            return e.pointerPress;
        }

        /// <summary>拖拽标记成"进行中"，但实际目标已经没了（被销毁 / 引用丢失）。</summary>
        private bool DragStateBroken()
        {
            if (!active) return false;
            if (dragging == null) return true;
            if (dragging.handler == null) return true;
            return dragging.handler.gameObject == null;
        }

        /// <summary>切出窗口时收尾，否则拖拽状态会一直挂着。原版也有同名方法。</summary>
        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) CancelDrag();
        }

        // ─────────── 起拖 ───────────

        private void StartDrag(GameItemElement item, PointerEventData e)
        {
            int maxRemove = item.MaxNumRemove();
            if (maxRemove < 1) return;

            dragging = item;
            active = true;
            pickAmount = maxRemove;

            item.tempShape = item.modifiedShape.Clone();
            item.UpdateFakeReal(pickAmount);
            MoveTo(e.position);

            // 拖起来就把「所有能接收它的容器」标蓝（原版第 7 步）
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] == null || targets[i] == item.parentInventory) continue;
                if (!targets[i].MayHaveValidInventorySlot(item)) continue;
                targets[i].HighlightWholeInventory(RenderHandler.BackgroundColor.Blue);
            }

            RefreshSlot(e.position);
        }

        private void MoveTo(Vector2 screenPosition)
        {
            if (dragging == null) return;
            dragging.SetCenteredPosition(ScreenToOverlayLocal(screenPosition));
        }

        private Vector2 ScreenToOverlayLocal(Vector2 screenPosition)
        {
            var rh = RenderHandler.current;
            if (rh == null || rh.overlayRoot == null) return screenPosition;

            Canvas canvas = rh.windowUICanvas;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rh.overlayRoot.rectTransform, screenPosition, cam, out local))
            {
                return local;
            }
            return screenPosition;
        }

        // ─────────── 出票 + 染色（每帧，不写数据）───────────

        private void RefreshSlot(Vector2 screenPosition)
        {
            if (dragging == null) return;

            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] != null) targets[i].ClearHighlight();
            }

            currentSlot = null;

            // ── 先看指针底下压着哪件物品 ──
            //
            // 这一条必须排在"算格子"之前，而且不能省。
            // 容器层（GameGridInventory.TryInventorySlot）里也有一条同样的判定，但它靠
            // 「拖拽物中心格落在谁的格子上」推：中心格算错一格、目标在别的窗口、
            // 指针落在大件物品的边缘，都会推不出来 —— 而玩家看到的现象全都一样：
            // 扔上去没反应（或者更糟：物品被塞到机器旁边的空格里）。
            // 射线反查问的是同一个问题的直接答案：「我松手时压在哪件东西上」。
            //
            // 它还有个额外好处：不关心目标属于哪个容器。以后机器摆进场景里、
            // 或者有一个没接进 targets 的窗口，这条路照样通。
            hoverItem = ItemUnderPointer(screenPosition);
            if (hoverItem != null)
            {
                IItemInteraction action = ItemInteractions.Find(dragging, hoverItem);
                if (action != null)
                {
                    currentSlot = MakeActionSlot(dragging, hoverItem, action);
                    if (currentSlot.inventory != null)
                    {
                        currentSlot.inventory.HighlightSlot(currentSlot, validColor, true);
                    }
                    return;
                }
            }

            SlotMarker best = null;

            for (int i = 0; i < targets.Count; i++)
            {
                GameInventory inventory = targets[i];
                if (inventory == null) continue;

                SlotMarker slot = inventory.TryInventorySlot(
                    dragging, pickAmount, screenPosition, dragging.tempShape, null);

                if (slot != null && slot.IsValid() &&
                    slot.priority >= (best != null ? best.priority : int.MinValue))
                {
                    best = slot;
                }
            }

            currentSlot = best;
            if (best != null)
            {
                best.inventory.HighlightSlot(best, validColor, true);
            }
            else if (dragging.parentInventory != null)
            {
                // 没地方放：把原位置标红，让人知道「松手会弹回去」
                SlotMarker home = dragging.parentInventory.TryInventorySlot(
                    dragging, pickAmount, Vector2.negativeInfinity, dragging.tempShape, null);
                if (home != null && home.itemGridShape != null)
                {
                    dragging.parentInventory.HighlightSlot(home, invalidColor, true);
                }
            }
        }

        /// <summary>
        /// 拼一张「对某件物品做一件事」的票。
        ///
        /// 不带数量：动作票不靠 numTransfer 表达能做多少 —— 倒液体改的是两件物品的液体数据、
        /// 探针只读不写、装机器由 MachineJobs.TryPut 自己搬，
        /// 所以 <see cref="SlotMarker.numTransfer"/> 留 0，靠 interaction 非空表示有效。
        ///
        /// itemGridShape 填**目标**的形状：高亮只认这个字段，换成目标的形状就自动
        /// 沿着那件东西的外轮廓亮起来，渲染层一行都不用改。
        /// </summary>
        private static SlotMarker MakeActionSlot(GameItem source, GameItem target, IItemInteraction action)
        {
            return new SlotMarker
            {
                item = source,
                inventory = target.parentInventory,
                interaction = action,
                targetItem = target,
                itemGridShape = target.modifiedShape,
                priority = int.MaxValue,
            };
        }

        /// <summary>
        /// 指针底下那件物品。用 RaycastElement 而不是 RaycastFindParentElement：
        /// 前者在"命中的节点不属于该类型"时会继续往下找，后者第一个命中就返回 ——
        /// 而排在最上面的往往是拖拽副本（它挂在 overlayRoot 上，不属于任何物品），
        /// 用后者会立刻拿到 null，永远看不到下面那件真东西。
        /// </summary>
        private GameItemElement ItemUnderPointer(Vector2 screenPosition)
        {
            GameItemElement hit = RenderHandler.RaycastElement<GameItemElement>(screenPosition);
            if (hit == null || ReferenceEquals(hit, dragging)) return null;
            return hit;
        }

        // ─────────── 松手 ───────────

        private void EndDrag()
        {
            GameItemElement item = dragging;
            SlotMarker slot = currentSlot;

            active = false;
            dragging = null;
            currentSlot = null;
            pressed = null;
            hoverItem = null;

            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] != null) targets[i].ClearHighlight();
            }
            if (item == null) return;

            int moved = 0;
            if (slot != null && slot.IsValid())
            {
                moved = slot.TryAcceptOnce();
            }

            // 不管成没成，副本收回去、本体恢复显示
            item.UpdateFakeReal(0);
            item.Validate();

            if (moved < 1)
            {
                // 落空：位置没变，什么都不用做（数据从未被改过，这是出票机制的好处）。
                // 但声音要分两种：拖到格子却放不进 = 被拒绝；拖到空白处松手 = 放回原位。
                PlayAudio(slot != null && slot.IsValid() ? "Item_Deny" : "Item_Drop");
                return;
            }

            if (onTransferApplied != null && slot.interaction is PourLiquidInteraction)
                onTransferApplied(item, moved);

            PlayAudio("Item_Place");
        }

        /// <summary>音效钩子没接就静默 —— 逻辑层不认识"声音"这回事。</summary>
        private void PlayAudio(string eventName)
        {
            if (onAudioEvent != null) onAudioEvent(eventName);
        }

        public void CancelDrag()
        {
            // 没起拖时也要清候选：切出窗口 / 关屏幕之后，那个"按下过"的状态不能留到下一次
            pressed = null;
            hoverItem = null;
            if (!active) return;

            GameItemElement item = dragging;
            active = false;
            dragging = null;
            currentSlot = null;

            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] != null) targets[i].ClearHighlight();
            }
            if (item != null)
            {
                item.UpdateFakeReal(0);
                item.Validate();
            }
        }

        // ─────────── 旋转（键盘 / 外部调用）───────────

        public void RotateCW() { ApplyRotate(0); }
        public void RotateCCW() { ApplyRotate(1); }
        public void Rotate180() { ApplyRotate(2); }
        public void FlipX() { ApplyRotate(3); }
        public void FlipY() { ApplyRotate(4); }

        private void ApplyRotate(int mode)
        {
            if (!active || dragging == null) return;

            switch (mode)
            {
                case 1: dragging.RotCCW(); break;
                case 2: dragging.Rot180(); break;
                case 3: dragging.FlipX(); break;
                case 4: dragging.FlipY(); break;
                default: dragging.RotCW(); break;
            }

            // 姿态变了，落点要重算
            MoveTo(lastPointer);
            RefreshSlot(lastPointer);
        }

        public void SetPickAmount(int amount)
        {
            if (!active || dragging == null) return;
            pickAmount = Mathf.Clamp(amount, 1, Mathf.Max(1, dragging.MaxNumRemove()));
            dragging.UpdateFakeReal(pickAmount);
        }

        /// <summary>
        /// R 顺时针 / T 逆时针 / F 左右翻 / Esc 取消。
        /// 工程是 Active Input Handling = Input System Package (New)，
        /// 所以这里优先走新输入；老输入可用时走 Input.GetKeyDown。
        /// 两个宏都可能同时定义，用 elif 避免写出两个 Update 拖慢每帧。
        /// </summary>
#if ENABLE_INPUT_SYSTEM
        private void Update()
        {
            if (!active) return;

            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null) return;

            if (keyboard.rKey.wasPressedThisFrame) ApplyRotate(0);
            else if (keyboard.tKey.wasPressedThisFrame) ApplyRotate(1);
            else if (keyboard.fKey.wasPressedThisFrame) ApplyRotate(3);
            else if (keyboard.escapeKey.wasPressedThisFrame) CancelDrag();
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        private void Update()
        {
            if (!active) return;

            if (Input.GetKeyDown(KeyCode.R)) ApplyRotate(0);
            else if (Input.GetKeyDown(KeyCode.T)) ApplyRotate(1);
            else if (Input.GetKeyDown(KeyCode.F)) ApplyRotate(3);
            else if (Input.GetKeyDown(KeyCode.Escape)) CancelDrag();
        }
#endif
    }
}
