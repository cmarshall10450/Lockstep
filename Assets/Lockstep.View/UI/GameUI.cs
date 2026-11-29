using System;
using System.Collections.Generic;
using Lockstep.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>
    /// Binds LockstepUI.uxml: raises events for what the player does and shows what the game
    /// tells it to. Holds no game state of its own.
    /// </summary>
    public sealed class GameUI
    {
        public static readonly string[] SpeedNames = { "1x", "4x", "16x", "64x" };

        public event Action PrevLevel, NextLevel, Run, Submit, Rewind, StepBack, PlayPause, StepForward;
        public event Action<int> RobotSelected, CaseSelected, SpeedSelected;
        public event Action<string> CodeChanged;
        public event Action<float> Scrubbed;

        readonly VisualElement root;
        readonly BoardArt art;
        readonly Label levelNumber, levelTitle, levelBrief, tickLabel, syncStatus, outcome, resultsTitle;
        readonly Label scoreCycles, scoreSize, scoreCrew;
        readonly VisualElement opChips, robotTabs, caseButtons, speedButtons, robotStatus, timeline, results, resultsCases, resultsScore, boardSpace, labelsLayer, transport;
        readonly ScrollView diagnostics;
        readonly Button prevLevel, nextLevel, runButton;
        readonly Slider slider;
        readonly Icon playIcon;
        readonly List<Button> tabs = new List<Button>();
        readonly List<Label> tabLines = new List<Label>();
        readonly List<Button> cases = new List<Button>();
        readonly List<Button> speeds = new List<Button>();
        readonly List<Label> statusTexts = new List<Label>();
        readonly Dictionary<string, Label> worldLabels = new Dictionary<string, Label>();
        readonly HashSet<string> seenLabels = new HashSet<string>();

        public CodeEditor Editor { get; }

        public GameUI(VisualElement documentRoot, BoardArt boardArt, Font uiFont, Font codeFont)
        {
            art = boardArt;
            // The UIDocument's own root sizes to its content unless told to fill the panel.
            documentRoot.style.flexGrow = 1;
            root = documentRoot.Q("root");
            if (uiFont != null) root.style.unityFontDefinition = FontDefinition.FromFont(uiFont);

            levelNumber = root.Q<Label>("levelNumber");
            levelTitle = root.Q<Label>("levelTitle");
            levelBrief = root.Q<Label>("levelBrief");
            opChips = root.Q("opChips");
            robotTabs = root.Q("robotTabs");
            caseButtons = root.Q("caseButtons");
            speedButtons = root.Q("speedButtons");
            diagnostics = root.Q<ScrollView>("diagnostics");
            robotStatus = root.Q("robotStatus");
            syncStatus = root.Q<Label>("syncStatus");
            outcome = root.Q<Label>("outcome");
            timeline = root.Q("timeline");
            transport = root.Q("transport");
            tickLabel = root.Q<Label>("tickLabel");
            slider = root.Q<Slider>("timelineSlider");
            results = root.Q("results");
            resultsTitle = root.Q<Label>("resultsTitle");
            resultsCases = root.Q("resultsCases");
            resultsScore = root.Q("resultsScore");
            scoreCycles = root.Q<Label>("scoreCycles");
            scoreSize = root.Q<Label>("scoreSize");
            scoreCrew = root.Q<Label>("scoreCrew");
            boardSpace = root.Q("boardSpace");
            labelsLayer = root.Q("labelsLayer");

            prevLevel = root.Q<Button>("prevLevel");
            nextLevel = root.Q<Button>("nextLevel");
            runButton = root.Q<Button>("runButton");
            prevLevel.clicked += () => PrevLevel?.Invoke();
            nextLevel.clicked += () => NextLevel?.Invoke();
            runButton.clicked += () => Run?.Invoke();
            root.Q<Button>("submitButton").clicked += () => Submit?.Invoke();
            root.Q<Button>("resultsClose").clicked += HideResults;

            Editor = new CodeEditor();
            Editor.SetFont(codeFont);
            Editor.Changed += text => CodeChanged?.Invoke(text);
            Editor.RunRequested += () => Run?.Invoke();
            root.Q("codeEditorHost").Add(Editor);

            AddTransport(Icon.Shape.Rewind, "Back to the start", () => Rewind?.Invoke(), false);
            AddTransport(Icon.Shape.StepBack, "Step back one tick (←)", () => StepBack?.Invoke(), false);
            playIcon = AddTransport(Icon.Shape.Play, "Play / pause (Space)", () => PlayPause?.Invoke(), true);
            AddTransport(Icon.Shape.StepForward, "Step forward one tick (→)", () => StepForward?.Invoke(), false);

            for (int i = 0; i < SpeedNames.Length; i++)
            {
                int index = i;
                var b = new Button(() => SpeedSelected?.Invoke(index)) { text = SpeedNames[i] };
                b.AddToClassList("segment");
                speedButtons.Add(b);
                speeds.Add(b);
            }

            slider.RegisterValueChangedCallback(e => Scrubbed?.Invoke(e.newValue));
        }

        Icon AddTransport(Icon.Shape shape, string tooltip, Action onClick, bool primary)
        {
            var b = new Button(onClick) { tooltip = tooltip };
            b.AddToClassList("transport-button");
            if (primary) b.AddToClassList("transport-button--primary");
            var icon = new Icon(shape);
            b.Add(icon);
            transport.Add(b);
            return icon;
        }

        /// <summary>Screen-pixel rectangle (origin bottom-left) the board can use without being covered.</summary>
        public Rect BoardScreenRect
        {
            get
            {
                Rect panel = root.worldBound;
                Rect space = boardSpace.worldBound;
                if (panel.width <= 0 || panel.height <= 0 || float.IsNaN(space.width)) return new Rect(0, 0, Screen.width, Screen.height);
                float sx = Screen.width / panel.width, sy = Screen.height / panel.height;
                return new Rect(space.x * sx, Screen.height - space.yMax * sy, space.width * sx, space.height * sy);
            }
        }

        // ---- level ----

        public void ShowLevel(int index, int count, LevelDef level, string error)
        {
            levelNumber.text = "LEVEL " + (index + 1) + " OF " + count;
            levelTitle.text = level != null ? level.Title : "Broken level";
            levelBrief.text = level != null ? level.Brief : error;
            prevLevel.SetEnabled(index > 0);
            nextLevel.SetEnabled(index < count - 1);

            opChips.Clear();
            if (level != null)
            {
                foreach (Op op in OpNames.All)
                {
                    if (!level.IsAllowed(op)) continue;
                    var chip = new Label(OpNames.Name(op));
                    chip.AddToClassList("op-chip");
                    opChips.Add(chip);
                }
            }

            robotTabs.Clear();
            tabs.Clear();
            tabLines.Clear();
            int robots = level != null ? level.RobotCount : 0;
            for (int r = 0; r < robots; r++)
            {
                int robot = r;
                var tab = new Button(() => RobotSelected?.Invoke(robot));
                tab.AddToClassList("robot-tab");
                var swatch = new VisualElement();
                swatch.AddToClassList("robot-tab__swatch");
                swatch.style.backgroundColor = art.RobotColor(r);
                tab.Add(swatch);
                tab.Add(new Label("Robot " + (r + 1)));
                var line = new Label();
                line.AddToClassList("robot-tab__line");
                tab.Add(line);
                robotTabs.Add(tab);
                tabs.Add(tab);
                tabLines.Add(line);
            }

            caseButtons.Clear();
            cases.Clear();
            int caseCount = level != null ? level.TestCount : 0;
            for (int i = 0; i < caseCount; i++)
            {
                int index2 = i;
                var b = new Button(() => CaseSelected?.Invoke(index2)) { text = (i + 1).ToString() };
                b.AddToClassList("segment");
                caseButtons.Add(b);
                cases.Add(b);
            }

            robotStatus.Clear();
            statusTexts.Clear();
            for (int r = 0; r < robots; r++)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("status-row");
                var swatch = new VisualElement { pickingMode = PickingMode.Ignore };
                swatch.AddToClassList("status-row__swatch");
                swatch.style.backgroundColor = art.RobotColor(r);
                row.Add(swatch);
                var name = new Label("Robot " + (r + 1)) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("status-row__name");
                row.Add(name);
                var text = new Label { pickingMode = PickingMode.Ignore };
                text.AddToClassList("status-row__text");
                row.Add(text);
                robotStatus.Add(row);
                statusTexts.Add(text);
            }

            HideResults();
            ClearWorldLabels();
        }

        public void SelectRobot(int robot)
        {
            for (int i = 0; i < tabs.Count; i++) tabs[i].EnableInClassList("robot-tab--selected", i == robot);
        }

        public void SelectCase(int index)
        {
            for (int i = 0; i < cases.Count; i++) cases[i].EnableInClassList("segment--selected", i == index);
        }

        public void SelectSpeed(int index)
        {
            for (int i = 0; i < speeds.Count; i++) speeds[i].EnableInClassList("segment--selected", i == index);
        }

        public void SetRunStale(bool stale)
        {
            runButton.text = stale ? "Run (code changed)" : "Run";
            runButton.EnableInClassList("action-button--stale", stale);
        }

        // ---- code and errors ----

        /// <summary>Lists errors for the robot being edited (clickable) and any that aren't tied to a robot.</summary>
        public void ShowDiagnostics(CompiledSolution compiled, int robot, string notice)
        {
            diagnostics.Clear();
            if (!string.IsNullOrEmpty(notice))
            {
                var n = new Label(notice);
                n.AddToClassList("notice");
                diagnostics.Add(n);
            }
            if (compiled == null) return;
            foreach (string e in compiled.SolutionErrors)
            {
                var n = new Label(e);
                n.AddToClassList("notice");
                diagnostics.Add(n);
            }
            for (int r = 0; r < compiled.Programs.Length; r++)
            {
                foreach (Diagnostic d in compiled.Programs[r].Diagnostics)
                {
                    Diagnostic diag = d;
                    int owner = r;
                    var row = new VisualElement();
                    row.AddToClassList("diagnostic");
                    var where = new Label((owner == robot ? "" : "Robot " + (owner + 1) + " · ") + "Line " + d.Line);
                    where.AddToClassList("diagnostic__where");
                    row.Add(where);
                    var message = new Label(d.Message);
                    message.AddToClassList("diagnostic__message");
                    row.Add(message);
                    row.RegisterCallback<ClickEvent>(_ =>
                    {
                        if (owner != robot) RobotSelected?.Invoke(owner);
                        Editor.Select(diag.Line, diag.Column, diag.Length);
                    });
                    diagnostics.Add(row);
                }
            }
        }

        // ---- playback ----

        public void ShowTimeline(bool hasRun, bool playing, double time, int lastTick, int frame)
        {
            timeline.EnableInClassList("timeline--idle", !hasRun);
            playIcon.SetShape(playing ? Icon.Shape.Pause : Icon.Shape.Play);
            slider.highValue = Mathf.Max(1, lastTick);
            slider.SetValueWithoutNotify((float)time);
            tickLabel.text = hasRun ? "Tick " + frame + " / " + lastTick : "Not run yet";
        }

        public void ShowRobotLines(int[] lines)
        {
            for (int i = 0; i < tabLines.Count; i++)
                tabLines[i].text = lines != null && i < lines.Length && lines[i] > 0 ? "line " + lines[i] : "";
        }

        public void ShowStatus(string[] robotLines, string sync)
        {
            for (int i = 0; i < statusTexts.Count; i++)
                statusTexts[i].text = robotLines != null && i < robotLines.Length ? robotLines[i] : "";
            syncStatus.text = sync ?? "";
            syncStatus.style.display = string.IsNullOrEmpty(sync) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>A win or failure message over the board; null hides it.</summary>
        public void ShowOutcome(string text, bool won)
        {
            bool show = !string.IsNullOrEmpty(text);
            outcome.EnableInClassList("outcome--hidden", !show);
            outcome.EnableInClassList("outcome--won", show && won);
            outcome.EnableInClassList("outcome--failed", show && !won);
            if (show) outcome.text = text;
        }

        // ---- results ----

        public void ShowResults(Evaluation evaluation)
        {
            results.RemoveFromClassList("results--hidden");
            resultsTitle.text = evaluation.Passed ? "Solved!" : "Not yet";
            resultsTitle.EnableInClassList("results-title--passed", evaluation.Passed);
            resultsTitle.EnableInClassList("results-title--failed", !evaluation.Passed);
            resultsCases.Clear();
            foreach (CaseResult c in evaluation.Cases)
            {
                bool pass = c.Status == SimStatus.Won;
                var row = new VisualElement();
                row.AddToClassList("results-case");
                row.AddToClassList(pass ? "results-case--pass" : "results-case--fail");
                var name = new Label(c.Case.Hidden ? "Hidden case" : "Case " + (c.Case.Index + 1));
                name.AddToClassList("results-case__name");
                row.Add(name);
                var detail = new Label(pass ? "Pass in " + c.Ticks + " ticks" : c.Failure != null ? c.Failure.ToString() : c.Status.ToString());
                detail.AddToClassList("results-case__detail");
                row.Add(detail);
                resultsCases.Add(row);
            }
            resultsScore.EnableInClassList("results-score--hidden", !evaluation.Passed);
            if (evaluation.Passed)
            {
                scoreCycles.text = evaluation.Score.Cycles.ToString();
                scoreSize.text = evaluation.Score.Size.ToString();
                scoreCrew.text = evaluation.Score.Crew.ToString();
            }
        }

        public void HideResults() => results.AddToClassList("results--hidden");

        public bool ResultsOpen => !results.ClassListContains("results--hidden");

        // ---- labels over the board ----

        public void SyncWorldLabels(IReadOnlyList<WorldLabel> labels, Camera camera)
        {
            IPanel panel = root.panel;
            if (panel == null || camera == null) return;
            seenLabels.Clear();
            foreach (WorldLabel w in labels)
            {
                seenLabels.Add(w.Key);
                if (!worldLabels.TryGetValue(w.Key, out Label label))
                {
                    label = new Label { pickingMode = PickingMode.Ignore };
                    label.AddToClassList("world-label");
                    label.AddToClassList("world-label--" + w.Kind);
                    labelsLayer.Add(label);
                    worldLabels[w.Key] = label;
                }
                if (label.text != w.Text) label.text = w.Text;
                if (w.Kind == "robot") label.style.backgroundColor = w.Color;
                else if (w.Kind == "crate") label.style.color = Color.Lerp(w.Color, Color.white, 0.35f);

                Vector3 viewport = camera.WorldToViewportPoint(w.World);
                bool visible = viewport.z > 0f;
                label.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (!visible) continue;
                Vector2 pos = RuntimePanelUtils.CameraTransformWorldToPanel(panel, w.World, camera);
                Vector2 local = labelsLayer.WorldToLocal(pos);
                label.style.left = local.x;
                label.style.top = local.y;
            }
            foreach (var kv in worldLabels)
                if (!seenLabels.Contains(kv.Key) && kv.Value.style.display != DisplayStyle.None)
                    kv.Value.style.display = DisplayStyle.None;
        }

        void ClearWorldLabels()
        {
            labelsLayer.Clear();
            worldLabels.Clear();
        }
    }
}
