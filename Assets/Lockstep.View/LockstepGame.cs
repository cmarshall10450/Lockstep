using System;
using System.Collections.Generic;
using System.IO;
using Lockstep.Playback;
using Lockstep.Sim;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>
    /// The game: loads levels and saved code, runs and plays back solutions, and connects the 3D
    /// board (<see cref="BoardView"/>) with the UI Toolkit interface (<see cref="GameUI"/>).
    /// Rules live in Lockstep.Sim and the timeline in Lockstep.Playback; this only wires them up.
    /// </summary>
    public sealed class LockstepGame : MonoBehaviour
    {
        static readonly double[] Speeds = { 1, 4, 16, 64 };
        const float CompileDelay = 0.25f;
        const float SaveDelay = 1f;

        public BoardArt Art;
        public UIDocument Document;

        // The editor reads Assets/Levels directly. A build has no Assets folder, so the build
        // step (Lockstep.View.Editor.LevelsBuildStep) ships the same files in StreamingAssets.
#if UNITY_EDITOR
        static string LevelsFolder => Path.Combine(Application.dataPath, "Levels");
#else
        static string LevelsFolder => Path.Combine(Application.streamingAssetsPath, "Levels");
#endif

        List<LevelLibrary.Entry> levels = new List<LevelLibrary.Entry>();
        int levelIndex;
        SolutionStore store;
        Campaign campaign;
        Progress progress;
        string progressPath;
        // The -unlock-all launch flag; the Settings switch is saved in GameSettings.
        bool unlockAllFlag;
        GameSettings settings;
        Solution solution;
        PlaybackController playback;
        CompiledSolution liveCompile;
        BoardView board;
        BoardCamera boardCamera;
        GameUI ui;
        BoardInput input;

        int caseIndex;
        int speedIndex = 1;
        bool codeChanged;
        string notice = "";
        float compileAt = -1f;
        float saveAt = -1f;
        double lastTime;

        LevelDef CurrentLevel => levels.Count > 0 ? levels[levelIndex].Level : null;

        void Start()
        {
            SetUpCamera();
            SetUpLighting();

            store = new SolutionStore(Path.Combine(Application.persistentDataPath, "solutions"));
            board = new GameObject("Board").AddComponent<BoardView>();
            board.Init(Art);

            settings = GameSettings.Load();
            if (settings.HasResolution) settings.ApplyDisplay();

            Font uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            ui = new GameUI(Document.rootVisualElement, Art, uiFont, MonospaceFont());
            ui.BindSettings(settings);
            input = new BoardInput(boardCamera, board, ui);
            input.RobotClicked += ui.OpenRobot;
            Hook();
            ui.SelectSpeed(speedIndex);

            progressPath = Path.Combine(Application.persistentDataPath, "progress.txt");
            progress = Progress.Load(progressPath);
            unlockAllFlag = Array.IndexOf(Environment.GetCommandLineArgs(), "-unlock-all") >= 0;

            campaign = LevelLibrary.LoadCampaign(LevelsFolder, out string campaignError);
            if (campaignError != null) Debug.LogWarning("Lockstep: " + campaignError + " (every level is open)");
            levels = LevelLibrary.InCampaignOrder(LevelLibrary.LoadAll(LevelsFolder), campaign);
            if (levels.Count == 0) ui.ShowOutcome("No levels found in " + LevelsFolder, false);
            else LoadLevel(StartingLevel());
        }

        // ---- progression ----

        bool UnlockAll => unlockAllFlag || settings.UnlockAll || campaign == null;

        string IdOf(int index) => levels[index].Level != null ? levels[index].Level.Id : null;

        bool IsSolved(string id) => progress.IsSolved(id);

        bool IsOpen(int index)
        {
            string id = IdOf(index);
            return UnlockAll || id == null || campaign.IsOpen(id, IsSolved, Gold);
        }

        ParSpec ParOf(string id) => LevelById(id)?.Par;

        int Gold => Rewards.TotalGold(progress, ParOf);

        int PossibleGold
        {
            get
            {
                var all = new List<LevelDef>();
                foreach (var e in levels) if (e.Level != null) all.Add(e.Level);
                return Rewards.PossibleGold(all);
            }
        }

        /// <summary>Workshop tools are open with enough gold (or with every level open, for testing).</summary>
        bool ToolOpen(string key) => UnlockAll && campaign != null || Workshop.IsOpen(key, Gold);

        void RefreshTools()
        {
            ui.SetTools(ToolOpen(Workshop.RandomCases), ToolOpen(Workshop.Breakpoints), ToolOpen(Workshop.RobotLanes), ToolOpen(Workshop.WaitGraph));
            Color[] paint = ToolOpen(Workshop.PaintJobs) && settings.PaintJob > 0 && settings.PaintJob < BoardArt.PaintJobs.Length
                ? BoardArt.PaintJobs[settings.PaintJob].Colors : null;
            Art.PaintOverride = paint;
        }

        void ShowWorkshop() => ui.ShowWorkshop(UnlockAll && campaign != null ? PossibleGold : Gold, PossibleGold, settings.PaintJob);

        /// <summary>"Best 7 · 4 · 1   targets 7 · 4 · 1  ★★☆" under the chips.</summary>
        string BestLine(LevelDef level)
        {
            if (level == null || !level.Par.Any) return null;
            string targets = "targets " + level.Par.Cycles + " cycles · " + level.Par.Size + " size · " + level.Par.Crew + " robots";
            LevelRecord r = progress.Record(level.Id);
            if (r == null) return targets;
            GoldMarks marks = GoldMarks.Of(r, level.Par);
            return "best " + r.BestCycles + " · " + r.BestSize + " · " + r.BestCrew + "   " + targets + "   "
                + new string('★', marks.Count) + new string('☆', 3 - marks.Count);
        }

        LevelDef LevelById(string id)
        {
            foreach (var e in levels)
                if (e.Level != null && e.Level.Id == id) return e.Level;
            return null;
        }

        /// <summary>Where the player left off, or the first open level they haven't solved.</summary>
        int StartingLevel()
        {
            for (int i = 0; i < levels.Count; i++)
                if (IdOf(i) == progress.LastLevel && IsOpen(i)) return i;
            for (int i = 0; i < levels.Count; i++)
                if (IsOpen(i) && !IsSolved(IdOf(i))) return i;
            return 0;
        }

        int NeighbourOpen(int from, int step)
        {
            for (int i = from + step; i >= 0 && i < levels.Count; i += step)
                if (IsOpen(i)) return i;
            return -1;
        }

        /// <summary>The next open level after this one that isn't solved yet, else the next open one.</summary>
        int NextToPlay()
        {
            for (int i = levelIndex + 1; i < levels.Count; i++)
                if (IsOpen(i) && !IsSolved(IdOf(i))) return i;
            for (int i = 0; i < levelIndex; i++)
                if (IsOpen(i) && !IsSolved(IdOf(i))) return i;
            return NeighbourOpen(levelIndex, 1);
        }

        List<string> Introduced(string id) =>
            campaign != null && campaign.Contains(id) ? Manual.Introduced(campaign, LevelById, id) : new List<string>();

        void RefreshManualPages()
        {
            var open = new List<LevelDef>();
            for (int i = 0; i < levels.Count; i++)
                if (levels[i].Level != null && IsOpen(i)) open.Add(levels[i].Level);
            ui.SetManualPages(Manual.Unlocked(open));
        }

        void SaveProgress()
        {
            try
            {
                progress.Save(progressPath);
            }
            catch (IOException e)
            {
                Debug.LogWarning("Couldn't save progress: " + e.Message);
            }
        }

        void ShowFloorPlan()
        {
            var chapters = new List<GameUI.ChapterNode>();
            var listed = new HashSet<int>();
            if (campaign != null)
            {
                foreach (Chapter ch in campaign.Chapters)
                {
                    var node = new GameUI.ChapterNode { Number = ch.Number, Name = ch.Name, Open = UnlockAll || campaign.IsChapterOpen(ch, IsSolved) };
                    foreach (string id in ch.Levels)
                    {
                        int i = levels.FindIndex(e => e.Level != null && e.Level.Id == id);
                        if (i < 0) continue;
                        listed.Add(i);
                        node.Levels.Add(LevelNode(i));
                        if (IsSolved(id)) node.Solved++;
                    }
                    chapters.Add(node);
                }
            }
            var extra = new GameUI.ChapterNode { Number = 0, Name = campaign == null ? "Levels" : "Extras", Open = true };
            for (int i = 0; i < levels.Count; i++)
            {
                if (listed.Contains(i)) continue;
                extra.Levels.Add(LevelNode(i));
                if (IsSolved(IdOf(i))) extra.Solved++;
            }
            if (extra.Levels.Count > 0) chapters.Add(extra);

            int solved = 0;
            for (int i = 0; i < levels.Count; i++) if (IdOf(i) != null && IsSolved(IdOf(i))) solved++;
            ui.ShowLevelSelect(chapters, solved + " of " + levels.Count + " levels solved  ·  " + Gold + " of " + PossibleGold + " gold marks"
                + (UnlockAll && campaign != null ? "  ·  every level open (Settings)" : ""));
        }

        GameUI.LevelNode LevelNode(int i)
        {
            string id = IdOf(i);
            return new GameUI.LevelNode
            {
                Index = i,
                Title = levels[i].Level != null ? levels[i].Level.Title : "Broken level",
                Open = IsOpen(i),
                Solved = id != null && IsSolved(id),
                Current = i == levelIndex,
                HasNew = id != null && Introduced(id).Count > 0,
                Reason = id != null && campaign != null ? campaign.LockReason(id, IsSolved, Gold, x => LevelById(x)?.Title ?? x) : "",
                Gold = id != null && levels[i].Level != null ? GoldMarks.Of(progress.Record(id), levels[i].Level.Par).Count : 0,
                GoldPossible = levels[i].Level != null && levels[i].Level.Par.Any ? 3 : 0,
            };
        }

        void OnDisable() => SaveCode();

        void Hook()
        {
            ui.PrevLevel += () => { int i = NeighbourOpen(levelIndex, -1); if (i >= 0) LoadLevel(i); };
            ui.NextLevel += () => { int i = NeighbourOpen(levelIndex, 1); if (i >= 0) LoadLevel(i); };
            ui.OpenLevels += ShowFloorPlan;
            ui.OpenWorkshop += ShowWorkshop;
            ui.PaintJobChosen += i =>
            {
                settings.PaintJob = i;
                settings.Save();
                RefreshTools();
                LoadLevel(levelIndex); // repaint the robots, windows and chips
                ShowWorkshop();
            };
            ui.RandomCase += () =>
            {
                caseIndex = -1;
                ui.SelectCase(-1);
                Run();
            };
            ui.LevelChosen += i => { ui.HideLevelSelect(); if (IsOpen(i)) LoadLevel(i); };
            ui.ResultsNext += () => { int i = NextToPlay(); ui.HideResults(); if (i >= 0) LoadLevel(i); };
            ui.ManualPageShown += topic =>
            {
                if (progress.HasSeen(topic)) return;
                progress.MarkSeen(topic);
                SaveProgress();
            };
            ui.Run += Run;
            ui.Submit += Submit;
            ui.ResetView += () => boardCamera.ResetView();
            ui.CaseSelected += i =>
            {
                caseIndex = i;
                ui.SelectCase(i);
                if (playback != null && playback.HasRun) Run();
            };
            ui.SpeedSelected += i => { speedIndex = i; ui.SelectSpeed(i); };
            ui.CodeChanged += OnCodeChanged;
            ui.Rewind += () => { if (playback == null) return; playback.Playing = false; playback.Seek(0); };
            ui.StepBack += () => playback?.StepBack();
            ui.StepForward += () => playback?.StepForward();
            ui.PlayPause += PlayPause;
            ui.Scrubbed += t => { if (playback == null || !playback.HasRun) return; playback.Playing = false; playback.Seek(t); };
            ui.SettingsChanged += () =>
            {
                settings.Save();
                settings.ApplyDisplay();
                // The unlock switch changes which levels, manual pages and tools are open.
                RefreshManualPages();
                RefreshTools();
                if (levels.Count > 0) ShowLevelHeader();
            };
        }

        // ---- per frame ----

        void Update()
        {
            HandleKeys();

            if (compileAt >= 0f && Time.unscaledTime >= compileAt) CompileLive();
            if (saveAt >= 0f && Time.unscaledTime >= saveAt) SaveCode();

            if (playback == null || CurrentLevel == null) return;
            playback.TicksPerSecond = Speeds[speedIndex];
            playback.Update(Time.deltaTime);

            // Smooth turning only while playing at a watchable speed; scrubbing and stepping snap.
            bool jumped = Math.Abs(playback.Time - lastTime) > 1.01;
            bool snap = !playback.Playing || jumped || speedIndex >= 2;
            lastTime = playback.Time;

            CheckBreakpoints();
            board.Render(playback, Time.deltaTime, snap);
            ui.SetLanesTime((float)playback.Time);
            ui.ShowWaits(playback.HasRun ? playback.DescribeWaits() : null);
            input.Update(Time.unscaledDeltaTime);
            boardCamera.Update(board.WorldBounds, ui.BoardScreenRect, Time.unscaledDeltaTime, false);
            ui.SyncWorldLabels(board.Labels, boardCamera.Camera);
            ShowPlayback();
        }

        void HandleKeys()
        {
            if (ui == null) return;
            if (ui.SettingsOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) ui.CloseSettings();
                return;
            }
            if (ui.WorkshopOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) ui.HideWorkshop();
                return;
            }
            if (ui.LevelSelectOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.L)) ui.HideLevelSelect();
                return;
            }
            // Run controls: function keys and Ctrl combinations. They type nothing (the code
            // editor swallows them), so they work while you're typing. List: GameUI.Shortcuts.
            if (RunShortcuts()) return;

            if (ui.IsTyping) return;
            if (Input.GetKeyDown(KeyCode.L)) { ShowFloorPlan(); return; }
            if (Input.GetKeyDown(KeyCode.M)) { ui.ToggleManual(); return; }
            if (playback == null) return;
            if (Input.GetKeyDown(KeyCode.Space)) PlayPause();
            else if (Input.GetKeyDown(KeyCode.RightArrow)) playback.StepForward();
            else if (Input.GetKeyDown(KeyCode.LeftArrow)) playback.StepBack();
            else if (Input.GetKeyDown(KeyCode.Escape) && ui.ResultsOpen) ui.HideResults();
        }

        /// <summary>Handles one run shortcut if pressed this frame. True if one was.</summary>
        bool RunShortcuts()
        {
            if (playback == null) return false;
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);

            if (ctrl && shift && enter) Submit();
            else if (Input.GetKeyDown(KeyCode.F5) || (ctrl && enter)) Run();
            else if (Input.GetKeyDown(KeyCode.F6)) PlayPause();
            else if (Input.GetKeyDown(KeyCode.F7) || (ctrl && Input.GetKeyDown(KeyCode.LeftBracket))) playback.StepBack();
            else if (Input.GetKeyDown(KeyCode.F8) || (ctrl && Input.GetKeyDown(KeyCode.RightBracket))) playback.StepForward();
            else if (Input.GetKeyDown(KeyCode.F9)) { playback.Playing = false; playback.Seek(0); }
            else if (ctrl && Input.GetKeyDown(KeyCode.UpArrow)) SetSpeed(speedIndex + 1);
            else if (ctrl && Input.GetKeyDown(KeyCode.DownArrow)) SetSpeed(speedIndex - 1);
            else return false;
            return true;
        }

        void SetSpeed(int index)
        {
            speedIndex = Mathf.Clamp(index, 0, Speeds.Length - 1);
            ui.SelectSpeed(speedIndex);
        }

        int lastFrame;

        /// <summary>Pauses when a robot arrives on a line with a breakpoint (a workshop tool).</summary>
        void CheckBreakpoints()
        {
            if (!playback.HasRun) return;
            int frame = playback.Frame;
            if (frame == lastFrame) return;
            int from = lastFrame;
            lastFrame = frame;
            if (!playback.Playing || frame < from) return;
            for (int f = from + 1; f <= frame; f++)
            {
                for (int r = 0; r < CurrentLevel.RobotCount; r++)
                {
                    int line = playback.LineAt(f, r);
                    if (line == 0 || line == playback.LineAt(f - 1, r)) continue;
                    foreach (int b in ui.Breakpoints(r))
                    {
                        if (b != line) continue;
                        playback.Playing = false;
                        playback.Seek(f);
                        lastFrame = f;
                        notice = "Robot " + (r + 1) + " reached the breakpoint on line " + line + ".";
                        ShowDiagnostics();
                        return;
                    }
                }
            }
        }

        void ShowPlayback()
        {
            LevelDef level = CurrentLevel;
            bool hasRun = playback.HasRun;
            ui.ShowTimeline(hasRun, playback.Playing, playback.Time, playback.LastTick, playback.Frame);

            var lines = new int[level.RobotCount];
            var status = new string[level.RobotCount];
            for (int r = 0; r < level.RobotCount; r++)
            {
                lines[r] = playback.RobotLine(r);
                status[r] = hasRun ? playback.DescribeRobot(r) : "ready";
            }
            // Once the code has changed the recorded run's line numbers no longer match it.
            ui.ShowRobotLines(hasRun && !codeChanged ? lines : null);
            ui.ShowStatus(status, hasRun ? playback.DescribeSync() : "");

            string outcome = hasRun ? playback.OutcomeText() : "";
            if (hasRun && playback.CaseIndex < 0 && outcome.Length > 0) outcome = "Random case (seed " + playback.Seed + "): " + outcome;
            ui.ShowOutcome(outcome, hasRun && playback.Sim.Status == SimStatus.Won);
        }

        // ---- levels and code ----

        void LoadLevel(int index)
        {
            SaveCode();
            levelIndex = index;
            caseIndex = 0;
            codeChanged = false;
            notice = "";
            lastTime = 0;

            LevelLibrary.Entry entry = levels[index];
            RefreshTools();
            ShowLevelHeader(full: true);
            RefreshManualPages();
            ui.ShowLanes(null);
            ui.ShowWaits(null);
            lastFrame = 0;
            if (entry.Level != null)
            {
                progress.LastLevel = entry.Level.Id;
                SaveProgress();
                // The first time a level brings in something new, open its manual page.
                foreach (string topic in Introduced(entry.Level.Id))
                {
                    if (progress.HasSeen(topic)) continue;
                    ui.OpenManual(topic);
                    break;
                }
            }
            if (entry.Level == null)
            {
                playback = null;
                solution = null;
                board.Clear();
                ui.ShowDiagnostics(null, entry.Error);
                return;
            }

            solution = store.Load(entry.Level);
            playback = new PlaybackController(entry.Level);
            board.Build(entry.Level);
            boardCamera.ResetView();
            boardCamera.Update(board.WorldBounds, ui.BoardScreenRect, 0f, true);
            ui.SelectCase(caseIndex);
            ui.SetRunStale(false);
            for (int r = 0; r < entry.Level.RobotCount; r++) ui.SetCode(r, solution.Sources[r], entry.Level);
            CompileLive();
        }

        void ShowLevelHeader(bool full = false)
        {
            LevelLibrary.Entry entry = levels[levelIndex];
            string id = entry.Level != null ? entry.Level.Id : null;
            Chapter chapter = id != null && campaign != null ? campaign.ChapterOf(id) : null;
            if (full) ui.ShowLevel(levelIndex, levels.Count, entry.Level, entry.Error, chapter != null ? chapter.Name : null,
                Manual.TopicsOf(entry.Level), id != null ? Introduced(id) : null,
                NeighbourOpen(levelIndex, -1) >= 0, NeighbourOpen(levelIndex, 1) >= 0);
            else ui.ShowLevelHeader(levelIndex, levels.Count, entry.Level, entry.Error, chapter != null ? chapter.Name : null,
                Manual.TopicsOf(entry.Level), id != null ? Introduced(id) : null,
                NeighbourOpen(levelIndex, -1) >= 0, NeighbourOpen(levelIndex, 1) >= 0);
            ui.ShowBest(BestLine(entry.Level));
        }

        void OnCodeChanged(int robot, string text)
        {
            if (solution == null || robot >= solution.Sources.Count) return;
            solution.Sources[robot] = text;
            if (playback.HasRun && !codeChanged)
            {
                codeChanged = true;
                ui.SetRunStale(true);
            }
            compileAt = Time.unscaledTime + CompileDelay;
            saveAt = Time.unscaledTime + SaveDelay;
        }

        void CompileLive()
        {
            compileAt = -1f;
            if (solution == null) return;
            liveCompile = CompiledSolution.Compile(CurrentLevel, solution);
            if (!liveCompile.HasErrors) notice = "";
            ShowDiagnostics();
        }

        void ShowDiagnostics()
        {
            if (liveCompile == null || liveCompile.Programs.Length != CurrentLevel.RobotCount) return;
            ui.ShowDiagnostics(liveCompile, notice);
        }

        void SaveCode()
        {
            saveAt = -1f;
            if (solution == null || CurrentLevel == null || store == null) return;
            try
            {
                store.Save(CurrentLevel.Id, solution);
            }
            catch (IOException e)
            {
                Debug.LogWarning("Couldn't save solution: " + e.Message);
            }
        }

        // ---- actions ----

        void Run()
        {
            if (playback == null) return;
            SaveCode();
            ui.HideResults();
            codeChanged = false;
            ui.SetRunStale(false);
            lastTime = 0;
            bool ok = caseIndex < 0
                ? playback.RunRandom(solution, (ulong)DateTime.UtcNow.Ticks)
                : playback.Run(solution, caseIndex);
            notice = ok ? "" : "Fix the errors below, then run again.";
            lastFrame = 0;
            ui.ShowLanes(ok ? playback.Lanes() : null);
            CompileLive();
        }

        void Submit()
        {
            if (playback == null) return;
            SaveCode();
            var compiled = CompiledSolution.Compile(CurrentLevel, solution);
            if (compiled.HasErrors)
            {
                notice = "Fix the errors below, then submit again.";
                liveCompile = compiled;
                ShowDiagnostics();
                return;
            }
            notice = "";
            Evaluation evaluation = Evaluator.Evaluate(CurrentLevel, compiled, (ulong)DateTime.UtcNow.Ticks);
            var lines = new List<string>();
            if (evaluation.Passed)
            {
                bool first = !progress.IsSolved(CurrentLevel.Id);
                Unlocks unlocks = progress.RecordSolved(CurrentLevel.Id, evaluation.Score, DateTime.UtcNow, campaign, ParOf);
                SaveProgress();
                if (first) lines.Add("Level solved: " + (progress.SolvedCount) + " of " + levels.Count + " done.");
                foreach (string mark in unlocks.NewGold) lines.Add("★ Gold mark for " + mark + "  (" + unlocks.GoldAfter + " of " + PossibleGold + ")");
                foreach (WorkshopItem item in unlocks.Workshop) lines.Add("Workshop: " + item.Name + " is ready.");
                foreach (Chapter ch in unlocks.Chapters) lines.Add("Chapter " + ch.Number + " open: " + ch.Name);
                foreach (string id in unlocks.Levels)
                {
                    LevelDef level = LevelById(id);
                    List<string> news = Introduced(id);
                    lines.Add("Unlocked: " + (level != null ? level.Title : id) + (news.Count > 0 ? "  (new: " + string.Join(", ", news) + ")" : ""));
                }
                RefreshManualPages();
                RefreshTools();
                ShowLevelHeader();
            }
            int next = NextToPlay();
            ui.ShowResults(evaluation, lines, next >= 0 && next != levelIndex, CurrentLevel.Par);
        }

        void PlayPause()
        {
            if (playback == null) return;
            if (!playback.HasRun) Run();
            else playback.TogglePlay();
        }

        // ---- scene setup ----

        void SetUpCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
            }
            boardCamera = new BoardCamera(cam, Art.Background);
        }

        void SetUpLighting()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.46f, 0.55f);
            RenderSettings.ambientEquatorColor = new Color(0.28f, 0.27f, 0.27f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.10f, 0.10f);
            // The factory floor fades into the background colour with distance from the camera,
            // which sits 40 units back from the board.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Art.Background;
            RenderSettings.fogStartDistance = 44f;
            RenderSettings.fogEndDistance = 66f;
        }

        /// <summary>A monospace font from the OS, so code lines up. Nothing is bundled for it.</summary>
        static Font MonospaceFont()
        {
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
            foreach (string name in new[] { "Cascadia Mono", "Consolas", "Menlo", "SF Mono", "DejaVu Sans Mono", "Liberation Mono", "Courier New" })
                if (installed.Contains(name)) return Font.CreateDynamicFontFromOSFont(name, 15);
            return null;
        }
    }
}
