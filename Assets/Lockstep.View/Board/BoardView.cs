using System.Collections.Generic;
using Lockstep.Playback;
using Lockstep.Sim;
using UnityEngine;

namespace Lockstep.View
{
    /// <summary>Something the UI overlay should label, anchored to a point in the world.</summary>
    public struct WorldLabel
    {
        public string Key;
        public Vector3 World;
        public string Text;
        /// <summary>USS class for the label's look: robot, crate, tile or count.</summary>
        public string Kind;
        public Color Color;
    }

    /// <summary>
    /// The 3D board. Grid (x, y) maps to world (x, 0, -y): east is +X, south is -Z, and a tile's
    /// top surface is at y = 0. Everything is drawn from the prefabs in <see cref="BoardArt"/>.
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        public const float WallHeight = 0.55f;
        /// <summary>Tile names sit in the front-left corner, clear of a robot standing on the tile.</summary>
        static readonly Vector3 TileLabelOffset = new Vector3(-0.3f, 0.02f, -0.26f);
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        BoardArt art;
        LevelDef level;
        RobotView[] robots = new RobotView[0];
        readonly Dictionary<int, GameObject> crates = new Dictionary<int, GameObject>();
        readonly Dictionary<int, CratePlace> cratePlaces = new Dictionary<int, CratePlace>();
        readonly List<WorldLabel> labels = new List<WorldLabel>();
        readonly List<WorldLabel> staticLabels = new List<WorldLabel>();
        GameObject failMarker;
        Mesh wallMesh;
        Mesh envMesh;
        Mesh plinthMesh;
        Renderer[] failRenderers = new Renderer[0];
        MaterialPropertyBlock failBlock;
        // Per input and output, in level order.
        Conveyor[] conveyors = new Conveyor[0];
        DeliveryBay[] bays = new DeliveryBay[0];
        // Delivered crates riding a bay's lift down into the floor.
        readonly Dictionary<int, DeliveryBay> sinking = new Dictionary<int, DeliveryBay>();
        // Factory components, in level order.
        ShelfView[] shelves = new ShelfView[0];
        DoorView[] doors = new DoorView[0];
        readonly List<(PlateView view, Int2 pos)> plates = new List<(PlateView, Int2)>();
        AssemblerView[] machines = new AssemblerView[0];
        RackView[] racks = new RackView[0];
        // Each rack's tool, drawn on its hook or riding the robot that holds it.
        GameObject[] tools = new GameObject[0];
        PressView[] presses = new PressView[0];

        // Facing per robot for each tick of the current run: the direction of the move made during
        // that tick, or the last move before it. Worked out from the recorded history, so scrubbing
        // backwards faces the right way too.
        float[][] yawDuring;
        float[] idleYaw = new float[0];
        Simulation facingFor;

        public IReadOnlyList<WorldLabel> Labels => labels;

        public int RobotCount => robots.Length;

        public int IndexOf(RobotView robot) => System.Array.IndexOf(robots, robot);

        /// <summary>Where a robot's number badge floats, above its cab.</summary>
        public Vector3 RobotBadge(int robot) => robots[robot].transform.position + Vector3.up * BadgeHeight;

        const float BadgeHeight = 1.15f;
        public LevelDef Level => level;

        /// <summary>World-space box around the whole board, for framing the camera.</summary>
        public Bounds WorldBounds { get; private set; }

        public void Init(BoardArt boardArt)
        {
            art = boardArt;
            failBlock = new MaterialPropertyBlock();
        }

        public static Vector3 Cell(Int2 p, float height = 0f) => new Vector3(p.X, height, -p.Y);

        public static Vector3 Cell(Vec2 p, float height = 0f) => new Vector3(p.X, height, -p.Y);

        public void Build(LevelDef newLevel)
        {
            Clear();
            level = newLevel;
            conveyors = new Conveyor[level.Inputs.Length];
            bays = new DeliveryBay[level.Outputs.Length];
            shelves = new ShelfView[level.Shelves.Length];
            doors = new DoorView[level.Doors.Length];
            plates.Clear();
            machines = new AssemblerView[level.Machines.Length];
            racks = new RackView[level.Racks.Length];
            tools = new GameObject[level.Racks.Length];
            presses = new PressView[level.Presses.Length];

            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width; x++)
                {
                    var p = new Int2(x, y);
                    switch (level.TileAt(p))
                    {
                        case TileKind.Floor:
                            Spawn(art.Floor, Cell(p), "Floor " + p);
                            break;
                        case TileKind.Input:
                            InputSpec input = level.Inputs[level.InputIndexAt(p)];
                            conveyors[level.InputIndexAt(p)] = Spawn(art.InputPad, Cell(p), "Input " + p).GetComponent<Conveyor>();
                            staticLabels.Add(new WorldLabel { Key = "in" + input.Id, World = Cell(p) + TileLabelOffset, Text = input.Id.ToString(), Kind = "tile", Color = Color.white });
                            break;
                        case TileKind.Output:
                            OutputSpec output = level.Outputs[level.OutputIndexAt(p)];
                            bays[level.OutputIndexAt(p)] = Spawn(art.OutputPad, Cell(p), "Output " + p).GetComponent<DeliveryBay>();
                            string text = output.Id.ToString();
                            if (output.Accept.Kind != FilterKind.All) text += " " + output.Accept;
                            if (output.Ordered) text += " ↑";
                            staticLabels.Add(new WorldLabel { Key = "out" + output.Id, World = Cell(p) + TileLabelOffset, Text = text, Kind = "tile", Color = Color.white });
                            break;
                        default:
                            BuildComponent(p);
                            break;
                        // Walls are merged into one mesh below.
                    }
                }
            }
            BuildWalls();

            var centre = new Vector3((level.Width - 1) / 2f, 0f, -(level.Height - 1) / 2f);
            BuildPlinth(centre);
            BuildEnvironment(centre);

            robots = new RobotView[level.RobotCount];
            idleYaw = new float[level.RobotCount];
            for (int r = 0; r < robots.Length; r++)
            {
                robots[r] = Instantiate(art.Robot, transform);
                robots[r].name = "Robot " + (r + 1);
                // So a click on the robot can find it (BoardInput raycasts).
                var hitBox = robots[r].gameObject.AddComponent<BoxCollider>();
                hitBox.center = new Vector3(0f, 0.32f, 0f);
                hitBox.size = new Vector3(0.62f, 0.64f, 0.7f);
                robots[r].SetPaint(art.RobotColor(r));
                robots[r].SetVisor(art.VisorRunning);
                idleYaw[r] = 90f; // facing east until it has moved
                robots[r].Pose(Cell(level.RobotStarts[r]), idleYaw[r], 0f, 0f, false, true, 0f);
            }

            failMarker = Spawn(art.FailMarker, Vector3.zero, "Failure");
            failRenderers = failMarker.GetComponentsInChildren<Renderer>();
            failMarker.SetActive(false);

            WorldBounds = new Bounds(centre + new Vector3(0f, 0.15f, 0f), new Vector3(level.Width + 0.5f, 1.2f, level.Height + 0.5f));
            facingFor = null;
        }

        /// <summary>A shelf, door, plate, assembler, rack or press, on a floor slab.</summary>
        void BuildComponent(Int2 p)
        {
            TileKind kind = level.TileAt(p);
            Vector3 at = Cell(p);
            if (kind != TileKind.Wall) Spawn(art.Floor, at, "Floor " + p);
            int i;
            switch (kind)
            {
                case TileKind.Shelf:
                {
                    i = level.ShelfIndexAt(p);
                    ShelfSpec spec = level.Shelves[i];
                    shelves[i] = SpawnView(art.Shelf, at, "Shelf " + spec.Id, 0f);
                    TileLabel("shelf" + spec.Id, p, spec.Id + (spec.Stack ? " stack" : "") + " ×" + spec.Capacity);
                    break;
                }
                case TileKind.Door:
                    i = level.DoorIndexAt(p);
                    doors[i] = SpawnView(art.Door, at, "Door " + level.Doors[i].Id, PassageYaw(p));
                    TileLabel("door" + level.Doors[i].Id, p, level.Doors[i].Id.ToString());
                    break;
                case TileKind.Plate:
                {
                    PlateView plate = SpawnView(art.Plate, at, "Plate " + p, 0f);
                    if (plate != null) plates.Add((plate, p));
                    TileLabel("plate" + p, p, char.ToLowerInvariant(level.Doors[level.DoorOfPlate(p)].Id).ToString());
                    break;
                }
                case TileKind.Machine:
                {
                    i = level.MachineIndexAt(p);
                    MachineSpec spec = level.Machines[i];
                    machines[i] = SpawnView(art.Assembler, at, "Assembler " + spec.Id, 0f);
                    if (art.AssemblerBay != null)
                    {
                        foreach (Dir side in spec.Bays)
                        {
                            GameObject bay = Spawn(art.AssemblerBay, at, "Bay " + side);
                            bay.transform.localRotation = Quaternion.Euler(0f, YawOf(side), 0f);
                        }
                    }
                    TileLabel("machine" + spec.Id, p, spec.Id + (spec.Add != 0 ? " +" + spec.Add : "") + Tools(spec.Tools));
                    break;
                }
                case TileKind.Rack:
                {
                    i = level.RackIndexAt(p);
                    RackSpec spec = level.Racks[i];
                    racks[i] = SpawnView(art.Rack, at, "Rack " + spec.Id, 0f);
                    GameObject tool = art.ToolFor(spec.Tool);
                    if (tool != null && racks[i] != null)
                    {
                        tools[i] = Instantiate(tool, transform);
                        tools[i].name = "Tool " + spec.Tool;
                        tools[i].transform.localScale = Vector3.one * 1.6f; // readable from the default camera
                        tools[i].transform.SetPositionAndRotation(racks[i].HookPosition, racks[i].HookRotation);
                    }
                    TileLabel("rack" + spec.Id, p, spec.Id + " " + spec.Tool);
                    break;
                }
                case TileKind.Press:
                    i = level.PressIndexAt(p);
                    presses[i] = SpawnView(art.Press, at, "Press " + level.Presses[i].Id, PassageYaw(p));
                    TileLabel("press" + level.Presses[i].Id, p, level.Presses[i].Id.ToString());
                    break;
            }
        }

        static string Tools(string[] tools) => tools.Length == 0 ? "" : " [" + string.Join(" ", tools) + "]";

        void TileLabel(string key, Int2 p, string text) =>
            staticLabels.Add(new WorldLabel { Key = key, World = Cell(p) + TileLabelOffset, Text = text, Kind = "tile", Color = Color.white });

        T SpawnView<T>(T prefab, Vector3 at, string name, float yaw) where T : Component
        {
            if (prefab == null) return null;
            T view = Instantiate(prefab, transform);
            view.name = name;
            view.transform.localPosition = at;
            view.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return view;
        }

        /// <summary>
        /// Doors and presses are built for a passage running north-south; turn them a quarter if
        /// the tiles north and south are solid, i.e. robots pass east-west.
        /// </summary>
        float PassageYaw(Int2 p)
        {
            bool Solid(Int2 q) => !level.InBounds(q) || level.IsSolid(q);
            return Solid(new Int2(p.X, p.Y - 1)) && Solid(new Int2(p.X, p.Y + 1)) ? 90f : 0f;
        }

        /// <summary>
        /// Every '#' tile as one mesh: a top per tile, and sides only where the neighbour isn't a
        /// wall. Separate blocks leave hairline seams where their touching faces show through.
        /// Spaces in the map are empty void and get nothing.
        /// </summary>
        void BuildWalls()
        {
            bool IsWall(int x, int y)
            {
                var q = new Int2(x, y);
                return level.InBounds(q) && level.TileAt(q) == TileKind.Wall && level.GlyphAt(q) == '#';
            }

            bool IsWorkFloor(int x, int y)
            {
                var q = new Int2(x, y);
                return level.InBounds(q) && level.TileAt(q) != TileKind.Wall;
            }

            // Submeshes: side panels, top plate, hazard stripes on edges that face the working floor.
            // Every exposed top edge is bevelled at 45°; neighbouring bevels meet in a mitre at
            // outside corners, so there are no gaps and no knife-sharp edges.
            var kit = new MeshKit(3);
            const float bottom = -0.12f, top = WallHeight, bevel = 0.06f, stripe = 0.1f, lift = 0.002f;
            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width; x++)
                {
                    if (!IsWall(x, y)) continue;
                    Vector3 c = Cell(new Int2(x, y));
                    Vector3 V(float dx, float h, float dz) => c + new Vector3(dx, h, dz);
                    Vector3 inside = V(0f, (bottom + top) / 2f, 0f);
                    bool n = !IsWall(x, y - 1), s = !IsWall(x, y + 1), e = !IsWall(x + 1, y), w = !IsWall(x - 1, y);

                    // The top, inset on each exposed side to make room for the bevel.
                    float x0 = w ? -0.5f + bevel : -0.5f, x1 = e ? 0.5f - bevel : 0.5f;
                    float z0 = s ? -0.5f + bevel : -0.5f, z1 = n ? 0.5f - bevel : 0.5f;
                    kit.Quad(1, V(x0, top, z0), V(x0, top, z1), V(x1, top, z1), V(x1, top, z0));

                    float sideTop = top - bevel;
                    if (n)
                    {
                        kit.Outward(0, inside, V(-0.5f, bottom, 0.5f), V(0.5f, bottom, 0.5f), V(0.5f, sideTop, 0.5f), V(-0.5f, sideTop, 0.5f));
                        kit.Outward(0, inside, V(-0.5f, sideTop, 0.5f), V(0.5f, sideTop, 0.5f), V(x1, top, z1), V(x0, top, z1));
                    }
                    if (s)
                    {
                        kit.Outward(0, inside, V(-0.5f, bottom, -0.5f), V(0.5f, bottom, -0.5f), V(0.5f, sideTop, -0.5f), V(-0.5f, sideTop, -0.5f));
                        kit.Outward(0, inside, V(-0.5f, sideTop, -0.5f), V(0.5f, sideTop, -0.5f), V(x1, top, z0), V(x0, top, z0));
                    }
                    if (e)
                    {
                        kit.Outward(0, inside, V(0.5f, bottom, -0.5f), V(0.5f, bottom, 0.5f), V(0.5f, sideTop, 0.5f), V(0.5f, sideTop, -0.5f));
                        kit.Outward(0, inside, V(0.5f, sideTop, -0.5f), V(0.5f, sideTop, 0.5f), V(x1, top, z1), V(x1, top, z0));
                    }
                    if (w)
                    {
                        kit.Outward(0, inside, V(-0.5f, bottom, -0.5f), V(-0.5f, bottom, 0.5f), V(-0.5f, sideTop, 0.5f), V(-0.5f, sideTop, -0.5f));
                        kit.Outward(0, inside, V(-0.5f, sideTop, -0.5f), V(-0.5f, sideTop, 0.5f), V(x0, top, z1), V(x0, top, z0));
                    }

                    // Hazard stripes on the top, just inside the bevel, where the wall meets the floor robots use.
                    float h2 = top + lift;
                    if (IsWorkFloor(x, y - 1)) kit.Quad(2, V(x0, h2, z1 - stripe), V(x0, h2, z1), V(x1, h2, z1), V(x1, h2, z1 - stripe));
                    if (IsWorkFloor(x, y + 1)) kit.Quad(2, V(x0, h2, z0), V(x0, h2, z0 + stripe), V(x1, h2, z0 + stripe), V(x1, h2, z0));
                    if (IsWorkFloor(x + 1, y)) kit.Quad(2, V(x1 - stripe, h2, z0), V(x1 - stripe, h2, z1), V(x1, h2, z1), V(x1, h2, z0));
                    if (IsWorkFloor(x - 1, y)) kit.Quad(2, V(x0, h2, z0), V(x0, h2, z1), V(x0 + stripe, h2, z1), V(x0 + stripe, h2, z0));
                }
            }

            wallMesh = kit.Build("Walls");
            var walls = new GameObject("Walls");
            walls.transform.SetParent(transform, false);
            walls.AddComponent<MeshFilter>().sharedMesh = wallMesh;
            walls.AddComponent<MeshRenderer>().sharedMaterials = new[] { art.WallSide, art.WallTop, art.Hazard };
        }

        /// <summary>
        /// Dresses the board as part of a factory: concrete floor, a hazard band round the plinth,
        /// painted walkway lines, a pipe rack and columns behind (north of) the board, pallets and
        /// drums at the ends, bollards at the front corners. Nothing sits on the board or in front
        /// of it, so the camera always has a clear view. Placement is fixed, not random.
        /// </summary>
        void BuildEnvironment(Vector3 centre)
        {
            const float floorY = -0.5f, plinthTop = -0.12f;
            float hw = (level.Width + 0.5f) / 2f, hd = (level.Height + 0.5f) / 2f;
            float x0 = centre.x - hw, x1 = centre.x + hw, z0 = centre.z - hd, z1 = centre.z + hd;

            Spawn(art.FactoryFloor, new Vector3(centre.x, floorY, centre.z), "Factory Floor");

            // Submeshes: hazard, walkway paint, steel, pipe, copper pipe.
            var kit = new MeshKit(5);
            Frame(kit, 0, x0, z0, x1, z1, 0.22f, plinthTop + 0.003f);
            const float walk = 0.7f;
            Frame(kit, 1, x0 - walk, z0 - walk, x1 + walk, z1 + walk, 0.08f, floorY + 0.003f);

            // Pipe rack along the back.
            float zr = z1 + 1.4f, rx0 = x0 - 1.8f, rx1 = x1 + 1.8f;
            const float rackTop = floorY + 1.6f;
            for (float x = rx0; x <= rx1 + 0.01f; x += Mathf.Max(1.5f, (rx1 - rx0) / Mathf.Ceil((rx1 - rx0) / 2.6f)))
            {
                kit.Box(2, new Vector3(x, (floorY + rackTop) / 2f, zr), new Vector3(0.1f, rackTop - floorY, 0.1f));
                kit.Box(2, new Vector3(x, rackTop - 0.03f, zr), new Vector3(0.12f, 0.06f, 0.75f));
            }
            foreach (var (dz, r, sub) in new[] { (-0.22f, 0.1f, 3), (0.04f, 0.07f, 4), (0.24f, 0.08f, 3) })
            {
                kit.Transform = Matrix4x4.TRS(new Vector3(rx0 - 0.3f, rackTop + r, zr + dz), Quaternion.Euler(0f, 0f, -90f), Vector3.one);
                kit.Cylinder(sub, Vector3.zero, r, rx1 - rx0 + 0.6f, 12);
            }
            kit.Transform = Matrix4x4.identity;

            // Crane rail: an I-beam in front of the rack, hung from it on brackets.
            float zc = z1 + 0.7f, railY = rackTop + 0.55f;
            kit.Box(2, new Vector3((rx0 + rx1) / 2f, railY + 0.05f, zc), new Vector3(rx1 - rx0, 0.04f, 0.16f));
            kit.Box(2, new Vector3((rx0 + rx1) / 2f, railY + 0.13f, zc), new Vector3(rx1 - rx0, 0.12f, 0.04f));
            kit.Box(2, new Vector3((rx0 + rx1) / 2f, railY + 0.21f, zc), new Vector3(rx1 - rx0, 0.04f, 0.16f));
            foreach (float x in new[] { rx0 + 0.1f, (rx0 + rx1) / 2f, rx1 - 0.1f })
            {
                kit.Box(2, new Vector3(x, (rackTop + railY + 0.23f) / 2f, zr), new Vector3(0.08f, railY + 0.23f - rackTop, 0.08f));
                kit.Box(2, new Vector3(x, railY + 0.27f, (zr + zc) / 2f), new Vector3(0.08f, 0.08f, zr - zc + 0.1f));
            }

            envMesh = kit.Build("Factory");
            var env = new GameObject("Factory Dressing");
            env.transform.SetParent(transform, false);
            env.AddComponent<MeshFilter>().sharedMesh = envMesh;
            Material[] pipes = art.Pipes.Length >= 2 ? art.Pipes : new[] { art.Steel, art.Steel };
            env.AddComponent<MeshRenderer>().sharedMaterials = new[] { art.Hazard, art.Walkway, art.Steel, pipes[0], pipes[1] };

            Prop(art.Column, x0 - 1.15f, z1 + 0.95f, 0f);
            Prop(art.Column, x1 + 1.15f, z1 + 0.95f, 0f);
            Prop(art.Pallet, x0 - 1.1f, centre.z - 0.15f, 8f);
            if (level.Height > 3) Prop(art.Pallet, x0 - 1.15f, centre.z + 1.05f, -5f);
            if (art.Barrels.Length > 0)
            {
                Prop(art.Barrels[0], x1 + 0.85f, centre.z + 0.4f, 0f);
                Prop(art.Barrels[art.Barrels.Length - 1], x1 + 1.35f, centre.z - 0.05f, 40f);
                Prop(art.Barrels[0], x1 + 0.9f, centre.z - 0.5f, 80f);
            }
            Prop(art.Bollard, x0 - 0.35f, z0 - 0.35f, 0f);
            Prop(art.Bollard, x1 + 0.35f, z0 - 0.35f, 0f);

            if (art.Crane != null)
            {
                Crane crane = Instantiate(art.Crane, transform);
                crane.name = "Crane";
                crane.transform.localPosition = new Vector3(0f, railY, zc);
                // Lower the load to just above the floor at each end of the run, clear of the board.
                crane.From = x0 - 0.5f;
                crane.To = x1 + 0.5f;
                crane.HookRest = 0.55f;
                crane.Drop = railY - 0.18f - crane.HookRest - (floorY + 0.7f);
            }
            if (art.Fan != null)
            {
                // On the front of each column, facing the board.
                foreach (float x in new[] { x0 - 1.15f, x1 + 1.15f })
                    Spawn(art.Fan, new Vector3(x, floorY + 1.25f, z1 + 0.95f - 0.25f), "Extractor Fan");
            }
        }

        /// <summary>
        /// The concrete base the board stands on, built at the board's real size so its bevelled
        /// edges aren't stretched (scaling a bevelled prefab would smear them). Top at y = -0.12.
        /// </summary>
        void BuildPlinth(Vector3 centre)
        {
            var kit = new MeshKit(1);
            kit.Rounded(0, new Vector3(centre.x, -0.31f, centre.z), new Vector3(level.Width + 0.5f, 0.38f, level.Height + 0.5f), 0.06f);
            plinthMesh = kit.Build("Plinth");
            var plinth = new GameObject("Plinth");
            plinth.transform.SetParent(transform, false);
            plinth.AddComponent<MeshFilter>().sharedMesh = plinthMesh;
            plinth.AddComponent<MeshRenderer>().sharedMaterial = art.Plinth.GetComponent<MeshRenderer>().sharedMaterial;
        }

        void Prop(GameObject prefab, float x, float z, float yaw)
        {
            if (prefab == null) return;
            GameObject go = Spawn(prefab, new Vector3(x, -0.5f, z), prefab.name);
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        }

        /// <summary>A flat rectangular frame of <paramref name="width"/> just inside the given bounds.</summary>
        static void Frame(MeshKit kit, int sub, float x0, float z0, float x1, float z1, float width, float y)
        {
            void Strip(float ax, float az, float bx, float bz) =>
                kit.Quad(sub, new Vector3(ax, y, az), new Vector3(ax, y, bz), new Vector3(bx, y, bz), new Vector3(bx, y, az));
            Strip(x0, z0, x1, z0 + width);
            Strip(x0, z1 - width, x1, z1);
            Strip(x0, z0 + width, x0 + width, z1 - width);
            Strip(x1 - width, z0 + width, x1, z1 - width);
        }

        public void Clear()
        {
            if (wallMesh != null) Destroy(wallMesh);
            if (envMesh != null) Destroy(envMesh);
            if (plinthMesh != null) Destroy(plinthMesh);
            plinthMesh = null;
            wallMesh = null;
            envMesh = null;
            for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
            crates.Clear();
            cratePlaces.Clear();
            sinking.Clear();
            conveyors = new Conveyor[0];
            bays = new DeliveryBay[0];
            shelves = new ShelfView[0];
            doors = new DoorView[0];
            plates.Clear();
            machines = new AssemblerView[0];
            racks = new RackView[0];
            tools = new GameObject[0];
            presses = new PressView[0];
            labels.Clear();
            staticLabels.Clear();
            robots = new RobotView[0];
            failMarker = null;
            level = null;
            facingFor = null;
        }

        GameObject Spawn(GameObject prefab, Vector3 pos, string name)
        {
            GameObject go = Instantiate(prefab, transform);
            go.name = name;
            go.transform.localPosition = pos;
            return go;
        }

        void PrepareFacing(Simulation sim)
        {
            facingFor = sim;
            int frames = sim.History.Count;
            yawDuring = new float[robots.Length][];
            for (int r = 0; r < robots.Length; r++)
            {
                var yaws = new float[frames];
                // Before the first move, face the way the robot is about to go.
                float last = 90f;
                for (int k = 0; k + 1 < frames; k++)
                {
                    Int2 a = sim.History[k].Robots[r].Pos, b = sim.History[k + 1].Robots[r].Pos;
                    if (a != b) { last = YawOf(b.X - a.X, b.Y - a.Y); break; }
                }
                Instr[] prog = sim.Programs[r].Instructions;
                for (int k = 0; k < frames; k++)
                {
                    if (k + 1 < frames)
                    {
                        RobotState a = sim.History[k].Robots[r], b = sim.History[k + 1].Robots[r];
                        if (a.Pos != b.Pos) last = YawOf(b.Pos.X - a.Pos.X, b.Pos.Y - a.Pos.Y);
                        // Reaching into the next tile: back the cargo bed up to it.
                        else if (a.Held != b.Held && a.Pc < prog.Length && (prog[a.Pc].Op == Op.Grab || prog[a.Pc].Op == Op.Drop) && prog[a.Pc].Arg == 1)
                            last = YawOf(prog[a.Pc].Dir) + 180f;
                    }
                    yaws[k] = last;
                }
                yawDuring[r] = yaws;
            }
        }

        static float YawOf(Dir d) => d == Dir.N ? 0f : d == Dir.E ? 90f : d == Dir.S ? 180f : 270f;

        /// <summary>A grid direction as a world vector (north is +Z).</summary>
        static Vector3 WorldDir(Dir d)
        {
            Int2 o = d.ToOffset();
            return new Vector3(o.X, 0f, -o.Y);
        }

        /// <summary>Grid step (dx, dy) as a yaw: north (-y) is 0, east 90, south 180, west 270.</summary>
        static float YawOf(int dx, int dy)
        {
            if (dx > 0) return 90f;
            if (dx < 0) return 270f;
            return dy > 0 ? 180f : 0f;
        }

        /// <param name="snap">Skip smoothing (when paused, stepping or scrubbing).</param>
        public void Render(PlaybackController pb, float deltaTime, bool snap)
        {
            if (level == null) return;
            labels.Clear();
            labels.AddRange(staticLabels);

            bool hasRun = pb.HasRun;
            if (hasRun && facingFor != pb.Sim) PrepareFacing(pb.Sim);
            Failure failure = hasRun && pb.ShowingFailure ? pb.Sim.Failure : null;
            SimState shown = hasRun ? pb.Shown : null;

            for (int r = 0; r < robots.Length; r++)
            {
                RobotView robot = robots[r];
                Vec2 pos = pb.RobotPosition(r);
                float moving = 0f, lift = 0f, yaw = idleYaw[r];
                bool waiting = false;
                if (hasRun)
                {
                    int frame = pb.Frame;
                    RobotState before = pb.FrameState(frame).Robots[r], after = pb.FrameState(frame + 1).Robots[r];
                    if (before.Pos != after.Pos) moving = pb.Fraction;
                    // A GRAB or DROP this tick: the loading ramp goes down and up.
                    if (before.Held != after.Held) lift = pb.Fraction;
                    yaw = yawDuring[r][Mathf.Clamp(frame, 0, yawDuring[r].Length - 1)];
                    waiting = failure == null && !shown.Robots[r].Halted && shown.Robots[r].Blocked != BlockReason.None;
                }
                robot.Pose(Cell(pos), yaw, moving, lift, waiting, snap, deltaTime);

                Color paint = art.RobotColor(r);
                Color visor = art.VisorRunning;
                if (failure != null && System.Array.IndexOf(failure.Robots, r) >= 0) visor = art.VisorFailed;
                else if (hasRun && shown.Robots[r].Halted)
                {
                    visor = art.VisorHalted;
                    paint = Color.Lerp(paint, new Color(0.35f, 0.36f, 0.38f), 0.55f);
                }
                else if (hasRun && shown.Robots[r].Blocked != BlockReason.None) visor = art.VisorWaiting;
                robot.SetPaint(paint);
                robot.SetVisor(visor);

                labels.Add(new WorldLabel { Key = "robot" + r, World = robot.transform.position + Vector3.up * BadgeHeight, Text = (r + 1).ToString(), Kind = "robot", Color = art.RobotColor(r) });
            }

            RenderComponents(pb, shown, deltaTime, snap);
            RenderCrates(pb, deltaTime, snap);

            for (int i = 0; i < level.Inputs.Length; i++)
            {
                int waiting = pb.WaitingAt(i);
                if (conveyors[i] != null) conveyors[i].SetReady(waiting > 0);
                if (waiting > 1)
                    labels.Add(new WorldLabel { Key = "count" + i, World = Cell(level.Inputs[i].Pos) + new Vector3(0.36f, 0.05f, 0.34f), Text = "+" + (waiting - 1), Kind = "count", Color = Color.white });
            }

            bool showMarker = failure != null && failure.HasPosition;
            if (failMarker.activeSelf != showMarker) failMarker.SetActive(showMarker);
            if (showMarker)
            {
                failMarker.transform.localPosition = Cell(failure.Position, 0.01f);
                float pulse = 2.2f + Mathf.Sin(Time.unscaledTime * 6f) * 1.2f;
                failBlock.SetColor(EmissionColorId, new Color(1f, 0.12f, 0.08f) * pulse);
                foreach (Renderer rend in failRenderers) rend.SetPropertyBlock(failBlock);
            }
        }

        void RenderComponents(PlaybackController pb, SimState shown, float deltaTime, bool snap)
        {
            bool hasRun = pb.HasRun;
            for (int i = 0; i < doors.Length; i++)
                if (doors[i] != null) doors[i].SetOpen(pb.DoorOpenness(i));
            foreach (var (view, pos) in plates)
            {
                bool pressed = false;
                for (int r = 0; r < robots.Length && !pressed; r++)
                    pressed = Vector3.Distance(robots[r].transform.position, Cell(pos)) < 0.3f;
                view.SetPressed(pressed ? 1f : 0f);
            }
            for (int i = 0; i < presses.Length; i++)
                if (presses[i] != null) presses[i].Set(pb.PressHeight(i), hasRun && (pb.PressDownSoon(i) || pb.PressHeight(i) < 0.5f));
            for (int i = 0; i < machines.Length; i++)
                if (machines[i] != null) machines[i].Set(pb.MachineProgress(i), hasRun && shown.Machines[i].Product >= 0);

            // Tools glide between their hook and the robot holding them.
            float follow = snap ? 1f : 1f - Mathf.Exp(-deltaTime * 14f);
            var mountsUsed = new int[robots.Length];
            for (int i = 0; i < tools.Length; i++)
            {
                if (tools[i] == null) continue;
                int holder = pb.ToolHolder(i);
                Vector3 pos;
                Quaternion rot;
                if (holder >= 0 && robots[holder].ToolMounts.Length > 0)
                {
                    Transform mount = robots[holder].ToolMounts[mountsUsed[holder]++ % robots[holder].ToolMounts.Length];
                    pos = mount.position;
                    rot = mount.rotation;
                }
                else
                {
                    pos = racks[i].HookPosition;
                    rot = racks[i].HookRotation;
                }
                Transform t = tools[i].transform;
                t.SetPositionAndRotation(Vector3.Lerp(t.position, pos, follow), Quaternion.Slerp(t.rotation, rot, follow));
            }
        }

        /// <summary>Where a crate on a shelf or in an assembler sits.</summary>
        Vector3 ComponentSpot(CrateView c)
        {
            Int2 p = new Int2(Mathf.RoundToInt(c.Pos.X), Mathf.RoundToInt(c.Pos.Y));
            if (c.Place == CratePlace.Shelf)
            {
                int s = level.ShelfIndexAt(p);
                return shelves[s] != null ? shelves[s].SlotPosition(c.Slot, level.Shelves[s].Capacity) : Cell(p, 0.05f);
            }
            int m = level.MachineIndexAt(p);
            AssemblerView view = machines[m];
            if (view == null) return Cell(p, 0.4f);
            return c.Slot < 0 ? view.ProductPosition : view.BayPosition(WorldDir(level.Machines[m].Bays[c.Slot]));
        }

        void RenderCrates(PlaybackController pb, float deltaTime, bool snap)
        {
            var seen = new HashSet<int>();
            float follow = 1f - Mathf.Exp(-deltaTime * 18f);
            foreach (CrateView c in pb.Crates())
            {
                seen.Add(c.Id);
                bool place = snap;
                if (sinking.Remove(c.Id)) place = true; // scrubbed back to before its delivery
                if (!crates.TryGetValue(c.Id, out GameObject crate))
                {
                    crate = Spawn(art.Crate, Cell(c.Pos), "Crate " + (c.Id + 1));
                    var block = new MaterialPropertyBlock();
                    block.SetColor("_BaseColor", art.CrateColor(c.Value));
                    crate.GetComponentInChildren<Renderer>().SetPropertyBlock(block, 0);
                    crates[c.Id] = crate;
                    cratePlaces[c.Id] = c.Place;
                    place = true; // a new crate appears in place, it doesn't fly in...
                    if (c.Place == CratePlace.Input && !snap)
                    {
                        // ...except at an input, where the belt brings it out from under the gantry.
                        crate.transform.position = Cell(c.Pos, 0.05f) + new Vector3(0f, 0f, 0.42f);
                        place = false;
                    }
                }

                Vector3 target;
                if (c.Place == CratePlace.Carried && c.Carrier >= 0) target = robots[c.Carrier].CarryPosition;
                else if (c.Place == CratePlace.Input) target = Cell(c.Pos, 0.05f); // on the conveyor belt
                else if (c.Place == CratePlace.Shelf || c.Place == CratePlace.Machine) target = ComponentSpot(c);
                else target = Cell(c.Pos);

                // A crate riding on a robot sticks to it; changes of place (grab, drop) glide.
                bool riding = c.Place == CratePlace.Carried && cratePlaces[c.Id] == CratePlace.Carried;
                Vector3 now = crate.transform.position;
                crate.transform.position = place || riding ? target : Vector3.Lerp(now, target, follow);
                Quaternion turn = c.Place == CratePlace.Carried && c.Carrier >= 0 ? robots[c.Carrier].CarryRotation : Quaternion.identity;
                crate.transform.rotation = place || riding ? turn : Quaternion.Slerp(crate.transform.rotation, turn, follow);
                cratePlaces[c.Id] = c.Place;
                if (!crate.activeSelf) crate.SetActive(true);

                labels.Add(new WorldLabel { Key = "crate" + c.Id, World = crate.transform.position + Vector3.up * 0.33f, Text = c.Value.ToString(), Kind = "crate", Color = art.CrateColor(c.Value) });
            }
            foreach (var kv in crates)
            {
                if (seen.Contains(kv.Key) || !kv.Value.activeSelf) continue;
                // A crate that vanished while being carried over an output was delivered: it rides
                // the bay's lift down into the floor. Anything else (scrubbing, a reset) just goes.
                if (!snap && !sinking.ContainsKey(kv.Key) && cratePlaces.TryGetValue(kv.Key, out CratePlace was) && was == CratePlace.Carried
                    && pb.Sim != null && pb.Sim.Deliveries.TryGetValue(kv.Key, out int output))
                {
                    if (bays[output] != null)
                    {
                        bays[output].Deliver();
                        sinking[kv.Key] = bays[output];
                        continue;
                    }
                }
                // A crate already sinking finishes, even if playback stops (the last delivery of a
                // run ends it); scrubbing back to before the delivery shows it again (above).
                if (!sinking.ContainsKey(kv.Key)) kv.Value.SetActive(false);
            }

            foreach (var kv in sinking)
            {
                if (!crates.TryGetValue(kv.Key, out GameObject crate) || !crate.activeSelf) continue;
                DeliveryBay bay = kv.Value;
                Vector3 pad = bay.transform.position;
                Vector3 now = crate.transform.position;
                // Settle onto the lift, ride it down, then sink out of sight below it.
                float y = pad.y - bay.Drop - Mathf.Max(0f, bay.Progress - 0.45f) * 1.2f;
                crate.transform.position = new Vector3(Mathf.Lerp(now.x, pad.x, follow), Mathf.Lerp(now.y, y, follow * 2f), Mathf.Lerp(now.z, pad.z, follow));
                crate.transform.rotation = Quaternion.Slerp(crate.transform.rotation, Quaternion.identity, follow);
                if (bay.Progress >= 1f) crate.SetActive(false);
            }
            var done = new List<int>();
            foreach (var kv in sinking)
                if (!crates.TryGetValue(kv.Key, out GameObject crate) || !crate.activeSelf) done.Add(kv.Key);
            foreach (int id in done) sinking.Remove(id);
        }
    }
}
