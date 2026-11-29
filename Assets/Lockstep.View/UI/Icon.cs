using UnityEngine;
using UnityEngine.UIElements;

namespace Lockstep.View
{
    /// <summary>Playback icons drawn with Painter2D, in the element's current text colour.</summary>
    public sealed class Icon : VisualElement
    {
        public enum Shape { Play, Pause, StepForward, StepBack, Rewind, Gear }

        Shape shape;

        public Icon(Shape shape)
        {
            this.shape = shape;
            pickingMode = PickingMode.Ignore;
            AddToClassList("icon");
            generateVisualContent += Draw;
        }

        public void SetShape(Shape value)
        {
            if (value == shape) return;
            shape = value;
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            if (r.width <= 0 || r.height <= 0) return;
            Painter2D p = ctx.painter2D;
            p.fillColor = resolvedStyle.color;
            float s = Mathf.Min(r.width, r.height);
            var o = new Vector2(r.center.x - s / 2f, r.center.y - s / 2f);
            Vector2 P(float x, float y) => o + new Vector2(x * s, y * s);

            switch (shape)
            {
                case Shape.Play:
                    Triangle(p, P(0.22f, 0.12f), P(0.86f, 0.5f), P(0.22f, 0.88f));
                    break;
                case Shape.Pause:
                    Bar(p, P(0.22f, 0.14f), P(0.42f, 0.86f));
                    Bar(p, P(0.58f, 0.14f), P(0.78f, 0.86f));
                    break;
                case Shape.StepForward:
                    Triangle(p, P(0.16f, 0.16f), P(0.66f, 0.5f), P(0.16f, 0.84f));
                    Bar(p, P(0.70f, 0.16f), P(0.84f, 0.84f));
                    break;
                case Shape.StepBack:
                    Triangle(p, P(0.84f, 0.16f), P(0.34f, 0.5f), P(0.84f, 0.84f));
                    Bar(p, P(0.16f, 0.16f), P(0.30f, 0.84f));
                    break;
                case Shape.Rewind:
                    Bar(p, P(0.12f, 0.16f), P(0.25f, 0.84f));
                    Triangle(p, P(0.58f, 0.16f), P(0.27f, 0.5f), P(0.58f, 0.84f));
                    Triangle(p, P(0.90f, 0.16f), P(0.59f, 0.5f), P(0.90f, 0.84f));
                    break;
                case Shape.Gear:
                    Gear(p, P(0.5f, 0.5f), s);
                    break;
            }
        }

        /// <summary>Eight teeth round a ring, with a hole in the middle (odd-even fill).</summary>
        static void Gear(Painter2D p, Vector2 c, float s)
        {
            const int teeth = 8;
            float outer = s * 0.48f, inner = s * 0.36f, hole = s * 0.15f;
            p.BeginPath();
            for (int i = 0; i < teeth * 4; i++)
            {
                // Each tooth: two points out on the tip, two back on the root.
                float a = (i / 4 + (i % 4) * 0.25f - 0.125f) * Mathf.PI * 2f / teeth;
                float r = (i % 4 == 1 || i % 4 == 2) ? outer : inner;
                var pt = c + new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
                if (i == 0) p.MoveTo(pt); else p.LineTo(pt);
            }
            p.ClosePath();
            p.MoveTo(c + new Vector2(hole, 0f));
            p.Arc(c, hole, 0f, 360f);
            p.ClosePath();
            p.Fill(FillRule.OddEven);
        }

        static void Triangle(Painter2D p, Vector2 a, Vector2 b, Vector2 c)
        {
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.LineTo(c);
            p.ClosePath();
            p.Fill();
        }

        static void Bar(Painter2D p, Vector2 min, Vector2 max)
        {
            p.BeginPath();
            p.MoveTo(min);
            p.LineTo(new Vector2(max.x, min.y));
            p.LineTo(max);
            p.LineTo(new Vector2(min.x, max.y));
            p.ClosePath();
            p.Fill();
        }
    }
}
