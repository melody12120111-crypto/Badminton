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

        public MatchPhase CurrentPhase { get; private set; } = MatchPhase.ReadyToStart;
        public CourtSide LastHitter => lastHitter;
        public ScoreManager Score => scoreManager;
        public ShuttlecockPhysics Shuttlecock => shuttlecock;

        public event Action<MatchPhase> OnPhaseChanged;
        public event Action<CourtSide, string, Vector3> OnPointScored;
        public event Action<CourtSide> OnMatchEnded;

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
                playerTransform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
            }

            if (aiTransform != null)
            {
                aiTransform.position = CourtDimensions.GetServeStandPosition(CourtSide.AI, rightBox);
                aiTransform.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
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
                    : (playerTransform != null ? playerTransform.position + new Vector3(0.35f, 1.05f, 0.45f) : new Vector3(1.1f, 1.05f, -2.4f));
                shuttlecock.HoldAtPosition(pos, Vector3.forward);
            }
            else
            {
                Vector3 pos = shuttleServeAnchorAI != null
                    ? shuttleServeAnchorAI.position
                    : (aiTransform != null ? aiTransform.position + new Vector3(-0.35f, 1.05f, -0.45f) : new Vector3(-1.1f, 1.05f, 2.4f));
                shuttlecock.HoldAtPosition(pos, Vector3.back);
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
                SetPhase(MatchPhase.Rally);
            }
            else
            {
                isCurrentShotServe = false;
            }

            lastHitter = hitter;
            shuttlecock.Launch(hitStartPosition, launchVelocity);
        }

        private void HandleShuttleLanded(Vector3 landingPos)
        {
            if (CurrentPhase != MatchPhase.Rally)
            {
                return;
            }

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
                Vector3 predicted = shuttlecock.PredictLandingPosition(3.5f, 0.03f);
                landingIndicator.position = new Vector3(predicted.x, 0.015f, predicted.z);
            }
        }

        private void SetPhase(MatchPhase phase)
        {
            CurrentPhase = phase;
            OnPhaseChanged?.Invoke(phase);
        }
    }
}
