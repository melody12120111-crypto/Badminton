using UnityEngine;

namespace BadmintonGame.Environment
{
    /// <summary>
    /// Separates the court's visual geometry (placeholder court or future real GIS/Google Maps scene)
    /// from the logical physics colliders and court rules.
    /// </summary>
    public class CourtEnvironmentRoot : MonoBehaviour
    {
        [Header("Scene Separation Roots (Phase 4 Ready)")]
        [Tooltip("Contains temporary court/environment visuals. Replace or disable when importing real geographic models.")]
        [SerializeField] private Transform visualEnvironmentRoot;

        [Tooltip("Optional custom geographic environment root (for future Google Maps / GIS 3D models).")]
        [SerializeField] private Transform realGeographicEnvironmentRoot;

        [Tooltip("Contains logical colliders (floor, net) used by game physics regardless of visual model.")]
        [SerializeField] private Transform logicCollidersRoot;

        public Transform VisualEnvironmentRoot => visualEnvironmentRoot;
        public Transform RealGeographicEnvironmentRoot => realGeographicEnvironmentRoot;
        public Transform LogicCollidersRoot => logicCollidersRoot;

        public void ConfigureRoots(Transform visualRoot, Transform logicRoot, Transform geographicRoot = null)
        {
            visualEnvironmentRoot = visualRoot;
            logicCollidersRoot = logicRoot;
            realGeographicEnvironmentRoot = geographicRoot;
        }

        /// <summary>
        /// Toggles between the placeholder outdoor court visual and a real geographic scene model
        /// without affecting physics colliders or scoring boundaries.
        /// </summary>
        public void UseRealGeographicVisual(bool useReal)
        {
            if (visualEnvironmentRoot != null)
            {
                visualEnvironmentRoot.gameObject.SetActive(!useReal);
            }

            if (realGeographicEnvironmentRoot != null)
            {
                realGeographicEnvironmentRoot.gameObject.SetActive(useReal);
            }
        }
    }
}
