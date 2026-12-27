using UnityEngine;
using BadmintonGame.Weather;

namespace BadmintonGame.Environment
{
    /// <summary>
    /// Phase 4 helper that aligns a real geographic outdoor court model (Google Maps / GIS)
    /// and synchronizes its real-world compass bearing with WeatherManager wind direction.
    /// </summary>
    [RequireComponent(typeof(CourtEnvironmentRoot))]
    public class GeographicCourtAligner : MonoBehaviour
    {
        [Header("Geographic Orientation")]
        [Tooltip("Real-world compass bearing (deg) of the court's +Z axis (0 = +Z faces North, 90 = East).")]
        [SerializeField] private float courtForwardAzimuthDegrees = 0f;
        [SerializeField] private bool useRealGeographicScene = false;

        [Header("Optional Reference")]
        [SerializeField] private WeatherManager weatherManager;

        private CourtEnvironmentRoot environmentRoot;

        public float CourtForwardAzimuthDegrees => courtForwardAzimuthDegrees;
        public bool UseRealGeographicScene => useRealGeographicScene;

        public void SetCourtForwardAzimuth(float azimuthDegrees)
        {
            courtForwardAzimuthDegrees = Mathf.Repeat(azimuthDegrees, 360f);
            if (weatherManager == null)
            {
                weatherManager = FindAnyObjectByType<WeatherManager>();
            }
            if (weatherManager != null)
            {
                weatherManager.SetCourtForwardAzimuth(courtForwardAzimuthDegrees);
            }
        }

        public void ConfigureGeographicMode(bool useRealScene, float azimuthDegrees, WeatherManager weather = null)
        {
            useRealGeographicScene = useRealScene;
            courtForwardAzimuthDegrees = Mathf.Repeat(azimuthDegrees, 360f);
            if (weather != null)
            {
                weatherManager = weather;
            }
            if (environmentRoot == null)
            {
                environmentRoot = GetComponent<CourtEnvironmentRoot>();
            }
            ApplyConfiguration();
        }

        private void Awake()
        {
            environmentRoot = GetComponent<CourtEnvironmentRoot>();
            if (weatherManager == null)
            {
                weatherManager = FindAnyObjectByType<WeatherManager>();
            }
            ApplyConfiguration();
        }

        private void OnValidate()
        {
            if (environmentRoot == null)
            {
                environmentRoot = GetComponent<CourtEnvironmentRoot>();
            }
            ApplyConfiguration();
        }

        [ContextMenu("Apply Geographic Alignment")]
        public void ApplyConfiguration()
        {
            if (environmentRoot != null)
            {
                environmentRoot.UseRealGeographicVisual(useRealGeographicScene);
            }

            if (weatherManager != null)
            {
                weatherManager.SetCourtForwardAzimuth(courtForwardAzimuthDegrees);
            }
        }
    }
}
