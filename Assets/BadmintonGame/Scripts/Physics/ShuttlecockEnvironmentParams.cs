using UnityEngine;

namespace BadmintonGame.Physics
{
    /// <summary>
    /// Environmental parameters consumed by ShuttlecockPhysics.
    /// Phase 1 uses calm standard air; Phase 2 WeatherManager feeds live/mock CWA weather data here.
    /// </summary>
    [System.Serializable]
    public struct ShuttlecockEnvironmentParams
    {
        [Tooltip("Air density in kg/m^3 (standard sea level at 15C is ~1.225).")]
        public float airDensityKgPerM3;

        [Tooltip("World-space wind velocity vector in m/s.")]
        public Vector3 windVelocityWorld;

        [Tooltip("Multiplier on aerodynamic drag caused by air humidity.")]
        public float humidityDragMultiplier;

        [Tooltip("Multiplier on effective gravity caused by rain droplets/moisture.")]
        public float rainGravityMultiplier;

        public static ShuttlecockEnvironmentParams Standard => new ShuttlecockEnvironmentParams
        {
            airDensityKgPerM3 = 1.225f,
            windVelocityWorld = Vector3.zero,
            humidityDragMultiplier = 1.0f,
            rainGravityMultiplier = 1.0f
        };
    }
}
