using System;
using UnityEngine;
using BadmintonGame.Physics;

namespace BadmintonGame.Weather
{
    public enum WeatherMode
    {
        SunnyBreezy = 0,
        OvercastDrizzle = 1
    }

    /// <summary>
    /// Standardized outdoor weather observation data (compatible with Taiwan CWA OpenData & CODiS fields).
    /// </summary>
    [Serializable]
    public struct WeatherData
    {
        public string locationName;
        public string stationId;
        public float temperatureCelsius;
        public float humidityPercent;
        public float windSpeedMps;

        [Tooltip("Meteorological wind direction in degrees (0=North wind blowing South, 90=East, 180=South, 270=West).")]
        public float windDirectionDegrees;

        public float rainfallMmPerHr;
        public bool isSimulatedTestData;
        public string sourceLabel;
        public string observationDateText;
        public string observationTimeText;
        public WeatherMode weatherMode;
        public string weatherModeLabel;
        public bool hasOfficialMeasurements;

        public string GetWindCompassLabel()
        {
            if (windDirectionDegrees < -100f)
            {
                return "--";
            }

            string[] labels =
            {
                "北風 (N)", "東北風 (NE)", "東風 (E)", "東南風 (SE)",
                "南風 (S)", "西南風 (SW)", "西風 (W)", "西北風 (NW)"
            };
            float norm = Mathf.Repeat(windDirectionDegrees, 360f);
            int index = Mathf.RoundToInt(norm / 45f) % 8;
            return labels[index];
        }

        /// <summary>
        /// Converts meteorological conditions into shuttlecock aerodynamic parameters.
        /// courtForwardAzimuthDeg: compass bearing of the court's +Z axis (0 = +Z faces North).
        /// Applies gentle gameplay wind capping so real wind noticeably curves trajectories while staying playable.
        /// </summary>
        public ShuttlecockEnvironmentParams ToShuttlecockEnvironmentParams(
            float courtForwardAzimuthDeg = 0f,
            float windEffectScale = 0.45f,
            float maxPlayableWindMps = 2.4f)
        {
            bool validTemp = temperatureCelsius > -100f;
            bool validHumidity = humidityPercent >= 0f && humidityPercent <= 100f;
            bool validWind = windSpeedMps >= 0f && windDirectionDegrees >= -100f;
            bool validRain = rainfallMmPerHr >= 0f;

            float effTempC = validTemp ? temperatureCelsius : 25.0f;
            float effHumidity = validHumidity ? humidityPercent : 65.0f;
            float effWindSpeed = validWind ? windSpeedMps : 0.0f;
            float effWindDeg = validWind ? windDirectionDegrees : 0.0f;
            float effRain = validRain ? rainfallMmPerHr : 0.0f;

            float tempKelvin = Mathf.Max(220f, effTempC + 273.15f);
            float rh01 = Mathf.Clamp01(effHumidity / 100f);

            // Moist air density at ~1013.25 hPa: warmer & more humid air is slightly less dense.
            float airDensity = (101325f / (287.058f * tempKelvin)) * (1f - 0.0038f * rh01);

            // Meteorological wind direction is where wind comes FROM; shuttle is pushed in the opposite direction (+180 deg).
            float blowingTowardAzimuth = effWindDeg + 180f;
            float relativeAngleRad = (blowingTowardAzimuth - courtForwardAzimuthDeg) * Mathf.Deg2Rad;
            Vector3 windDirWorld = new Vector3(Mathf.Sin(relativeAngleRad), 0f, Mathf.Cos(relativeAngleRad));

            float scaledWind = Mathf.Max(0f, effWindSpeed) * Mathf.Max(0f, windEffectScale);
            if (maxPlayableWindMps > 0.01f)
            {
                scaledWind = Mathf.Min(scaledWind, maxPlayableWindMps);
            }

            float humidityDragMult = 1f + rh01 * 0.06f;
            // Light drizzle adds subtle moisture weight without ruining rally playability
            float rainGravityMult = 1f + Mathf.Clamp(effRain / 30f, 0f, 0.10f);

            return new ShuttlecockEnvironmentParams
            {
                airDensityKgPerM3 = airDensity,
                windVelocityWorld = windDirWorld * scaledWind,
                humidityDragMultiplier = humidityDragMult,
                rainGravityMultiplier = rainGravityMult
            };
        }
    }
}
