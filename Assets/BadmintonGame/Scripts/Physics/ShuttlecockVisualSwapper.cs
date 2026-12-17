using UnityEngine;

namespace BadmintonGame.Physics
{
    /// <summary>
    /// Phase 3 helper that swaps the temporary primitive shuttlecock visual with a 3D-scanned model
    /// inside VisualRoot without altering Rigidbody, SphereCollider, or ShuttlecockPhysics logic.
    /// </summary>
    [RequireComponent(typeof(ShuttlecockPhysics))]
    public class ShuttlecockVisualSwapper : MonoBehaviour
    {
        [Header("3D Scanned Model Slot (Phase 3)")]
        [Tooltip("Assign your imported 3D-scanned shuttlecock prefab/model here.")]
        [SerializeField] private GameObject scannedModelPrefab = null;
        [SerializeField] private Vector3 localPositionOffset = Vector3.zero;
        [SerializeField] private Vector3 localEulerOffset = Vector3.zero;
        [SerializeField] private bool autoNormalizeScale = true;
        [SerializeField] private float targetShuttleLengthMeters = 0.085f;

        private ShuttlecockPhysics shuttlePhysics;
        private GameObject activeScannedInstance;

        private void Awake()
        {
            shuttlePhysics = GetComponent<ShuttlecockPhysics>();
            if (scannedModelPrefab != null)
            {
                ApplyScannedModel();
            }
        }

        [ContextMenu("Apply Scanned Model")]
        public void ApplyScannedModel()
        {
            if (shuttlePhysics == null)
            {
                shuttlePhysics = GetComponent<ShuttlecockPhysics>();
            }
            if (shuttlePhysics == null || shuttlePhysics.VisualRoot == null || scannedModelPrefab == null)
            {
                return;
            }

            if (activeScannedInstance != null)
            {
                Destroy(activeScannedInstance);
            }

            activeScannedInstance = Instantiate(scannedModelPrefab, shuttlePhysics.VisualRoot, false);
            activeScannedInstance.name = "ScannedShuttleVisual";
            activeScannedInstance.transform.localPosition = localPositionOffset;
            activeScannedInstance.transform.localRotation = Quaternion.Euler(localEulerOffset);

            // Ensure scanned mesh does not introduce extra colliders or rigidbodies into physics
            foreach (Collider col in activeScannedInstance.GetComponentsInChildren<Collider>(true))
            {
                Destroy(col);
            }
            foreach (Rigidbody rb in activeScannedInstance.GetComponentsInChildren<Rigidbody>(true))
            {
                Destroy(rb);
            }

            if (autoNormalizeScale)
            {
                NormalizeScaleToShuttleSize(activeScannedInstance);
            }

            shuttlePhysics.SetPlaceholderVisualVisible(false);
        }

        [ContextMenu("Revert To Placeholder Visual")]
        public void RevertToPlaceholder()
        {
            if (activeScannedInstance != null)
            {
                Destroy(activeScannedInstance);
                activeScannedInstance = null;
            }
            if (shuttlePhysics != null)
            {
                shuttlePhysics.SetPlaceholderVisualVisible(true);
            }
        }

        private void NormalizeScaleToShuttleSize(GameObject modelRoot)
        {
            Renderer[] renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }

            Bounds combined = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                combined.Encapsulate(renderers[i].bounds);
            }

            float maxExtent = Mathf.Max(combined.size.x, combined.size.y, combined.size.z);
            if (maxExtent > 0.0001f)
            {
                float scaleFactor = targetShuttleLengthMeters / maxExtent;
                modelRoot.transform.localScale *= scaleFactor;
            }
        }
    }
}
