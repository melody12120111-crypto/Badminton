using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using BadmintonGame.Weather;

namespace BadmintonGame.Editor
{
    /// <summary>
    /// Official CWA (中央氣象署) historical observation importer for Tainan Weather Station (467410).
    /// Supports:
    ///   1. CWA OpenData API (C-B0024-001 30-day hourly observations) using local git-ignored Secrets/CwaApiSecrets.json
    ///   2. Official CWA CODiS (codis.cwa.gov.tw) exported CSV files for Station 467410 (no API key required)
    /// Saves two offline JSON files under Assets/BadmintonGame/WeatherData/ without fabricating any data.
    /// </summary>
    public static class TainanWeatherDataImporter
    {
        private const string StationId = "467050";
        private const string StationName = "桃園新屋氣象站";
        private const string WeatherDataFolder = "Assets/BadmintonGame/WeatherData";
        private const string SecretsRelativePath = WeatherDataFolder + "/Secrets/CwaApiSecrets.json";
        private const string SunnyJsonPath = WeatherDataFolder + "/" + TainanHistoricalWeatherProvider.TaoyuanSunnyFileName;
        private const string DrizzleJsonPath = WeatherDataFolder + "/" + TainanHistoricalWeatherProvider.TaoyuanOvercastDrizzleFileName;

        // CWA OpenData 30-day ground station hourly observations
        private const string Cwa30DayHourlyEndpoint = "https://opendata.cwa.gov.tw/api/v1/rest/datastore/C-B0024-001";

        private struct HourlyObservation
        {
            public string date;
            public string time;
            public int hour;
            public float temperature;
            public float humidity;
            public float windSpeed;
            public float windDirection;
            public float precipitation;
            public float sunshineHours;
            public bool hasSunshineField;
        }

        [Serializable]
        private class SecretsConfig
        {
            public string cwaAuthorizationKey = "";
            public string defaultStationId = "467410";
            public string defaultLocationName = "臺南氣象站";
        }

        [MenuItem("BadmintonGame/Weather/1. Fetch Taoyuan (467050) Historical Data from CWA API", false, 20)]
        public static void FetchFromCwaApi()
        {
            string apiKey = ReadLocalApiKey();
            if (string.IsNullOrEmpty(apiKey) || apiKey == "YOUR_CWA_OPENDATA_API_KEY_HERE")
            {
                EditorUtility.DisplayDialog(
                    "尚未設定 CWA API 授權碼",
                    $"請先開啟本機設定檔：\n{SecretsRelativePath}\n\n將 cwaAuthorizationKey 替換為你在中央氣象署開放資料平臺 (opendata.cwa.gov.tw) 申請的授權碼後，再執行此工具。\n\n（或改用「2. Import CODiS CSV」直接匯入自 codis.cwa.gov.tw 下載的臺南氣象站 467410 CSV 報表。）",
                    "確定");
                return;
            }

            string url = $"{Cwa30DayHourlyEndpoint}?Authorization={UnityWebRequest.EscapeURL(apiKey)}&StationID={StationId}";
            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.timeout = 20;
                UnityWebRequestAsyncOperation op = req.SendWebRequest();
                while (!op.isDone)
                {
                    EditorUtility.DisplayProgressBar("下載中央氣象署歷史觀測資料", "正在查詢臺南氣象站 (467410) C-B0024-001...", op.progress);
                }
                EditorUtility.ClearProgressBar();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    EditorUtility.DisplayDialog(
                        "CWA API 下載失敗",
                        $"無法取得資料：{req.error}\nHTTP 狀態碼：{req.responseCode}\n\n若授權碼無效或需更早期日期，可至 codis.cwa.gov.tw 下載 467410 臺南氣象站逐時 CSV 後使用選單匯入。",
                        "確定");
                    return;
                }

                string json = req.downloadHandler.text;
                List<HourlyObservation> observations = ParseCwaCb0024HourlyJson(json);
                if (observations.Count == 0)
                {
                    EditorUtility.DisplayDialog(
                        "無法解析觀測資料",
                        "已收到 CWA 回應，但找不到臺南氣象站 (467410) 的逐時觀測項目。請確認資料集權限或改用 CODiS CSV 匯入。",
                        "確定");
                    return;
                }

                bool foundSunny = TryPickBestSunnyBreezy(observations, out HourlyObservation sunnyObs);
                bool foundDrizzle = TryPickBestOvercastDrizzle(observations, foundSunny ? sunnyObs.date : "", out HourlyObservation drizzleObs);

                string summary = $"共解析 {observations.Count} 筆臺南氣象站 (467410) 官方逐時觀測資料。\n\n";

                if (foundSunny)
                {
                    SaveOfficialRecord(SunnyJsonPath, WeatherMode.SunnyBreezy, "晴天微風", sunnyObs, "交通部中央氣象署 OpenData (C-B0024-001)", "C-B0024-001");
                    summary += $"✓ 晴天微風已儲存：{sunnyObs.date} {sunnyObs.time}（{sunnyObs.temperature:F1}°C、濕度 {sunnyObs.humidity:F0}%、風速 {sunnyObs.windSpeed:F1} m/s、風向 {sunnyObs.windDirection:F0}°、降雨 {sunnyObs.precipitation:F1} mm）\n\n";
                }
                else
                {
                    summary += "✗ 近 30 天白天時段未找到符合晴天微風條件的觀測（可改用 CODiS CSV 挑選歷史晴天日期）。\n\n";
                }

                if (foundDrizzle)
                {
                    SaveOfficialRecord(DrizzleJsonPath, WeatherMode.OvercastDrizzle, "陰天毛毛雨", drizzleObs, "交通部中央氣象署 OpenData (C-B0024-001)", "C-B0024-001");
                    summary += $"✓ 陰天毛毛雨已儲存：{drizzleObs.date} {drizzleObs.time}（{drizzleObs.temperature:F1}°C、濕度 {drizzleObs.humidity:F0}%、風速 {drizzleObs.windSpeed:F1} m/s、風向 {drizzleObs.windDirection:F0}°、降雨 {drizzleObs.precipitation:F1} mm）\n";
                }
                else
                {
                    summary += "✗ 近 30 天白天時段未找到符合陰天毛毛雨（0.1~2.5 mm/hr）條件的觀測（可至 codis.cwa.gov.tw 下載歷史有毛毛雨日期的 467410 CSV 匯入）。\n";
                }

                AssetDatabase.Refresh();
                Debug.Log("[TainanWeatherDataImporter] " + summary.Replace("\n", " | "));
                EditorUtility.DisplayDialog("臺南氣象站官方資料匯入結果", summary, "確定");
            }
        }

        [MenuItem("BadmintonGame/Weather/2A. Import Sunny-Breezy from CODiS CSV...", false, 21)]
        public static void ImportSunnyFromCodisCsv()
        {
            ImportSingleModeFromCodisCsv(WeatherMode.SunnyBreezy, "晴天微風", SunnyJsonPath);
        }

        [MenuItem("BadmintonGame/Weather/2B. Import Overcast-Drizzle from CODiS CSV...", false, 22)]
        public static void ImportDrizzleFromCodisCsv()
        {
            ImportSingleModeFromCodisCsv(WeatherMode.OvercastDrizzle, "陰天毛毛雨", DrizzleJsonPath);
        }

        [MenuItem("BadmintonGame/Weather/3. Open Local CWA API Secrets File", false, 35)]
        public static void OpenSecretsFile()
        {
            string fullPath = Path.GetFullPath(SecretsRelativePath);
            if (!File.Exists(fullPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllText(fullPath,
                    "{\n" +
                    "  \"note\": \"本機 CWA 授權碼設定檔（已加入 .gitignore，不會上傳至 GitHub）。\",\n" +
                    "  \"cwaAuthorizationKey\": \"YOUR_CWA_OPENDATA_API_KEY_HERE\",\n" +
                    "  \"defaultStationId\": \"467410\",\n" +
                    "  \"defaultLocationName\": \"臺南氣象站\"\n" +
                    "}\n");
            }
            EditorUtility.RevealInFinder(fullPath);
            Debug.Log($"[TainanWeatherDataImporter] 本機授權碼設定檔位置：{fullPath}");
        }

        private static void ImportSingleModeFromCodisCsv(WeatherMode mode, string modeLabel, string outputJsonPath)
        {
            string csvPath = EditorUtility.OpenFilePanel($"選擇中央氣象署 CODiS 臺南氣象站 (467410) {modeLabel} 逐時 CSV", "", "csv");
            if (string.IsNullOrEmpty(csvPath) || !File.Exists(csvPath))
            {
                return;
            }

            string inferredDate = InferDateFromFileName(Path.GetFileNameWithoutExtension(csvPath));
            List<HourlyObservation> rows = ParseCodisHourlyCsv(csvPath, inferredDate);
            if (rows.Count == 0)
            {
                EditorUtility.DisplayDialog(
                    "CSV 解析失敗",
                    "找不到有效的逐時觀測欄位（需包含觀測時間、氣溫、相對濕度、風速、風向、降水量）。\n請確認檔案為自 codis.cwa.gov.tw 匯出之「全項逐時日報表」CSV。",
                    "確定");
                return;
            }

            bool picked = mode == WeatherMode.SunnyBreezy
                ? TryPickBestSunnyBreezy(rows, out HourlyObservation chosen)
                : TryPickBestOvercastDrizzle(rows, "", out chosen);

            if (!picked)
            {
                // Fallback to the closest daytime observation in the user-chosen official CSV
                if (!TryPickClosestDaytimeHour(rows, mode, out chosen))
                {
                    EditorUtility.DisplayDialog("無符合白天觀測資料", "該 CSV 內沒有可用的白天觀測數據。", "確定");
                    return;
                }
            }

            SaveOfficialRecord(
                outputJsonPath,
                mode,
                modeLabel,
                chosen,
                "交通部中央氣象署 CODiS 氣候觀測資料 (467410)",
                "CODiS-467410-Hourly");

            AssetDatabase.Refresh();
            string msg =
                $"已從官方 CODiS CSV 匯入【{modeLabel}】至：\n{outputJsonPath}\n\n" +
                $"測站：{StationName} ({StationId})\n" +
                $"觀測日期：{chosen.date}  時間：{chosen.time}\n" +
                $"溫度：{chosen.temperature:F1}°C  濕度：{chosen.humidity:F0}%\n" +
                $"風速：{chosen.windSpeed:F1} m/s  風向：{chosen.windDirection:F0}°\n" +
                $"降雨量：{chosen.precipitation:F1} mm/hr";

            Debug.Log("[TainanWeatherDataImporter] " + msg.Replace("\n", " | "));
            EditorUtility.DisplayDialog("CODiS 官方歷史資料匯入成功", msg, "確定");
        }

        private static void SaveOfficialRecord(
            string assetPath,
            WeatherMode mode,
            string modeLabel,
            HourlyObservation obs,
            string dataSource,
            string datasetId)
        {
            TainanHistoricalWeatherRecord record = new TainanHistoricalWeatherRecord
            {
                weatherMode = mode.ToString(),
                weatherModeLabel = modeLabel,
                stationId = StationId,
                stationName = StationName,
                isOfficialDataLoaded = true,
                dataSource = dataSource,
                datasetId = datasetId,
                observationDate = obs.date,
                observationTime = obs.time,
                temperatureCelsius = obs.temperature,
                humidityPercent = obs.humidity,
                windSpeedMps = obs.windSpeed,
                windDirectionDegrees = obs.windDirection,
                rainfallMmPerHr = obs.precipitation,
                weatherDescription = mode == WeatherMode.SunnyBreezy
                    ? "桃園氣象站官方白天晴天微風觀測紀錄"
                    : "桃園氣象站官方白天陰天毛毛雨觀測紀錄",
                note = "此檔案由中央氣象署 (CWA) 桃園氣象站 (467050 / C0C480) 官方歷史觀測資料匯入，供遊戲離線讀取。"
            };

            string fullPath = Path.GetFullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, JsonUtility.ToJson(record, prettyPrint: true) + "\n");
        }

        private static string ReadLocalApiKey()
        {
            string envKey = System.Environment.GetEnvironmentVariable("CWA_API_KEY");
            if (!string.IsNullOrEmpty(envKey))
            {
                return envKey.Trim();
            }

            string fullPath = Path.GetFullPath(SecretsRelativePath);
            if (!File.Exists(fullPath))
            {
                return null;
            }

            try
            {
                SecretsConfig cfg = JsonUtility.FromJson<SecretsConfig>(File.ReadAllText(fullPath));
                return cfg != null ? cfg.cwaAuthorizationKey?.Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool TryPickBestSunnyBreezy(List<HourlyObservation> list, out HourlyObservation best)
        {
            best = default;
            float bestScore = float.MinValue;
            bool found = false;

            foreach (HourlyObservation o in list)
            {
                if (o.hour < 8 || o.hour > 17) continue;
                if (o.precipitation > 0.01f) continue;
                if (o.windSpeed < 0.8f || o.windSpeed > 5.0f) continue;
                if (o.hasSunshineField && o.sunshineHours < 0.5f) continue;

                // Prefer bright daytime hours (09:00-15:00), gentle breeze (~2.2 m/s), comfortable humidity
                float score = 100f;
                score -= Mathf.Abs(o.windSpeed - 2.2f) * 14f;
                score -= Mathf.Abs(o.hour - 11f) * 3f;
                score += o.hasSunshineField ? o.sunshineHours * 25f : 0f;
                score -= Mathf.Max(0f, o.humidity - 72f) * 0.8f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = o;
                    found = true;
                }
            }
            return found;
        }

        private static bool TryPickBestOvercastDrizzle(List<HourlyObservation> list, string excludeDate, out HourlyObservation best)
        {
            best = default;
            float bestScore = float.MinValue;
            bool found = false;

            foreach (HourlyObservation o in list)
            {
                if (o.hour < 8 || o.hour > 17) continue;
                if (!string.IsNullOrEmpty(excludeDate) && o.date == excludeDate) continue;
                // Light drizzle only: 0.1 to 2.5 mm/hr (strictly exclude heavy rain / downpour)
                if (o.precipitation < 0.1f || o.precipitation > 2.5f) continue;
                if (o.windSpeed > 6.5f) continue;

                float score = 100f;
                score -= Mathf.Abs(o.precipitation - 0.6f) * 20f;
                score -= Mathf.Abs(o.hour - 14f) * 3f;
                if (o.hasSunshineField && o.sunshineHours <= 0.1f) score += 20f;
                if (o.humidity >= 75f) score += 10f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = o;
                    found = true;
                }
            }
            return found;
        }

        private static bool TryPickClosestDaytimeHour(List<HourlyObservation> list, WeatherMode mode, out HourlyObservation best)
        {
            best = default;
            float bestScore = float.MinValue;
            bool found = false;

            foreach (HourlyObservation o in list)
            {
                if (o.hour < 8 || o.hour > 17) continue;
                float score = 50f - Mathf.Abs(o.hour - 11f) * 2f;
                if (mode == WeatherMode.SunnyBreezy)
                {
                    score -= o.precipitation * 50f;
                    score += o.hasSunshineField ? o.sunshineHours * 20f : 0f;
                }
                else
                {
                    score += (o.precipitation > 0f && o.precipitation <= 3.0f) ? 35f : -Mathf.Abs(o.precipitation - 0.5f) * 10f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = o;
                    found = true;
                }
            }
            return found;
        }

        private static List<HourlyObservation> ParseCwaCb0024HourlyJson(string json)
        {
            List<HourlyObservation> result = new List<HourlyObservation>();
            if (string.IsNullOrEmpty(json))
            {
                return result;
            }

            // Match each hourly observation block containing DateTime and weatherElements
            Regex blockRegex = new Regex(
                "\"DateTime\"\\s*:\\s*\"(?<dt>[^\"]+)\"[^{]*\"weatherElements\"\\s*:\\s*\\{(?<elems>[^\\}]+)\\}",
                RegexOptions.Singleline);

            foreach (Match m in blockRegex.Matches(json))
            {
                string dtRaw = m.Groups["dt"].Value;
                string elems = m.Groups["elems"].Value;

                if (!TryParseDateTime(dtRaw, out string dateStr, out string timeStr, out int hour))
                {
                    continue;
                }

                if (!TryExtractFloat(elems, "AirTemperature", out float temp)) continue;
                if (!TryExtractFloat(elems, "RelativeHumidity", out float hum)) continue;
                if (!TryExtractFloat(elems, "WindSpeed", out float ws)) continue;
                if (!TryExtractFloat(elems, "WindDirection", out float wd)) wd = 0f;
                if (!TryExtractFloat(elems, "Precipitation", out float precp)) precp = 0f;
                bool hasSun = TryExtractFloat(elems, "SunshineDuration", out float sun);

                result.Add(new HourlyObservation
                {
                    date = dateStr,
                    time = timeStr,
                    hour = hour,
                    temperature = temp,
                    humidity = hum,
                    windSpeed = ws,
                    windDirection = wd,
                    precipitation = precp,
                    sunshineHours = hasSun ? sun : 0f,
                    hasSunshineField = hasSun
                });
            }

            return result;
        }

        private static List<HourlyObservation> ParseCodisHourlyCsv(string csvPath, string fallbackDate)
        {
            List<HourlyObservation> result = new List<HourlyObservation>();
            string[] lines = File.ReadAllLines(csvPath);
            if (lines.Length < 2)
            {
                return result;
            }

            int headerRowIndex = -1;
            int colTime = -1, colTemp = -1, colRh = -1, colWs = -1, colWd = -1, colPrecp = -1, colSun = -1;

            // CODiS CSV sometimes has 1 or 2 header rows (Chinese + English)
            for (int r = 0; r < Mathf.Min(4, lines.Length); r++)
            {
                string[] cols = SplitCsvLine(lines[r]);
                for (int c = 0; c < cols.Length; c++)
                {
                    string h = cols[c].Trim().Trim('\uFEFF').ToLowerInvariant();
                    if (colTime < 0 && (h.Contains("obstime") || h.Contains("觀測時間") || h == "hour")) colTime = c;
                    if (colTemp < 0 && (h.Contains("temperature") || h.Contains("氣溫"))) colTemp = c;
                    if (colRh < 0 && (h == "rh" || h.Contains("humidity") || h.Contains("相對溼度") || h.Contains("相對濕度"))) colRh = c;
                    if (colWs < 0 && (h == "ws" || h.Contains("windspeed") || (h.Contains("風速") && !h.Contains("最大")))) colWs = c;
                    if (colWd < 0 && (h == "wd" || h.Contains("winddirection") || (h.Contains("風向") && !h.Contains("最大")))) colWd = c;
                    if (colPrecp < 0 && (h == "precp" || h.Contains("precipitation") || h.Contains("降水量"))) colPrecp = c;
                    if (colSun < 0 && (h.Contains("sunshine") || h.Contains("日照"))) colSun = c;
                }

                if (colTime >= 0 && colTemp >= 0 && colRh >= 0 && colWs >= 0 && colPrecp >= 0)
                {
                    headerRowIndex = r;
                    break;
                }
            }

            if (headerRowIndex < 0)
            {
                return result;
            }

            for (int r = headerRowIndex + 1; r < lines.Length; r++)
            {
                if (string.IsNullOrWhiteSpace(lines[r])) continue;
                string[] cols = SplitCsvLine(lines[r]);
                int maxIdx = Mathf.Max(colTime, Mathf.Max(colTemp, Mathf.Max(colRh, Mathf.Max(colWs, colPrecp))));
                if (cols.Length <= maxIdx) continue;

                string timeCell = cols[colTime].Trim();
                if (!TryParseCodisTimeCell(timeCell, fallbackDate, out string dateStr, out string timeStr, out int hour))
                {
                    continue;
                }

                if (!TryParseCwaNumber(cols[colTemp], out float temp)) continue;
                if (!TryParseCwaNumber(cols[colRh], out float rh)) continue;
                if (!TryParseCwaNumber(cols[colWs], out float ws)) continue;
                float wd = (colWd >= 0 && colWd < cols.Length && TryParseCwaNumber(cols[colWd], out float parsedWd)) ? parsedWd : 0f;
                float precp = TryParseCwaNumber(cols[colPrecp], out float parsedPrecp) ? parsedPrecp : 0f;
                float sunVal = 0f;
                bool hasSun = colSun >= 0 && colSun < cols.Length && TryParseCwaNumber(cols[colSun], out sunVal);

                result.Add(new HourlyObservation
                {
                    date = dateStr,
                    time = timeStr,
                    hour = hour,
                    temperature = temp,
                    humidity = rh,
                    windSpeed = ws,
                    windDirection = wd,
                    precipitation = precp,
                    sunshineHours = hasSun ? sunVal : 0f,
                    hasSunshineField = hasSun
                });
            }

            return result;
        }

        private static bool TryExtractFloat(string jsonFragment, string key, out float value)
        {
            value = 0f;
            Match m = Regex.Match(jsonFragment, $"\"{key}\"\\s*:\\s*\"?(?<v>[^\",\\}}\\s]+)\"?");
            return m.Success && TryParseCwaNumber(m.Groups["v"].Value, out value);
        }

        private static bool TryParseCwaNumber(string raw, out float value)
        {
            value = 0f;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s == "T" || s == "t")
            {
                // Trace rainfall (< 0.1 mm): treat as 0.05 mm light trace
                value = 0.05f;
                return true;
            }
            if (s == "--" || s == "-" || s == "/" || s == "X" || s == "x" || s == "V")
            {
                return false;
            }
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
            {
                return false;
            }
            if (parsed <= -90f)
            {
                return false;
            }
            value = parsed;
            return true;
        }

        private static bool TryParseDateTime(string raw, out string dateStr, out string timeStr, out int hour)
        {
            dateStr = "";
            timeStr = "";
            hour = -1;
            Match m = Regex.Match(raw, @"(?<d>\d{4}-\d{2}-\d{2})[T\s](?<h>\d{2}):(?<min>\d{2})");
            if (!m.Success) return false;
            dateStr = m.Groups["d"].Value;
            int.TryParse(m.Groups["h"].Value, out hour);
            timeStr = $"{m.Groups["h"].Value}:{m.Groups["min"].Value}";
            return true;
        }

        private static bool TryParseCodisTimeCell(string cell, string fallbackDate, out string dateStr, out string timeStr, out int hour)
        {
            if (TryParseDateTime(cell, out dateStr, out timeStr, out hour))
            {
                return true;
            }

            // CODiS daily hourly report uses integer hour 1..24 (or 01..24)
            if (int.TryParse(cell, out int h) && h >= 0 && h <= 24)
            {
                hour = h == 24 ? 0 : h;
                dateStr = string.IsNullOrEmpty(fallbackDate) ? "請確認日期" : fallbackDate;
                timeStr = $"{hour:D2}:00";
                return true;
            }

            dateStr = "";
            timeStr = "";
            hour = -1;
            return false;
        }

        private static string InferDateFromFileName(string fileName)
        {
            Match m = Regex.Match(fileName, @"(20\d{2})[-_]?(\d{2})[-_]?(\d{2})");
            return m.Success ? $"{m.Groups[1].Value}-{m.Groups[2].Value}-{m.Groups[3].Value}" : "";
        }

        private static string[] SplitCsvLine(string line)
        {
            List<string> fields = new List<string>();
            bool inQuotes = false;
            System.Text.StringBuilder cur = new System.Text.StringBuilder();
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (ch == ',' && !inQuotes)
                {
                    fields.Add(cur.ToString());
                    cur.Clear();
                }
                else
                {
                    cur.Append(ch);
                }
            }
            fields.Add(cur.ToString());
            return fields.ToArray();
        }
    }
}
