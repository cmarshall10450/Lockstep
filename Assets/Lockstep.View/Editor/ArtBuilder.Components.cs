using UnityEngine;

namespace Lockstep.View.Editor
{
    /// <summary>
    /// The factory components robots work with: shelves, doors and plates, assemblers, tool racks
    /// and tools, and presses. Same kit as the rest: bevelled low-poly boxes, painted metal,
    /// hazard stripes and emissive lamps. Each sits on a tile with its origin on the floor
    /// (y = 0) at the tile's centre; BoardView puts a floor slab under it and turns it to suit.
    /// </summary>
    static partial class ArtBuilder
    {
        static void BuildComponents(Materials m, BoardArt art)
        {
            art.Shelf = BuildShelf(m).GetComponent<ShelfView>();
            art.Door = BuildDoor(m).GetComponent<DoorView>();
            art.Plate = BuildPlate(m).GetComponent<PlateView>();
            art.Assembler = BuildAssembler(m).GetComponent<AssemblerView>();
            art.AssemblerBay = Simple("AssemblerBay", SaveMesh(AssemblerBayMesh()), m.MachineBody, m.Metal, m.Hazard);
            art.Rack = BuildRack(m).GetComponent<RackView>();
            art.Press = BuildPress(m).GetComponent<PressView>();
            art.Tools = new[]
            {
                Simple("hammer", SaveMesh(Hammer()), m.Metal, m.Wood, m.BarrelRed),
                Simple("wrench", SaveMesh(Wrench()), m.Metal, m.Wood, m.BarrelRed),
                Simple("saw", SaveMesh(Saw()), m.Metal, m.Wood, m.BarrelRed),
                Simple("drill", SaveMesh(Drill()), m.Metal, m.Wood, m.BarrelRed),
            };
        }

        // ---------------------------------------------------------------- shelf

        /// <summary>Pallet racking: orange uprights and beams, two steel decks. Submeshes paint, metal, dark.</summary>
        static Mesh ShelfMesh()
        {
            var k = new MeshKit(3) { AutoBevel = 0.012f };
            const float hx = 0.4f, hz = 0.33f, top = 0.86f;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                k.Box(0, new Vector3(sx * hx, top / 2f, sz * hz), new Vector3(0.06f, top, 0.06f));
                k.Box(2, new Vector3(sx * hx, 0.01f, sz * hz), new Vector3(0.1f, 0.02f, 0.1f));
            }
            foreach (float y in new[] { 0.03f, 0.4f, 0.8f })
            {
                for (int sz = -1; sz <= 1; sz += 2) k.Box(0, new Vector3(0f, y, sz * hz), new Vector3(2f * hx, 0.05f, 0.04f));
                for (int sx = -1; sx <= 1; sx += 2) k.Box(0, new Vector3(sx * hx, y, 0f), new Vector3(0.04f, 0.05f, 2f * hz));
            }
            // Decks the crates stand on (tops at 0.05 and 0.42), and side bracing.
            k.Box(1, new Vector3(0f, 0.045f, 0f), new Vector3(2f * hx - 0.04f, 0.012f, 2f * hz - 0.02f));
            k.Box(1, new Vector3(0f, 0.415f, 0f), new Vector3(2f * hx - 0.04f, 0.012f, 2f * hz - 0.02f));
            for (int sx = -1; sx <= 1; sx += 2)
            {
                k.Transform = Matrix4x4.TRS(new Vector3(sx * hx, 0.42f, 0f), Quaternion.Euler(50f, 0f, 0f), Vector3.one);
                k.Box(0, Vector3.zero, new Vector3(0.02f, 0.02f, 0.9f));
                k.Transform = Matrix4x4.identity;
            }
            return k.Build("Shelf");
        }

        static GameObject BuildShelf(Materials m)
        {
            GameObject shelf = Model("Shelf", SaveMesh(ShelfMesh()), m.RackOrange, m.Metal, m.Dark);
            var view = shelf.AddComponent<ShelfView>();
            view.DeckHeights = new[] { 0.051f, 0.421f };
            view.SlotSpacing = 0.38f;
            return SavePrefab(shelf, PrefabDir + "/Shelf.prefab");
        }

        // ---------------------------------------------------------------- door and plate

        /// <summary>
        /// Door frame for a passage running north-south: posts east and west, a lintel with a
        /// lamp, and a floor track. Submeshes steel, hazard, dark, lamp.
        /// </summary>
        static Mesh DoorFrame()
        {
            var k = new MeshKit(4) { AutoBevel = 0.012f };
            for (int sx = -1; sx <= 1; sx += 2)
            {
                k.Box(0, new Vector3(sx * 0.46f, 0.31f, 0f), new Vector3(0.08f, 0.62f, 0.2f));
                k.Box(1, new Vector3(sx * 0.46f, 0.15f, -0.101f), new Vector3(0.08f, 0.3f, 0.004f));
            }
            k.Box(0, new Vector3(0f, 0.65f, 0f), new Vector3(1f, 0.08f, 0.22f));
            k.Box(2, new Vector3(0f, 0.006f, 0f), new Vector3(0.96f, 0.012f, 0.06f));
            k.Box(3, new Vector3(0f, 0.65f, -0.115f), new Vector3(0.16f, 0.04f, 0.02f));
            return k.Build("Door_Frame");
        }

        /// <summary>The sliding panel, closed: submeshes hazard, steel, dark (window).</summary>
        static Mesh DoorPanel()
        {
            var k = new MeshKit(3) { AutoBevel = 0.01f };
            k.Box(0, new Vector3(0f, 0.31f, 0f), new Vector3(0.84f, 0.58f, 0.05f));
            k.Box(1, new Vector3(0f, 0.6f, 0f), new Vector3(0.86f, 0.04f, 0.07f));
            k.Box(1, new Vector3(0f, 0.025f, 0f), new Vector3(0.86f, 0.05f, 0.07f));
            k.Box(2, new Vector3(0f, 0.42f, 0f), new Vector3(0.36f, 0.12f, 0.06f));
            return k.Build("Door_Panel");
        }

        static GameObject BuildDoor(Materials m)
        {
            GameObject door = Model("Door", SaveMesh(DoorFrame()), m.Steel, m.Hazard, m.Dark, m.GlowRed);
            var view = door.AddComponent<DoorView>();
            view.Panel = Part("Panel", door.transform, Vector3.zero, SaveMesh(DoorPanel()), m.Hazard, m.Steel, m.Dark);
            view.Travel = 0.86f;
            view.Lamp = door.GetComponent<Renderer>();
            view.LampSlot = 3;
            return SavePrefab(door, PrefabDir + "/Door.prefab");
        }

        /// <summary>Pressure plate surround: hazard border and four corner lamps. Submeshes hazard, steel, lamp.</summary>
        static Mesh PlateBase()
        {
            var k = new MeshKit(3) { AutoBevel = 0.006f };
            const float r = 0.36f, w = 0.07f, h = 0.014f;
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(0, new Vector3(0f, h / 2f, side * r), new Vector3(2f * r + w, h, w));
                k.Box(0, new Vector3(side * r, h / 2f, 0f), new Vector3(w, h, 2f * r - w));
            }
            k.Box(1, new Vector3(0f, 0.003f, 0f), new Vector3(2f * r - w, 0.006f, 2f * r - w));
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                k.Cylinder(2, new Vector3(sx * r, h, sz * r), 0.03f, 0.012f, 8);
            return k.Build("Plate_Base");
        }

        /// <summary>The pad that sinks under a robot: one submesh (rubber).</summary>
        static Mesh PlatePad()
        {
            var k = new MeshKit(1) { AutoBevel = 0.006f };
            k.Box(0, new Vector3(0f, 0.012f, 0f), new Vector3(0.58f, 0.02f, 0.58f));
            return k.Build("Plate_Pad");
        }

        static GameObject BuildPlate(Materials m)
        {
            GameObject plate = Model("Plate", SaveMesh(PlateBase()), m.Hazard, m.Steel, m.GlowAmber);
            var view = plate.AddComponent<PlateView>();
            view.Pad = Part("Pad", plate.transform, Vector3.zero, SaveMesh(PlatePad()), m.Dark);
            view.Lamps = plate.GetComponent<Renderer>();
            view.LampSlot = 2;
            return SavePrefab(plate, PrefabDir + "/Plate.prefab");
        }

        // ---------------------------------------------------------------- assembler

        /// <summary>
        /// Assembler housing: a teal machine with an output tray on top under a gantry, vents and a
        /// status lamp. Submeshes body, metal, dark, lamp.
        /// </summary>
        static Mesh AssemblerHousing()
        {
            var k = new MeshKit(4) { AutoBevel = 0.02f };
            k.Rounded(2, new Vector3(0f, 0.025f, 0f), new Vector3(0.62f, 0.05f, 0.62f), 0.015f);
            k.Rounded(0, new Vector3(0f, 0.24f, 0f), new Vector3(0.52f, 0.38f, 0.52f), 0.04f);
            // Output tray on top, with a lip.
            k.Box(1, new Vector3(0f, 0.445f, 0f), new Vector3(0.38f, 0.03f, 0.38f));
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(1, new Vector3(0f, 0.465f, side * 0.18f), new Vector3(0.38f, 0.02f, 0.02f));
                k.Box(1, new Vector3(side * 0.18f, 0.465f, 0f), new Vector3(0.02f, 0.02f, 0.38f));
            }
            // Gantry the ram hangs from.
            for (int sx = -1; sx <= 1; sx += 2) k.Box(1, new Vector3(sx * 0.23f, 0.66f, 0.2f), new Vector3(0.05f, 0.42f, 0.05f));
            k.Box(1, new Vector3(0f, 0.88f, 0.2f), new Vector3(0.52f, 0.06f, 0.07f));
            k.Box(1, new Vector3(0f, 0.88f, 0.08f), new Vector3(0.12f, 0.06f, 0.2f));
            // Vents on the front and back, and the lamp on a little mast.
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 4; i++)
                    k.Box(2, new Vector3(-0.12f + i * 0.08f, 0.16f, side * 0.262f), new Vector3(0.05f, 0.012f, 0.008f));
            k.Box(1, new Vector3(0.21f, 0.5f, -0.21f), new Vector3(0.025f, 0.12f, 0.025f));
            k.Cylinder(3, new Vector3(0.21f, 0.56f, -0.21f), 0.03f, 0.045f, 8);
            return k.Build("Assembler_Housing");
        }

        /// <summary>The ram, origin at its striking face. Submeshes metal, hazard, dark.</summary>
        static Mesh AssemblerHead()
        {
            var k = new MeshKit(3) { AutoBevel = 0.01f };
            k.Box(0, new Vector3(0f, 0.035f, 0.08f), new Vector3(0.26f, 0.07f, 0.26f));
            k.Box(1, new Vector3(0f, 0.035f, -0.051f), new Vector3(0.26f, 0.05f, 0.004f));
            k.Cylinder(2, new Vector3(0f, 0.07f, 0.08f), 0.025f, 0.2f, 8);
            k.Transform = Matrix4x4.Translate(new Vector3(0f, 0f, -0.08f));
            k.Transform = Matrix4x4.identity;
            return k.Build("Assembler_Head");
        }

        /// <summary>
        /// An input bay on the north side: a chute sticking out of the housing, with a hazard lip.
        /// Submeshes body, metal, hazard.
        /// </summary>
        static Mesh AssemblerBayMesh()
        {
            var k = new MeshKit(3) { AutoBevel = 0.01f };
            k.Box(0, new Vector3(0f, 0.06f, 0.36f), new Vector3(0.36f, 0.1f, 0.24f));
            k.Box(1, new Vector3(0f, 0.115f, 0.36f), new Vector3(0.32f, 0.01f, 0.22f));
            for (int sx = -1; sx <= 1; sx += 2) k.Box(1, new Vector3(sx * 0.17f, 0.16f, 0.36f), new Vector3(0.02f, 0.08f, 0.24f));
            k.Box(2, new Vector3(0f, 0.11f, 0.481f), new Vector3(0.36f, 0.03f, 0.006f));
            return k.Build("Assembler_Bay");
        }

        static GameObject BuildAssembler(Materials m)
        {
            GameObject machine = Model("Assembler", SaveMesh(AssemblerHousing()), m.MachineBody, m.Metal, m.Dark, m.GlowGreen);
            var view = machine.AddComponent<AssemblerView>();
            view.Head = Part("Head", machine.transform, new Vector3(0f, 0.8f, 0f), SaveMesh(AssemblerHead()), m.Metal, m.Hazard, m.Dark);
            view.HeadUp = 0.78f;
            view.HeadDown = 0.66f;
            view.Lamp = machine.GetComponent<Renderer>();
            view.LampSlot = 3;
            view.ProductHeight = 0.46f;
            view.BayReach = 0.36f;
            view.BayHeight = 0.12f;
            return SavePrefab(machine, PrefabDir + "/Assembler.prefab");
        }

        // ---------------------------------------------------------------- tool rack and tools

        /// <summary>
        /// A tool board facing south (-Z): a pegboard on two posts with the tool's painted outline.
        /// Submeshes rack paint, board, dark.
        /// </summary>
        static Mesh RackMesh()
        {
            var k = new MeshKit(3) { AutoBevel = 0.012f };
            for (int sx = -1; sx <= 1; sx += 2)
            {
                k.Box(0, new Vector3(sx * 0.34f, 0.4f, 0.12f), new Vector3(0.06f, 0.8f, 0.06f));
                k.Box(2, new Vector3(sx * 0.34f, 0.015f, 0.05f), new Vector3(0.1f, 0.03f, 0.3f));
            }
            k.Box(1, new Vector3(0f, 0.5f, 0.12f), new Vector3(0.66f, 0.56f, 0.03f));
            k.Box(0, new Vector3(0f, 0.8f, 0.12f), new Vector3(0.74f, 0.05f, 0.06f));
            // Peg holes, and the outline the tool hangs in front of.
            for (int x = -3; x <= 3; x++)
            for (int y = 0; y < 5; y++)
                k.Box(2, new Vector3(x * 0.085f, 0.28f + y * 0.1f, 0.104f), new Vector3(0.014f, 0.014f, 0.004f));
            k.Box(2, new Vector3(0f, 0.5f, 0.103f), new Vector3(0.2f, 0.38f, 0.004f));
            k.Box(0, new Vector3(0f, 0.66f, 0.07f), new Vector3(0.03f, 0.03f, 0.08f));
            return k.Build("ToolRack");
        }

        static GameObject BuildRack(Materials m)
        {
            GameObject rack = Model("ToolRack", SaveMesh(RackMesh()), m.RackOrange, m.Steel, m.Dark);
            var view = rack.AddComponent<RackView>();
            view.Hook = Child("Hook", rack.transform, new Vector3(0f, 0.5f, 0.06f));
            return SavePrefab(rack, PrefabDir + "/ToolRack.prefab");
        }

        // Tools lie in the XY plane, long axis Y, origin at their middle. Submeshes metal, handle, red paint.

        static Mesh Hammer()
        {
            var k = new MeshKit(3) { AutoBevel = 0.006f };
            k.Box(1, new Vector3(0f, -0.04f, 0f), new Vector3(0.035f, 0.26f, 0.035f));
            k.Box(0, new Vector3(0f, 0.11f, 0f), new Vector3(0.16f, 0.055f, 0.055f));
            k.Box(0, new Vector3(-0.09f, 0.115f, 0f), new Vector3(0.03f, 0.035f, 0.04f));
            return k.Build("Tool_Hammer");
        }

        static Mesh Wrench()
        {
            var k = new MeshKit(3) { AutoBevel = 0.004f };
            k.Box(0, new Vector3(0f, 0f, 0f), new Vector3(0.04f, 0.24f, 0.014f));
            // Open jaw at the top, ring at the bottom.
            k.Box(0, new Vector3(-0.035f, 0.14f, 0f), new Vector3(0.03f, 0.07f, 0.016f));
            k.Box(0, new Vector3(0.035f, 0.14f, 0f), new Vector3(0.03f, 0.07f, 0.016f));
            k.Box(0, new Vector3(0f, 0.115f, 0f), new Vector3(0.1f, 0.03f, 0.016f));
            k.Transform = Matrix4x4.TRS(new Vector3(0f, -0.13f, -0.008f), Quaternion.Euler(90f, 0f, 0f), Vector3.one);
            k.Cylinder(0, Vector3.zero, 0.04f, 0.016f, 10);
            k.Transform = Matrix4x4.identity;
            k.Box(2, new Vector3(0f, -0.02f, 0f), new Vector3(0.042f, 0.1f, 0.018f));
            return k.Build("Tool_Wrench");
        }

        static Mesh Saw()
        {
            var k = new MeshKit(3) { AutoBevel = 0.004f };
            k.Tapered(0, new Vector3(0f, -0.06f, 0f), new Vector2(0.13f, 0.006f), new Vector2(0.07f, 0.006f), 0.28f);
            for (int i = 0; i < 9; i++)
                k.Box(0, new Vector3(-0.065f + i * 0.0025f, -0.04f + i * 0.03f, 0f), new Vector3(0.012f, 0.012f, 0.007f));
            k.Box(1, new Vector3(0f, -0.11f, 0f), new Vector3(0.13f, 0.09f, 0.03f));
            k.Box(2, new Vector3(0f, -0.11f, 0f), new Vector3(0.06f, 0.035f, 0.032f));
            return k.Build("Tool_Saw");
        }

        static Mesh Drill()
        {
            var k = new MeshKit(3) { AutoBevel = 0.008f };
            k.Box(2, new Vector3(0f, 0.06f, 0f), new Vector3(0.16f, 0.07f, 0.06f));
            k.Box(2, new Vector3(-0.03f, -0.03f, 0f), new Vector3(0.05f, 0.12f, 0.05f));
            k.Box(1, new Vector3(-0.03f, -0.1f, 0f), new Vector3(0.07f, 0.04f, 0.06f));
            k.Transform = Matrix4x4.TRS(new Vector3(0.08f, 0.06f, 0f), Quaternion.Euler(0f, 0f, -90f), Vector3.one);
            k.Cylinder(0, Vector3.zero, 0.02f, 0.04f, 8);
            k.Cylinder(0, new Vector3(0f, 0.04f, 0f), 0.006f, 0.07f, 6);
            k.Transform = Matrix4x4.identity;
            return k.Build("Tool_Drill");
        }

        // ---------------------------------------------------------------- press

        /// <summary>
        /// Press frame for a passage running north-south: columns east and west, a crossbeam with
        /// the cylinder and a warning lamp, an anvil and hazard stripes on the floor.
        /// Submeshes steel, hazard, metal, dark, lamp.
        /// </summary>
        static Mesh PressFrame()
        {
            var k = new MeshKit(5) { AutoBevel = 0.015f };
            for (int sx = -1; sx <= 1; sx += 2)
            {
                k.Box(0, new Vector3(sx * 0.45f, 0.5f, 0f), new Vector3(0.09f, 1f, 0.24f));
                k.Box(1, new Vector3(sx * 0.45f, 0.18f, -0.121f), new Vector3(0.09f, 0.36f, 0.004f));
            }
            k.Box(0, new Vector3(0f, 0.98f, 0f), new Vector3(1f, 0.14f, 0.28f));
            k.Cylinder(3, new Vector3(0f, 1.05f, 0f), 0.1f, 0.22f, 10);
            k.Box(2, new Vector3(0f, 0.012f, 0f), new Vector3(0.8f, 0.024f, 0.7f));
            for (int side = -1; side <= 1; side += 2)
                k.Box(1, new Vector3(0f, 0.026f, side * 0.33f), new Vector3(0.8f, 0.004f, 0.05f));
            k.Box(3, new Vector3(0.3f, 1.06f, -0.12f), new Vector3(0.06f, 0.03f, 0.06f));
            k.Cylinder(4, new Vector3(0.3f, 1.075f, -0.12f), 0.03f, 0.05f, 8);
            return k.Build("Press_Frame");
        }

        /// <summary>The ram, origin at its striking face, rod up into the beam. Submeshes steel, hazard, metal.</summary>
        static Mesh PressRam()
        {
            var k = new MeshKit(3) { AutoBevel = 0.012f };
            k.Box(0, new Vector3(0f, 0.08f, 0f), new Vector3(0.78f, 0.16f, 0.5f));
            k.Box(1, new Vector3(0f, 0.08f, -0.252f), new Vector3(0.78f, 0.12f, 0.004f));
            k.Box(1, new Vector3(0f, 0.08f, 0.252f), new Vector3(0.78f, 0.12f, 0.004f));
            k.Box(2, new Vector3(0f, 0.17f, 0f), new Vector3(0.14f, 0.02f, 0.14f));
            return k.Build("Press_Ram");
        }

        /// <summary>The piston rod: unit length hanging down from the origin, stretched to the ram. One submesh.</summary>
        static Mesh PressRod()
        {
            var k = new MeshKit(1);
            k.Cylinder(0, new Vector3(0f, -1f, 0f), 0.05f, 1f, 10);
            return k.Build("Press_Rod");
        }

        static GameObject BuildPress(Materials m)
        {
            GameObject press = Model("Press", SaveMesh(PressFrame()), m.Steel, m.Hazard, m.Metal, m.Dark, m.GlowRed);
            var view = press.AddComponent<PressView>();
            view.Ram = Part("Ram", press.transform, new Vector3(0f, 0.74f, 0f), SaveMesh(PressRam()), m.Steel, m.Hazard, m.Metal);
            view.Rod = Part("Rod", press.transform, new Vector3(0f, 0.92f, 0f), SaveMesh(PressRod()), m.Metal);
            view.Up = 0.74f;
            view.Down = 0.03f;
            view.Lamp = press.GetComponent<Renderer>();
            view.LampSlot = 4;
            return SavePrefab(press, PrefabDir + "/Press.prefab");
        }
    }
}
