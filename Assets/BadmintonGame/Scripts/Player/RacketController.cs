using UnityEngine;

namespace BadmintonGame.Player
{
    /// <summary>
    /// Animates racket swing arcs and provides the serve anchor position for both Player and AI.
    /// </summary>
    public class RacketController : MonoBehaviour
    {
        [SerializeField] private Transform racketPivot;
        [SerializeField] private Transform serveAnchor;
        [SerializeField] private float swingDuration = 0.22f;

        private Quaternion restLocalRotation = Quaternion.Euler(25f, 0f, -18f);
        private Quaternion targetSwingRotation = Quaternion.Euler(-75f, -15f, 25f);
        private float swingTimer = -1f;

        public Transform ServeAnchor => serveAnchor != null ? serveAnchor : transform;

        public void Configure(Transform pivot, Transform servePoint)
        {
            racketPivot = pivot;
            serveAnchor = servePoint;
            if (racketPivot != null)
            {
                restLocalRotation = racketPivot.localRotation;
            }
        }

        private void Awake()
        {
            if (racketPivot != null)
            {
                restLocalRotation = racketPivot.localRotation;
            }
        }

        public void PlaySwing(bool overheadSmash = false)
        {
            swingTimer = 0f;
            targetSwingRotation = overheadSmash
                ? Quaternion.Euler(95f, -10f, 10f)
                : Quaternion.Euler(-70f, -20f, 20f);
        }

        private void Update()
        {
            if (racketPivot == null || swingTimer < 0f)
            {
                return;
            }

            swingTimer += Time.deltaTime;
            float normalized = swingTimer / Mathf.Max(0.05f, swingDuration);

            if (normalized < 0.45f)
            {
                float t = normalized / 0.45f;
                racketPivot.localRotation = Quaternion.Slerp(restLocalRotation, targetSwingRotation, t);
            }
            else if (normalized < 1f)
            {
                float t = (normalized - 0.45f) / 0.55f;
                racketPivot.localRotation = Quaternion.Slerp(targetSwingRotation, restLocalRotation, t);
            }
            else
            {
                racketPivot.localRotation = restLocalRotation;
                swingTimer = -1f;
            }
        }
    }
}
