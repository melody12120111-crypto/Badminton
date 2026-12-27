using UnityEngine;

namespace BadmintonGame.Environment
{
    public enum CourtSide
    {
        Player = 0, // Local Z < 0
        AI = 1      // Local Z > 0
    }

    /// <summary>
    /// Standard BWF badminton court dimensions, pure geometric boundary checks, and
    /// unified Court Coordinate Frame conversion helpers.
    /// All gameplay logic converts through the active court's world Origin &amp; Rotation
    /// (registered by CourtEnvironmentRoot) instead of hardcoding world (0, 0, 0).
    /// </summary>
    public static class CourtDimensions
    {
        // Full court length along local Z: 13.40m (-6.70 to +6.70)
        public const float CourtLength = 13.40f;
        public const float HalfLength = CourtLength * 0.5f; // 6.70m

        // Full doubles width along local X: 6.10m (-3.05 to +3.05)
        public const float DoublesWidth = 6.10f;
        public const float HalfDoublesWidth = DoublesWidth * 0.5f; // 3.05m

        // Singles width along local X: 5.18m (-2.59 to +2.59)
        public const float SinglesWidth = 5.18f;
        public const float HalfSinglesWidth = SinglesWidth * 0.5f; // 2.59m

        // Service & inner lines
        public const float ShortServiceLineZ = 1.98f;
        public const float DoublesLongServiceLineZ = 5.94f; // 0.76m inside back line
        public const float LineWidth = 0.04f;

        // Net dimensions at local Z = 0
        public const float NetHeightCenter = 1.524f;
        public const float NetHeightPost = 1.55f;
        public const float NetBottomHeight = 0.76f;
        public const float NetTapeHeight = 0.075f;
        public const float NetPostOffsetX = HalfDoublesWidth; // 3.05m

        private static Vector3 courtOrigin = Vector3.zero;
        private static Quaternion courtRotation = Quaternion.identity;
        private static Quaternion inverseCourtRotation = Quaternion.identity;
        private static bool courtFrameInitialized;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnLoad()
        {
            ResetCourtFrameToIdentity();
        }

        public static void ResetCourtFrameToIdentity()
        {
            courtOrigin = Vector3.zero;
            courtRotation = Quaternion.identity;
            inverseCourtRotation = Quaternion.identity;
            courtFrameInitialized = false;
        }

        public static void SetCourtFrame(Vector3 worldOrigin, Quaternion worldRotation)
        {
            Vector3 flatForward = worldRotation * Vector3.forward;
            flatForward.y = 0f;
            courtRotation = flatForward.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(flatForward.normalized, Vector3.up)
                : Quaternion.identity;
            inverseCourtRotation = Quaternion.Inverse(courtRotation);
            courtOrigin = worldOrigin;
            courtFrameInitialized = true;
        }

        public static void EnsureCourtFrameInitialized()
        {
            if (courtFrameInitialized && Application.isPlaying)
            {
                return;
            }

            CourtEnvironmentRoot root = Object.FindAnyObjectByType<CourtEnvironmentRoot>();
            if (root != null)
            {
                root.RegisterCourtFrame();
                return;
            }

            if (Application.isPlaying)
            {
                courtFrameInitialized = true;
            }
        }

        public static Vector3 CourtOrigin
        {
            get
            {
                EnsureCourtFrameInitialized();
                return courtOrigin;
            }
        }

        public static Quaternion CourtRotation
        {
            get
            {
                EnsureCourtFrameInitialized();
                return courtRotation;
            }
        }

        public static Vector3 CourtForward => CourtRotation * Vector3.forward;
        public static Vector3 CourtRight => CourtRotation * Vector3.right;
        public static Vector3 CourtUp => Vector3.up;
        public static float CourtFloorY => CourtOrigin.y;

        public static Vector3 CourtToWorldPoint(Vector3 courtLocalPoint)
        {
            EnsureCourtFrameInitialized();
            return courtOrigin + (courtRotation * courtLocalPoint);
        }

        public static Vector3 WorldToCourtPoint(Vector3 worldPoint)
        {
            EnsureCourtFrameInitialized();
            return inverseCourtRotation * (worldPoint - courtOrigin);
        }

        public static Vector3 CourtToWorldDirection(Vector3 courtLocalDirection)
        {
            EnsureCourtFrameInitialized();
            return courtRotation * courtLocalDirection;
        }

        public static Vector3 WorldToCourtDirection(Vector3 worldDirection)
        {
            EnsureCourtFrameInitialized();
            return inverseCourtRotation * worldDirection;
        }

        public static Quaternion CourtToWorldRotation(Quaternion courtLocalRotation)
        {
            EnsureCourtFrameInitialized();
            return courtRotation * courtLocalRotation;
        }

        public static Plane GetCourtFloorPlane()
        {
            return new Plane(Vector3.up, CourtOrigin);
        }

        public static Quaternion GetSideFacingRotation(CourtSide side)
        {
            Vector3 forward = side == CourtSide.Player ? CourtForward : -CourtForward;
            return Quaternion.LookRotation(forward, Vector3.up);
        }

        public static float GetNetHeightAtX(float localX)
        {
            float t = Mathf.Clamp01(Mathf.Abs(localX) / HalfDoublesWidth);
            return Mathf.Lerp(NetHeightCenter, NetHeightPost, t * t);
        }

        // --- Pure Court-Local Space Geometry ---

        public static CourtSide GetSideOfLocalPoint(Vector3 localPoint)
        {
            return localPoint.z < 0f ? CourtSide.Player : CourtSide.AI;
        }

        public static bool IsLocalPointInCourt(Vector3 localPoint, bool singlesOnly = true, float lineTolerance = 0.02f)
        {
            float halfW = (singlesOnly ? HalfSinglesWidth : HalfDoublesWidth) + lineTolerance;
            float halfL = HalfLength + lineTolerance;
            return Mathf.Abs(localPoint.x) <= halfW && Mathf.Abs(localPoint.z) <= halfL;
        }

        public static bool IsLocalInServiceBox(
            Vector3 localLandingPoint,
            CourtSide serverSide,
            bool serverInRightBox,
            bool singlesOnly = true,
            float lineTolerance = 0.02f)
        {
            float absZ = Mathf.Abs(localLandingPoint.z);
            bool onOpponentSide = serverSide == CourtSide.Player ? localLandingPoint.z > 0f : localLandingPoint.z < 0f;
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
            if (Mathf.Abs(localLandingPoint.x) > maxX)
            {
                return false;
            }

            // Player facing +Z: right box is local X > 0. Diagonal target on AI side is local X < 0.
            // AI facing -Z: right box is local X < 0. Diagonal target on Player side is local X > 0.
            bool expectPositiveX = (serverSide == CourtSide.Player) ? !serverInRightBox : serverInRightBox;
            return expectPositiveX ? localLandingPoint.x >= -lineTolerance : localLandingPoint.x <= lineTolerance;
        }

        public static Vector3 GetServeStandLocalPosition(CourtSide side, bool rightBox)
        {
            float xSign = (side == CourtSide.Player) ? (rightBox ? 1f : -1f) : (rightBox ? -1f : 1f);
            float zSign = (side == CourtSide.Player) ? -1f : 1f;
            return new Vector3(xSign * 1.15f, 0f, zSign * 2.85f);
        }

        public static Vector3 GetReadyLocalPosition(CourtSide side)
        {
            float zSign = (side == CourtSide.Player) ? -1f : 1f;
            return new Vector3(0f, 0f, zSign * 3.60f);
        }

        // --- World-Space Helpers (Automatically Transformed Through Active Court Frame) ---

        public static CourtSide GetSideOfPoint(Vector3 worldPoint)
        {
            return GetSideOfLocalPoint(WorldToCourtPoint(worldPoint));
        }

        public static bool IsPointInCourt(Vector3 worldPoint, bool singlesOnly = true, float lineTolerance = 0.02f)
        {
            return IsLocalPointInCourt(WorldToCourtPoint(worldPoint), singlesOnly, lineTolerance);
        }

        public static bool IsInServiceBox(
            Vector3 worldLandingPoint,
            CourtSide serverSide,
            bool serverInRightBox,
            bool singlesOnly = true,
            float lineTolerance = 0.02f)
        {
            return IsLocalInServiceBox(
                WorldToCourtPoint(worldLandingPoint),
                serverSide,
                serverInRightBox,
                singlesOnly,
                lineTolerance);
        }

        public static Vector3 GetServeStandPosition(CourtSide side, bool rightBox)
        {
            return CourtToWorldPoint(GetServeStandLocalPosition(side, rightBox));
        }

        public static Vector3 GetReadyPosition(CourtSide side)
        {
            return CourtToWorldPoint(GetReadyLocalPosition(side));
        }
    }
}
