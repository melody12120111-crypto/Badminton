using UnityEngine;

namespace BadmintonGame.Environment
{
    public enum CourtSide
    {
        Player = 0, // Z < 0
        AI = 1      // Z > 0
    }

    /// <summary>
    /// Standard BWF badminton court dimensions and pure geometric boundary checks.
    /// Kept independent from visual meshes so temporary scenes can be swapped for real geographic models.
    /// </summary>
    public static class CourtDimensions
    {
        // Full court length along Z: 13.40m (-6.70 to +6.70)
        public const float CourtLength = 13.40f;
        public const float HalfLength = CourtLength * 0.5f; // 6.70m

        // Full doubles width along X: 6.10m (-3.05 to +3.05)
        public const float DoublesWidth = 6.10f;
        public const float HalfDoublesWidth = DoublesWidth * 0.5f; // 3.05m

        // Singles width along X: 5.18m (-2.59 to +2.59)
        public const float SinglesWidth = 5.18f;
        public const float HalfSinglesWidth = SinglesWidth * 0.5f; // 2.59m

        // Service & inner lines
        public const float ShortServiceLineZ = 1.98f;
        public const float DoublesLongServiceLineZ = 5.94f; // 0.76m inside back line
        public const float LineWidth = 0.04f;

        // Net dimensions at Z = 0
        public const float NetHeightCenter = 1.524f;
        public const float NetHeightPost = 1.55f;
        public const float NetBottomHeight = 0.76f;
        public const float NetTapeHeight = 0.075f;
        public const float NetPostOffsetX = HalfDoublesWidth; // 3.05m

        public static float GetNetHeightAtX(float x)
        {
            float t = Mathf.Clamp01(Mathf.Abs(x) / HalfDoublesWidth);
            return Mathf.Lerp(NetHeightCenter, NetHeightPost, t * t);
        }

        public static CourtSide GetSideOfPoint(Vector3 point)
        {
            return point.z < 0f ? CourtSide.Player : CourtSide.AI;
        }

        public static bool IsPointInCourt(Vector3 point, bool singlesOnly = true, float lineTolerance = 0.02f)
        {
            float halfW = (singlesOnly ? HalfSinglesWidth : HalfDoublesWidth) + lineTolerance;
            float halfL = HalfLength + lineTolerance;
            return Mathf.Abs(point.x) <= halfW && Mathf.Abs(point.z) <= halfL;
        }

        /// <summary>
        /// Checks whether a serve landing point falls inside the target diagonal service box.
        /// For server on Player side (Z < 0):
        ///   - Right service box (even score) targets AI's right box (looking from AI: X < 0; from Player: X > 0).
        /// Wait: standard rule:
        ///   Server standing on their right court serves diagonally to receiver's right court.
        ///   Facing +Z (Player): Player's right is +X, AI's right (facing -Z) is -X.
        /// </summary>
        public static bool IsInServiceBox(Vector3 landingPoint, CourtSide serverSide, bool serverInRightBox, bool singlesOnly = true, float lineTolerance = 0.02f)
        {
            float absZ = Mathf.Abs(landingPoint.z);
            bool onOpponentSide = serverSide == CourtSide.Player ? landingPoint.z > 0f : landingPoint.z < 0f;
            if (!onOpponentSide)
            {
                return false;
            }

            float maxZ = (singlesOnly ? HalfLength : DoublesLongServiceLineZ) + lineTolerance;
            if (absZ < ShortServiceLineZ - lineTolerance || absZ > maxZ)
            {
                return false;
            }

            float maxX = (singlesOnly ? HalfSinglesWidth : HalfDoublesWidth) + lineTolerance;
            if (Mathf.Abs(landingPoint.x) > maxX)
            {
                return false;
            }

            // Player facing +Z: right box is X > 0. Diagonal target on AI side is X < 0.
            // AI facing -Z: right box is X < 0. Diagonal target on Player side is X > 0.
            bool expectPositiveX = (serverSide == CourtSide.Player) ? !serverInRightBox : serverInRightBox;
            return expectPositiveX ? landingPoint.x >= -lineTolerance : landingPoint.x <= lineTolerance;
        }

        public static Vector3 GetServeStandPosition(CourtSide side, bool rightBox)
        {
            float xSign = (side == CourtSide.Player) ? (rightBox ? 1f : -1f) : (rightBox ? -1f : 1f);
            float zSign = (side == CourtSide.Player) ? -1f : 1f;
            return new Vector3(xSign * 1.15f, 0f, zSign * 2.85f);
        }

        public static Vector3 GetReadyPosition(CourtSide side)
        {
            float zSign = (side == CourtSide.Player) ? -1f : 1f;
            return new Vector3(0f, 0f, zSign * 3.60f);
        }
    }
}
