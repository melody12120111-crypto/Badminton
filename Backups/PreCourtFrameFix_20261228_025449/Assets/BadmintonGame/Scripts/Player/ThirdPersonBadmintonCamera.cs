using UnityEngine;

namespace BadmintonGame.Player
{
    /// <summary>
    /// Smooth third-person camera behind the player showing the entire outdoor court, net,
    /// opponent, and surrounding real 3D park skyline (Taoyuan Jieshou Park).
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

        public void SetTarget(Transform target)
        {
            playerTarget = target;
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

        private void LateUpdate()
        {
            if (playerTarget == null)
            {
                return;
            }

            Vector3 p = playerTarget.position;
            Vector3 desiredPos = new Vector3(
                p.x * xFollowWeight + baseOffset.x,
                baseOffset.y,
                p.z * zFollowWeight + baseOffset.z
            );

            transform.position = Vector3.Lerp(transform.position, desiredPos, 1f - Mathf.Exp(-followSmoothSpeed * Time.deltaTime));

            Vector3 lookTarget = new Vector3(p.x * lookAtXWeight + lookAtBase.x, lookAtBase.y, lookAtBase.z);
            Quaternion desiredRot = Quaternion.LookRotation((lookTarget - transform.position).normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, 1f - Mathf.Exp(-followSmoothSpeed * Time.deltaTime));
        }
    }
}
