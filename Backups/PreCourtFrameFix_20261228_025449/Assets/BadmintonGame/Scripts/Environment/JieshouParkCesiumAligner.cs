using System;
using System.Collections;
using System.Threading.Tasks;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;
using BadmintonGame.Weather;

namespace BadmintonGame.Environment
{
    /// <summary>
    /// Double-precision geospatial alignment controller that anchors the existing CesiumGeoreference
    /// and Google Photorealistic 3D Tiles to the real outdoor badminton court in
    /// 桃園市桃園區介壽公園 (Jieshou Park, Taoyuan District, Taoyuan City) while keeping the
    /// entire badminton gameplay world (court, net, colliders, player, AI) locked at Unity (0, 0, 0).
    /// </summary>
    [ExecuteAlways]
    public class JieshouParkCesiumAligner : MonoBehaviour
    {
        [Header("Double-Precision Georeference Origin (WGS84)")]
        [Tooltip("Double-precision WGS84 latitude (deg) aligned to Unity court center (0, 0, 0).")]
        [SerializeField] private double originLatitude = JieshouParkSiteData.ParkReferenceLatitude;
        [Tooltip("Double-precision WGS84 longitude (deg) aligned to Unity court center (0, 0, 0).")]
        [SerializeField] private double originLongitude = JieshouParkSiteData.ParkReferenceLongitude;
        [Tooltip("Double-precision WGS84 ellipsoidal height (m) of the real ground at court center.")]
        [SerializeField] private double originGroundHeightMeters = JieshouParkSiteData.DefaultEllipsoidalHeightMeters;
        [Tooltip("Real-world compass bearing (deg) that Unity court +Z faces (0 = North, 90 = East, 180 = South, 270 = West).")]
        [SerializeField] private double courtForwardAzimuthDegrees = 0.0;

        [Header("Manual Scene Alignment Protection")]
        [Tooltip("When enabled (recommended), Play Mode & OnEnable NEVER overwrite CesiumGeoreference Transform (Position/Rotation/Scale) or Lat/Lon/Height aligned manually in the scene.")]
        [SerializeField] private bool preserveSceneGeoreferenceTransform = true;

        [Header("Ground Fit & Anti-Z-Fighting")]
        [Tooltip("Places Cesium ground this many meters below Y=0 when explicitly applying double-precision origin via Alignment Tool.")]
        [Range(0.0f, 0.50f)]
        [SerializeField] private double groundSinkClearanceMeters = 0.08;
        [Tooltip("Automatically sample Google Photorealistic 3D Tiles height when entering Play Mode. Disabled by default so manual height alignment is never altered.")]
        [SerializeField] private bool autoSampleGroundHeightOnPlay = false;
        [Tooltip("True once the user has visually confirmed sub-meter alignment against Google 3D Tiles in Scene/Game View.")]
        [SerializeField] private bool alignmentVerifiedByUser = false;

        [Header("Court Visual Integration Mode")]
        [SerializeField] private CourtVisualBlendMode visualBlendMode = CourtVisualBlendMode.IntegratedOutdoorPad;
        [SerializeField] private GameObject integratedCourtPadRoot;
        [SerializeField] private GameObject courtLinesAndNetRoot;

        [Header("Google Photorealistic 3D Tiles Quality & HDRP Integration")]
        [Tooltip("Lower SSE = sharper close-up detail on park trees & buildings (8.0 balances crisp park visuals with smooth HDRP FPS & lean RAM).")]
        [Range(2.0f, 16.0f)]
        [SerializeField] private float maximumScreenSpaceError = 8.0f;
        [Tooltip("Keep true under HDRP physical lighting so Google 3D Tiles react naturally to Sunny & OvercastDrizzle lighting instead of rendering overly dark.")]
        [SerializeField] private bool ignoreKhrMaterialsUnlitForHdrp = true;
        [Tooltip("Keep true to display required Google Maps / Cesium data attribution on screen.")]
        [SerializeField] private bool showRequiredMapAttribution = true;

        [Header("Scene References (Auto-Resolved to Existing Scene Objects)")]
        [SerializeField] private CesiumGeoreference cesiumGeoreference;
        [SerializeField] private Cesium3DTileset googlePhotorealisticTileset;
        [SerializeField] private GeographicCourtAligner courtAligner;
        [SerializeField] private WeatherManager weatherManager;

        private bool hasCapturedInitialFromScene;
        private bool isSamplingHeight;
        private bool hasSampledHeightThisSession;
        private double lastSampledRawGroundHeight = double.NaN;
        private string lastAlignmentNote = "等待於 Scene/Game 視窗確認球場對齊";
        private Coroutine samplingCoroutine;

        public double OriginLatitude => originLatitude;
        public double OriginLongitude => originLongitude;
        public double OriginGroundHeightMeters => originGroundHeightMeters;
        public double CourtForwardAzimuthDegrees => courtForwardAzimuthDegrees;
        public double GroundSinkClearanceMeters => groundSinkClearanceMeters;
        public bool AlignmentVerifiedByUser => alignmentVerifiedByUser;
        public CourtVisualBlendMode VisualBlendMode => visualBlendMode;
        public float MaximumScreenSpaceError => maximumScreenSpaceError;
        public double LastSampledRawGroundHeight => lastSampledRawGroundHeight;
        public string LastAlignmentNote => lastAlignmentNote;
        public CesiumGeoreference Georeference => cesiumGeoreference;
        public Cesium3DTileset PrimaryTileset => googlePhotorealisticTileset;

        public void ConfigureReferences(
            CesiumGeoreference georef,
            Cesium3DTileset tileset,
            GeographicCourtAligner aligner,
            WeatherManager weather,
            GameObject padRoot = null,
            GameObject linesNetRoot = null)
        {
            cesiumGeoreference = georef;
            googlePhotorealisticTileset = tileset;
            courtAligner = aligner;
            weatherManager = weather;
            if (padRoot != null) integratedCourtPadRoot = padRoot;
            if (linesNetRoot != null) courtLinesAndNetRoot = linesNetRoot;
        }

        private void OnEnable()
        {
            ResolveMissingReferences();

            if (preserveSceneGeoreferenceTransform)
            {
                // Respect the user's manually aligned CesiumGeoreference Transform & coordinates 100%:
                // only read heading/coordinates for WeatherManager wind sync and apply non-transform visual/tileset settings.
                SyncFieldsFromSceneGeoreferenceWithoutMutating();
                ApplyTilesetQualitySettings();
                ApplyCourtVisualBlendMode();
                SyncCompassAzimuthToWeather();
                return;
            }

            if (!hasCapturedInitialFromScene && cesiumGeoreference != null &&
                JieshouParkSiteData.IsNearTaoyuanJieshouPark(cesiumGeoreference.latitude, cesiumGeoreference.longitude))
            {
                CaptureFromCurrentGeoreference();
            }

            ApplyAllSettings();

            if (Application.isPlaying && autoSampleGroundHeightOnPlay && !hasSampledHeightThisSession)
            {
                BeginGroundHeightSampling();
            }
        }

        private void OnDisable()
        {
            if (samplingCoroutine != null)
            {
                StopCoroutine(samplingCoroutine);
                samplingCoroutine = null;
            }
            isSamplingHeight = false;
        }

        private void OnValidate()
        {
            ResolveMissingReferences();
            if (preserveSceneGeoreferenceTransform)
            {
                SyncFieldsFromSceneGeoreferenceWithoutMutating();
                ApplyCourtVisualBlendMode();
                SyncCompassAzimuthToWeather();
                return;
            }
            ApplyAllSettings();
        }

        private void SyncFieldsFromSceneGeoreferenceWithoutMutating()
        {
            if (cesiumGeoreference == null)
            {
                return;
            }

            originLatitude = cesiumGeoreference.latitude;
            originLongitude = cesiumGeoreference.longitude;
            originGroundHeightMeters = cesiumGeoreference.height;
            courtForwardAzimuthDegrees = NormalizeDegrees(-cesiumGeoreference.transform.eulerAngles.y);
            hasCapturedInitialFromScene = true;
        }

        /// <summary>
        /// Captures the existing CesiumGeoreference's double-precision coordinates and heading
        /// without overwriting the user's current scene placement.
        /// </summary>
        [ContextMenu("Capture From Current CesiumGeoreference")]
        public void CaptureFromCurrentGeoreference()
        {
            ResolveMissingReferences();
            if (cesiumGeoreference == null)
            {
                return;
            }

            originLatitude = cesiumGeoreference.latitude;
            originLongitude = cesiumGeoreference.longitude;
            originGroundHeightMeters = cesiumGeoreference.height - groundSinkClearanceMeters;

            // CesiumGeoreference localRotation Y = -courtForwardAzimuthDegrees
            float currentYaw = cesiumGeoreference.transform.eulerAngles.y;
            courtForwardAzimuthDegrees = NormalizeDegrees(-currentYaw);
            hasCapturedInitialFromScene = true;
            lastAlignmentNote = $"已讀取現有 CesiumGeoreference 座標 ({originLatitude:F7}, {originLongitude:F7}, H={originGroundHeightMeters:F2}m)";
        }

        public void SetDoublePrecisionOrigin(double latitude, double longitude, double groundHeightMeters, double forwardAzimuthDeg)
        {
            originLatitude = Math.Clamp(latitude, -90.0, 90.0);
            originLongitude = Math.Clamp(longitude, -180.0, 180.0);
            originGroundHeightMeters = groundHeightMeters;
            courtForwardAzimuthDegrees = NormalizeDegrees(forwardAzimuthDeg);
            hasCapturedInitialFromScene = true;
            ApplyGeoreferenceOriginAndHeadingExplicit();
            ApplyTilesetQualitySettings();
            ApplyCourtVisualBlendMode();
            SyncCompassAzimuthToWeather();
        }

        /// <summary>
        /// Moves the real-world ground relative to the fixed badminton court in court local meters:
        /// positive deltaForward shifts the court forward (+Z) over the map,
        /// positive deltaRight shifts the court right (+X) over the map,
        /// positive deltaUp raises the court relative to the real ground.
        /// </summary>
        public void NudgeCourtPositionMeters(double deltaRightMeters, double deltaForwardMeters, double deltaUpMeters)
        {
            ResolveMissingReferences();
            JieshouParkSiteData.OffsetLatLonByCourtMeters(
                originLatitude,
                originLongitude,
                courtForwardAzimuthDegrees,
                deltaRightMeters,
                deltaForwardMeters,
                out double newLat,
                out double newLon);

            originLatitude = newLat;
            originLongitude = newLon;
            originGroundHeightMeters += deltaUpMeters;
            hasCapturedInitialFromScene = true;
            ApplyGeoreferenceOriginAndHeadingExplicit();
            SyncCompassAzimuthToWeather();
        }

        public void NudgeCourtHeadingDegrees(double deltaDegrees)
        {
            ResolveMissingReferences();
            courtForwardAzimuthDegrees = NormalizeDegrees(courtForwardAzimuthDegrees + deltaDegrees);
            hasCapturedInitialFromScene = true;
            ApplyGeoreferenceOriginAndHeadingExplicit();
            SyncCompassAzimuthToWeather();
        }

        public void SetVisualBlendMode(CourtVisualBlendMode mode)
        {
            visualBlendMode = mode;
            ApplyCourtVisualBlendMode();
        }

        public void SetGroundSinkClearance(double meters)
        {
            groundSinkClearanceMeters = Math.Clamp(meters, 0.0, 0.50);
            if (!preserveSceneGeoreferenceTransform)
            {
                ApplyGeoreferenceTransform();
            }
        }

        public void SetTilesetScreenSpaceError(float sse)
        {
            maximumScreenSpaceError = Mathf.Clamp(sse, 2.0f, 16.0f);
            ApplyTilesetQualitySettings();
        }

        public void SetAlignmentVerified(bool verified)
        {
            alignmentVerifiedByUser = verified;
        }

        [ContextMenu("Apply All Geospatial & Tileset Settings")]
        public void ApplyAllSettings()
        {
            ResolveMissingReferences();
            if (!preserveSceneGeoreferenceTransform)
            {
                ApplyGeoreferenceTransform();
            }
            else
            {
                SyncFieldsFromSceneGeoreferenceWithoutMutating();
            }
            ApplyTilesetQualitySettings();
            ApplyCourtVisualBlendMode();
            SyncCompassAzimuthToWeather();
        }

        [ContextMenu("Sample Real Ground Height From Google 3D Tiles")]
        public void SampleGroundHeightNow()
        {
            ResolveMissingReferences();
            if (Application.isPlaying)
            {
                BeginGroundHeightSampling();
            }
            else
            {
                _ = SampleGroundHeightMostDetailedAsync();
            }
        }

        private void ApplyGeoreferenceTransform()
        {
            if (cesiumGeoreference == null || preserveSceneGeoreferenceTransform)
            {
                return;
            }

            ApplyGeoreferenceOriginAndHeadingExplicit();
        }

        /// <summary>
        /// Explicitly updates CesiumGeoreference double-precision origin &amp; Y-heading when invoked
        /// from the Alignment Tool, while preserving any manual Transform position/scale offset.
        /// </summary>
        private void ApplyGeoreferenceOriginAndHeadingExplicit()
        {
            if (cesiumGeoreference == null)
            {
                return;
            }

            cesiumGeoreference.Initialize();
            double targetOriginHeight = originGroundHeightMeters + groundSinkClearanceMeters;
            cesiumGeoreference.SetOriginLongitudeLatitudeHeight(originLongitude, originLatitude, targetOriginHeight);

            Vector3 euler = cesiumGeoreference.transform.eulerAngles;
            cesiumGeoreference.transform.rotation = Quaternion.Euler(euler.x, -(float)courtForwardAzimuthDegrees, euler.z);
        }

        private void ApplyTilesetQualitySettings()
        {
            if (googlePhotorealisticTileset == null)
            {
                return;
            }

            if (Mathf.Abs(googlePhotorealisticTileset.maximumScreenSpaceError - maximumScreenSpaceError) > 0.05f)
            {
                googlePhotorealisticTileset.maximumScreenSpaceError = maximumScreenSpaceError;
            }

            if (!googlePhotorealisticTileset.preloadAncestors)
            {
                googlePhotorealisticTileset.preloadAncestors = true;
            }
            if (!googlePhotorealisticTileset.preloadSiblings)
            {
                googlePhotorealisticTileset.preloadSiblings = true;
            }
            if (googlePhotorealisticTileset.forbidHoles)
            {
                googlePhotorealisticTileset.forbidHoles = false;
            }
            if (!googlePhotorealisticTileset.enableFogCulling)
            {
                googlePhotorealisticTileset.enableFogCulling = true;
            }
            const long targetCacheBytes = 256L * 1024L * 1024L;
            if (googlePhotorealisticTileset.maximumCachedBytes > targetCacheBytes)
            {
                googlePhotorealisticTileset.maximumCachedBytes = targetCacheBytes;
            }
            if (googlePhotorealisticTileset.createPhysicsMeshes)
            {
                // Disable mesh colliders on streamed photogrammetry tiles:
                // prevents physics conflicts with LogicCollidersRoot and boosts FPS significantly.
                googlePhotorealisticTileset.createPhysicsMeshes = false;
            }
            if (googlePhotorealisticTileset.ignoreKhrMaterialsUnlit != ignoreKhrMaterialsUnlitForHdrp)
            {
                googlePhotorealisticTileset.ignoreKhrMaterialsUnlit = ignoreKhrMaterialsUnlitForHdrp;
            }
            if (googlePhotorealisticTileset.showCreditsOnScreen != showRequiredMapAttribution)
            {
                googlePhotorealisticTileset.showCreditsOnScreen = showRequiredMapAttribution;
            }
        }

        private void ApplyCourtVisualBlendMode()
        {
            if (integratedCourtPadRoot != null)
            {
                integratedCourtPadRoot.SetActive(visualBlendMode == CourtVisualBlendMode.IntegratedOutdoorPad);
            }
            if (courtLinesAndNetRoot != null)
            {
                courtLinesAndNetRoot.SetActive(true);
            }
        }

        private void SyncCompassAzimuthToWeather()
        {
            float az = (float)NormalizeDegrees(courtForwardAzimuthDegrees);
            if (courtAligner != null)
            {
                courtAligner.SetCourtForwardAzimuth(az);
            }
            else if (weatherManager != null)
            {
                weatherManager.SetCourtForwardAzimuth(az);
            }
        }

        public string GetVenueStatusLabel()
        {
            string alignTag = alignmentVerifiedByUser ? "已確認對齊" : "可微調對齊";
            return $"{JieshouParkSiteData.VenueNameZh}（方位 {courtForwardAzimuthDegrees:F1}° · {alignTag}）";
        }

        private void BeginGroundHeightSampling()
        {
            if (!gameObject.activeInHierarchy || isSamplingHeight)
            {
                return;
            }
            if (samplingCoroutine != null)
            {
                StopCoroutine(samplingCoroutine);
            }
            samplingCoroutine = StartCoroutine(SampleGroundHeightCoroutine());
        }

        private IEnumerator SampleGroundHeightCoroutine()
        {
            isSamplingHeight = true;
            yield return new WaitForSecondsRealtime(1.0f);

            const int maxAttempts = 4;
            for (int i = 0; i < maxAttempts; i++)
            {
                Task<bool> task = SampleGroundHeightMostDetailedAsync();
                while (!task.IsCompleted)
                {
                    yield return null;
                }

                if (!task.IsFaulted && task.Result)
                {
                    hasSampledHeightThisSession = true;
                    break;
                }

                yield return new WaitForSecondsRealtime(2.0f);
            }

            isSamplingHeight = false;
            samplingCoroutine = null;
        }

        public async Task<bool> SampleGroundHeightMostDetailedAsync()
        {
            ResolveMissingReferences();
            if (googlePhotorealisticTileset == null || !googlePhotorealisticTileset.isActiveAndEnabled || cesiumGeoreference == null)
            {
                return false;
            }

            // Sample 5 points across the 13.4m x 6.1m court footprint (center + 4 court corners)
            double[,] offsets =
            {
                { 0.0, 0.0 },
                { -2.5, -5.5 },
                { 2.5, -5.5 },
                { -2.5, 5.5 },
                { 2.5, 5.5 }
            };

            double3[] queries = new double3[5];
            for (int i = 0; i < 5; i++)
            {
                JieshouParkSiteData.OffsetLatLonByCourtMeters(
                    originLatitude,
                    originLongitude,
                    courtForwardAzimuthDegrees,
                    offsets[i, 0],
                    offsets[i, 1],
                    out double qLat,
                    out double qLon);
                queries[i] = new double3(qLon, qLat, originGroundHeightMeters);
            }

            try
            {
                CesiumSampleHeightResult result = await googlePhotorealisticTileset.SampleHeightMostDetailed(queries);
                if (result == null || result.sampleSuccess == null || result.longitudeLatitudeHeightPositions == null)
                {
                    return false;
                }

                double[] validHeights = new double[queries.Length];
                int validCount = 0;

                for (int i = 0; i < result.sampleSuccess.Length && i < result.longitudeLatitudeHeightPositions.Length; i++)
                {
                    if (!result.sampleSuccess[i])
                    {
                        continue;
                    }

                    double h = result.longitudeLatitudeHeightPositions[i].z;
                    // Reasonable Taoyuan District WGS84 ellipsoidal height bounds (50m..220m)
                    if (double.IsNaN(h) || double.IsInfinity(h) || h < 50.0 || h > 220.0)
                    {
                        continue;
                    }

                    validHeights[validCount++] = h;
                }

                if (validCount == 0)
                {
                    return false;
                }

                // Use lower-quartile height so overhanging tree canopy never lifts the court off the ground
                Array.Sort(validHeights, 0, validCount);
                double sampledGround = validCount >= 3 ? validHeights[1] : validHeights[0];

                lastSampledRawGroundHeight = sampledGround;
                originGroundHeightMeters = sampledGround;
                ApplyGeoreferenceOriginAndHeadingExplicit();

                lastAlignmentNote = $"已採樣 Google 3D Tiles 真實地面高程：{sampledGround:F2}m（有效點 {validCount}/5）";
                Debug.Log($"[JieshouParkCesiumAligner] {lastAlignmentNote}");
                return true;
            }
            catch (Exception ex)
            {
                lastAlignmentNote = $"高度採樣略過：{ex.Message}";
                return false;
            }
        }

        public void ResolveMissingReferences()
        {
            if (cesiumGeoreference == null)
            {
                cesiumGeoreference = FindAnyObjectByType<CesiumGeoreference>();
            }

            if (googlePhotorealisticTileset == null)
            {
                Cesium3DTileset[] allTilesets = FindObjectsByType<Cesium3DTileset>(FindObjectsInactive.Include);
                foreach (Cesium3DTileset ts in allTilesets)
                {
                    if (ts == null) continue;
                    if (ts.ionAssetID == JieshouParkSiteData.GooglePhotorealistic3DTilesAssetId)
                    {
                        googlePhotorealisticTileset = ts;
                        break;
                    }
                    if (googlePhotorealisticTileset == null && ts.isActiveAndEnabled)
                    {
                        googlePhotorealisticTileset = ts;
                    }
                }
                if (googlePhotorealisticTileset == null && allTilesets.Length > 0)
                {
                    googlePhotorealisticTileset = allTilesets[0];
                }
            }

            if (courtAligner == null)
            {
                courtAligner = FindAnyObjectByType<GeographicCourtAligner>();
            }

            if (weatherManager == null)
            {
                weatherManager = FindAnyObjectByType<WeatherManager>();
            }
        }

        private static double NormalizeDegrees(double deg)
        {
            double r = deg % 360.0;
            return r < 0.0 ? r + 360.0 : r;
        }
    }
}
