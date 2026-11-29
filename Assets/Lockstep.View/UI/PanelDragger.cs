using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>
    /// Lets the player drag a panel by a handle (the panel itself, or its title bar). A drag only
    /// starts once the pointer has moved a few pixels, so clicks on chips and rows still work,
    /// and it never starts on a button, slider, text field or scroll bar.
    /// <para>
    /// Panels laid out by flexbox (centred dialogs, the status box) are switched to absolute
    /// positioning where they stand on their first drag; <see cref="ResetAll"/> puts every panel
    /// back where the layout had it.
    /// </para>
    /// </summary>
    public sealed class PanelDragger : PointerManipulator
    {
        const float Threshold = 4f;
        /// <summary>How much of a panel must stay on screen.</summary>
        const float KeepVisible = 60f;

        static readonly List<PanelDragger> all = new List<PanelDragger>();

        readonly VisualElement panel;
        Vector2 down, startPos;
        /// <summary>The panel's offset in its parent since it was freed (resolvedStyle lags a layout pass).</summary>
        Vector2 offset;
        bool pressed, dragging, freed;
        int pointerId;

        // The panel's own inline layout before its first drag, for ResetAll.
        StyleEnum<Position> savedPosition;
        StyleLength savedLeft, savedTop, savedRight, savedBottom, savedWidth, savedMarginLeft, savedMarginTop;
        StyleTranslate savedTranslate;

        public PanelDragger(VisualElement panel)
        {
            this.panel = panel;
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
            all.Add(this);
        }

        /// <summary>Makes <paramref name="panel"/> draggable by <paramref name="handle"/> (default: the panel itself).</summary>
        public static void Attach(VisualElement panel, VisualElement handle = null)
        {
            if (panel == null) return;
            (handle ?? panel).AddManipulator(new PanelDragger(panel));
        }

        /// <summary>Every dragged panel back to its place in the layout.</summary>
        public static void ResetAll()
        {
            foreach (PanelDragger d in all) d.Reset();
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(OnDown);
            // Once the pointer is captured, moves and the release come straight to the handle.
            target.RegisterCallback<PointerMoveEvent>(OnMove);
            target.RegisterCallback<PointerUpEvent>(OnUp);
            target.RegisterCallback<PointerCaptureOutEvent>(_ => { if (dragging) End(); });
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(OnDown);
            target.UnregisterCallback<PointerMoveEvent>(OnMove);
            target.UnregisterCallback<PointerUpEvent>(OnUp);
            StopWatching();
        }

        static bool OnControl(VisualElement e, VisualElement stop)
        {
            for (; e != null && e != stop; e = e.parent)
                if (e is Button || e is TextField || e is Slider || e is Scroller || e is Toggle || e is CodeEditor) return true;
            return false;
        }

        VisualElement watched;

        /// <summary>
        /// A press on the handle starts watching the whole panel tree: pointer moves go to
        /// whatever is under the pointer, and a quick first move can already be off the handle.
        /// </summary>
        void OnDown(PointerDownEvent e)
        {
            if (!CanStartManipulation(e) || OnControl(e.target as VisualElement, target) || target.panel == null) return;
            pressed = true;
            down = e.position;
            pointerId = e.pointerId;
            StopWatching();
            watched = target.panel.visualTree;
            watched.RegisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
            watched.RegisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
        }

        void StopWatching()
        {
            if (watched == null) return;
            watched.UnregisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
            watched.UnregisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
            watched = null;
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!pressed || e.pointerId != pointerId) return;
            if ((e.pressedButtons & 1) == 0)
            {
                End();
                return;
            }
            Vector2 delta = (Vector2)e.position - down;
            if (!dragging)
            {
                if (delta.magnitude < Threshold) return;
                Free();
                startPos = offset;
                dragging = true;
                target.CapturePointer(pointerId);
            }
            Place(startPos + delta);
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != pointerId) return;
            bool wasDragging = dragging;
            End();
            if (wasDragging) e.StopPropagation();
        }

        void End()
        {
            pressed = false;
            dragging = false;
            if (target.HasPointerCapture(pointerId)) target.ReleasePointer(pointerId);
            StopWatching();
        }
        /// <summary>Switches the panel to absolute positioning exactly where it is now.</summary>
        void Free()
        {
            if (freed || panel.parent == null) return;
            freed = true;
            savedPosition = panel.style.position;
            savedLeft = panel.style.left;
            savedTop = panel.style.top;
            savedRight = panel.style.right;
            savedBottom = panel.style.bottom;
            savedWidth = panel.style.width;
            savedMarginLeft = panel.style.marginLeft;
            savedMarginTop = panel.style.marginTop;
            savedTranslate = panel.style.translate;

            Rect now = panel.worldBound, inside = panel.parent.worldBound;
            panel.style.position = Position.Absolute;
            panel.style.translate = new Translate(0, 0);
            panel.style.marginLeft = 0;
            panel.style.marginTop = 0;
            panel.style.right = StyleKeyword.Auto;
            panel.style.bottom = StyleKeyword.Auto;
            panel.style.width = now.width;
            offset = new Vector2(now.x - inside.x, now.y - inside.y);
            panel.style.left = offset.x;
            panel.style.top = offset.y;
        }

        /// <summary>
        /// Sets the panel's offset in its parent, kept on screen. The limits are the whole
        /// screen, not the parent, which for some panels is a small container.
        /// </summary>
        void Place(Vector2 pos)
        {
            Rect screen = panel.panel.visualTree.worldBound, parentWorld = panel.parent.worldBound;
            float w = panel.resolvedStyle.width;
            float x = Mathf.Clamp(parentWorld.x + pos.x, screen.xMin + KeepVisible - w, Mathf.Max(screen.xMin, screen.xMax - KeepVisible));
            float y = Mathf.Clamp(parentWorld.y + pos.y, screen.yMin, Mathf.Max(screen.yMin, screen.yMax - 30f));
            offset = new Vector2(x - parentWorld.x, y - parentWorld.y);
            panel.style.left = offset.x;
            panel.style.top = offset.y;
        }

        void Reset()
        {
            if (!freed) return;
            freed = false;
            panel.style.position = savedPosition;
            panel.style.left = savedLeft;
            panel.style.top = savedTop;
            panel.style.right = savedRight;
            panel.style.bottom = savedBottom;
            panel.style.width = savedWidth;
            panel.style.marginLeft = savedMarginLeft;
            panel.style.marginTop = savedMarginTop;
            panel.style.translate = savedTranslate;
        }
    }
}
