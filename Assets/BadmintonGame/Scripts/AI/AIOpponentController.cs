using UnityEngine;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Physics;
using BadmintonGame.Player;

namespace BadmintonGame.AI
{
    /// <summary>
    /// AI opponent that predicts shuttlecock landing coordinates, positions on its half-court,
    /// serves legally into the diagonal box, and returns varied badminton shots.
    /// </summary>
    public class AIOpponentController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private BadmintonGameManager gameManager;
        [SerializeField] private RacketController racketController;

        [Header("AI Movement & Skill")]
        [SerializeField] private float moveSpeed = 5.1f;
        [SerializeField] private float hitRadiusHorizontal = 1.85f;
        [SerializeField] private float hitMaxHeight = 2.95f;
        [SerializeField] private float hitMinHeight = 0.25f;
        [SerializeField] private float aiServeDelay = 1.15f;
        [SerializeField] private float shotAimVariance = 0.35f;

        private float serveTimer;

        public void Configure(BadmintonGameManager manager, RacketController racket)
        {
            gameManager = manager;
            racketController = racket;
        }

        private void Update()
        {
            if (gameManager == null)
            {
                return;
            }

            if (gameManager.CurrentPhase == MatchPhase.Serving)
            {
                HandleServePhase();
                return;
            }

            serveTimer = 0f;

            if (gameManager.CurrentPhase != MatchPhase.Rally)
            {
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
                gameManager.Shuttlecock.HoldAtPosition(racketController.ServeAnchor.position, Vector3.back);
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
            float targetX = targetXSign * Random.Range(0.75f, 1.95f);
            float targetZ = -Random.Range(CourtDimensions.ShortServiceLineZ + 0.8f, CourtDimensions.HalfLength - 0.8f);

            Vector3 target = new Vector3(targetX, 0f, targetZ);
            Vector3 startPos = shuttle.transform.position;
            Vector3 velocity = shuttle.SolveLaunchVelocity(startPos, target, 1.35f, minNetClearance: 1.72f);

            racketController?.PlaySwing(false);
            gameManager.ExecuteShot(CourtSide.AI, startPos, velocity, ShotType.Serve);
        }

        private void HandleRallyPhase()
        {
            ShuttlecockPhysics shuttle = gameManager.Shuttlecock;
            if (shuttle == null || !shuttle.IsInFlight)
            {
                MoveToward(CourtDimensions.GetReadyPosition(CourtSide.AI));
                return;
            }

            Vector3 shuttlePos = shuttle.transform.position;
            Vector3 shuttleVel = shuttle.CurrentVelocity;
            bool headingToAI = gameManager.CanSideHit(CourtSide.AI) && (shuttlePos.z > -0.6f || shuttleVel.z > 0.25f);

            if (!headingToAI)
            {
                MoveToward(CourtDimensions.GetReadyPosition(CourtSide.AI));
                return;
            }

            Vector3 predicted = shuttle.PredictLandingPosition(3.5f, 0.03f);
            Vector3 desiredStand = new Vector3(
                Mathf.Clamp(predicted.x, -CourtDimensions.HalfDoublesWidth - 0.35f, CourtDimensions.HalfDoublesWidth + 0.35f),
                0f,
                Mathf.Clamp(predicted.z, 0.65f, CourtDimensions.HalfLength + 0.45f)
            );
            MoveToward(desiredStand);

            if (shuttlePos.z >= 0.08f)
            {
                Vector2 flatDelta = new Vector2(shuttlePos.x - transform.position.x, shuttlePos.z - transform.position.z);
                if (flatDelta.magnitude <= hitRadiusHorizontal && shuttlePos.y >= hitMinHeight && shuttlePos.y <= hitMaxHeight)
                {
                    PerformAIReturn(shuttle, shuttlePos);
                }
            }
        }

        private void PerformAIReturn(ShuttlecockPhysics shuttle, Vector3 shuttlePos)
        {
            ShotType chosenShot;
            float flightTime;
            float minNetClearance;
            float targetZ;

            float roll = Random.value;
            if (shuttlePos.y >= 1.85f && shuttlePos.z < 4.5f && roll < 0.55f)
            {
                chosenShot = ShotType.Smash;
                targetZ = -Random.Range(2.4f, 4.9f);
                flightTime = 0.48f;
                minNetClearance = 1.60f;
            }
            else if (roll < 0.32f)
            {
                chosenShot = ShotType.Drop;
                targetZ = -Random.Range(1.05f, 2.35f);
                flightTime = 0.90f;
                minNetClearance = 1.64f;
            }
            else if (roll < 0.65f)
            {
                chosenShot = ShotType.Drive;
                targetZ = -Random.Range(3.2f, 5.4f);
                flightTime = 0.72f;
                minNetClearance = 1.68f;
            }
            else
            {
                chosenShot = ShotType.Clear;
                targetZ = -Random.Range(5.1f, 6.35f);
                flightTime = 1.38f;
                minNetClearance = 2.25f;
            }

            float targetX = Random.Range(-CourtDimensions.HalfSinglesWidth + 0.35f, CourtDimensions.HalfSinglesWidth - 0.35f);
            targetX += Random.Range(-shotAimVariance, shotAimVariance);
            targetX = Mathf.Clamp(targetX, -CourtDimensions.HalfSinglesWidth + 0.15f, CourtDimensions.HalfSinglesWidth - 0.15f);

            Vector3 target = new Vector3(targetX, 0f, targetZ);
            Vector3 velocity = shuttle.SolveLaunchVelocity(shuttlePos, target, flightTime, minNetClearance);

            racketController?.PlaySwing(chosenShot == ShotType.Smash);
            gameManager.ExecuteShot(CourtSide.AI, shuttlePos, velocity, chosenShot);
        }

        private void MoveToward(Vector3 worldTarget)
        {
            Vector3 clamped = new Vector3(
                Mathf.Clamp(worldTarget.x, -3.55f, 3.55f),
                0f,
                Mathf.Clamp(worldTarget.z, 0.65f, 7.35f)
            );

            Vector3 current = transform.position;
            Vector3 next = Vector3.MoveTowards(current, clamped, moveSpeed * Time.deltaTime);
            next.y = 0f;
            transform.position = next;
        }
    }
}
