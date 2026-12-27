using UnityEngine;
using UnityEngine.Rendering;

namespace BadmintonGame.Environment
{
    /// <summary>
    /// Enhances the existing LandingIndicator object with a clear ground ring and
    /// shrinking timing ring so beginners can immediately see where to move and when to swing.
    /// Attached non-destructively at runtime if not already present in the scene.
    /// </summary>
    public class LandingIndicatorVisual : MonoBehaviour
    {
        [Header("Ring Appearance")]
        [SerializeField] private float outerRingRadius = 0.48f;
        [SerializeField] private float timingRingMaxRadius = 0.82f;
        [SerializeField] private float timingRingMinRadius = 0.16f;
        [SerializeField] private float timingLeadSeconds = 1.65f;
        [SerializeField] private int ringSegments = 36;
        [SerializeField] private float ringWidth = 0.038f;

        [Header("Colors")]
        [SerializeField] private Color playerInBoundsColor = new Color(0.18f, 0.92f, 1.0f, 0.92f);
        [SerializeField] private Color playerTimingRingColor = new Color(1.0f, 0.92f, 0.28f, 0.92f);
        [SerializeField] private Color aiInBoundsColor = new Color(1.0f, 0.85f, 0.25f, 0.72f);
        [SerializeField] private Color outOfBoundsColor = new Color(1.0f, 0.30f, 0.24f, 0.88f);

        private LineRenderer outerRing;
        private LineRenderer timingRing;
        private Renderer centerDiscRenderer;
        private Material centerMat;
        private Material outerMat;
        private Material timingMat;
        private bool initialized;

        private void Awake()
        {
            InitializeVisuals();
        }

        private void OnDestroy()
        {
            if (centerMat != null) Destroy(centerMat);
            if (outerMat != null) Destroy(outerMat);
            if (timingMat != null) Destroy(timingMat);
        }

        private void InitializeVisuals()
        {
            if (initialized)
            {
                return;
            }
            initialized = true;

            // Keep center disc tidy and crisp
            transform.localScale = new Vector3(0.24f, 0.008f, 0.24f);
            centerDiscRenderer = GetComponent<Renderer>();
            if (centerDiscRenderer != null)
            {
                centerDiscRenderer.shadowCastingMode = ShadowCastingMode.Off;
                centerDiscRenderer.receiveShadows = false;
                centerMat = CreateUnlitMaterial("Mat_LandingCenter", playerInBoundsColor);
                if (centerMat != null)
                {
                    centerDiscRenderer.sharedMaterial = centerMat;
                }
            }

            outerMat = CreateUnlitMaterial("Mat_LandingOuterRing", playerInBoundsColor);
            timingMat = CreateUnlitMaterial("Mat_LandingTimingRing", playerTimingRingColor);

            outerRing = CreateRingChild("OuterTargetRing", outerMat, ringWidth);
            timingRing = CreateRingChild("ShrinkingTimingRing", timingMat, ringWidth * 0.85f);
        }

        public void UpdateIndicator(Vector3 landingPos, float timeToLand, bool landingOnPlayerSide, bool isInBounds)
        {
            if (!initialized)
            {
                InitializeVisuals();
            }

            Vector3 basePos = new Vector3(landingPos.x, CourtDimensions.CourtFloorY + 0.018f, landingPos.z);
            transform.position = basePos;

            Color primaryColor = !isInBounds
                ? outOfBoundsColor
                : (landingOnPlayerSide ? playerInBoundsColor : aiInBoundsColor);

            Color timingColor = !isInBounds
                ? outOfBoundsColor
                : (landingOnPlayerSide ? playerTimingRingColor : aiInBoundsColor);

            ApplyMaterialColor(centerMat, primaryColor);
            ApplyMaterialColor(outerMat, primaryColor);
            ApplyMaterialColor(timingMat, timingColor);

            float pulse = 1f + Mathf.Sin(Time.time * 7.5f) * 0.06f;
            UpdateRingCircle(outerRing, basePos + Vector3.up * 0.005f, outerRingRadius * pulse, primaryColor);

            float normTime = Mathf.Clamp01(timeToLand / Mathf.Max(0.2f, timingLeadSeconds));
            float timingRadius = Mathf.Lerp(timingRingMinRadius, timingRingMaxRadius, normTime);
            UpdateRingCircle(timingRing, basePos + Vector3.up * 0.010f, timingRadius, timingColor);
        }

        private LineRenderer CreateRingChild(string childName, Material mat, float width)
        {
            GameObject go = new GameObject(childName);
            go.transform.SetParent(transform, false);

            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.positionCount = ringSegments;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            if (mat != null)
            {
                lr.sharedMaterial = mat;
            }
            return lr;
        }

        private void UpdateRingCircle(LineRenderer lr, Vector3 center, float radius, Color color)
        {
            if (lr == null)
            {
                return;
            }

            lr.startColor = color;
            lr.endColor = color;

            float step = (Mathf.PI * 2f) / ringSegments;
            for (int i = 0; i < ringSegments; i++)
            {
                float a = i * step;
                lr.SetPosition(i, new Vector3(center.x + Mathf.Cos(a) * radius, center.y, center.z + Mathf.Sin(a) * radius));
            }
        }

        private static Material CreateUnlitMaterial(string matName, Color color)
        {
            Shader shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
            if (shader == null)
            {
                return null;
            }

            Material mat = new Material(shader) { name = matName };
            if (mat.HasProperty("_SurfaceType")) mat.SetFloat("_SurfaceType", 1f);
            if (mat.HasProperty("_BlendMode")) mat.SetFloat("_BlendMode", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            ApplyMaterialColor(mat, color);
            return mat;
        }

        private static void ApplyMaterialColor(Material mat, Color color)
        {
            if (mat == null)
            {
                return;
            }

            if (mat.HasProperty("_UnlitColor")) mat.SetColor("_UnlitColor", color);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_EmissiveColor")) mat.SetColor("_EmissiveColor", color * 0.4f);
        }
    }
}
