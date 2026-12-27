using CesiumForUnity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using BadmintonGame.Environment;

namespace BadmintonGame.Editor
{
    /// <summary>
    /// Ensures Cesium for Unity Google Photorealistic 3D Tiles stream and render reliably
    /// in Edit Mode (Scene View &amp; Game View) after opening the project, compiling scripts,
    /// or returning from Play Mode — WITHOUT modifying CesiumGeoreference Transform, Lat/Lon/Height,
    /// or dirtying the user's manually aligned scene.
    /// </summary>
    [InitializeOnLoad]
    public static class CesiumEditModeVisibilityHelper
    {
        private const double PumpIntervalSeconds = 0.12;
        private const double PostTransitionPumpDurationSeconds = 12.0;

        private static double lastPumpTime;
        private static double forcePumpUntilTime;
        private static bool pendingPostEditModeCheck;
        private static double postEditModeCheckAtTime;
        private static float lastObservedProgress = -1f;

        static CesiumEditModeVisibilityHelper()
        {
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;

            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;

            EditorApplication.delayCall += () => ScheduleEditModeRefresh(recreateIfEmpty: false);
        }

        [MenuItem("BadmintonGame/7B. Refresh Cesium Map in Edit Mode", false, 8)]
        [MenuItem("Tools/BadmintonGame/7B. Refresh Cesium Map in Edit Mode", false, 8)]
        public static void ForceRefreshTilesInEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            EnsureCesiumEditModeConfig(recreateTilesetIfEmpty: true, forceRecreate: true);
            ScheduleEditModeRefresh(recreateIfEmpty: false);
            Debug.Log("[CesiumEditModeHelper] 已手動重新整理 Edit Mode Cesium 3D 地圖（未更動 CesiumGeoreference 座標）。");
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                ScheduleEditModeRefresh(recreateIfEmpty: true);
            }
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            ScheduleEditModeRefresh(recreateIfEmpty: true);
        }

        private static void ScheduleEditModeRefresh(bool recreateIfEmpty)
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            {
                return;
            }

            EnsureCesiumEditModeConfig(recreateTilesetIfEmpty: false, forceRecreate: false);
            EnableSceneViewRefreshForTiles();

            double now = EditorApplication.timeSinceStartup;
            forcePumpUntilTime = now + PostTransitionPumpDurationSeconds;
            lastPumpTime = 0.0;
            lastObservedProgress = -1f;

            if (recreateIfEmpty)
            {
                pendingPostEditModeCheck = true;
                postEditModeCheckAtTime = now + 0.65;
            }

            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        private static void OnEditorUpdate()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            {
                return;
            }

            double now = EditorApplication.timeSinceStartup;

            if (pendingPostEditModeCheck && now >= postEditModeCheckAtTime)
            {
                pendingPostEditModeCheck = false;
                EnsureCesiumEditModeConfig(recreateTilesetIfEmpty: true, forceRecreate: false);
            }

            if (now - lastPumpTime < PumpIntervalSeconds)
            {
                return;
            }
            lastPumpTime = now;

            Cesium3DTileset tileset = FindPrimaryActiveTileset();
            if (tileset == null || !tileset.isActiveAndEnabled || !tileset.updateInEditor || tileset.suspendUpdate)
            {
                return;
            }

            float progress = 100f;
            try
            {
                progress = tileset.ComputeLoadProgress();
            }
            catch
            {
                return;
            }

            bool needsStreamingTick = progress < 99.5f || now < forcePumpUntilTime;
            if (needsStreamingTick)
            {
                // Pump Unity's player loop in Edit Mode so Cesium3DTileset.Update() drains
                // cesium-native's background HTTP/glTF tile queue even when the mouse is idle.
                EditorApplication.QueuePlayerLoopUpdate();

                if (Mathf.Abs(progress - lastObservedProgress) > 0.25f || progress < 99.5f)
                {
                    lastObservedProgress = progress;
                    SceneView.RepaintAll();
                }
            }
        }

        private static void EnsureCesiumEditModeConfig(bool recreateTilesetIfEmpty, bool forceRecreate)
        {
            // Keep Domain/Scene Reload enabled so Cesium native mesh pools & Edit Mode tiles
            // recover cleanly after exiting Play Mode without memory leaks.
            if (EditorSettings.enterPlayModeOptionsEnabled)
            {
                EditorSettings.enterPlayModeOptionsEnabled = false;
            }

            CesiumGeoreference georef = Object.FindAnyObjectByType<CesiumGeoreference>();
            if (georef != null)
            {
                // NOTE: Never touch georef.transform or georef lat/lon/height!
                CesiumCameraManager camMgr = georef.GetComponent<CesiumCameraManager>();
                if (camMgr != null)
                {
                    if (!camMgr.useMainCamera) camMgr.useMainCamera = true;
                    if (!camMgr.useSceneViewCameraInEditor) camMgr.useSceneViewCameraInEditor = true;
                }
            }

            Cesium3DTileset tileset = FindPrimaryActiveTileset();
            if (tileset == null)
            {
                return;
            }

            if (tileset.suspendUpdate)
            {
                tileset.suspendUpdate = false;
            }
            if (!tileset.updateInEditor)
            {
                tileset.updateInEditor = true;
            }

            if (forceRecreate)
            {
                tileset.RecreateTileset();
            }
            else if (recreateTilesetIfEmpty)
            {
                // Check whether any rendered tile meshes currently exist under this tileset in Edit Mode.
                MeshRenderer[] tileRenderers = tileset.GetComponentsInChildren<MeshRenderer>(includeInactive: false);
                int count = tileRenderers != null ? tileRenderers.Length : 0;
                if (count == 0)
                {
                    tileset.RecreateTileset();
                    Debug.Log("[CesiumEditModeHelper] Edit Mode 偵測到 Google 3D Tiles 尚未產生網格，已觸發 RecreateTileset() 重新載入（未更動 CesiumGeoreference 座標）。");
                }
                else
                {
                    Debug.Log($"[CesiumEditModeHelper] Edit Mode Google 3D Tiles 已正常顯示（載入網格數={count}，進度={tileset.ComputeLoadProgress():F1}%）。");
                }
            }
        }

        private static void EnableSceneViewRefreshForTiles()
        {
            if (SceneView.sceneViews == null)
            {
                return;
            }

            foreach (SceneView sv in SceneView.sceneViews)
            {
                if (sv != null && sv.sceneViewState != null && !sv.sceneViewState.alwaysRefresh)
                {
                    sv.sceneViewState.alwaysRefresh = true;
                }
            }
        }

        private static Cesium3DTileset FindPrimaryActiveTileset()
        {
            Cesium3DTileset[] all = Object.FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Exclude);
            if (all == null || all.Length == 0)
            {
                return null;
            }

            foreach (Cesium3DTileset ts in all)
            {
                if (ts != null && ts.ionAssetID == JieshouParkSiteData.GooglePhotorealistic3DTilesAssetId)
                {
                    return ts;
                }
            }

            foreach (Cesium3DTileset ts in all)
            {
                if (ts != null && (ts.ionAssetID > 0 || !string.IsNullOrEmpty(ts.url)))
                {
                    return ts;
                }
            }

            return null;
        }
    }
}
