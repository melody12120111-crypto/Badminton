using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using BadmintonGame.Environment;
using BadmintonGame.Physics;

namespace BadmintonGame.Weather
{
    public enum WeatherSourceMode
    {
        SimulatedMockOnly = 0,
        CwaApiWithMockFallback = 1,
        TainanHistoricalJson = 2
    }

    /// <summary>
    /// Independent weather module supporting offline Tainan Station (467410) historical JSON files
    /// (default, F1 toggles SunnyBreezy <-> OvercastDrizzle without interrupting the match),
    /// as well as preserved Mock and live CWA API modes.
    /// Feeds aerodynamic parameters into ShuttlecockPhysics and drives HDRP atmosphere visuals.
    /// </summary>
    public class WeatherManager : MonoBehaviour
    {
        [Header("Data Source Configuration")]
        [SerializeField] private WeatherSourceMode sourceMode = WeatherSourceMode.TainanHistoricalJson;
        [SerializeField] private WeatherMode initialWeatherMode = WeatherMode.SunnyBreezy;
        [SerializeField] private string cwaStationId = "C0C480";
        [SerializeField] private float autoRefreshIntervalSeconds = 120f;
        [SerializeField] private bool allowF1MockCycle = true;

        [Header("Offline Historical JSON Assets (Optional Build Fallbacks)")]
        [SerializeField] private TextAsset tainanSunnyJsonAsset = null;
        [SerializeField] private TextAsset tainanDrizzleJsonAsset = null;

        [Header("Court & Physics Integration")]
        [SerializeField] private ShuttlecockPhysics shuttlecockPhysics;
        [Tooltip("Compass bearing (deg) of the court's +Z axis (0 = +Z faces North).")]
        [SerializeField] private float courtForwardAzimuthDegrees = 0f;
        [Tooltip("Scales real meteorological wind speed to balanced, playable shuttlecock drift.")]
        [Range(0.10f, 1.0f)]
        [SerializeField] private float windEffectScale = 0.45f;
        [Tooltip("Caps effective gameplay wind speed so rallies remain playable even on breezy days.")]
        [Range(0.5f, 4.5f)]
        [SerializeField] private float maxPlayableWindMps = 2.4f;
        [SerializeField] private Transform windDirectionIndicator;
        [SerializeField] private WeatherVisualController weatherVisualController;

        private readonly TainanHistoricalWeatherProvider tainanHistoricalProvider = new TainanHistoricalWeatherProvider();
        private readonly MockWeatherProvider mockProvider = new MockWeatherProvider();
        private readonly CwaWeatherProvider cwaProvider = new CwaWeatherProvider();

        private WeatherData currentWeather;
        private string lastStatusNote = "";
        private float refreshTimer;

        public WeatherSourceMode SourceMode => sourceMode;
        public WeatherMode CurrentWeatherMode => currentWeather.weatherMode;
        public WeatherData CurrentWeather => currentWeather;
        public string LastStatusNote => lastStatusNote;
        public int CurrentMockPresetIndex => mockProvider.CurrentPresetIndex;

        public event Action<WeatherData> OnWeatherUpdated;

        public void Configure(ShuttlecockPhysics shuttle, Transform windArrow = null)
        {
            shuttlecockPhysics = shuttle;
            windDirectionIndicator = windArrow;
        }

        private void Awake()
        {
            tainanHistoricalProvider.SetFallbackAssets(tainanSunnyJsonAsset, tainanDrizzleJsonAsset);
            tainanHistoricalProvider.SetMode(initialWeatherMode);

            if (weatherVisualController == null)
            {
                weatherVisualController = GetComponent<WeatherVisualController>();
                if (weatherVisualController == null)
                {
                    weatherVisualController = gameObject.AddComponent<WeatherVisualController>();
                }
            }
        }

        private void Start()
        {
            if (shuttlecockPhysics == null)
            {
                shuttlecockPhysics = FindAnyObjectByType<ShuttlecockPhysics>();
            }
            if (windDirectionIndicator != null)
            {
                windDirectionIndicator.position = CourtDimensions.CourtToWorldPoint(new Vector3(-3.65f, 1.95f, 0f));
            }
            RefreshWeatherNow();
        }

        private void Update()
        {
            if (allowF1MockCycle && Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame)
            {
                ToggleOrCycleWeather();
            }

            // Offline historical JSON does not need live auto-refresh
            if (sourceMode != WeatherSourceMode.TainanHistoricalJson && autoRefreshIntervalSeconds > 5f)
            {
                refreshTimer += Time.deltaTime;
                if (refreshTimer >= autoRefreshIntervalSeconds)
                {
                    refreshTimer = 0f;
                    RefreshWeatherNow();
                }
            }
        }

        public void SetCourtForwardAzimuth(float azimuthDegrees)
        {
            courtForwardAzimuthDegrees = azimuthDegrees;
            ApplyWeatherToPhysicsAndVisuals();
        }

        /// <summary>
        /// Toggles SunnyBreezy <-> OvercastDrizzle in Tainan Historical JSON mode (without resetting match state),
        /// or cycles mock presets if in Mock mode.
        /// </summary>
        public void ToggleOrCycleWeather()
        {
            if (sourceMode == WeatherSourceMode.TainanHistoricalJson)
            {
                tainanHistoricalProvider.ToggleMode();
                RefreshWeatherNow();
            }
            else
            {
                CycleMockWeatherPreset();
            }
        }

        /// <summary>
        /// Switches directly between SunnyBreezy and OvercastDrizzle offline JSON records without resetting the match.
        /// </summary>
        public void SetTainanWeatherMode(WeatherMode mode)
        {
            sourceMode = WeatherSourceMode.TainanHistoricalJson;
            tainanHistoricalProvider.SetMode(mode);
            RefreshWeatherNow();
        }

        public void CycleMockWeatherPreset()
        {
            if (sourceMode == WeatherSourceMode.TainanHistoricalJson)
            {
                ToggleOrCycleWeather();
                return;
            }

            sourceMode = WeatherSourceMode.SimulatedMockOnly;
            mockProvider.CycleNextPreset();
            RefreshWeatherNow();
        }

        public void SetMockWeatherPreset(int presetIndex)
        {
            sourceMode = WeatherSourceMode.SimulatedMockOnly;
            mockProvider.SetPresetIndex(presetIndex);
            RefreshWeatherNow();
        }

        public void RefreshWeatherNow()
        {
            if (sourceMode == WeatherSourceMode.TainanHistoricalJson)
            {
                // Synchronous, 100% offline load for instant lag-free F1 toggling during rallies
                currentWeather = tainanHistoricalProvider.LoadModeSynchronously(tainanHistoricalProvider.CurrentMode);
                lastStatusNote = currentWeather.hasOfficialMeasurements
                    ? $"{currentWeather.locationName} ({currentWeather.stationId}) 官方歷史觀測資料（離線 JSON）"
                    : "尚未匯入桃園官方歷史資料（請於 BadmintonGame > Weather 填入 CWA 授權碼或匯入桃園/新屋 CODiS CSV）";
                ApplyWeatherToPhysicsAndVisuals();
                return;
            }

            StopAllCoroutines();
            StartCoroutine(FetchWeatherRoutine());
        }

        private IEnumerator FetchWeatherRoutine()
        {
            if (sourceMode == WeatherSourceMode.CwaApiWithMockFallback)
            {
                bool cwaDone = false;
                bool cwaOk = false;

                yield return cwaProvider.FetchWeatherAsync(
                    cwaStationId,
                    data =>
                    {
                        currentWeather = data;
                        lastStatusNote = "CWA 真實資料載入成功";
                        cwaOk = true;
                        cwaDone = true;
                    },
                    err =>
                    {
                        lastStatusNote = $"{err}（已改用模擬測試資料）";
                        Debug.LogWarning($"[WeatherManager] {lastStatusNote}");
                        cwaOk = false;
                        cwaDone = true;
                    });

                if (cwaDone && cwaOk)
                {
                    ApplyWeatherToPhysicsAndVisuals();
                    yield break;
                }
            }
            else
            {
                lastStatusNote = "測試模式（模擬氣象，非真實觀測）";
            }

            yield return mockProvider.FetchWeatherAsync(
                cwaStationId,
                data =>
                {
                    currentWeather = data;
                    ApplyWeatherToPhysicsAndVisuals();
                },
                err => Debug.LogError($"[WeatherManager] Mock provider error: {err}")
            );
        }

        private void ApplyWeatherToPhysicsAndVisuals()
        {
            float effectiveAzimuth = Mathf.Repeat(courtForwardAzimuthDegrees - CourtDimensions.CourtRotation.eulerAngles.y, 360f);
            ShuttlecockEnvironmentParams env = currentWeather.ToShuttlecockEnvironmentParams(
                effectiveAzimuth,
                windEffectScale,
                maxPlayableWindMps);

            if (shuttlecockPhysics != null)
            {
                shuttlecockPhysics.SetEnvironmentParams(env);
            }

            if (windDirectionIndicator != null)
            {
                windDirectionIndicator.position = CourtDimensions.CourtToWorldPoint(new Vector3(-3.65f, 1.95f, 0f));
                Vector3 wind = env.windVelocityWorld;
                if (wind.sqrMagnitude > 0.001f)
                {
                    windDirectionIndicator.gameObject.SetActive(true);
                    windDirectionIndicator.rotation = Quaternion.LookRotation(wind.normalized, Vector3.up);
                }
                else
                {
                    windDirectionIndicator.gameObject.SetActive(false);
                }
            }

            if (weatherVisualController != null)
            {
                weatherVisualController.ApplyWeather(currentWeather, env);
            }

            OnWeatherUpdated?.Invoke(currentWeather);
        }
    }
}
