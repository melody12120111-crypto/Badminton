using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Audio;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Physics;
using BadmintonGame.Weather;

namespace BadmintonGame.Audio
{
    /// <summary>
    /// Centralized audio controller using Unity AudioMixer, AudioSource, and AudioClip.
    /// Integrates with WeatherManager (smooth ~2s BGM & Ambience crossfades on Sunny/Drizzle toggle
    /// without interrupting the match), BadmintonGameManager, and ShuttlecockPhysics for
    /// synchronized gameplay SFX, plus independent BGM / Ambience / SFX volume & mute controls.
    /// </summary>
    public class AudioManager : MonoBehaviour
    {
        public const float DefaultBgmVolume = 0.35f;
        public const float DefaultAmbienceVolume = 0.25f;
        public const float DefaultSfxVolume = 0.70f;

        private const string PrefBgmVol = "BadmintonAudio_BGM";
        private const string PrefAmbVol = "BadmintonAudio_Ambience";
        private const string PrefSfxVol = "BadmintonAudio_SFX";
        private const string PrefMuted = "BadmintonAudio_Muted";

        public static AudioManager Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticInstance()
        {
            Instance = null;
        }

        [Header("Scene System References (Auto-Detected if Empty)")]
        [SerializeField] private BadmintonGameManager gameManager;
        [SerializeField] private WeatherManager weatherManager;
        [SerializeField] private ShuttlecockPhysics shuttlecockPhysics;

        [Header("Unity AudioMixer & Groups")]
        [SerializeField] private AudioMixer audioMixer;
        [SerializeField] private AudioMixerGroup bgmMixerGroup;
        [SerializeField] private AudioMixerGroup ambienceMixerGroup;
        [SerializeField] private AudioMixerGroup sfxMixerGroup;
        [SerializeField] private string masterVolumeParam = "MasterVolume";
        [SerializeField] private string bgmVolumeParam = "BGMVolume";
        [SerializeField] private string ambienceVolumeParam = "AmbienceVolume";
        [SerializeField] private string sfxVolumeParam = "SFXVolume";

        [Header("Weather BGM Clips (Looping)")]
        [SerializeField] private AudioClip sunnyBgmClip;
        [SerializeField] private AudioClip drizzleBgmClip;

        [Header("Weather Ambience Clips (Looping)")]
        [SerializeField] private AudioClip sunnyAmbienceClip;
        [SerializeField] private AudioClip drizzleAmbienceClip;

        [Header("Gameplay & UI SFX Clips")]
        [SerializeField] private AudioClip serveSfxClip;
        [SerializeField] private AudioClip normalHitSfxClip;
        [SerializeField] private AudioClip smashHitSfxClip;
        [SerializeField] private AudioClip shuttleLandSfxClip;
        [SerializeField] private AudioClip shuttleNetSfxClip;
        [SerializeField] private AudioClip playerScoreSfxClip;
        [SerializeField] private AudioClip aiScoreSfxClip;
        [SerializeField] private AudioClip matchWinMusicClip;
        [SerializeField] private AudioClip matchLoseMusicClip;
        [SerializeField] private AudioClip uiClickSfxClip;

        [Header("Crossfade & Volume Settings")]
        [Range(0.5f, 4.0f)]
        [SerializeField] private float weatherCrossfadeDuration = 2.0f;
        [Range(0f, 1f)]
        [SerializeField] private float bgmVolume = DefaultBgmVolume;
        [Range(0f, 1f)]
        [SerializeField] private float ambienceVolume = DefaultAmbienceVolume;
        [Range(0f, 1f)]
        [SerializeField] private float sfxVolume = DefaultSfxVolume;
        [SerializeField] private bool isMuted = false;
        [SerializeField] private bool loadSavedPreferences = true;

        // Dual decks for click-free BGM and Ambience crossfades (prevents duplicate overlapping BGMs)
        private AudioSource bgmSourceA;
        private AudioSource bgmSourceB;
        private AudioSource ambienceSourceA;
        private AudioSource ambienceSourceB;
        private AudioSource sfxSource;
        private AudioSource jingleSource;

        private bool usingDeckA = true;
        private bool hasInitializedWeatherAudio;
        private WeatherMode activeWeatherMode = WeatherMode.SunnyBreezy;
        private Coroutine weatherCrossfadeRoutine;
        private Coroutine bgmDuckRoutine;

        private float bgmDuckMultiplier = 1f;
        private float bgmWeightA;
        private float bgmWeightB;
        private float ambWeightA;
        private float ambWeightB;

        private bool mixerSupportsMaster;
        private bool mixerSupportsBgm;
        private bool mixerSupportsAmbience;
        private bool mixerSupportsSfx;

        private float lastNetSfxTime = -10f;
        private float lastLandSfxTime = -10f;
        private float lastUiClickTime = -10f;
        private bool eventsBound;

        public AudioMixer AudioMixerAsset => audioMixer;
        public AudioMixerGroup BgmMixerGroup => bgmMixerGroup;
        public AudioMixerGroup AmbienceMixerGroup => ambienceMixerGroup;
        public AudioMixerGroup SfxMixerGroup => sfxMixerGroup;

        public float BgmVolume => bgmVolume;
        public float AmbienceVolume => ambienceVolume;
        public float SfxVolume => sfxVolume;
        public bool IsMuted => isMuted;
        public float WeatherCrossfadeDuration => weatherCrossfadeDuration;

        public WeatherMode CurrentAudioWeatherMode => activeWeatherMode;
        public bool IsCrossfading => weatherCrossfadeRoutine != null;
        public AudioClip ActiveBgmClip => GetActiveDeck(bgmSourceA, bgmSourceB)?.clip;
        public AudioClip ActiveAmbienceClip => GetActiveDeck(ambienceSourceA, ambienceSourceB)?.clip;
        public string LastPlayedSfxName { get; private set; } = string.Empty;
        public int SfxPlayCount { get; private set; }

        public int PlayingBgmSourceCount =>
            (bgmSourceA != null && bgmSourceA.isPlaying ? 1 : 0) +
            (bgmSourceB != null && bgmSourceB.isPlaying ? 1 : 0);

        public int PlayingAmbienceSourceCount =>
            (ambienceSourceA != null && ambienceSourceA.isPlaying ? 1 : 0) +
            (ambienceSourceB != null && ambienceSourceB.isPlaying ? 1 : 0);

        public event Action OnVolumeSettingsChanged;

        public void ConfigureReferences(
            BadmintonGameManager gm,
            WeatherManager wm,
            ShuttlecockPhysics shuttle,
            AudioMixer mixer,
            AudioMixerGroup bgmGroup,
            AudioMixerGroup ambGroup,
            AudioMixerGroup sfxGroup)
        {
            gameManager = gm;
            weatherManager = wm;
            shuttlecockPhysics = shuttle;
            audioMixer = mixer;
            bgmMixerGroup = bgmGroup;
            ambienceMixerGroup = ambGroup;
            sfxMixerGroup = sfxGroup;
        }

        public void ConfigureClips(
            AudioClip sunnyBgm,
            AudioClip drizzleBgm,
            AudioClip sunnyAmb,
            AudioClip drizzleAmb,
            AudioClip serve,
            AudioClip normalHit,
            AudioClip smashHit,
            AudioClip shuttleLand,
            AudioClip shuttleNet,
            AudioClip playerScore,
            AudioClip aiScore,
            AudioClip matchWin,
            AudioClip matchLose,
            AudioClip uiClick)
        {
            sunnyBgmClip = sunnyBgm;
            drizzleBgmClip = drizzleBgm;
            sunnyAmbienceClip = sunnyAmb;
            drizzleAmbienceClip = drizzleAmb;
            serveSfxClip = serve;
            normalHitSfxClip = normalHit;
            smashHitSfxClip = smashHit;
            shuttleLandSfxClip = shuttleLand;
            shuttleNetSfxClip = shuttleNet;
            playerScoreSfxClip = playerScore;
            aiScoreSfxClip = aiScore;
            matchWinMusicClip = matchWin;
            matchLoseMusicClip = matchLose;
            uiClickSfxClip = uiClick;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            if (loadSavedPreferences)
            {
                LoadVolumePreferences();
            }

            ResolveSceneReferences();
            EnsureAudioSources();
            DetectMixerParameters();
            ApplyAllVolumeSettings();
        }

        private void OnEnable()
        {
            ResolveSceneReferences();
            BindEvents();
        }

        private void OnDisable()
        {
            UnbindEvents();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Start()
        {
            ResolveSceneReferences();
            BindEvents();
            DetectMixerParameters();
            ApplyAllVolumeSettings();

            // Start immediately with the current weather mode (no wrong-weather leak)
            WeatherMode startMode = weatherManager != null
                ? weatherManager.CurrentWeatherMode
                : WeatherMode.SunnyBreezy;
            ApplyWeatherAudio(startMode, instant: true);
        }

        private void ResolveSceneReferences()
        {
            if (gameManager == null)
            {
                gameManager = FindAnyObjectByType<BadmintonGameManager>();
            }
            if (weatherManager == null)
            {
                weatherManager = FindAnyObjectByType<WeatherManager>();
            }
            if (shuttlecockPhysics == null)
            {
                shuttlecockPhysics = gameManager != null && gameManager.Shuttlecock != null
                    ? gameManager.Shuttlecock
                    : FindAnyObjectByType<ShuttlecockPhysics>();
            }
        }

        private void EnsureAudioSources()
        {
            bgmSourceA = CreateChildAudioSource("BGM_DeckA", loop: true, bgmMixerGroup);
            bgmSourceB = CreateChildAudioSource("BGM_DeckB", loop: true, bgmMixerGroup);
            ambienceSourceA = CreateChildAudioSource("Ambience_DeckA", loop: true, ambienceMixerGroup);
            ambienceSourceB = CreateChildAudioSource("Ambience_DeckB", loop: true, ambienceMixerGroup);
            sfxSource = CreateChildAudioSource("SFX_OneShot", loop: false, sfxMixerGroup);
            jingleSource = CreateChildAudioSource("SFX_MatchJingle", loop: false, sfxMixerGroup);
        }

        private AudioSource CreateChildAudioSource(string childName, bool loop, AudioMixerGroup group)
        {
            Transform existing = transform.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                go.transform.SetParent(transform, false);
            }

            AudioSource src = go.GetComponent<AudioSource>();
            if (src == null)
            {
                src = go.AddComponent<AudioSource>();
            }

            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f; // Clear 2D audio without unwanted distance attenuation
            src.priority = loop ? 64 : 32; // SFX has higher voice priority than BGM
            src.outputAudioMixerGroup = group;
            return src;
        }

        private void DetectMixerParameters()
        {
            mixerSupportsMaster = false;
            mixerSupportsBgm = false;
            mixerSupportsAmbience = false;
            mixerSupportsSfx = false;

            if (audioMixer == null)
            {
                return;
            }

            mixerSupportsMaster = !string.IsNullOrEmpty(masterVolumeParam) && audioMixer.GetFloat(masterVolumeParam, out _);
            mixerSupportsBgm = !string.IsNullOrEmpty(bgmVolumeParam) && audioMixer.GetFloat(bgmVolumeParam, out _);
            mixerSupportsAmbience = !string.IsNullOrEmpty(ambienceVolumeParam) && audioMixer.GetFloat(ambienceVolumeParam, out _);
            mixerSupportsSfx = !string.IsNullOrEmpty(sfxVolumeParam) && audioMixer.GetFloat(sfxVolumeParam, out _);
        }

        private void BindEvents()
        {
            if (eventsBound)
            {
                return;
            }

            if (weatherManager != null)
            {
                weatherManager.OnWeatherUpdated -= HandleWeatherUpdated;
                weatherManager.OnWeatherUpdated += HandleWeatherUpdated;
            }

            if (gameManager != null)
            {
                gameManager.OnShotExecuted -= HandleShotExecuted;
                gameManager.OnShotExecuted += HandleShotExecuted;
                gameManager.OnPointScored -= HandlePointScored;
                gameManager.OnPointScored += HandlePointScored;
                gameManager.OnMatchEnded -= HandleMatchEnded;
                gameManager.OnMatchEnded += HandleMatchEnded;
                gameManager.OnPhaseChanged -= HandlePhaseChanged;
                gameManager.OnPhaseChanged += HandlePhaseChanged;
            }

            if (shuttlecockPhysics != null)
            {
                shuttlecockPhysics.OnLanded -= HandleShuttleLanded;
                shuttlecockPhysics.OnLanded += HandleShuttleLanded;
                shuttlecockPhysics.OnNetHit -= HandleShuttleNetHit;
                shuttlecockPhysics.OnNetHit += HandleShuttleNetHit;
            }

            eventsBound = true;
        }

        private void UnbindEvents()
        {
            if (!eventsBound)
            {
                return;
            }

            if (weatherManager != null)
            {
                weatherManager.OnWeatherUpdated -= HandleWeatherUpdated;
            }

            if (gameManager != null)
            {
                gameManager.OnShotExecuted -= HandleShotExecuted;
                gameManager.OnPointScored -= HandlePointScored;
                gameManager.OnMatchEnded -= HandleMatchEnded;
                gameManager.OnPhaseChanged -= HandlePhaseChanged;
            }

            if (shuttlecockPhysics != null)
            {
                shuttlecockPhysics.OnLanded -= HandleShuttleLanded;
                shuttlecockPhysics.OnNetHit -= HandleShuttleNetHit;
            }

            eventsBound = false;
        }

        private void HandleWeatherUpdated(WeatherData data)
        {
            // Rain ambience ONLY plays when weatherMode == OvercastDrizzle
            WeatherMode targetMode = data.weatherMode;
            if (!hasInitializedWeatherAudio)
            {
                ApplyWeatherAudio(targetMode, instant: true);
            }
            else if (targetMode != activeWeatherMode)
            {
                ApplyWeatherAudio(targetMode, instant: false);
            }
        }

        /// <summary>
        /// Switches BGM and Ambience to the target weather mode using a smooth ~2s crossfade.
        /// Never interrupts or resets match state.
        /// </summary>
        public void ApplyWeatherAudio(WeatherMode targetMode, bool instant)
        {
            AudioClip targetBgm = targetMode == WeatherMode.OvercastDrizzle ? drizzleBgmClip : sunnyBgmClip;
            AudioClip targetAmb = targetMode == WeatherMode.OvercastDrizzle ? drizzleAmbienceClip : sunnyAmbienceClip;

            if (hasInitializedWeatherAudio && targetMode == activeWeatherMode && !IsCrossfading)
            {
                AudioSource curBgm = GetActiveDeck(bgmSourceA, bgmSourceB);
                AudioSource curAmb = GetActiveDeck(ambienceSourceA, ambienceSourceB);
                if (curBgm != null && curBgm.clip == targetBgm && curBgm.isPlaying &&
                    curAmb != null && curAmb.clip == targetAmb && curAmb.isPlaying)
                {
                    return;
                }
            }

            hasInitializedWeatherAudio = true;
            activeWeatherMode = targetMode;

            if (weatherCrossfadeRoutine != null)
            {
                StopCoroutine(weatherCrossfadeRoutine);
                weatherCrossfadeRoutine = null;
            }

            if (instant || weatherCrossfadeDuration <= 0.05f)
            {
                StartDeckImmediate(targetBgm, targetAmb);
                return;
            }

            weatherCrossfadeRoutine = StartCoroutine(CrossfadeWeatherRoutine(targetBgm, targetAmb, weatherCrossfadeDuration));
        }

        private void StartDeckImmediate(AudioClip targetBgm, AudioClip targetAmb)
        {
            usingDeckA = true;

            StopSourceClean(bgmSourceB);
            StopSourceClean(ambienceSourceB);
            bgmWeightB = 0f;
            ambWeightB = 0f;

            StartLoopOnSource(bgmSourceA, targetBgm);
            StartLoopOnSource(ambienceSourceA, targetAmb);
            bgmWeightA = targetBgm != null ? 1f : 0f;
            ambWeightA = targetAmb != null ? 1f : 0f;

            ApplyDeckVolumes();
        }

        private IEnumerator CrossfadeWeatherRoutine(AudioClip nextBgm, AudioClip nextAmb, float duration)
        {
            AudioSource outBgm = usingDeckA ? bgmSourceA : bgmSourceB;
            AudioSource inBgm = usingDeckA ? bgmSourceB : bgmSourceA;
            AudioSource outAmb = usingDeckA ? ambienceSourceA : ambienceSourceB;
            AudioSource inAmb = usingDeckA ? ambienceSourceB : ambienceSourceA;

            float startOutBgmW = usingDeckA ? bgmWeightA : bgmWeightB;
            float startOutAmbW = usingDeckA ? ambWeightA : ambWeightB;

            // Flip active deck to incoming deck right away
            usingDeckA = !usingDeckA;

            StartLoopOnSource(inBgm, nextBgm);
            StartLoopOnSource(inAmb, nextAmb);

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                // Smooth equal-power sine/cosine crossfade for seamless perceived loudness
                float fadeIn = Mathf.Sin(t * Mathf.PI * 0.5f);
                float fadeOut = Mathf.Cos(t * Mathf.PI * 0.5f);

                if (usingDeckA)
                {
                    bgmWeightA = nextBgm != null ? fadeIn : 0f;
                    bgmWeightB = startOutBgmW * fadeOut;
                    ambWeightA = nextAmb != null ? fadeIn : 0f;
                    ambWeightB = startOutAmbW * fadeOut;
                }
                else
                {
                    bgmWeightB = nextBgm != null ? fadeIn : 0f;
                    bgmWeightA = startOutBgmW * fadeOut;
                    ambWeightB = nextAmb != null ? fadeIn : 0f;
                    ambWeightA = startOutAmbW * fadeOut;
                }

                ApplyDeckVolumes();
                yield return null;
            }

            // Finalize: stop outgoing sources cleanly so only 1 BGM & 1 Ambience ever play
            StopSourceClean(outBgm);
            StopSourceClean(outAmb);

            if (usingDeckA)
            {
                bgmWeightA = nextBgm != null ? 1f : 0f;
                bgmWeightB = 0f;
                ambWeightA = nextAmb != null ? 1f : 0f;
                ambWeightB = 0f;
            }
            else
            {
                bgmWeightB = nextBgm != null ? 1f : 0f;
                bgmWeightA = 0f;
                ambWeightB = nextAmb != null ? 1f : 0f;
                ambWeightA = 0f;
            }

            ApplyDeckVolumes();
            weatherCrossfadeRoutine = null;
        }

        private static void StartLoopOnSource(AudioSource src, AudioClip clip)
        {
            if (src == null) return;
            if (clip == null)
            {
                StopSourceClean(src);
                return;
            }

            if (src.clip != clip)
            {
                src.Stop();
                src.clip = clip;
                src.time = 0f;
            }

            src.loop = true;
            if (!src.isPlaying)
            {
                src.Play();
            }
        }

        private static void StopSourceClean(AudioSource src)
        {
            if (src == null) return;
            if (src.isPlaying)
            {
                src.Stop();
            }
            src.volume = 0f;
        }

        private AudioSource GetActiveDeck(AudioSource deckA, AudioSource deckB)
        {
            return usingDeckA ? deckA : deckB;
        }

        // ==================== GAMEPLAY & UI SFX HOOKS ====================

        private void HandleShotExecuted(CourtSide hitter, ShotType shotType, Vector3 hitPos, Vector3 launchVel)
        {
            switch (shotType)
            {
                case ShotType.Serve:
                    PlayServeSfx();
                    break;
                case ShotType.Smash:
                    PlaySmashSfx();
                    break;
                case ShotType.Drop:
                    PlayNormalHitSfx(volumeScale: 0.80f, pitchCenter: 1.06f);
                    break;
                default:
                    PlayNormalHitSfx(volumeScale: 0.96f, pitchCenter: 1.00f);
                    break;
            }
        }

        private void HandleShuttleLanded(Vector3 landingPos)
        {
            if (Time.unscaledTime - lastLandSfxTime < 0.14f)
            {
                return;
            }
            lastLandSfxTime = Time.unscaledTime;
            PlaySfxOneShot(shuttleLandSfxClip, "ShuttleLand", 0.82f, UnityEngine.Random.Range(0.95f, 1.05f));
        }

        private void HandleShuttleNetHit(Vector3 hitPos)
        {
            if (Time.unscaledTime - lastNetSfxTime < 0.14f)
            {
                return;
            }
            lastNetSfxTime = Time.unscaledTime;
            PlaySfxOneShot(shuttleNetSfxClip, "ShuttleNet", 0.90f, UnityEngine.Random.Range(0.96f, 1.04f));
        }

        private void HandlePointScored(CourtSide winner, string reason, Vector3 landingPos)
        {
            if (winner == CourtSide.Player)
            {
                PlaySfxOneShot(playerScoreSfxClip, "PlayerScore", 0.95f, 1.0f);
            }
            else
            {
                PlaySfxOneShot(aiScoreSfxClip, "AIScore", 0.90f, 1.0f);
            }
        }

        private void HandleMatchEnded(CourtSide winner)
        {
            AudioClip clip = winner == CourtSide.Player ? matchWinMusicClip : matchLoseMusicClip;
            string tag = winner == CourtSide.Player ? "MatchWin" : "MatchLose";
            PlayMatchJingle(clip, tag);
        }

        private void HandlePhaseChanged(MatchPhase phase)
        {
            if (phase == MatchPhase.Serving || phase == MatchPhase.ReadyToStart)
            {
                StopMatchJingle();
            }
        }

        public void PlayServeSfx()
        {
            PlaySfxOneShot(serveSfxClip, "Serve", 0.92f, UnityEngine.Random.Range(0.97f, 1.03f));
        }

        public void PlayNormalHitSfx(float volumeScale = 0.96f, float pitchCenter = 1.0f)
        {
            PlaySfxOneShot(normalHitSfxClip, "NormalHit", volumeScale, pitchCenter + UnityEngine.Random.Range(-0.04f, 0.04f));
        }

        public void PlaySmashSfx()
        {
            PlaySfxOneShot(smashHitSfxClip, "SmashHit", 1.0f, UnityEngine.Random.Range(0.98f, 1.03f));
        }

        public void PlayUiClickSfx()
        {
            if (Time.unscaledTime - lastUiClickTime < 0.045f)
            {
                return;
            }
            lastUiClickTime = Time.unscaledTime;
            PlaySfxOneShot(uiClickSfxClip, "UIClick", 0.78f, 1.0f);
        }

        private void PlaySfxOneShot(AudioClip clip, string sfxTag, float volumeScale, float pitch)
        {
            if (clip == null || sfxSource == null)
            {
                return;
            }

            LastPlayedSfxName = sfxTag;
            SfxPlayCount++;

            if (isMuted && !mixerSupportsMaster)
            {
                return;
            }

            sfxSource.pitch = Mathf.Clamp(pitch, 0.75f, 1.25f);
            float effectiveScale = mixerSupportsSfx ? volumeScale : (volumeScale * sfxVolume);
            sfxSource.PlayOneShot(clip, Mathf.Clamp01(effectiveScale));
        }

        private void PlayMatchJingle(AudioClip clip, string tag)
        {
            if (clip == null || jingleSource == null)
            {
                return;
            }

            LastPlayedSfxName = tag;
            SfxPlayCount++;

            jingleSource.Stop();
            jingleSource.clip = clip;
            jingleSource.pitch = 1.0f;
            jingleSource.volume = mixerSupportsSfx ? 1.0f : (isMuted ? 0f : sfxVolume);
            jingleSource.Play();

            if (bgmDuckRoutine != null)
            {
                StopCoroutine(bgmDuckRoutine);
            }
            bgmDuckRoutine = StartCoroutine(DuckBgmTemporarilyRoutine(clip.length + 0.35f));
        }

        private void StopMatchJingle()
        {
            if (jingleSource != null && jingleSource.isPlaying)
            {
                jingleSource.Stop();
            }
            if (bgmDuckRoutine != null)
            {
                StopCoroutine(bgmDuckRoutine);
                bgmDuckRoutine = null;
            }
            bgmDuckMultiplier = 1f;
            ApplyDeckVolumes();
        }

        private IEnumerator DuckBgmTemporarilyRoutine(float holdSeconds)
        {
            bgmDuckMultiplier = 0.25f;
            ApplyDeckVolumes();

            float elapsed = 0f;
            while (elapsed < holdSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            float restore = 0f;
            while (restore < 0.75f)
            {
                restore += Time.unscaledDeltaTime;
                bgmDuckMultiplier = Mathf.Lerp(0.25f, 1.0f, restore / 0.75f);
                ApplyDeckVolumes();
                yield return null;
            }

            bgmDuckMultiplier = 1.0f;
            ApplyDeckVolumes();
            bgmDuckRoutine = null;
        }

        // ==================== VOLUME & MUTE CONTROLS ====================

        public void SetBgmVolume(float value01)
        {
            bgmVolume = Mathf.Clamp01(value01);
            SaveVolumePreferences();
            ApplyAllVolumeSettings();
            OnVolumeSettingsChanged?.Invoke();
        }

        public void SetAmbienceVolume(float value01)
        {
            ambienceVolume = Mathf.Clamp01(value01);
            SaveVolumePreferences();
            ApplyAllVolumeSettings();
            OnVolumeSettingsChanged?.Invoke();
        }

        public void SetSfxVolume(float value01)
        {
            sfxVolume = Mathf.Clamp01(value01);
            SaveVolumePreferences();
            ApplyAllVolumeSettings();
            OnVolumeSettingsChanged?.Invoke();
        }

        public void SetMuted(bool muted)
        {
            isMuted = muted;
            SaveVolumePreferences();
            ApplyAllVolumeSettings();
            OnVolumeSettingsChanged?.Invoke();
        }

        public void ToggleMute()
        {
            SetMuted(!isMuted);
        }

        public void ResetVolumesToDefault()
        {
            bgmVolume = DefaultBgmVolume;
            ambienceVolume = DefaultAmbienceVolume;
            sfxVolume = DefaultSfxVolume;
            isMuted = false;
            SaveVolumePreferences();
            ApplyAllVolumeSettings();
            OnVolumeSettingsChanged?.Invoke();
        }

        private void ApplyAllVolumeSettings()
        {
            if (audioMixer != null)
            {
                if (mixerSupportsMaster)
                {
                    audioMixer.SetFloat(masterVolumeParam, isMuted ? -80f : 0f);
                }
                if (mixerSupportsBgm)
                {
                    audioMixer.SetFloat(bgmVolumeParam, LinearToDecibels(isMuted && !mixerSupportsMaster ? 0f : bgmVolume));
                }
                if (mixerSupportsAmbience)
                {
                    audioMixer.SetFloat(ambienceVolumeParam, LinearToDecibels(isMuted && !mixerSupportsMaster ? 0f : ambienceVolume));
                }
                if (mixerSupportsSfx)
                {
                    audioMixer.SetFloat(sfxVolumeParam, LinearToDecibels(isMuted && !mixerSupportsMaster ? 0f : sfxVolume));
                }
            }

            ApplyDeckVolumes();

            if (sfxSource != null)
            {
                sfxSource.mute = isMuted && !mixerSupportsMaster;
                sfxSource.volume = 1f;
            }
            if (jingleSource != null)
            {
                jingleSource.mute = isMuted && !mixerSupportsMaster;
                jingleSource.volume = mixerSupportsSfx ? 1f : sfxVolume;
            }
        }

        private void ApplyDeckVolumes()
        {
            float muteFactor = (isMuted && !mixerSupportsMaster) ? 0f : 1f;
            float bgmBase = (mixerSupportsBgm ? 1f : bgmVolume) * bgmDuckMultiplier * muteFactor;
            float ambBase = (mixerSupportsAmbience ? 1f : ambienceVolume) * muteFactor;

            if (bgmSourceA != null) bgmSourceA.volume = Mathf.Clamp01(bgmWeightA * bgmBase);
            if (bgmSourceB != null) bgmSourceB.volume = Mathf.Clamp01(bgmWeightB * bgmBase);
            if (ambienceSourceA != null) ambienceSourceA.volume = Mathf.Clamp01(ambWeightA * ambBase);
            if (ambienceSourceB != null) ambienceSourceB.volume = Mathf.Clamp01(ambWeightB * ambBase);
        }

        public static float LinearToDecibels(float linear01)
        {
            if (linear01 <= 0.0001f)
            {
                return -80f;
            }
            return Mathf.Clamp(20f * Mathf.Log10(linear01), -80f, 0f);
        }

        private void LoadVolumePreferences()
        {
            bgmVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefBgmVol, bgmVolume));
            ambienceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefAmbVol, ambienceVolume));
            sfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefSfxVol, sfxVolume));
            isMuted = PlayerPrefs.GetInt(PrefMuted, isMuted ? 1 : 0) != 0;
        }

        private void SaveVolumePreferences()
        {
            if (!loadSavedPreferences) return;
            PlayerPrefs.SetFloat(PrefBgmVol, bgmVolume);
            PlayerPrefs.SetFloat(PrefAmbVol, ambienceVolume);
            PlayerPrefs.SetFloat(PrefSfxVol, sfxVolume);
            PlayerPrefs.SetInt(PrefMuted, isMuted ? 1 : 0);
        }
    }
}
