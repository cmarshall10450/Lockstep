using System.Collections.Generic;
using Lockstep.Playback;
using Lockstep.Sim;
using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// Greybox board made of primitive shapes. Grid (x, y) maps to world (x, 0, -y), so row 0
    /// is at the top of a top-down camera. Works in both the Built-in and URP pipelines because
    /// primitives come with the active pipeline's default material.
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        static readonly Color[] RobotColors =
        {
            new Color(0.95f, 0.55f, 0.15f), new Color(0.25f, 0.6f, 0.95f), new Color(0.6f, 0.85f, 0.3f),
            new Color(0.85f, 0.4f, 0.85f), new Color(0.95f, 0.85f, 0.25f), new Color(0.3f, 0.85f, 0.8f),
            new Color(0.95f, 0.45f, 0.5f), new Color(0.6f, 0.6f, 0.95f), new Color(0.75f, 0.6f, 0.45f),
        };

        static readonly Color WallColor = new Color(0.32f, 0.34f, 0.38f);
        static readonly Color FloorColor = new Color(0.78f, 0.79f, 0.8f);
        // Darker than the robot colours so a robot standing on an input or output still stands out.
        static readonly Color InputColor = new Color(0.25f, 0.5f, 0.3f);
        static readonly Color OutputColor = new Color(0.28f, 0.32f, 0.55f);
        static readonly Color FailColor = new Color(0.9f, 0.15f, 0.15f);

        /// <summary>A body and the label that floats above it.</summary>
        sealed class Piece
        {
            public GameObject Body;
            public Renderer Renderer;
            public TextMesh Label;
            public float LabelHeight;

            public void Place(Vector3 pos)
            {
                Body.transform.localPosition = pos;
                Label.transform.localPosition = new Vector3(pos.x, LabelHeight, pos.z);
            }

            public void SetActive(bool active)
            {
                if (Body.activeSelf != active) Body.SetActive(active);
                if (Label.gameObject.activeSelf != active) Label.gameObject.SetActive(active);
            }
        }

        LevelDef level;
        Font font;
        Piece[] robots = new Piece[0];
        TextMesh[] inputCounts = new TextMesh[0];
        readonly Dictionary<int, Piece> crates = new Dictionary<int, Piece>();
        GameObject failMarker;

        public LevelDef Level => level;

        public void Build(LevelDef newLevel)
        {
            Clear();
            level = newLevel;
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width; x++)
                {
                    var p = new Int2(x, y);
                    TileKind kind = level.TileAt(p);
                    if (kind == TileKind.Wall)
                    {
                        Block(PrimitiveType.Cube, Cell(p, 0.3f), new Vector3(1f, 0.6f, 1f), WallColor, "Wall");
                        continue;
                    }

                    Color color = kind == TileKind.Input ? InputColor : kind == TileKind.Output ? OutputColor : FloorColor;
                    Block(PrimitiveType.Cube, Cell(p, -0.05f), new Vector3(0.96f, 0.1f, 0.96f), color, kind.ToString());

                    // Tile names go in the top-left corner, outside the robot's footprint,
                    // so a robot standing on the tile doesn't hide them.
                    if (kind == TileKind.Input)
                    {
                        Label(level.Inputs[level.InputIndexAt(p)].Id.ToString(), Cell(p, 0.01f) + TileCorner, 0.3f, Color.white, TextAnchor.UpperLeft);
                    }
                    else if (kind == TileKind.Output)
                    {
                        OutputSpec spec = level.Outputs[level.OutputIndexAt(p)];
                        string text = spec.Id.ToString();
                        if (spec.Accept.Kind != FilterKind.All) text += " " + spec.Accept;
                        Label(text, Cell(p, 0.01f) + TileCorner, 0.3f, Color.white, TextAnchor.UpperLeft);
                    }
                }
            }

            inputCounts = new TextMesh[level.Inputs.Length];
            for (int i = 0; i < level.Inputs.Length; i++)
                inputCounts[i] = Label("", Cell(level.Inputs[i].Pos, 0.01f) + new Vector3(0.44f, 0, -0.44f), 0.3f, Color.white, TextAnchor.LowerRight);

            robots = new Piece[level.RobotCount];
            for (int r = 0; r < robots.Length; r++)
            {
                robots[r] = MakePiece(PrimitiveType.Cylinder, new Vector3(0.7f, 0.3f, 0.7f), RobotColors[r % RobotColors.Length],
                    (r + 1).ToString(), 0.62f, 0.7f, "Robot " + (r + 1));
                robots[r].Place(Cell(level.RobotStarts[r], 0.3f));
            }

            failMarker = Block(PrimitiveType.Cube, Vector3.zero, new Vector3(1.02f, 0.02f, 1.02f), FailColor, "Failure");
            failMarker.SetActive(false);
        }

        public void Clear()
        {
            for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
            crates.Clear();
            robots = new Piece[0];
            inputCounts = new TextMesh[0];
            failMarker = null;
            level = null;
        }

        public void Render(PlaybackController pb)
        {
            if (level == null) return;

            bool failed = pb.HasRun && pb.ShowingFailure;
            Failure failure = failed ? pb.Sim.Failure : null;

            for (int r = 0; r < robots.Length; r++)
            {
                Vec2 pos = pb.RobotPosition(r);
                robots[r].Place(Cell(pos, 0.3f));
                // A carried crate sits on the robot and shows its own value; the robot's number would print on top of it.
                bool carrying = pb.HasRun && pb.Shown.Robots[r].IsHolding;
                if (robots[r].Label.gameObject.activeSelf == carrying) robots[r].Label.gameObject.SetActive(!carrying);
                Color color = RobotColors[r % RobotColors.Length];
                if (failure != null && System.Array.IndexOf(failure.Robots, r) >= 0) color = FailColor;
                else if (pb.HasRun && pb.Shown.Robots[r].Halted) color = Color.Lerp(color, Color.gray, 0.6f);
                robots[r].Renderer.material.color = color;
            }

            var seen = new HashSet<int>();
            foreach (CrateView c in pb.Crates())
            {
                seen.Add(c.Id);
                if (!crates.TryGetValue(c.Id, out Piece piece))
                {
                    float hue = (c.Value % 10) / 10f * 0.85f;
                    piece = MakePiece(PrimitiveType.Cube, Vector3.one * 0.42f, Color.HSVToRGB(hue, 0.5f, 0.95f),
                        c.Value.ToString(), 0f, 0.5f, "Crate " + (c.Id + 1));
                    crates[c.Id] = piece;
                }
                float y = c.Place == CratePlace.Carried ? 0.82f : 0.21f; // carried crates sit on top of the robot
                piece.LabelHeight = y + 0.22f;
                piece.Place(Cell(c.Pos, y));
                piece.SetActive(true);
            }
            foreach (var kv in crates)
                if (!seen.Contains(kv.Key)) kv.Value.SetActive(false);

            for (int i = 0; i < inputCounts.Length; i++)
            {
                int waiting = pb.WaitingAt(i);
                inputCounts[i].text = waiting > 1 ? "+" + (waiting - 1) : "";
            }

            bool showMarker = failure != null && failure.HasPosition;
            if (failMarker.activeSelf != showMarker) failMarker.SetActive(showMarker);
            if (showMarker) failMarker.transform.localPosition = Cell(failure.Position, 0.01f);
        }

        static readonly Vector3 TileCorner = new Vector3(-0.44f, 0f, 0.44f);

        static Vector3 Cell(Int2 p, float height) => new Vector3(p.X, height, -p.Y);

        static Vector3 Cell(Vec2 p, float height) => new Vector3(p.X, height, -p.Y);

        GameObject Block(PrimitiveType type, Vector3 pos, Vector3 scale, Color color, string name)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;

            // Matte, shadowless greybox: the default material is glossy enough to mirror the sky,
            // which turns flat floor tiles into white-to-blue gradients, and shadows smear across tiles.
            var renderer = go.GetComponent<Renderer>();
            Material mat = renderer.material;
            mat.color = color;
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0f); // Built-in Standard
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0f); // URP Lit
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            return go;
        }

        Piece MakePiece(PrimitiveType type, Vector3 scale, Color color, string text, float labelHeight, float labelSize, string name)
        {
            GameObject body = Block(type, Vector3.zero, scale, color, name);
            return new Piece
            {
                Body = body,
                Renderer = body.GetComponent<Renderer>(),
                Label = Label(text, Vector3.zero, labelSize, Color.black),
                LabelHeight = labelHeight,
            };
        }

        /// <summary>Flat text facing a top-down camera. size is roughly the letter height in tiles.</summary>
        TextMesh Label(string text, Vector3 pos, float size, Color color, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.fontSize = 64;
            tm.characterSize = size * 10f / 64f;
            tm.anchor = anchor;
            tm.alignment = TextAlignment.Left;
            tm.color = color;
            tm.text = text;

            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) mr = go.AddComponent<MeshRenderer>();
            if (font != null) mr.sharedMaterial = font.material;
            return tm;
        }
    }
}
