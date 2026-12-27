using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace BadmintonGame.Weather
{
    /// <summary>
    /// Reserved provider for Taiwan Central Weather Administration (中央氣象署 CWA OpenData API).
    /// Reads API authorization key from local git-ignored Secrets/CwaApiSecrets.json or CWA_API_KEY env var.
    /// </summary>
    public class CwaWeatherProvider : IWeatherProvider
    {
        public string ProviderName => "臺灣中央氣象署 CWA API";
        public bool IsSimulated => false;

        // CWA Automatic Weather Station dataset (O-A0001-001)
        private const string BaseEndpoint = "https://opendata.cwa.gov.tw/api/v1/rest/datastore/O-A0001-001";

#pragma warning disable 0649
        [Serializable]
        private class SecretsConfig
        {
            public string cwaAuthorizationKey;
            public string defaultStationId;
            public string defaultLocationName;
        }

        [Serializable]
        private class CwaApiResponse
        {
            public string success;
            public CwaRecords records;
        }

        [Serializable]
        private class CwaRecords
        {
            public CwaStation[] Station;
        }

        [Serializable]
        private class CwaStation
        {
            public string StationName;
            public string StationId;
            public CwaObsTime ObsTime;
            public CwaWeatherElement WeatherElement;
        }

        [Serializable]
        private class CwaObsTime
        {
            public string DateTime;
        }

        [Serializable]
        private class CwaWeatherElement
        {
            public float AirTemperature;
            public float RelativeHumidity;
            public float WindSpeed;
            public float WindDirection;
            public CwaNow Now;
        }

        [Serializable]
        private class CwaNow
        {
            public float Precipitation;
        }
#pragma warning restore 0649

        public IEnumerator FetchWeatherAsync(string locationOrStationId, Action<WeatherData> onSuccess, Action<string> onError)
        {
            string apiKey = LoadAuthorizationKey(out string defaultStation);
            if (string.IsNullOrEmpty(apiKey) || apiKey == "YOUR_CWA_OPENDATA_API_KEY_HERE")
            {
                onError?.Invoke("尚未設定 CWA API 金鑰（請將 CwaApiSecrets.example.json 複製至 Secrets/CwaApiSecrets.json）。");
                yield break;
            }

            string stationId = string.IsNullOrEmpty(locationOrStationId) ? defaultStation : locationOrStationId;
            if (string.IsNullOrEmpty(stationId))
            {
                stationId = "C0C480"; // 預設桃園區自動氣象站（桃園站）
            }

            string url = $"{BaseEndpoint}?Authorization={UnityWebRequest.EscapeURL(apiKey)}&StationId={UnityWebRequest.EscapeURL(stationId)}";

            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.timeout = 10;
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke($"CWA API 連線失敗：{request.error}");
                    yield break;
                }

                string json = request.downloadHandler.text;
                if (!TryParseCwaResponse(json, out WeatherData parsed))
                {
                    onError?.Invoke("CWA API 回傳資料格式解析失敗或查無測站資料。");
                    yield break;
                }

                onSuccess?.Invoke(parsed);
            }
        }

        private static string LoadAuthorizationKey(out string defaultStationId)
        {
            defaultStationId = "C0C480";

            string envKey = System.Environment.GetEnvironmentVariable("CWA_API_KEY");
            if (!string.IsNullOrEmpty(envKey))
            {
                return envKey.Trim();
            }

            string secretsPath = Path.Combine(Application.dataPath, "BadmintonGame/WeatherData/Secrets/CwaApiSecrets.json");
            if (!File.Exists(secretsPath))
            {
                return null;
            }

            try
            {
                string raw = File.ReadAllText(secretsPath);
                SecretsConfig cfg = JsonUtility.FromJson<SecretsConfig>(raw);
                if (cfg != null)
                {
                    if (!string.IsNullOrEmpty(cfg.defaultStationId))
                    {
                        defaultStationId = cfg.defaultStationId;
                    }
                    return cfg.cwaAuthorizationKey;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CwaWeatherProvider] 讀取 Secrets 設定失敗: {ex.Message}");
            }

            return null;
        }

        private static bool TryParseCwaResponse(string json, out WeatherData data)
        {
            data = default;
            if (string.IsNullOrEmpty(json))
            {
                return false;
            }

            CwaApiResponse resp = JsonUtility.FromJson<CwaApiResponse>(json);
            if (resp == null || resp.records == null || resp.records.Station == null || resp.records.Station.Length == 0)
            {
                return false;
            }

            CwaStation s = resp.records.Station[0];
            if (s.WeatherElement == null)
            {
                return false;
            }

            // CWA uses negative sentinel values (-99 / -999) when a sensor is offline.
            float temp = s.WeatherElement.AirTemperature > -50f ? s.WeatherElement.AirTemperature : 25f;
            float humidity = s.WeatherElement.RelativeHumidity >= 0f ? s.WeatherElement.RelativeHumidity : 70f;
            float windSpd = s.WeatherElement.WindSpeed >= 0f ? s.WeatherElement.WindSpeed : 0f;
            float windDir = s.WeatherElement.WindDirection >= 0f ? s.WeatherElement.WindDirection : 0f;
            float rain = (s.WeatherElement.Now != null && s.WeatherElement.Now.Precipitation >= 0f)
                ? s.WeatherElement.Now.Precipitation
                : 0f;

            data = new WeatherData
            {
                locationName = string.IsNullOrEmpty(s.StationName) ? s.StationId : s.StationName,
                stationId = s.StationId,
                temperatureCelsius = temp,
                humidityPercent = humidity,
                windSpeedMps = windSpd,
                windDirectionDegrees = windDir,
                rainfallMmPerHr = rain,
                isSimulatedTestData = false,
                sourceLabel = "【真實觀測・中央氣象署 CWA】",
                observationDateText = DateTime.Now.ToString("yyyy-MM-dd"),
                observationTimeText = s.ObsTime != null ? s.ObsTime.DateTime : DateTime.Now.ToString("HH:mm:ss"),
                weatherMode = rain >= 0.1f ? WeatherMode.OvercastDrizzle : WeatherMode.SunnyBreezy,
                weatherModeLabel = rain >= 0.1f ? "陰天毛毛雨" : "晴天微風",
                hasOfficialMeasurements = true
            };
            return true;
        }
    }
}
