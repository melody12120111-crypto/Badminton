using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Physics;

namespace BadmintonGame.Player
{
    /// <summary>
    /// Player keyboard movement (Unity Input System) and mouse-aimed racket swing control.
    /// </summary>
    public class PlayerController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private BadmintonGameManager gameManager;
        [SerializeField] private RacketController racketController;
        [SerializeField] private Transform aimMarker;
        [SerializeField] private Camera mainCamera;

        [Header("Movement")]
        [SerializeField] private float moveSpeed = 5.8f;
        [SerializeField] private float sprintMultiplier = 1.35f;
        [SerializeField] private float minZ = -7.6f;
        [SerializeField] private float maxZ = -0.45f;
        [SerializeField] private float maxX = 3.8f;

        [Header("Hitting")]
        [SerializeField] private float hitRadiusHorizontal = 2.15f;
        [SerializeField] private float hitMaxHeight = 2.95f;
        [SerializeField] private float hitMinHeight = 0.20f;
        [SerializeField] private float swingBufferDuration = 0.20f;

        private Vector3 currentAimGroundPos = new Vector3(0f, 0f, 4.5f);
        private float swingBufferTimer = -1f;
        private bool bufferedDropShot;
        private MatchPhase lastObservedPhase = MatchPhase.ReadyToStart;
        private float serveReadyTime;

        public Vector3 CurrentAimGroundPos => currentAimGroundPos;

        public void Configure(BadmintonGameManager manager, RacketController racket, Transform marker, Camera cam = null)
        {
            gameManager = manager;
            racketController = racket;
            aimMarker = marker;
            mainCamera = cam;
        }

        private void Start()
        {
            if (mainCamera == null)
            {
                mainCamera = Camera.main;
            }
        }

        private void Update()
        {
            if (gameManager == null)
            {
                return;
            }

            if (gameManager.CurrentPhase != lastObservedPhase)
            {
                lastObservedPhase = gameManager.CurrentPhase;
                if (lastObservedPhase == MatchPhase.Serving)
                {
                    serveReadyTime = Time.time + 0.25f;
                }
            }

            UpdateMouseAim();

            if (gameManager.CurrentPhase == MatchPhase.ReadyToStart || gameManager.CurrentPhase == MatchPhase.MatchOver)
            {
                UpdateAimMarkerVisibility(false);
                return;
            }

            HandleMovement();
            SyncHeldServeShuttle();
            HandleShotInput();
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

            bool isSprinting = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            float speed = moveSpeed * (isSprinting ? sprintMultiplier : 1f);

            Vector3 pos = transform.position + new Vector3(moveInput.x, 0f, moveInput.y) * (speed * Time.deltaTime);

            float allowedMaxZ = maxZ;
            if (gameManager.CurrentPhase == MatchPhase.Serving)
            {
                // Keep players behind short service line until serve is struck
                allowedMaxZ = -CourtDimensions.ShortServiceLineZ - 0.15f;
            }

            pos.x = Mathf.Clamp(pos.x, -maxX, maxX);
            pos.z = Mathf.Clamp(pos.z, minZ, allowedMaxZ);
            pos.y = 0f;
            transform.position = pos;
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

            gameManager.Shuttlecock.HoldAtPosition(racketController.ServeAnchor.position, Vector3.forward);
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
            Plane courtPlane = new Plane(Vector3.up, Vector3.zero);

            if (courtPlane.Raycast(ray, out float enter))
            {
                Vector3 hit = ray.GetPoint(enter);
                hit.x = Mathf.Clamp(hit.x, -CourtDimensions.HalfSinglesWidth - 0.25f, CourtDimensions.HalfSinglesWidth + 0.25f);
                hit.z = Mathf.Clamp(hit.z, 0.55f, CourtDimensions.HalfLength + 0.25f);
                hit.y = 0f;
                currentAimGroundPos = hit;
            }

            if (aimMarker != null)
            {
                aimMarker.position = new Vector3(currentAimGroundPos.x, 0.02f, currentAimGroundPos.z);
            }
        }

        private void UpdateAimMarkerVisibility(bool visible)
        {
            if (aimMarker != null && aimMarker.gameObject.activeSelf != visible)
            {
                aimMarker.gameObject.SetActive(visible);
            }
        }

        private void HandleShotInput()
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return;
            }

            Mouse mouse = Mouse.current;
            Keyboard kb = Keyboard.current;

            bool leftPressed = mouse != null && mouse.leftButton.wasPressedThisFrame;
            bool rightPressed = mouse != null && mouse.rightButton.wasPressedThisFrame;
            bool spacePressed = kb != null && kb.spaceKey.wasPressedThisFrame;

            if (gameManager.CurrentPhase == MatchPhase.Serving && gameManager.Score.CurrentServer == CourtSide.Player)
            {
                if (Time.time >= serveReadyTime && (leftPressed || spacePressed || rightPressed))
                {
                    PerformServe(rightPressed);
                }
                return;
            }

            if (leftPressed || spacePressed)
            {
                swingBufferTimer = swingBufferDuration;
                bufferedDropShot = false;
            }
            else if (rightPressed)
            {
                swingBufferTimer = swingBufferDuration;
                bufferedDropShot = true;
            }

            if (swingBufferTimer >= 0f)
            {
                swingBufferTimer -= Time.deltaTime;
                if (TryPerformRallyHit(bufferedDropShot))
                {
                    swingBufferTimer = -1f;
                }
            }
        }

        private void PerformServe(bool shortServe)
        {
            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null)
            {
                return;
            }

            Vector3 startPos = shuttle.transform.position;
            bool rightBox = gameManager.Score.IsServerOnRightBox;

            // Use mouse aim X/Z, gently nudged toward valid diagonal service box if close, or exact aim
            Vector3 target = currentAimGroundPos;
            if (shortServe)
            {
                float dirX = rightBox ? -1.1f : 1.1f;
                target = new Vector3(dirX, 0f, CourtDimensions.ShortServiceLineZ + 0.55f);
            }
            else
            {
                target.z = Mathf.Clamp(target.z, CourtDimensions.ShortServiceLineZ + 0.35f, CourtDimensions.HalfLength - 0.25f);
            }

            float flightTime = shortServe ? 1.05f : 1.38f;
            Vector3 velocity = shuttle.SolveLaunchVelocity(startPos, target, flightTime, minNetClearance: 1.70f);

            racketController?.PlaySwing(false);
            gameManager.ExecuteShot(CourtSide.Player, startPos, velocity, ShotType.Serve);
        }

        private bool TryPerformRallyHit(bool dropShot)
        {
            if (!gameManager.CanSideHit(CourtSide.Player))
            {
                return false;
            }

            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null || !shuttle.IsInFlight)
            {
                return false;
            }

            Vector3 shuttlePos = shuttle.transform.position;
            if (shuttlePos.z > 0.15f)
            {
                return false;
            }

            Vector2 flatDelta = new Vector2(shuttlePos.x - transform.position.x, shuttlePos.z - transform.position.z);
            if (flatDelta.magnitude > hitRadiusHorizontal)
            {
                return false;
            }

            if (shuttlePos.y < hitMinHeight || shuttlePos.y > hitMaxHeight)
            {
                return false;
            }

            Vector3 target = currentAimGroundPos;
            ShotType shotType;
            float flightTime;
            float minNetClearance;
            bool isOverhead = shuttlePos.y >= 1.80f;

            if (dropShot)
            {
                shotType = ShotType.Drop;
                target.z = Mathf.Clamp(target.z, 0.85f, 2.55f);
                flightTime = 0.88f;
                minNetClearance = 1.62f;
            }
            else if (isOverhead && target.z < 5.2f)
            {
                shotType = ShotType.Smash;
                target.z = Mathf.Clamp(target.z, 2.2f, 5.4f);
                flightTime = 0.44f;
                minNetClearance = 1.58f;
            }
            else if (target.z >= 4.2f)
            {
                shotType = ShotType.Clear;
                flightTime = 1.35f;
                minNetClearance = 2.25f;
            }
            else
            {
                shotType = ShotType.Drive;
                flightTime = 0.68f;
                minNetClearance = 1.65f;
            }

            Vector3 velocity = shuttle.SolveLaunchVelocity(shuttlePos, target, flightTime, minNetClearance);
            racketController?.PlaySwing(shotType == ShotType.Smash);
            gameManager.ExecuteShot(CourtSide.Player, shuttlePos, velocity, shotType);
            return true;
        }
    }
}
