using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using BadmintonGame.Physics;

namespace BadmintonGame.Weather
{
    /// <summary>
    /// Controls HDRP outdoor sky, sunlight, shadows, fog, and gentle fine drizzle particles
    /// for SunnyBreezy (blue sky, bright sun, natural shadows) and OvercastDrizzle
    /// (gray overcast sky, dimmer soft light, fine light raindrops without storm or lightning).
    /// Non-destructively clones the scene Volume profile at runtime so project assets stay untouched.
    /// </summary>
    public class WeatherVisualController : MonoBehaviour
    {
        [Header("Scene Lighting & Sky References (Auto-Detected if Empty)")]
        [SerializeField] private Light sunLight;
        [SerializeField] private Volume skyVolume;

        [Header("Sunny & Breezy Lighting (HDRP)")]
        [SerializeField] private float sunnySunIntensityLux = 125000f;
        [SerializeField] private float sunnyColorTemperatureK = 5750f;
        [SerializeField] private float sunnyShadowStrength = 1.0f;
        [SerializeField] private Vector3 sunnySunEuler = new Vector3(48f, 38f, 0f);
        [SerializeField] private float sunnyExposureComp = 0.0f;

        [Header("Overcast & Light Drizzle Lighting (HDRP)")]
        [SerializeField] private float overcastSunIntensityLux = 28000f;
        [SerializeField] private float overcastColorTemperatureK = 7200f;
        [SerializeField] private float overcastShadowStrength = 0.32f;
        [SerializeField] private Vector3 overcastSunEuler = new Vector3(58f, 38f, 0f);
        [SerializeField] private float overcastExposureComp = -0.35f;

        [Header("Fine Drizzle Particles (Light Rain Only - No Storm/Lightning)")]
        [SerializeField] private float drizzleEmissionRate = 240f;
        [SerializeField] private float drizzleFallSpeed = 8.0f;
        [SerializeField] private float drizzleDropSize = 0.015f;
        [SerializeField] private Vector3 drizzleSpawnArea = new Vector3(18f, 1.5f, 22f);
        [SerializeField] private float drizzleSpawnHeight = 10.5f;

        private HDAdditionalLightData hdSunData;
        private VolumeProfile runtimeVolumeProfile;
        private PhysicallyBasedSky pbsSky;
        private Fog hdrpFog;
        private Exposure hdrpExposure;

        private ParticleSystem drizzleParticles;
        private Material runtimeDrizzleMaterial;
        private bool initialized;

        private void Awake()
        {
            InitializeSceneReferences();
        }

        private void OnDestroy()
        {
            if (runtimeDrizzleMaterial != null)
            {
                Destroy(runtimeDrizzleMaterial);
            }
            if (drizzleParticles != null)
            {
                Destroy(drizzleParticles.gameObject);
            }
        }

        private void InitializeSceneReferences()
        {
            if (initialized)
            {
                return;
            }
            initialized = true;

            if (sunLight == null)
            {
                Light[] lights = FindObjectsByType<Light>();
                foreach (Light l in lights)
                {
                    if (l.type == LightType.Directional)
                    {
                        sunLight = l;
                        break;
                    }
                }
            }

            if (sunLight != null)
            {
                hdSunData = sunLight.GetComponent<HDAdditionalLightData>();
            }

            if (skyVolume == null)
            {
                Volume[] volumes = FindObjectsByType<Volume>();
                foreach (Volume v in volumes)
                {
                    if (v.isGlobal && v.sharedProfile != null && v.sharedProfile.Has<PhysicallyBasedSky>())
                    {
                        skyVolume = v;
                        break;
                    }
                }
                if (skyVolume == null && volumes.Length > 0)
                {
                    skyVolume = volumes[0];
                }
            }

            if (skyVolume != null)
            {
                // Accessing .profile instantiates a runtime clone without modifying the asset on disk
                runtimeVolumeProfile = skyVolume.profile;
                if (runtimeVolumeProfile != null)
                {
                    runtimeVolumeProfile.TryGet(out pbsSky);
                    runtimeVolumeProfile.TryGet(out hdrpFog);
                    runtimeVolumeProfile.TryGet(out hdrpExposure);
                }
            }

            EnsureDrizzleParticleSystem();
        }

        public void ApplyWeather(WeatherData data, ShuttlecockEnvironmentParams env)
        {
            if (!initialized)
            {
                InitializeSceneReferences();
            }

            bool isDrizzle = data.weatherMode == WeatherMode.OvercastDrizzle;

            ApplySunAndShadows(isDrizzle);
            ApplySkyAndFog(isDrizzle);
            ApplyDrizzleParticles(isDrizzle, env.windVelocityWorld, data.rainfallMmPerHr);
        }

        private void ApplySunAndShadows(bool isOvercastDrizzle)
        {
            if (sunLight == null)
            {
                return;
            }

            sunLight.useColorTemperature = true;
            sunLight.shadows = LightShadows.Soft;
            sunLight.color = Color.white;

            if (isOvercastDrizzle)
            {
                sunLight.transform.rotation = Quaternion.Euler(overcastSunEuler);
                sunLight.colorTemperature = overcastColorTemperatureK;
                sunLight.lightUnit = LightUnit.Lux;
                sunLight.intensity = overcastSunIntensityLux;
                sunLight.shadowStrength = overcastShadowStrength;

                if (hdSunData != null)
                {
                    hdSunData.interactsWithSky = false;
                }
            }
            else
            {
                sunLight.transform.rotation = Quaternion.Euler(sunnySunEuler);
                sunLight.colorTemperature = sunnyColorTemperatureK;
                sunLight.lightUnit = LightUnit.Lux;
                sunLight.intensity = sunnySunIntensityLux;
                sunLight.shadowStrength = sunnyShadowStrength;

                if (hdSunData != null)
                {
                    hdSunData.interactsWithSky = true;
                }
            }
        }

        private void ApplySkyAndFog(bool isOvercastDrizzle)
        {
            if (pbsSky != null)
            {
                pbsSky.colorSaturation.overrideState = true;
                pbsSky.zenithTint.overrideState = true;
                pbsSky.horizonTint.overrideState = true;
                pbsSky.airTint.overrideState = true;
                pbsSky.aerosolDensity.overrideState = true;
                pbsSky.exposure.overrideState = true;

                if (isOvercastDrizzle)
                {
                    // Soft overcast gray sky (natural cloudy daylight, not dark stormy night)
                    pbsSky.colorSaturation.value = 0.14f;
                    pbsSky.zenithTint.value = new Color(0.52f, 0.55f, 0.59f, 1f);
                    pbsSky.horizonTint.value = new Color(0.66f, 0.69f, 0.72f, 1f);
                    pbsSky.airTint.value = new Color(0.62f, 0.65f, 0.69f, 1f);
                    pbsSky.aerosolDensity.value = 0.085f;
                    pbsSky.exposure.value = -0.85f;
                }
                else
                {
                    // Clear blue sky with crisp daylight
                    pbsSky.colorSaturation.value = 1.08f;
                    pbsSky.zenithTint.value = new Color(0.86f, 0.94f, 1.0f, 1f);
                    pbsSky.horizonTint.value = new Color(0.96f, 0.98f, 1.0f, 1f);
                    pbsSky.airTint.value = Color.white;
                    pbsSky.aerosolDensity.value = 0.0119f;
                    pbsSky.exposure.value = 0.0f;
                }
            }

            if (hdrpFog != null)
            {
                hdrpFog.enabled.overrideState = true;
                hdrpFog.enabled.value = true;
                hdrpFog.colorMode.overrideState = true;
                hdrpFog.color.overrideState = true;
                hdrpFog.meanFreePath.overrideState = true;

                if (isOvercastDrizzle)
                {
                    hdrpFog.colorMode.value = FogColorMode.ConstantColor;
                    hdrpFog.color.value = new Color(0.58f, 0.61f, 0.65f, 1f);
                    hdrpFog.meanFreePath.value = 135f;
                }
                else
                {
                    hdrpFog.colorMode.value = FogColorMode.SkyColor;
                    hdrpFog.color.value = new Color(0.75f, 0.86f, 0.96f, 1f);
                    hdrpFog.meanFreePath.value = 550f;
                }
            }

            if (hdrpExposure != null)
            {
                hdrpExposure.compensation.overrideState = true;
                hdrpExposure.compensation.value = isOvercastDrizzle ? overcastExposureComp : sunnyExposureComp;
            }
        }

        private void EnsureDrizzleParticleSystem()
        {
            if (drizzleParticles != null)
            {
                return;
            }

            GameObject go = new GameObject("LightDrizzleParticles");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(0f, drizzleSpawnHeight, 0f);

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 2.0f;
            main.startLifetime = 1.55f;
            main.startSpeed = 0f; // Driven by velocityOverLifetime so wind slant stays smooth
            main.startSize = drizzleDropSize;
            main.startColor = new Color(0.80f, 0.86f, 0.92f, 0.34f);
            main.maxParticles = 650;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = drizzleEmissionRate;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = drizzleSpawnArea;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0f);
            vel.y = new ParticleSystem.MinMaxCurve(-drizzleFallSpeed);
            vel.z = new ParticleSystem.MinMaxCurve(0f);

            ParticleSystemRenderer rend = go.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                rend.renderMode = ParticleSystemRenderMode.Stretch;
                rend.velocityScale = 0.045f;
                rend.lengthScale = 3.2f;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;

                Shader shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    runtimeDrizzleMaterial = new Material(shader) { name = "Mat_RuntimeLightDrizzle" };
                    Color dropCol = new Color(0.80f, 0.86f, 0.92f, 0.34f);
                    if (runtimeDrizzleMaterial.HasProperty("_SurfaceType")) runtimeDrizzleMaterial.SetFloat("_SurfaceType", 1f);
                    if (runtimeDrizzleMaterial.HasProperty("_BlendMode")) runtimeDrizzleMaterial.SetFloat("_BlendMode", 0f);
                    if (runtimeDrizzleMaterial.HasProperty("_ZWrite")) runtimeDrizzleMaterial.SetFloat("_ZWrite", 0f);
                    if (runtimeDrizzleMaterial.HasProperty("_UnlitColor")) runtimeDrizzleMaterial.SetColor("_UnlitColor", dropCol);
                    if (runtimeDrizzleMaterial.HasProperty("_BaseColor")) runtimeDrizzleMaterial.SetColor("_BaseColor", dropCol);
                    if (runtimeDrizzleMaterial.HasProperty("_Color")) runtimeDrizzleMaterial.SetColor("_Color", dropCol);
                    runtimeDrizzleMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    runtimeDrizzleMaterial.renderQueue = (int)RenderQueue.Transparent;
                    rend.sharedMaterial = runtimeDrizzleMaterial;
                }
            }

            drizzleParticles = ps;
        }

        private void ApplyDrizzleParticles(bool enableDrizzle, Vector3 windWorld, float rainfallMmPerHr)
        {
            if (drizzleParticles == null)
            {
                EnsureDrizzleParticleSystem();
            }

            if (!enableDrizzle)
            {
                if (drizzleParticles.isPlaying)
                {
                    drizzleParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                return;
            }

            // Scale gently within light-drizzle bounds (never heavy downpour)
            float rainRatio = rainfallMmPerHr > 0f ? Mathf.Clamp01(rainfallMmPerHr / 2.5f) : 0.45f;
            float rate = Mathf.Lerp(drizzleEmissionRate * 0.75f, drizzleEmissionRate * 1.25f, rainRatio);

            var emission = drizzleParticles.emission;
            emission.rateOverTime = rate;

            var vel = drizzleParticles.velocityOverLifetime;
            vel.x = new ParticleSystem.MinMaxCurve(windWorld.x * 0.75f);
            vel.y = new ParticleSystem.MinMaxCurve(-drizzleFallSpeed);
            vel.z = new ParticleSystem.MinMaxCurve(windWorld.z * 0.75f);

            if (!drizzleParticles.isPlaying)
            {
                drizzleParticles.Play();
            }
        }
    }
}
