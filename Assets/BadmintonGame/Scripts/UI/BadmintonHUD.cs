using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using BadmintonGame.Audio;
using BadmintonGame.Core;
using BadmintonGame.Environment;
using BadmintonGame.Player;
using BadmintonGame.Weather;

namespace BadmintonGame.UI
{
    /// <summary>
    /// Manages match scoreboard, callouts, start/game-over overlays, and the reserved weather info HUD panel.
    /// </summary>
    public class BadmintonHUD : MonoBehaviour
    {
        [Header("Core Reference")]
        [SerializeField] private BadmintonGameManager gameManager;
        [SerializeField] private WeatherManager weatherManager;
        [SerializeField] private PlayerController playerController;
        [SerializeField] private AudioManager audioManager;

        [Header("HUD Texts")]
        [SerializeField] private Text scoreText;
        [SerializeField] private Text serveStatusText;
        [SerializeField] private Text calloutText;
        [SerializeField] private Text weatherInfoText;
        [SerializeField] private Button weatherCycleButton;
        [SerializeField] private Text controlsHintText;

        [Header("Overlays")]
        [SerializeField] private GameObject startPanel;
        [SerializeField] private Button startButton;
        [SerializeField] private GameObject gameOverPanel;
        [SerializeField] private Text gameOverTitleText;
        [SerializeField] private Text gameOverDetailText;
        [SerializeField] private Button restartButton;

        private float calloutHideTime = -1f;
        private GameObject smashPromptPanel;
        private Text smashPromptText;
        private JieshouParkCesiumAligner jieshouParkAligner;

        // Runtime Audio Settings UI (Top-Left, non-intrusive & collapsible)
        private GameObject audioSettingsPanel;
        private GameObject audioSlidersContainer;
        private Slider bgmSlider;
        private Slider ambienceSlider;
        private Slider sfxSlider;
        private Text bgmValueText;
        private Text ambienceValueText;
        private Text sfxValueText;
        private Button muteToggleButton;
        private Text muteToggleLabel;
        private Button audioCollapseButton;
        private Text audioCollapseLabel;
        private bool audioPanelExpanded = true;
        private bool suppressAudioSliderCallbacks;

        private void Awake()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (gameManager == null)
            {
                gameManager = FindAnyObjectByType<BadmintonGameManager>();
            }
            if (weatherManager == null)
            {
                weatherManager = FindAnyObjectByType<WeatherManager>();
            }
            if (playerController == null)
            {
                playerController = FindAnyObjectByType<PlayerController>();
            }
            if (audioManager == null)
            {
                audioManager = FindAnyObjectByType<AudioManager>();
            }
            if (jieshouParkAligner == null)
            {
                jieshouParkAligner = FindAnyObjectByType<JieshouParkCesiumAligner>();
            }

            EnsureUIRaycastAndInputReady();
        }

        public void Configure(
            BadmintonGameManager manager,
            WeatherManager weather,
            Text score,
            Text serveStatus,
            Text callout,
            Text weatherInfo,
            Button weatherCycleBtn,
            Text controlsHint,
            GameObject startOverlay,
            Button startBtn,
            GameObject overOverlay,
            Text overTitle,
            Text overDetail,
            Button restartBtn)
        {
            gameManager = manager;
            weatherManager = weather;
            scoreText = score;
            serveStatusText = serveStatus;
            calloutText = callout;
            weatherInfoText = weatherInfo;
            weatherCycleButton = weatherCycleBtn;
            controlsHintText = controlsHint;
            startPanel = startOverlay;
            startButton = startBtn;
            gameOverPanel = overOverlay;
            gameOverTitleText = overTitle;
            gameOverDetailText = overDetail;
            restartButton = restartBtn;
        }

        private void OnEnable()
        {
            BindEvents();
        }

        private void OnDisable()
        {
            UnbindEvents();
        }

        private void Start()
        {
            BindEvents();

            if (startButton != null)
            {
                startButton.interactable = true;
                if (startButton.onClick.GetPersistentEventCount() == 0)
                {
                    startButton.onClick.RemoveListener(HandleStartClicked);
                    startButton.onClick.AddListener(HandleStartClicked);
                }
            }

            if (restartButton != null)
            {
                restartButton.interactable = true;
                if (restartButton.onClick.GetPersistentEventCount() == 0)
                {
                    restartButton.onClick.RemoveListener(HandleRestartClicked);
                    restartButton.onClick.AddListener(HandleRestartClicked);
                }
            }

            if (weatherCycleButton != null)
            {
                weatherCycleButton.interactable = true;
                if (weatherCycleButton.onClick.GetPersistentEventCount() == 0)
                {
                    weatherCycleButton.onClick.RemoveListener(HandleWeatherCycleClicked);
                    weatherCycleButton.onClick.AddListener(HandleWeatherCycleClicked);
                }
            }

            if (weatherManager != null)
            {
                RefreshWeatherDisplay(weatherManager.CurrentWeather);
            }
            else
            {
                SetWeatherReservedText(
                    "即時氣象資訊（預留區域）\n" +
                    "尚未偵測到 WeatherManager 元件"
                );
            }

            if (controlsHintText != null)
            {
                controlsHintText.text = "操作：WASD 移動 | 滑鼠瞄準 | 左鍵/空白鍵 普通擊球/發球 | 右鍵 放短球 | Shift 殺球 | F1 切換晴天/陰雨";
            }

            UpdateStartPanelInstructions();
            EnsureSmashPromptUI();
            EnsureAudioSettingsUI();
            SyncAudioSettingsUI();
            AdjustWeatherPanelLayout();
            RefreshAll();
        }

        private void Update()
        {
            if (calloutHideTime > 0f && Time.time >= calloutHideTime)
            {
                calloutHideTime = -1f;
                if (calloutText != null)
                {
                    calloutText.gameObject.SetActive(false);
                }
            }

            UpdateSmashPromptVisibility();

            // Keyboard convenience shortcut for starting / restarting match
            if (Keyboard.current != null &&
                (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
            {
                if (gameManager != null && gameManager.CurrentPhase == MatchPhase.ReadyToStart)
                {
                    HandleStartClicked();
                }
                else if (gameManager != null && gameManager.CurrentPhase == MatchPhase.MatchOver)
                {
                    HandleRestartClicked();
                }
            }
        }

        private void UpdateStartPanelInstructions()
        {
            if (startPanel == null)
            {
                return;
            }

            foreach (Text txt in startPanel.GetComponentsInChildren<Text>(true))
            {
                if (txt.gameObject.name == "TitleText")
                {
                    txt.text = "桃園介壽公園 · 3D 戶外羽球";
                    txt.fontSize = 34;
                }
                else if (txt.gameObject.name == "DescText")
                {
                    txt.text =
                        "• 場地：桃園市桃園區介壽公園真實 3D 戶外羽球場\n" +
                        "• WASD / 方向鍵：場地移動（可邊移動邊按 Shift 殺球）\n" +
                        "• 滑鼠游標：瞄準對手場地落點與殺球方向\n" +
                        "• 滑鼠左鍵 / 空白鍵：發球 / 普通擊球（高遠球、平球）\n" +
                        "• 滑鼠右鍵：輕放短球（網前小球）\n" +
                        "• Shift：獨立殺球 ｜ F1：切換晴天微風 / 陰天毛毛雨（不中斷比賽）";
                    txt.fontSize = 18;
                }
            }
        }

        private void EnsureSmashPromptUI()
        {
            if (smashPromptPanel != null)
            {
                return;
            }

            GameObject panel = new GameObject("SmashPromptPanel");
            panel.transform.SetParent(transform, false);
            RectTransform rt = panel.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 78f);
            rt.sizeDelta = new Vector2(340f, 52f);

            Image bg = panel.AddComponent<Image>();
            bg.color = new Color(0.14f, 0.08f, 0.02f, 0.86f);
            bg.raycastTarget = false;

            GameObject txtGo = new GameObject("SmashPromptText");
            txtGo.transform.SetParent(panel.transform, false);
            RectTransform trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            Text txt = txtGo.AddComponent<Text>();
            txt.font = calloutText != null && calloutText.font != null
                ? calloutText.font
                : (controlsHintText != null ? controlsHintText.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            txt.text = "可殺球！按 Shift";
            txt.fontSize = 28;
            txt.fontStyle = FontStyle.Bold;
            txt.color = new Color(1.0f, 0.82f, 0.20f, 1f);
            txt.alignment = TextAnchor.MiddleCenter;
            txt.raycastTarget = false;

            smashPromptPanel = panel;
            smashPromptText = txt;
            smashPromptPanel.SetActive(false);
        }

        private void UpdateSmashPromptVisibility()
        {
            if (smashPromptPanel == null)
            {
                return;
            }

            if (playerController == null)
            {
                playerController = FindAnyObjectByType<PlayerController>();
            }

            bool show = playerController != null && playerController.CanSmashNow;
            if (smashPromptPanel.activeSelf != show)
            {
                smashPromptPanel.SetActive(show);
            }
        }

        private void EnsureUIRaycastAndInputReady()
        {
            // Ensure Canvas has GraphicRaycaster enabled
            Canvas canvas = GetComponent<Canvas>();
            if (canvas != null && GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }

            // Prevent decorative/label Text components from blocking button raycasts
            foreach (Text txt in GetComponentsInChildren<Text>(true))
            {
                txt.raycastTarget = false;
            }

            // Ensure EventSystem + InputSystemUIInputModule are active and actions are bound for Play Mode
            EventSystem es = EventSystem.current != null ? EventSystem.current : FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                GameObject esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
                esGo.AddComponent<InputSystemUIInputModule>();
            }

            InputSystemUIInputModule uiModule = es.GetComponent<InputSystemUIInputModule>();
            if (uiModule == null)
            {
                uiModule = es.gameObject.AddComponent<InputSystemUIInputModule>();
            }

            bool needsReassign = uiModule.actionsAsset == null
                || uiModule.actionsAsset.name == "DefaultInputActions"
                || uiModule.point == null || uiModule.point.action == null
                || uiModule.leftClick == null || uiModule.leftClick.action == null;

            if (needsReassign)
            {
                uiModule.UnassignActions();
                uiModule.AssignDefaultActions();
            }

            uiModule.enabled = false;
            uiModule.enabled = true;
            es.enabled = true;
        }

        public void SetWeatherReservedText(string text)
        {
            if (weatherInfoText != null)
            {
                weatherInfoText.text = text;
            }
        }

        private void BindEvents()
        {
            if (gameManager != null)
            {
                gameManager.Score.OnScoreChanged -= RefreshScore;
                gameManager.Score.OnScoreChanged += RefreshScore;
                gameManager.OnPhaseChanged -= HandlePhaseChanged;
                gameManager.OnPhaseChanged += HandlePhaseChanged;
                gameManager.OnPointScored -= HandlePointScored;
                gameManager.OnPointScored += HandlePointScored;
                gameManager.OnMatchEnded -= HandleMatchEnded;
                gameManager.OnMatchEnded += HandleMatchEnded;
            }

            if (weatherManager != null)
            {
                weatherManager.OnWeatherUpdated -= RefreshWeatherDisplay;
                weatherManager.OnWeatherUpdated += RefreshWeatherDisplay;
            }

            if (audioManager != null)
            {
                audioManager.OnVolumeSettingsChanged -= SyncAudioSettingsUI;
                audioManager.OnVolumeSettingsChanged += SyncAudioSettingsUI;
            }
        }

        private void UnbindEvents()
        {
            if (gameManager != null)
            {
                gameManager.Score.OnScoreChanged -= RefreshScore;
                gameManager.OnPhaseChanged -= HandlePhaseChanged;
                gameManager.OnPointScored -= HandlePointScored;
                gameManager.OnMatchEnded -= HandleMatchEnded;
            }

            if (weatherManager != null)
            {
                weatherManager.OnWeatherUpdated -= RefreshWeatherDisplay;
            }

            if (audioManager != null)
            {
                audioManager.OnVolumeSettingsChanged -= SyncAudioSettingsUI;
            }
        }

        public void HandleWeatherCycleClicked()
        {
            PlayUiClick();
            if (weatherManager == null)
            {
                weatherManager = FindAnyObjectByType<WeatherManager>();
            }
            weatherManager?.ToggleOrCycleWeather();
        }

        private void AdjustWeatherPanelLayout()
        {
            if (weatherInfoText == null)
            {
                return;
            }

            RectTransform panelRt = weatherInfoText.transform.parent as RectTransform;
            if (panelRt != null && panelRt.sizeDelta.y < 276f)
            {
                panelRt.sizeDelta = new Vector2(Mathf.Max(panelRt.sizeDelta.x, 456f), 278f);
            }

            RectTransform textRt = weatherInfoText.rectTransform;
            textRt.anchoredPosition = new Vector2(0f, 24f);
            textRt.sizeDelta = new Vector2(424f, 206f);
            weatherInfoText.fontSize = 15;
            weatherInfoText.lineSpacing = 1.08f;

            if (weatherCycleButton != null)
            {
                RectTransform btnRt = weatherCycleButton.GetComponent<RectTransform>();
                if (btnRt != null)
                {
                    btnRt.anchoredPosition = new Vector2(0f, -108f);
                    btnRt.sizeDelta = new Vector2(280f, 36f);
                }
            }
        }

        private void RefreshWeatherDisplay(WeatherData data)
        {
            if (string.IsNullOrEmpty(data.sourceLabel) && string.IsNullOrEmpty(data.locationName))
            {
                return;
            }

            string badge;
            if (data.isSimulatedTestData)
            {
                badge = "<color=#FFD54F>【模擬氣象・非真實觀測】</color>";
            }
            else if (data.hasOfficialMeasurements)
            {
                badge = "<color=#81C784>【中央氣象署 歷史觀測】</color>";
            }
            else
            {
                badge = "<color=#FFB74D>【待匯入 CWA 官方歷史資料】</color>";
            }

            string modeLabel = !string.IsNullOrEmpty(data.weatherModeLabel)
                ? data.weatherModeLabel
                : (data.weatherMode == WeatherMode.SunnyBreezy ? "晴天微風" : "陰天毛毛雨");

            string stationDisplay = string.IsNullOrEmpty(data.stationId)
                ? data.locationName
                : $"{data.locationName} ({data.stationId})";

            string dateText = string.IsNullOrEmpty(data.observationDateText) ? "待匯入" : data.observationDateText;
            string timeText = string.IsNullOrEmpty(data.observationTimeText) ? "--:--" : data.observationTimeText;

            string tempStr = data.temperatureCelsius > -100f ? $"{data.temperatureCelsius:F1}°C" : "--°C";
            string humStr = data.humidityPercent >= 0f ? $"{data.humidityPercent:F0}%" : "--%";
            string windSpdStr = data.windSpeedMps >= 0f ? $"{data.windSpeedMps:F1} m/s" : "-- m/s";
            string windDirStr = data.windDirectionDegrees >= -100f
                ? $"{data.GetWindCompassLabel()} {data.windDirectionDegrees:F0}°"
                : "--";
            string rainStr = data.rainfallMmPerHr >= 0f ? $"{data.rainfallMmPerHr:F1} mm/hr" : "-- mm/hr";

            string venueLine = jieshouParkAligner != null
                ? $"場地：{jieshouParkAligner.GetVenueStatusLabel()}\n"
                : $"場地：{JieshouParkSiteData.VenueNameZh}\n";

            SetWeatherReservedText(
                $"{badge}\n" +
                venueLine +
                $"天氣模式：{modeLabel}\n" +
                $"測站：{stationDisplay}\n" +
                $"觀測日期：{dateText}   時間：{timeText}\n" +
                $"溫度：{tempStr}   濕度：{humStr}\n" +
                $"風速：{windSpdStr}   風向：{windDirStr}\n" +
                $"降雨量：{rainStr}"
            );

            if (weatherCycleButton != null)
            {
                Text btnLabel = weatherCycleButton.GetComponentInChildren<Text>();
                if (btnLabel != null)
                {
                    if (weatherManager != null && weatherManager.SourceMode == WeatherSourceMode.TainanHistoricalJson)
                    {
                        btnLabel.text = data.weatherMode == WeatherMode.SunnyBreezy
                            ? "切換至：陰天毛毛雨 (F1)"
                            : "切換至：晴天微風 (F1)";
                    }
                    else
                    {
                        btnLabel.text = "切換氣象環境 (F1)";
                    }
                }
            }
        }

        public void HandleStartClicked()
        {
            PlayUiClick();
            Time.timeScale = 1f;
            if (gameManager == null)
            {
                gameManager = FindAnyObjectByType<BadmintonGameManager>();
            }
            if (gameManager == null)
            {
                Debug.LogError("[BadmintonHUD] 找不到 BadmintonGameManager，無法開始比賽！");
                return;
            }

            gameManager.StartMatch();
            if (startPanel != null && gameManager.CurrentPhase != MatchPhase.ReadyToStart)
            {
                startPanel.SetActive(false);
            }
            Debug.Log($"[BadmintonHUD] 開始比賽！目前狀態：{gameManager.CurrentPhase}");
        }

        public void HandleRestartClicked()
        {
            PlayUiClick();
            Time.timeScale = 1f;
            if (gameManager == null)
            {
                gameManager = FindAnyObjectByType<BadmintonGameManager>();
            }
            if (gameManager == null)
            {
                return;
            }

            gameManager.RestartMatch();
            if (gameOverPanel != null && gameManager.CurrentPhase != MatchPhase.MatchOver)
            {
                gameOverPanel.SetActive(false);
            }
        }

        private void RefreshAll()
        {
            RefreshScore();
            if (gameManager != null)
            {
                HandlePhaseChanged(gameManager.CurrentPhase);
            }
        }

        private void RefreshScore()
        {
            if (gameManager == null)
            {
                return;
            }

            ScoreManager s = gameManager.Score;
            if (scoreText != null)
            {
                scoreText.text = $"玩家  {s.PlayerScore}  :  {s.AIScore}  AI（{s.WinningScore} 分制）";
            }

            if (serveStatusText != null)
            {
                string serverName = s.CurrentServer == CourtSide.Player ? "玩家發球" : "AI 發球";
                string boxName = s.IsServerOnRightBox ? "右發球區 (偶數)" : "左發球區 (奇數)";
                serveStatusText.text = $"{serverName} · {boxName}";
            }
        }

        private void HandlePhaseChanged(MatchPhase phase)
        {
            if (startPanel != null)
            {
                startPanel.SetActive(phase == MatchPhase.ReadyToStart);
            }

            if (gameOverPanel != null)
            {
                gameOverPanel.SetActive(phase == MatchPhase.MatchOver);
            }

            if (phase == MatchPhase.Serving && gameManager != null && gameManager.Score.CurrentServer == CourtSide.Player)
            {
                ShowCallout("輪到你發球！按滑鼠左鍵或空白鍵發球", 1.8f);
            }
        }

        private void HandlePointScored(CourtSide winner, string reason, Vector3 landingPos)
        {
            string who = winner == CourtSide.Player ? "玩家得分！" : "AI 得分！";
            ShowCallout($"{who} {reason}", 1.5f);
        }

        private void HandleMatchEnded(CourtSide winner)
        {
            if (gameManager == null)
            {
                return;
            }

            if (gameOverTitleText != null)
            {
                gameOverTitleText.text = winner == CourtSide.Player ? "恭喜獲勝！" : "AI 獲勝，再接再厲！";
            }

            if (gameOverDetailText != null)
            {
                gameOverDetailText.text = $"最終比數：玩家 {gameManager.Score.PlayerScore} - {gameManager.Score.AIScore} AI";
            }
        }

        private void ShowCallout(string message, float duration)
        {
            if (calloutText == null)
            {
                return;
            }

            calloutText.text = message;
            calloutText.gameObject.SetActive(true);
            calloutHideTime = Time.time + duration;
        }

        private void PlayUiClick()
        {
            if (audioManager == null)
            {
                audioManager = AudioManager.Instance != null ? AudioManager.Instance : FindAnyObjectByType<AudioManager>();
            }
            audioManager?.PlayUiClickSfx();
        }

        private Font ResolveUiFont()
        {
            if (calloutText != null && calloutText.font != null) return calloutText.font;
            if (scoreText != null && scoreText.font != null) return scoreText.font;
            if (controlsHintText != null && controlsHintText.font != null) return controlsHintText.font;
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private void EnsureAudioSettingsUI()
        {
            if (audioSettingsPanel != null)
            {
                return;
            }

            if (audioManager == null)
            {
                audioManager = AudioManager.Instance != null ? AudioManager.Instance : FindAnyObjectByType<AudioManager>();
            }

            Font font = ResolveUiFont();

            GameObject panel = new GameObject("AudioSettingsPanel");
            panel.transform.SetParent(transform, false);
            // Place before StartPanel / GameOverPanel so modal overlays always render on top
            int targetSibling = transform.childCount - 1;
            if (startPanel != null)
            {
                targetSibling = Mathf.Min(targetSibling, startPanel.transform.GetSiblingIndex());
            }
            if (gameOverPanel != null)
            {
                targetSibling = Mathf.Min(targetSibling, gameOverPanel.transform.GetSiblingIndex());
            }
            panel.transform.SetSiblingIndex(Mathf.Max(0, targetSibling));

            RectTransform prt = panel.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(0f, 1f);
            prt.anchorMax = new Vector2(0f, 1f);
            prt.pivot = new Vector2(0f, 1f);
            prt.anchoredPosition = new Vector2(20f, -20f);
            prt.sizeDelta = new Vector2(318f, 212f);

            Image panelBg = panel.AddComponent<Image>();
            panelBg.color = new Color(0.08f, 0.12f, 0.17f, 0.82f);

            // Header bar: Collapse toggle + Mute button
            audioCollapseButton = CreateCompactButton("AudioToggleBtn", panel.transform, font, "▼ 音量設定",
                new Vector2(10f, -8f), new Vector2(158f, 32f), new Color(0.16f, 0.28f, 0.40f, 0.95f), out audioCollapseLabel);
            audioCollapseButton.onClick.AddListener(HandleAudioPanelToggleClicked);

            muteToggleButton = CreateCompactButton("MuteToggleBtn", panel.transform, font, "聲音：開啟",
                new Vector2(178f, -8f), new Vector2(130f, 32f), new Color(0.16f, 0.50f, 0.36f, 0.95f), out muteToggleLabel);
            muteToggleButton.onClick.AddListener(HandleMuteToggleClicked);

            // Sliders container
            audioSlidersContainer = new GameObject("AudioSlidersContainer");
            audioSlidersContainer.transform.SetParent(panel.transform, false);
            RectTransform crt = audioSlidersContainer.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.anchoredPosition = new Vector2(0f, -48f);
            crt.sizeDelta = new Vector2(0f, 158f);

            bgmSlider = CreateVolumeRow("BgmRow", audioSlidersContainer.transform, font, "背景音樂", -4f, out bgmValueText);
            ambienceSlider = CreateVolumeRow("AmbienceRow", audioSlidersContainer.transform, font, "天氣環境音", -56f, out ambienceValueText);
            sfxSlider = CreateVolumeRow("SfxRow", audioSlidersContainer.transform, font, "遊戲音效", -108f, out sfxValueText);

            bgmSlider.onValueChanged.AddListener(HandleBgmSliderChanged);
            ambienceSlider.onValueChanged.AddListener(HandleAmbienceSliderChanged);
            sfxSlider.onValueChanged.AddListener(HandleSfxSliderChanged);

            audioSettingsPanel = panel;
            ApplyAudioPanelExpandedLayout();
        }

        private void HandleAudioPanelToggleClicked()
        {
            PlayUiClick();
            audioPanelExpanded = !audioPanelExpanded;
            ApplyAudioPanelExpandedLayout();
        }

        private void ApplyAudioPanelExpandedLayout()
        {
            if (audioSettingsPanel == null) return;
            RectTransform prt = audioSettingsPanel.GetComponent<RectTransform>();
            if (prt != null)
            {
                prt.sizeDelta = new Vector2(318f, audioPanelExpanded ? 212f : 48f);
            }
            if (audioSlidersContainer != null)
            {
                audioSlidersContainer.SetActive(audioPanelExpanded);
            }
            if (audioCollapseLabel != null)
            {
                audioCollapseLabel.text = audioPanelExpanded ? "▼ 音量設定" : "▶ 音量設定";
            }
        }

        private void HandleMuteToggleClicked()
        {
            if (audioManager == null)
            {
                audioManager = AudioManager.Instance != null ? AudioManager.Instance : FindAnyObjectByType<AudioManager>();
            }
            if (audioManager == null) return;

            bool willUnmute = audioManager.IsMuted;
            if (!willUnmute)
            {
                audioManager.PlayUiClickSfx();
            }
            audioManager.ToggleMute();
            if (willUnmute)
            {
                audioManager.PlayUiClickSfx();
            }
            SyncAudioSettingsUI();
        }

        private void HandleBgmSliderChanged(float val)
        {
            if (suppressAudioSliderCallbacks) return;
            if (audioManager == null) audioManager = AudioManager.Instance ?? FindAnyObjectByType<AudioManager>();
            audioManager?.SetBgmVolume(val);
            if (bgmValueText != null) bgmValueText.text = $"{Mathf.RoundToInt(val * 100f)}%";
        }

        private void HandleAmbienceSliderChanged(float val)
        {
            if (suppressAudioSliderCallbacks) return;
            if (audioManager == null) audioManager = AudioManager.Instance ?? FindAnyObjectByType<AudioManager>();
            audioManager?.SetAmbienceVolume(val);
            if (ambienceValueText != null) ambienceValueText.text = $"{Mathf.RoundToInt(val * 100f)}%";
        }

        private void HandleSfxSliderChanged(float val)
        {
            if (suppressAudioSliderCallbacks) return;
            if (audioManager == null) audioManager = AudioManager.Instance ?? FindAnyObjectByType<AudioManager>();
            audioManager?.SetSfxVolume(val);
            if (sfxValueText != null) sfxValueText.text = $"{Mathf.RoundToInt(val * 100f)}%";
        }

        private void SyncAudioSettingsUI()
        {
            if (audioSettingsPanel == null)
            {
                return;
            }
            if (audioManager == null)
            {
                audioManager = AudioManager.Instance != null ? AudioManager.Instance : FindAnyObjectByType<AudioManager>();
            }

            float bgm = audioManager != null ? audioManager.BgmVolume : AudioManager.DefaultBgmVolume;
            float amb = audioManager != null ? audioManager.AmbienceVolume : AudioManager.DefaultAmbienceVolume;
            float sfx = audioManager != null ? audioManager.SfxVolume : AudioManager.DefaultSfxVolume;
            bool muted = audioManager != null && audioManager.IsMuted;

            suppressAudioSliderCallbacks = true;
            if (bgmSlider != null) bgmSlider.SetValueWithoutNotify(bgm);
            if (ambienceSlider != null) ambienceSlider.SetValueWithoutNotify(amb);
            if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(sfx);
            suppressAudioSliderCallbacks = false;

            if (bgmValueText != null) bgmValueText.text = $"{Mathf.RoundToInt(bgm * 100f)}%";
            if (ambienceValueText != null) ambienceValueText.text = $"{Mathf.RoundToInt(amb * 100f)}%";
            if (sfxValueText != null) sfxValueText.text = $"{Mathf.RoundToInt(sfx * 100f)}%";

            if (muteToggleLabel != null)
            {
                muteToggleLabel.text = muted ? "已靜音 (開啟)" : "靜音";
            }
            if (muteToggleButton != null)
            {
                Image img = muteToggleButton.GetComponent<Image>();
                if (img != null)
                {
                    img.color = muted
                        ? new Color(0.66f, 0.24f, 0.24f, 0.95f)
                        : new Color(0.16f, 0.50f, 0.36f, 0.95f);
                }
            }
        }

        private static Button CreateCompactButton(
            string name,
            Transform parent,
            Font font,
            string label,
            Vector2 topLeftPos,
            Vector2 size,
            Color color,
            out Text labelText)
        {
            GameObject btnGo = new GameObject(name);
            btnGo.transform.SetParent(parent, false);
            RectTransform rt = btnGo.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeftPos;
            rt.sizeDelta = size;

            Image img = btnGo.AddComponent<Image>();
            img.color = color;

            Button btn = btnGo.AddComponent<Button>();
            btn.targetGraphic = img;

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(btnGo.transform, false);
            RectTransform trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            labelText = txtGo.AddComponent<Text>();
            labelText.font = font;
            labelText.text = label;
            labelText.fontSize = 15;
            labelText.fontStyle = FontStyle.Bold;
            labelText.color = Color.white;
            labelText.alignment = TextAnchor.MiddleCenter;
            labelText.raycastTarget = false;

            return btn;
        }

        private static Slider CreateVolumeRow(
            string rowName,
            Transform parent,
            Font font,
            string label,
            float yOffset,
            out Text percentText)
        {
            GameObject row = new GameObject(rowName);
            row.transform.SetParent(parent, false);
            RectTransform rrt = row.AddComponent<RectTransform>();
            rrt.anchorMin = new Vector2(0f, 1f);
            rrt.anchorMax = new Vector2(1f, 1f);
            rrt.pivot = new Vector2(0.5f, 1f);
            rrt.anchoredPosition = new Vector2(0f, yOffset);
            rrt.sizeDelta = new Vector2(-24f, 46f);

            // Title text
            GameObject lblGo = new GameObject("Label");
            lblGo.transform.SetParent(row.transform, false);
            RectTransform lrt = lblGo.AddComponent<RectTransform>();
            lrt.anchorMin = new Vector2(0f, 1f);
            lrt.anchorMax = new Vector2(0.7f, 1f);
            lrt.pivot = new Vector2(0f, 1f);
            lrt.anchoredPosition = Vector2.zero;
            lrt.sizeDelta = new Vector2(0f, 22f);

            Text lbl = lblGo.AddComponent<Text>();
            lbl.font = font;
            lbl.text = label;
            lbl.fontSize = 15;
            lbl.color = new Color(0.90f, 0.95f, 0.98f, 1f);
            lbl.alignment = TextAnchor.MiddleLeft;
            lbl.raycastTarget = false;

            // Percent text
            GameObject pctGo = new GameObject("Percent");
            pctGo.transform.SetParent(row.transform, false);
            RectTransform prt = pctGo.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.7f, 1f);
            prt.anchorMax = new Vector2(1f, 1f);
            prt.pivot = new Vector2(1f, 1f);
            prt.anchoredPosition = Vector2.zero;
            prt.sizeDelta = new Vector2(0f, 22f);

            percentText = pctGo.AddComponent<Text>();
            percentText.font = font;
            percentText.text = "50%";
            percentText.fontSize = 15;
            percentText.fontStyle = FontStyle.Bold;
            percentText.color = new Color(0.75f, 0.93f, 1f, 1f);
            percentText.alignment = TextAnchor.MiddleRight;
            percentText.raycastTarget = false;

            // Slider
            GameObject sliderGo = new GameObject("Slider");
            sliderGo.transform.SetParent(row.transform, false);
            RectTransform srt = sliderGo.AddComponent<RectTransform>();
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(1f, 0f);
            srt.pivot = new Vector2(0.5f, 0f);
            srt.anchoredPosition = new Vector2(0f, 2f);
            srt.sizeDelta = new Vector2(0f, 20f);

            Slider slider = sliderGo.AddComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;

            // Track background
            GameObject bgGo = new GameObject("Background");
            bgGo.transform.SetParent(sliderGo.transform, false);
            RectTransform bgRt = bgGo.AddComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0.3f);
            bgRt.anchorMax = new Vector2(1f, 0.7f);
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            Image bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0.22f, 0.28f, 0.34f, 0.95f);

            // Fill area
            GameObject fillArea = new GameObject("Fill Area");
            fillArea.transform.SetParent(sliderGo.transform, false);
            RectTransform faRt = fillArea.AddComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0f, 0.3f);
            faRt.anchorMax = new Vector2(1f, 0.7f);
            faRt.offsetMin = new Vector2(4f, 0f);
            faRt.offsetMax = new Vector2(-4f, 0f);

            GameObject fill = new GameObject("Fill");
            fill.transform.SetParent(fillArea.transform, false);
            RectTransform fillRt = fill.AddComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            Image fillImg = fill.AddComponent<Image>();
            fillImg.color = new Color(0.24f, 0.72f, 0.88f, 1f);

            // Handle slide area
            GameObject handleArea = new GameObject("Handle Slide Area");
            handleArea.transform.SetParent(sliderGo.transform, false);
            RectTransform haRt = handleArea.AddComponent<RectTransform>();
            haRt.anchorMin = Vector2.zero;
            haRt.anchorMax = Vector2.one;
            haRt.offsetMin = new Vector2(8f, 0f);
            haRt.offsetMax = new Vector2(-8f, 0f);

            GameObject handle = new GameObject("Handle");
            handle.transform.SetParent(handleArea.transform, false);
            RectTransform hRt = handle.AddComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(16f, 18f);
            Image handleImg = handle.AddComponent<Image>();
            handleImg.color = Color.white;

            slider.fillRect = fillRt;
            slider.handleRect = hRt;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;

            return slider;
        }
    }
}
