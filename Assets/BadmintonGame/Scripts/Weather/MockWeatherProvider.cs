using System;
using System.Collections;
using UnityEngine;

namespace BadmintonGame.Weather
{
    /// <summary>
    /// Provides simulated Taiwan outdoor weather presets for testing.
    /// Always explicitly flags data as simulated test data (never real observation).
    /// </summary>
    public class MockWeatherProvider : IWeatherProvider
    {
        public string ProviderName => "模擬氣象測試資料 (Mock)";
        public bool IsSimulated => true;

        private static readonly WeatherData[] Presets =
        {
            new WeatherData
            {
                locationName = "標準戶外球場（無風基準）",
                stationId = "MOCK-00",
                temperatureCelsius = 25.0f,
                humidityPercent = 60f,
                windSpeedMps = 0.0f,
                windDirectionDegrees = 0f,
                rainfallMmPerHr = 0f,
                isSimulatedTestData = true,
                sourceLabel = "【測試資料・模擬氣象】無風晴朗（基本對打）",
                observationTimeText = "測試預設 #0"
            },
            new WeatherData
            {
                locationName = "桃園介壽公園戶外球場（模擬測試）",
                stationId = "MOCK-01",
                temperatureCelsius = 26.5f,
                humidityPercent = 68f,
                windSpeedMps = 2.4f,
                windDirectionDegrees = 65f, // 東北風（斜向吹往西南）
                rainfallMmPerHr = 0f,
                isSimulatedTestData = true,
                sourceLabel = "【測試資料・模擬氣象】微風晴朗",
                observationTimeText = "測試預設 #1"
            },
            new WeatherData
            {
                locationName = "新竹海濱球場（測試場景）",
                stationId = "MOCK-02",
                temperatureCelsius = 24.0f,
                humidityPercent = 74f,
                windSpeedMps = 6.2f,
                windDirectionDegrees = 90f, // 強側風（由東吹向西）
                rainfallMmPerHr = 0f,
                isSimulatedTestData = true,
                sourceLabel = "【測試資料・模擬氣象】強側風",
                observationTimeText = "測試預設 #2"
            },
            new WeatherData
            {
                locationName = "高雄午後球場（測試場景）",
                stationId = "MOCK-03",
                temperatureCelsius = 33.5f,
                humidityPercent = 82f,
                windSpeedMps = 0.6f,
                windDirectionDegrees = 180f, // 南風微弱
                rainfallMmPerHr = 0f,
                isSimulatedTestData = true,
                sourceLabel = "【測試資料・模擬氣象】高溫高濕",
                observationTimeText = "測試預設 #3"
            },
            new WeatherData
            {
                locationName = "基隆河濱球場（測試場景）",
                stationId = "MOCK-04",
                temperatureCelsius = 21.0f,
                humidityPercent = 93f,
                windSpeedMps = 4.0f,
                windDirectionDegrees = 0f, // 北風逆/順風 + 降雨
                rainfallMmPerHr = 6.5f,
                isSimulatedTestData = true,
                sourceLabel = "【測試資料・模擬氣象】小雨強風",
                observationTimeText = "測試預設 #4"
            }
        };

        private int currentPresetIndex;

        public int PresetCount => Presets.Length;
        public int CurrentPresetIndex => currentPresetIndex;

        public void SetPresetIndex(int index)
        {
            if (Presets.Length == 0)
            {
                return;
            }
            currentPresetIndex = ((index % Presets.Length) + Presets.Length) % Presets.Length;
        }

        public void CycleNextPreset()
        {
            SetPresetIndex(currentPresetIndex + 1);
        }

        public IEnumerator FetchWeatherAsync(string locationOrStationId, Action<WeatherData> onSuccess, Action<string> onError)
        {
            WeatherData data = Presets[currentPresetIndex];
            data.isSimulatedTestData = true;
            data.hasOfficialMeasurements = false;
            data.weatherMode = data.rainfallMmPerHr > 0.05f ? WeatherMode.OvercastDrizzle : WeatherMode.SunnyBreezy;
            data.weatherModeLabel = data.weatherMode == WeatherMode.OvercastDrizzle ? "陰天毛毛雨（模擬）" : "晴天微風（模擬）";
            data.observationDateText = "模擬測試";
            data.observationTimeText = $"{data.observationTimeText} ({DateTime.Now:HH:mm:ss})";
            onSuccess?.Invoke(data);
            yield break;
        }
    }
}
