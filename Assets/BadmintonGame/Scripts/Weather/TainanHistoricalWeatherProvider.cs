using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace BadmintonGame.Weather
{
    /// <summary>
    /// JSON record schema stored under Assets/BadmintonGame/WeatherData/ for offline
    /// Tainan Weather Station (467410) historical observation playback.
    /// </summary>
    [Serializable]
    public class TainanHistoricalWeatherRecord
    {
        public string weatherMode = "SunnyBreezy";
        public string weatherModeLabel = "晴天微風";
        public string stationId = "467410";
        public string stationName = "臺南氣象站";
        public bool isOfficialDataLoaded = false;
        public string dataSource = "交通部中央氣象署 (CWA) 歷史觀測資料";
        public string datasetId = "";
        public string observationDate = "待匯入官方日期";
        public string observationTime = "--:--";
        public float temperatureCelsius = -999f;
        public float humidityPercent = -999f;
        public float windSpeedMps = -999f;
        public float windDirectionDegrees = -999f;
        public float rainfallMmPerHr = -999f;
        public string weatherDescription = "";
        public string note = "";

        public WeatherData ToWeatherData(WeatherMode fallbackMode)
        {
            WeatherMode parsedMode = fallbackMode;
            if (!string.IsNullOrEmpty(weatherMode) &&
                Enum.TryParse(weatherMode, ignoreCase: true, out WeatherMode parsed))
            {
                parsedMode = parsed;
            }

            string modeLabel = !string.IsNullOrEmpty(weatherModeLabel)
                ? weatherModeLabel
                : (parsedMode == WeatherMode.SunnyBreezy ? "晴天微風" : "陰天毛毛雨");

            bool officialValid = isOfficialDataLoaded &&
                                 temperatureCelsius > -100f &&
                                 humidityPercent >= 0f &&
                                 windSpeedMps >= 0f &&
                                 rainfallMmPerHr >= 0f;

            string sourceText = officialValid
                ? (string.IsNullOrEmpty(dataSource) ? "中央氣象署官方歷史觀測資料" : dataSource)
                : "待匯入中央氣象署官方歷史資料（絕無偽造數值）";

            return new WeatherData
            {
                locationName = string.IsNullOrEmpty(stationName) ? "臺南氣象站" : stationName,
                stationId = string.IsNullOrEmpty(stationId) ? "467410" : stationId,
                temperatureCelsius = temperatureCelsius,
                humidityPercent = humidityPercent,
                windSpeedMps = windSpeedMps,
                windDirectionDegrees = windDirectionDegrees,
                rainfallMmPerHr = rainfallMmPerHr,
                isSimulatedTestData = false,
                sourceLabel = sourceText,
                observationDateText = string.IsNullOrEmpty(observationDate) ? "待匯入官方日期" : observationDate,
                observationTimeText = string.IsNullOrEmpty(observationTime) ? "--:--" : observationTime,
                weatherMode = parsedMode,
                weatherModeLabel = modeLabel,
                hasOfficialMeasurements = officialValid
            };
        }
    }

    /// <summary>
    /// Fully offline weather provider reading official CWA historical JSON files
    /// from Assets/BadmintonGame/WeatherData/ (prioritizing Taoyuan station JSON files
    /// taoyuan_sunny_breezy.json / taoyuan_overcast_drizzle.json, with fallback to legacy Tainan JSON
    /// and StreamingAssets / TextAsset for builds). Never fabricates official observations.
    /// </summary>
    public class TainanHistoricalWeatherProvider : IWeatherProvider
    {
        public const string TaoyuanSunnyFileName = "taoyuan_sunny_breezy.json";
        public const string TaoyuanOvercastDrizzleFileName = "taoyuan_overcast_drizzle.json";
        public const string SunnyFileName = "tainan_sunny_breezy.json";
        public const string OvercastDrizzleFileName = "tainan_overcast_drizzle.json";

        public string ProviderName => "桃園氣象站 (C0C480 / 467050) 離線歷史 JSON";
        public bool IsSimulated => false;

        private WeatherMode currentMode = WeatherMode.SunnyBreezy;
        private TextAsset sunnyFallbackAsset;
        private TextAsset drizzleFallbackAsset;

        public WeatherMode CurrentMode => currentMode;

        public void SetFallbackAssets(TextAsset sunnyJson, TextAsset drizzleJson)
        {
            sunnyFallbackAsset = sunnyJson;
            drizzleFallbackAsset = drizzleJson;
        }

        public void SetMode(WeatherMode mode)
        {
            currentMode = mode;
        }

        public WeatherMode ToggleMode()
        {
            currentMode = currentMode == WeatherMode.SunnyBreezy
                ? WeatherMode.OvercastDrizzle
                : WeatherMode.SunnyBreezy;
            return currentMode;
        }

        public WeatherData LoadModeSynchronously(WeatherMode mode)
        {
            currentMode = mode;
            string taoyuanFileName = mode == WeatherMode.SunnyBreezy ? TaoyuanSunnyFileName : TaoyuanOvercastDrizzleFileName;
            string legacyFileName = mode == WeatherMode.SunnyBreezy ? SunnyFileName : OvercastDrizzleFileName;
            TextAsset fallbackAsset = mode == WeatherMode.SunnyBreezy ? sunnyFallbackAsset : drizzleFallbackAsset;

            // Prefer official Taoyuan historical JSON first; never fabricate official measurements
            string rawJson = ReadOfflineJson(taoyuanFileName, null);
            if (!string.IsNullOrEmpty(rawJson))
            {
                try
                {
                    TainanHistoricalWeatherRecord record = JsonUtility.FromJson<TainanHistoricalWeatherRecord>(rawJson);
                    if (record != null)
                    {
                        return record.ToWeatherData(mode);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[HistoricalWeatherProvider] 解析 {taoyuanFileName} 失敗：{ex.Message}");
                }
            }

            string legacyJson = ReadOfflineJson(legacyFileName, fallbackAsset);
            if (!string.IsNullOrEmpty(legacyJson))
            {
                try
                {
                    TainanHistoricalWeatherRecord record = JsonUtility.FromJson<TainanHistoricalWeatherRecord>(legacyJson);
                    if (record != null)
                    {
                        return record.ToWeatherData(mode);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[HistoricalWeatherProvider] 解析 {legacyFileName} 失敗：{ex.Message}");
                }
            }

            // Safe offline fallback with missing sentinels (never fabricates official values)
            return new TainanHistoricalWeatherRecord
            {
                weatherMode = mode.ToString(),
                weatherModeLabel = mode == WeatherMode.SunnyBreezy ? "晴天微風" : "陰天毛毛雨",
                stationId = "467050",
                stationName = "桃園新屋氣象站（鄰近桃園區）",
                isOfficialDataLoaded = false,
                observationDate = "待匯入官方日期",
                observationTime = "--:--",
                temperatureCelsius = -999f,
                humidityPercent = -999f,
                windSpeedMps = -999f,
                windDirectionDegrees = -999f,
                rainfallMmPerHr = -999f
            }.ToWeatherData(mode);
        }

        public IEnumerator FetchWeatherAsync(string locationOrStationId, Action<WeatherData> onSuccess, Action<string> onError)
        {
            WeatherData data = LoadModeSynchronously(currentMode);
            onSuccess?.Invoke(data);
            yield break;
        }

        private static string ReadOfflineJson(string fileName, TextAsset fallbackAsset)
        {
            // 1. Editor / Project WeatherData folder
            string editorDataPath = Path.Combine(Application.dataPath, "BadmintonGame/WeatherData", fileName);
            if (File.Exists(editorDataPath))
            {
                return File.ReadAllText(editorDataPath);
            }

            // 2. Standalone StreamingAssets/WeatherData folder (if copied for builds)
            if (!string.IsNullOrEmpty(Application.streamingAssetsPath))
            {
                string streamingPath = Path.Combine(Application.streamingAssetsPath, "WeatherData", fileName);
                if (File.Exists(streamingPath))
                {
                    return File.ReadAllText(streamingPath);
                }
            }

            // 3. Serialized TextAsset reference (works in all offline builds)
            if (fallbackAsset != null && !string.IsNullOrEmpty(fallbackAsset.text))
            {
                return fallbackAsset.text;
            }

            return null;
        }
    }
}
