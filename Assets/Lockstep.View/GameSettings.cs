using System.Collections.Generic;
using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// Player settings: window size, windowed or fullscreen, and the code editor's font size.
    /// Saved in PlayerPrefs, so they survive restarts.
    /// </summary>
    public sealed class GameSettings
    {
        public const int MinFontSize = 11;
        public const int MaxFontSize = 28;
        public const int DefaultFontSize = 15;

        const string WidthKey = "lockstep.resolution.width";
        const string HeightKey = "lockstep.resolution.height";
        const string FullscreenKey = "lockstep.fullscreen";
        const string FontKey = "lockstep.editor.fontSize";
        const string UnlockAllKey = "lockstep.unlockAll";
        const string PaintKey = "lockstep.paintJob";

        /// <summary>
        /// The resolutions offered: the common desktop and laptop sizes (16:9, 16:10, 21:9, 4:3),
        /// plus whatever else the display reports.
        /// </summary>
        static readonly Vector2Int[] Common =
        {
            new Vector2Int(1024, 768), new Vector2Int(1280, 720), new Vector2Int(1280, 800), new Vector2Int(1280, 1024),
            new Vector2Int(1366, 768), new Vector2Int(1440, 900), new Vector2Int(1536, 864), new Vector2Int(1600, 900),
            new Vector2Int(1680, 1050), new Vector2Int(1920, 1080), new Vector2Int(1920, 1200), new Vector2Int(2560, 1080),
            new Vector2Int(2560, 1440), new Vector2Int(2560, 1600), new Vector2Int(3440, 1440), new Vector2Int(3840, 2160),
        };

        public int Width;
        public int Height;
        public bool Fullscreen;
        public int EditorFontSize = DefaultFontSize;
        /// <summary>Every level open regardless of progress (for testing; also the -unlock-all launch flag).</summary>
        public bool UnlockAll;
        /// <summary>Index into BoardArt.PaintJobs (a workshop unlock).</summary>
        public int PaintJob;

        /// <summary>True once the player has picked a resolution; until then the game keeps Unity's.</summary>
        public bool HasResolution => Width > 0 && Height > 0;

        public static GameSettings Load()
        {
            return new GameSettings
            {
                Width = PlayerPrefs.GetInt(WidthKey, 0),
                Height = PlayerPrefs.GetInt(HeightKey, 0),
                Fullscreen = PlayerPrefs.GetInt(FullscreenKey, Screen.fullScreen ? 1 : 0) == 1,
                EditorFontSize = Mathf.Clamp(PlayerPrefs.GetInt(FontKey, DefaultFontSize), MinFontSize, MaxFontSize),
                UnlockAll = PlayerPrefs.GetInt(UnlockAllKey, 0) == 1,
                PaintJob = PlayerPrefs.GetInt(PaintKey, 0),
            };
        }

        public void Save()
        {
            PlayerPrefs.SetInt(WidthKey, Width);
            PlayerPrefs.SetInt(HeightKey, Height);
            PlayerPrefs.SetInt(FullscreenKey, Fullscreen ? 1 : 0);
            PlayerPrefs.SetInt(FontKey, EditorFontSize);
            PlayerPrefs.SetInt(UnlockAllKey, UnlockAll ? 1 : 0);
            PlayerPrefs.SetInt(PaintKey, PaintJob);
            PlayerPrefs.Save();
        }

        /// <summary>The size the game is showing now (the saved choice, or the window's size).</summary>
        public Vector2Int Current => HasResolution ? new Vector2Int(Width, Height) : new Vector2Int(Screen.width, Screen.height);

        /// <summary>The monitor's own resolution; a window can't usefully be bigger than this.</summary>
        public static Vector2Int DisplaySize
        {
            get
            {
                Resolution r = Screen.currentResolution;
                int w = Display.main != null && Display.main.systemWidth > 0 ? Display.main.systemWidth : r.width;
                int h = Display.main != null && Display.main.systemHeight > 0 ? Display.main.systemHeight : r.height;
                return new Vector2Int(w, h);
            }
        }

        /// <summary>Every resolution to offer, smallest first, without duplicates.</summary>
        public static List<Vector2Int> Options()
        {
            var set = new HashSet<Vector2Int>(Common);
            // Display-reported modes can include oversized virtual ones (super-resolution modes);
            // only offer those that fit the monitor.
            foreach (Resolution r in Screen.resolutions)
            {
                var size = new Vector2Int(r.width, r.height);
                if (r.width >= 1024 && r.height >= 720 && Fits(size)) set.Add(size);
            }
            set.Add(DisplaySize);
            var list = new List<Vector2Int>(set);
            list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            return list;
        }

        /// <summary>Fits on this monitor. Larger sizes still work fullscreen (Unity scales), but not as a window.</summary>
        public static bool Fits(Vector2Int size)
        {
            Vector2Int display = DisplaySize;
            return size.x <= display.x && size.y <= display.y;
        }

        /// <summary>
        /// Resizes the game. Fullscreen uses a borderless window over the whole monitor, rendered at
        /// the chosen size. The Unity editor ignores this: there the Game view decides the size.
        /// </summary>
        public void ApplyDisplay()
        {
            if (Application.isEditor) return;
            Vector2Int size = Current;
            Screen.SetResolution(size.x, size.y, Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
        }

        public static string AspectName(Vector2Int s)
        {
            float a = (float)s.x / s.y;
            if (Mathf.Abs(a - 16f / 9f) < 0.02f) return "16:9";
            if (Mathf.Abs(a - 16f / 10f) < 0.02f) return "16:10";
            if (Mathf.Abs(a - 5f / 3f) < 0.02f) return "5:3";
            if (Mathf.Abs(a - 4f / 3f) < 0.02f) return "4:3";
            if (Mathf.Abs(a - 5f / 4f) < 0.02f) return "5:4";
            if (a > 2.3f) return "21:9";
            return a.ToString("0.00") + ":1";
        }
    }
}
