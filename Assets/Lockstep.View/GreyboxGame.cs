using System;
using System.Collections.Generic;
using System.IO;
using Lockstep.Playback;
using Lockstep.Sim;
using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// The greybox game: a code panel on the left (IMGUI, so it needs no scene setup or assets)
    /// and the board on the right. Everything is built from code when Play is pressed.
    /// </summary>
    public sealed class GreyboxGame : MonoBehaviour
    {
        const float PanelWidth = 460f;
        static readonly double[] Speeds = { 1, 4, 16, 64 };
        static readonly string[] SpeedNames = { "1x", "4x", "16x", "64x" };

        List<LevelLibrary.Entry> levels = new List<LevelLibrary.Entry>();
        int levelIndex;
        SolutionStore store;
        Solution solution;
        PlaybackController playback;
        BoardView board;
        Camera cam;

        int robotTab;
        int caseIndex;
        int speedIndex = 1;
        bool codeChanged;
        string notice = "";
        Evaluation evaluation;
        Vector2 codeScroll;
        Vector2 panelScroll;

        GUIStyle codeStyle;
        GUIStyle wrapStyle;
        GUIStyle titleStyle;
        GUIStyle errorStyle;
        GUIStyle goodStyle;

        // The editor reads Assets/Levels directly. A build has no Assets folder, so the build
        // step (Lockstep.View.Editor.LevelsBuildStep) ships the same files in StreamingAssets.
#if UNITY_EDITOR
        static string LevelsFolder => Path.Combine(Application.dataPath, "Levels");
#else
        static string LevelsFolder => Path.Combine(Application.streamingAssetsPath, "Levels");
#endif

        void Start()
        {
            SetUpCameraAndLight();
            store = new SolutionStore(Path.Combine(Application.persistentDataPath, "solutions"));
            board = new GameObject("Board").AddComponent<BoardView>();
            levels = LevelLibrary.LoadAll(LevelsFolder);
            if (levels.Count == 0) notice = "No levels found in " + LevelsFolder;
            else LoadLevel(0);
        }

        void Update()
        {
            if (playback == null) return;
            playback.TicksPerSecond = Speeds[speedIndex];
            playback.Update(Time.deltaTime);
            board.Render(playback);
            FrameCamera();
        }

        void OnDisable() => SaveCode();

        // ---- level and code management ----

        LevelDef CurrentLevel => levels.Count > 0 ? levels[levelIndex].Level : null;

        void LoadLevel(int index)
        {
            SaveCode();
            levelIndex = index;
            robotTab = 0;
            caseIndex = 0;
            evaluation = null;
            codeChanged = false;

            LevelLibrary.Entry entry = levels[index];
            if (entry.Level == null)
            {
                notice = entry.Error;
                playback = null;
                solution = null;
                board.Clear();
                return;
            }

            notice = "";
            solution = store.Load(entry.Level);
            playback = new PlaybackController(entry.Level);
            board.Build(entry.Level);
            FrameCamera();
        }

        void SaveCode()
        {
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

        void Run()
        {
            SaveCode();
            evaluation = null;
            codeChanged = false;
            notice = playback.Run(solution, caseIndex) ? "" : "Fix the errors below, then run again.";
        }

        void Evaluate()
        {
            SaveCode();
            var compiled = CompiledSolution.Compile(CurrentLevel, solution);
            if (compiled.HasErrors)
            {
                evaluation = null;
                notice = "Fix the errors below, then submit again.";
                playback.Run(solution, caseIndex); // populates the error list
                return;
            }
            evaluation = Evaluator.Evaluate(CurrentLevel, compiled, (ulong)DateTime.UtcNow.Ticks);
            notice = "";
        }

        // ---- camera ----

        void SetUpCameraAndLight()
        {
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
            }
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.15f, 0.17f);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            if (FindFirstObjectByType<Light>() == null)
            {
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(60f, -30f, 0f);
            }
        }

        /// <summary>Fits the board into the area to the right of the panel.</summary>
        void FrameCamera()
        {
            LevelDef level = CurrentLevel;
            if (level == null || cam == null) return;
            float panel = Mathf.Clamp01(PanelWidth / Mathf.Max(1, Screen.width));
            cam.rect = new Rect(panel, 0f, 1f - panel, 1f);
            float aspect = Mathf.Max(0.1f, cam.aspect);
            cam.orthographicSize = Mathf.Max(level.Height / 2f, level.Width / 2f / aspect) + 0.6f;
            cam.transform.position = new Vector3((level.Width - 1) / 2f, 20f, -(level.Height - 1) / 2f);
        }

        // ---- UI ----

        void MakeStyles()
        {
            if (codeStyle != null) return;
            codeStyle = new GUIStyle(GUI.skin.textArea) { fontSize = 15, wordWrap = false };
            // Ask only for a font this machine has. Passing a missing name (Menlo on Windows)
            // logs a warning every frame and garbles the text area.
            string mono = FirstInstalledFont("Consolas", "Menlo", "DejaVu Sans Mono", "Courier New");
            if (mono != null) codeStyle.font = Font.CreateDynamicFontFromOSFont(mono, 15);
            wrapStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            errorStyle = new GUIStyle(wrapStyle);
            errorStyle.normal.textColor = new Color(1f, 0.55f, 0.5f);
            goodStyle = new GUIStyle(wrapStyle);
            goodStyle.normal.textColor = new Color(0.55f, 0.95f, 0.55f);
        }

        void OnGUI()
        {
            MakeStyles();

            Color old = GUI.color;
            GUI.color = new Color(0.1f, 0.11f, 0.13f, 1f);
            GUI.DrawTexture(new Rect(0, 0, PanelWidth, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;

            GUILayout.BeginArea(new Rect(10, 10, PanelWidth - 20, Screen.height - 20));
            panelScroll = GUILayout.BeginScrollView(panelScroll);

            DrawLevelPicker();
            if (!string.IsNullOrEmpty(notice)) GUILayout.Label(notice, errorStyle);

            LevelDef level = CurrentLevel;
            if (level != null && solution != null)
            {
                if (!string.IsNullOrEmpty(level.Brief)) GUILayout.Label(level.Brief, wrapStyle);
                GUILayout.Label("Instructions: " + (level.Allowed == null ? "all" : string.Join(" ", SortedOps(level))), wrapStyle);
                GUILayout.Space(6);
                DrawEditor(level);
                DrawErrors();
                GUILayout.Space(6);
                DrawRunControls(level);
                DrawTimeline();
                DrawStatus(level);
                DrawEvaluation();
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawLevelPicker()
        {
            GUILayout.BeginHorizontal();
            GUI.enabled = levelIndex > 0;
            if (GUILayout.Button("<", GUILayout.Width(32))) LoadLevel(levelIndex - 1);
            GUI.enabled = true;
            string title = CurrentLevel != null ? (levelIndex + 1) + ". " + CurrentLevel.Title : "Lockstep";
            GUILayout.Label(title, titleStyle);
            GUI.enabled = levelIndex < levels.Count - 1;
            if (GUILayout.Button(">", GUILayout.Width(32))) LoadLevel(levelIndex + 1);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        void DrawEditor(LevelDef level)
        {
            var tabs = new string[level.RobotCount];
            for (int r = 0; r < tabs.Length; r++)
            {
                int line = playback.RobotLine(r);
                tabs[r] = "Robot " + (r + 1) + (playback.HasRun && line > 0 ? "  (line " + line + ")" : "");
            }
            robotTab = Mathf.Clamp(robotTab, 0, tabs.Length - 1);
            robotTab = GUILayout.Toolbar(robotTab, tabs);

            codeScroll = GUILayout.BeginScrollView(codeScroll, GUILayout.Height(280));
            string before = solution.Sources[robotTab];
            string after = GUILayout.TextArea(before, codeStyle, GUILayout.ExpandHeight(true));
            if (after != before)
            {
                solution.Sources[robotTab] = after;
                codeChanged = true;
            }
            GUILayout.EndScrollView();
        }

        void DrawErrors()
        {
            CompiledSolution compiled = playback.Compiled;
            if (compiled == null || !compiled.HasErrors) return;
            foreach (string e in compiled.Errors) GUILayout.Label(e, errorStyle);
        }

        void DrawRunControls(LevelDef level)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Test case", GUILayout.Width(70));
            var cases = new string[level.TestCount];
            for (int i = 0; i < cases.Length; i++) cases[i] = (i + 1).ToString();
            int picked = GUILayout.Toolbar(caseIndex, cases);
            if (picked != caseIndex)
            {
                caseIndex = picked;
                if (playback.HasRun) Run();
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(codeChanged && playback.HasRun ? "Run (code changed)" : "Run", GUILayout.Height(30))) Run();
            if (GUILayout.Button("Submit", GUILayout.Height(30), GUILayout.Width(90))) Evaluate();
            GUILayout.EndHorizontal();
        }

        void DrawTimeline()
        {
            if (!playback.HasRun) return;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("|<", GUILayout.Width(36)))
            {
                playback.Playing = false;
                playback.Seek(0);
            }
            if (GUILayout.Button("<", GUILayout.Width(36))) playback.StepBack();
            if (GUILayout.Button(playback.Playing ? "Pause" : "Play", GUILayout.Width(64))) playback.TogglePlay();
            if (GUILayout.Button(">", GUILayout.Width(36))) playback.StepForward();
            speedIndex = GUILayout.Toolbar(speedIndex, SpeedNames);
            GUILayout.EndHorizontal();

            float t = GUILayout.HorizontalSlider((float)playback.Time, 0f, Mathf.Max(1, playback.LastTick));
            if (Math.Abs(t - playback.Time) > 0.001)
            {
                playback.Playing = false;
                playback.Seek(t);
            }
            GUILayout.Label("Tick " + playback.Frame + " / " + playback.LastTick);
        }

        void DrawStatus(LevelDef level)
        {
            if (!playback.HasRun) return;
            for (int r = 0; r < level.RobotCount; r++)
                GUILayout.Label("Robot " + (r + 1) + ": " + playback.DescribeRobot(r));
            string sync = playback.DescribeSync();
            if (sync.Length > 0) GUILayout.Label(sync);

            string outcome = playback.OutcomeText();
            if (outcome.Length > 0)
                GUILayout.Label(outcome, playback.Sim.Status == SimStatus.Won ? goodStyle : errorStyle);
        }

        void DrawEvaluation()
        {
            if (evaluation == null) return;
            GUILayout.Space(6);
            foreach (CaseResult c in evaluation.Cases)
            {
                string name = c.Case.Hidden ? "Hidden case" : "Case " + (c.Case.Index + 1);
                if (c.Status == SimStatus.Won) GUILayout.Label(name + ": pass (" + c.Ticks + " ticks)", goodStyle);
                else GUILayout.Label(name + ": " + c.Failure, errorStyle);
            }
            if (evaluation.Passed) GUILayout.Label("Score: " + evaluation.Score, goodStyle);
        }

        static string FirstInstalledFont(params string[] names)
        {
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
                if (installed.Contains(name)) return name;
            return null;
        }

        static IEnumerable<string> SortedOps(LevelDef level)
        {
            foreach (Op op in OpNames.All)
                if (level.IsAllowed(op)) yield return OpNames.Name(op);
        }
    }
}
