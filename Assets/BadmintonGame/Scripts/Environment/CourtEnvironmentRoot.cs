using UnityEngine;

namespace BadmintonGame.Environment
{
    /// <summary>
    /// Separates the court's visual geometry (placeholder court or real geographic scene)
    /// from logical physics colliders, and automatically resolves &amp; registers the actual
    /// world-space Court Coordinate Frame (origin + yaw rotation) into CourtDimensions
    /// so all gameplay systems (Player, AI, Shuttlecock, Net, In/Out rules, LandingIndicator,
    /// Camera, Weather) stay locked to the actual aligned court instead of hardcoded (0, 0, 0).
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class CourtEnvironmentRoot : MonoBehaviour
    {
        [Header("Scene Separation Roots (Phase 4 Ready)")]
        [Tooltip("Contains temporary court/environment visuals. Replace or disable when importing real geographic models.")]
        [SerializeField] private Transform visualEnvironmentRoot;

        [Tooltip("Optional custom geographic environment root (for Google Maps / Cesium / GIS 3D models).")]
        [SerializeField] private Transform realGeographicEnvironmentRoot;

        [Tooltip("Contains logical colliders (floor, net) used by game physics regardless of visual model.")]
        [SerializeField] private Transform logicCollidersRoot;

        [Header("Court Coordinate System")]
        [Tooltip("Optional explicit Transform marking the court center & +Z forward direction. Leave empty to auto-detect from the active court lines/net/surface.")]
        [SerializeField] private Transform courtFrameOverride;

        [Tooltip("Aligns LogicCollidersRoot at runtime in Play Mode to the resolved court center/orientation without modifying scene assets.")]
        [SerializeField] private bool syncLogicCollidersOnPlay = true;

        public Transform VisualEnvironmentRoot => visualEnvironmentRoot;
        public Transform RealGeographicEnvironmentRoot => realGeographicEnvironmentRoot;
        public Transform LogicCollidersRoot => logicCollidersRoot;
        public Vector3 CourtWorldOrigin { get; private set; }
        public Quaternion CourtWorldRotation { get; private set; } = Quaternion.identity;

        private void Awake()
        {
            RegisterCourtFrame();
            SyncLogicCollidersIfPlaying();
        }

        private void OnEnable()
        {
            RegisterCourtFrame();
        }

        public void ConfigureRoots(Transform visualRoot, Transform logicRoot, Transform geographicRoot = null)
        {
            visualEnvironmentRoot = visualRoot;
            logicCollidersRoot = logicRoot;
            realGeographicEnvironmentRoot = geographicRoot;
            RegisterCourtFrame();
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

            RegisterCourtFrame();
            SyncLogicCollidersIfPlaying();
        }

        /// <summary>
        /// Resolves the actual court center and orientation from the scene's active court visuals
        /// (preserving any manual user alignment of court lines, net, or play surface) and registers
        /// it as the single source of truth in CourtDimensions.
        /// </summary>
        public void RegisterCourtFrame()
        {
            ResolveCourtOriginAndRotation(out Vector3 origin, out Quaternion rotation);
            CourtWorldOrigin = origin;
            CourtWorldRotation = rotation;
            CourtDimensions.SetCourtFrame(origin, rotation);
        }

        private void SyncLogicCollidersIfPlaying()
        {
            if (!Application.isPlaying || !syncLogicCollidersOnPlay || logicCollidersRoot == null)
            {
                return;
            }

            logicCollidersRoot.position = CourtWorldOrigin;
            logicCollidersRoot.rotation = CourtWorldRotation;
        }

        private void ResolveCourtOriginAndRotation(out Vector3 origin, out Quaternion rotation)
        {
            if (courtFrameOverride != null)
            {
                origin = courtFrameOverride.position;
                rotation = FlattenYaw(courtFrameOverride.rotation);
                return;
            }

            Transform searchRoot = transform;
            if (realGeographicEnvironmentRoot != null && realGeographicEnvironmentRoot.gameObject.activeInHierarchy)
            {
                searchRoot = realGeographicEnvironmentRoot;
            }
            else if (visualEnvironmentRoot != null && visualEnvironmentRoot.gameObject.activeInHierarchy)
            {
                searchRoot = visualEnvironmentRoot;
            }

            // 1. Most accurate: pair of BWF court lines (BackLine_Player <-> BackLine_AI or ShortService_Player <-> ShortService_AI)
            Transform playerLine = FindDescendantByName(searchRoot, "BackLine_Player")
                                ?? FindDescendantByName(searchRoot, "ShortService_Player");
            Transform aiLine = FindDescendantByName(searchRoot, "BackLine_AI")
                            ?? FindDescendantByName(searchRoot, "ShortService_AI");

            if (playerLine != null && aiLine != null)
            {
                Vector3 mid = (playerLine.position + aiLine.position) * 0.5f;
                Vector3 fwd = aiLine.position - playerLine.position;
                fwd.y = 0f;
                rotation = fwd.sqrMagnitude > 1e-4f
                    ? Quaternion.LookRotation(fwd.normalized, Vector3.up)
                    : FlattenYaw(searchRoot.rotation);

                // Lines sit at local y = +0.0035m above the logical floor plane
                float floorY = mid.y - 0.0035f;
                if (Mathf.Abs(floorY) < 0.006f)
                {
                    floorY = 0f;
                }

                origin = new Vector3(mid.x, floorY, mid.z);
                return;
            }

            // 2. Fallback: NetTopTape center
            Transform netTape = FindDescendantByName(searchRoot, "NetTopTape");
            if (netTape != null)
            {
                float floorY = netTape.position.y - (CourtDimensions.NetHeightCenter - CourtDimensions.NetTapeHeight * 0.5f);
                if (Mathf.Abs(floorY) < 0.006f)
                {
                    floorY = 0f;
                }

                origin = new Vector3(netTape.position.x, floorY, netTape.position.z);
                rotation = FlattenYaw(netTape.rotation);
                return;
            }

            // 3. Fallback: CourtPlaySurface / CourtSurface center
            Transform surface = FindDescendantByName(searchRoot, "CourtPlaySurface")
                             ?? FindDescendantByName(searchRoot, "CourtSurface");
            if (surface != null)
            {
                float floorY = surface.position.y + 0.003f;
                if (Mathf.Abs(floorY) < 0.006f)
                {
                    floorY = 0f;
                }

                origin = new Vector3(surface.position.x, floorY, surface.position.z);
                rotation = FlattenYaw(surface.rotation);
                return;
            }

            // 4. Final fallback: BadmintonCourt root transform
            origin = transform.position;
            rotation = FlattenYaw(transform.rotation);
        }

        private static Quaternion FlattenYaw(Quaternion rot)
        {
            Vector3 fwd = rot * Vector3.forward;
            fwd.y = 0f;
            return fwd.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(fwd.normalized, Vector3.up)
                : Quaternion.identity;
        }

        private static Transform FindDescendantByName(Transform parent, string targetName)
        {
            if (parent == null)
            {
                return null;
            }

            Transform[] children = parent.GetComponentsInChildren<Transform>(includeInactive: false);
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i].name == targetName)
                {
                    return children[i];
                }
            }

            return null;
        }
    }
}
