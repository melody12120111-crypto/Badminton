using System;
using System.Collections;
using UnityEngine;
using BadmintonGame.Environment;
using BadmintonGame.Physics;

namespace BadmintonGame.Core
{
    /// <summary>
    /// Central match controller managing game lifecycle (Start, Serve, Rally, PointOver, MatchOver, Restart),
    /// rule validation (net, out, service box), and landing indicator updates.
    /// </summary>
    public class BadmintonGameManager : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private ShuttlecockPhysics shuttlecock;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private Transform aiTransform;
        [SerializeField] private Transform shuttleServeAnchorPlayer;
        [SerializeField] private Transform shuttleServeAnchorAI;
        [SerializeField] private Transform landingIndicator;

        [Header("Match Rules")]
        [SerializeField] private ScoreManager scoreManager = new ScoreManager();
        [SerializeField] private float pointResetDelay = 1.6f;

        private Coroutine pointTransitionRoutine;
        private CourtSide lastHitter;
        private bool isCurrentShotServe;
        private bool serveFromRightBox;
        private bool pointResolvedThisRally;
        private LandingIndicatorVisual landingIndicatorVisual;

        public MatchPhase CurrentPhase { get; private set; } = MatchPhase.ReadyToStart;
        public CourtSide LastHitter => lastHitter;
        public ScoreManager Score => scoreManager;
        public ShuttlecockPhysics Shuttlecock => shuttlecock;
        public int CurrentRallyHitCount { get; private set; }
        public float LastShotTime { get; private set; }
        public bool IsCurrentShotServe => isCurrentShotServe;
        public bool ServeFromRightBox => serveFromRightBox;
        public Transform PlayerTransform => playerTransform;
        public Transform AITransform => aiTransform;

        public event Action<MatchPhase> OnPhaseChanged;
        public event Action<CourtSide, string, Vector3> OnPointScored;
        public event Action<CourtSide> OnMatchEnded;
        public event Action<CourtSide, ShotType, Vector3, Vector3> OnShotExecuted;

        public void ConfigureReferences(
            ShuttlecockPhysics shuttle,
            Transform player,
            Transform ai,
            Transform playerServeAnchor,
            Transform aiServeAnchor,
            Transform landingMarker = null)
        {
            shuttlecock = shuttle;
            playerTransform = player;
            aiTransform = ai;
            shuttleServeAnchorPlayer = playerServeAnchor;
            shuttleServeAnchorAI = aiServeAnchor;
            landingIndicator = landingMarker;
        }

        private void OnEnable()
        {
            if (shuttlecock != null)
            {
                shuttlecock.OnLanded -= HandleShuttleLanded;
                shuttlecock.OnLanded += HandleShuttleLanded;
            }
        }

        private void OnDisable()
        {
            if (shuttlecock != null)
            {
                shuttlecock.OnLanded -= HandleShuttleLanded;
            }
        }

        private void Start()
        {
            if (shuttlecock != null)
            {
                shuttlecock.OnLanded -= HandleShuttleLanded;
                shuttlecock.OnLanded += HandleShuttleLanded;
            }

            if (landingIndicator != null)
            {
                landingIndicatorVisual = landingIndicator.GetComponent<LandingIndicatorVisual>();
                if (landingIndicatorVisual == null)
                {
                    landingIndicatorVisual = landingIndicator.gameObject.AddComponent<LandingIndicatorVisual>();
                }
            }

            PrepareMatchIdle();
        }

        private void Update()
        {
            UpdateLandingIndicator();
        }

        public void PrepareMatchIdle()
        {
            if (pointTransitionRoutine != null)
            {
                StopCoroutine(pointTransitionRoutine);
                pointTransitionRoutine = null;
            }

            CurrentRallyHitCount = 0;
            isCurrentShotServe = false;
            pointResolvedThisRally = false;
            lastHitter = CourtSide.Player;
            LastShotTime = Time.time;

            scoreManager.ResetMatch(CourtSide.Player);
            PositionPlayersForServe();
            HoldShuttleForServer();
            SetPhase(MatchPhase.ReadyToStart);
        }

        public void StartMatch()
        {
            if (pointTransitionRoutine != null)
            {
                StopCoroutine(pointTransitionRoutine);
                pointTransitionRoutine = null;
            }

            scoreManager.ResetMatch(CourtSide.Player);
            BeginServePhase();
        }

        public void RestartMatch()
        {
            StartMatch();
        }

        private void BeginServePhase()
        {
            CurrentRallyHitCount = 0;
            isCurrentShotServe = false;
            pointResolvedThisRally = false;
            LastShotTime = Time.time;
            PositionPlayersForServe();
            HoldShuttleForServer();
            SetPhase(MatchPhase.Serving);
        }

        private void PositionPlayersForServe()
        {
            bool rightBox = scoreManager.IsServerOnRightBox;
            if (playerTransform != null)
            {
                playerTransform.position = CourtDimensions.GetServeStandPosition(CourtSide.Player, rightBox);
                playerTransform.rotation = CourtDimensions.GetSideFacingRotation(CourtSide.Player);
            }

            if (aiTransform != null)
            {
                aiTransform.position = CourtDimensions.GetServeStandPosition(CourtSide.AI, rightBox);
                aiTransform.rotation = CourtDimensions.GetSideFacingRotation(CourtSide.AI);
            }
        }

        private void HoldShuttleForServer()
        {
            if (shuttlecock == null)
            {
                return;
            }

            if (scoreManager.CurrentServer == CourtSide.Player)
            {
                Vector3 pos = shuttleServeAnchorPlayer != null
                    ? shuttleServeAnchorPlayer.position
                    : (playerTransform != null
                        ? playerTransform.position + CourtDimensions.CourtToWorldDirection(new Vector3(0.35f, 1.05f, 0.45f))
                        : CourtDimensions.CourtToWorldPoint(new Vector3(1.1f, 1.05f, -2.4f)));
                shuttlecock.HoldAtPosition(pos, CourtDimensions.CourtForward);
            }
            else
            {
                Vector3 pos = shuttleServeAnchorAI != null
                    ? shuttleServeAnchorAI.position
                    : (aiTransform != null
                        ? aiTransform.position + CourtDimensions.CourtToWorldDirection(new Vector3(-0.35f, 1.05f, -0.45f))
                        : CourtDimensions.CourtToWorldPoint(new Vector3(-1.1f, 1.05f, 2.4f)));
                shuttlecock.HoldAtPosition(pos, -CourtDimensions.CourtForward);
            }
        }

        public bool CanSideHit(CourtSide side)
        {
            if (CurrentPhase == MatchPhase.Serving)
            {
                return side == scoreManager.CurrentServer;
            }

            if (CurrentPhase == MatchPhase.Rally)
            {
                return side != lastHitter;
            }

            return false;
        }

        public void ExecuteShot(CourtSide hitter, Vector3 hitStartPosition, Vector3 launchVelocity, ShotType shotType)
        {
            if (!CanSideHit(hitter) || shuttlecock == null)
            {
                return;
            }

            if (CurrentPhase == MatchPhase.Serving)
            {
                isCurrentShotServe = true;
                serveFromRightBox = scoreManager.IsServerOnRightBox;
                CurrentRallyHitCount = 1;
                SetPhase(MatchPhase.Rally);
            }
            else
            {
                isCurrentShotServe = false;
                CurrentRallyHitCount++;
            }

            lastHitter = hitter;
            LastShotTime = Time.time;
            shuttlecock.Launch(hitStartPosition, launchVelocity, shotType == ShotType.Smash);
            OnShotExecuted?.Invoke(hitter, shotType, hitStartPosition, launchVelocity);
        }

        private void HandleShuttleLanded(Vector3 landingPos)
        {
            if (CurrentPhase != MatchPhase.Rally || pointResolvedThisRally)
            {
                return;
            }

            pointResolvedThisRally = true;

            CourtSide landingSide = CourtDimensions.GetSideOfPoint(landingPos);
            CourtSide opponent = lastHitter == CourtSide.Player ? CourtSide.AI : CourtSide.Player;

            CourtSide pointWinner;
            string reason;

            if (landingSide == lastHitter)
            {
                pointWinner = opponent;
                reason = shuttlecock != null && shuttlecock.HitNetThisShot
                    ? "掛網失誤 (Net Fault)"
                    : "未過網失誤 (Fault)";
            }
            else if (isCurrentShotServe)
            {
                bool inServiceBox = CourtDimensions.IsInServiceBox(landingPos, lastHitter, serveFromRightBox, singlesOnly: true);
                if (inServiceBox)
                {
                    pointWinner = lastHitter;
                    reason = "發球得分 (Service Ace)";
                }
                else
                {
                    pointWinner = opponent;
                    reason = "發球出界 / 失誤 (Service Fault)";
                }
            }
            else
            {
                bool inCourt = CourtDimensions.IsPointInCourt(landingPos, singlesOnly: true);
                if (inCourt)
                {
                    pointWinner = lastHitter;
                    reason = "界內得分 (In)";
                }
                else
                {
                    pointWinner = opponent;
                    reason = "出界 (Out)";
                }
            }

            scoreManager.AwardPoint(pointWinner);
            SetPhase(MatchPhase.PointOver);
            OnPointScored?.Invoke(pointWinner, reason, landingPos);

            if (pointTransitionRoutine != null)
            {
                StopCoroutine(pointTransitionRoutine);
            }
            pointTransitionRoutine = StartCoroutine(TransitionAfterPointCoroutine());
        }

        private IEnumerator TransitionAfterPointCoroutine()
        {
            yield return new WaitForSeconds(pointResetDelay);
            pointTransitionRoutine = null;

            if (scoreManager.IsMatchOver)
            {
                SetPhase(MatchPhase.MatchOver);
                OnMatchEnded?.Invoke(scoreManager.Winner);
            }
            else
            {
                BeginServePhase();
            }
        }

        private void UpdateLandingIndicator()
        {
            if (landingIndicator == null || shuttlecock == null)
            {
                return;
            }

            bool show = CurrentPhase == MatchPhase.Rally && shuttlecock.IsInFlight;
            if (landingIndicator.gameObject.activeSelf != show)
            {
                landingIndicator.gameObject.SetActive(show);
            }

            if (show)
            {
                if (shuttlecock.PredictLandingDetails(out Vector3 predicted, out float timeToLand, out _, out _))
                {
                    bool landingOnPlayerSide = CourtDimensions.GetSideOfPoint(predicted) == CourtSide.Player;
                    bool isInBounds = isCurrentShotServe
                        ? CourtDimensions.IsInServiceBox(predicted, lastHitter, serveFromRightBox, singlesOnly: true)
                        : CourtDimensions.IsPointInCourt(predicted, singlesOnly: true);

                    if (landingIndicatorVisual != null)
                    {
                        landingIndicatorVisual.UpdateIndicator(predicted, timeToLand, landingOnPlayerSide, isInBounds);
                    }
                    else
                    {
                        landingIndicator.position = new Vector3(predicted.x, CourtDimensions.CourtFloorY + 0.018f, predicted.z);
                    }
                }
            }
        }

        private void SetPhase(MatchPhase phase)
        {
            CurrentPhase = phase;
            OnPhaseChanged?.Invoke(phase);
        }
    }
}
