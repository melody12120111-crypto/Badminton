using System;
using System.Collections.Generic;
using UnityEngine;

namespace BadmintonGame.Physics
{
    /// <summary>
    /// Replaces the temporary primitive shuttlecock visual with the realistic 3D shuttlecock model
    /// inside VisualRoot without altering Rigidbody, SphereCollider, or ShuttlecockPhysics logic.
    /// Ensures HDRP-compatible materials, accurate local-space scale normalization, cork-forward
    /// flight alignment, and zero duplicate instances between Edit Mode and Play Mode.
    /// </summary>
    [RequireComponent(typeof(ShuttlecockPhysics))]
    public class ShuttlecockVisualSwapper : MonoBehaviour
    {
        public const string RealisticVisualObjectName = "RealisticShuttleVisual";

        [Serializable]
        public struct MaterialSlotMapping
        {
            public string slotName;
            public Material hdrpMaterial;
        }

        [Header("3D Realistic / Scanned Model Slot (Phase 3)")]
        [Tooltip("Assign your imported 3D shuttlecock model (e.g. Assets/BadmintonGame/Models/Shuttlecock.obj).")]
        [SerializeField] private GameObject scannedModelPrefab = null;
        [Tooltip("Optional pre-placed child instance inside VisualRoot (for immediate Edit Mode preview).")]
        [SerializeField] private GameObject prePlacedVisualInstance = null;
        [Tooltip("Local position offset inside VisualRoot so cork center aligns with the physics collider.")]
        [SerializeField] private Vector3 localPositionOffset = new Vector3(0f, 0f, 0.027f);
        [Tooltip("Local Euler rotation so cork nose faces +Z (flight direction) and feathers trail toward -Z.")]
        [SerializeField] private Vector3 localEulerOffset = new Vector3(-90f, 0f, 0f);
        [SerializeField] private bool autoNormalizeScale = true;
        [Tooltip("Target visual length in meters. Real shuttlecock is 0.085m; ~0.185m matches third-person rally visibility.")]
        [Range(0.085f, 0.28f)]
        [SerializeField] private float targetShuttleLengthMeters = 0.185f;

        [Header("HDRP Material Overrides (Prevents Pink / Missing Materials)")]
        [SerializeField] private MaterialSlotMapping[] hdrpMaterialOverrides = Array.Empty<MaterialSlotMapping>();

        private ShuttlecockPhysics shuttlePhysics;
        private GameObject activeScannedInstance;
        private readonly List<Material> runtimeFallbackMaterials = new List<Material>();

        public GameObject ScannedModelPrefab => scannedModelPrefab;
        public GameObject ActiveVisualInstance => activeScannedInstance != null ? activeScannedInstance : prePlacedVisualInstance;
        public bool IsUsingRealisticModel => ActiveVisualInstance != null && ActiveVisualInstance.activeInHierarchy;

        private void Awake()
        {
            shuttlePhysics = GetComponent<ShuttlecockPhysics>();
            EnsureRealisticVisualActive();
        }

        private void OnDestroy()
        {
            for (int i = 0; i < runtimeFallbackMaterials.Count; i++)
            {
                if (runtimeFallbackMaterials[i] != null)
                {
                    Destroy(runtimeFallbackMaterials[i]);
                }
            }
            runtimeFallbackMaterials.Clear();
        }

        public void ConfigureModelSettings(
            GameObject modelPrefab,
            Vector3 posOffset,
            Vector3 eulerOffset,
            bool normalizeScale,
            float targetLengthMeters,
            MaterialSlotMapping[] materialOverrides,
            GameObject existingChildInstance = null)
        {
            scannedModelPrefab = modelPrefab;
            localPositionOffset = posOffset;
            localEulerOffset = eulerOffset;
            autoNormalizeScale = normalizeScale;
            targetShuttleLengthMeters = targetLengthMeters;
            hdrpMaterialOverrides = materialOverrides ?? Array.Empty<MaterialSlotMapping>();
            prePlacedVisualInstance = existingChildInstance;
        }

        public void EnsureRealisticVisualActive()
        {
            if (shuttlePhysics == null)
            {
                shuttlePhysics = GetComponent<ShuttlecockPhysics>();
            }
            if (shuttlePhysics == null || shuttlePhysics.VisualRoot == null)
            {
                return;
            }

            // Reuse existing pre-placed visual child if present under VisualRoot (avoids duplicates)
            if (prePlacedVisualInstance == null)
            {
                Transform existing = shuttlePhysics.VisualRoot.Find(RealisticVisualObjectName);
                if (existing != null)
                {
                    prePlacedVisualInstance = existing.gameObject;
                }
            }

            if (prePlacedVisualInstance != null)
            {
                activeScannedInstance = prePlacedVisualInstance;
                activeScannedInstance.SetActive(true);
                ApplyTransformAndSafety(activeScannedInstance);
                ApplyHdrpMaterials(activeScannedInstance);
                shuttlePhysics.SetPlaceholderVisualVisible(false);
                return;
            }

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

            // Clean up any previous spawned or pre-placed realistic visual
            if (activeScannedInstance != null && activeScannedInstance != prePlacedVisualInstance)
            {
                DestroyImmediateOrRuntime(activeScannedInstance);
                activeScannedInstance = null;
            }
            if (prePlacedVisualInstance != null)
            {
                DestroyImmediateOrRuntime(prePlacedVisualInstance);
                prePlacedVisualInstance = null;
            }

            activeScannedInstance = Instantiate(scannedModelPrefab, shuttlePhysics.VisualRoot, false);
            activeScannedInstance.name = RealisticVisualObjectName;
            ApplyTransformAndSafety(activeScannedInstance);
            ApplyHdrpMaterials(activeScannedInstance);

            shuttlePhysics.SetPlaceholderVisualVisible(false);
        }

        [ContextMenu("Revert To Placeholder Visual")]
        public void RevertToPlaceholder()
        {
            if (activeScannedInstance != null)
            {
                DestroyImmediateOrRuntime(activeScannedInstance);
                activeScannedInstance = null;
            }
            prePlacedVisualInstance = null;

            if (shuttlePhysics != null)
            {
                shuttlePhysics.SetPlaceholderVisualVisible(true);
            }
        }

        private void ApplyTransformAndSafety(GameObject modelRoot)
        {
            modelRoot.transform.localPosition = localPositionOffset;
            modelRoot.transform.localRotation = Quaternion.Euler(localEulerOffset);
            modelRoot.transform.localScale = Vector3.one;

            // Ensure visual mesh NEVER introduces extra colliders or rigidbodies into physics
            foreach (Collider col in modelRoot.GetComponentsInChildren<Collider>(true))
            {
                DestroyImmediateOrRuntime(col);
            }
            foreach (Rigidbody rb in modelRoot.GetComponentsInChildren<Rigidbody>(true))
            {
                DestroyImmediateOrRuntime(rb);
            }

            if (autoNormalizeScale)
            {
                NormalizeScaleFromLocalMeshes(modelRoot);
            }
        }

        private void NormalizeScaleFromLocalMeshes(GameObject modelRoot)
        {
            MeshFilter[] filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
            if (filters.Length == 0)
            {
                return;
            }

            bool hasBounds = false;
            Bounds localBounds = default;

            foreach (MeshFilter mf in filters)
            {
                if (mf == null || mf.sharedMesh == null)
                {
                    continue;
                }

                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 toRoot = modelRoot.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                Vector3 c = mb.center;
                Vector3 e = mb.extents;

                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 corner = toRoot.MultiplyPoint3x4(c + new Vector3(e.x * sx, e.y * sy, e.z * sz));
                            if (!hasBounds)
                            {
                                localBounds = new Bounds(corner, Vector3.zero);
                                hasBounds = true;
                            }
                            else
                            {
                                localBounds.Encapsulate(corner);
                            }
                        }
                    }
                }
            }

            if (!hasBounds)
            {
                return;
            }

            float maxExtent = Mathf.Max(localBounds.size.x, localBounds.size.y, localBounds.size.z);
            if (maxExtent > 0.0001f)
            {
                float scaleFactor = targetShuttleLengthMeters / maxExtent;
                modelRoot.transform.localScale = Vector3.one * scaleFactor;
            }
        }

        private void ApplyHdrpMaterials(GameObject modelRoot)
        {
            Renderer[] renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }

            Shader hdrpLit = Shader.Find("HDRP/Lit");
            foreach (Renderer rend in renderers)
            {
                if (rend == null)
                {
                    continue;
                }

                Material[] mats = rend.sharedMaterials;
                bool changed = false;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material current = mats[i];
                    string matName = current != null ? current.name : string.Empty;

                    Material mapped = FindOverrideMaterial(matName, i);
                    if (mapped != null)
                    {
                        if (mats[i] != mapped)
                        {
                            mats[i] = mapped;
                            changed = true;
                        }
                        continue;
                    }

                    // Safety fallback: never leave a null, error, or non-HDRP shader material on the shuttlecock
                    bool invalidForHdrp = current == null
                        || current.shader == null
                        || current.shader.name == "Hidden/InternalErrorShader"
                        || (!current.shader.name.StartsWith("HDRP/", StringComparison.OrdinalIgnoreCase)
                            && !current.shader.name.StartsWith("Shader Graphs/", StringComparison.OrdinalIgnoreCase));

                    if (invalidForHdrp && hdrpLit != null)
                    {
                        Material fallback = CreateRuntimeHdrpFallback(hdrpLit, matName, current);
                        mats[i] = fallback;
                        changed = true;
                    }
                }

                if (changed)
                {
                    rend.sharedMaterials = mats;
                }
            }
        }

        private Material FindOverrideMaterial(string currentMatName, int slotIndex)
        {
            if (hdrpMaterialOverrides == null || hdrpMaterialOverrides.Length == 0)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(currentMatName))
            {
                string clean = currentMatName.Replace(" (Instance)", "").Trim();
                for (int i = 0; i < hdrpMaterialOverrides.Length; i++)
                {
                    var entry = hdrpMaterialOverrides[i];
                    if (entry.hdrpMaterial == null || string.IsNullOrEmpty(entry.slotName))
                    {
                        continue;
                    }
                    if (string.Equals(clean, entry.slotName, StringComparison.OrdinalIgnoreCase)
                        || clean.IndexOf(entry.slotName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return entry.hdrpMaterial;
                    }
                }
            }

            if (slotIndex >= 0 && slotIndex < hdrpMaterialOverrides.Length && hdrpMaterialOverrides[slotIndex].hdrpMaterial != null)
            {
                return hdrpMaterialOverrides[slotIndex].hdrpMaterial;
            }

            return null;
        }

        private Material CreateRuntimeHdrpFallback(Shader hdrpLit, string matName, Material original)
        {
            Color baseColor = new Color(0.96f, 0.95f, 0.91f, 1f);
            bool doubleSided = true;
            float smoothness = 0.22f;

            if (!string.IsNullOrEmpty(matName))
            {
                string lower = matName.ToLowerInvariant();
                if (lower.Contains("band"))
                {
                    baseColor = new Color(0.11f, 0.17f, 0.13f, 1f);
                    smoothness = 0.42f;
                    doubleSided = false;
                }
                else if (lower.Contains("cork"))
                {
                    baseColor = new Color(0.94f, 0.91f, 0.83f, 1f);
                    smoothness = 0.34f;
                    doubleSided = false;
                }
                else if (lower.Contains("shaft"))
                {
                    baseColor = new Color(0.90f, 0.87f, 0.78f, 1f);
                    smoothness = 0.32f;
                    doubleSided = false;
                }
                else if (lower.Contains("thread"))
                {
                    baseColor = new Color(0.84f, 0.82f, 0.74f, 1f);
                    smoothness = 0.22f;
                    doubleSided = false;
                }
                else if (lower.Contains("barb"))
                {
                    baseColor = new Color(0.91f, 0.89f, 0.84f, 1f);
                    smoothness = 0.18f;
                    doubleSided = true;
                }
                else if (lower.Contains("feather"))
                {
                    baseColor = new Color(0.98f, 0.97f, 0.94f, 1f);
                    smoothness = 0.18f;
                    doubleSided = true;
                }
            }
            else if (original != null && original.HasProperty("_Color"))
            {
                baseColor = original.color;
                baseColor.a = 1f;
            }

            Material mat = new Material(hdrpLit)
            {
                name = string.IsNullOrEmpty(matName) ? "Mat_ShuttleRuntimeHDRP" : $"Mat_ShuttleRuntime_{matName}"
            };

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_SurfaceType")) mat.SetFloat("_SurfaceType", 0f); // Opaque
            if (doubleSided)
            {
                if (mat.HasProperty("_DoubleSidedEnable")) mat.SetFloat("_DoubleSidedEnable", 1f);
                if (mat.HasProperty("_CullMode")) mat.SetFloat("_CullMode", 0f);
                if (mat.HasProperty("_CullModeForward")) mat.SetFloat("_CullModeForward", 0f);
                if (mat.HasProperty("_OpaqueCullMode")) mat.SetFloat("_OpaqueCullMode", 0f);
                mat.EnableKeyword("_DOUBLESIDED_ON");
            }

            runtimeFallbackMaterials.Add(mat);
            return mat;
        }

        private static void DestroyImmediateOrRuntime(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
            {
                Destroy(obj);
            }
            else
            {
                DestroyImmediate(obj);
            }
        }
    }
}
