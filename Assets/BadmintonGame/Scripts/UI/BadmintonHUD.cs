using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using BadmintonGame.Core;
using BadmintonGame.Environment;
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
                controlsHintText.text = "操作：WASD 移動 | Shift 加速 | 滑鼠瞄準 | 左鍵 擊球/殺球/發球 | 右鍵 放小球 | F1 切換模擬氣象";
            }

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
            weatherManager?.CycleMockWeatherPreset();
        }

        private void RefreshWeatherDisplay(WeatherData data)
        {
            if (string.IsNullOrEmpty(data.sourceLabel))
            {
                return;
            }

            string badge = data.isSimulatedTestData
                ? "<color=#FFD54F>【測試資料・非真實氣象】</color>"
                : "<color=#81C784>【真實觀測・CWA API】</color>";

            SetWeatherReservedText(
                $"{badge}\n" +
                $"測站：{data.locationName}\n" +
                $"溫度：{data.temperatureCelsius:F1}°C   濕度：{data.humidityPercent:F0}%\n" +
                $"風速：{data.windSpeedMps:F1} m/s ({data.GetWindCompassLabel()} {data.windDirectionDegrees:F0}°)\n" +
                $"降雨：{data.rainfallMmPerHr:F1} mm/hr\n" +
                $"<size=14>{data.sourceLabel}</size>"
            );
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
