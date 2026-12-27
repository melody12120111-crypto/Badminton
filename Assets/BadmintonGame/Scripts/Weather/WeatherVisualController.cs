using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using BadmintonGame.Environment;
using BadmintonGame.Physics;

namespace BadmintonGame.Weather
{
    /// <summary>
    /// Controls HDRP outdoor sky, sunlight, shadows, fog, fine drizzle particles, and wet court reflections
    /// for SunnyBreezy (clear blue sky, crisp sun &amp; shadows) and OvercastDrizzle (bright natural gray
    /// overcast sky keeping real 3D buildings/park clearly visible, soft diffused light, wind-slanted rain,
    /// and rain-dampened court reflections).
    /// Non-destructively clones the scene Volume profile and uses MaterialPropertyBlock at runtime
    /// so project assets on disk stay completely untouched.
    /// </summary>
    public class WeatherVisualController : MonoBehaviour
    {
        [Header("Scene Lighting & Sky References (Auto-Detected if Empty)")]
        [SerializeField] private Light sunLight;
        [SerializeField] private Volume skyVolume;

        [Header("Sunny & Breezy Lighting (HDRP)")]
        [SerializeField] private float sunnySunIntensityLux = 115000f;
        [SerializeField] private float sunnyColorTemperatureK = 5750f;
        [SerializeField] private float sunnyShadowStrength = 0.92f;
        [SerializeField] private float sunnyAngularDiameter = 1.2f;
        [SerializeField] private Vector3 sunnySunEuler = new Vector3(46f, 38f, 0f);
        [SerializeField] private float sunnyExposureComp = 0.0f;

        [Header("Overcast & Light Drizzle Lighting (HDRP - Bright Natural Overcast)")]
        [SerializeField] private float overcastSunIntensityLux = 44000f;
        [SerializeField] private float overcastColorTemperatureK = 6800f;
        [SerializeField] private float overcastShadowStrength = 0.24f;
        [SerializeField] private float overcastAngularDiameter = 18.0f;
        [SerializeField] private Vector3 overcastSunEuler = new Vector3(56f, 38f, 0f);
        [SerializeField] private float overcastExposureComp = 0.20f;

        [Header("Fine Drizzle Particles (Light Rain Only - No Storm/Lightning)")]
        [SerializeField] private float drizzleEmissionRate = 320f;
        [SerializeField] private float drizzleFallSpeed = 9.2f;
        [SerializeField] private float drizzleDropSize = 0.014f;
        [SerializeField] private Vector3 drizzleSpawnArea = new Vector3(24f, 1.5f, 28f);
        [SerializeField] private float drizzleSpawnHeight = 11.5f;

        [Header("Wet Ground Reflections (HDRP MaterialPropertyBlock)")]
        [Range(0.4f, 0.92f)]
        [SerializeField] private float wetCourtSmoothness = 0.78f;
        [Range(0.3f, 0.85f)]
        [SerializeField] private float wetApronSmoothness = 0.68f;
        [Range(0.65f, 1.0f)]
        [SerializeField] private float wetAlbedoDarkening = 0.82f;
        [Range(0.0f, 1.0f)]
        [SerializeField] private float wetClearCoatMask = 0.45f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int CoatMaskId = Shader.PropertyToID("_CoatMask");

        private struct WettableSurface
        {
            public Renderer renderer;
            public Color dryColor;
            public float targetWetSmoothness;
        }

        private HDAdditionalLightData hdSunData;
        private VolumeProfile runtimeVolumeProfile;
        private PhysicallyBasedSky pbsSky;
        private Fog hdrpFog;
        private Exposure hdrpExposure;

        private ParticleSystem drizzleParticles;
        private Material runtimeDrizzleMaterial;
        private readonly List<WettableSurface> wettableSurfaces = new List<WettableSurface>();
        private MaterialPropertyBlock sharedWetBlock;
        private bool initialized;
        private bool lastAppliedDrizzle;

        public bool IsOvercastDrizzleActive => lastAppliedDrizzle;
        public bool SunInteractsWithSky => hdSunData != null && hdSunData.interactsWithSky;

        private void Awake()
        {
            InitializeSceneReferences();
        }

        private void OnDestroy()
        {
            ClearWetSurfaceOverrides();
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
            sharedWetBlock = new MaterialPropertyBlock();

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

            CacheWettableCourtSurfaces();
            EnsureDrizzleParticleSystem();
        }

        public void ApplyWeather(WeatherData data, ShuttlecockEnvironmentParams env)
        {
            if (!initialized)
            {
                InitializeSceneReferences();
            }

            bool isDrizzle = data.weatherMode == WeatherMode.OvercastDrizzle;
            lastAppliedDrizzle = isDrizzle;

            ApplySunAndShadows(isDrizzle);
            ApplySkyAndFog(isDrizzle);
            ApplyDrizzleParticles(isDrizzle, env.windVelocityWorld, data.rainfallMmPerHr);
            ApplyWetGroundReflections(isDrizzle);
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
            sunLight.lightUnit = LightUnit.Lux;

            if (isOvercastDrizzle)
            {
                sunLight.transform.rotation = Quaternion.Euler(overcastSunEuler);
                sunLight.colorTemperature = overcastColorTemperatureK;
                sunLight.intensity = overcastSunIntensityLux;
                sunLight.shadowStrength = overcastShadowStrength;

                if (hdSunData != null)
                {
                    // CRITICAL FIX: Keep interactsWithSky = true so HDRP PhysicallyBasedSky never renders pitch black!
                    // Instead, widen angularDiameter & raise sky aerosol/tint to create soft overcast daylight.
                    hdSunData.interactsWithSky = true;
                    hdSunData.angularDiameter = overcastAngularDiameter;
                }
            }
            else
            {
                sunLight.transform.rotation = Quaternion.Euler(sunnySunEuler);
                sunLight.colorTemperature = sunnyColorTemperatureK;
                sunLight.intensity = sunnySunIntensityLux;
                sunLight.shadowStrength = sunnyShadowStrength;

                if (hdSunData != null)
                {
                    hdSunData.interactsWithSky = true;
                    hdSunData.angularDiameter = sunnyAngularDiameter;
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
                pbsSky.aerosolTint.overrideState = true;
                pbsSky.aerosolDensity.overrideState = true;
                pbsSky.exposure.overrideState = true;

                if (isOvercastDrizzle)
                {
                    // Luminous overcast gray-white daytime sky: keeps surrounding 3D buildings & park bright and readable
                    pbsSky.colorSaturation.value = 0.16f;
                    pbsSky.zenithTint.value = new Color(0.72f, 0.76f, 0.81f, 1f);
                    pbsSky.horizonTint.value = new Color(0.84f, 0.87f, 0.90f, 1f);
                    pbsSky.airTint.value = new Color(0.76f, 0.80f, 0.85f, 1f);
                    pbsSky.aerosolTint.value = new Color(0.86f, 0.89f, 0.92f, 1f);
                    pbsSky.aerosolDensity.value = 0.055f;
                    pbsSky.exposure.value = 0.55f;
                }
                else
                {
                    // Clear Taoyuan blue sky with crisp daylight
                    pbsSky.colorSaturation.value = 1.05f;
                    pbsSky.zenithTint.value = new Color(0.86f, 0.94f, 1.0f, 1f);
                    pbsSky.horizonTint.value = new Color(0.96f, 0.98f, 1.0f, 1f);
                    pbsSky.airTint.value = Color.white;
                    pbsSky.aerosolTint.value = new Color(0.90f, 0.92f, 0.95f, 1f);
                    pbsSky.aerosolDensity.value = 0.014f;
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
                    // Gentle bright cool-gray mist (never darkens nearby park or buildings)
                    hdrpFog.colorMode.value = FogColorMode.ConstantColor;
                    hdrpFog.color.value = new Color(0.74f, 0.78f, 0.82f, 1f);
                    hdrpFog.meanFreePath.value = 260f;
                }
                else
                {
                    hdrpFog.colorMode.value = FogColorMode.SkyColor;
                    hdrpFog.color.value = new Color(0.78f, 0.88f, 0.97f, 1f);
                    hdrpFog.meanFreePath.value = 950f;
                }
            }

            if (hdrpExposure != null)
            {
                hdrpExposure.compensation.overrideState = true;
                hdrpExposure.compensation.value = isOvercastDrizzle ? overcastExposureComp : sunnyExposureComp;
            }
        }

        private void CacheWettableCourtSurfaces()
        {
            wettableSurfaces.Clear();
            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include);
            foreach (MeshRenderer r in renderers)
            {
                if (r == null || r.sharedMaterial == null) continue;
                string n = r.gameObject.name;

                float targetSmooth = -1f;
                if (n == "CourtPlaySurface" || n == "CourtSurface")
                {
                    targetSmooth = wetCourtSmoothness;
                }
                else if (n == "CourtApron" || n == "ConcreteFoundationSkirt")
                {
                    targetSmooth = wetApronSmoothness;
                }

                if (targetSmooth > 0f)
                {
                    Color dry = r.sharedMaterial.HasProperty(BaseColorId)
                        ? r.sharedMaterial.GetColor(BaseColorId)
                        : Color.gray;
                    wettableSurfaces.Add(new WettableSurface
                    {
                        renderer = r,
                        dryColor = dry,
                        targetWetSmoothness = targetSmooth
                    });
                }
            }
        }

        private void ApplyWetGroundReflections(bool isWet)
        {
            if (wettableSurfaces.Count == 0)
            {
                CacheWettableCourtSurfaces();
            }

            if (!isWet)
            {
                ClearWetSurfaceOverrides();
                return;
            }

            if (sharedWetBlock == null)
            {
                sharedWetBlock = new MaterialPropertyBlock();
            }

            foreach (WettableSurface surf in wettableSurfaces)
            {
                if (surf.renderer == null) continue;
                sharedWetBlock.Clear();

                Color wetColor = new Color(
                    surf.dryColor.r * wetAlbedoDarkening,
                    surf.dryColor.g * wetAlbedoDarkening,
                    surf.dryColor.b * wetAlbedoDarkening,
                    1f);

                sharedWetBlock.SetColor(BaseColorId, wetColor);
                sharedWetBlock.SetFloat(SmoothnessId, surf.targetWetSmoothness);
                sharedWetBlock.SetFloat(CoatMaskId, wetClearCoatMask);
                surf.renderer.SetPropertyBlock(sharedWetBlock);
            }
        }

        private void ClearWetSurfaceOverrides()
        {
            foreach (WettableSurface surf in wettableSurfaces)
            {
                if (surf.renderer != null)
                {
                    surf.renderer.SetPropertyBlock(null);
                }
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
            go.transform.position = CourtDimensions.CourtToWorldPoint(new Vector3(0f, drizzleSpawnHeight, 0f));

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 2.0f;
            main.startLifetime = 1.45f;
            main.startSpeed = 0f; // Driven by velocityOverLifetime so wind slant stays smooth
            main.startSize = drizzleDropSize;
            main.startColor = new Color(0.86f, 0.90f, 0.95f, 0.36f);
            main.maxParticles = 900;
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
                rend.velocityScale = 0.055f;
                rend.lengthScale = 4.2f;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;

                Shader shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    runtimeDrizzleMaterial = new Material(shader) { name = "Mat_RuntimeLightDrizzle" };
                    Color dropCol = new Color(0.86f, 0.90f, 0.95f, 0.36f);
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

            drizzleParticles.transform.position = CourtDimensions.CourtToWorldPoint(new Vector3(0f, drizzleSpawnHeight, 0f));

            // Scale gently within light-drizzle bounds (never heavy downpour)
            float rainRatio = rainfallMmPerHr > 0f ? Mathf.Clamp01(rainfallMmPerHr / 2.5f) : 0.45f;
            float rate = Mathf.Lerp(drizzleEmissionRate * 0.78f, drizzleEmissionRate * 1.25f, rainRatio);

            var emission = drizzleParticles.emission;
            emission.rateOverTime = rate;

            var vel = drizzleParticles.velocityOverLifetime;
            vel.x = new ParticleSystem.MinMaxCurve(windWorld.x * 0.85f);
            vel.y = new ParticleSystem.MinMaxCurve(-drizzleFallSpeed);
            vel.z = new ParticleSystem.MinMaxCurve(windWorld.z * 0.85f);

            if (!drizzleParticles.isPlaying)
            {
                drizzleParticles.Play();
            }
        }
    }
}
