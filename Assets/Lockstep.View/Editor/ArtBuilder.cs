using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Lockstep.View.Editor
{
    /// <summary>
    /// Generates Lockstep's art from code: low-poly meshes, URP materials, prefabs, the BoardArt
    /// asset, the UI panel settings, the LockstepGame prefab and the main scene. Run it from
    /// Lockstep ▸ Rebuild Art after changing anything here. Existing assets are updated in place,
    /// so their GUIDs (and every reference to them) survive a rebuild.
    /// </summary>
    static class ArtBuilder
    {
        const string ArtDir = "Assets/Art";
        const string MeshDir = ArtDir + "/Meshes";
        const string MatDir = ArtDir + "/Materials";
        const string PrefabDir = ArtDir + "/Prefabs";
        const string UiDir = "Assets/Lockstep.View/UI";
        const string ScenePath = "Assets/Scenes/Main.unity";
        const string GamePrefabPath = "Assets/Resources/LockstepGame.prefab";
        const string VolumeProfilePath = "Assets/Settings/Lockstep_Volume.asset";

        [MenuItem("Lockstep/Rebuild Art")]
        public static void RebuildAll()
        {
            foreach (string dir in new[] { ArtDir, MeshDir, MatDir, PrefabDir, "Assets/Resources", "Assets/Scenes" })
                if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(Path.GetDirectoryName(dir).Replace('\\', '/'), Path.GetFileName(dir));

            var m = new Materials();
            BoardArt art = BuildArt(m);
            PanelSettings panel = BuildPanelSettings();
            BuildGamePrefab(art, panel);
            AssetDatabase.SaveAssets();
            BuildScene();
            Debug.Log("Lockstep: art rebuilt.");
        }

        // ---------------------------------------------------------------- materials

        sealed class Materials
        {
            public readonly Material Paint, Dark, Metal, Visor, CrateBody, CrateFrame, Floor, Wall, WallCap,
                InputBase, OutputBase, GlowGreen, GlowBlue, GlowRed, Plinth,
                Hazard, Ground, Walkway, Steel, Pipe, PipeCopper, BarrelRed, BarrelBlue, Wood, Cardboard, Belt;

            public Materials()
            {
                Surface tread = FactoryTextures.TreadPlate();
                Surface panel = FactoryTextures.WallPanel();
                Surface hazard = FactoryTextures.Hazard();
                Surface concrete = FactoryTextures.Concrete();
                Surface paint = FactoryTextures.PaintedMetal();
                Surface rubber = FactoryTextures.Rubber();
                Surface brushed = FactoryTextures.BrushedMetal();
                Surface wood = FactoryTextures.WoodPlanks();
                Surface cardboard = FactoryTextures.Cardboard();
                // Planar UVs are in world (or model) units with tiles centred on whole numbers, so
                // tile-sized textures are offset half a tile to put their edges on the tile edges.
                var half = new Vector2(0.5f, 0.5f);
                var one = Vector2.one;
                Vector2 T(float s) => new Vector2(s, s);

                // Tinted per robot / per value / per barrel through _BaseColor, so these are white.
                Paint = Lit("Paint", Color.white, 0.5f, 0.2f, null, paint, T(1.1f), Vector2.zero, 0.8f);
                CrateBody = Lit("CrateBody", Color.white, 0.22f, 0f, null, wood, T(3.6f), Vector2.zero);
                BarrelRed = Lit("BarrelRed", new Color(0.7f, 0.16f, 0.12f), 0.45f, 0.3f, null, paint, T(1.6f), Vector2.zero);
                BarrelBlue = Lit("BarrelBlue", new Color(0.16f, 0.34f, 0.68f), 0.45f, 0.3f, null, paint, T(1.6f), Vector2.zero);

                Dark = Lit("Dark", new Color(0.7f, 0.7f, 0.75f), 0.2f, 0f, null, rubber, T(3f), Vector2.zero, 0.7f);
                Metal = Lit("Metal", new Color(0.95f, 0.96f, 1f), 0.6f, 0.7f, null, brushed, T(2f), Vector2.zero);
                Visor = Lit("Visor", Color.black, 0.9f, 0f, new Color(0.55f, 1.6f, 2.2f));
                CrateFrame = Lit("CrateFrame", new Color(0.42f, 0.3f, 0.2f), 0.2f, 0f, null, wood, T(3.6f), Vector2.zero);
                Floor = Lit("Floor", new Color(0.92f, 0.94f, 0.97f), 0.42f, 0.55f, null, tread, one, half);
                Wall = Lit("Wall", Color.white, 0.32f, 0.35f, null, panel, one, new Vector2(0.5f, 0.12f));
                WallCap = Lit("WallCap", new Color(0.42f, 0.44f, 0.48f), 0.38f, 0.5f, null, tread, one, half);
                InputBase = Lit("InputBase", new Color(0.32f, 0.58f, 0.42f), 0.35f, 0.2f, null, paint, T(2f), Vector2.zero);
                OutputBase = Lit("OutputBase", new Color(0.32f, 0.4f, 0.68f), 0.35f, 0.2f, null, paint, T(2f), Vector2.zero);
                GlowGreen = Lit("GlowGreen", new Color(0.1f, 0.3f, 0.15f), 0.6f, 0f, new Color(0.35f, 2.2f, 0.8f));
                GlowBlue = Lit("GlowBlue", new Color(0.1f, 0.15f, 0.35f), 0.6f, 0f, new Color(0.5f, 1.0f, 2.8f));
                GlowRed = Lit("GlowRed", new Color(0.5f, 0.05f, 0.05f), 0.5f, 0f, new Color(2.6f, 0.22f, 0.15f));
                Plinth = Lit("Plinth", new Color(0.55f, 0.55f, 0.56f), 0.15f, 0f, null, concrete, T(0.5f), Vector2.zero);
                Hazard = Lit("Hazard", Color.white, 0.3f, 0.05f, null, hazard, one, Vector2.zero);
                Ground = Lit("Ground", Color.white, 0.18f, 0f, null, concrete, T(0.25f), Vector2.zero);
                // Paint laid over concrete: the grain shows through the yellow.
                Walkway = Lit("Walkway", new Color(0.9f, 0.7f, 0.14f), 0.25f, 0f, null, concrete, T(0.25f), Vector2.zero, 0.6f);
                Steel = Lit("Steel", new Color(0.42f, 0.47f, 0.52f), 0.45f, 0.55f, null, paint, T(1.2f), Vector2.zero);
                Pipe = Lit("Pipe", new Color(0.9f, 0.92f, 0.95f), 0.55f, 0.8f, null, brushed, T(1.5f), Vector2.zero);
                PipeCopper = Lit("PipeCopper", new Color(0.95f, 0.58f, 0.36f), 0.5f, 0.8f, null, brushed, T(1.5f), Vector2.zero);
                Wood = Lit("Wood", new Color(0.66f, 0.5f, 0.32f), 0.2f, 0f, null, wood, T(1.2f), Vector2.zero);
                Cardboard = Lit("Cardboard", new Color(1f, 0.92f, 0.82f), 0.15f, 0f, null, cardboard, T(2.5f), Vector2.zero);
                Belt = Lit("Belt", new Color(0.55f, 0.55f, 0.58f), 0.15f, 0f, null, rubber, T(2f), Vector2.zero, 0.7f);
            }

            static Material Lit(string name, Color color, float smoothness, float metallic, Color? emission = null,
                Surface? surface = null, Vector2 tiling = default, Vector2 offset = default, float bumpScale = 1f) =>
                Lit(name, color, smoothness, metallic, emission, surface?.Albedo, tiling, offset, surface?.Normal, bumpScale);

            static Material Lit(string name, Color color, float smoothness, float metallic, Color? emission,
                Texture2D texture, Vector2 tiling, Vector2 offset, Texture2D normal, float bumpScale)
            {
                string path = MatDir + "/" + name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (mat == null)
                {
                    mat = new Material(lit) { name = name };
                    AssetDatabase.CreateAsset(mat, path);
                }
                mat.shader = lit;
                mat.SetColor("_BaseColor", color);
                mat.SetFloat("_Smoothness", smoothness);
                mat.SetFloat("_Metallic", metallic);
                mat.SetTexture("_BaseMap", texture);
                mat.SetTextureScale("_BaseMap", texture != null ? tiling : Vector2.one);
                mat.SetTextureOffset("_BaseMap", texture != null ? offset : Vector2.zero);
                // Normal map from the same painted height, sharing the base map's tiling.
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", bumpScale);
                if (normal != null) mat.EnableKeyword("_NORMALMAP");
                else mat.DisableKeyword("_NORMALMAP");
                if (emission.HasValue)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", emission.Value);
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                }
                else
                {
                    mat.DisableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", Color.black);
                }
                EditorUtility.SetDirty(mat);
                return mat;
            }
        }

        // ---------------------------------------------------------------- meshes

        static Mesh SaveMesh(Mesh mesh)
        {
            string path = MeshDir + "/" + mesh.name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            // Rewrite the existing asset through the Mesh API (keeps its GUID). Copying the
            // serialized data over it instead left the editor drawing the new triangles with the
            // old submesh ranges, so parts showed the wrong materials until Unity restarted.
            existing.Clear();
            existing.SetVertices(mesh.vertices);
            existing.SetNormals(mesh.normals);
            existing.SetUVs(0, mesh.uv);
            existing.subMeshCount = mesh.subMeshCount;
            for (int i = 0; i < mesh.subMeshCount; i++) existing.SetTriangles(mesh.GetTriangles(i), i);
            existing.RecalculateBounds();
            existing.RecalculateTangents();
            existing.UploadMeshData(false);
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        /// <summary>Tracks and chassis: submeshes dark, metal.</summary>
        static Mesh RobotBase()
        {
            var k = new MeshKit(2) { AutoBevel = 0.02f };
            for (int side = -1; side <= 1; side += 2)
            {
                // Tracks: well rounded, so they read as belts rather than bricks.
                k.Rounded(0, new Vector3(side * 0.235f, 0.085f, 0f), new Vector3(0.13f, 0.16f, 0.58f), 0.05f);
                // Sprockets at the ends of each track.
                k.Box(1, new Vector3(side * 0.305f, 0.085f, 0.21f), new Vector3(0.02f, 0.08f, 0.08f));
                k.Box(1, new Vector3(side * 0.305f, 0.085f, -0.21f), new Vector3(0.02f, 0.08f, 0.08f));
            }
            k.Box(1, new Vector3(0f, 0.15f, 0f), new Vector3(0.34f, 0.09f, 0.54f));
            return k.Build("Robot_Base");
        }

        /// <summary>Painted fenders over the tracks, so the robot's colour shows around a carried crate.</summary>
        static void Fenders(MeshKit k)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(0, new Vector3(side * 0.235f, 0.175f, 0f), new Vector3(0.16f, 0.035f, 0.6f));
                k.Box(0, new Vector3(side * 0.31f, 0.14f, 0f), new Vector3(0.012f, 0.06f, 0.6f));
            }
        }

        /// <summary>Cab, cargo bed and antenna: submeshes paint, dark, metal, visor (see RobotView slots).</summary>
        static Mesh RobotUpper()
        {
            var k = new MeshKit(4) { AutoBevel = 0.018f };
            Fenders(k);
            // Cargo bed at the back, where a carried crate sits.
            k.Box(0, new Vector3(0f, 0.22f, -0.1f), new Vector3(0.5f, 0.05f, 0.44f));
            k.Box(0, new Vector3(-0.235f, 0.285f, -0.1f), new Vector3(0.04f, 0.08f, 0.44f));
            k.Box(0, new Vector3(0.235f, 0.285f, -0.1f), new Vector3(0.04f, 0.08f, 0.44f));
            k.Box(0, new Vector3(0f, 0.285f, -0.3f), new Vector3(0.5f, 0.08f, 0.04f));
            k.Box(1, new Vector3(0f, 0.248f, -0.1f), new Vector3(0.42f, 0.006f, 0.36f));

            // Cab at the front with a glowing visor.
            k.Rounded(0, new Vector3(0f, 0.345f, 0.185f), new Vector3(0.42f, 0.3f, 0.21f), 0.045f);
            k.Rounded(1, new Vector3(0f, 0.505f, 0.18f), new Vector3(0.34f, 0.03f, 0.16f), 0.012f);
            k.Box(3, new Vector3(0f, 0.405f, 0.285f), new Vector3(0.30f, 0.075f, 0.03f));
            k.Box(1, new Vector3(0f, 0.405f, 0.278f), new Vector3(0.34f, 0.1f, 0.02f));
            // Side windows, so the visor's state colour reads from any camera angle.
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(3, new Vector3(side * 0.2f, 0.405f, 0.2f), new Vector3(0.025f, 0.07f, 0.13f));
                k.Box(1, new Vector3(side * 0.195f, 0.405f, 0.2f), new Vector3(0.02f, 0.095f, 0.16f));
            }
            // Headlights and a bumper.
            k.Box(3, new Vector3(-0.15f, 0.255f, 0.303f), new Vector3(0.06f, 0.035f, 0.02f));
            k.Box(3, new Vector3(0.15f, 0.255f, 0.303f), new Vector3(0.06f, 0.035f, 0.02f));
            k.Box(2, new Vector3(0f, 0.205f, 0.31f), new Vector3(0.48f, 0.04f, 0.04f));

            // Antenna with a glowing tip.
            k.Cylinder(2, new Vector3(0.11f, 0.53f, 0.14f), 0.012f, 0.15f, 6);
            k.Box(3, new Vector3(0.11f, 0.695f, 0.14f), new Vector3(0.035f, 0.035f, 0.035f));
            return k.Build("Robot_Upper");
        }

        /// <summary>Crate, origin at the bottom centre: submeshes body (tinted by value), frame.</summary>
        static Mesh Crate()
        {
            var k = new MeshKit(2) { AutoBevel = 0.012f };
            const float s = 0.28f, h = s / 2f, bar = 0.035f;
            k.Box(0, new Vector3(0f, h, 0f), new Vector3(s, s, s));
            float e = h - bar / 2f + 0.006f;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                k.Box(1, new Vector3(sx * e, h, sz * e), new Vector3(bar, s + 0.01f, bar));
            foreach (float y in new[] { bar / 2f, s - bar / 2f + 0.005f })
            {
                for (int sz = -1; sz <= 1; sz += 2) k.Box(1, new Vector3(0f, y, sz * e), new Vector3(s + 0.01f, bar, bar));
                for (int sx = -1; sx <= 1; sx += 2) k.Box(1, new Vector3(sx * e, y, 0f), new Vector3(bar, bar, s + 0.01f));
            }
            return k.Build("Crate");
        }

        /// <summary>Floor slab, top at y = 0. One submesh.</summary>
        static Mesh FloorTile()
        {
            var k = new MeshKit(1);
            k.Rounded(0, new Vector3(0f, -0.06f, 0f), new Vector3(0.97f, 0.12f, 0.97f), 0.035f);
            return k.Build("Floor");
        }

        /// <summary>
        /// Input: a short conveyor (belt, rollers, side rails) under a gantry with a green light, where
        /// crates arrive. Submeshes base, metal, glow, belt. Crates sit on the belt at y = 0.05.
        /// </summary>
        static Mesh InputPad()
        {
            var k = new MeshKit(4) { AutoBevel = 0.015f };
            k.Rounded(0, new Vector3(0f, -0.06f, 0f), new Vector3(0.97f, 0.12f, 0.97f), 0.035f);
            k.Box(3, new Vector3(0f, 0.032f, 0f), new Vector3(0.6f, 0.036f, 0.9f));
            for (int i = -1; i <= 1; i++) k.Box(1, new Vector3(0f, 0.053f, i * 0.3f), new Vector3(0.58f, 0.008f, 0.025f));
            foreach (float z in new[] { -0.45f, 0.45f })
            {
                k.Transform = Matrix4x4.TRS(new Vector3(-0.31f, 0.034f, z), Quaternion.Euler(0f, 0f, -90f), Vector3.one);
                k.Cylinder(1, Vector3.zero, 0.036f, 0.62f, 10);
                k.Transform = Matrix4x4.identity;
            }
            for (int side = -1; side <= 1; side += 2)
                k.Box(1, new Vector3(side * 0.34f, 0.06f, 0f), new Vector3(0.04f, 0.1f, 0.94f));
            for (int side = -1; side <= 1; side += 2)
                k.Box(1, new Vector3(side * 0.42f, 0.27f, 0.42f), new Vector3(0.07f, 0.54f, 0.07f));
            k.Box(1, new Vector3(0f, 0.55f, 0.42f), new Vector3(0.92f, 0.08f, 0.09f));
            k.Box(2, new Vector3(0f, 0.5f, 0.42f), new Vector3(0.6f, 0.025f, 0.04f));
            return k.Build("InputPad");
        }

        /// <summary>
        /// Output: a delivery bay with a hazard-striped border, a glowing blue ring and four bollards.
        /// Submeshes base, metal, glow, hazard.
        /// </summary>
        static Mesh OutputPad()
        {
            var k = new MeshKit(4) { AutoBevel = 0.015f };
            k.Rounded(0, new Vector3(0f, -0.06f, 0f), new Vector3(0.97f, 0.12f, 0.97f), 0.035f);
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(3, new Vector3(0f, 0.004f, side * 0.43f), new Vector3(0.92f, 0.008f, 0.08f));
                k.Box(3, new Vector3(side * 0.43f, 0.004f, 0f), new Vector3(0.08f, 0.008f, 0.78f));
            }
            const float r = 0.3f, w = 0.04f;
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(2, new Vector3(0f, 0.008f, side * r), new Vector3(2 * r + w, 0.016f, w));
                k.Box(2, new Vector3(side * r, 0.008f, 0f), new Vector3(w, 0.016f, 2 * r - w));
            }
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                k.Cylinder(1, new Vector3(sx * 0.43f, 0f, sz * 0.43f), 0.04f, 0.16f, 8);
                k.Cylinder(2, new Vector3(sx * 0.43f, 0.16f, sz * 0.43f), 0.035f, 0.025f, 8);
            }
            return k.Build("OutputPad");
        }

        // ---- factory props (around the board, never on it) ----

        /// <summary>The factory floor the board stands on, origin on its surface. One submesh.</summary>
        static Mesh FactoryFloor()
        {
            var k = new MeshKit(1);
            const float s = 60f;
            k.Quad(0, new Vector3(-s, 0f, -s), new Vector3(-s, 0f, s), new Vector3(s, 0f, s), new Vector3(s, 0f, -s));
            return k.Build("FactoryFloor");
        }

        /// <summary>Oil drum: submeshes paint, dark (bands and lid).</summary>
        static Mesh Barrel()
        {
            var k = new MeshKit(2) { AutoBevel = 0.015f };
            k.Cylinder(0, Vector3.zero, 0.21f, 0.6f, 14);
            foreach (float y in new[] { 0.12f, 0.45f }) k.Cylinder(1, new Vector3(0f, y, 0f), 0.217f, 0.035f, 14);
            k.Cylinder(1, new Vector3(0f, 0.6f, 0f), 0.19f, 0.012f, 14);
            k.Cylinder(1, new Vector3(0.09f, 0.612f, 0f), 0.025f, 0.02f, 8);
            return k.Build("Barrel");
        }

        /// <summary>Pallet stacked with taped boxes: submeshes wood, cardboard, tape.</summary>
        static Mesh Pallet()
        {
            var k = new MeshKit(3) { AutoBevel = 0.015f };
            for (int i = -1; i <= 1; i++) k.Box(0, new Vector3(0f, 0.045f, i * 0.38f), new Vector3(0.9f, 0.07f, 0.1f));
            for (int i = -2; i <= 2; i++) k.Box(0, new Vector3(i * 0.2f, 0.095f, 0f), new Vector3(0.14f, 0.025f, 0.9f));
            var boxes = new[] { new Vector3(-0.21f, 0.108f, -0.21f), new Vector3(0.21f, 0.108f, -0.21f), new Vector3(-0.21f, 0.108f, 0.21f), new Vector3(0.21f, 0.108f, 0.21f), new Vector3(0.05f, 0.46f, 0.02f) };
            foreach (Vector3 b in boxes)
            {
                float h = b.y > 0.3f ? 0.3f : 0.35f;
                k.Box(1, b + new Vector3(0f, h / 2f, 0f), new Vector3(0.4f, h, 0.4f));
                k.Box(2, b + new Vector3(0f, h + 0.002f, 0f), new Vector3(0.07f, 0.004f, 0.402f));
            }
            return k.Build("Pallet");
        }

        /// <summary>Steel I-beam column with a hazard-striped guard at its foot: submeshes steel, hazard.</summary>
        static Mesh Column()
        {
            var k = new MeshKit(2) { AutoBevel = 0.015f };
            const float h = 3.2f;
            k.Box(0, new Vector3(0f, 0.02f, 0f), new Vector3(0.5f, 0.04f, 0.5f));
            for (int side = -1; side <= 1; side += 2) k.Box(0, new Vector3(0f, h / 2f, side * 0.15f), new Vector3(0.36f, h, 0.05f));
            k.Box(0, new Vector3(0f, h / 2f, 0f), new Vector3(0.05f, h, 0.26f));
            k.Box(1, new Vector3(0f, 0.24f, 0f), new Vector3(0.42f, 0.44f, 0.42f));
            return k.Build("Column");
        }

        /// <summary>Safety bollard: submeshes yellow, dark band.</summary>
        static Mesh Bollard()
        {
            var k = new MeshKit(2) { AutoBevel = 0.015f };
            k.Cylinder(0, Vector3.zero, 0.07f, 0.55f, 10);
            k.Cylinder(1, new Vector3(0f, 0.38f, 0f), 0.073f, 0.06f, 10);
            k.Cylinder(1, new Vector3(0f, 0.55f, 0f), 0.05f, 0.02f, 10);
            return k.Build("Bollard");
        }

        /// <summary>The base the board stands on; scaled to the board's size. Top at y = -0.12.</summary>
        static Mesh Plinth()
        {
            var k = new MeshKit(1);
            k.Tapered(0, new Vector3(0f, -0.5f, 0f), new Vector2(1f, 1f), new Vector2(1f, 1f), 0.38f);
            return k.Build("Plinth");
        }

        /// <summary>A frame of red bars around a tile, shown where a run failed.</summary>
        static Mesh FailMarker()
        {
            var k = new MeshKit(1) { AutoBevel = 0.015f };
            const float r = 0.47f, w = 0.06f, h = 0.05f;
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(0, new Vector3(0f, h / 2f, side * r), new Vector3(2 * r + w, h, w));
                k.Box(0, new Vector3(side * r, h / 2f, 0f), new Vector3(w, h, 2 * r - w));
            }
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                k.Box(0, new Vector3(sx * r, 0.2f, sz * r), new Vector3(w, 0.4f, w));
            return k.Build("FailMarker");
        }

        // ---------------------------------------------------------------- prefabs

        static GameObject Model(string name, Mesh mesh, params Material[] materials)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = materials;
            return go;
        }

        static GameObject SavePrefab(GameObject root, string path)
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static GameObject Simple(string name, Mesh mesh, params Material[] materials) =>
            SavePrefab(Model(name, mesh, materials), PrefabDir + "/" + name + ".prefab");

        static BoardArt BuildArt(Materials m)
        {
            // Robot: Robot (RobotView) > Base (tracks), Upper (bobs) > Body, CarryPoint
            var robot = new GameObject("Robot");
            robot.transform.localScale = Vector3.one * 1.2f;
            var view = robot.AddComponent<RobotView>();
            Model("Base", SaveMesh(RobotBase()), m.Dark, m.Metal).transform.SetParent(robot.transform, false);
            var upper = new GameObject("Upper");
            upper.transform.SetParent(robot.transform, false);
            GameObject body = Model("Body", SaveMesh(RobotUpper()), m.Paint, m.Dark, m.Metal, m.Visor);
            body.transform.SetParent(upper.transform, false);
            var carry = new GameObject("CarryPoint");
            carry.transform.SetParent(upper.transform, false);
            carry.transform.localPosition = new Vector3(0f, 0.252f, -0.1f);
            view.Body = body.GetComponent<MeshRenderer>();
            view.Upper = upper.transform;
            view.CarryPoint = carry.transform;
            GameObject robotPrefab = SavePrefab(robot, PrefabDir + "/Robot.prefab");

            const string artPath = ArtDir + "/BoardArt.asset";
            var art = AssetDatabase.LoadAssetAtPath<BoardArt>(artPath);
            if (art == null)
            {
                art = ScriptableObject.CreateInstance<BoardArt>();
                AssetDatabase.CreateAsset(art, artPath);
            }
            art.Robot = robotPrefab.GetComponent<RobotView>();
            art.Crate = Simple("Crate", SaveMesh(Crate()), m.CrateBody, m.CrateFrame);
            art.Floor = Simple("Floor", SaveMesh(FloorTile()), m.Floor);
            // Walls are built per level as one merged mesh (BoardView.BuildWalls).
            art.WallSide = m.Wall;
            art.WallTop = m.WallCap;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "/Wall.prefab") != null) AssetDatabase.DeleteAsset(PrefabDir + "/Wall.prefab");
            if (AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + "/Wall.asset") != null) AssetDatabase.DeleteAsset(MeshDir + "/Wall.asset");
            art.InputPad = Simple("InputPad", SaveMesh(InputPad()), m.InputBase, m.Metal, m.GlowGreen, m.Belt);
            art.OutputPad = Simple("OutputPad", SaveMesh(OutputPad()), m.OutputBase, m.Metal, m.GlowBlue, m.Hazard);
            art.Plinth = Simple("Plinth", SaveMesh(Plinth()), m.Plinth);
            art.FailMarker = Simple("FailMarker", SaveMesh(FailMarker()), m.GlowRed);

            art.Hazard = m.Hazard;
            art.Walkway = m.Walkway;
            art.Steel = m.Steel;
            art.Pipes = new[] { m.Pipe, m.PipeCopper };
            art.FactoryFloor = Simple("FactoryFloor", SaveMesh(FactoryFloor()), m.Ground);
            Mesh barrel = SaveMesh(Barrel());
            art.Barrels = new[] { Simple("BarrelRed", barrel, m.BarrelRed, m.Dark), Simple("BarrelBlue", barrel, m.BarrelBlue, m.Dark) };
            art.Pallet = Simple("Pallet", SaveMesh(Pallet()), m.Wood, m.Cardboard, m.Walkway);
            art.Column = Simple("Column", SaveMesh(Column()), m.Steel, m.Hazard);
            art.Bollard = Simple("Bollard", SaveMesh(Bollard()), m.Walkway, m.Dark);
            EditorUtility.SetDirty(art);
            return art;
        }

        static PanelSettings BuildPanelSettings()
        {
            string path = UiDir + "/LockstepPanelSettings.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, path);
            }
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(UiDir + "/LockstepTheme.tss");
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            panel.clearColor = false;
            EditorUtility.SetDirty(panel);
            return panel;
        }

        /// <summary>The game object every scene needs: game logic, UI, sun and post-processing.</summary>
        static void BuildGamePrefab(BoardArt art, PanelSettings panel)
        {
            var root = new GameObject("LockstepGame");
            var game = root.AddComponent<LockstepGame>();
            var doc = root.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UiDir + "/LockstepUI.uxml");
            game.Art = art;
            game.Document = doc;

            var sun = new GameObject("Sun");
            sun.transform.SetParent(root.transform, false);
            sun.transform.rotation = Quaternion.Euler(55f, -38f, 0f);
            var light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.91f, 0.78f);
            light.intensity = 1.5f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.8f;

            var fill = new GameObject("Rim Light");
            fill.transform.SetParent(root.transform, false);
            fill.transform.rotation = Quaternion.Euler(30f, 150f, 0f);
            var rim = fill.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.color = new Color(0.55f, 0.7f, 1f);
            rim.intensity = 0.35f;
            rim.shadows = LightShadows.None;

            var volumeGo = new GameObject("Post Processing");
            volumeGo.transform.SetParent(root.transform, false);
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);

            PrefabUtility.SaveAsPrefabAsset(root, GamePrefabPath);
            Object.DestroyImmediate(root);
        }

        /// <summary>Main.unity: a camera and the LockstepGame prefab, nothing else.</summary>
        static void BuildScene()
        {
            Scene active = SceneManager.GetActiveScene();
            if (active.isDirty && active.path != ScenePath && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            Scene scene = File.Exists(ScenePath)
                ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Camera camera = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                var cam = go.GetComponent<Camera>();
                if (cam != null && camera == null) { camera = cam; continue; }
                Object.DestroyImmediate(go); // default light, old game objects
            }
            if (camera == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = go.AddComponent<Camera>();
            }
            camera.gameObject.tag = "MainCamera";
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.075f, 0.085f, 0.105f);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GamePrefabPath);
            PrefabUtility.InstantiatePrefab(prefab, scene);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
