using UnityEngine;

namespace BadmintonGame.Player
{
    /// <summary>
    /// Smooth third-person camera behind the player showing the entire court, net, and opponent.
    /// </summary>
    public class ThirdPersonBadmintonCamera : MonoBehaviour
    {
        [SerializeField] private Transform playerTarget;
        [SerializeField] private Vector3 baseOffset = new Vector3(0f, 3.65f, -4.35f);
        [SerializeField] private float xFollowWeight = 0.42f;
        [SerializeField] private float zFollowWeight = 0.65f;
        [SerializeField] private float followSmoothSpeed = 7.0f;
        [SerializeField] private Vector3 lookAtBase = new Vector3(0f, 1.15f, 1.85f);
        [SerializeField] private float lookAtXWeight = 0.25f;

        public void SetTarget(Transform target)
        {
            playerTarget = target;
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
