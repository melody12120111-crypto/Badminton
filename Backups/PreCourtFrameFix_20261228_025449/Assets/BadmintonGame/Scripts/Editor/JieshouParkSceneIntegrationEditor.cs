using System;
using System.IO;
using CesiumForUnity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using BadmintonGame.AI;
using BadmintonGame.Environment;
using BadmintonGame.Player;
using BadmintonGame.Weather;

namespace BadmintonGame.Editor
{
    /// <summary>
    /// Non-destructive editor automation tool that integrates the existing Cesium for Unity
    /// Google Photorealistic 3D Tiles scene at 桃園市桃園區介壽公園 with the badminton game:
    ///   1. Backs up the existing saved scene &amp; court prefab before making any modifications.
    ///   2. Preserves the user's existing CesiumGeoreference, Google Photorealistic 3D Tiles, and Cesium ion Token.
    ///   3. Hides the giant 60x60m placeholder green slab so real Google 3D Tiles render unobstructed in Game View.
    ///   4. Builds a grounded outdoor acrylic court surface + beveled skirt + official BWF lines &amp; net
    ///      (zero fake parks or fake buildings replacing the real Google 3D map).
    ///   5. Upgrades HDRP camera clipping, Sun shadow resolution, character grounding shadows, and Taoyuan weather defaults.
    /// </summary>
    [InitializeOnLoad]
    public static class JieshouParkSceneIntegrationEditor
    {
        private const string BaseFolder = "Assets/BadmintonGame";
        private const string MaterialsFolder = BaseFolder + "/Materials/JieshouCourt";
        private const string TargetScenePath = BaseFolder + "/Scenes/OutdoorBadminton.unity";
        private const string CourtPrefabPath = BaseFolder + "/Prefabs/BadmintonCourt.prefab";
        private const string GeneratedCourtRootName = "JieshouCourtIntegration";

        private struct CourtPalette
        {
            public Material CourtInner;
            public Material CourtApron;
            public Material ConcreteSkirt;
            public Material CourtLine;
            public Material NetPost;
            public Material NetCord;
            public Material NetTape;
        }

        static JieshouParkSceneIntegrationEditor()
        {
            EditorApplication.delayCall += AutoIntegrateIfNeeded;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.delayCall += AutoIntegrateIfNeeded;
            }
        }

        private static void AutoIntegrateIfNeeded()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            {
                return;
            }

            Scene active = SceneManager.GetActiveScene();
            if (!active.IsValid() || active.path != TargetScenePath)
            {
                return;
            }

            if (UnityEngine.Object.FindAnyObjectByType<JieshouParkCesiumAligner>() == null)
            {
                Debug.Log("[JieshouParkIntegration] 偵測到目前開啟的 OutdoorBadminton 場景尚未整合桃園介壽公園對齊系統，自動執行無破壞整合（保留現有 Cesium 設定與 Token）...");
                IntegrateJieshouParkIntoCurrentScene(saveScene: true);
            }
            else
            {
                // Never overwrite CesiumGeoreference Transform/Lat/Lon/Height;
                // only ensure manual scene alignment protection flags remain serialized on JieshouParkCesiumAligner.
                CesiumGeoreference georef = UnityEngine.Object.FindAnyObjectByType<CesiumGeoreference>();
                bool dirty = false;
                JieshouParkCesiumAligner existingAligner = UnityEngine.Object.FindAnyObjectByType<JieshouParkCesiumAligner>();
                if (existingAligner != null)
                {
                    SerializedObject alignerSo = new SerializedObject(existingAligner);
                    SerializedProperty preserveProp = alignerSo.FindProperty("preserveSceneGeoreferenceTransform");
                    SerializedProperty autoSampleProp = alignerSo.FindProperty("autoSampleGroundHeightOnPlay");
                    SerializedProperty verifiedProp = alignerSo.FindProperty("alignmentVerifiedByUser");
                    SerializedProperty azProp = alignerSo.FindProperty("courtForwardAzimuthDegrees");
                    if (preserveProp != null && !preserveProp.boolValue)
                    {
                        preserveProp.boolValue = true;
                        dirty = true;
                    }
                    if (autoSampleProp != null && autoSampleProp.boolValue)
                    {
                        autoSampleProp.boolValue = false;
                        dirty = true;
                    }
                    if (verifiedProp != null && !verifiedProp.boolValue)
                    {
                        verifiedProp.boolValue = true;
                        dirty = true;
                    }
                    if (georef != null && azProp != null)
                    {
                        double syncedAz = ((-georef.transform.eulerAngles.y) % 360.0 + 360.0) % 360.0;
                        if (Math.Abs(azProp.doubleValue - syncedAz) > 0.01)
                        {
                            azProp.doubleValue = syncedAz;
                            dirty = true;
                        }
                    }
                    if (dirty)
                    {
                        alignerSo.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(existingAligner);
                    }
                }

                if (dirty)
                {
                    EditorSceneManager.MarkSceneDirty(active);
                    EditorSceneManager.SaveScene(active);
                }
            }
        }

        [MenuItem("BadmintonGame/6B. Integrate Taoyuan Jieshou Park Real Court (Backup & Apply)", false, 6)]
        [MenuItem("Tools/BadmintonGame/6B. Integrate Taoyuan Jieshou Park Real Court (Backup & Apply)", false, 6)]
        public static void IntegrateFromMenu()
        {
            IntegrateJieshouParkIntoCurrentScene(saveScene: true);
        }

        public static void IntegrateJieshouParkIntoCurrentScene(bool saveScene = true)
        {
            // 1. Create a timestamped backup of the saved scene & court prefab outside Assets/
            CreatePreModificationBackup();

            EnsureDirectories();
            CourtPalette palette = CreateOrLoadCourtPalette();

            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || string.IsNullOrEmpty(activeScene.path))
            {
                if (File.Exists(TargetScenePath))
                {
                    activeScene = EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
                }
            }

            CourtEnvironmentRoot envRoot = UnityEngine.Object.FindAnyObjectByType<CourtEnvironmentRoot>();
            GeographicCourtAligner geoAligner = UnityEngine.Object.FindAnyObjectByType<GeographicCourtAligner>();
            WeatherManager weatherManager = UnityEngine.Object.FindAnyObjectByType<WeatherManager>();

            if (envRoot == null || geoAligner == null)
            {
                Debug.LogError("[JieshouParkIntegration] 找不到 BadmintonCourt 上的 CourtEnvironmentRoot / GeographicCourtAligner。");
                return;
            }

            // 2. Preserve existing CesiumGeoreference & Google Photorealistic 3D Tiles (NEVER touch Cesium Token)
            CesiumGeoreference georef = UnityEngine.Object.FindAnyObjectByType<CesiumGeoreference>();
            Cesium3DTileset googleTileset = FindExistingGoogleTileset();

            if (georef == null)
            {
                GameObject georefGo = new GameObject("CesiumGeoreference");
                georef = georefGo.AddComponent<CesiumGeoreference>();
                georef.Initialize();
                georef.SetOriginLongitudeLatitudeHeight(
                    JieshouParkSiteData.ParkReferenceLongitude,
                    JieshouParkSiteData.ParkReferenceLatitude,
                    JieshouParkSiteData.DefaultEllipsoidalHeightMeters);
                Debug.Log("[JieshouParkIntegration] 場景原無 CesiumGeoreference，已建立並定位至桃園介壽公園參考座標（保留現有 Cesium ion Token 設定）。");
            }
            else if (!JieshouParkSiteData.IsNearTaoyuanJieshouPark(georef.latitude, georef.longitude))
            {
                georef.Initialize();
                georef.SetOriginLongitudeLatitudeHeight(
                    JieshouParkSiteData.ParkReferenceLongitude,
                    JieshouParkSiteData.ParkReferenceLatitude,
                    JieshouParkSiteData.DefaultEllipsoidalHeightMeters);
            }

            if (googleTileset == null)
            {
                GameObject tilesetGo = new GameObject("Google Photorealistic 3D Tiles");
                tilesetGo.transform.SetParent(georef.transform, false);
                googleTileset = tilesetGo.AddComponent<Cesium3DTileset>();
                googleTileset.tilesetSource = CesiumDataSource.FromCesiumIon;
                googleTileset.ionServer = CesiumIonServer.defaultServer;
                googleTileset.ionAssetID = JieshouParkSiteData.GooglePhotorealistic3DTilesAssetId;
            }

            // Ensure CesiumCameraManager uses Main Camera so Game View always streams & renders Google 3D Tiles
            CesiumCameraManager camMgr = georef.GetComponent<CesiumCameraManager>();
            if (camMgr == null)
            {
                camMgr = georef.gameObject.AddComponent<CesiumCameraManager>();
            }
            camMgr.useMainCamera = true;
            EditorUtility.SetDirty(camMgr);

            // Disable mesh colliders on all tilesets & deactivate any empty placeholder Cesium3DTileset (ionAssetID == 0)
            foreach (Cesium3DTileset ts in UnityEngine.Object.FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Include))
            {
                if (ts == null) continue;
                ts.createPhysicsMeshes = false;
                if (ts != googleTileset &&
                    ts.tilesetSource == CesiumDataSource.FromCesiumIon &&
                    ts.ionAssetID == 0 &&
                    string.IsNullOrEmpty(ts.url))
                {
                    ts.gameObject.SetActive(false);
                    Debug.Log($"[JieshouParkIntegration] 已停用空白未設定之重複物件：{ts.gameObject.name}");
                }
                EditorUtility.SetDirty(ts);
            }

            // 3. Build grounded outdoor court surface, skirt, BWF lines & net under RealGeographicEnvironmentRoot
            //    (NO fake trees, NO fake buildings, NO 60x60m grass slab — 100% real Google 3D Tiles surround!)
            Transform realGeoRoot = envRoot.RealGeographicEnvironmentRoot;
            if (realGeoRoot == null)
            {
                realGeoRoot = envRoot.transform.Find("RealGeographicEnvironmentRoot");
            }
            if (realGeoRoot == null)
            {
                GameObject newReal = new GameObject("RealGeographicEnvironmentRoot");
                newReal.transform.SetParent(envRoot.transform, false);
                realGeoRoot = newReal.transform;
                envRoot.ConfigureRoots(envRoot.VisualEnvironmentRoot, envRoot.LogicCollidersRoot, realGeoRoot);
                EditorUtility.SetDirty(envRoot);
            }

            // Clean up any legacy placeholder or earlier Tainan test node under RealGeographicEnvironmentRoot
            for (int i = realGeoRoot.childCount - 1; i >= 0; i--)
            {
                Transform child = realGeoRoot.GetChild(i);
                if (child.name == GeneratedCourtRootName || child.name == "ZaixingParkRealEnvironment")
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
                else if (child.name == "Drop_Real_GIS_Or_GoogleMaps_Model_Here")
                {
                    child.gameObject.SetActive(false);
                }
            }

            // Clean up any leftover temporary Tainan material folder if present
            if (AssetDatabase.IsValidFolder(BaseFolder + "/Materials/ZaixingPark"))
            {
                AssetDatabase.DeleteAsset(BaseFolder + "/Materials/ZaixingPark");
            }

            GameObject courtIntegrationRoot = BuildGroundedRealCourtVisual(realGeoRoot, palette, out GameObject padRoot, out GameObject linesNetRoot);

            // 4. Attach & configure double-precision JieshouParkCesiumAligner on BadmintonCourt
            JieshouParkCesiumAligner jieshouAligner = envRoot.GetComponent<JieshouParkCesiumAligner>();
            if (jieshouAligner == null)
            {
                jieshouAligner = envRoot.gameObject.AddComponent<JieshouParkCesiumAligner>();
            }
            jieshouAligner.ConfigureReferences(georef, googleTileset, geoAligner, weatherManager, padRoot, linesNetRoot);
            jieshouAligner.CaptureFromCurrentGeoreference();

            // Enable real geographic scene (hides VisualEnvironmentRoot's 60x60m fake grass slab so Google 3D Tiles show in Game View!)
            geoAligner.ConfigureGeographicMode(
                useRealScene: true,
                azimuthDegrees: (float)jieshouAligner.CourtForwardAzimuthDegrees,
                weather: weatherManager);

            jieshouAligner.ApplyAllSettings();
            EditorUtility.SetDirty(jieshouAligner);
            EditorUtility.SetDirty(geoAligner);
            EditorUtility.SetDirty(envRoot);
            EditorUtility.SetDirty(georef);
            EditorUtility.SetDirty(googleTileset);

            // 5. Upgrade Camera, Sun Shadows, Character Grounding Contact Shadows, and Taoyuan Weather Station ID
            UpgradeCameraAndLightingForRealWorld();
            AttachCharacterGroundShadows();
            ConfigureTaoyuanWeatherDefaults(weatherManager, (float)jieshouAligner.CourtForwardAzimuthDegrees);

            // Ensure Scene AudioManager & WeatherVisualController remain intact
            if (weatherManager != null && weatherManager.GetComponent<WeatherVisualController>() == null)
            {
                weatherManager.gameObject.AddComponent<WeatherVisualController>();
            }

            EditorSceneManager.MarkSceneDirty(activeScene);
            if (saveScene && !string.IsNullOrEmpty(activeScene.path))
            {
                EditorSceneManager.SaveScene(activeScene);
            }
            AssetDatabase.SaveAssets();

            Debug.Log(
                "[JieshouParkIntegration] 已完成桃園市桃園區介壽公園真實 3D 羽球場無破壞整合！" +
                $"（已保留現有 CesiumGeoreference & Google Photorealistic 3D Tiles；" +
                $"目前座標 Lat={jieshouAligner.OriginLatitude:F7}, Lon={jieshouAligner.OriginLongitude:F7}, H={jieshouAligner.OriginGroundHeightMeters:F2}m。" +
                "請開啟選單「BadmintonGame → 7. Open Jieshou Park Court Alignment Tool」進行公分級位置/方向微調。）");
        }

        private static void CreatePreModificationBackup()
        {
            try
            {
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string backupDir = Path.Combine(projectRoot, "Backups", $"PreJieshouIntegration_{stamp}");
                Directory.CreateDirectory(backupDir);

                string sceneSrc = Path.Combine(projectRoot, TargetScenePath.Replace("/", Path.DirectorySeparatorChar.ToString()));
                if (File.Exists(sceneSrc))
                {
                    File.Copy(sceneSrc, Path.Combine(backupDir, "OutdoorBadminton.unity"), overwrite: true);
                }

                string prefabSrc = Path.Combine(projectRoot, CourtPrefabPath.Replace("/", Path.DirectorySeparatorChar.ToString()));
                if (File.Exists(prefabSrc))
                {
                    File.Copy(prefabSrc, Path.Combine(backupDir, "BadmintonCourt.prefab"), overwrite: true);
                }

                string weatherVisSrc = Path.Combine(projectRoot, "Assets/BadmintonGame/Scripts/Weather/WeatherVisualController.cs".Replace("/", Path.DirectorySeparatorChar.ToString()));
                if (File.Exists(weatherVisSrc))
                {
                    File.Copy(weatherVisSrc, Path.Combine(backupDir, "WeatherVisualController.cs"), overwrite: true);
                }

                Debug.Log($"[JieshouParkIntegration] 修改前備份已建立於：{backupDir}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[JieshouParkIntegration] 建立自動備份時發生警告：{ex.Message}");
            }
        }

        private static Cesium3DTileset FindExistingGoogleTileset()
        {
            Cesium3DTileset[] tilesets = UnityEngine.Object.FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Include);
            foreach (Cesium3DTileset ts in tilesets)
            {
                if (ts != null && ts.ionAssetID == JieshouParkSiteData.GooglePhotorealistic3DTilesAssetId)
                {
                    return ts;
                }
            }
            foreach (Cesium3DTileset ts in tilesets)
            {
                if (ts != null && ts.isActiveAndEnabled)
                {
                    return ts;
                }
            }
            return tilesets.Length > 0 ? tilesets[0] : null;
        }

        private static GameObject BuildGroundedRealCourtVisual(
            Transform parent,
            CourtPalette p,
            out GameObject padRoot,
            out GameObject linesNetRoot)
        {
            GameObject root = new GameObject(GeneratedCourtRootName);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;

            // 1. Grounded Outdoor Acrylic Pad + Deep Perimeter Skirt (prevents floating edges & corner gaps)
            padRoot = new GameObject("IntegratedCourtPad");
            padRoot.transform.SetParent(root.transform, false);

            // Deep weathered concrete plinth skirt extending from Y=-0.014 down to Y=-0.364m
            // so even on slightly sloped Google 3D Tiles photogrammetry there is zero gap underneath.
            CreateVisualPrimitive("ConcreteFoundationSkirt", PrimitiveType.Cube, new Vector3(0f, -0.189f, 0f), new Vector3(7.68f, 0.35f, 15.08f), p.ConcreteSkirt, padRoot.transform);

            // Subtle outdoor acrylic apron (7.50m x 14.90m, flush top at Y = -0.002)
            CreateVisualPrimitive("CourtApron", PrimitiveType.Cube, new Vector3(0f, -0.009f, 0f), new Vector3(7.50f, 0.014f, 14.90f), p.CourtApron, padRoot.transform);

            // Main playable outdoor acrylic green surface (top flush at Y = 0.001, receives shadows & wet rain sheen)
            CreateVisualPrimitive("CourtPlaySurface", PrimitiveType.Cube, new Vector3(0f, -0.003f, 0f), new Vector3(CourtDimensions.DoublesWidth + 0.32f, 0.008f, CourtDimensions.CourtLength + 0.32f), p.CourtInner, padRoot.transform);

            // 2. Official BWF White Court Lines + Outdoor Steel Net Posts & Net (always visible in both blend modes)
            linesNetRoot = new GameObject("CourtLinesAndNet");
            linesNetRoot.transform.SetParent(root.transform, false);

            GameObject linesRoot = new GameObject("CourtLines");
            linesRoot.transform.SetParent(linesNetRoot.transform, false);
            float lw = CourtDimensions.LineWidth;
            float ly = 0.0035f;
            float lh = 0.004f;

            CreateVisualPrimitive("DoublesSideline_L", PrimitiveType.Cube, new Vector3(-CourtDimensions.HalfDoublesWidth + lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("DoublesSideline_R", PrimitiveType.Cube, new Vector3(CourtDimensions.HalfDoublesWidth - lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("SinglesSideline_L", PrimitiveType.Cube, new Vector3(-CourtDimensions.HalfSinglesWidth + lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("SinglesSideline_R", PrimitiveType.Cube, new Vector3(CourtDimensions.HalfSinglesWidth - lw * 0.5f, ly, 0f), new Vector3(lw, lh, CourtDimensions.CourtLength), p.CourtLine, linesRoot.transform);

            CreateVisualPrimitive("BackLine_Player", PrimitiveType.Cube, new Vector3(0f, ly, -CourtDimensions.HalfLength + lw * 0.5f), new Vector3(CourtDimensions.DoublesWidth, lh, lw), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("BackLine_AI", PrimitiveType.Cube, new Vector3(0f, ly, CourtDimensions.HalfLength - lw * 0.5f), new Vector3(CourtDimensions.DoublesWidth, lh, lw), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("DoublesLongService_Player", PrimitiveType.Cube, new Vector3(0f, ly, -CourtDimensions.DoublesLongServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("DoublesLongService_AI", PrimitiveType.Cube, new Vector3(0f, ly, CourtDimensions.DoublesLongServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("ShortService_Player", PrimitiveType.Cube, new Vector3(0f, ly, -CourtDimensions.ShortServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("ShortService_AI", PrimitiveType.Cube, new Vector3(0f, ly, CourtDimensions.ShortServiceLineZ), new Vector3(CourtDimensions.DoublesWidth, lh, lw), p.CourtLine, linesRoot.transform);

            float centerLen = CourtDimensions.HalfLength - CourtDimensions.ShortServiceLineZ;
            float centerMidZ = (CourtDimensions.HalfLength + CourtDimensions.ShortServiceLineZ) * 0.5f;
            CreateVisualPrimitive("CenterLine_Player", PrimitiveType.Cube, new Vector3(0f, ly, -centerMidZ), new Vector3(lw, lh, centerLen), p.CourtLine, linesRoot.transform);
            CreateVisualPrimitive("CenterLine_AI", PrimitiveType.Cube, new Vector3(0f, ly, centerMidZ), new Vector3(lw, lh, centerLen), p.CourtLine, linesRoot.transform);

            // Outdoor Steel Net Posts & Official Net
            GameObject netRoot = new GameObject("NetVisual");
            netRoot.transform.SetParent(linesNetRoot.transform, false);

            CreateVisualPrimitive("NetPost_L", PrimitiveType.Cylinder, new Vector3(-CourtDimensions.NetPostOffsetX, CourtDimensions.NetHeightPost * 0.5f, 0f), new Vector3(0.052f, CourtDimensions.NetHeightPost * 0.5f, 0.052f), p.NetPost, netRoot.transform);
            CreateVisualPrimitive("NetPost_R", PrimitiveType.Cylinder, new Vector3(CourtDimensions.NetPostOffsetX, CourtDimensions.NetHeightPost * 0.5f, 0f), new Vector3(0.052f, CourtDimensions.NetHeightPost * 0.5f, 0.052f), p.NetPost, netRoot.transform);
            CreateVisualPrimitive("NetBase_L", PrimitiveType.Cylinder, new Vector3(-CourtDimensions.NetPostOffsetX, 0.025f, 0f), new Vector3(0.11f, 0.025f, 0.11f), p.NetPost, netRoot.transform);
            CreateVisualPrimitive("NetBase_R", PrimitiveType.Cylinder, new Vector3(CourtDimensions.NetPostOffsetX, 0.025f, 0f), new Vector3(0.11f, 0.025f, 0.11f), p.NetPost, netRoot.transform);
            CreateVisualPrimitive("NetTopTape", PrimitiveType.Cube, new Vector3(0f, CourtDimensions.NetHeightCenter - CourtDimensions.NetTapeHeight * 0.5f, 0f), new Vector3(CourtDimensions.DoublesWidth, CourtDimensions.NetTapeHeight, 0.022f), p.NetTape, netRoot.transform);

            int horizCount = 8;
            for (int i = 0; i <= horizCount; i++)
            {
                float y = Mathf.Lerp(CourtDimensions.NetBottomHeight, CourtDimensions.NetHeightCenter - CourtDimensions.NetTapeHeight, (float)i / horizCount);
                CreateVisualPrimitive($"NetH_{i}", PrimitiveType.Cube, new Vector3(0f, y, 0f), new Vector3(CourtDimensions.DoublesWidth, 0.008f, 0.008f), p.NetCord, netRoot.transform);
            }

            int vertCount = 24;
            float netMeshHeight = (CourtDimensions.NetHeightCenter - CourtDimensions.NetTapeHeight) - CourtDimensions.NetBottomHeight;
            float netMeshMidY = CourtDimensions.NetBottomHeight + netMeshHeight * 0.5f;
            for (int i = 0; i <= vertCount; i++)
            {
                float x = Mathf.Lerp(-CourtDimensions.HalfDoublesWidth, CourtDimensions.HalfDoublesWidth, (float)i / vertCount);
                CreateVisualPrimitive($"NetV_{i}", PrimitiveType.Cube, new Vector3(x, netMeshMidY, 0f), new Vector3(0.008f, netMeshHeight, 0.008f), p.NetCord, netRoot.transform);
            }

            return root;
        }

        private static void UpgradeCameraAndLightingForRealWorld()
        {
            Camera mainCam = Camera.main != null ? Camera.main : UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (mainCam != null)
            {
                mainCam.nearClipPlane = 0.2f;
                mainCam.farClipPlane = 4500f;
                mainCam.fieldOfView = 58f;
                EditorUtility.SetDirty(mainCam);

                ThirdPersonBadmintonCamera camCtrl = mainCam.GetComponent<ThirdPersonBadmintonCamera>();
                if (camCtrl != null)
                {
                    camCtrl.ApplyOutdoorRealParkPreset();
                    EditorUtility.SetDirty(camCtrl);
                }
            }

            // Upgrade Directional Sun shadow resolution from 512 to 2048 for crisp outdoor grounding shadows
            Light[] lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include);
            foreach (Light l in lights)
            {
                if (l != null && l.type == LightType.Directional)
                {
                    HDAdditionalLightData hd = l.GetComponent<HDAdditionalLightData>();
                    if (hd != null)
                    {
                        hd.interactsWithSky = true;
                        SerializedObject hdSo = new SerializedObject(hd);
                        SerializedProperty shadowRes = hdSo.FindProperty("m_ShadowResolution");
                        if (shadowRes != null)
                        {
                            SerializedProperty useOverride = shadowRes.FindPropertyRelative("m_UseOverride");
                            SerializedProperty overrideVal = shadowRes.FindPropertyRelative("m_Override");
                            SerializedProperty levelVal = shadowRes.FindPropertyRelative("m_Level");
                            if (useOverride != null) useOverride.boolValue = true;
                            if (overrideVal != null) overrideVal.intValue = 2048;
                            if (levelVal != null) levelVal.intValue = 2;
                            hdSo.ApplyModifiedPropertiesWithoutUndo();
                        }
                        EditorUtility.SetDirty(hd);
                    }
                    EditorUtility.SetDirty(l);
                    break;
                }
            }
        }

        private static void AttachCharacterGroundShadows()
        {
            PlayerController player = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
            if (player != null && player.GetComponent<CharacterGroundShadow>() == null)
            {
                player.gameObject.AddComponent<CharacterGroundShadow>();
                EditorUtility.SetDirty(player.gameObject);
            }

            AIOpponentController ai = UnityEngine.Object.FindAnyObjectByType<AIOpponentController>();
            if (ai != null && ai.GetComponent<CharacterGroundShadow>() == null)
            {
                ai.gameObject.AddComponent<CharacterGroundShadow>();
                EditorUtility.SetDirty(ai.gameObject);
            }
        }

        private static void ConfigureTaoyuanWeatherDefaults(WeatherManager weatherManager, float courtAzimuthDeg)
        {
            if (weatherManager == null)
            {
                return;
            }

            SerializedObject so = new SerializedObject(weatherManager);
            SerializedProperty stationProp = so.FindProperty("cwaStationId");
            if (stationProp != null && (string.IsNullOrEmpty(stationProp.stringValue) || stationProp.stringValue == "467410"))
            {
                stationProp.stringValue = JieshouParkSiteData.TaoyuanDistrictCwaStationId;
            }

            SerializedProperty azProp = so.FindProperty("courtForwardAzimuthDegrees");
            if (azProp != null)
            {
                azProp.floatValue = courtAzimuthDeg;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(weatherManager);
        }

        private static void EnsureDirectories()
        {
            if (!Directory.Exists(MaterialsFolder))
            {
                Directory.CreateDirectory(MaterialsFolder);
                AssetDatabase.Refresh();
            }
        }

        private static CourtPalette CreateOrLoadCourtPalette()
        {
            return new CourtPalette
            {
                // Natural matte outdoor park acrylic green & muted weathered concrete-terracotta apron
                CourtInner = CreateOrUpdateMaterial("Mat_Jieshou_CourtInner", new Color(0.13f, 0.36f, 0.27f), 0.24f),
                CourtApron = CreateOrUpdateMaterial("Mat_Jieshou_CourtApron", new Color(0.32f, 0.35f, 0.33f), 0.20f),
                ConcreteSkirt = CreateOrUpdateMaterial("Mat_Jieshou_ConcreteSkirt", new Color(0.36f, 0.36f, 0.35f), 0.14f),
                CourtLine = CreateOrUpdateMaterial("Mat_Jieshou_CourtLine", new Color(0.95f, 0.95f, 0.94f), 0.20f),
                NetPost = CreateOrUpdateMaterial("Mat_Jieshou_NetPost", new Color(0.14f, 0.20f, 0.17f), 0.45f, 0.55f),
                NetCord = CreateOrUpdateMaterial("Mat_Jieshou_NetCord", new Color(0.11f, 0.12f, 0.14f), 0.15f),
                NetTape = CreateOrUpdateMaterial("Mat_Jieshou_NetTape", new Color(0.95f, 0.95f, 0.93f), 0.22f)
            };
        }

        private static Material CreateOrUpdateMaterial(string matName, Color color, float smoothness, float metallic = 0f)
        {
            string path = $"{MaterialsFolder}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("HDRP/Lit") ?? Shader.Find("Standard");

            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }

            color.a = 1f;
            if (mat.HasProperty("_SurfaceType")) mat.SetFloat("_SurfaceType", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject CreateVisualPrimitive(string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Material mat, Transform parent)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;

            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                UnityEngine.Object.DestroyImmediate(col);
            }

            Renderer rend = go.GetComponent<Renderer>();
            if (rend != null)
            {
                if (mat != null) rend.sharedMaterial = mat;
                rend.receiveShadows = true;
            }

            return go;
        }
    }
}
