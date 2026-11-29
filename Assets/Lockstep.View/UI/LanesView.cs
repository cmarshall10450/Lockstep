using System;
using Lockstep.Playback;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>
    /// The robot lanes (a workshop tool): one strip per robot across the whole run, coloured by
    /// what it did each tick, with the playhead on top. Click or drag to scrub.
    /// </summary>
    public sealed class LanesView : VisualElement
    {
        static readonly Color Moving = new Color(0.33f, 0.62f, 0.95f);
        static readonly Color Working = new Color(0.36f, 0.78f, 0.5f);
        static readonly Color Waiting = new Color(0.98f, 0.72f, 0.22f);
        static readonly Color Halted = new Color(0.26f, 0.28f, 0.32f);

        const float RowHeight = 7f, Gap = 3f, SwatchWidth = 6f;

        /// <summary>Time in ticks the player clicked or dragged to.</summary>
        public event Action<float> Scrubbed;

        LaneState[][] lanes = new LaneState[0][];
        Color[] robotColors = new Color[0];
        float time;
        bool dragging;

        public LanesView()
        {
            AddToClassList("lanes");
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(e => { dragging = true; this.CapturePointer(e.pointerId); Scrub(e.localPosition.x); });
            RegisterCallback<PointerMoveEvent>(e => { if (dragging) Scrub(e.localPosition.x); });
            RegisterCallback<PointerUpEvent>(e => { dragging = false; this.ReleasePointer(e.pointerId); });
        }

        public static string Legend => "Lanes: blue moving · green working · amber waiting · grey stopped";

        public void SetRun(LaneState[][] value, Color[] colors)
        {
            lanes = value ?? new LaneState[0][];
            robotColors = colors ?? new Color[0];
            style.height = lanes.Length == 0 ? 0 : lanes.Length * (RowHeight + Gap) + Gap;
            MarkDirtyRepaint();
        }

        public void SetTime(float ticks)
        {
            if (Mathf.Approximately(ticks, time)) return;
            time = ticks;
            MarkDirtyRepaint();
        }

        int Ticks => lanes.Length > 0 ? lanes[0].Length : 0;

        void Scrub(float x)
        {
            if (Ticks == 0) return;
            float width = contentRect.width - SwatchWidth - 4f;
            Scrubbed?.Invoke(Mathf.Clamp01((x - SwatchWidth - 4f) / width) * Ticks);
        }

        void Draw(MeshGenerationContext ctx)
        {
            int ticks = Ticks;
            if (ticks == 0) return;
            Painter2D p = ctx.painter2D;
            float x0 = SwatchWidth + 4f, width = contentRect.width - x0;
            if (width <= 0f) return;
            for (int r = 0; r < lanes.Length; r++)
            {
                float y = Gap + r * (RowHeight + Gap);
                Rect(p, 0f, y, SwatchWidth, RowHeight, r < robotColors.Length ? robotColors[r] : Color.white);
                LaneState[] lane = lanes[r];
                int start = 0;
                for (int k = 1; k <= lane.Length; k++)
                {
                    if (k < lane.Length && lane[k] == lane[start]) continue;
                    float a = x0 + width * start / ticks, b = x0 + width * k / ticks;
                    Rect(p, a, y, Mathf.Max(1f, b - a), RowHeight, ColorOf(lane[start]));
                    start = k;
                }
            }
            float head = x0 + width * Mathf.Clamp01(time / ticks);
            Rect(p, head - 1f, 0f, 2f, contentRect.height, Color.white);
        }

        static Color ColorOf(LaneState s) => s == LaneState.Moving ? Moving : s == LaneState.Working ? Working : s == LaneState.Waiting ? Waiting : Halted;

        static void Rect(Painter2D p, float x, float y, float w, float h, Color c)
        {
            p.fillColor = c;
            p.BeginPath();
            p.MoveTo(new Vector2(x, y));
            p.LineTo(new Vector2(x + w, y));
            p.LineTo(new Vector2(x + w, y + h));
            p.LineTo(new Vector2(x, y + h));
            p.ClosePath();
            p.Fill();
        }
    }
}
