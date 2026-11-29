using System;
using System.Collections.Generic;
using Lockstep.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>
    /// Code editor for one robot's program. A multiline TextField does the editing with its own
    /// text made transparent; under it, lined up with the field's text, sit a syntax-coloured copy
    /// of the source, a band on the line the robot is running, and squiggles under compile errors.
    /// A gutter on the left numbers the lines.
    /// </summary>
    public sealed class CodeEditor : VisualElement
    {
        const string Indent = "  ";

        public event Action<string> Changed;

        /// <summary>When on (a workshop tool), clicking a line number sets or clears a breakpoint.</summary>
        public bool BreakpointsEnabled
        {
            get => breakpointsEnabled;
            set
            {
                breakpointsEnabled = value;
                gutter.pickingMode = value ? PickingMode.Position : PickingMode.Ignore;
                RefreshBreakpoints();
            }
        }

        /// <summary>Lines with a breakpoint (1-based).</summary>
        public IReadOnlyCollection<int> Breakpoints => breakpoints;

        readonly HashSet<int> breakpoints = new HashSet<int>();
        bool breakpointsEnabled;

        readonly ScrollView scroll;
        readonly VisualElement gutter;
        readonly VisualElement stack;
        readonly VisualElement lineBand;
        readonly VisualElement squiggles;
        readonly Label coloured;
        readonly TextField input;
        readonly List<Label> lineNumbers = new List<Label>();

        TextElement textElement;
        LevelDef level;
        Diagnostic[] diagnostics = new Diagnostic[0];
        int runningLine;
        Vector2 textOrigin;
        float lineHeight = 18f;
        float charWidth = 8f;

        public CodeEditor()
        {
            AddToClassList("code-editor");

            scroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            scroll.AddToClassList("code-scroll");
            Add(scroll);

            var content = new VisualElement();
            content.AddToClassList("code-content");
            scroll.Add(content);

            gutter = new VisualElement { pickingMode = PickingMode.Ignore };
            gutter.AddToClassList("code-gutter");
            content.Add(gutter);

            stack = new VisualElement();
            stack.AddToClassList("code-stack");
            content.Add(stack);

            lineBand = new VisualElement { pickingMode = PickingMode.Ignore };
            lineBand.AddToClassList("code-line-band");
            stack.Add(lineBand);

            squiggles = new VisualElement { pickingMode = PickingMode.Ignore };
            squiggles.AddToClassList("code-squiggles");
            squiggles.generateVisualContent += DrawSquiggles;
            stack.Add(squiggles);

            coloured = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            coloured.AddToClassList("code-text");
            coloured.AddToClassList("code-coloured");
            stack.Add(coloured);

            input = new TextField { multiline = true, selectAllOnFocus = false, selectAllOnMouseUp = false };
            input.AddToClassList("code-input");
            input.RegisterValueChangedCallback(OnInput);
            input.RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            input.RegisterCallback<NavigationMoveEvent>(OnNavigation, TrickleDown.TrickleDown);
            stack.Add(input);

            textElement = input.Q<TextElement>();
            textElement?.AddToClassList("code-text");
            textElement?.RegisterCallback<GeometryChangedEvent>(_ => Relayout());

            // Line height and character width are measured on this hidden label, never on the
            // text field's own text element: measuring sample text there replaces the layout the
            // field uses to place the cursor, and keys typed before the next redraw get lost.
            measurer = new Label { pickingMode = PickingMode.Ignore };
            measurer.AddToClassList("code-text");
            measurer.AddToClassList("code-measurer");
            stack.Add(measurer);

            // A click in the empty space under or beside the code still puts the cursor in it.
            content.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target is VisualElement t && (t == input || input.Contains(t))) return;
                input.Focus();
                int end = input.value.Length;
                input.SelectRange(end, end);
            });
        }

        readonly Label measurer;
        bool measured;

        public string Text => input.value;

        /// <summary>True while the player is typing here, so global shortcuts leave keys alone.</summary>
        public bool HasFocus => input.focusController?.focusedElement is VisualElement focused && (focused == input || input.Contains(focused));

        public void SetFont(Font font)
        {
            if (font == null) return;
            var def = FontDefinition.FromFont(font);
            input.style.unityFontDefinition = def;
            coloured.style.unityFontDefinition = def;
            gutter.style.unityFontDefinition = def;
            measurer.style.unityFontDefinition = def;
            measured = false;
            schedule.Execute(Relayout);
        }

        /// <summary>Editor text size in UI pixels (before the panel's screen scaling).</summary>
        public void SetFontSize(int size)
        {
            input.style.fontSize = size;
            // The field's own (transparent) text element has a font size from its USS class, so
            // it must get the size directly, or the caret drifts away from the coloured text.
            if (textElement != null) textElement.style.fontSize = size;
            coloured.style.fontSize = size;
            measurer.style.fontSize = size;
            measured = false;
            foreach (Label number in lineNumbers) number.style.fontSize = Mathf.Max(9, size - 2);
            gutterFontSize = Mathf.Max(9, size - 2);
            gutter.style.width = 26 + size;
            // Line height and character width change with the font; re-measure once laid out again.
            schedule.Execute(Relayout);
        }

        int gutterFontSize = 13;

        public void SetText(string text, LevelDef forLevel)
        {
            level = forLevel;
            input.SetValueWithoutNotify(Normalise(text));
            scroll.scrollOffset = Vector2.zero;
            Refresh();
        }

        public void SetDiagnostics(Diagnostic[] list)
        {
            diagnostics = list ?? new Diagnostic[0];
            squiggles.MarkDirtyRepaint();
        }

        /// <summary>Highlights the line a robot is on (1-based), or none with 0.</summary>
        public void SetRunningLine(int line, Color color)
        {
            // Called every frame, so only touch styles when something changed.
            if (line == runningLine && color == bandColor) return;
            runningLine = line;
            bandColor = color;
            lineBand.style.backgroundColor = color;
            PlaceLineBand();
        }

        Color bandColor;

        /// <summary>Puts the cursor on a diagnostic and selects the text it covers.</summary>
        public void Select(int line, int column, int length)
        {
            string text = input.value;
            int index = 0;
            for (int l = 1; l < line && index < text.Length; l++)
            {
                int next = text.IndexOf('\n', index);
                if (next < 0) { index = text.Length; break; }
                index = next + 1;
            }
            int start = Mathf.Min(text.Length, index + Mathf.Max(0, column - 1));
            int end = Mathf.Min(text.Length, start + Mathf.Max(1, length));
            input.Focus();
            input.SelectRange(start, end);
            scroll.ScrollTo(lineNumbers.Count >= line && line > 0 ? lineNumbers[line - 1] : (VisualElement)input);
        }

        public void FocusInput() => input.Focus();

        public void ClearBreakpoints()
        {
            breakpoints.Clear();
            RefreshBreakpoints();
        }

        void RefreshBreakpoints()
        {
            for (int i = 0; i < lineNumbers.Count; i++)
                lineNumbers[i].EnableInClassList("code-line-number--break", breakpointsEnabled && breakpoints.Contains(i + 1));
            gutter.tooltip = breakpointsEnabled ? "Click a line number to pause there" : "";
        }

        static string Normalise(string text) => (text ?? string.Empty).Replace("\r\n", "\n").Replace("\t", Indent);

        void OnInput(ChangeEvent<string> evt)
        {
            string text = Normalise(evt.newValue);
            if (text != evt.newValue)
            {
                int cursor = input.cursorIndex;
                input.SetValueWithoutNotify(text);
                input.SelectRange(cursor + 1, cursor + 1);
            }
            Refresh();
            Changed?.Invoke(text);
        }

        /// <summary>
        /// Keys the game uses for running while you type: function keys, and Ctrl with Enter,
        /// [ ] or the up and down arrows. None of them type anything, so code is never changed.
        /// </summary>
        static bool IsRunShortcut(KeyDownEvent evt)
        {
            KeyCode k = evt.keyCode;
            if (k >= KeyCode.F1 && k <= KeyCode.F15) return true;
            if (!(evt.ctrlKey || evt.commandKey)) return false;
            if (k == KeyCode.Return || k == KeyCode.KeypadEnter || k == KeyCode.LeftBracket || k == KeyCode.RightBracket
                || k == KeyCode.UpArrow || k == KeyCode.DownArrow) return true;
            // The character half of Ctrl+[ and Ctrl+] (some layouts send control codes).
            char c = evt.character;
            return c == '[' || c == ']' || c == '\u001b' || c == '\u001d';
        }

        void OnKeyDown(KeyDownEvent evt)
        {
            // Run controls (Ctrl+Enter, Ctrl+[ and so on) are read by the game from the keyboard
            // directly, so they work while typing; here they're only kept away from the text.
            if (IsRunShortcut(evt))
            {
                evt.StopImmediatePropagation();
                focusController?.IgnoreEvent(evt);
                return;
            }
            if (evt.keyCode == KeyCode.Tab || evt.character == '\t')
            {
                evt.StopImmediatePropagation();
                focusController?.IgnoreEvent(evt);
                if (evt.keyCode == KeyCode.Tab && !evt.shiftKey) InsertAtCursor(Indent);
                return;
            }
            // Enter arrives as a key press and then as a '\n' character. We handle the key press
            // and swallow the character, so the new line keeps the indentation.
            if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                evt.StopImmediatePropagation();
                focusController?.IgnoreEvent(evt);
                InsertAtCursor("\n" + NextLineIndent());
                return;
            }
            if (evt.character == '\n' || evt.character == '\r')
            {
                evt.StopImmediatePropagation();
                focusController?.IgnoreEvent(evt);
            }
        }

        /// <summary>The indentation of the line the cursor is on, one level deeper after a REPEAT.</summary>
        string NextLineIndent()
        {
            string value = input.value;
            int cursor = Mathf.Clamp(Mathf.Min(input.cursorIndex, input.selectIndex), 0, value.Length);
            int start = cursor > 0 ? value.LastIndexOf('\n', cursor - 1) + 1 : 0;
            int end = start;
            while (end < cursor && value[end] == ' ') end++;
            string indent = value.Substring(start, end - start);

            string code = value.Substring(end, cursor - end);
            int comment = code.IndexOf(';');
            if (comment >= 0) code = code.Substring(0, comment);
            foreach (string word in code.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries))
            {
                if (word.EndsWith(":")) continue; // a label before the op
                if (word.Equals("REPEAT", System.StringComparison.OrdinalIgnoreCase)) indent += Indent;
                break;
            }
            return indent;
        }

        void OnNavigation(NavigationMoveEvent evt)
        {
            // Tab indents code instead of moving focus to the next control.
            if (evt.direction == NavigationMoveEvent.Direction.Next || evt.direction == NavigationMoveEvent.Direction.Previous)
            {
                evt.StopPropagation();
                focusController?.IgnoreEvent(evt);
            }
        }

        void InsertAtCursor(string text)
        {
            string value = input.value;
            int a = Mathf.Clamp(Mathf.Min(input.cursorIndex, input.selectIndex), 0, value.Length);
            int b = Mathf.Clamp(Mathf.Max(input.cursorIndex, input.selectIndex), 0, value.Length);
            input.value = value.Substring(0, a) + text + value.Substring(b);
            input.SelectRange(a + text.Length, a + text.Length);
        }

        void Refresh()
        {
            coloured.text = SyntaxHighlighter.ToRichText(input.value, level);
            int lines = 1;
            foreach (char c in input.value) if (c == '\n') lines++;
            while (lineNumbers.Count < lines)
            {
                int lineNo = lineNumbers.Count + 1;
                var number = new Label(lineNo.ToString()) { pickingMode = PickingMode.Position };
                number.AddToClassList("code-line-number");
                number.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (!breakpointsEnabled) return;
                    if (!breakpoints.Remove(lineNo)) breakpoints.Add(lineNo);
                    RefreshBreakpoints();
                    e.StopPropagation(); // don't move the cursor to the end of the code
                });
                number.style.fontSize = gutterFontSize;
                gutter.Add(number);
                lineNumbers.Add(number);
            }
            for (int i = 0; i < lineNumbers.Count; i++)
                lineNumbers[i].style.display = i < lines ? DisplayStyle.Flex : DisplayStyle.None;
            Relayout();
        }

        /// <summary>Lines the overlays up with where the text field actually draws its text.</summary>
        void Relayout()
        {
            if (textElement == null || float.IsNaN(textElement.layout.width)) return;

            if (!measured)
            {
                Vector2 size1 = measurer.MeasureTextSize("M", 0, MeasureMode.Undefined, 0, MeasureMode.Undefined);
                Vector2 size2 = measurer.MeasureTextSize("M\nM", 0, MeasureMode.Undefined, 0, MeasureMode.Undefined);
                Vector2 size10 = measurer.MeasureTextSize("MMMMMMMMMM", 0, MeasureMode.Undefined, 0, MeasureMode.Undefined);
                if (size2.y - size1.y > 1f) lineHeight = size2.y - size1.y;
                if (size10.x > 1f) charWidth = size10.x / 10f;
                measured = size2.y - size1.y > 1f;
            }

            Rect content = textElement.contentRect;
            Vector2 origin = stack.WorldToLocal(textElement.LocalToWorld(content.position));
            if ((origin - textOrigin).sqrMagnitude > 0.01f)
            {
                textOrigin = origin;
                coloured.style.left = origin.x;
                coloured.style.top = origin.y;
                gutter.style.paddingTop = origin.y;
            }
            foreach (Label number in lineNumbers) number.style.height = lineHeight;
            PlaceLineBand();
            squiggles.MarkDirtyRepaint();
        }

        void PlaceLineBand()
        {
            bool show = runningLine > 0 && runningLine <= lineNumbers.Count;
            lineBand.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show)
            {
                lineBand.style.top = textOrigin.y + (runningLine - 1) * lineHeight;
                lineBand.style.height = lineHeight;
            }
        }

        void DrawSquiggles(MeshGenerationContext ctx)
        {
            if (diagnostics.Length == 0) return;
            Painter2D painter = ctx.painter2D;
            painter.strokeColor = new Color(1f, 0.36f, 0.36f);
            painter.lineWidth = 1.4f;
            painter.lineJoin = LineJoin.Round;
            foreach (Diagnostic d in diagnostics)
            {
                float x0 = textOrigin.x + (d.Column - 1) * charWidth;
                float x1 = x0 + Mathf.Max(1, d.Length) * charWidth;
                float y = textOrigin.y + d.Line * lineHeight - 1.5f;
                painter.BeginPath();
                painter.MoveTo(new Vector2(x0, y));
                bool up = true;
                for (float x = x0 + 2.5f; x <= x1 + 0.01f; x += 2.5f)
                {
                    painter.LineTo(new Vector2(x, up ? y - 2f : y));
                    up = !up;
                }
                painter.Stroke();
            }
        }
    }
}
