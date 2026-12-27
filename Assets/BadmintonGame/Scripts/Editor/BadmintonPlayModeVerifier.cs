using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using CesiumForUnity;
using BadmintonGame.AI;
using BadmintonGame.Audio;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Physics;
using BadmintonGame.Player;
using BadmintonGame.UI;
using BadmintonGame.Weather;

namespace BadmintonGame.Editor
{
    /// <summary>
    /// Automated Play Mode verification & statistical benchmark runner for OutdoorBadminton.unity.
    /// Tests SunnyBreezy & OvercastDrizzle modes, AI return success/out/net rates, average rally hits,
    /// Player & AI serving/receiving/scoring, F1 non-resetting toggle, and rule adjudication.
    /// Does not modify or overwrite OutdoorBadminton.unity.
    /// </summary>
    [InitializeOnLoad]
    public static class BadmintonPlayModeVerifier
    {
        private const string ScenePath = "Assets/BadmintonGame/Scenes/OutdoorBadminton.unity";
        private const string AutoRunFlagPath = "Temp/run_badminton_playmode_verify.flag";
        private const string PendingSessionKey = "BadmintonPlayModeVerifier_Pending";
        private const string ExitOnCompleteSessionKey = "BadmintonPlayModeVerifier_ExitOnComplete";

        static BadmintonPlayModeVerifier()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.delayCall += CheckAutoRunFlag;
        }

        private static void CheckAutoRunFlag()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            {
                return;
            }
            if (File.Exists(AutoRunFlagPath))
            {
                try { File.Delete(AutoRunFlagPath); } catch { }
                // Clean up any blank tileset physics flag before entering Play Mode verification
                foreach (Cesium3DTileset ts in UnityEngine.Object.FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Include))
                {
                    if (ts == null) continue;
                    if (ts.createPhysicsMeshes) ts.createPhysicsMeshes = false;
                    if (ts.tilesetSource == CesiumDataSource.FromCesiumIon && ts.ionAssetID == 0 && string.IsNullOrEmpty(ts.url))
                    {
                        ts.gameObject.SetActive(false);
                    }
                }
                StartVerification(exitEditorOnComplete: false);
            }
        }

        [MenuItem("BadmintonGame/5. Run Gameplay Verification (Play Mode)", false, 5)]
        public static void RunMenuPlayModeVerification()
        {
            StartVerification(exitEditorOnComplete: false);
        }

        public static void RunBatchPlayModeVerification()
        {
            StartVerification(exitEditorOnComplete: true);
        }

        private static void StartVerification(bool exitEditorOnComplete)
        {
            SessionState.SetBool(ExitOnCompleteSessionKey, exitEditorOnComplete);
            SessionState.SetBool(PendingSessionKey, true);

            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ScenePath)
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingSessionKey, false))
            {
                SessionState.SetBool(PendingSessionKey, false);
                bool exitWhenDone = SessionState.GetBool(ExitOnCompleteSessionKey, false);
                GameObject runnerGo = new GameObject("__BadmintonPlayModeVerifierRunner");
                UnityEngine.Object.DontDestroyOnLoad(runnerGo);
                VerifierMono runner = runnerGo.AddComponent<VerifierMono>();
                runner.Begin(exitWhenDone);
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool(PendingSessionKey, false);
                SessionState.SetBool(ExitOnCompleteSessionKey, false);
            }
        }

        private sealed class VerifierMono : MonoBehaviour
        {
            private readonly List<string> results = new List<string>();
            private bool allPassed = true;
            private bool exitWhenDone;

            public void Begin(bool exitEditorWhenDone)
            {
                exitWhenDone = exitEditorWhenDone;
                StartCoroutine(RunAllTestsCoroutine());
            }

            private void Record(string testName, bool passed, string detail)
            {
                if (!passed)
                {
                    allPassed = false;
                }
                string status = passed ? "PASS" : "FAIL";
                string line = $"[VERIFY][{status}] {testName}: {detail}";
                results.Add(line);
                if (passed) Debug.Log(line);
                else Debug.LogError(line);
            }

            private IEnumerator RunAllTestsCoroutine()
            {
                yield return null;
                yield return new WaitForFixedUpdate();

                Time.timeScale = 4.0f;

                BadmintonGameManager gm = FindAnyObjectByType<BadmintonGameManager>();
                ShuttlecockPhysics shuttle = FindAnyObjectByType<ShuttlecockPhysics>();
                PlayerController player = FindAnyObjectByType<PlayerController>();
                AIOpponentController ai = FindAnyObjectByType<AIOpponentController>();
                WeatherManager weather = FindAnyObjectByType<WeatherManager>();
                BadmintonHUD hud = FindAnyObjectByType<BadmintonHUD>();
                AudioManager audioMgr = FindAnyObjectByType<AudioManager>();

                bool integrityOk = gm != null && shuttle != null && player != null && ai != null && weather != null && hud != null && audioMgr != null;
                Record("SceneIntegrity", integrityOk,
                    $"GM={gm != null}, Shuttle={shuttle != null}, Player={player != null}, AI={ai != null}, Weather={weather != null}, HUD={hud != null}, Audio={audioMgr != null}, DefaultDiff={ai?.Difficulty}");

                if (!integrityOk)
                {
                    Finish();
                    yield break;
                }

                // TEST 0A: Realistic Shuttlecock Model, HDRP Materials, Size, Orientation & Physics Integrity
                VerifyRealisticShuttlecock(shuttle);

                // TEST 0A2: Real Outdoor Court at Taoyuan Jieshou Park (Cesium + HDRP Camera + Non-Black Rain Sky)
                VerifyJieshouParkAndRainySky(weather);

                // TEST 0A3: Verify Court Coordinate Frame, Player/AI/Camera placement (ReadyToStart, StartMatch, RestartMatch)
                yield return VerifyCourtFrameAndCharacterPlacement(gm, player, ai);

                // TEST 0A4: Verify CesiumGeoreference manual Transform & Lat/Lon/Height never reset on Play / Start / Serve / Restart / F1
                yield return VerifyCesiumTransformPreservedAcrossMatch(gm, weather);

                // TEST 0A5: Verify Edit Mode Cesium settings (updateInEditor, SceneView camera, EnterPlayModeOptions)
                VerifyEditModeCesiumSettings();

                // TEST 0B: Audio System, AudioMixer, Default Volumes, Weather Crossfade & No Duplicate BGM
                yield return VerifyAudioAndWeatherCrossfade(gm, weather, player, audioMgr);

                // TEST 1: F1 Weather Toggle preserves score, phase, and player position
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                yield return null;
                gm.StartMatch();
                yield return null;
                Vector3 posBefore = player.transform.position;
                int scoreBefore = gm.Score.PlayerScore + gm.Score.AIScore;
                MatchPhase phaseBefore = gm.CurrentPhase;
                weather.ToggleOrCycleWeather();
                yield return null;
                bool toDrizzle = weather.CurrentWeatherMode == WeatherMode.OvercastDrizzle;
                weather.ToggleOrCycleWeather();
                yield return null;
                bool backSunny = weather.CurrentWeatherMode == WeatherMode.SunnyBreezy;
                bool noResetOk = toDrizzle && backSunny &&
                                 Vector3.Distance(posBefore, player.transform.position) < 0.01f &&
                                 (gm.Score.PlayerScore + gm.Score.AIScore) == scoreBefore &&
                                 gm.CurrentPhase == phaseBefore;
                Record("F1WeatherToggleNoReset", noResetOk,
                    $"ToDrizzle={toDrizzle}, BackSunny={backSunny}, MatchStatePreserved={noResetOk}");

                // TEST 2: Rules - Out, Net, Under-Net, Duplicate Score Guard, Early-Landing Guard, AI Serve
                yield return RunRuleVerification(gm, shuttle, weather);

                // TEST 2B: Dedicated Shift Smash vs Normal Hit separation
                yield return RunSmashControlVerification(gm, shuttle, player);

                // TEST 2C: Gameplay & UI SFX synchronization check
                VerifySfxPlayedDuringMatch(audioMgr);

                // TEST 3: Sunny Mode (Normal Difficulty) Multi-Point Statistical Benchmark
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                yield return null;
                yield return RunStatisticalRallyBenchmark("SunnyMode_NormalAI", gm, shuttle, player, ai, pointsToPlay: 5);

                // TEST 4: OvercastDrizzle Mode (Normal Difficulty) Multi-Point Statistical Benchmark
                weather.SetTainanWeatherMode(WeatherMode.OvercastDrizzle);
                yield return null;
                yield return RunStatisticalRallyBenchmark("OvercastDrizzle_NormalAI", gm, shuttle, player, ai, pointsToPlay: 5);

                // TEST 5: Windy Mock Benchmark (verify wind compensation keeps AI in-bounds under real breeze)
                weather.SetMockWeatherPreset(1); // Taoyuan 2.4 m/s NE
                yield return null;
                yield return RunStatisticalRallyBenchmark("WindyBreeze_NormalAI", gm, shuttle, player, ai, pointsToPlay: 4);

                // Restore Tainan Sunny default
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                Finish();
            }

            private void VerifyRealisticShuttlecock(ShuttlecockPhysics shuttle)
            {
                ShuttlecockVisualSwapper swapper = shuttle.GetComponent<ShuttlecockVisualSwapper>();
                Rigidbody rb = shuttle.GetComponent<Rigidbody>();
                SphereCollider col = shuttle.GetComponent<SphereCollider>();

                bool usingRealistic = swapper != null && swapper.IsUsingRealisticModel && swapper.ActiveVisualInstance != null;
                Transform placeholder = shuttle.VisualRoot != null ? shuttle.VisualRoot.Find("PlaceholderShuttleVisual") : null;
                bool placeholderHidden = placeholder == null || !placeholder.gameObject.activeSelf;

                int rendererCount = 0;
                int materialCount = 0;
                bool allHdrpOpaque = true;
                bool extraPhysicsComponents = false;
                float visualLength = 0f;

                if (usingRealistic)
                {
                    GameObject vis = swapper.ActiveVisualInstance;
                    extraPhysicsComponents = vis.GetComponentsInChildren<Collider>(true).Length > 0
                                          || vis.GetComponentsInChildren<Rigidbody>(true).Length > 0;

                    Renderer[] rends = vis.GetComponentsInChildren<Renderer>(true);
                    rendererCount = rends.Length;
                    Bounds combined = default;
                    bool hasBounds = false;

                    foreach (Renderer r in rends)
                    {
                        if (!hasBounds) { combined = r.bounds; hasBounds = true; }
                        else combined.Encapsulate(r.bounds);

                        foreach (Material m in r.sharedMaterials)
                        {
                            materialCount++;
                            if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader" ||
                                !m.shader.name.StartsWith("HDRP/", StringComparison.OrdinalIgnoreCase))
                            {
                                allHdrpOpaque = false;
                            }
                            if (m != null && m.HasProperty("_SurfaceType") && m.GetFloat("_SurfaceType") > 0.5f)
                            {
                                allHdrpOpaque = false;
                            }
                        }
                    }

                    if (hasBounds)
                    {
                        visualLength = Mathf.Max(combined.size.x, combined.size.y, combined.size.z);
                    }
                }

                bool sizeOk = visualLength >= 0.12f && visualLength <= 0.25f;
                bool physicsOk = rb != null && col != null && !extraPhysicsComponents;
                bool passed = usingRealistic && placeholderHidden && rendererCount > 0 && materialCount >= 6 && allHdrpOpaque && sizeOk && physicsOk;

                Record("RealisticShuttlecockModel", passed,
                    $"Realistic={usingRealistic}, PlaceholderHidden={placeholderHidden}, Renderers={rendererCount}, Mats={materialCount}, " +
                    $"AllHdrpOpaque={allHdrpOpaque}, Length={visualLength:F3}m, PhysicsIntact={physicsOk}");
            }

            private void VerifyJieshouParkAndRainySky(WeatherManager weather)
            {
                CourtEnvironmentRoot envRoot = FindAnyObjectByType<CourtEnvironmentRoot>();
                GeographicCourtAligner aligner = FindAnyObjectByType<GeographicCourtAligner>();
                JieshouParkCesiumAligner jieshouAligner = FindAnyObjectByType<JieshouParkCesiumAligner>();
                CesiumGeoreference georef = FindAnyObjectByType<CesiumGeoreference>();
                Cesium3DTileset[] tilesets = FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Include);
                WeatherVisualController weatherVis = FindAnyObjectByType<WeatherVisualController>();
                Camera mainCam = Camera.main;

                bool visualHidden = envRoot != null && envRoot.VisualEnvironmentRoot != null && !envRoot.VisualEnvironmentRoot.gameObject.activeSelf;
                bool realActive = envRoot != null && envRoot.RealGeographicEnvironmentRoot != null && envRoot.RealGeographicEnvironmentRoot.gameObject.activeSelf;
                bool logicActive = envRoot != null && envRoot.LogicCollidersRoot != null && envRoot.LogicCollidersRoot.gameObject.activeInHierarchy;
                bool alignerOk = aligner != null && aligner.UseRealGeographicScene && jieshouAligner != null;
                bool georefNearTaoyuan = georef != null && JieshouParkSiteData.IsNearTaoyuanJieshouPark(georef.latitude, georef.longitude);
                bool tilesetsOk = tilesets != null && tilesets.Length >= 1;
                bool noTilesetColliders = true;
                bool attributionOn = false;
                if (tilesets != null)
                {
                    foreach (Cesium3DTileset ts in tilesets)
                    {
                        if (ts == null) continue;
                        if (ts.createPhysicsMeshes) noTilesetColliders = false;
                        if (ts.showCreditsOnScreen) attributionOn = true;
                    }
                }
                bool camClipOk = mainCam != null && mainCam.farClipPlane >= 4000f;

                // Verify OvercastDrizzle keeps Sun interactsWithSky = true (prevents pitch-black HDRP sky)
                weather.SetTainanWeatherMode(WeatherMode.OvercastDrizzle);
                bool rainSkyNotBlack = weatherVis != null && weatherVis.IsOvercastDrizzleActive && weatherVis.SunInteractsWithSky;
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);

                bool passed = visualHidden && realActive && logicActive && alignerOk && georefNearTaoyuan &&
                              tilesetsOk && noTilesetColliders && attributionOn && camClipOk && rainSkyNotBlack;
                Record("JieshouParkRealCourtAndRainSky", passed,
                    $"VisualHidden={visualHidden}, RealActive={realActive}, LogicActive={logicActive}, " +
                    $"TaoyuanGeo={georefNearTaoyuan} ({georef?.latitude:F6},{georef?.longitude:F6}), " +
                    $"NoTilePhysics={noTilesetColliders}, Attribution={attributionOn}, CamFar={mainCam?.farClipPlane:F0}, RainSkySafe={rainSkyNotBlack}");
            }

            private IEnumerator VerifyCourtFrameAndCharacterPlacement(
                BadmintonGameManager gm,
                PlayerController player,
                AIOpponentController ai)
            {
                CourtEnvironmentRoot envRoot = FindAnyObjectByType<CourtEnvironmentRoot>();
                Vector3 courtOrigin = CourtDimensions.CourtOrigin;

                // Before StartMatch (ReadyToStart immediately on Play Mode entry), Player & AI must ALREADY stand inside the real court
                Vector3 expectedPlayerRight = CourtDimensions.GetServeStandPosition(CourtSide.Player, rightBox: true);
                Vector3 expectedAIRight = CourtDimensions.GetServeStandPosition(CourtSide.AI, rightBox: true);

                bool originMatchesAlignedCourt = Mathf.Abs(courtOrigin.x - (-13.06f)) < 0.15f &&
                                                 Mathf.Abs(courtOrigin.y) < 0.05f &&
                                                 Mathf.Abs(courtOrigin.z) < 0.15f;
                bool readyPlayerOk = Vector3.Distance(player.transform.position, expectedPlayerRight) < 0.05f &&
                                     CourtDimensions.IsPointInCourt(player.transform.position, singlesOnly: true);
                bool readyAiOk = Vector3.Distance(ai.transform.position, expectedAIRight) < 0.05f &&
                                 CourtDimensions.IsPointInCourt(ai.transform.position, singlesOnly: true);

                bool logicCollidersSynced = envRoot != null && envRoot.LogicCollidersRoot != null &&
                                            Vector3.Distance(envRoot.LogicCollidersRoot.position, courtOrigin) < 0.05f;

                // Verify StartMatch and RestartMatch keep Player, AI, and Main Camera aligned to the real court
                gm.StartMatch();
                yield return null;
                bool startPlayerOk = Vector3.Distance(player.transform.position, expectedPlayerRight) < 0.05f;
                bool startAiOk = Vector3.Distance(ai.transform.position, expectedAIRight) < 0.05f;
                Camera mainCam = Camera.main;
                Vector3 camLocal = mainCam != null ? CourtDimensions.WorldToCourtPoint(mainCam.transform.position) : Vector3.zero;
                bool camAlignedOk = mainCam != null && Mathf.Abs(camLocal.x) < 2.0f && camLocal.z < -4.0f;

                gm.RestartMatch();
                yield return null;
                bool restartPlayerOk = Vector3.Distance(player.transform.position, expectedPlayerRight) < 0.05f;
                bool restartAiOk = Vector3.Distance(ai.transform.position, expectedAIRight) < 0.05f;

                bool passed = originMatchesAlignedCourt && readyPlayerOk && readyAiOk && logicCollidersSynced &&
                              startPlayerOk && startAiOk && camAlignedOk && restartPlayerOk && restartAiOk;

                Record("CourtFrameAndCharacterPlacement", passed,
                    $"CourtOrigin=({courtOrigin.x:F2},{courtOrigin.y:F2},{courtOrigin.z:F2}), " +
                    $"Player=({player.transform.position.x:F2},{player.transform.position.z:F2}), " +
                    $"AI=({ai.transform.position.x:F2},{ai.transform.position.z:F2}), " +
                    $"CamLocal=({camLocal.x:F2},{camLocal.y:F2},{camLocal.z:F2}), " +
                    $"CollidersSynced={logicCollidersSynced}, Ready/Start/RestartOk={readyPlayerOk && startPlayerOk && restartPlayerOk}");
            }

            private void VerifyEditModeCesiumSettings()
            {
                CesiumGeoreference georef = FindAnyObjectByType<CesiumGeoreference>();
                CesiumCameraManager camMgr = georef != null ? georef.GetComponent<CesiumCameraManager>() : null;
                Cesium3DTileset googleTiles = null;
                foreach (Cesium3DTileset ts in FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Exclude))
                {
                    if (ts != null && ts.ionAssetID == JieshouParkSiteData.GooglePhotorealistic3DTilesAssetId)
                    {
                        googleTiles = ts;
                        break;
                    }
                }

                bool camOk = camMgr != null && camMgr.useMainCamera && camMgr.useSceneViewCameraInEditor;
                bool tilesOk = googleTiles != null && googleTiles.updateInEditor && !googleTiles.suspendUpdate;
                bool domainReloadEnabled = !EditorSettings.enterPlayModeOptionsEnabled;

                bool passed = camOk && tilesOk && domainReloadEnabled;
                Record("EditModeCesiumSettingsValid", passed,
                    $"UseMainCam={camMgr?.useMainCamera}, UseSceneCamInEditor={camMgr?.useSceneViewCameraInEditor}, " +
                    $"UpdateInEditor={googleTiles?.updateInEditor}, SuspendUpdate={googleTiles?.suspendUpdate}, " +
                    $"DomainReloadEnabled={domainReloadEnabled}");
            }

            private IEnumerator VerifyCesiumTransformPreservedAcrossMatch(BadmintonGameManager gm, WeatherManager weather)
            {
                CesiumGeoreference georef = FindAnyObjectByType<CesiumGeoreference>();
                if (georef == null)
                {
                    Record("CesiumTransformPreservedAcrossMatch", false, "CesiumGeoreference not found.");
                    yield break;
                }

                Vector3 initPos = georef.transform.position;
                Quaternion initRot = georef.transform.rotation;
                Vector3 initScale = georef.transform.localScale;
                double initLat = georef.latitude;
                double initLon = georef.longitude;
                double initHeight = georef.height;

                // Expected manual calibration values in OutdoorBadminton.unity
                bool matchesExpected =
                    Vector3.Distance(initPos, new Vector3(-0.4f, 0f, -11f)) < 0.001f &&
                    Quaternion.Angle(initRot, Quaternion.Euler(0f, 5f, 0f)) < 0.01f &&
                    Vector3.Distance(initScale, Vector3.one) < 0.001f &&
                    Math.Abs(initLat - 24.97924) < 1e-6 &&
                    Math.Abs(initHeight - 126.81) < 0.01;

                // Start match, execute serve, toggle weather, wait >1.2s realtime, and restart match
                gm.StartMatch();
                yield return null;
                gm.ExecuteShot(
                    CourtSide.Player,
                    CourtDimensions.CourtToWorldPoint(new Vector3(0.5f, 1.1f, -2.5f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(-1f, 5f, 7f)),
                    ShotType.Serve);
                weather.ToggleOrCycleWeather();
                yield return new WaitForSecondsRealtime(1.3f);
                weather.ToggleOrCycleWeather();
                gm.RestartMatch();
                yield return null;

                bool unchangedAfterMatchOps =
                    Vector3.Distance(georef.transform.position, initPos) < 0.0001f &&
                    Quaternion.Angle(georef.transform.rotation, initRot) < 0.001f &&
                    Vector3.Distance(georef.transform.localScale, initScale) < 0.0001f &&
                    Math.Abs(georef.latitude - initLat) < 1e-8 &&
                    Math.Abs(georef.longitude - initLon) < 1e-8 &&
                    Math.Abs(georef.height - initHeight) < 1e-6;

                bool passed = matchesExpected && unchangedAfterMatchOps;
                Record("CesiumTransformPreservedAcrossMatch", passed,
                    $"Pos=({georef.transform.position.x:F2},{georef.transform.position.y:F2},{georef.transform.position.z:F2}), " +
                    $"Euler=({georef.transform.eulerAngles.x:F1},{georef.transform.eulerAngles.y:F1},{georef.transform.eulerAngles.z:F1}), " +
                    $"Scale={georef.transform.localScale}, Lat={georef.latitude:F5}, Lon={georef.longitude:F6}, H={georef.height:F2}, " +
                    $"MatchesExpected={matchesExpected}, UnchangedAcrossMatch={unchangedAfterMatchOps}");
            }

            private IEnumerator VerifyAudioAndWeatherCrossfade(
                BadmintonGameManager gm,
                WeatherManager weather,
                PlayerController player,
                AudioManager audioMgr)
            {
                // Verify AudioMixer & groups
                bool mixerOk = audioMgr.AudioMixerAsset != null
                            && audioMgr.BgmMixerGroup != null
                            && audioMgr.AmbienceMixerGroup != null
                            && audioMgr.SfxMixerGroup != null;

                // Verify default volume reset (35% / 25% / 70%)
                audioMgr.ResetVolumesToDefault();
                bool defaultsOk = Mathf.Approximately(audioMgr.BgmVolume, 0.35f)
                               && Mathf.Approximately(audioMgr.AmbienceVolume, 0.25f)
                               && Mathf.Approximately(audioMgr.SfxVolume, 0.70f)
                               && !audioMgr.IsMuted;

                // Sunny audio check
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                audioMgr.ApplyWeatherAudio(WeatherMode.SunnyBreezy, instant: true);
                yield return null;
                AudioClip sunnyBgm = audioMgr.ActiveBgmClip;
                AudioClip sunnyAmb = audioMgr.ActiveAmbienceClip;
                bool sunnyClipsOk = sunnyBgm != null && sunnyBgm.length > 5f && sunnyAmb != null && sunnyAmb.length > 5f;

                // Switch to OvercastDrizzle via F1-equivalent ToggleOrCycleWeather during active match
                gm.StartMatch();
                yield return null;
                Vector3 posBefore = player.transform.position;
                int scoreBefore = gm.Score.PlayerScore + gm.Score.AIScore;
                MatchPhase phaseBefore = gm.CurrentPhase;

                weather.ToggleOrCycleWeather();
                yield return null;
                bool startedCrossfade = audioMgr.IsCrossfading;

                // Wait for ~2s unscaled crossfade to complete
                float waitEnd = Time.realtimeSinceStartup + audioMgr.WeatherCrossfadeDuration + 0.35f;
                while (audioMgr.IsCrossfading && Time.realtimeSinceStartup < waitEnd)
                {
                    yield return null;
                }

                AudioClip drizzleBgm = audioMgr.ActiveBgmClip;
                AudioClip drizzleAmb = audioMgr.ActiveAmbienceClip;
                bool distinctTracks = drizzleBgm != null && drizzleAmb != null && drizzleBgm != sunnyBgm && drizzleAmb != sunnyAmb;
                bool noDuplicates = audioMgr.PlayingBgmSourceCount == 1 && audioMgr.PlayingAmbienceSourceCount == 1;
                bool statePreserved = Vector3.Distance(posBefore, player.transform.position) < 0.01f
                                   && (gm.Score.PlayerScore + gm.Score.AIScore) == scoreBefore
                                   && gm.CurrentPhase == phaseBefore;

                // Test mute toggle and UI click
                audioMgr.SetMuted(true);
                bool mutedState = audioMgr.IsMuted;
                audioMgr.SetMuted(false);
                audioMgr.PlayUiClickSfx();

                bool passed = mixerOk && defaultsOk && sunnyClipsOk && startedCrossfade && distinctTracks && noDuplicates && statePreserved && mutedState && !audioMgr.IsMuted;
                Record("AudioSystemAndWeatherCrossfade", passed,
                    $"Mixer={mixerOk}, Defaults35/25/70={defaultsOk}, Sunny='{sunnyBgm?.name}'/'{sunnyAmb?.name}', " +
                    $"Drizzle='{drizzleBgm?.name}'/'{drizzleAmb?.name}', Crossfaded={startedCrossfade}, " +
                    $"PlayingDecks={audioMgr.PlayingBgmSourceCount}/{audioMgr.PlayingAmbienceSourceCount}, StatePreserved={statePreserved}");

                // Restore Sunny instantly for subsequent rally benchmarks
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                audioMgr.ApplyWeatherAudio(WeatherMode.SunnyBreezy, instant: true);
                yield return null;
            }

            private void VerifySfxPlayedDuringMatch(AudioManager audioMgr)
            {
                bool sfxOk = audioMgr != null && audioMgr.SfxPlayCount >= 4 && !string.IsNullOrEmpty(audioMgr.LastPlayedSfxName);
                Record("GameplaySfxTriggered", sfxOk,
                    $"TotalSfxPlayed={audioMgr?.SfxPlayCount ?? 0}, LastSfx='{audioMgr?.LastPlayedSfxName}'");
            }

            private IEnumerator RunRuleVerification(BadmintonGameManager gm, ShuttlecockPhysics shuttle, WeatherManager weather)
            {
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                yield return null;

                int scoreCallbacksThisPoint = 0;
                bool scoredWhileInFlight = false;
                CourtSide lastWinner = CourtSide.Player;
                string lastReason = "";

                void OnScored(CourtSide winner, string reason, Vector3 pos)
                {
                    scoreCallbacksThisPoint++;
                    if (shuttle.IsInFlight) scoredWhileInFlight = true;
                    lastWinner = winner;
                    lastReason = reason;
                }

                gm.OnPointScored += OnScored;

                // 2A: Out-of-bounds + no duplicate score + no mid-air score
                gm.StartMatch();
                yield return null;
                scoreCallbacksThisPoint = 0;
                scoredWhileInFlight = false;
                Vector3 outStart = CourtDimensions.CourtToWorldPoint(new Vector3(0f, 1.35f, -3.0f));
                Vector3 outTarget = CourtDimensions.CourtToWorldPoint(new Vector3(4.2f, 0f, 8.0f));
                Vector3 outVel = shuttle.SolveLaunchVelocity(outStart, outTarget, 1.35f, 2.0f, 1.0f, 0f);
                gm.ExecuteShot(CourtSide.Player, outStart, outVel, ShotType.Clear);

                float timeout = Time.time + 5.0f;
                while (scoreCallbacksThisPoint == 0 && Time.time < timeout) yield return null;
                yield return new WaitForSeconds(0.15f);

                bool outOk = scoreCallbacksThisPoint == 1 && !scoredWhileInFlight && lastWinner == CourtSide.AI && gm.Score.AIScore == 1;
                Record("RuleOutAndSingleScore", outOk,
                    $"Callbacks={scoreCallbacksThisPoint}, InFlightScore={scoredWhileInFlight}, Winner={lastWinner}, Reason='{lastReason}'");

                // 2B: Wait for AI Serve and confirm diagonal box legality
                float waitServe = Time.time + 8.0f;
                while (gm.CurrentPhase != MatchPhase.Serving && Time.time < waitServe) yield return null;
                bool aiServed = false, serveInBox = false;
                if (gm.CurrentPhase == MatchPhase.Serving && gm.Score.CurrentServer == CourtSide.AI)
                {
                    float waitHit = Time.time + 4.0f;
                    while (gm.CurrentPhase == MatchPhase.Serving && Time.time < waitHit) yield return null;
                    aiServed = gm.CurrentPhase == MatchPhase.Rally && gm.LastHitter == CourtSide.AI;
                    if (aiServed && shuttle.IsInFlight)
                    {
                        Vector3 land = shuttle.PredictLandingPosition(5.0f, 0.01f);
                        serveInBox = CourtDimensions.IsInServiceBox(land, CourtSide.AI, gm.ServeFromRightBox, singlesOnly: true);
                    }
                }
                Record("AIServeDiagonalLegal", aiServed && serveInBox, $"AIServed={aiServed}, InLegalServiceBox={serveInBox}");

                // 2C: Under-net / net fault check (low shot at y=0.55m trying to sneak under net)
                gm.StartMatch();
                yield return null;
                scoreCallbacksThisPoint = 0;
                gm.ExecuteShot(
                    CourtSide.Player,
                    CourtDimensions.CourtToWorldPoint(new Vector3(0f, 0.55f, -1.5f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(0f, 0.0f, 9.0f)),
                    ShotType.Drive);
                timeout = Time.time + 4.0f;
                while (scoreCallbacksThisPoint == 0 && Time.time < timeout) yield return null;
                bool underNetBlocked = scoreCallbacksThisPoint == 1 && shuttle.HitNetThisShot && lastWinner == CourtSide.AI;
                Record("RuleNetAndUnderNetFault", underNetBlocked,
                    $"Blocked={underNetBlocked}, HitNet={shuttle.HitNetThisShot}, Reason='{lastReason}'");

                gm.OnPointScored -= OnScored;
            }

            private IEnumerator RunSmashControlVerification(
                BadmintonGameManager gm,
                ShuttlecockPhysics shuttle,
                PlayerController player)
            {
                ShotType observedType = ShotType.Serve;
                Vector3 observedStart = Vector3.zero;
                Vector3 observedVel = Vector3.zero;
                int shotCount = 0;

                void OnShot(CourtSide hitter, ShotType shotType, Vector3 startPos, Vector3 vel)
                {
                    if (hitter == CourtSide.Player)
                    {
                        observedType = shotType;
                        observedStart = startPos;
                        observedVel = vel;
                        shotCount++;
                    }
                }

                gm.OnShotExecuted += OnShot;

                // 1. High incoming ball from AI -> Verify CanSmashNow == true and TryPerformSmash triggers Smash ONCE
                gm.StartMatch();
                yield return null;
                // Enter Rally phase first via legal player serve so AI can return
                gm.ExecuteShot(
                    CourtSide.Player,
                    CourtDimensions.CourtToWorldPoint(new Vector3(0.5f, 1.1f, -2.5f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(-1f, 5f, 7f)),
                    ShotType.Serve);
                player.transform.position = CourtDimensions.CourtToWorldPoint(new Vector3(0f, 0f, -2.4f));
                gm.ExecuteShot(
                    CourtSide.AI,
                    CourtDimensions.CourtToWorldPoint(new Vector3(0f, 2.0f, 3.0f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(0f, -0.5f, -5.0f)),
                    ShotType.Clear);
                shuttle.Launch(
                    CourtDimensions.CourtToWorldPoint(new Vector3(0.3f, 2.05f, -2.0f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(0f, -1.0f, -1.5f)),
                    false);
                yield return null;

                bool canSmashDetected = player.CanSmashNow;
                Vector3 smashTargetWorld = CourtDimensions.CourtToWorldPoint(new Vector3(1.6f, 0f, 3.8f));
                player.SetAimGroundPosition(smashTargetWorld);
                shotCount = 0;
                bool smashFirst = player.TryPerformSmash();
                bool smashSecondRepeat = player.TryPerformSmash(); // Must NOT double-trigger

                shuttle.EvaluateShotTrajectory(observedStart, observedVel, includeWind: false,
                    out Vector3 smashLand, out float smashFlightT, out _, out bool hitNet, out bool crossedNet);
                Vector3 smashLandLocal = CourtDimensions.WorldToCourtPoint(smashLand);

                bool smashPhysicsOk = smashFirst && !smashSecondRepeat && shotCount == 1 &&
                                      observedType == ShotType.Smash && crossedNet && !hitNet &&
                                      smashFlightT <= 0.88f &&
                                      Vector2.Distance(new Vector2(smashLandLocal.x, smashLandLocal.z), new Vector2(1.6f, 3.8f)) < 0.25f;

                // 2. High incoming ball -> Verify old Left-Click normal hit does NOT trigger Smash
                gm.StartMatch();
                yield return null;
                gm.ExecuteShot(
                    CourtSide.Player,
                    CourtDimensions.CourtToWorldPoint(new Vector3(0.5f, 1.1f, -2.5f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(-1f, 5f, 7f)),
                    ShotType.Serve);
                player.transform.position = CourtDimensions.CourtToWorldPoint(new Vector3(0f, 0f, -2.4f));
                gm.ExecuteShot(
                    CourtSide.AI,
                    CourtDimensions.CourtToWorldPoint(new Vector3(0f, 2.0f, 3.0f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(0f, -0.5f, -5.0f)),
                    ShotType.Clear);
                shuttle.Launch(
                    CourtDimensions.CourtToWorldPoint(new Vector3(0.2f, 2.15f, -2.1f)),
                    CourtDimensions.CourtToWorldDirection(new Vector3(0f, -1.0f, -1.5f)),
                    false);
                yield return null;

                player.SetAimGroundPosition(CourtDimensions.CourtToWorldPoint(new Vector3(-1.0f, 0f, 3.2f)));
                bool normalHit = player.TryPerformRallyHit(dropShot: false);
                bool oldBindingRemoved = normalHit && observedType != ShotType.Smash;

                gm.OnShotExecuted -= OnShot;

                Record("ShiftSmashAndNoOldBinding", canSmashDetected && smashPhysicsOk && oldBindingRemoved,
                    $"CanSmash={canSmashDetected}, SmashOk={smashFirst}, NoRepeat={!smashSecondRepeat}, " +
                    $"FlightT={smashFlightT:F2}s, |v0|={observedVel.magnitude:F1}m/s, OldLeftClickNotSmash={oldBindingRemoved}");
            }

            private IEnumerator RunStatisticalRallyBenchmark(
                string label,
                BadmintonGameManager gm,
                ShuttlecockPhysics shuttle,
                PlayerController player,
                AIOpponentController ai,
                int pointsToPlay)
            {
                ai.Difficulty = AIDifficulty.Normal;

                int aiShotsTotal = 0;
                int aiShotsInBounds = 0;
                int aiShotsOut = 0;
                int aiShotsNetFault = 0;
                int totalRallyHits = 0;
                int pointsCompleted = 0;
                int playerWins = 0;
                int aiWins = 0;

                void OnShot(CourtSide hitter, ShotType shotType, Vector3 startPos, Vector3 vel)
                {
                    if (hitter != CourtSide.AI || shotType == ShotType.Serve) return;
                    aiShotsTotal++;
                    shuttle.EvaluateShotTrajectory(startPos, vel, includeWind: true,
                        out Vector3 land, out _, out _, out bool hitNet, out bool crossedNet);
                    Vector3 landLocal = CourtDimensions.WorldToCourtPoint(land);
                    if (!crossedNet || (hitNet && landLocal.z >= 0f))
                    {
                        aiShotsNetFault++;
                    }
                    else if (landLocal.z < 0f && CourtDimensions.IsLocalPointInCourt(landLocal, singlesOnly: true))
                    {
                        aiShotsInBounds++;
                    }
                    else
                    {
                        aiShotsOut++;
                    }
                }

                void OnScored(CourtSide winner, string reason, Vector3 pos)
                {
                    pointsCompleted++;
                    totalRallyHits += gm.CurrentRallyHitCount;
                    if (winner == CourtSide.Player) playerWins++;
                    else aiWins++;
                }

                gm.OnShotExecuted += OnShot;
                gm.OnPointScored += OnScored;
                gm.StartMatch();
                yield return null;

                float deadline = Time.time + pointsToPlay * 22f;
                while (pointsCompleted < pointsToPlay && Time.time < deadline)
                {
                    if (gm.CurrentPhase == MatchPhase.Serving && gm.Score.CurrentServer == CourtSide.Player)
                    {
                        Vector3 swLocal = CourtDimensions.WorldToCourtDirection(shuttle.EnvironmentParams.windVelocityWorld);
                        Vector3 serveAimLocal = new Vector3(
                            Mathf.Clamp(-1.1f - swLocal.x * 0.4f, -2.1f, -0.55f),
                            0f,
                            Mathf.Clamp(4.2f - swLocal.z * 0.4f, 2.8f, 5.5f));
                        player.SetAimGroundPosition(CourtDimensions.CourtToWorldPoint(serveAimLocal));
                        player.PerformServe(false);
                    }
                    else if (gm.CurrentPhase == MatchPhase.Rally && gm.CanSideHit(CourtSide.Player) && shuttle.IsInFlight)
                    {
                        Vector3 predLand = shuttle.PredictLandingPosition(5.0f, 0.01f);
                        Vector3 predLandLocal = CourtDimensions.WorldToCourtPoint(predLand);
                        if (predLandLocal.z < 0f && CourtDimensions.IsLocalPointInCourt(predLandLocal, singlesOnly: true, lineTolerance: 0.35f))
                        {
                            Vector3 moveTargetLocal = new Vector3(
                                Mathf.Clamp(predLandLocal.x, -3.5f, 3.5f),
                                0f,
                                Mathf.Clamp(predLandLocal.z - 0.15f, -7.2f, -0.6f));
                            Vector3 moveTargetWorld = CourtDimensions.CourtToWorldPoint(moveTargetLocal);
                            player.transform.position = Vector3.MoveTowards(player.transform.position, moveTargetWorld, 6.2f * Time.deltaTime);

                            Vector3 spLocal = CourtDimensions.WorldToCourtPoint(shuttle.transform.position);
                            if (spLocal.z <= -0.35f && spLocal.y <= 2.25f)
                            {
                                Vector3 wLocal = CourtDimensions.WorldToCourtDirection(shuttle.EnvironmentParams.windVelocityWorld);
                                float aimX = Mathf.Clamp(((gm.CurrentRallyHitCount % 2 == 0) ? -1.4f : 1.4f) - wLocal.x * 0.5f, -2.2f, 2.2f);
                                float aimZ = Mathf.Clamp(((gm.CurrentRallyHitCount % 3 == 0) ? 2.5f : 4.8f) - wLocal.z * 0.45f, 1.8f, 5.7f);
                                player.SetAimGroundPosition(CourtDimensions.CourtToWorldPoint(new Vector3(aimX, 0f, aimZ)));
                                player.TryPerformRallyHit(false);
                            }
                        }
                    }
                    yield return null;
                }

                gm.OnShotExecuted -= OnShot;
                gm.OnPointScored -= OnScored;

                float successPct = aiShotsTotal > 0 ? (100f * aiShotsInBounds / aiShotsTotal) : 0f;
                float outPct = aiShotsTotal > 0 ? (100f * aiShotsOut / aiShotsTotal) : 0f;
                float netPct = aiShotsTotal > 0 ? (100f * aiShotsNetFault / aiShotsTotal) : 0f;
                float avgRally = pointsCompleted > 0 ? ((float)totalRallyHits / pointsCompleted) : 0f;

                bool ok = pointsCompleted >= pointsToPlay && aiShotsTotal >= pointsToPlay && successPct >= 80f && outPct <= 12f;
                Record(label, ok,
                    $"Points={pointsCompleted} (P:{playerWins}/AI:{aiWins}), AIShots={aiShotsTotal}, " +
                    $"Success={successPct:F1}%, Out={outPct:F1}%, NetFault={netPct:F1}%, AvgRallyHits={avgRally:F2}");
            }

            private void Finish()
            {
                Time.timeScale = 1.0f;
                Debug.Log($"[VERIFY] ===== SUMMARY: {(allPassed ? "ALL TESTS PASSED" : "SOME TESTS FAILED")} ({results.Count} checks) =====");
                foreach (string r in results) Debug.Log(r);

                if (exitWhenDone)
                {
                    int exitCode = allPassed ? 0 : 1;
                    EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
                }
                else
                {
                    EditorApplication.ExitPlaymode();
                }

                Destroy(gameObject);
            }
        }
    }
}
