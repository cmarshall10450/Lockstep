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

            levels = LevelLibrary.LoadAll(LevelsFolder);
            if (levels.Count == 0) ui.ShowOutcome("No levels found in " + LevelsFolder, false);
            else LoadLevel(0);
        }

        void OnDisable() => SaveCode();

        void Hook()
        {
            ui.PrevLevel += () => { if (levelIndex > 0) LoadLevel(levelIndex - 1); };
            ui.NextLevel += () => { if (levelIndex < levels.Count - 1) LoadLevel(levelIndex + 1); };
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

            board.Render(playback, Time.deltaTime, snap);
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
            if (ui.IsTyping || playback == null) return;
            if (Input.GetKeyDown(KeyCode.Space)) PlayPause();
            else if (Input.GetKeyDown(KeyCode.RightArrow)) playback.StepForward();
            else if (Input.GetKeyDown(KeyCode.LeftArrow)) playback.StepBack();
            else if (Input.GetKeyDown(KeyCode.Escape) && ui.ResultsOpen) ui.HideResults();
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
            ui.ShowLevel(index, levels.Count, entry.Level, entry.Error);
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
            notice = playback.Run(solution, caseIndex) ? "" : "Fix the errors below, then run again.";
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
            ui.ShowResults(Evaluator.Evaluate(CurrentLevel, compiled, (ulong)DateTime.UtcNow.Ticks));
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
