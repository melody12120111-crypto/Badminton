using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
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
                if (txt.gameObject.name == "DescText")
                {
                    txt.text =
                        "• WASD / 方向鍵：場地移動（可邊移動邊按 Shift 殺球）\n" +
                        "• 滑鼠游標：瞄準對手場地落點與殺球方向\n" +
                        "• 滑鼠左鍵 / 空白鍵：發球 / 普通擊球（高遠球、平球）\n" +
                        "• 滑鼠右鍵：輕放短球（網前小球）\n" +
                        "• Shift：獨立殺球（羽球進入適合高度與範圍時提示）\n" +
                        "• F1 / 右上按鈕：切換晴天微風 / 陰天毛毛雨（不重置比賽）";
                    txt.fontSize = 19;
                    break;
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
        }

        public void HandleWeatherCycleClicked()
        {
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
            if (panelRt != null && panelRt.sizeDelta.y < 252f)
            {
                panelRt.sizeDelta = new Vector2(Mathf.Max(panelRt.sizeDelta.x, 420f), 258f);
            }

            RectTransform textRt = weatherInfoText.rectTransform;
            textRt.anchoredPosition = new Vector2(0f, 24f);
            textRt.sizeDelta = new Vector2(388f, 186f);
            weatherInfoText.fontSize = 16;
            weatherInfoText.lineSpacing = 1.08f;

            if (weatherCycleButton != null)
            {
                RectTransform btnRt = weatherCycleButton.GetComponent<RectTransform>();
                if (btnRt != null)
                {
                    btnRt.anchoredPosition = new Vector2(0f, -98f);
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

            SetWeatherReservedText(
                $"{badge}\n" +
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
    }
}
