using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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
    /// Automated Play Mode verification & statistical benchmark runner for OutdoorBadminton.unity.
    /// Tests SunnyBreezy & OvercastDrizzle modes, AI return success/out/net rates, average rally hits,
    /// Player & AI serving/receiving/scoring, F1 non-resetting toggle, and rule adjudication.
    /// Does not modify or overwrite OutdoorBadminton.unity.
    /// </summary>
    public static class BadmintonPlayModeVerifier
    {
        private const string ScenePath = "Assets/BadmintonGame/Scenes/OutdoorBadminton.unity";
        private static bool pendingBatchRun;
        private static bool batchExitOnComplete;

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
            batchExitOnComplete = exitEditorOnComplete;
            pendingBatchRun = true;

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && pendingBatchRun)
            {
                pendingBatchRun = false;
                GameObject runnerGo = new GameObject("__BadmintonPlayModeVerifierRunner");
                UnityEngine.Object.DontDestroyOnLoad(runnerGo);
                VerifierMono runner = runnerGo.AddComponent<VerifierMono>();
                runner.Begin(batchExitOnComplete);
            }
            else if (state == PlayModeStateChange.EnteredEditMode && batchExitOnComplete)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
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

                bool integrityOk = gm != null && shuttle != null && player != null && ai != null && weather != null && hud != null;
                Record("SceneIntegrity", integrityOk,
                    $"GM={gm != null}, Shuttle={shuttle != null}, Player={player != null}, AI={ai != null}, Weather={weather != null}, HUD={hud != null}, DefaultDiff={ai?.Difficulty}");

                if (!integrityOk)
                {
                    Finish();
                    yield break;
                }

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

                // TEST 3: Sunny Mode (Normal Difficulty) Multi-Point Statistical Benchmark
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                yield return null;
                yield return RunStatisticalRallyBenchmark("SunnyMode_NormalAI", gm, shuttle, player, ai, pointsToPlay: 8);

                // TEST 4: OvercastDrizzle Mode (Normal Difficulty) Multi-Point Statistical Benchmark
                weather.SetTainanWeatherMode(WeatherMode.OvercastDrizzle);
                yield return null;
                yield return RunStatisticalRallyBenchmark("OvercastDrizzle_NormalAI", gm, shuttle, player, ai, pointsToPlay: 8);

                // TEST 5: Windy Mock Benchmark (verify wind compensation keeps AI in-bounds under real breeze)
                weather.SetMockWeatherPreset(1); // Taipei 2.4 m/s NE
                yield return null;
                yield return RunStatisticalRallyBenchmark("WindyBreeze_NormalAI", gm, shuttle, player, ai, pointsToPlay: 6);

                // Restore Tainan Sunny default
                weather.SetTainanWeatherMode(WeatherMode.SunnyBreezy);
                Finish();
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
                Vector3 outVel = shuttle.SolveLaunchVelocity(new Vector3(0f, 1.35f, -3.0f), new Vector3(4.2f, 0f, 8.0f), 1.35f, 2.0f, 1.0f, 0f);
                gm.ExecuteShot(CourtSide.Player, new Vector3(0f, 1.35f, -3.0f), outVel, ShotType.Clear);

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

                // 2C: Under-net / net fault check (low shot at y=0.50m trying to sneak under net)
                gm.StartMatch();
                yield return null;
                scoreCallbacksThisPoint = 0;
                gm.ExecuteShot(CourtSide.Player, new Vector3(0f, 0.55f, -1.5f), new Vector3(0f, 0.0f, 9.0f), ShotType.Drive);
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
                player.transform.position = new Vector3(0f, 0f, -2.4f);
                gm.ExecuteShot(CourtSide.AI, new Vector3(0f, 2.0f, 3.0f), new Vector3(0f, -0.5f, -5.0f), ShotType.Clear);
                shuttle.Launch(new Vector3(0.3f, 2.05f, -2.0f), new Vector3(0f, -1.0f, -1.5f), false);
                yield return null;

                bool canSmashDetected = player.CanSmashNow;
                player.SetAimGroundPosition(new Vector3(1.6f, 0f, 3.8f));
                shotCount = 0;
                bool smashFirst = player.TryPerformSmash();
                bool smashSecondRepeat = player.TryPerformSmash(); // Must NOT double-trigger

                shuttle.EvaluateShotTrajectory(observedStart, observedVel, includeWind: false,
                    out Vector3 smashLand, out float smashFlightT, out _, out bool hitNet, out bool crossedNet);

                bool smashPhysicsOk = smashFirst && !smashSecondRepeat && shotCount == 1 &&
                                      observedType == ShotType.Smash && crossedNet && !hitNet &&
                                      smashFlightT <= 0.88f &&
                                      Vector2.Distance(new Vector2(smashLand.x, smashLand.z), new Vector2(1.6f, 3.8f)) < 0.25f;

                // 2. High incoming ball -> Verify old Left-Click normal hit does NOT trigger Smash
                gm.StartMatch();
                yield return null;
                player.transform.position = new Vector3(0f, 0f, -2.4f);
                gm.ExecuteShot(CourtSide.AI, new Vector3(0f, 2.0f, 3.0f), new Vector3(0f, -0.5f, -5.0f), ShotType.Clear);
                shuttle.Launch(new Vector3(0.2f, 2.15f, -2.1f), new Vector3(0f, -1.0f, -1.5f), false);
                yield return null;

                player.SetAimGroundPosition(new Vector3(-1.0f, 0f, 3.2f));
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
                    if (!crossedNet || (hitNet && land.z >= 0f))
                    {
                        aiShotsNetFault++;
                    }
                    else if (land.z < 0f && CourtDimensions.IsPointInCourt(land, singlesOnly: true))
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
                        Vector3 sw = shuttle.EnvironmentParams.windVelocityWorld;
                        player.SetAimGroundPosition(new Vector3(Mathf.Clamp(-1.1f - sw.x * 0.4f, -2.1f, -0.55f), 0f, Mathf.Clamp(4.2f - sw.z * 0.4f, 2.8f, 5.5f)));
                        player.PerformServe(false);
                    }
                    else if (gm.CurrentPhase == MatchPhase.Rally && gm.CanSideHit(CourtSide.Player) && shuttle.IsInFlight)
                    {
                        Vector3 predLand = shuttle.PredictLandingPosition(5.0f, 0.01f);
                        if (predLand.z < 0f && CourtDimensions.IsPointInCourt(predLand, singlesOnly: true, lineTolerance: 0.35f))
                        {
                            Vector3 moveTarget = new Vector3(
                                Mathf.Clamp(predLand.x, -3.5f, 3.5f),
                                0f,
                                Mathf.Clamp(predLand.z - 0.15f, -7.2f, -0.6f));
                            player.transform.position = Vector3.MoveTowards(player.transform.position, moveTarget, 6.2f * Time.deltaTime);

                            Vector3 sp = shuttle.transform.position;
                            if (sp.z <= -0.35f && sp.y <= 2.25f)
                            {
                                Vector3 w = shuttle.EnvironmentParams.windVelocityWorld;
                                float aimX = Mathf.Clamp(((gm.CurrentRallyHitCount % 2 == 0) ? -1.4f : 1.4f) - w.x * 0.5f, -2.2f, 2.2f);
                                float aimZ = Mathf.Clamp(((gm.CurrentRallyHitCount % 3 == 0) ? 2.5f : 4.8f) - w.z * 0.45f, 1.8f, 5.7f);
                                player.SetAimGroundPosition(new Vector3(aimX, 0f, aimZ));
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
