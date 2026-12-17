using System;
using UnityEngine;
using BadmintonGame.Environment;

namespace BadmintonGame.Core
{
    /// <summary>
    /// Standard BWF Rally-Point Scoring System (configurable target score, default 21, win by 2 up to 30).
    /// </summary>
    [Serializable]
    public class ScoreManager
    {
        [SerializeField] private int winningScore = 21;
        [SerializeField] private int maxCapScore = 30;

        public int PlayerScore { get; private set; }
        public int AIScore { get; private set; }
        public CourtSide CurrentServer { get; private set; }
        public bool IsMatchOver { get; private set; }
        public CourtSide Winner { get; private set; }

        public int WinningScore => winningScore;
        public int MaxCapScore => maxCapScore;

        /// <summary>
        /// In singles, server stands in the right service box when their score is even.
        /// </summary>
        public bool IsServerOnRightBox
        {
            get
            {
                int serverScore = CurrentServer == CourtSide.Player ? PlayerScore : AIScore;
                return serverScore % 2 == 0;
            }
        }

        public event Action OnScoreChanged;

        public void Configure(int targetScore = 21, int capScore = 30)
        {
            winningScore = Mathf.Max(3, targetScore);
            maxCapScore = Mathf.Max(winningScore, capScore);
        }

        public void ResetMatch(CourtSide startingServer = CourtSide.Player)
        {
            PlayerScore = 0;
            AIScore = 0;
            CurrentServer = startingServer;
            IsMatchOver = false;
            OnScoreChanged?.Invoke();
        }

        public void AwardPoint(CourtSide pointWinner)
        {
            if (IsMatchOver)
            {
                return;
            }

            if (pointWinner == CourtSide.Player)
            {
                PlayerScore++;
            }
            else
            {
                AIScore++;
            }

            CurrentServer = pointWinner;
            CheckMatchWin();
            OnScoreChanged?.Invoke();
        }

        private void CheckMatchWin()
        {
            if (PlayerScore >= maxCapScore || AIScore >= maxCapScore)
            {
                IsMatchOver = true;
                Winner = PlayerScore >= AIScore ? CourtSide.Player : CourtSide.AI;
                return;
            }

            if (PlayerScore >= winningScore && PlayerScore - AIScore >= 2)
            {
                IsMatchOver = true;
                Winner = CourtSide.Player;
                return;
            }

            if (AIScore >= winningScore && AIScore - PlayerScore >= 2)
            {
                IsMatchOver = true;
                Winner = CourtSide.AI;
            }
        }
    }
}
