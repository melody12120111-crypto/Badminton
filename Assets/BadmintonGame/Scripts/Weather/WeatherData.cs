using System;
using UnityEngine;
using BadmintonGame.Physics;

namespace BadmintonGame.Weather
{
    /// <summary>
    /// Standardized outdoor weather observation data (compatible with Taiwan CWA OpenData fields).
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
        public string observationTimeText;

        public string GetWindCompassLabel()
        {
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
        /// </summary>
        public ShuttlecockEnvironmentParams ToShuttlecockEnvironmentParams(float courtForwardAzimuthDeg = 0f, float windEffectScale = 0.55f)
        {
            float tempKelvin = Mathf.Max(220f, temperatureCelsius + 273.15f);
            float rh01 = Mathf.Clamp01(humidityPercent / 100f);

            // Moist air density at ~1013.25 hPa: warmer & more humid air is slightly less dense.
            float airDensity = (101325f / (287.058f * tempKelvin)) * (1f - 0.0038f * rh01);

            // Meteorological wind direction is where wind comes FROM; shuttle is pushed in the opposite direction (+180 deg).
            float blowingTowardAzimuth = windDirectionDegrees + 180f;
            float relativeAngleRad = (blowingTowardAzimuth - courtForwardAzimuthDeg) * Mathf.Deg2Rad;
            Vector3 windDirWorld = new Vector3(Mathf.Sin(relativeAngleRad), 0f, Mathf.Cos(relativeAngleRad));

            float humidityDragMult = 1f + rh01 * 0.08f;
            float rainGravityMult = 1f + Mathf.Clamp(rainfallMmPerHr / 25f, 0f, 0.25f);

            return new ShuttlecockEnvironmentParams
            {
                airDensityKgPerM3 = airDensity,
                windVelocityWorld = windDirWorld * (Mathf.Max(0f, windSpeedMps) * windEffectScale),
                humidityDragMultiplier = humidityDragMult,
                rainGravityMultiplier = rainGravityMult
            };
        }
    }
}
