using UnityEngine;
using BadmintonGame.Environment;

namespace BadmintonGame.Player
{
    /// <summary>
    /// Smooth third-person camera behind the player operating purely in the active court's
    /// coordinate system (CourtDimensions) so it always frames the aligned outdoor court, net,
    /// opponent, and surrounding Taoyuan Jieshou Park 3D skyline regardless of world offset/rotation.
    /// </summary>
    public class ThirdPersonBadmintonCamera : MonoBehaviour
    {
        [SerializeField] private Transform playerTarget;
        [SerializeField] private Vector3 baseOffset = new Vector3(0f, 3.25f, -4.55f);
        [SerializeField] private float xFollowWeight = 0.42f;
        [SerializeField] private float zFollowWeight = 0.65f;
        [SerializeField] private float followSmoothSpeed = 7.0f;
        [SerializeField] private Vector3 lookAtBase = new Vector3(0f, 1.38f, 2.35f);
        [SerializeField] private float lookAtXWeight = 0.25f;
        [SerializeField] private float minOutdoorFarClipPlane = 4500f;

        private Camera cachedCamera;
        private bool hasSnappedToInitialCourtView;

        public void SetTarget(Transform target)
        {
            playerTarget = target;
            hasSnappedToInitialCourtView = false;
        }

        /// <summary>
        /// Configures realistic eye-to-elevated outdoor badminton framing so Game View shows
        /// both crisp court lines/shuttlecock tracking and the surrounding real Jieshou Park 3D environment.
        /// </summary>
        public void ApplyOutdoorRealParkPreset()
        {
            baseOffset = new Vector3(0f, 3.25f, -4.55f);
            lookAtBase = new Vector3(0f, 1.38f, 2.35f);
            xFollowWeight = 0.42f;
            zFollowWeight = 0.65f;
            followSmoothSpeed = 7.0f;
            EnsureFarClipPlane();
        }

        private void Awake()
        {
            EnsureFarClipPlane();
        }

        private void Start()
        {
            SnapToCourtViewImmediate();
        }

        private void EnsureFarClipPlane()
        {
            if (cachedCamera == null)
            {
                cachedCamera = GetComponent<Camera>();
            }
            if (cachedCamera != null)
            {
                if (cachedCamera.farClipPlane < minOutdoorFarClipPlane)
                {
                    cachedCamera.farClipPlane = minOutdoorFarClipPlane;
                }
                if (cachedCamera.nearClipPlane > 0.25f)
                {
                    cachedCamera.nearClipPlane = 0.2f;
                }
            }
        }

        private void ComputeDesiredPose(out Vector3 desiredWorldPos, out Quaternion desiredWorldRot)
        {
            Vector3 pLocal = CourtDimensions.WorldToCourtPoint(playerTarget.position);
            Vector3 desiredLocalPos = new Vector3(
                pLocal.x * xFollowWeight + baseOffset.x,
                baseOffset.y,
                pLocal.z * zFollowWeight + baseOffset.z
            );
            Vector3 lookLocalTarget = new Vector3(
                pLocal.x * lookAtXWeight + lookAtBase.x,
                lookAtBase.y,
                lookAtBase.z
            );

            desiredWorldPos = CourtDimensions.CourtToWorldPoint(desiredLocalPos);
            Vector3 lookWorldTarget = CourtDimensions.CourtToWorldPoint(lookLocalTarget);
            Vector3 dir = lookWorldTarget - desiredWorldPos;
            desiredWorldRot = dir.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(dir.normalized, Vector3.up)
                : CourtDimensions.GetSideFacingRotation(CourtSide.Player);
        }

        public void SnapToCourtViewImmediate()
        {
            if (playerTarget == null)
            {
                return;
            }

            ComputeDesiredPose(out Vector3 desiredPos, out Quaternion desiredRot);
            transform.position = desiredPos;
            transform.rotation = desiredRot;
            hasSnappedToInitialCourtView = true;
        }

        private void LateUpdate()
        {
            if (playerTarget == null)
            {
                return;
            }

            if (!hasSnappedToInitialCourtView)
            {
                SnapToCourtViewImmediate();
                return;
            }

            ComputeDesiredPose(out Vector3 desiredPos, out Quaternion desiredRot);
            float t = 1f - Mathf.Exp(-followSmoothSpeed * Time.deltaTime);
            transform.position = Vector3.Lerp(transform.position, desiredPos, t);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, t);
        }
    }
}
