using System.IO;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using BadmintonGame.AI;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Physics;
using BadmintonGame.Player;
using BadmintonGame.UI;
using BadmintonGame.Weather;

namespace BadmintonGame.Editor
{
    /// <summary>
    /// One-click & auto-on-load editor builder that generates HDRP materials, prefabs, and the playable
    /// OutdoorBadminton.unity scene based on OutdoorsScene.unity lighting.
    /// </summary>
    [InitializeOnLoad]
    public static class BadmintonSceneSetupEditor
    {
        private const string BaseFolder = "Assets/BadmintonGame";
        private const string MaterialsFolder = BaseFolder + "/Materials";
        private const string PrefabsFolder = BaseFolder + "/Prefabs";
        private const string ScenesFolder = BaseFolder + "/Scenes";
        private const string TargetScenePath = ScenesFolder + "/OutdoorBadminton.unity";
        private const string TemplateHdrpScenePath = "Assets/OutdoorsScene.unity";

        static BadmintonSceneSetupEditor()
        {
            EditorApplication.delayCall += AutoSetupIfSceneMissing;
        }

        private static void AutoSetupIfSceneMissing()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            {
                return;
            }

            if (!File.Exists(TargetScenePath))
            {
                SetupOutdoorBadmintonScene();
            }
        }

        private struct MaterialPalette
        {
            public Material GrassGround;
            public Material CourtSurface;
            public Material CourtLine;
            public Material NetPost;
            public Material NetCord;
            public Material NetTape;
            public Material PlayerJersey;
            public Material AIJersey;
            public Material Skin;
            public Material Shorts;
            public Material RacketFrame;
            public Material RacketStrings;
            public Material ShuttleCork;
            public Material ShuttleFeather;
            public Material ShuttleBand;
            public Material AimMarker;
            public Material LandingMarker;
        }

        [MenuItem("BadmintonGame/1. Setup Outdoor Badminton Scene", false, 1)]
        [MenuItem("Tools/BadmintonGame/1. Setup Outdoor Badminton Scene", false, 1)]
        public static void SetupOutdoorBadmintonScene()
        {
            EnsureDirectories();
            MaterialPalette palette = CreateOrLoadPalette();

            GameObject courtPrefab = BuildCourtPrefab(palette);
            GameObject shuttlePrefab = BuildShuttlePrefab(palette);
            GameObject playerPrefab = BuildCharacterPrefab("Player", palette.PlayerJersey, palette, isPlayer: true);
            GameObject aiPrefab = BuildCharacterPrefab("AIOpponent", palette.AIJersey, palette, isPlayer: false);

            OpenOrCreateOutdoorScene();
            CleanupPreviousGeneratedObjects();

            GameObject worldRoot = new GameObject("BadmintonWorld");
            Undo.RegisterCreatedObjectUndo(worldRoot, "Create BadmintonWorld");

            GameObject courtInstance = (GameObject)PrefabUtility.InstantiatePrefab(courtPrefab, worldRoot.transform);
            GameObject shuttleInstance = (GameObject)PrefabUtility.InstantiatePrefab(shuttlePrefab, worldRoot.transform);
            GameObject playerInstance = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab, worldRoot.transform);
            GameObject aiInstance = (GameObject)PrefabUtility.InstantiatePrefab(aiPrefab, worldRoot.transform);

            GameObject aimMarker = CreateFlatMarker("AimMarker", new Vector3(0.45f, 0.01f, 0.45f), palette.AimMarker, worldRoot.transform);
            GameObject landingMarker = CreateFlatMarker("LandingIndicator", new Vector3(0.36f, 0.01f, 0.36f), palette.LandingMarker, worldRoot.transform);
            GameObject windArrow = BuildWindDirectionArrow(palette, worldRoot.transform);

            // Wire Manager, WeatherManager, Player, AI, Camera
            GameObject managerGo = new GameObject("BadmintonGameManager");
            managerGo.transform.SetParent(worldRoot.transform);
            BadmintonGameManager gameManager = managerGo.AddComponent<BadmintonGameManager>();

            GameObject weatherGo = new GameObject("WeatherManager");
            weatherGo.transform.SetParent(worldRoot.transform);
            WeatherManager weatherManager = weatherGo.AddComponent<WeatherManager>();

            ShuttlecockPhysics shuttlePhysics = shuttleInstance.GetComponent<ShuttlecockPhysics>();
            RacketController playerRacket = playerInstance.GetComponent<RacketController>();
            RacketController aiRacket = aiInstance.GetComponent<RacketController>();

            weatherManager.Configure(shuttlePhysics, windArrow.transform);

            gameManager.ConfigureReferences(
                shuttlePhysics,
                playerInstance.transform,
                aiInstance.transform,
                playerRacket.ServeAnchor,
                aiRacket.ServeAnchor,
                landingMarker.transform
            );

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                ThirdPersonBadmintonCamera camScript = mainCam.GetComponent<ThirdPersonBadmintonCamera>();
                if (camScript == null)
                {
                    camScript = mainCam.gameObject.AddComponent<ThirdPersonBadmintonCamera>();
                }
                camScript.SetTarget(playerInstance.transform);
                mainCam.transform.position = new Vector3(0f, 3.65f, -7.2f);
                mainCam.transform.LookAt(new Vector3(0f, 1.15f, 1.85f));
            }

            PlayerController playerController = playerInstance.GetComponent<PlayerController>();
            playerController.Configure(gameManager, playerRacket, aimMarker.transform, mainCam);

            AIOpponentController aiController = aiInstance.GetComponent<AIOpponentController>();
            aiController.Configure(gameManager, aiRacket);

            // Position initially
            playerInstance.transform.position = CourtDimensions.GetServeStandPosition(CourtSide.Player, true);
            aiInstance.transform.position = CourtDimensions.GetServeStandPosition(CourtSide.AI, true);
            shuttleInstance.transform.position = playerRacket.ServeAnchor.position;

            // Build UI & EventSystem
            BuildEventSystem();
            GameObject hudObj = BuildGameHUD(gameManager, weatherManager);
            PrefabUtility.SaveAsPrefabAsset(hudObj, PrefabsFolder + "/GameHUD.prefab");

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), TargetScenePath);
            EnsureSceneInBuildSettings(TargetScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[BadmintonGame] 戶外 3D 羽球場景建置完成（含模擬氣象模組與模型/場景分離架構）！請按 Play 開始試玩。");
        }

        [MenuItem("BadmintonGame/2. Rebuild Prefabs Only", false, 2)]
        [MenuItem("Tools/BadmintonGame/2. Rebuild Prefabs Only", false, 2)]
        public static void RebuildPrefabsOnly()
        {
            EnsureDirectories();
            MaterialPalette palette = CreateOrLoadPalette();
            BuildCourtPrefab(palette);
            BuildShuttlePrefab(palette);
            BuildCharacterPrefab("Player", palette.PlayerJersey, palette, isPlayer: true);
            BuildCharacterPrefab("AIOpponent", palette.AIJersey, palette, isPlayer: false);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[BadmintonGame] Prefabs rebuilt in " + PrefabsFolder);
        }

        [MenuItem("BadmintonGame/3. Open Outdoor Badminton Scene", false, 3)]
        [MenuItem("Tools/BadmintonGame/3. Open Outdoor Badminton Scene", false, 3)]
        public static void OpenOutdoorBadmintonScene()
        {
            if (!File.Exists(TargetScenePath))
            {
                SetupOutdoorBadmintonScene();
                return;
            }
            EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
        }

        [MenuItem("BadmintonGame/4. Fix UI & EventSystem In Current Scene", false, 4)]
        [MenuItem("Tools/BadmintonGame/4. Fix UI & EventSystem In Current Scene", false, 4)]
        public static void FixUIAndEventSystemInCurrentScene()
        {
            EventSystem es = Object.FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                BuildEventSystem();
            }
            else
            {
                InputSystemUIInputModule uiModule = es.GetComponent<InputSystemUIInputModule>();
                if (uiModule == null)
                {
                    uiModule = es.gameObject.AddComponent<InputSystemUIInputModule>();
                }
                ConfigureUIInputModuleActions(uiModule);
                EditorUtility.SetDirty(uiModule);
            }

            BadmintonHUD hud = Object.FindAnyObjectByType<BadmintonHUD>();
            if (hud != null)
            {
                foreach (Text txt in hud.GetComponentsInChildren<Text>(true))
                {
                    txt.raycastTarget = false;
                    EditorUtility.SetDirty(txt);
                }

                BindButtonPersistentListener(hud, "StartButton", hud.HandleStartClicked);
                BindButtonPersistentListener(hud, "RestartButton", hud.HandleRestartClicked);
                BindButtonPersistentListener(hud, "WeatherCycleButton", hud.HandleWeatherCycleClicked);
                EditorUtility.SetDirty(hud);
            }

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            Debug.Log("[BadmintonGame] 已修復目前場景的 EventSystem、InputSystemUIInputModule 與按鈕 OnClick 綁定！");
        }

        private static void BindButtonPersistentListener(BadmintonHUD hud, string buttonName, UnityEngine.Events.UnityAction action)
        {
            foreach (Button btn in hud.GetComponentsInChildren<Button>(true))
            {
                if (btn.gameObject.name == buttonName)
                {
                    while (btn.onClick.GetPersistentEventCount() > 0)
                    {
                        UnityEventTools.RemovePersistentListener(btn.onClick, 0);
                    }
                    UnityEventTools.AddPersistentListener(btn.onClick, action);
                    EditorUtility.SetDirty(btn);
                }
            }
        }

        private static void EnsureSceneInBuildSettings(string scenePath)
        {
            var existing = EditorBuildSettings.scenes;
            foreach (var s in existing)
            {
                if (s.path == scenePath)
                {
                    return;
                }
            }

            var updated = new EditorBuildSettingsScene[existing.Length + 1];
            for (int i = 0; i < existing.Length; i++)
            {
                updated[i] = existing[i];
            }
            updated[existing.Length] = new EditorBuildSettingsScene(scenePath, true);
            EditorBuildSettings.scenes = updated;
        }

        private static void EnsureDirectories()
        {
            string[] dirs =
            {
                BaseFolder,
                MaterialsFolder,
                PrefabsFolder,
                ScenesFolder,
                BaseFolder + "/Models/Shuttlecock",
                BaseFolder + "/Models/Environment",
                BaseFolder + "/UI",
                BaseFolder + "/WeatherData"
            };

            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
            AssetDatabase.Refresh();
        }

        private static MaterialPalette CreateOrLoadPalette()
        {
            return new MaterialPalette
            {
                GrassGround = CreateOrUpdateMaterial("Mat_GrassGround", new Color(0.22f, 0.36f, 0.20f), 0.1f),
                CourtSurface = CreateOrUpdateMaterial("Mat_CourtSurface", new Color(0.11f, 0.42f, 0.28f), 0.25f),
                CourtLine = CreateOrUpdateMaterial("Mat_CourtLine", new Color(0.95f, 0.96f, 0.96f), 0.2f),
                NetPost = CreateOrUpdateMaterial("Mat_NetPost", new Color(0.15f, 0.17f, 0.20f), 0.55f, 0.7f),
                NetCord = CreateOrUpdateMaterial("Mat_NetCord", new Color(0.12f, 0.13f, 0.15f), 0.15f),
                NetTape = CreateOrUpdateMaterial("Mat_NetTape", new Color(0.96f, 0.96f, 0.96f), 0.25f),
                PlayerJersey = CreateOrUpdateMaterial("Mat_PlayerJersey", new Color(0.16f, 0.45f, 0.85f), 0.25f),
                AIJersey = CreateOrUpdateMaterial("Mat_AIJersey", new Color(0.84f, 0.25f, 0.22f), 0.25f),
                Skin = CreateOrUpdateMaterial("Mat_Skin", new Color(0.90f, 0.74f, 0.62f), 0.2f),
                Shorts = CreateOrUpdateMaterial("Mat_Shorts", new Color(0.14f, 0.16f, 0.20f), 0.2f),
                RacketFrame = CreateOrUpdateMaterial("Mat_RacketFrame", new Color(0.12f, 0.14f, 0.18f), 0.6f, 0.6f),
                RacketStrings = CreateOrUpdateMaterial("Mat_RacketStrings", new Color(0.92f, 0.92f, 0.88f), 0.3f),
                ShuttleCork = CreateOrUpdateMaterial("Mat_ShuttleCork", new Color(0.97f, 0.96f, 0.92f), 0.3f),
                ShuttleFeather = CreateOrUpdateMaterial("Mat_ShuttleFeather", new Color(1f, 1f, 1f), 0.2f),
                ShuttleBand = CreateOrUpdateMaterial("Mat_ShuttleBand", new Color(0.82f, 0.15f, 0.15f), 0.3f),
                AimMarker = CreateOrUpdateMaterial("Mat_AimMarker", new Color(0.98f, 0.82f, 0.18f), 0.2f),
                LandingMarker = CreateOrUpdateMaterial("Mat_LandingMarker", new Color(1f, 0.36f, 0.18f), 0.2f)
            };
        }

        private static Material CreateOrUpdateMaterial(string matName, Color color, float smoothness, float metallic = 0f)
        {
            string path = $"{MaterialsFolder}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader && shader != null)
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }
            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", color);
            }
            if (mat.HasProperty("_Smoothness"))
            {
                mat.SetFloat("_Smoothness", smoothness);
            }
            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", metallic);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void OpenOrCreateOutdoorScene()
        {
            if (!File.Exists(TargetScenePath))
            {
                if (File.Exists(TemplateHdrpScenePath))
                {
                    AssetDatabase.CopyAsset(TemplateHdrpScenePath, TargetScenePath);
                    AssetDatabase.Refresh();
                }
                else
                {
                    Scene newScene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    EditorSceneManager.SaveScene(newScene, TargetScenePath);
                }
            }

            EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
        }

        private static void CleanupPreviousGeneratedObjects()
        {
            string[] namesToRemove = { "BadmintonWorld", "BadmintonHUD", "EventSystem" };
            foreach (string objName in namesToRemove)
            {
                GameObject existing = GameObject.Find(objName);
                while (existing != null)
                {
                    Object.DestroyImmediate(existing);
                    existing = GameObject.Find(objName);
                }
            }
        }

        private static GameObject BuildCourtPrefab(MaterialPalette palette)
        {
            GameObject root = new GameObject("BadmintonCourt");
            CourtEnvironmentRoot envRoot = root.AddComponent<CourtEnvironmentRoot>();

            GameObject visualRoot = new GameObject("VisualEnvironmentRoot");
            visualRoot.transform.SetParent(root.transform, false);

            GameObject realGeoRoot = new GameObject("RealGeographicEnvironmentRoot");
            realGeoRoot.transform.SetParent(root.transform, false);
            realGeoRoot.SetActive(false);

            GameObject geoPlaceholder = new GameObject("Drop_Real_GIS_Or_GoogleMaps_Model_Here");
            geoPlaceholder.transform.SetParent(realGeoRoot.transform, false);

            GameObject logicRoot = new GameObject("LogicCollidersRoot");
            logicRoot.transform.SetParent(root.transform, false);

            // Visual Ground & Court Pad
            CreatePrimitive("OutdoorGround", PrimitiveType.Cube, new Vector3(0f, -0.11f, 0f), new Vector3(60f, 0.2f, 60f), palette.GrassGround, visualRoot.transform, removeCollider: true);
            CreatePrimitive("CourtSurface", PrimitiveType.Cube, new Vector3(0f, -0.01f, 0f), new Vector3(7.6f, 0.02f, 15.0f), palette.CourtSurface, visualRoot.transform, removeCollider: true);

            // Official Court Lines
            GameObject linesRoot = new GameObject("CourtLines");
            linesRoot.transform.SetParent(visualRoot.transform, false);
            float lw = CourtDimensions.LineWidth;
            float ly = 0.002f;
            float lh = 0.004f;

            // Side lines (doubles & singles)
            CreateCourtLine("DoublesSideline_L", new Vector3(-CourtDimensions.HalfDoublesWidth + lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("DoublesSideline_R", new Vector3(CourtDimensions.HalfDoublesWidth - lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("SinglesSideline_L", new Vector3(-CourtDimensions.HalfSinglesWidth + lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("SinglesSideline_R", new Vector3(CourtDimensions.HalfSinglesWidth - lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), palette.CourtLine, linesRoot.transform);

            // Back boundary & service lines
            CreateCourtLine("BackLine_Player", new Vector3(0f, ly, -CourtDimensions.HalfLength + lw * 0.5f), new Vector3(CourtDimensions.DoublesWidth, lh, lw), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("BackLine_AI", new Vector3(0f, ly, CourtDimensions.HalfLength - lw * 0.5f), new Vector3(CourtDimensions.DoublesWidth, lh, lw), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("DoublesLongService_Player", new Vector3(0f, ly, -CourtDimensions.DoublesLongServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("DoublesLongService_AI", new Vector3(0f, ly, CourtDimensions.DoublesLongServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("ShortService_Player", new Vector3(0f, ly, -CourtDimensions.ShortServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("ShortService_AI", new Vector3(0f, ly, CourtDimensions.ShortServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), palette.CourtLine, linesRoot.transform);

            // Center lines (from short service line to back line)
            float centerLen = CourtDimensions.HalfLength - CourtDimensions.ShortServiceLineZ;
            float centerMidZ = (CourtDimensions.HalfLength + CourtDimensions.ShortServiceLineZ) * 0.5f;
            CreateCourtLine("CenterLine_Player", new Vector3(0f, ly, -centerMidZ), new Vector3(lw, lh, centerLen), palette.CourtLine, linesRoot.transform);
            CreateCourtLine("CenterLine_AI", new Vector3(0f, ly, centerMidZ), new Vector3(lw, lh, centerLen), palette.CourtLine, linesRoot.transform);

            // Net & Posts
            GameObject netVisualRoot = new GameObject("NetVisual");
            netVisualRoot.transform.SetParent(visualRoot.transform, false);

            CreatePrimitive("NetPost_L", PrimitiveType.Cylinder, new Vector3(-CourtDimensions.NetPostOffsetX, CourtDimensions.NetHeightPost * 0.5f, 0f), new Vector3(0.05f, CourtDimensions.NetHeightPost * 0.5f, 0.05f), palette.NetPost, netVisualRoot.transform, removeCollider: true);
            CreatePrimitive("NetPost_R", PrimitiveType.Cylinder, new Vector3(CourtDimensions.NetPostOffsetX, CourtDimensions.NetHeightPost * 0.5f, 0f), new Vector3(0.05f, CourtDimensions.NetHeightPost * 0.5f, 0.05f), palette.NetPost, netVisualRoot.transform, removeCollider: true);
            CreatePrimitive("NetTopTape", PrimitiveType.Cube, new Vector3(0f, CourtDimensions.NetHeightCenter - CourtDimensions.NetTapeHeight * 0.5f, 0f), new Vector3(CourtDimensions.DoublesWidth, CourtDimensions.NetTapeHeight, 0.022f), palette.NetTape, netVisualRoot.transform, removeCollider: true);

            // Net mesh grid bars
            int horizCount = 8;
            for (int i = 0; i <= horizCount; i++)
            {
                float y = Mathf.Lerp(CourtDimensions.NetBottomHeight, CourtDimensions.NetHeightCenter - CourtDimensions.NetTapeHeight, (float)i / horizCount);
                CreatePrimitive($"NetH_{i}", PrimitiveType.Cube, new Vector3(0f, y, 0f), new Vector3(CourtDimensions.DoublesWidth, 0.008f, 0.008f), palette.NetCord, netVisualRoot.transform, removeCollider: true);
            }

            int vertCount = 24;
            float netMeshHeight = (CourtDimensions.NetHeightCenter - CourtDimensions.NetTapeHeight) - CourtDimensions.NetBottomHeight;
            float netMeshMidY = CourtDimensions.NetBottomHeight + netMeshHeight * 0.5f;
            for (int i = 0; i <= vertCount; i++)
            {
                float x = Mathf.Lerp(-CourtDimensions.HalfDoublesWidth, CourtDimensions.HalfDoublesWidth, (float)i / vertCount);
                CreatePrimitive($"NetV_{i}", PrimitiveType.Cube, new Vector3(x, netMeshMidY, 0f), new Vector3(0.008f, netMeshHeight, 0.008f), palette.NetCord, netVisualRoot.transform, removeCollider: true);
            }

            // Logical Colliders (independent of visual models)
            GameObject floorColObj = new GameObject("FloorLogicCollider");
            floorColObj.transform.SetParent(logicRoot.transform, false);
            BoxCollider floorBox = floorColObj.AddComponent<BoxCollider>();
            floorBox.center = new Vector3(0f, -0.1f, 0f);
            floorBox.size = new Vector3(60f, 0.2f, 60f);

            GameObject netColObj = new GameObject("NetLogicCollider");
            netColObj.transform.SetParent(logicRoot.transform, false);
            BoxCollider netBox = netColObj.AddComponent<BoxCollider>();
            netBox.isTrigger = true;
            netBox.center = new Vector3(0f, (CourtDimensions.NetBottomHeight + CourtDimensions.NetHeightPost) * 0.5f, 0f);
            netBox.size = new Vector3(CourtDimensions.DoublesWidth, CourtDimensions.NetHeightPost - CourtDimensions.NetBottomHeight, 0.06f);

            envRoot.ConfigureRoots(visualRoot.transform, logicRoot.transform, realGeoRoot.transform);
            root.AddComponent<GeographicCourtAligner>();

            string prefabPath = PrefabsFolder + "/BadmintonCourt.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildShuttlePrefab(MaterialPalette palette)
        {
            GameObject root = new GameObject("Shuttlecock");
            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.005f;
            rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            SphereCollider sphere = root.AddComponent<SphereCollider>();
            sphere.radius = 0.025f;
            sphere.isTrigger = true;

            ShuttlecockPhysics physics = root.AddComponent<ShuttlecockPhysics>();

            GameObject visualRoot = new GameObject("VisualRoot");
            visualRoot.transform.SetParent(root.transform, false);

            // Temporary primitive shuttlecock model (easily swapped in Phase 3)
            GameObject placeholder = new GameObject("PlaceholderShuttleVisual");
            placeholder.transform.SetParent(visualRoot.transform, false);

            // Cork nose (+Z forward)
            CreatePrimitive("CorkNose", PrimitiveType.Sphere, new Vector3(0f, 0f, 0.014f), new Vector3(0.048f, 0.048f, 0.048f), palette.ShuttleCork, placeholder.transform, removeCollider: true);

            // Red band
            GameObject band = CreatePrimitive("RedBand", PrimitiveType.Cylinder, new Vector3(0f, 0f, -0.008f), new Vector3(0.050f, 0.006f, 0.050f), palette.ShuttleBand, placeholder.transform, removeCollider: true);
            band.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            // 12 Feathers flaring backward along -Z
            int featherCount = 12;
            for (int i = 0; i < featherCount; i++)
            {
                float angleDeg = (360f / featherCount) * i;
                GameObject pivot = new GameObject($"Feather_{i}");
                pivot.transform.SetParent(placeholder.transform, false);
                pivot.transform.localRotation = Quaternion.Euler(0f, 0f, angleDeg);

                GameObject feather = CreatePrimitive("Blade", PrimitiveType.Cube, new Vector3(0f, 0.024f, -0.045f), new Vector3(0.011f, 0.003f, 0.070f), palette.ShuttleFeather, pivot.transform, removeCollider: true);
                feather.transform.localRotation = Quaternion.Euler(-20f, 0f, 0f);
            }

            // Flight Trail
            GameObject trailObj = new GameObject("FlightTrail");
            trailObj.transform.SetParent(visualRoot.transform, false);
            TrailRenderer trail = trailObj.AddComponent<TrailRenderer>();
            trail.time = 0.44f;
            trail.startWidth = 0.068f;
            trail.endWidth = 0.004f;
            trail.minVertexDistance = 0.035f;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.sharedMaterial = palette.ShuttleFeather;
            trail.emitting = false;

            physics.ConfigureVisualReferences(visualRoot.transform, placeholder);
            root.AddComponent<ShuttlecockVisualSwapper>();

            string prefabPath = PrefabsFolder + "/Shuttlecock.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildCharacterPrefab(string objName, Material jerseyMat, MaterialPalette palette, bool isPlayer)
        {
            GameObject root = new GameObject(objName);

            // Torso, Head, Limbs
            CreatePrimitive("Leg_L", PrimitiveType.Capsule, new Vector3(-0.14f, 0.42f, 0f), new Vector3(0.16f, 0.42f, 0.16f), palette.Shorts, root.transform, removeCollider: true);
            CreatePrimitive("Leg_R", PrimitiveType.Capsule, new Vector3(0.14f, 0.42f, 0f), new Vector3(0.16f, 0.42f, 0.16f), palette.Shorts, root.transform, removeCollider: true);
            CreatePrimitive("Torso", PrimitiveType.Capsule, new Vector3(0f, 1.12f, 0f), new Vector3(0.42f, 0.40f, 0.26f), jerseyMat, root.transform, removeCollider: true);
            CreatePrimitive("Head", PrimitiveType.Sphere, new Vector3(0f, 1.66f, 0f), new Vector3(0.28f, 0.30f, 0.28f), palette.Skin, root.transform, removeCollider: true);
            CreatePrimitive("LeftArm", PrimitiveType.Capsule, new Vector3(-0.29f, 1.16f, 0.08f), new Vector3(0.12f, 0.28f, 0.12f), palette.Skin, root.transform, removeCollider: true);

            // Racket Pivot at right shoulder/hand
            GameObject racketPivot = new GameObject("RacketPivot");
            racketPivot.transform.SetParent(root.transform, false);
            racketPivot.transform.localPosition = new Vector3(0.32f, 1.22f, 0.16f);
            racketPivot.transform.localRotation = Quaternion.Euler(25f, 0f, -18f);

            CreatePrimitive("RightArm", PrimitiveType.Capsule, new Vector3(0f, -0.05f, 0.18f), new Vector3(0.11f, 0.22f, 0.11f), palette.Skin, racketPivot.transform, removeCollider: true)
                .transform.localRotation = Quaternion.Euler(75f, 0f, 0f);

            CreatePrimitive("RacketShaft", PrimitiveType.Cylinder, new Vector3(0f, 0.24f, 0.36f), new Vector3(0.018f, 0.24f, 0.018f), palette.RacketFrame, racketPivot.transform, removeCollider: true);
            CreatePrimitive("RacketHeadFrame", PrimitiveType.Cylinder, new Vector3(0f, 0.56f, 0.36f), new Vector3(0.24f, 0.006f, 0.28f), palette.RacketFrame, racketPivot.transform, removeCollider: true)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            CreatePrimitive("RacketStrings", PrimitiveType.Cube, new Vector3(0f, 0.56f, 0.36f), new Vector3(0.19f, 0.23f, 0.016f), palette.RacketStrings, racketPivot.transform, removeCollider: true);

            GameObject serveAnchor = new GameObject("ServeAnchor");
            serveAnchor.transform.SetParent(root.transform, false);
            serveAnchor.transform.localPosition = new Vector3(0.28f, 1.05f, 0.52f);

            RacketController racket = root.AddComponent<RacketController>();
            racket.Configure(racketPivot.transform, serveAnchor.transform);

            if (isPlayer)
            {
                root.AddComponent<PlayerController>();
            }
            else
            {
                root.AddComponent<AIOpponentController>();
            }

            string prefabPath = $"{PrefabsFolder}/{objName}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static void BuildEventSystem()
        {
            GameObject eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            InputSystemUIInputModule uiModule = eventSystemGo.AddComponent<InputSystemUIInputModule>();
            ConfigureUIInputModuleActions(uiModule);
        }

        private static void ConfigureUIInputModuleActions(InputSystemUIInputModule uiModule)
        {
            if (uiModule == null)
            {
                return;
            }

            const string inputActionsPath = "Assets/InputSystem_Actions.inputactions";
            InputActionAsset asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(inputActionsPath);
            if (asset != null)
            {
                Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(inputActionsPath);
                InputActionReference FindRef(string actionName)
                {
                    foreach (Object obj in subAssets)
                    {
                        if (obj is InputActionReference r && r.action != null &&
                            string.Equals(r.action.name, actionName, System.StringComparison.OrdinalIgnoreCase))
                        {
                            return r;
                        }
                    }
                    return null;
                }

                uiModule.actionsAsset = asset;
                uiModule.point = FindRef("Point");
                uiModule.leftClick = FindRef("Click");
                uiModule.rightClick = FindRef("RightClick");
                uiModule.middleClick = FindRef("MiddleClick");
                uiModule.scrollWheel = FindRef("ScrollWheel");
                uiModule.move = FindRef("Navigate");
                uiModule.submit = FindRef("Submit");
                uiModule.cancel = FindRef("Cancel");
                uiModule.trackedDevicePosition = FindRef("TrackedDevicePosition");
                uiModule.trackedDeviceOrientation = FindRef("TrackedDeviceOrientation");
                return;
            }

            uiModule.AssignDefaultActions();
        }

        private static GameObject BuildWindDirectionArrow(MaterialPalette palette, Transform parent)
        {
            GameObject arrowRoot = new GameObject("WindDirectionIndicator");
            arrowRoot.transform.SetParent(parent, false);
            arrowRoot.transform.position = new Vector3(-3.65f, 1.95f, 0f);

            GameObject shaft = CreatePrimitive("ArrowShaft", PrimitiveType.Cube, new Vector3(0f, 0f, 0f), new Vector3(0.06f, 0.06f, 0.55f), palette.AimMarker, arrowRoot.transform, removeCollider: true);
            GameObject tip = CreatePrimitive("ArrowTip", PrimitiveType.Cube, new Vector3(0f, 0f, 0.30f), new Vector3(0.18f, 0.08f, 0.18f), palette.LandingMarker, arrowRoot.transform, removeCollider: true);
            tip.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            return arrowRoot;
        }

        private static GameObject BuildGameHUD(BadmintonGameManager gameManager, WeatherManager weatherManager)
        {
            Font uiFont = GetUIFont();

            GameObject canvasGo = new GameObject("BadmintonHUD");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();
            BadmintonHUD hud = canvasGo.AddComponent<BadmintonHUD>();

            // Top-Center Scoreboard Panel
            GameObject scorePanel = CreateUIPanel("ScorePanel", canvasGo.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(560f, 96f), new Color(0.08f, 0.11f, 0.15f, 0.80f));
            Text scoreText = CreateUIText("ScoreText", scorePanel.transform, uiFont, "玩家  0  :  0  AI（21 分制）", 30, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, new Vector2(0f, 18f), new Vector2(540f, 44f));
            Text serveText = CreateUIText("ServeStatusText", scorePanel.transform, uiFont, "玩家發球 · 右發球區 (偶數)", 20, FontStyle.Normal, new Color(0.75f, 0.92f, 1f), TextAnchor.MiddleCenter, new Vector2(0f, -22f), new Vector2(540f, 34f));

            // Top-Right Real-time Weather Panel (Simulated / CWA API)
            GameObject weatherPanel = CreateUIPanel("WeatherReservedPanel", canvasGo.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -20f), new Vector2(390f, 200f), new Color(0.08f, 0.13f, 0.18f, 0.82f));
            Text weatherText = CreateUIText("WeatherInfoText", weatherPanel.transform, uiFont, "即時氣象資訊載入中...", 17, FontStyle.Normal, new Color(0.88f, 0.95f, 0.98f), TextAnchor.UpperLeft, new Vector2(0f, 18f), new Vector2(358f, 134f));
            Button weatherCycleBtn = CreateUIButton("WeatherCycleButton", weatherPanel.transform, uiFont, "切換模擬氣象 (F1)", new Vector2(0f, -72f), new Vector2(240f, 36f), new Color(0.18f, 0.44f, 0.58f));
            Text btnLabel = weatherCycleBtn.GetComponentInChildren<Text>();
            if (btnLabel != null)
            {
                btnLabel.fontSize = 16;
            }

            // Center Callout
            Text calloutText = CreateUIText("CalloutText", canvasGo.transform, uiFont, "", 38, FontStyle.Bold, new Color(1f, 0.92f, 0.35f), TextAnchor.MiddleCenter, new Vector2(0f, 110f), new Vector2(900f, 70f));
            calloutText.gameObject.SetActive(false);

            // Bottom Controls Hint
            GameObject hintPanel = CreateUIPanel("ControlsHintPanel", canvasGo.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(1260f, 46f), new Color(0.05f, 0.08f, 0.10f, 0.72f));
            Text hintText = CreateUIText("ControlsHintText", hintPanel.transform, uiFont, "", 19, FontStyle.Normal, new Color(0.92f, 0.94f, 0.96f), TextAnchor.MiddleCenter, Vector2.zero, new Vector2(1220f, 40f));

            // Start Overlay
            GameObject startOverlay = CreateUIPanel("StartPanel", canvasGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(700f, 410f), new Color(0.07f, 0.10f, 0.14f, 0.92f));
            CreateUIText("TitleText", startOverlay.transform, uiFont, "3D 戶外羽球（氣象物理整合版）", 36, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, new Vector2(0f, 130f), new Vector2(660f, 60f));
            CreateUIText("DescText", startOverlay.transform, uiFont,
                "• WASD / 方向鍵：場地移動（可邊移動邊按 Shift 殺球）\n" +
                "• 滑鼠游標：瞄準對手場地落點與殺球方向\n" +
                "• 滑鼠左鍵 / 空白鍵：發球 / 普通擊球（高遠球、平球）\n" +
                "• 滑鼠右鍵：輕放短球（網前小球）\n" +
                "• Shift：獨立殺球（羽球進入適合高度與範圍時提示）\n" +
                "• F1 / 右上按鈕：切換晴天微風 / 陰天毛毛雨（不重置比賽）",
                19, FontStyle.Normal, new Color(0.86f, 0.90f, 0.94f), TextAnchor.MiddleLeft, new Vector2(0f, 10f), new Vector2(600f, 185f));
            Button startBtn = CreateUIButton("StartButton", startOverlay.transform, uiFont, "開始比賽 (Start Match)", new Vector2(0f, -135f), new Vector2(300f, 62f), new Color(0.14f, 0.62f, 0.38f));

            // Game Over Overlay
            GameObject gameOverOverlay = CreateUIPanel("GameOverPanel", canvasGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 320f), new Color(0.07f, 0.10f, 0.14f, 0.92f));
            Text overTitle = CreateUIText("GameOverTitle", gameOverOverlay.transform, uiFont, "比賽結束", 38, FontStyle.Bold, new Color(1f, 0.92f, 0.38f), TextAnchor.MiddleCenter, new Vector2(0f, 85f), new Vector2(540f, 60f));
            Text overDetail = CreateUIText("GameOverDetail", gameOverOverlay.transform, uiFont, "最終比數", 26, FontStyle.Normal, Color.white, TextAnchor.MiddleCenter, new Vector2(0f, 15f), new Vector2(540f, 50f));
            Button restartBtn = CreateUIButton("RestartButton", gameOverOverlay.transform, uiFont, "重新開始 (Restart)", new Vector2(0f, -85f), new Vector2(280f, 60f), new Color(0.18f, 0.50f, 0.85f));
            gameOverOverlay.SetActive(false);

            hud.Configure(gameManager, weatherManager, scoreText, serveText, calloutText, weatherText, weatherCycleBtn, hintText, startOverlay, startBtn, gameOverOverlay, overTitle, overDetail, restartBtn);

            UnityEventTools.AddPersistentListener(startBtn.onClick, hud.HandleStartClicked);
            UnityEventTools.AddPersistentListener(restartBtn.onClick, hud.HandleRestartClicked);
            UnityEventTools.AddPersistentListener(weatherCycleBtn.onClick, hud.HandleWeatherCycleClicked);
            return canvasGo;
        }

        private static Font GetUIFont()
        {
            Font osFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "PingFang TC", "Noto Sans CJK TC", "Arial" }, 24);
            if (osFont != null)
            {
                return osFont;
            }
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static GameObject CreatePrimitive(string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Material mat, Transform parent, bool removeCollider)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            if (removeCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null)
                {
                    Object.DestroyImmediate(col);
                }
            }
            Renderer rend = go.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
            }
            return go;
        }

        private static void CreateCourtLine(string name, Vector3 localPos, Vector3 localScale, Material mat, Transform parent)
        {
            CreatePrimitive(name, PrimitiveType.Cube, localPos, localScale, mat, parent, removeCollider: true);
        }

        private static GameObject CreateFlatMarker(string name, Vector3 scale, Material mat, Transform parent)
        {
            return CreatePrimitive(name, PrimitiveType.Cylinder, new Vector3(0f, 0.02f, 2f), scale, mat, parent, removeCollider: true);
        }

        private static GameObject CreateUIPanel(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size, Color bgColor)
        {
            GameObject panel = new GameObject(name);
            panel.transform.SetParent(parent, false);
            RectTransform rt = panel.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = anchorMin;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Image img = panel.AddComponent<Image>();
            img.color = bgColor;
            return panel;
        }

        private static Text CreateUIText(string name, Transform parent, Font font, string content, int fontSize, FontStyle style, Color color, TextAnchor alignment, Vector2 anchoredPos, Vector2 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Text txt = go.AddComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = alignment;
            txt.supportRichText = true;
            txt.raycastTarget = false;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }

        private static Button CreateUIButton(string name, Transform parent, Font font, string label, Vector2 anchoredPos, Vector2 size, Color bgColor)
        {
            GameObject btnGo = new GameObject(name);
            btnGo.transform.SetParent(parent, false);
            RectTransform rt = btnGo.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Image img = btnGo.AddComponent<Image>();
            img.color = bgColor;

            Button btn = btnGo.AddComponent<Button>();
            btn.targetGraphic = img;

            CreateUIText("Label", btnGo.transform, font, label, 24, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, Vector2.zero, size);
            return btn;
        }
    }
}
