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
                InputBase, OutputBase, GlowGreen, GlowBlue, GlowRed, Plinth;

            public Materials()
            {
                Paint = Lit("Paint", Color.white, 0.55f, 0.15f);
                Dark = Lit("Dark", new Color(0.09f, 0.095f, 0.11f), 0.35f, 0f);
                Metal = Lit("Metal", new Color(0.56f, 0.58f, 0.62f), 0.62f, 0.75f);
                Visor = Lit("Visor", Color.black, 0.9f, 0f, new Color(0.55f, 1.6f, 2.2f));
                CrateBody = Lit("CrateBody", Color.white, 0.25f, 0f);
                CrateFrame = Lit("CrateFrame", new Color(0.27f, 0.2f, 0.13f), 0.2f, 0f);
                Floor = Lit("Floor", new Color(0.46f, 0.47f, 0.48f), 0.22f, 0f);
                Wall = Lit("Wall", new Color(0.075f, 0.085f, 0.105f), 0.2f, 0f);
                WallCap = Lit("WallCap", new Color(0.13f, 0.145f, 0.17f), 0.3f, 0.1f);
                InputBase = Lit("InputBase", new Color(0.17f, 0.31f, 0.23f), 0.3f, 0f);
                OutputBase = Lit("OutputBase", new Color(0.17f, 0.21f, 0.36f), 0.3f, 0f);
                GlowGreen = Lit("GlowGreen", new Color(0.1f, 0.3f, 0.15f), 0.6f, 0f, new Color(0.35f, 2.2f, 0.8f));
                GlowBlue = Lit("GlowBlue", new Color(0.1f, 0.15f, 0.35f), 0.6f, 0f, new Color(0.5f, 1.0f, 2.8f));
                GlowRed = Lit("GlowRed", new Color(0.5f, 0.05f, 0.05f), 0.5f, 0f, new Color(2.6f, 0.22f, 0.15f));
                Plinth = Lit("Plinth", new Color(0.055f, 0.06f, 0.075f), 0.15f, 0f);
            }

            static Material Lit(string name, Color color, float smoothness, float metallic, Color? emission = null)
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
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        /// <summary>Tracks and chassis: submeshes dark, metal.</summary>
        static Mesh RobotBase()
        {
            var k = new MeshKit(2);
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(0, new Vector3(side * 0.235f, 0.085f, 0f), new Vector3(0.13f, 0.15f, 0.56f));
                k.Tapered(0, new Vector3(side * 0.235f, 0.01f, 0f), new Vector2(0.13f, 0.48f), new Vector2(0.13f, 0.56f), 0.01f);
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
            var k = new MeshKit(4);
            Fenders(k);
            // Cargo bed at the back, where a carried crate sits.
            k.Box(0, new Vector3(0f, 0.22f, -0.1f), new Vector3(0.5f, 0.05f, 0.44f));
            k.Box(0, new Vector3(-0.235f, 0.285f, -0.1f), new Vector3(0.04f, 0.08f, 0.44f));
            k.Box(0, new Vector3(0.235f, 0.285f, -0.1f), new Vector3(0.04f, 0.08f, 0.44f));
            k.Box(0, new Vector3(0f, 0.285f, -0.3f), new Vector3(0.5f, 0.08f, 0.04f));
            k.Box(1, new Vector3(0f, 0.248f, -0.1f), new Vector3(0.42f, 0.006f, 0.36f));

            // Cab at the front with a glowing visor.
            k.Tapered(0, new Vector3(0f, 0.195f, 0.19f), new Vector2(0.46f, 0.22f), new Vector2(0.36f, 0.16f), 0.30f, new Vector2(0f, -0.01f));
            k.Tapered(1, new Vector3(0f, 0.495f, 0.18f), new Vector2(0.36f, 0.16f), new Vector2(0.30f, 0.11f), 0.035f);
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
            var k = new MeshKit(2);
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
            k.Tapered(0, new Vector3(0f, -0.12f, 0f), new Vector2(0.98f, 0.98f), new Vector2(0.95f, 0.95f), 0.12f);
            return k.Build("Floor");
        }

        /// <summary>Input: slab, a gantry along the north edge with a green light. Submeshes base, metal, glow.</summary>
        static Mesh InputPad()
        {
            var k = new MeshKit(3);
            k.Tapered(0, new Vector3(0f, -0.12f, 0f), new Vector2(0.98f, 0.98f), new Vector2(0.95f, 0.95f), 0.12f);
            k.Box(2, new Vector3(0f, 0.006f, 0f), new Vector3(0.5f, 0.012f, 0.5f));
            k.Box(0, new Vector3(0f, 0.012f, 0f), new Vector3(0.42f, 0.012f, 0.42f));
            for (int side = -1; side <= 1; side += 2)
                k.Box(1, new Vector3(side * 0.42f, 0.24f, 0.42f), new Vector3(0.07f, 0.48f, 0.07f));
            k.Box(1, new Vector3(0f, 0.49f, 0.42f), new Vector3(0.92f, 0.07f, 0.08f));
            k.Box(2, new Vector3(0f, 0.445f, 0.42f), new Vector3(0.6f, 0.025f, 0.04f));
            return k.Build("InputPad");
        }

        /// <summary>Output: slab, a glowing blue ring and four bollards. Submeshes base, metal, glow.</summary>
        static Mesh OutputPad()
        {
            var k = new MeshKit(3);
            k.Tapered(0, new Vector3(0f, -0.12f, 0f), new Vector2(0.98f, 0.98f), new Vector2(0.95f, 0.95f), 0.12f);
            const float r = 0.33f, w = 0.04f;
            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(2, new Vector3(0f, 0.008f, side * r), new Vector3(2 * r + w, 0.016f, w));
                k.Box(2, new Vector3(side * r, 0.008f, 0f), new Vector3(w, 0.016f, 2 * r - w));
            }
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                k.Cylinder(1, new Vector3(sx * 0.42f, 0f, sz * 0.42f), 0.04f, 0.16f, 8);
                k.Cylinder(2, new Vector3(sx * 0.42f, 0.16f, sz * 0.42f), 0.035f, 0.025f, 8);
            }
            return k.Build("OutputPad");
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
            var k = new MeshKit(1);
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
            art.InputPad = Simple("InputPad", SaveMesh(InputPad()), m.InputBase, m.Metal, m.GlowGreen);
            art.OutputPad = Simple("OutputPad", SaveMesh(OutputPad()), m.OutputBase, m.Metal, m.GlowBlue);
            art.Plinth = Simple("Plinth", SaveMesh(Plinth()), m.Plinth);
            art.FailMarker = Simple("FailMarker", SaveMesh(FailMarker()), m.GlowRed);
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
            light.color = new Color(1f, 0.95f, 0.88f);
            light.intensity = 1.35f;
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
