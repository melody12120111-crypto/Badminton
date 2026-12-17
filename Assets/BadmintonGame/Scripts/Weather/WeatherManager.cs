using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using BadmintonGame.Physics;

namespace BadmintonGame.Weather
{
    public enum WeatherSourceMode
    {
        SimulatedMockOnly = 0,
        CwaApiWithMockFallback = 1
    }

    /// <summary>
    /// Independent weather module managing simulated or real CWA weather data,
    /// feeding physical parameters into ShuttlecockPhysics and updating the 3D wind arrow.
    /// </summary>
    public class WeatherManager : MonoBehaviour
    {
        [Header("Data Source Configuration")]
        [SerializeField] private WeatherSourceMode sourceMode = WeatherSourceMode.SimulatedMockOnly;
        [SerializeField] private string cwaStationId = "466920";
        [SerializeField] private float autoRefreshIntervalSeconds = 120f;
        [SerializeField] private bool allowF1MockCycle = true;

        [Header("Court & Physics Integration")]
        [SerializeField] private ShuttlecockPhysics shuttlecockPhysics;
        [Tooltip("Compass bearing (deg) of the court's +Z axis (0 = +Z faces North).")]
        [SerializeField] private float courtForwardAzimuthDegrees = 0f;
        [Tooltip("Scales meteorological wind speed to balanced gameplay wind drift.")]
        [SerializeField] private float windEffectScale = 0.55f;
        [SerializeField] private Transform windDirectionIndicator;

        private readonly MockWeatherProvider mockProvider = new MockWeatherProvider();
        private readonly CwaWeatherProvider cwaProvider = new CwaWeatherProvider();

        private WeatherData currentWeather;
        private string lastStatusNote = "";
        private float refreshTimer;

        public WeatherData CurrentWeather => currentWeather;
        public string LastStatusNote => lastStatusNote;
        public int CurrentMockPresetIndex => mockProvider.CurrentPresetIndex;

        public event Action<WeatherData> OnWeatherUpdated;

        public void Configure(ShuttlecockPhysics shuttle, Transform windArrow = null)
        {
            shuttlecockPhysics = shuttle;
            windDirectionIndicator = windArrow;
        }

        private void Start()
        {
            if (shuttlecockPhysics == null)
            {
                shuttlecockPhysics = FindAnyObjectByType<ShuttlecockPhysics>();
            }
            RefreshWeatherNow();
        }

        private void Update()
        {
            if (allowF1MockCycle && Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame)
            {
                CycleMockWeatherPreset();
            }

            if (autoRefreshIntervalSeconds > 5f)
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

        public void CycleMockWeatherPreset()
        {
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
            ShuttlecockEnvironmentParams env = currentWeather.ToShuttlecockEnvironmentParams(courtForwardAzimuthDegrees, windEffectScale);

            if (shuttlecockPhysics != null)
            {
                shuttlecockPhysics.SetEnvironmentParams(env);
            }

            if (windDirectionIndicator != null)
            {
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

            OnWeatherUpdated?.Invoke(currentWeather);
        }
    }
}
