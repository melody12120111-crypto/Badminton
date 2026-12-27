using UnityEngine;
using UnityEngine.Rendering;

namespace BadmintonGame.Environment
{
    /// <summary>
    /// Soft procedural radial ground contact shadow placed directly under a character's feet
    /// so Player and AIOpponent feel firmly grounded on the outdoor court under both bright sun
    /// and diffused overcast rain lighting. Purely visual (no colliders).
    /// </summary>
    public class CharacterGroundShadow : MonoBehaviour
    {
        [SerializeField] private float shadowRadius = 0.44f;
        [SerializeField] private float groundYOffset = 0.010f;
        [Range(0.1f, 0.85f)]
        [SerializeField] private float maxAlpha = 0.46f;

        private Transform shadowQuad;
        private Material runtimeMat;
        private Texture2D runtimeTex;

        private void Awake()
        {
            EnsureShadowVisual();
        }

        private void LateUpdate()
        {
            if (shadowQuad == null)
            {
                return;
            }

            Vector3 p = transform.position;
            shadowQuad.position = new Vector3(p.x, CourtDimensions.CourtFloorY + groundYOffset, p.z);
            shadowQuad.rotation = Quaternion.Euler(90f, 0f, 0f);
        }

        private void OnDestroy()
        {
            if (runtimeMat != null) Destroy(runtimeMat);
            if (runtimeTex != null) Destroy(runtimeTex);
            if (shadowQuad != null) Destroy(shadowQuad.gameObject);
        }

        private void EnsureShadowVisual()
        {
            if (shadowQuad != null)
            {
                return;
            }

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "GroundContactShadow";
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);

            go.transform.SetParent(transform, false);
            go.transform.localScale = new Vector3(shadowRadius * 2f, shadowRadius * 2f, 1f);

            runtimeTex = CreateRadialShadowTexture(64);
            Shader shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                runtimeMat = new Material(shader) { name = "Mat_RuntimeCharacterContactShadow" };
                if (runtimeMat.HasProperty("_SurfaceType")) runtimeMat.SetFloat("_SurfaceType", 1f);
                if (runtimeMat.HasProperty("_BlendMode")) runtimeMat.SetFloat("_BlendMode", 0f);
                if (runtimeMat.HasProperty("_ZWrite")) runtimeMat.SetFloat("_ZWrite", 0f);
                if (runtimeMat.HasProperty("_UnlitColorMap")) runtimeMat.SetTexture("_UnlitColorMap", runtimeTex);
                if (runtimeMat.HasProperty("_MainTex")) runtimeMat.SetTexture("_MainTex", runtimeTex);
                Color tint = new Color(1f, 1f, 1f, maxAlpha);
                if (runtimeMat.HasProperty("_UnlitColor")) runtimeMat.SetColor("_UnlitColor", tint);
                if (runtimeMat.HasProperty("_BaseColor")) runtimeMat.SetColor("_BaseColor", tint);
                if (runtimeMat.HasProperty("_Color")) runtimeMat.SetColor("_Color", tint);
                runtimeMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                runtimeMat.renderQueue = (int)RenderQueue.Transparent;

                MeshRenderer rend = go.GetComponent<MeshRenderer>();
                if (rend != null)
                {
                    rend.sharedMaterial = runtimeMat;
                    rend.shadowCastingMode = ShadowCastingMode.Off;
                    rend.receiveShadows = false;
                }
            }

            shadowQuad = go.transform;
        }

        private static Texture2D CreateRadialShadowTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a * (3f - 2f * a); // Smooth radial falloff
                    tex.SetPixel(x, y, new Color(0.03f, 0.04f, 0.05f, a));
                }
            }

            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }
    }
}
