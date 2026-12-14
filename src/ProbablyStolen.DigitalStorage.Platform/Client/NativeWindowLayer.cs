using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Puts a custom window on the native window layer and keeps native item drags working over it; shared by the terminal
/// and the partition editor.
/// </summary>
internal static class NativeWindowLayer
{
    /// <summary>
    /// Moves the window under a private viewport in <c>RenderHandler.windowRoot</c>. Native dragged ghosts and lore are
    /// drawn in <c>overlayRoot</c>, above that layer, so a dragged item stays visible over the window instead of being
    /// covered by it. The window stays at native scale; if it exceeds the viewport, the screen edge crops the overflow.
    /// Returns the viewport, or null when the native layer is unavailable and the window is unchanged.
    /// </summary>
    /// <param name="window">The window to move.</param>
    /// <param name="viewportName">The viewport object name.</param>
    /// <param name="back">Returns whether this window handled one back action.</param>
    /// <param name="diagnostics">Records the window size and position, or null.</param>
    /// <param name="raised">
    /// Whether the window joins the raised layer of focused native windows. A native window that gains focus moves to
    /// <c>FloatingWindowRoot</c> on a canvas above <c>windowRoot</c> (UIFamilyLayer.BringWindowsToFront/Adopt), so a
    /// window opened from it would otherwise open behind it. In that root both order by sibling: this window opens in
    /// front, and a click on either brings it forward (the drag handler's <c>moveFrontObjects</c>, PixelWindow.ToFront).
    /// Falls back to <c>windowRoot</c> before the raised layer exists.
    /// </param>
    /// <param name="leftExtent">
    /// Design width drawn left of the window outside its frame (the left dock), fitted and clamped with it.
    /// </param>
    /// <param name="rightExtent">Design width drawn right of the window outside its frame (the right dock).</param>
    internal static RectTransform? Attach(CustomUIWindow window, string viewportName, Func<bool> back, TerminalDiagnostics? diagnostics = null,
        bool raised = false, float leftExtent = 0f, float rightExtent = 0f)
    {
        var native = RenderHandler.current;
        if (window == null || native == null || native.windowRoot == null) return null;
        var parent = (raised ? RaisedRoot() : null) ?? native.windowRoot.rectTransform;
        var viewport = UiComponentFactory.CreateRect(viewportName);
        viewport.SetParent(parent, false);
        viewport.SetAsLastSibling();
        viewport.anchorMin = viewport.anchorMax = viewport.pivot = new Vector2(0.5f, 0.5f);
        window.root.transform.SetParent(viewport, false);
        window.Rect.anchorMin = window.Rect.anchorMax = window.Rect.pivot = new Vector2(0.5f, 0.5f);
        window.Rect.anchoredPosition = Vector2.zero;

        // UIDragHandler.Awake creates one CanvasGroup per component, so release its owned group with the old handler.
        var previousDrag = window.root.GetComponent<UIDragHandler>();
        if (previousDrag != null)
        {
            previousDrag.enabled = false;
            var previousGroup = previousDrag.GetComponent<CanvasGroup>();
            Object.DestroyImmediate(previousDrag);
            if (previousGroup != null) Object.DestroyImmediate(previousGroup);
        }

        var drag = window.root.AddComponent<UIDragHandler>();
        // so the drag handler does not clamp. NativeWindowSizer keeps the window at native scale and repositions it
        // against the viewport; oversized content is naturally cropped by the screen boundary.
        drag.ignoreClamp = true;
        drag.moveFrontObjects = new List<GameObject> { viewport.gameObject };
        if (window.frame != null) window.frame.dragHandle = drag;
        window.root.AddComponent<NativeWindowSizer>().Initialize(viewport, diagnostics, leftExtent, rightExtent);
        window.root.AddComponent<RaiseOnPress>().Initialize(window, viewport, back);
        return viewport;
    }

    internal static bool IsFocused(CustomUIWindow window) => WindowBackBridge.IsFocused(window);

    /// <summary>
    /// Gets whether a press this frame lands on the window itself. Native windows act on the press that brings them to
    /// the front; the focus stamp is updated by a component whose Update may run after the press is read.
    /// </summary>
    internal static bool IsPressedOnTop(CustomUIWindow window)
    {
        if (window?.root == null || EventSystem.current == null ||
            !(Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2))) return false;
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, hits);
        return hits.Count > 0 && hits[0].gameObject != null && hits[0].gameObject.transform.IsChildOf(window.root.transform);
    }

    internal static void Detach(CustomUIWindow? window)
    {
        if (window?.root != null)
        {
            window.root.GetComponent<RaiseOnPress>()?.Release();
            window.root.GetComponent<TerminalDragBlocks>()?.Release();
        }
    }

    internal static void FitTerminalWindow(CustomUIWindow window) => window.root.GetComponent<NativeWindowSizer>()?.Apply();

    internal static void SetTerminalDockExtents(CustomUIWindow window, float left, float right) =>
        window.root.GetComponent<NativeWindowSizer>()?.SetDockExtents(left, right);

    internal static void FocusTerminalWindow(CustomUIWindow window)
    {
        window.frame?.dragHandle?.MoveFront();
        window.root.GetComponent<RaiseOnPress>()?.Focus();
    }

    internal static void RebindTerminalDrag(CustomUIWindow window)
    {
        if (window?.root == null) return;
        window.root.GetComponent<TerminalDragBlocks>()?.Rebind();
    }

    private static RectTransform? RaisedRoot() =>
        UIFamilyLayer.RaisedCanvas == null ? null : UIFamilyLayer.RaisedCanvas.transform.Find("FloatingWindowRoot") as RectTransform;

    /// <summary>
    /// Adds a transparent native render node behind the window's controls. RenderHandler skips ordinary graphics, so
    /// without it the native drag search passes through the window to the inventory behind it; the node is not an
    /// inventory, so nothing can be placed on it. It stays behind the controls: native event interfaces on input or
    /// button children would steal their events.
    /// </summary>
    internal static TreeNodeRender AttachInputShield(CustomUIWindow window, string name) =>
        AttachInputShield(window.Rect, name);

    /// <summary>
    /// Adds the same shield behind the controls of <paramref name="area"/>, for parts drawn outside the window frame
    /// such as the terminal's dock and selection panel.
    /// </summary>
    internal static TreeNodeRender AttachInputShield(RectTransform area, string name)
    {
        var shield = TreeNodeRender.InstantiateAsRoot(area);
        shield.gameObject.name = name;
        shield.rectTransform.anchorMin = Vector2.zero;
        shield.rectTransform.anchorMax = Vector2.one;
        shield.rectTransform.offsetMin = shield.rectTransform.offsetMax = Vector2.zero;
        shield.rectTransform.SetAsFirstSibling();
        shield.image.sprite = null;
        shield.image.color = new Color(0f, 0f, 0f, 0.004f);
        shield.image.raycastTarget = true;
        // Render node prefabs start with the Image disabled; GraphicRaycaster skips disabled graphics.
        shield.image.enabled = true;
        shield.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        return shield;
    }

    /// <summary>
    /// Keeps pointer drags that start on <paramref name="target"/> from moving the window. A draggable window's
    /// <c>UIDragHandler</c> sits on its root (CustomWindowFrame.Create), and Unity sends a drag to the nearest
    /// object that handles it, so a control without drag handlers would drag the whole window.
    /// </summary>
    internal static void BlockWindowDrag(GameObject target)
    {
        if (target != null && target.GetComponent<WindowDragBlocker>() == null) target.AddComponent<WindowDragBlocker>();
    }

    internal static void RestrictTerminalDrag(CustomUIWindow window, TreeNodeRender shield, Func<Vector2, bool> isMoveArea) =>
        window.root.AddComponent<TerminalDragBlocks>().Initialize(window, shield, isMoveArea);

    /// <summary>Accepts presses in the content's vertical span, including the side margins inside the window.</summary>
    internal static bool AllowsTerminalContentGesture(CustomUIWindow window, RectTransform content, Vector2 point,
        Camera? camera)
    {
        if (!RectTransformUtility.RectangleContainsScreenPoint(window.Rect, point, camera) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(content, point, camera, out var local)) return false;
        var rect = content.rect;
        return local.y >= rect.yMin && local.y <= rect.yMax && AllowsTerminalGesture(window, point);
    }

    internal static bool AllowsTerminalGesture(CustomUIWindow window, Vector2 point)
    {
        if (EventSystem.current == null) return false;
        var blocks = window.root.GetComponent<TerminalDragBlocks>();
        if (blocks != null && blocks.IsMoveArea(point)) return false;
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
        return hits.Count > 0 && hits[0].gameObject != null &&
            hits[0].gameObject.transform.IsChildOf(window.root.transform) &&
            !TerminalContentInputShield.Blocks(hits[0].gameObject.transform);
    }

    private sealed class TerminalDragBlocks : MonoBehaviour
    {
        private CustomUIWindow? _window;
        private TreeNodeRender? _shield;
        private Func<Vector2, bool>? _isMoveArea;
        private ShieldWindowDrag? _shieldDrag;

        internal void Initialize(CustomUIWindow window, TreeNodeRender shield, Func<Vector2, bool> isMoveArea)
        {
            _window = window;
            _shield = shield;
            _isMoveArea = isMoveArea;
            _shieldDrag = shield.gameObject.AddComponent<ShieldWindowDrag>();
            _shieldDrag.Initialize(window.root.GetComponent<UIDragHandler>(), IsMoveArea);
        }

        internal bool IsMoveArea(Vector2 point) => _isMoveArea?.Invoke(point) == true;

        private void LateUpdate() => Rebind();

        internal void Rebind()
        {
            if (_window == null || _shield == null) return;
            foreach (var graphic in _window.root.GetComponentsInChildren<Graphic>(false))
            {
                var node = graphic.transform;
                if (node == transform || node == _shield.transform || node.IsChildOf(_shield.transform)) continue;
                var header = _window.frame?.titleText?.transform.parent;
                var close = _window.frame?.closeButton?.transform;
                if (header != null && (node == header || node.IsChildOf(header)) &&
                    (close == null || node != close && !node.IsChildOf(close))) continue;
                var current = node;
                var hasOwnDrag = false;
                while (current != null && current != transform)
                {
                    if (current.GetComponent<IDragHandler>() != null) { hasOwnDrag = true; break; }
                    current = current.parent;
                }
                if (!hasOwnDrag) BlockWindowDrag(graphic.gameObject);
            }
        }

        internal void Release()
        {
            enabled = false;
            if (_shieldDrag != null) _shieldDrag.Release();
            _shieldDrag = null;
            _isMoveArea = null;
            _window = null;
            _shield = null;
        }
    }

    // The native shield must stay hittable over the frame. When it receives a frame drag, it owns the Unity events
    // and forwards them to the same handler that moves the window from its title bar.
    private sealed class ShieldWindowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private UIDragHandler? _drag;
        private Func<Vector2, bool>? _isMoveArea;
        private int? _pointerId;

        internal void Initialize(UIDragHandler? drag, Func<Vector2, bool> isMoveArea)
        {
            _drag = drag;
            _isMoveArea = isMoveArea;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _pointerId.HasValue ||
                _drag == null || !_drag.isActiveAndEnabled || !_drag.CanDrag() ||
                ItemMouseDragHandler.current?.IsDraggingItem == true ||
                ItemMultiSelectHandler.current?.IsGroupDragging == true ||
                _isMoveArea?.Invoke(eventData.pressPosition) != true) return;

            _drag.OnBeginDrag(eventData);
            _pointerId = eventData.pointerId;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_pointerId == eventData.pointerId && _drag != null && _drag.isActiveAndEnabled)
                _drag.OnDrag(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_pointerId != eventData.pointerId) return;
            _pointerId = null;
            if (_drag != null && _drag.isActiveAndEnabled) _drag.OnEndDrag(eventData);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) _pointerId = null;
        }

        private void OnDisable() => _pointerId = null;

        internal void Release()
        {
            enabled = false;
            _drag = null;
            _isMoveArea = null;
        }
    }

    /// <summary>
    /// Brings the window forward when a press lands anywhere on it, as a native window comes to the front on any click
    /// (PixelWindow.ToFront). The drag handler alone raises it only for presses on the frame, since buttons and slots
    /// take the pointer press event themselves.
    /// </summary>
    private sealed class RaiseOnPress : MonoBehaviour
    {
        private readonly List<RaycastResult> _hits = new();
        private RectTransform? _viewport;
        private WindowBackBridge.WindowRegistration? _registration;

        internal void Initialize(CustomUIWindow window, RectTransform viewport, Func<bool> back)
        {
            _viewport = viewport;
            _registration = (WindowBackBridge.WindowRegistration)WindowBackBridge.Register(window, viewport, back);
        }

        internal void Focus() => _registration?.Focus();

        internal void Release()
        {
            _registration?.Dispose();
            _registration = null;
        }

        private void OnDestroy() => Release();

        private void Update()
        {
            if (_viewport == null || !Input.GetMouseButtonDown(0) || EventSystem.current == null) return;
            _hits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, _hits);
            // Only the topmost hit counts: a press on a window lying over this one belongs to that window.
            if (_hits.Count > 0 && _hits[0].gameObject.transform.IsChildOf(transform)) _registration?.Focus();
        }
    }

    private sealed class WindowDragBlocker : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public void OnBeginDrag(PointerEventData eventData)
        {
        }

        public void OnDrag(PointerEventData eventData)
        {
        }

        public void OnEndDrag(PointerEventData eventData)
        {
        }
    }
}
