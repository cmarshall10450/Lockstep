using System;
using Lockstep.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>
    /// A floating window with one robot's code: a coloured title bar to drag it by, the code
    /// editor, that robot's compile errors, and a grip in the corner to resize it.
    /// </summary>
    public sealed class RobotWindow : VisualElement
    {
        public const float MinWidth = 300f, MinHeight = 200f;

        public event Action<string> Changed;
        public event Action RunRequested;
        public event Action Closed;

        public int Robot { get; }
        public CodeEditor Editor { get; }

        readonly Label lineLabel;
        readonly ScrollView diagnostics;

        public RobotWindow(int robot, Color color, Font codeFont)
        {
            Robot = robot;
            AddToClassList("robot-window");
            style.borderTopColor = color;

            var header = new VisualElement();
            header.AddToClassList("robot-window__header");
            var swatch = new VisualElement();
            swatch.AddToClassList("robot-window__swatch");
            swatch.style.backgroundColor = color;
            header.Add(swatch);
            var title = new Label("Robot " + (robot + 1));
            title.AddToClassList("robot-window__title");
            header.Add(title);
            lineLabel = new Label();
            lineLabel.AddToClassList("robot-window__line");
            header.Add(lineLabel);
            var close = new Button(() => { Hide(); Closed?.Invoke(); }) { text = "×", tooltip = "Close (click the robot to reopen)" };
            close.AddToClassList("robot-window__close");
            header.Add(close);
            header.AddManipulator(new WindowDragger(this));
            Add(header);

            Editor = new CodeEditor();
            Editor.SetFont(codeFont);
            Editor.Changed += text => Changed?.Invoke(text);
            Editor.RunRequested += () => RunRequested?.Invoke();
            Add(Editor);

            diagnostics = new ScrollView();
            diagnostics.AddToClassList("robot-window__diagnostics");
            Add(diagnostics);

            var grip = new VisualElement { tooltip = "Drag to resize" };
            grip.AddToClassList("robot-window__grip");
            grip.AddManipulator(new WindowResizer(this));
            Add(grip);

            // Clicking anywhere in a window brings it in front of the others.
            RegisterCallback<PointerDownEvent>(_ => BringToFront(), TrickleDown.TrickleDown);
        }

        public bool IsOpen => resolvedStyle.display != DisplayStyle.None && style.display != DisplayStyle.None;

        public void Show()
        {
            style.display = DisplayStyle.Flex;
            BringToFront();
        }

        public void Hide() => style.display = DisplayStyle.None;

        public void Place(Rect rect)
        {
            style.left = rect.x;
            style.top = rect.y;
            style.width = rect.width;
            style.height = rect.height;
        }

        public Rect Rect => new Rect(resolvedStyle.left, resolvedStyle.top, resolvedStyle.width, resolvedStyle.height);

        public void SetRunningLine(int line, Color band)
        {
            lineLabel.text = line > 0 ? "line " + line : "";
            Editor.SetRunningLine(line, band);
        }

        /// <summary>This robot's errors under its code: squiggles in the editor and a clickable list.</summary>
        public void SetDiagnostics(Diagnostic[] list)
        {
            Editor.SetDiagnostics(list);
            diagnostics.Clear();
            diagnostics.style.display = list.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (Diagnostic d in list)
            {
                Diagnostic diag = d;
                var row = new VisualElement();
                row.AddToClassList("diagnostic");
                var where = new Label("Line " + d.Line);
                where.AddToClassList("diagnostic__where");
                row.Add(where);
                var message = new Label(d.Message);
                message.AddToClassList("diagnostic__message");
                row.Add(message);
                row.RegisterCallback<ClickEvent>(_ => Editor.Select(diag.Line, diag.Column, diag.Length));
                diagnostics.Add(row);
            }
        }

        /// <summary>Keeps at least the title bar inside the parent, so a window can't be lost off-screen.</summary>
        internal void ClampToParent()
        {
            if (parent == null) return;
            Rect area = parent.contentRect;
            float w = resolvedStyle.width, left = resolvedStyle.left, top = resolvedStyle.top;
            style.left = Mathf.Clamp(left, 80f - w, Mathf.Max(0f, area.width - 80f));
            style.top = Mathf.Clamp(top, 0f, Mathf.Max(0f, area.height - 36f));
        }
    }

    /// <summary>Drags a window by its title bar.</summary>
    sealed class WindowDragger : PointerManipulator
    {
        readonly RobotWindow window;
        Vector2 start;
        Vector2 startPos;
        bool active;

        public WindowDragger(RobotWindow window)
        {
            this.window = window;
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(OnDown);
            target.RegisterCallback<PointerMoveEvent>(OnMove);
            target.RegisterCallback<PointerUpEvent>(OnUp);
            target.RegisterCallback<PointerCaptureOutEvent>(_ => active = false);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(OnDown);
            target.UnregisterCallback<PointerMoveEvent>(OnMove);
            target.UnregisterCallback<PointerUpEvent>(OnUp);
        }

        void OnDown(PointerDownEvent e)
        {
            if (!CanStartManipulation(e) || e.target is Button) return;
            start = e.position;
            startPos = new Vector2(window.resolvedStyle.left, window.resolvedStyle.top);
            active = true;
            target.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!active || !target.HasPointerCapture(e.pointerId)) return;
            Vector2 delta = (Vector2)e.position - start;
            window.style.left = startPos.x + delta.x;
            window.style.top = startPos.y + delta.y;
            window.ClampToParent();
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (!active || !target.HasPointerCapture(e.pointerId)) return;
            active = false;
            target.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }
    }

    /// <summary>Resizes a window from the grip in its bottom-right corner.</summary>
    sealed class WindowResizer : PointerManipulator
    {
        readonly RobotWindow window;
        Vector2 start;
        Vector2 startSize;
        bool active;

        public WindowResizer(RobotWindow window)
        {
            this.window = window;
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(OnDown);
            target.RegisterCallback<PointerMoveEvent>(OnMove);
            target.RegisterCallback<PointerUpEvent>(OnUp);
            target.RegisterCallback<PointerCaptureOutEvent>(_ => active = false);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(OnDown);
            target.UnregisterCallback<PointerMoveEvent>(OnMove);
            target.UnregisterCallback<PointerUpEvent>(OnUp);
        }

        void OnDown(PointerDownEvent e)
        {
            if (!CanStartManipulation(e)) return;
            start = e.position;
            startSize = new Vector2(window.resolvedStyle.width, window.resolvedStyle.height);
            active = true;
            target.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!active || !target.HasPointerCapture(e.pointerId)) return;
            Vector2 delta = (Vector2)e.position - start;
            window.style.width = Mathf.Max(RobotWindow.MinWidth, startSize.x + delta.x);
            window.style.height = Mathf.Max(RobotWindow.MinHeight, startSize.y + delta.y);
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (!active || !target.HasPointerCapture(e.pointerId)) return;
            active = false;
            target.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }
    }
}
