using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Physics;

namespace BadmintonGame.Player
{
    /// <summary>
    /// Player keyboard movement (WASD / Arrow keys), mouse-aimed normal/drop shots,
    /// and dedicated standalone Shift smash control with relaxed trigger window and
    /// real-time smash-ready indicator state.
    /// </summary>
    public class PlayerController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private BadmintonGameManager gameManager;
        [SerializeField] private RacketController racketController;
        [SerializeField] private Transform aimMarker;
        [SerializeField] private Camera mainCamera;

        [Header("Movement (Inspector Tunable)")]
        [Tooltip("Base movement speed (moderately raised since Shift is dedicated to Smash).")]
        [SerializeField] private float moveSpeed = 7.2f;
        [SerializeField] private float minZ = -7.6f;
        [SerializeField] private float maxZ = -0.45f;
        [SerializeField] private float maxX = 3.8f;

        [Header("Normal Hit Timing (Inspector Tunable)")]
        [SerializeField] private float hitRadiusHorizontal = 2.35f;
        [SerializeField] private float hitMaxHeight = 3.15f;
        [SerializeField] private float hitMinHeight = 0.15f;
        [SerializeField] private float swingBufferDuration = 0.30f;

        [Header("Dedicated Shift Smash Settings (Inspector Tunable)")]
        [Tooltip("Relaxed horizontal reach for triggering Shift smash.")]
        [SerializeField] private float smashHitRadiusHorizontal = 2.95f;
        [Tooltip("Minimum shuttle height required to trigger Shift smash.")]
        [SerializeField] private float smashMinHeight = 1.45f;
        [Tooltip("Maximum shuttle height allowed to trigger Shift smash.")]
        [SerializeField] private float smashMaxHeight = 3.55f;
        [Tooltip("Max Z position of shuttle toward net where player can still smash.")]
        [SerializeField] private float smashMaxShuttleZ = 0.45f;
        [Tooltip("Input buffer window when pressing Shift slightly before shuttle enters smash zone.")]
        [SerializeField] private float smashBufferDuration = 0.35f;
        [Tooltip("Fast downward smash flight time (shorter = faster and steeper).")]
        [Range(0.45f, 0.95f)]
        [SerializeField] private float smashFlightTime = 0.62f;
        [SerializeField] private float smashMinNetClearance = 1.62f;

        [Header("Shot Power & Flight Rhythm (Inspector Tunable)")]
        [Range(0.60f, 1.50f)]
        [SerializeField] private float shotPowerMultiplier = 1.0f;
        [Tooltip("Guides player serves inside the legal diagonal service box for beginner-friendly starts.")]
        [SerializeField] private bool assistLegalServeBox = true;
        [SerializeField] private float shortServeFlightTime = 1.32f;
        [SerializeField] private float longServeFlightTime = 1.54f;
        [SerializeField] private float clearFlightTime = 1.68f;
        [SerializeField] private float driveFlightTime = 1.18f;
        [SerializeField] private float dropFlightTime = 1.22f;

        private Vector3 currentAimGroundPos = new Vector3(0f, 0f, 4.5f);
        private float swingBufferTimer = -1f;
        private bool bufferedDropShot;
        private bool swingAnimPlayedForBuffer;
        private float smashBufferTimer = -1f;
        private bool smashAnimPlayedForBuffer;
        private float lastSmashedIncomingShotTime = -999f;
        private MatchPhase lastObservedPhase = MatchPhase.ReadyToStart;
        private float serveReadyTime;

        public Vector3 CurrentAimGroundPos => currentAimGroundPos;
        public bool CanSmashNow { get; private set; }

        public float ShotPowerMultiplier
        {
            get => shotPowerMultiplier;
            set => shotPowerMultiplier = Mathf.Clamp(value, 0.60f, 1.50f);
        }

        public bool AssistLegalServeBox
        {
            get => assistLegalServeBox;
            set => assistLegalServeBox = value;
        }

        public void Configure(BadmintonGameManager manager, RacketController racket, Transform marker, Camera cam = null)
        {
            gameManager = manager;
            racketController = racket;
            aimMarker = marker;
            mainCamera = cam;
        }

        public void SetAimGroundPosition(Vector3 worldGroundPos)
        {
            Vector3 localAim = CourtDimensions.WorldToCourtPoint(worldGroundPos);
            localAim.y = 0f;
            currentAimGroundPos = CourtDimensions.CourtToWorldPoint(localAim);
            if (aimMarker != null)
            {
                aimMarker.position = CourtDimensions.CourtToWorldPoint(new Vector3(localAim.x, 0.02f, localAim.z));
            }
        }

        private void Start()
        {
            if (mainCamera == null)
            {
                mainCamera = Camera.main;
            }

            currentAimGroundPos = CourtDimensions.CourtToWorldPoint(new Vector3(0f, 0f, 4.5f));
            if (aimMarker != null)
            {
                aimMarker.position = CourtDimensions.CourtToWorldPoint(new Vector3(0f, 0.02f, 4.5f));
            }
        }

        private void Update()
        {
            if (gameManager == null)
            {
                CanSmashNow = false;
                return;
            }

            if (gameManager.CurrentPhase != lastObservedPhase)
            {
                lastObservedPhase = gameManager.CurrentPhase;
                if (lastObservedPhase == MatchPhase.Serving)
                {
                    serveReadyTime = Time.time + 0.25f;
                    swingBufferTimer = -1f;
                    smashBufferTimer = -1f;
                    lastSmashedIncomingShotTime = -999f;
                }
            }

            UpdateMouseAim();

            if (gameManager.CurrentPhase == MatchPhase.ReadyToStart || gameManager.CurrentPhase == MatchPhase.MatchOver)
            {
                CanSmashNow = false;
                UpdateAimMarkerVisibility(false);
                return;
            }

            HandleMovement();
            SyncHeldServeShuttle();
            CanSmashNow = EvaluateCanSmashNow();
            HandleShotInput();
            CanSmashNow = EvaluateCanSmashNow();
            UpdateAimMarkerVisibility(true);
        }

        private void HandleMovement()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            Vector2 moveInput = Vector2.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) moveInput.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) moveInput.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) moveInput.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) moveInput.x -= 1f;

            if (moveInput.sqrMagnitude > 1f)
            {
                moveInput.Normalize();
            }

            // Shift sprint removed: Shift is dedicated to Smash while player moves freely with WASD
            // All player movement & clamping runs in the active court's local coordinate frame
            Vector3 localPos = CourtDimensions.WorldToCourtPoint(transform.position);
            localPos += new Vector3(moveInput.x, 0f, moveInput.y) * (moveSpeed * Time.deltaTime);

            float allowedMaxZ = maxZ;
            if (gameManager.CurrentPhase == MatchPhase.Serving)
            {
                // Keep players behind short service line until serve is struck
                allowedMaxZ = -CourtDimensions.ShortServiceLineZ - 0.15f;
            }

            localPos.x = Mathf.Clamp(localPos.x, -maxX, maxX);
            localPos.z = Mathf.Clamp(localPos.z, minZ, allowedMaxZ);
            localPos.y = 0f;
            transform.position = CourtDimensions.CourtToWorldPoint(localPos);
        }

        private void SyncHeldServeShuttle()
        {
            if (gameManager.CurrentPhase != MatchPhase.Serving ||
                gameManager.Score.CurrentServer != CourtSide.Player ||
                gameManager.Shuttlecock == null ||
                racketController == null)
            {
                return;
            }

            gameManager.Shuttlecock.HoldAtPosition(racketController.ServeAnchor.position, CourtDimensions.CourtForward);
        }

        private void UpdateMouseAim()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return;
            }

            if (mainCamera == null)
            {
                mainCamera = Camera.main;
            }
            if (mainCamera == null)
            {
                return;
            }

            Vector2 screenPos = mouse.position.ReadValue();
            Ray ray = mainCamera.ScreenPointToRay(screenPos);
            Plane courtPlane = CourtDimensions.GetCourtFloorPlane();

            if (courtPlane.Raycast(ray, out float enter))
            {
                Vector3 localHit = CourtDimensions.WorldToCourtPoint(ray.GetPoint(enter));
                localHit.x = Mathf.Clamp(localHit.x, -CourtDimensions.HalfSinglesWidth - 0.35f, CourtDimensions.HalfSinglesWidth + 0.35f);
                localHit.z = Mathf.Clamp(localHit.z, 0.55f, CourtDimensions.HalfLength + 0.35f);
                localHit.y = 0f;
                currentAimGroundPos = CourtDimensions.CourtToWorldPoint(localHit);
            }

            if (aimMarker != null)
            {
                Vector3 localAim = CourtDimensions.WorldToCourtPoint(currentAimGroundPos);
                aimMarker.position = CourtDimensions.CourtToWorldPoint(new Vector3(localAim.x, 0.02f, localAim.z));
            }
        }

        private void UpdateAimMarkerVisibility(bool visible)
        {
            if (aimMarker != null && aimMarker.gameObject.activeSelf != visible)
            {
                aimMarker.gameObject.SetActive(visible);
            }
        }

        private bool EvaluateCanSmashNow()
        {
            if (gameManager == null ||
                gameManager.CurrentPhase != MatchPhase.Rally ||
                !gameManager.CanSideHit(CourtSide.Player))
            {
                return false;
            }

            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null || !shuttle.IsInFlight)
            {
                return false;
            }

            Vector3 shuttleLocal = CourtDimensions.WorldToCourtPoint(shuttle.transform.position);
            if (shuttleLocal.z > smashMaxShuttleZ)
            {
                return false;
            }

            if (shuttleLocal.y < smashMinHeight || shuttleLocal.y > smashMaxHeight)
            {
                return false;
            }

            Vector3 playerLocal = CourtDimensions.WorldToCourtPoint(transform.position);
            Vector2 flatDelta = new Vector2(shuttleLocal.x - playerLocal.x, shuttleLocal.z - playerLocal.z);
            return flatDelta.magnitude <= smashHitRadiusHorizontal;
        }

        private void HandleShotInput()
        {
            bool pointerOverUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            Mouse mouse = Mouse.current;
            Keyboard kb = Keyboard.current;

            bool leftPressed = !pointerOverUI && mouse != null && mouse.leftButton.wasPressedThisFrame;
            bool rightPressed = !pointerOverUI && mouse != null && mouse.rightButton.wasPressedThisFrame;
            bool spacePressed = kb != null && kb.spaceKey.wasPressedThisFrame;
            // Edge-triggered standalone Shift key for Smash (never repeats while held)
            bool shiftPressed = kb != null && (kb.leftShiftKey.wasPressedThisFrame || kb.rightShiftKey.wasPressedThisFrame);

            if (gameManager.CurrentPhase == MatchPhase.Serving && gameManager.Score.CurrentServer == CourtSide.Player)
            {
                if (Time.time >= serveReadyTime && (leftPressed || spacePressed || rightPressed))
                {
                    PerformServe(rightPressed);
                }
                return;
            }

            // Dedicated standalone Shift Smash (works simultaneously with WASD movement)
            if (shiftPressed)
            {
                bool alreadyUsedForThisIncomingBall = Mathf.Approximately(lastSmashedIncomingShotTime, gameManager.LastShotTime);
                if (!alreadyUsedForThisIncomingBall)
                {
                    smashBufferTimer = smashBufferDuration;
                    smashAnimPlayedForBuffer = false;
                }
            }

            if (smashBufferTimer >= 0f)
            {
                smashBufferTimer -= Time.deltaTime;
                if (TryPerformSmash())
                {
                    smashBufferTimer = -1f;
                    swingBufferTimer = -1f;
                    smashAnimPlayedForBuffer = false;
                    return;
                }
                else if (!smashAnimPlayedForBuffer)
                {
                    racketController?.PlaySwing(true);
                    smashAnimPlayedForBuffer = true;
                }
            }

            // Normal hit (Left Click / Space) and Short Drop Shot (Right Click) - no longer triggers Smash
            if (leftPressed || spacePressed)
            {
                swingBufferTimer = swingBufferDuration;
                bufferedDropShot = false;
                swingAnimPlayedForBuffer = false;
            }
            else if (rightPressed)
            {
                swingBufferTimer = swingBufferDuration;
                bufferedDropShot = true;
                swingAnimPlayedForBuffer = false;
            }

            if (swingBufferTimer >= 0f)
            {
                swingBufferTimer -= Time.deltaTime;
                if (TryPerformRallyHit(bufferedDropShot))
                {
                    swingBufferTimer = -1f;
                    swingAnimPlayedForBuffer = false;
                }
                else if (!swingAnimPlayedForBuffer)
                {
                    racketController?.PlaySwing(false);
                    swingAnimPlayedForBuffer = true;
                }
            }
        }

        public bool PerformServe(bool shortServe)
        {
            if (gameManager == null ||
                gameManager.CurrentPhase != MatchPhase.Serving ||
                gameManager.Score.CurrentServer != CourtSide.Player)
            {
                return false;
            }

            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null)
            {
                return false;
            }

            Vector3 startPos = shuttle.transform.position;
            bool rightBox = gameManager.Score.IsServerOnRightBox;
            float diagonalSign = rightBox ? -1f : 1f;

            Vector3 localTarget = CourtDimensions.WorldToCourtPoint(currentAimGroundPos);
            if (shortServe)
            {
                localTarget = new Vector3(diagonalSign * 1.15f, 0f, CourtDimensions.ShortServiceLineZ + 0.85f);
            }
            else if (assistLegalServeBox)
            {
                float absX = Mathf.Clamp(Mathf.Abs(localTarget.x), 0.55f, CourtDimensions.HalfSinglesWidth - 0.40f);
                localTarget.x = diagonalSign * absX;
                localTarget.z = Mathf.Clamp(localTarget.z, CourtDimensions.ShortServiceLineZ + 0.65f, CourtDimensions.HalfLength - 0.65f);
                localTarget.y = 0f;
            }
            else
            {
                localTarget.z = Mathf.Clamp(localTarget.z, CourtDimensions.ShortServiceLineZ + 0.35f, CourtDimensions.HalfLength - 0.25f);
                localTarget.y = 0f;
            }

            Vector3 target = CourtDimensions.CourtToWorldPoint(localTarget);
            float flightTime = shortServe ? shortServeFlightTime : longServeFlightTime;
            Vector3 velocity = shuttle.SolveLaunchVelocity(
                startPos,
                target,
                flightTime,
                minNetClearance: 1.88f,
                shotPowerScale: shotPowerMultiplier,
                windCompensationRatio: 0f);

            racketController?.PlaySwing(false);
            gameManager.ExecuteShot(CourtSide.Player, startPos, velocity, ShotType.Serve);
            return true;
        }

        /// <summary>
        /// Dedicated Shift Smash aimed toward the current mouse cursor ground target with
        /// noticeably faster speed and steeper downward attack angle.
        /// </summary>
        public bool TryPerformSmash()
        {
            if (!EvaluateCanSmashNow())
            {
                return false;
            }

            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            Vector3 shuttlePos = shuttle.transform.position;

            // Aim smash directly toward mouse cursor direction inside aggressive attacking zone (court-local)
            Vector3 localTarget = CourtDimensions.WorldToCourtPoint(currentAimGroundPos);
            localTarget.x = Mathf.Clamp(localTarget.x, -CourtDimensions.HalfSinglesWidth - 0.15f, CourtDimensions.HalfSinglesWidth + 0.15f);
            localTarget.z = Mathf.Clamp(localTarget.z, 1.85f, 5.75f);
            localTarget.y = 0f;
            Vector3 target = CourtDimensions.CourtToWorldPoint(localTarget);

            Vector3 velocity = shuttle.SolveLaunchVelocity(
                shuttlePos,
                target,
                smashFlightTime,
                smashMinNetClearance,
                shotPowerScale: shotPowerMultiplier,
                windCompensationRatio: 0f);

            // Prevent repeated smash on the same incoming shot
            lastSmashedIncomingShotTime = gameManager.LastShotTime;

            if (!smashAnimPlayedForBuffer)
            {
                racketController?.PlaySwing(true);
            }
            gameManager.ExecuteShot(CourtSide.Player, shuttlePos, velocity, ShotType.Smash);
            return true;
        }

        public bool TryPerformRallyHit(bool dropShot)
        {
            if (gameManager == null || !gameManager.CanSideHit(CourtSide.Player))
            {
                return false;
            }

            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null || !shuttle.IsInFlight)
            {
                return false;
            }

            Vector3 shuttlePos = shuttle.transform.position;
            Vector3 shuttleLocal = CourtDimensions.WorldToCourtPoint(shuttlePos);
            if (shuttleLocal.z > 0.25f)
            {
                return false;
            }

            Vector3 playerLocal = CourtDimensions.WorldToCourtPoint(transform.position);
            Vector2 flatDelta = new Vector2(shuttleLocal.x - playerLocal.x, shuttleLocal.z - playerLocal.z);
            if (flatDelta.magnitude > hitRadiusHorizontal)
            {
                return false;
            }

            if (shuttleLocal.y < hitMinHeight || shuttleLocal.y > hitMaxHeight)
            {
                return false;
            }

            Vector3 localTarget = CourtDimensions.WorldToCourtPoint(currentAimGroundPos);
            localTarget.y = 0f;
            ShotType shotType;
            float flightTime;
            float minNetClearance;

            if (dropShot)
            {
                shotType = ShotType.Drop;
                localTarget.z = Mathf.Clamp(localTarget.z, 1.15f, 2.75f);
                flightTime = dropFlightTime;
                minNetClearance = 1.76f;
            }
            else if (localTarget.z >= 4.0f)
            {
                shotType = ShotType.Clear;
                flightTime = clearFlightTime;
                minNetClearance = 2.45f;
            }
            else
            {
                shotType = ShotType.Drive;
                flightTime = driveFlightTime;
                minNetClearance = 1.86f;
            }

            Vector3 target = CourtDimensions.CourtToWorldPoint(localTarget);
            Vector3 velocity = shuttle.SolveLaunchVelocity(
                shuttlePos,
                target,
                flightTime,
                minNetClearance,
                shotPowerScale: shotPowerMultiplier,
                windCompensationRatio: 0f);

            if (!swingAnimPlayedForBuffer)
            {
                racketController?.PlaySwing(false);
            }
            gameManager.ExecuteShot(CourtSide.Player, shuttlePos, velocity, shotType);
            return true;
        }
    }
}
