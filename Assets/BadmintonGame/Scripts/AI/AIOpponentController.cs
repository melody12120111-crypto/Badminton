using UnityEngine;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Physics;
using BadmintonGame.Player;

namespace BadmintonGame.AI
{
    public enum AIDifficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2,
        Custom = 3
    }

    /// <summary>
    /// Tactical AI opponent that:
    /// - Predicts incoming shuttlecock trajectory & intercept height (accounting for gravity, drag, and wind)
    /// - Moves at physical speed with human-like reaction delay and returns to defensive base after hitting
    /// - Selects Clear, Drive, Drop, or Smash based on BOTH player court position and shuttle height/depth
    /// - Solves & verifies full wind-aware trajectories targeting safe in-bounds open court areas
    /// - Supports Easy / Normal (default) / Hard / Custom difficulties without score rigging or teleportation
    /// </summary>
    public class AIOpponentController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private BadmintonGameManager gameManager;
        [SerializeField] private RacketController racketController;

        [Header("AI Difficulty (Inspector Tunable)")]
        [SerializeField] private AIDifficulty difficulty = AIDifficulty.Normal;
        [Tooltip("When not Custom, automatically loads Easy / Normal / Hard tuning parameters.")]
        [SerializeField] private bool applyDifficultyPresetOnAwake = true;

        [Header("AI Movement & Reaction")]
        [Range(2.5f, 8.5f)]
        [SerializeField] private float moveSpeed = 5.45f;
        [Range(0.0f, 0.60f)]
        [SerializeField] private float reactionDelay = 0.18f;
        [Tooltip("Active return accuracy rate when AI physically reaches the shuttle (Normal target: 0.85~0.95).")]
        [Range(0.50f, 1.0f)]
        [SerializeField] private float returnSuccessRate = 0.90f;
        [SerializeField] private float aiServeDelay = 1.10f;

        [Header("AI Shot Decision & Accuracy")]
        [Range(0.60f, 1.40f)]
        [SerializeField] private float shotPowerMultiplier = 1.00f;
        [Tooltip("Safety distance kept inward from player singles sidelines and backline.")]
        [Range(0.20f, 1.10f)]
        [SerializeField] private float aimSafetyMargin = 0.55f;
        [Range(0.0f, 0.50f)]
        [SerializeField] private float shotAimVariance = 0.20f;
        [Range(0.0f, 1.0f)]
        [SerializeField] private float windCompensationFactor = 0.88f;
        [Range(0.0f, 0.75f)]
        [SerializeField] private float smashChance = 0.32f;
        [Tooltip("Probability of aiming into open court away from the player's current X position.")]
        [Range(0.0f, 1.0f)]
        [SerializeField] private float openCourtBias = 0.70f;

        [Header("AI Physical Reach & Court Awareness")]
        [SerializeField] private float hitRadiusHorizontal = 1.95f;
        [SerializeField] private float hitMaxHeight = 2.85f;
        [SerializeField] private float hitMinHeight = 0.28f;
        [SerializeField] private float preferredHitHeight = 1.45f;
        [SerializeField] private float letOutOfBoundsMargin = 0.32f;

        private float serveTimer;
        private float trackedShotTime = -999f;
        private float reactionReadyTime;
        private bool shotPlanInitialized;
        private bool intendAccurateReturn = true;
        private float lastHitTime = -999f;
        private float lastAimTargetX;

        public AIDifficulty Difficulty
        {
            get => difficulty;
            set
            {
                difficulty = value;
                if (difficulty != AIDifficulty.Custom)
                {
                    ApplyDifficultyPreset(difficulty);
                }
            }
        }

        public float MoveSpeed
        {
            get => moveSpeed;
            set => moveSpeed = Mathf.Clamp(value, 2.5f, 8.5f);
        }

        public float ReactionDelay
        {
            get => reactionDelay;
            set => reactionDelay = Mathf.Clamp(value, 0f, 0.60f);
        }

        public float ReturnSuccessRate
        {
            get => returnSuccessRate;
            set => returnSuccessRate = Mathf.Clamp01(value);
        }

        public float ShotPowerMultiplier
        {
            get => shotPowerMultiplier;
            set => shotPowerMultiplier = Mathf.Clamp(value, 0.60f, 1.40f);
        }

        public float AimSafetyMargin
        {
            get => aimSafetyMargin;
            set => aimSafetyMargin = Mathf.Clamp(value, 0.20f, 1.10f);
        }

        public float OpenCourtBias
        {
            get => openCourtBias;
            set => openCourtBias = Mathf.Clamp01(value);
        }

        public void Configure(BadmintonGameManager manager, RacketController racket)
        {
            gameManager = manager;
            racketController = racket;
        }

        private void Awake()
        {
            if (applyDifficultyPresetOnAwake && difficulty != AIDifficulty.Custom)
            {
                ApplyDifficultyPreset(difficulty);
            }
        }

        private void OnValidate()
        {
            if (applyDifficultyPresetOnAwake && difficulty != AIDifficulty.Custom)
            {
                ApplyDifficultyPreset(difficulty);
            }
        }

        public void ApplyDifficultyPreset(AIDifficulty preset)
        {
            switch (preset)
            {
                case AIDifficulty.Easy:
                    moveSpeed = 4.65f;
                    reactionDelay = 0.28f;
                    returnSuccessRate = 0.82f;
                    shotPowerMultiplier = 0.92f;
                    aimSafetyMargin = 0.72f;
                    shotAimVariance = 0.26f;
                    windCompensationFactor = 0.76f;
                    smashChance = 0.16f;
                    openCourtBias = 0.45f;
                    hitRadiusHorizontal = 1.85f;
                    break;

                case AIDifficulty.Normal:
                    moveSpeed = 5.45f;
                    reactionDelay = 0.18f;
                    returnSuccessRate = 0.90f;
                    shotPowerMultiplier = 1.00f;
                    aimSafetyMargin = 0.55f;
                    shotAimVariance = 0.20f;
                    windCompensationFactor = 0.88f;
                    smashChance = 0.32f;
                    openCourtBias = 0.70f;
                    hitRadiusHorizontal = 1.95f;
                    break;

                case AIDifficulty.Hard:
                    moveSpeed = 6.35f;
                    reactionDelay = 0.10f;
                    returnSuccessRate = 0.96f;
                    shotPowerMultiplier = 1.08f;
                    aimSafetyMargin = 0.36f;
                    shotAimVariance = 0.14f;
                    windCompensationFactor = 0.95f;
                    smashChance = 0.48f;
                    openCourtBias = 0.88f;
                    hitRadiusHorizontal = 2.05f;
                    break;
            }
        }

        private void Update()
        {
            if (gameManager == null)
            {
                return;
            }

            if (gameManager.CurrentPhase == MatchPhase.ReadyToStart || gameManager.CurrentPhase == MatchPhase.MatchOver)
            {
                shotPlanInitialized = false;
                serveTimer = 0f;
                return;
            }

            if (gameManager.CurrentPhase == MatchPhase.Serving)
            {
                shotPlanInitialized = false;
                lastAimTargetX = 0f;
                HandleServePhase();
                return;
            }

            serveTimer = 0f;

            if (gameManager.CurrentPhase != MatchPhase.Rally)
            {
                shotPlanInitialized = false;
                MoveToward(CourtDimensions.GetReadyPosition(CourtSide.AI));
                return;
            }

            HandleRallyPhase();
        }

        private void HandleServePhase()
        {
            if (gameManager.Score.CurrentServer != CourtSide.AI)
            {
                MoveToward(CourtDimensions.GetServeStandPosition(CourtSide.AI, gameManager.Score.IsServerOnRightBox));
                return;
            }

            if (gameManager.Shuttlecock != null && racketController != null)
            {
                gameManager.Shuttlecock.HoldAtPosition(racketController.ServeAnchor.position, -CourtDimensions.CourtForward);
            }

            serveTimer += Time.deltaTime;
            if (serveTimer >= aiServeDelay)
            {
                serveTimer = 0f;
                PerformAIServe();
            }
        }

        private void PerformAIServe()
        {
            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null)
            {
                return;
            }

            bool rightBox = gameManager.Score.IsServerOnRightBox;
            // AI facing -Z: right box is X < 0; diagonal target on Player side is X > 0.
            // Left box is X > 0; diagonal target on Player side is X < 0.
            float targetXSign = rightBox ? 1f : -1f;
            float safeMinX = 0.65f;
            float safeMaxX = Mathf.Max(safeMinX + 0.25f, CourtDimensions.HalfSinglesWidth - Mathf.Max(0.45f, aimSafetyMargin * 0.85f));
            float targetX = targetXSign * Random.Range(safeMinX, safeMaxX);
            float targetZ = -Random.Range(CourtDimensions.ShortServiceLineZ + 0.90f, CourtDimensions.HalfLength - 1.30f);

            Vector3 target = CourtDimensions.CourtToWorldPoint(new Vector3(targetX, 0f, targetZ));
            Vector3 startPos = shuttle.transform.position;
            float serveFlightTime = 1.52f;
            Vector3 velocity = shuttle.SolveLaunchVelocity(
                startPos,
                target,
                serveFlightTime,
                minNetClearance: 1.88f,
                shotPowerScale: shotPowerMultiplier,
                windCompensationRatio: windCompensationFactor);

            // Verify serve trajectory lands legally inside diagonal service box under actual wind
            shuttle.EvaluateShotTrajectory(startPos, velocity, includeWind: true,
                out Vector3 verifiedLand, out _, out _, out bool hitNet, out bool crossedNet);
            if (!crossedNet || hitNet || !CourtDimensions.IsInServiceBox(verifiedLand, CourtSide.AI, rightBox, singlesOnly: true, lineTolerance: -0.18f))
            {
                Vector3 centerBoxLocal = new Vector3(targetXSign * 1.25f, 0f, -3.85f);
                Vector3 centerBoxTarget = CourtDimensions.CourtToWorldPoint(centerBoxLocal);
                velocity = shuttle.SolveLaunchVelocity(
                    startPos,
                    centerBoxTarget,
                    serveFlightTime,
                    minNetClearance: 1.94f,
                    shotPowerScale: shotPowerMultiplier,
                    windCompensationRatio: 1.0f);
                targetX = centerBoxLocal.x;
            }

            lastAimTargetX = targetX;
            lastHitTime = Time.time;
            racketController?.PlaySwing(false);
            gameManager.ExecuteShot(CourtSide.AI, startPos, velocity, ShotType.Serve);
        }

        private void HandleRallyPhase()
        {
            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null || !shuttle.IsInFlight)
            {
                shotPlanInitialized = false;
                MoveToward(GetDefensiveBasePosition());
                return;
            }

            // After hitting, smoothly return to a balanced defensive base position
            if (!gameManager.CanSideHit(CourtSide.AI))
            {
                shotPlanInitialized = false;
                MoveToward(GetDefensiveBasePosition());
                return;
            }

            // Detect a fresh incoming shot from the Player and apply natural reaction time
            if (!shotPlanInitialized || !Mathf.Approximately(trackedShotTime, gameManager.LastShotTime))
            {
                trackedShotTime = gameManager.LastShotTime;
                shotPlanInitialized = true;
                reactionReadyTime = Time.time + reactionDelay * Random.Range(0.85f, 1.15f);
                intendAccurateReturn = Random.value <= returnSuccessRate;
            }

            Vector3 shuttlePos = shuttle.transform.position;
            Vector3 shuttleVel = shuttle.CurrentVelocity;
            Vector3 shuttleLocal = CourtDimensions.WorldToCourtPoint(shuttlePos);
            Vector3 shuttleVelLocal = CourtDimensions.WorldToCourtDirection(shuttleVel);
            bool headingToAI = shuttleLocal.z > -0.45f || shuttleVelLocal.z > 0.20f;
            if (!headingToAI)
            {
                MoveToward(GetDefensiveBasePosition());
                return;
            }

            // Predict both intercept coordinates at comfortable strike height and final ground landing
            shuttle.PredictInterceptPoint(
                CourtSide.AI,
                preferredHitHeight,
                hitMinHeight,
                hitMaxHeight,
                out Vector3 interceptPos,
                out _,
                out Vector3 predictedLanding);

            Vector3 interceptLocal = CourtDimensions.WorldToCourtPoint(interceptPos);
            Vector3 predictedLandingLocal = CourtDimensions.WorldToCourtPoint(predictedLanding);

            // If shot is falling on player's own side (e.g. hit net), stay at defensive base
            if (predictedLandingLocal.z <= 0.10f && shuttleLocal.z < 0f)
            {
                MoveToward(GetDefensiveBasePosition());
                return;
            }

            // Let clearly out-of-bounds incoming shots drop instead of chasing into the grass
            if (IsClearlyOutOfBoundsOnAISide(predictedLanding))
            {
                MoveToward(GetDefensiveBasePosition());
                return;
            }

            // Human-like reaction delay before sprinting toward predicted intercept point
            if (Time.time < reactionReadyTime)
            {
                MoveToward(GetDefensiveBasePosition(), moveSpeed * 0.45f);
                return;
            }

            // Move smoothly (no teleportation) slightly behind intercept point so AI hits in front of its body
            Vector3 desiredStandLocal = new Vector3(
                Mathf.Clamp(interceptLocal.x, -CourtDimensions.HalfDoublesWidth - 0.15f, CourtDimensions.HalfDoublesWidth + 0.15f),
                0f,
                Mathf.Clamp(interceptLocal.z + 0.22f, 0.72f, CourtDimensions.HalfLength + 0.25f)
            );
            MoveToward(CourtDimensions.CourtToWorldPoint(desiredStandLocal));

            // Prevent consecutive-frame double hits
            if (Time.time - lastHitTime < 0.25f)
            {
                return;
            }

            if (ShouldStrikeShuttleNow(shuttlePos, shuttleVel))
            {
                PerformAIReturn(shuttle, shuttlePos);
            }
        }

        private Vector3 GetDefensiveBasePosition()
        {
            // Cover court center while slightly shading toward the side of AI's previous shot (court-local)
            float shadeX = Mathf.Clamp(lastAimTargetX * 0.22f, -0.55f, 0.55f);
            return CourtDimensions.CourtToWorldPoint(new Vector3(shadeX, 0f, 3.45f));
        }

        private bool IsClearlyOutOfBoundsOnAISide(Vector3 predictedLanding)
        {
            Vector3 localLanding = CourtDimensions.WorldToCourtPoint(predictedLanding);
            if (localLanding.z <= 0.10f)
            {
                return false;
            }

            if (gameManager.IsCurrentShotServe)
            {
                bool inBox = CourtDimensions.IsLocalInServiceBox(
                    localLanding,
                    CourtSide.Player,
                    gameManager.ServeFromRightBox,
                    singlesOnly: true,
                    lineTolerance: letOutOfBoundsMargin);
                return !inBox;
            }

            float outX = CourtDimensions.HalfSinglesWidth + letOutOfBoundsMargin;
            float outZ = CourtDimensions.HalfLength + letOutOfBoundsMargin;
            return Mathf.Abs(localLanding.x) > outX || localLanding.z > outZ;
        }

        private bool ShouldStrikeShuttleNow(Vector3 shuttlePos, Vector3 shuttleVel)
        {
            Vector3 shuttleLocal = CourtDimensions.WorldToCourtPoint(shuttlePos);
            Vector3 aiLocal = CourtDimensions.WorldToCourtPoint(transform.position);

            if (shuttleLocal.z < 0.35f)
            {
                return false;
            }

            if (shuttleLocal.y < hitMinHeight || shuttleLocal.y > hitMaxHeight)
            {
                return false;
            }

            Vector2 flatDelta = new Vector2(shuttleLocal.x - aiLocal.x, shuttleLocal.z - aiLocal.z);
            float flatDist = flatDelta.magnitude;
            if (flatDist > hitRadiusHorizontal)
            {
                return false;
            }

            bool isDescending = shuttleVel.y <= 0.45f;
            bool inSweetHeight = shuttleLocal.y <= 2.05f;
            bool closeEnoughOverhead = flatDist <= 1.05f && shuttleLocal.y <= 2.55f && shuttleLocal.z >= 1.35f;
            bool emergencyLowSave = shuttleLocal.y <= 1.05f;

            return isDescending || inSweetHeight || closeEnoughOverhead || emergencyLowSave;
        }

        private void PerformAIReturn(ShuttlecockPhysics shuttle, Vector3 shuttlePos)
        {
            Vector3 shuttleLocal = CourtDimensions.WorldToCourtPoint(shuttlePos);
            Vector3 playerPosWorld = gameManager.PlayerTransform != null
                ? gameManager.PlayerTransform.position
                : CourtDimensions.GetReadyPosition(CourtSide.Player);
            Vector3 playerLocal = CourtDimensions.WorldToCourtPoint(playerPosWorld);

            ChooseTacticalShot(shuttleLocal, playerLocal, out ShotType chosenShot, out float flightTime, out float minNetClearance, out float targetZ);

            float safeHalfWidth = Mathf.Max(0.85f, CourtDimensions.HalfSinglesWidth - aimSafetyMargin);
            float safeDeepZ = -(CourtDimensions.HalfLength - aimSafetyMargin);
            float safeFrontZ = -Mathf.Max(1.30f, 1.00f + aimSafetyMargin * 0.42f);

            targetZ = Mathf.Clamp(targetZ, safeDeepZ, safeFrontZ);
            float targetX = ChooseTacticalTargetX(playerLocal, safeHalfWidth);

            // Occasional natural unforced error when accuracy roll fails (never wild constant out-of-bounds)
            bool forceRealisticNetClip = false;
            if (!intendAccurateReturn)
            {
                if (Random.value < 0.58f)
                {
                    // Realistic slightly low shot clipping the net tape/mesh
                    forceRealisticNetClip = true;
                    flightTime *= 0.88f;
                }
                else
                {
                    // Realistic narrow miss just outside sideline or backline (0.18~0.42m)
                    if (Random.value < 0.5f)
                    {
                        float sign = targetX >= 0f ? 1f : -1f;
                        targetX = sign * (CourtDimensions.HalfSinglesWidth + Random.Range(0.18f, 0.42f));
                    }
                    else
                    {
                        targetZ = -(CourtDimensions.HalfLength + Random.Range(0.20f, 0.42f));
                    }
                }
            }

            Vector3 targetLocal = new Vector3(targetX, 0f, targetZ);
            Vector3 targetWorld = CourtDimensions.CourtToWorldPoint(targetLocal);
            Vector3 velocity = shuttle.SolveLaunchVelocity(
                shuttlePos,
                targetWorld,
                flightTime,
                minNetClearance,
                shotPowerMultiplier,
                windCompensationFactor);

            if (forceRealisticNetClip)
            {
                // Realistic low shot clipping the upper net mesh/tape (1.28~1.48m at court local Z = 0)
                Vector3 netPointLocal = new Vector3(
                    Mathf.Lerp(shuttleLocal.x, targetLocal.x, 0.5f),
                    Random.Range(1.24f, 1.46f),
                    0f);
                Vector3 netPointWorld = CourtDimensions.CourtToWorldPoint(netPointLocal);
                Vector3 toNet = netPointWorld - shuttlePos;
                float tNet = Mathf.Clamp(toNet.magnitude / 12.5f, 0.22f, 0.65f);
                float gMag = shuttle.GetEffectiveGravityMagnitude();
                velocity = new Vector3(
                    (toNet.x / tNet) * 1.15f,
                    (toNet.y + 0.5f * gMag * tNet * tNet) / tNet,
                    (toNet.z / tNet) * 1.15f);
            }

            // Full physics + wind verification pass for all normal (intended-accurate) returns
            if (intendAccurateReturn)
            {
                shuttle.EvaluateShotTrajectory(
                    shuttlePos,
                    velocity,
                    includeWind: true,
                    out Vector3 predictedLand,
                    out _,
                    out _,
                    out bool hitNet,
                    out bool crossedNet);

                Vector3 predictedLandLocal = CourtDimensions.WorldToCourtPoint(predictedLand);
                bool validPlayerSide = crossedNet && !hitNet && predictedLandLocal.z < -0.55f;
                bool safelyInCourt = CourtDimensions.IsLocalPointInCourt(predictedLandLocal, singlesOnly: true, lineTolerance: -0.25f);

                if (!validPlayerSide || !safelyInCourt)
                {
                    Vector3 saferTargetLocal = new Vector3(
                        Mathf.Clamp(targetLocal.x * 0.76f, -safeHalfWidth * 0.88f, safeHalfWidth * 0.88f),
                        0f,
                        Mathf.Clamp(targetLocal.z, safeDeepZ + 0.30f, safeFrontZ - 0.22f)
                    );
                    Vector3 saferTargetWorld = CourtDimensions.CourtToWorldPoint(saferTargetLocal);
                    float saferClearance = Mathf.Max(minNetClearance, 1.98f);
                    float saferFlightTime = Mathf.Max(flightTime, 1.38f);

                    velocity = shuttle.SolveLaunchVelocity(
                        shuttlePos,
                        saferTargetWorld,
                        saferFlightTime,
                        saferClearance,
                        shotPowerMultiplier,
                        windCompensationRatio: 1.0f);
                    targetX = saferTargetLocal.x;
                }
            }

            lastAimTargetX = targetX;
            lastHitTime = Time.time;
            shotPlanInitialized = false;
            racketController?.PlaySwing(chosenShot == ShotType.Smash);
            gameManager.ExecuteShot(CourtSide.AI, shuttlePos, velocity, chosenShot);
        }

        private void ChooseTacticalShot(
            Vector3 shuttlePos,
            Vector3 playerPos,
            out ShotType chosenShot,
            out float flightTime,
            out float minNetClearance,
            out float targetZ)
        {
            float height = shuttlePos.y;
            float depth = shuttlePos.z;
            bool playerNearNet = playerPos.z > -2.75f;
            bool playerDeepBack = playerPos.z < -4.75f;
            float roll = Random.value;

            // 1. High shuttle in front/mid court -> Attack with Smash, tactical Drop, or Deep Clear
            if (height >= 1.85f && depth < 4.35f)
            {
                if (playerNearNet && roll < 0.42f)
                {
                    chosenShot = ShotType.Clear;
                    targetZ = -Random.Range(4.70f, 5.95f);
                    flightTime = 1.66f;
                    minNetClearance = 2.45f;
                    return;
                }

                if (playerDeepBack && roll < 0.48f)
                {
                    chosenShot = ShotType.Drop;
                    targetZ = -Random.Range(1.45f, 2.55f);
                    flightTime = 1.22f;
                    minNetClearance = 1.76f;
                    return;
                }

                if (roll < smashChance)
                {
                    chosenShot = ShotType.Smash;
                    targetZ = -Random.Range(2.90f, 5.10f);
                    flightTime = difficulty == AIDifficulty.Easy ? 0.96f : (difficulty == AIDifficulty.Normal ? 0.86f : 0.76f);
                    minNetClearance = 1.72f;
                    return;
                }

                if (roll < smashChance + 0.34f)
                {
                    chosenShot = ShotType.Drop;
                    targetZ = -Random.Range(1.50f, 2.65f);
                    flightTime = 1.24f;
                    minNetClearance = 1.78f;
                    return;
                }

                chosenShot = ShotType.Drive;
                targetZ = -Random.Range(3.20f, 5.15f);
                flightTime = 1.20f;
                minNetClearance = 1.84f;
                return;
            }

            // 2. Low/mid shuttle near net -> Lift/Clear over forward player or delicate Net Drop
            if (depth < 2.45f && height < 1.85f)
            {
                float clearProb = playerNearNet ? 0.78f : (playerDeepBack ? 0.35f : 0.58f);
                if (roll < clearProb)
                {
                    chosenShot = ShotType.Clear;
                    targetZ = -Random.Range(4.40f, 5.85f);
                    flightTime = 1.74f;
                    minNetClearance = 2.45f;
                }
                else
                {
                    chosenShot = ShotType.Drop;
                    targetZ = -Random.Range(1.40f, 2.35f);
                    flightTime = 1.20f;
                    minNetClearance = 1.75f;
                }
                return;
            }

            // 3. Deep backcourt shuttle -> Defensive Clear or Tactical Drop
            if (depth >= 4.55f)
            {
                float dropProb = playerDeepBack ? 0.46f : (playerNearNet ? 0.18f : 0.32f);
                if (roll < dropProb)
                {
                    chosenShot = ShotType.Drop;
                    targetZ = -Random.Range(1.60f, 2.85f);
                    flightTime = 1.38f;
                    minNetClearance = 1.86f;
                }
                else
                {
                    chosenShot = ShotType.Clear;
                    targetZ = -Random.Range(4.35f, 5.85f);
                    flightTime = 1.80f;
                    minNetClearance = 2.60f;
                }
                return;
            }

            // 4. Midcourt neutral position -> Adapt depth to open space based on player position
            if (playerNearNet)
            {
                if (roll < 0.65f)
                {
                    chosenShot = ShotType.Clear;
                    targetZ = -Random.Range(4.60f, 5.90f);
                    flightTime = 1.70f;
                    minNetClearance = 2.42f;
                }
                else
                {
                    chosenShot = ShotType.Drive;
                    targetZ = -Random.Range(3.60f, 5.30f);
                    flightTime = 1.22f;
                    minNetClearance = 1.86f;
                }
            }
            else if (playerDeepBack)
            {
                if (roll < 0.52f)
                {
                    chosenShot = ShotType.Drop;
                    targetZ = -Random.Range(1.45f, 2.60f);
                    flightTime = 1.24f;
                    minNetClearance = 1.78f;
                }
                else
                {
                    chosenShot = ShotType.Drive;
                    targetZ = -Random.Range(2.90f, 4.40f);
                    flightTime = 1.22f;
                    minNetClearance = 1.85f;
                }
            }
            else
            {
                if (roll < 0.42f)
                {
                    chosenShot = ShotType.Clear;
                    targetZ = -Random.Range(4.25f, 5.75f);
                    flightTime = 1.72f;
                    minNetClearance = 2.40f;
                }
                else if (roll < 0.74f)
                {
                    chosenShot = ShotType.Drive;
                    targetZ = -Random.Range(3.00f, 4.95f);
                    flightTime = 1.22f;
                    minNetClearance = 1.86f;
                }
                else
                {
                    chosenShot = ShotType.Drop;
                    targetZ = -Random.Range(1.50f, 2.65f);
                    flightTime = 1.24f;
                    minNetClearance = 1.78f;
                }
            }
        }

        private float ChooseTacticalTargetX(Vector3 playerPos, float safeHalfWidth)
        {
            float baseX;

            if (Random.value < openCourtBias)
            {
                // Aim into the open half away from player's current X position (never just straight at player)
                float openSign = playerPos.x >= 0f ? -1f : 1f;
                float minTargetMag = Mathf.Min(safeHalfWidth * 0.40f, 0.75f);
                float maxTargetMag = safeHalfWidth;

                if (difficulty == AIDifficulty.Easy)
                {
                    maxTargetMag = safeHalfWidth * 0.82f;
                }

                baseX = openSign * Random.Range(minTargetMag, maxTargetMag);

                // Ensure meaningful lateral separation from player when player is near center
                if (Mathf.Abs(baseX - playerPos.x) < 0.85f)
                {
                    baseX = Mathf.Clamp(playerPos.x + openSign * Random.Range(0.95f, 1.55f), -safeHalfWidth, safeHalfWidth);
                }
            }
            else
            {
                // Occasional counter-placement / middle-side variation to stay unpredictable
                baseX = Random.Range(-safeHalfWidth * 0.90f, safeHalfWidth * 0.90f);
            }

            baseX += Random.Range(-shotAimVariance, shotAimVariance);
            return Mathf.Clamp(baseX, -safeHalfWidth, safeHalfWidth);
        }

        private void MoveToward(Vector3 worldTarget, float customSpeed = -1f)
        {
            float speed = customSpeed > 0f ? customSpeed : moveSpeed;
            Vector3 localTarget = CourtDimensions.WorldToCourtPoint(worldTarget);
            Vector3 localClamped = new Vector3(
                Mathf.Clamp(localTarget.x, -3.35f, 3.35f),
                0f,
                Mathf.Clamp(localTarget.z, 0.68f, 7.15f)
            );

            Vector3 localCurrent = CourtDimensions.WorldToCourtPoint(transform.position);
            Vector3 nextLocal = Vector3.MoveTowards(localCurrent, localClamped, speed * Time.deltaTime);
            nextLocal.y = 0f;
            transform.position = CourtDimensions.CourtToWorldPoint(nextLocal);
        }
    }
}
