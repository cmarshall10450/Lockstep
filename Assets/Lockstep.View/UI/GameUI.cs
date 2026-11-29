using System;
using System.Collections.Generic;
using System.Linq;
using Lockstep.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>
    /// Binds LockstepUI.uxml: raises events for what the player does and shows what the game
    /// tells it to. Each robot's code lives in its own floating <see cref="RobotWindow"/>.
    /// Holds no game state of its own beyond where the windows are.
    /// </summary>
    public sealed class GameUI
    {
        public static readonly string[] SpeedNames = { "1x", "4x", "16x", "64x" };

        public event Action PrevLevel, NextLevel, Run, Submit, Rewind, StepBack, PlayPause, StepForward, ResetView;
        public event Action<int> CaseSelected, SpeedSelected;
        /// <summary>Robot index and its new source.</summary>
        public event Action<int, string> CodeChanged;
        public event Action<float> Scrubbed;
        /// <summary>The player changed a setting; the game applies and saves it.</summary>
        public event Action SettingsChanged;
        /// <summary>A level picked on the floor plan, by index.</summary>
        public event Action<int> LevelChosen;
        public event Action OpenLevels, ResultsNext, OpenWorkshop, RandomCase;

        /// <summary>The run shortcuts, shown in Settings. Keep in step with LockstepGame.HandleKeys.</summary>
        public static readonly (string Keys, string What)[] Shortcuts =
        {
            ("F5  or  Ctrl+Enter", "Run the selected test case"),
            ("Ctrl+Shift+Enter", "Submit"),
            ("F6", "Play / pause"),
            ("F7  or  Ctrl+[", "Step back one tick"),
            ("F8  or  Ctrl+]", "Step forward one tick"),
            ("F9", "Back to the start"),
            ("Ctrl+Up / Ctrl+Down", "Faster / slower"),
        };
        /// <summary>A paint job picked in the workshop, by index into BoardArt.PaintJobs.</summary>
        public event Action<int> PaintJobChosen;
        /// <summary>A manual page was shown (so it no longer counts as unread).</summary>
        public event Action<string> ManualPageShown;

        readonly VisualElement documentRoot, root;
        readonly BoardArt art;
        readonly Font codeFont;
        readonly Label levelNumber, levelTitle, levelBrief, tickLabel, syncStatus, outcome, resultsTitle;
        readonly Label scoreCycles, scoreSize, scoreCrew;
        readonly VisualElement opChips, robotChips, notices, caseButtons, speedButtons, robotStatus, timeline, results, resultsCases, resultsScore, boardSpace, labelsLayer, transport, windowsLayer, levelCard;
        readonly Button prevLevel, nextLevel, runButton;
        readonly Slider slider;
        readonly Icon playIcon;
        readonly List<Button> chips = new List<Button>();
        readonly List<Label> chipLines = new List<Label>();
        readonly List<Button> cases = new List<Button>();
        readonly List<Button> speeds = new List<Button>();
        readonly List<Label> statusTexts = new List<Label>();
        readonly List<RobotWindow> windows = new List<RobotWindow>();
        // Where the player left each robot's window, kept across levels.
        readonly Dictionary<int, Rect> windowRects = new Dictionary<int, Rect>();
        readonly Dictionary<int, bool> windowOpen = new Dictionary<int, bool>();
        readonly Dictionary<string, Label> worldLabels = new Dictionary<string, Label>();
        readonly HashSet<string> seenLabels = new HashSet<string>();

        GameSettings settings;
        readonly VisualElement settingsModal, displayModes;
        readonly ScrollView resolutionList;
        readonly Label resolutionNote, fontSizeValue, fontPreview;
        readonly List<Button> displayButtons = new List<Button>();
        readonly List<Button> unlockButtons = new List<Button>();
        readonly Label unlockNote;

        // Progression: floor plan, manual, unlocks on the results panel.
        readonly VisualElement levelSelect, manual, resultsUnlocks;
        readonly ScrollView chapterColumns, manualIndex;
        readonly Label selectSummary, selectReason, manualTitle, manualSyntax, manualTicks, manualText, manualExample;
        readonly Button resultsNext;
        HashSet<string> manualUnlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string manualKey;

        // Second pass: targets and gold, the workshop, and its tools.
        readonly Label levelBest, targetCycles, targetSize, targetCrew, workshopSummary, waitsLabel, lanesLegend;
        readonly VisualElement workshopModal, lanesHost;
        readonly ScrollView workshopList;
        readonly LanesView lanesView;
        bool toolRandom, toolBreakpoints, toolLanes, toolWaits;
        Button randomCaseButton;

        public GameUI(VisualElement documentRoot, BoardArt boardArt, Font uiFont, Font codeFont)
        {
            art = boardArt;
            this.codeFont = codeFont;
            this.documentRoot = documentRoot;
            // The UIDocument's own root sizes to its content unless told to fill the panel, and it
            // must not catch clicks meant for the 3D view.
            documentRoot.style.flexGrow = 1;
            documentRoot.pickingMode = PickingMode.Ignore;
            root = documentRoot.Q("root");
            if (uiFont != null) root.style.unityFontDefinition = FontDefinition.FromFont(uiFont);

            // No keyboard UI navigation. With the Input Manager, UI Toolkit turns the Horizontal and
            // Vertical axes (W/A/S/D and the arrows) into navigation, which moved focus out of a code
            // editor in the middle of typing "MOVE W", and Submit (Enter, Space) would "press" the
            // last button clicked. Keys belong to the editors and the game's own shortcuts.
            documentRoot.RegisterCallback<NavigationMoveEvent>(StopNavigation, TrickleDown.TrickleDown);
            documentRoot.RegisterCallback<NavigationSubmitEvent>(StopNavigation, TrickleDown.TrickleDown);
            documentRoot.RegisterCallback<NavigationCancelEvent>(StopNavigation, TrickleDown.TrickleDown);

            levelNumber = root.Q<Label>("levelNumber");
            levelTitle = root.Q<Label>("levelTitle");
            levelBrief = root.Q<Label>("levelBrief");
            opChips = root.Q("opChips");
            robotChips = root.Q("robotChips");
            notices = root.Q("notices");
            caseButtons = root.Q("caseButtons");
            speedButtons = root.Q("speedButtons");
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
            windowsLayer = root.Q("windowsLayer");
            levelCard = root.Q("levelCard");

            prevLevel = root.Q<Button>("prevLevel");
            nextLevel = root.Q<Button>("nextLevel");
            runButton = root.Q<Button>("runButton");
            prevLevel.clicked += () => PrevLevel?.Invoke();
            nextLevel.clicked += () => NextLevel?.Invoke();
            runButton.clicked += () => Run?.Invoke();
            root.Q<Button>("submitButton").clicked += () => Submit?.Invoke();
            root.Q<Button>("resultsClose").clicked += HideResults;
            root.Q<Button>("resetView").clicked += () => ResetView?.Invoke();

            AddTransport(Icon.Shape.Rewind, "Back to the start (F9)", () => Rewind?.Invoke(), false);
            AddTransport(Icon.Shape.StepBack, "Step back one tick (F7, Ctrl+[ or ←)", () => StepBack?.Invoke(), false);
            playIcon = AddTransport(Icon.Shape.Play, "Play / pause (F6 or Space)", () => PlayPause?.Invoke(), true);
            AddTransport(Icon.Shape.StepForward, "Step forward one tick (F8, Ctrl+] or →)", () => StepForward?.Invoke(), false);

            for (int i = 0; i < SpeedNames.Length; i++)
            {
                int index = i;
                var b = new Button(() => SpeedSelected?.Invoke(index)) { text = SpeedNames[i] };
                b.AddToClassList("segment");
                speedButtons.Add(b);
                speeds.Add(b);
            }

            slider.RegisterValueChangedCallback(e => Scrubbed?.Invoke(e.newValue));

            settingsModal = root.Q("settings");
            displayModes = root.Q("displayModes");
            resolutionList = root.Q<ScrollView>("resolutionList");
            resolutionNote = root.Q<Label>("resolutionNote");
            fontSizeValue = root.Q<Label>("fontSizeValue");
            fontPreview = root.Q<Label>("fontPreview");
            fontPreview.enableRichText = true;
            fontPreview.text = SyntaxHighlighter.ToRichText("loop: MOVE E    ; preview", null);
            if (codeFont != null) fontPreview.style.unityFontDefinition = FontDefinition.FromFont(codeFont);

            var settingsButton = root.Q<Button>("settingsButton");
            settingsButton.Add(new Icon(Icon.Shape.Gear));
            settingsButton.clicked += OpenSettings;
            root.Q<Button>("settingsClose").clicked += CloseSettings;
            settingsModal.RegisterCallback<ClickEvent>(e => { if (e.target == settingsModal) CloseSettings(); });
            root.Q<Button>("fontSmaller").clicked += () => SetFontSize(settings.EditorFontSize - 1);
            root.Q<Button>("fontLarger").clicked += () => SetFontSize(settings.EditorFontSize + 1);
            root.Q<Button>("fontReset").clicked += () => SetFontSize(GameSettings.DefaultFontSize);

            unlockNote = root.Q<Label>("unlockNote");
            var unlockModes = root.Q("unlockModes");
            foreach (bool all in new[] { false, true })
            {
                bool mode = all;
                var b = new Button(() =>
                {
                    settings.UnlockAll = mode;
                    RefreshSettings();
                    SettingsChanged?.Invoke();
                }) { text = all ? "Every level open" : "Campaign" };
                b.AddToClassList("segment");
                unlockModes.Add(b);
                unlockButtons.Add(b);
            }

            levelSelect = root.Q("levelSelect");
            chapterColumns = root.Q<ScrollView>("chapterColumns");
            selectSummary = root.Q<Label>("selectSummary");
            selectReason = root.Q<Label>("selectReason");
            root.Q<Button>("selectClose").clicked += HideLevelSelect;
            levelSelect.RegisterCallback<ClickEvent>(e => { if (e.target == levelSelect) HideLevelSelect(); });
            root.Q<Button>("levelsButton").clicked += () => OpenLevels?.Invoke();

            manual = root.Q("manual");
            manualIndex = root.Q<ScrollView>("manualIndex");
            manualTitle = root.Q<Label>("manualTitle");
            manualSyntax = root.Q<Label>("manualSyntax");
            manualTicks = root.Q<Label>("manualTicks");
            manualText = root.Q<Label>("manualText");
            manualExample = root.Q<Label>("manualExample");
            manualExample.enableRichText = true;
            if (codeFont != null)
            {
                manualSyntax.style.unityFontDefinition = FontDefinition.FromFont(codeFont);
                manualExample.style.unityFontDefinition = FontDefinition.FromFont(codeFont);
            }
            root.Q<Button>("manualClose").clicked += CloseManual;
            root.Q<Button>("manualButton").clicked += ToggleManual;

            levelBest = root.Q<Label>("levelBest");
            targetCycles = root.Q<Label>("targetCycles");
            targetSize = root.Q<Label>("targetSize");
            targetCrew = root.Q<Label>("targetCrew");
            workshopModal = root.Q("workshop");
            workshopList = root.Q<ScrollView>("workshopList");
            workshopSummary = root.Q<Label>("workshopSummary");
            root.Q<Button>("workshopClose").clicked += HideWorkshop;
            workshopModal.RegisterCallback<ClickEvent>(e => { if (e.target == workshopModal) HideWorkshop(); });
            root.Q<Button>("workshopButton").clicked += () => OpenWorkshop?.Invoke();
            lanesHost = root.Q("lanesHost");
            lanesView = new LanesView();
            lanesView.Scrubbed += t => Scrubbed?.Invoke(t);
            lanesHost.Add(lanesView);
            lanesLegend = new Label(LanesView.Legend) { pickingMode = PickingMode.Ignore };
            lanesLegend.AddToClassList("lanes-legend");
            lanesHost.Add(lanesLegend);
            waitsLabel = new Label { pickingMode = PickingMode.Ignore };
            waitsLabel.AddToClassList("waits");
            root.Q("statusPanel").Add(waitsLabel);
            waitsLabel.style.display = DisplayStyle.None;

            // Every panel can be dragged: by its title bar where it has scrolling content, by
            // its background otherwise. Robot windows have their own title-bar dragger.
            PanelDragger.Attach(levelCard);
            PanelDragger.Attach(results);
            PanelDragger.Attach(root.Q("statusPanel"));
            PanelDragger.Attach(manual, manual.Q(className: "settings-header"));
            foreach (VisualElement modal in new[] { settingsModal, levelSelect, workshopModal })
            {
                VisualElement card = modal.Children().FirstOrDefault();
                PanelDragger.Attach(card, card?.Q(className: "settings-header"));
            }
            root.Q<Button>("resetLayout").clicked += ResetLayout;
            var shortcutList = root.Q("shortcutList");
            foreach (var (keys, what) in Shortcuts)
            {
                var row = new VisualElement();
                row.AddToClassList("shortcut");
                row.Add(Styled(new Label(keys), "shortcut__keys"));
                row.Add(Styled(new Label(what), "shortcut__what"));
                shortcutList.Add(row);
            }

            resultsUnlocks = root.Q("resultsUnlocks");
            resultsNext = root.Q<Button>("resultsNext");
            resultsNext.clicked += () => ResultsNext?.Invoke();

            foreach (bool fullscreen in new[] { false, true })
            {
                bool mode = fullscreen;
                var b = new Button(() =>
                {
                    settings.Fullscreen = mode;
                    if (!settings.HasResolution) { Vector2Int now = settings.Current; settings.Width = now.x; settings.Height = now.y; }
                    RefreshSettings();
                    SettingsChanged?.Invoke();
                }) { text = fullscreen ? "Fullscreen" : "Windowed" };
                b.AddToClassList("segment");
                displayModes.Add(b);
                displayButtons.Add(b);
            }
        }

        static void StopNavigation(EventBase evt)
        {
            evt.StopPropagation();
            (evt.target as VisualElement)?.focusController?.IgnoreEvent(evt);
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

        /// <summary>Screen-pixel rectangle (origin bottom-left) to fit the board into by default.</summary>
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

        /// <summary>True if the UI would take a click at this screen point (origin bottom-left).</summary>
        public bool IsPointerOverUI(Vector2 screen)
        {
            IPanel panel = root.panel;
            if (panel == null) return false;
            Vector2 p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            return panel.Pick(p) != null;
        }

        /// <summary>True while the player is typing in any editor, so global shortcuts leave keys alone.</summary>
        public bool IsTyping
        {
            get
            {
                foreach (RobotWindow w in windows)
                    if (w.IsOpen && w.Editor.HasFocus) return true;
                return false;
            }
        }

        // ---- level ----

        /// <param name="chapter">Shown after the level number, e.g. "TIMING"; null for none.</param>
        /// <param name="topics">Manual topics the level uses (instructions, then machines).</param>
        /// <param name="introduced">The topics this level is the first to use; their chips say NEW.</param>
        public void ShowLevel(int index, int count, LevelDef level, string error, string chapter,
            IReadOnlyList<string> topics, ICollection<string> introduced, bool hasPrev, bool hasNext)
        {
            ShowLevelHeader(index, count, level, error, chapter, topics, introduced, hasPrev, hasNext);
            BuildLevelParts(level);
        }

        /// <summary>The level card's header, brief and chips, without touching the robot windows.</summary>
        public void ShowLevelHeader(int index, int count, LevelDef level, string error, string chapter,
            IReadOnlyList<string> topics, ICollection<string> introduced, bool hasPrev, bool hasNext)
        {
            levelNumber.text = "LEVEL " + (index + 1) + " OF " + count + (string.IsNullOrEmpty(chapter) ? "" : "  ·  " + chapter.ToUpperInvariant());
            levelTitle.text = level != null ? level.Title : "Broken level";
            levelBrief.text = level != null ? level.Brief : error;
            prevLevel.SetEnabled(hasPrev);
            nextLevel.SetEnabled(hasNext);

            opChips.Clear();
            if (topics != null)
            {
                foreach (string topic in topics)
                {
                    string key = topic;
                    bool isNew = introduced != null && introduced.Contains(topic);
                    var chip = new VisualElement { tooltip = (isNew ? "New here: " : "") + "click to read about " + topic };
                    chip.style.flexDirection = FlexDirection.Row;
                    chip.AddToClassList("op-chip");
                    chip.AddToClassList("op-chip--clickable");
                    if (Lockstep.Playback.Manual.Find(topic) != null && !IsOp(topic)) chip.AddToClassList("op-chip--component");
                    chip.EnableInClassList("op-chip--new", isNew);
                    chip.Add(new Label(topic) { pickingMode = PickingMode.Ignore });
                    if (isNew)
                    {
                        var tag = new Label("NEW") { pickingMode = PickingMode.Ignore };
                        tag.AddToClassList("op-chip__new");
                        chip.Add(tag);
                    }
                    chip.RegisterCallback<ClickEvent>(_ => OpenManual(key));
                    opChips.Add(chip);
                }
            }
        }

        void BuildLevelParts(LevelDef level)
        {
            int robots = level != null ? level.RobotCount : 0;
            BuildWindows(robots, level);

            robotChips.Clear();
            chips.Clear();
            chipLines.Clear();
            for (int r = 0; r < robots; r++)
            {
                int robot = r;
                var chip = new Button(() => ToggleRobot(robot)) { tooltip = "Open or close Robot " + (r + 1) + "'s code" };
                chip.AddToClassList("robot-chip");
                var swatch = new VisualElement();
                swatch.AddToClassList("robot-chip__swatch");
                swatch.style.backgroundColor = art.RobotColor(r);
                chip.Add(swatch);
                chip.Add(new Label("Robot " + (r + 1)));
                var line = new Label();
                line.AddToClassList("robot-chip__line");
                chip.Add(line);
                robotChips.Add(chip);
                chips.Add(chip);
                chipLines.Add(line);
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
            randomCaseButton = new Button(() => RandomCase?.Invoke()) { text = "?", tooltip = "A new random case each time, like Submit's hidden one" };
            randomCaseButton.AddToClassList("segment");
            randomCaseButton.style.display = toolRandom ? DisplayStyle.Flex : DisplayStyle.None;
            if (level != null) caseButtons.Add(randomCaseButton);

            robotStatus.Clear();
            statusTexts.Clear();
            for (int r = 0; r < robots; r++)
            {
                int robot = r;
                var row = new VisualElement { tooltip = "Click to open Robot " + (r + 1) + "'s code" };
                row.AddToClassList("status-row");
                row.RegisterCallback<ClickEvent>(_ => OpenRobot(robot));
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
            RefreshChips();
        }

        static bool IsOp(string topic) => OpNames.TryParse(topic, out _);

        // ---- floor plan ----

        public sealed class LevelNode
        {
            public int Index;
            public string Title;
            public bool Open, Solved, Current, HasNew;
            public string Reason;
            /// <summary>Gold marks earned, out of <see cref="GoldPossible"/>.</summary>
            public int Gold, GoldPossible;
        }

        public sealed class ChapterNode
        {
            public int Number;
            public string Name;
            public bool Open;
            public int Solved;
            public readonly List<LevelNode> Levels = new List<LevelNode>();
        }

        public bool LevelSelectOpen => !levelSelect.ClassListContains("modal--hidden");

        public void ShowLevelSelect(IReadOnlyList<ChapterNode> chapters, string summary)
        {
            chapterColumns.Clear();
            selectSummary.text = summary;
            selectReason.text = "";
            foreach (ChapterNode ch in chapters)
            {
                var column = new VisualElement();
                column.AddToClassList("chapter");
                column.EnableInClassList("chapter--locked", !ch.Open);
                column.Add(Styled(new Label(ch.Number > 0 ? "CHAPTER " + ch.Number : "EXTRA"), "chapter__number"));
                column.Add(Styled(new Label(ch.Name), "chapter__name"));
                column.Add(Styled(new Label(ch.Solved + " of " + ch.Levels.Count + " solved" + (ch.Open ? "" : "  ·  locked")), "chapter__count"));
                foreach (LevelNode node in ch.Levels)
                {
                    LevelNode n = node;
                    var b = new Button(() =>
                    {
                        if (n.Open) LevelChosen?.Invoke(n.Index);
                        else selectReason.text = n.Reason;
                    }) { tooltip = n.Open ? "Play " + n.Title : n.Reason };
                    b.AddToClassList("level-node");
                    b.EnableInClassList("level-node--solved", n.Solved);
                    b.EnableInClassList("level-node--locked", !n.Open);
                    b.EnableInClassList("level-node--current", n.Current);
                    b.Add(Styled(new Label(n.Solved ? "✓" : n.Open ? (n.Index + 1).ToString() : "—") { pickingMode = PickingMode.Ignore }, "level-node__mark"));
                    b.Add(Styled(new Label(n.Open || n.Solved ? n.Title : "Locked") { pickingMode = PickingMode.Ignore }, "level-node__title"));
                    if (n.HasNew && n.Open && !n.Solved) b.Add(Styled(new Label("NEW") { pickingMode = PickingMode.Ignore }, "level-node__new"));
                    if (n.Solved && n.GoldPossible > 0)
                        b.Add(Styled(new Label(new string('★', n.Gold) + new string('☆', n.GoldPossible - n.Gold)) { pickingMode = PickingMode.Ignore }, "level-node__gold"));
                    column.Add(b);
                }
                chapterColumns.Add(column);
            }
            levelSelect.RemoveFromClassList("modal--hidden");
            levelSelect.BringToFront();
        }

        public void HideLevelSelect() => levelSelect.AddToClassList("modal--hidden");

        static T Styled<T>(T element, string cls) where T : VisualElement
        {
            element.AddToClassList(cls);
            return element;
        }

        // ---- manual ----

        public bool ManualOpen => !manual.ClassListContains("manual--hidden");

        /// <summary>The pages the player can read; the rest show as locked in the index.</summary>
        public void SetManualPages(HashSet<string> unlocked)
        {
            manualUnlocked = unlocked ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ManualOpen) RefreshManual();
        }

        public void OpenManual(string key)
        {
            if (key != null && manualUnlocked.Contains(key)) manualKey = key;
            if (manualKey == null || !manualUnlocked.Contains(manualKey))
            {
                manualKey = null;
                foreach (var p in Lockstep.Playback.Manual.Pages)
                    if (manualUnlocked.Contains(p.Key)) { manualKey = p.Key; break; }
            }
            manual.RemoveFromClassList("manual--hidden");
            manual.BringToFront();
            RefreshManual();
        }

        public void CloseManual() => manual.AddToClassList("manual--hidden");

        public void ToggleManual()
        {
            if (ManualOpen) CloseManual();
            else OpenManual(manualKey);
        }

        void RefreshManual()
        {
            manualIndex.Clear();
            bool machines = false;
            manualIndex.Add(Styled(new Label("INSTRUCTIONS"), "manual-heading"));
            foreach (var page in Lockstep.Playback.Manual.Pages)
            {
                if (!machines && !IsOp(page.Key))
                {
                    machines = true;
                    manualIndex.Add(Styled(new Label("MACHINES"), "manual-heading"));
                }
                string key = page.Key;
                bool open = manualUnlocked.Contains(key);
                var b = new Button(() => OpenManual(key)) { text = open ? page.Title : "???", tooltip = open ? page.Syntax : "Not met yet" };
                b.AddToClassList("manual-entry");
                b.EnableInClassList("manual-entry--selected", key == manualKey);
                b.EnableInClassList("manual-entry--locked", !open);
                b.SetEnabled(open);
                manualIndex.Add(b);
            }

            var p = manualKey != null ? Lockstep.Playback.Manual.Find(manualKey) : null;
            manualTitle.text = p != null ? p.Title : "Nothing here yet";
            manualSyntax.text = p != null ? p.Syntax : "";
            manualSyntax.style.display = p != null ? DisplayStyle.Flex : DisplayStyle.None;
            manualTicks.text = p != null && p.Ticks.Length > 0 ? "Takes " + p.Ticks : "";
            manualText.text = p != null ? p.Body : "Pages open as you reach the levels that use them.";
            manualExample.text = p != null ? SyntaxHighlighter.ToRichText(p.Example, null) : "";
            manualExample.style.display = p != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (p != null) ManualPageShown?.Invoke(p.Key);
        }

        // ---- robot windows ----

        void BuildWindows(int robots, LevelDef level)
        {
            foreach (RobotWindow w in windows)
            {
                windowOpen[w.Robot] = w.IsOpen;
                if (w.IsOpen) windowRects[w.Robot] = w.Rect;
                w.RemoveFromHierarchy();
            }
            windows.Clear();
            for (int r = 0; r < robots; r++)
            {
                int robot = r;
                var w = new RobotWindow(r, art.RobotColor(r), codeFont);
                w.Changed += text => CodeChanged?.Invoke(robot, text);
                w.Closed += RefreshChips;
                if (settings != null) w.Editor.SetFontSize(settings.EditorFontSize);
                w.Editor.BreakpointsEnabled = toolBreakpoints;
                w.Place(windowRects.TryGetValue(r, out Rect rect) ? rect : DefaultWindowRect(r, robots));
                // Every robot's window starts open; one the player closed stays closed.
                if (windowOpen.TryGetValue(r, out bool open) && !open) w.Hide();
                windowsLayer.Add(w);
                windows.Add(w);
            }
        }

        /// <summary>
        /// Stacked down the left under the level card, sharing the height; with more robots than
        /// fit, the rest cascade on top. Positions are in panel units (1920 x 1080 reference).
        /// </summary>
        Rect DefaultWindowRect(int robot, int robots)
        {
            float top = 16f + levelCardHeight + 12f;
            float available = Mathf.Max(300f, root.layout.height - top - 120f);
            if (float.IsNaN(available)) available = 600f;
            int stacked = Mathf.Clamp(Mathf.FloorToInt(available / RobotWindow.MinHeight), 1, robots);
            float h = Mathf.Min(380f, available / stacked - 10f);
            int slot = robot % stacked, layer = robot / stacked;
            return new Rect(16f + layer * 36f, top + slot * (h + 10f) + layer * 36f, 420f, h);
        }

        float levelCardHeight => float.IsNaN(levelCard.layout.height) || levelCard.layout.height < 50f ? 330f : levelCard.layout.height;

        public void SetCode(int robot, string text, LevelDef level)
        {
            if (robot < windows.Count) windows[robot].Editor.SetText(text, level);
        }

        public void OpenRobot(int robot)
        {
            if (robot < 0 || robot >= windows.Count) return;
            windows[robot].Show();
            windows[robot].schedule.Execute(windows[robot].ClampToParent);
            RefreshChips();
        }

        void ToggleRobot(int robot)
        {
            if (robot < 0 || robot >= windows.Count) return;
            if (windows[robot].IsOpen) windows[robot].Hide();
            else windows[robot].Show();
            RefreshChips();
        }

        public void OpenAllRobots()
        {
            for (int r = 0; r < windows.Count; r++) windows[r].Show();
            RefreshChips();
        }

        public bool IsRobotOpen(int robot) => robot >= 0 && robot < windows.Count && windows[robot].IsOpen;

        public RobotWindow Window(int robot) => robot >= 0 && robot < windows.Count ? windows[robot] : null;

        void RefreshChips()
        {
            for (int i = 0; i < chips.Count && i < windows.Count; i++)
                chips[i].EnableInClassList("robot-chip--open", windows[i].IsOpen);
        }

        // ---- run controls ----

        /// <summary>Highlights a visible case, or the random one for -1.</summary>
        public void SelectCase(int index)
        {
            for (int i = 0; i < cases.Count; i++) cases[i].EnableInClassList("segment--selected", i == index);
            randomCaseButton?.EnableInClassList("segment--selected", index < 0);
        }

        /// <summary>Puts every panel and robot window back where it starts.</summary>
        public void ResetLayout()
        {
            PanelDragger.ResetAll();
            windowRects.Clear();
            for (int r = 0; r < windows.Count; r++) windows[r].Place(DefaultWindowRect(r, windows.Count));
        }

        // ---- workshop tools ----

        /// <summary>Turns the earned tools on (they stay off until their gold is reached).</summary>
        public void SetTools(bool randomCases, bool breakpoints, bool lanes, bool waits)
        {
            toolRandom = randomCases;
            toolBreakpoints = breakpoints;
            toolLanes = lanes;
            toolWaits = waits;
            if (randomCaseButton != null) randomCaseButton.style.display = randomCases ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (RobotWindow w in windows) w.Editor.BreakpointsEnabled = breakpoints;
            if (!lanes) lanesHost.AddToClassList("lanes-host--hidden");
            if (!waits) waitsLabel.style.display = DisplayStyle.None;
        }

        /// <summary>Lines with a breakpoint in a robot's editor (empty unless the tool is on).</summary>
        public IReadOnlyCollection<int> Breakpoints(int robot) =>
            toolBreakpoints && robot >= 0 && robot < windows.Count ? windows[robot].Editor.Breakpoints : (IReadOnlyCollection<int>)Array.Empty<int>();

        public void ShowLanes(Lockstep.Playback.LaneState[][] lanes)
        {
            bool show = toolLanes && lanes != null && lanes.Length > 0;
            lanesHost.EnableInClassList("lanes-host--hidden", !show);
            if (!show) return;
            var colors = new Color[lanes.Length];
            for (int r = 0; r < colors.Length; r++) colors[r] = art.RobotColor(r);
            lanesView.SetRun(lanes, colors);
        }

        public void SetLanesTime(float ticks)
        {
            if (toolLanes) lanesView.SetTime(ticks);
        }

        public void ShowWaits(IReadOnlyList<string> waits)
        {
            bool show = toolWaits && waits != null && waits.Count > 0;
            waitsLabel.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show) waitsLabel.text = string.Join("\n", waits);
        }

        /// <summary>Best scores and targets under the level's chips; null hides the line.</summary>
        public void ShowBest(string text)
        {
            levelBest.text = text ?? "";
            levelBest.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ---- workshop ----

        public bool WorkshopOpen => !workshopModal.ClassListContains("modal--hidden");

        public void HideWorkshop() => workshopModal.AddToClassList("modal--hidden");

        public void ShowWorkshop(int gold, int possible, int paintJob)
        {
            workshopSummary.text = gold + " of " + possible + " gold marks";
            workshopList.Clear();
            foreach (var item in Lockstep.Playback.Workshop.Items)
            {
                bool open = gold >= item.Gold;
                var card = new VisualElement();
                card.AddToClassList("workshop-item");
                card.EnableInClassList("workshop-item--locked", !open);
                var head = new VisualElement();
                head.AddToClassList("workshop-item__head");
                head.Add(Styled(new Label(item.Name), "workshop-item__name"));
                head.Add(Styled(new Label(open ? "open" : item.Gold + " gold (" + (item.Gold - gold) + " to go)"), "workshop-item__gold"));
                card.Add(head);
                card.Add(Styled(new Label(item.Description), "workshop-item__text"));
                if (open && item.Key == Lockstep.Playback.Workshop.PaintJobs)
                {
                    var choices = new VisualElement();
                    choices.AddToClassList("workshop-item__choices");
                    for (int i = 0; i < BoardArt.PaintJobs.Length; i++)
                    {
                        int index = i;
                        var b = new Button(() => PaintJobChosen?.Invoke(index)) { text = BoardArt.PaintJobs[i].Name };
                        b.AddToClassList("segment");
                        b.EnableInClassList("segment--selected", i == paintJob);
                        choices.Add(b);
                    }
                    card.Add(choices);
                }
                workshopList.Add(card);
            }
            workshopModal.RemoveFromClassList("modal--hidden");
            workshopModal.BringToFront();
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

        /// <summary>Each robot's errors go to its window; errors not tied to a robot, and the notice, to the level card.</summary>
        public void ShowDiagnostics(CompiledSolution compiled, string notice)
        {
            notices.Clear();
            void Notice(string text)
            {
                var n = new Label(text);
                n.AddToClassList("notice");
                notices.Add(n);
            }
            if (!string.IsNullOrEmpty(notice)) Notice(notice);
            if (compiled == null) return;
            foreach (string e in compiled.SolutionErrors) Notice(e);
            for (int r = 0; r < compiled.Programs.Length && r < windows.Count; r++)
            {
                windows[r].SetDiagnostics(compiled.Programs[r].Diagnostics);
                if (compiled.Programs[r].HasErrors && !windows[r].IsOpen)
                    Notice("Robot " + (r + 1) + " has errors: click it to open its code.");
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

        /// <summary>The line each robot is on (0 for none): on its chip, its window title and the window's line band.</summary>
        public void ShowRobotLines(int[] lines)
        {
            for (int i = 0; i < windows.Count; i++)
            {
                int line = lines != null && i < lines.Length ? lines[i] : 0;
                Color band = art.RobotColor(i);
                band.a = 0.22f;
                windows[i].SetRunningLine(line, band);
                if (i < chipLines.Count) chipLines[i].text = line > 0 ? "line " + line : "";
            }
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

        public void ShowResults(Evaluation evaluation, IReadOnlyList<string> unlocks = null, bool canGoNext = false, ParSpec par = null)
        {
            void Target(Label label, int target, int score)
            {
                bool has = target > 0;
                bool gold = has && evaluation.Passed && score <= target;
                label.text = !has ? "" : gold ? "★ target " + target : "target " + target;
                label.EnableInClassList("stat-target--gold", gold);
            }
            Target(targetCycles, par?.Cycles ?? 0, evaluation.Score.Cycles);
            Target(targetSize, par?.Size ?? 0, evaluation.Score.Size);
            Target(targetCrew, par?.Crew ?? 0, evaluation.Score.Crew);
            resultsUnlocks.Clear();
            if (unlocks != null)
                foreach (string line in unlocks) resultsUnlocks.Add(Styled(new Label(line), "results-unlock"));
            resultsNext.style.display = evaluation.Passed && canGoNext ? DisplayStyle.Flex : DisplayStyle.None;
            results.RemoveFromClassList("results--hidden");
            results.BringToFront();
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

        // ---- settings ----

        /// <summary>Gives the panel the settings object it edits in place.</summary>
        public void BindSettings(GameSettings value)
        {
            settings = value;
            foreach (RobotWindow w in windows) w.Editor.SetFontSize(settings.EditorFontSize);
            fontPreview.style.fontSize = settings.EditorFontSize;
        }

        public bool SettingsOpen => !settingsModal.ClassListContains("modal--hidden");

        public void OpenSettings()
        {
            if (settings == null) return;
            RefreshSettings();
            settingsModal.RemoveFromClassList("modal--hidden");
            settingsModal.BringToFront();
        }

        public void CloseSettings() => settingsModal.AddToClassList("modal--hidden");

        void SetFontSize(int size)
        {
            settings.EditorFontSize = Mathf.Clamp(size, GameSettings.MinFontSize, GameSettings.MaxFontSize);
            foreach (RobotWindow w in windows) w.Editor.SetFontSize(settings.EditorFontSize);
            fontPreview.style.fontSize = settings.EditorFontSize;
            RefreshSettings();
            SettingsChanged?.Invoke();
        }

        void RefreshSettings()
        {
            for (int i = 0; i < displayButtons.Count; i++)
                displayButtons[i].EnableInClassList("segment--selected", (i == 1) == settings.Fullscreen);

            fontSizeValue.text = settings.EditorFontSize + " px";
            for (int i = 0; i < unlockButtons.Count; i++)
                unlockButtons[i].EnableInClassList("segment--selected", (i == 1) == settings.UnlockAll);
            unlockNote.text = settings.UnlockAll
                ? "Every level is open. Your solves still count towards the campaign."
                : "Levels open as you solve them. You can always skip one level in a chapter.";

            Vector2Int current = settings.Current;
            Vector2Int display = GameSettings.DisplaySize;
            Vector2 scrolled = resolutionList.scrollOffset;
            resolutionList.Clear();
            resolutionList.schedule.Execute(() => resolutionList.scrollOffset = scrolled);
            foreach (Vector2Int size in GameSettings.Options())
            {
                Vector2Int choice = size;
                bool fits = GameSettings.Fits(size);
                var row = new Button(() =>
                {
                    settings.Width = choice.x;
                    settings.Height = choice.y;
                    RefreshSettings();
                    SettingsChanged?.Invoke();
                });
                row.AddToClassList("resolution-row");
                row.EnableInClassList("resolution-row--selected", size == current);
                // A window larger than the monitor doesn't fit; fullscreen scales any size to fit.
                row.SetEnabled(fits || settings.Fullscreen);
                var label = new Label(size.x + " × " + size.y);
                label.AddToClassList("resolution-row__size");
                row.Add(label);
                var aspect = new Label(GameSettings.AspectName(size));
                aspect.AddToClassList("resolution-row__aspect");
                row.Add(aspect);
                string tag = size == display ? "your display" : !fits ? "larger than your display" : "";
                var tagLabel = new Label(tag);
                tagLabel.AddToClassList("resolution-row__tag");
                row.Add(tagLabel);
                resolutionList.Add(row);
            }

            resolutionNote.text = Application.isEditor
                ? "In the Unity editor the Game view decides the size; the resolution applies when you play the built game."
                : settings.Fullscreen
                    ? "Fullscreen covers your display and renders at the chosen resolution."
                    : "Windowed: the window is resized to the chosen resolution.";
        }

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
                bool visible = viewport.z > 0f && viewport.x > -0.1f && viewport.x < 1.1f && viewport.y > -0.1f && viewport.y < 1.1f;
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
