# 戶外羽球專案資料夾規劃

- `Scripts/Core/`: 遊戲狀態機、規則、計分與主控流程 (`BadmintonGameManager`, `ScoreManager`)
- `Scripts/Physics/`: 羽球飛行空氣阻力、重力、風場接收與碰撞 (`ShuttlecockPhysics`)
- `Scripts/Player/`: 玩家鍵盤移動、滑鼠瞄準揮拍與第三人稱攝影機
- `Scripts/AI/`: AI 對手追球與回擊邏輯
- `Scripts/Weather/`: 獨立氣象模組預留位置（第二階段將建立 `WeatherManager` 與模擬/CWA 資料來源）
- `Scripts/Environment/`: 場地尺寸定義、暫時場景與未來真實地理場景介面
- `Scripts/UI/`: 比分、提示、開始/結束畫面與預留氣象資訊顯示區
- `Scripts/Editor/`: 一鍵建立 HDRP 場景與 Prefab 的編輯器工具
- `Scenes/`: 遊戲場景 (`OutdoorBadminton.unity`)
- `Models/Shuttlecock/`: 暫時羽球模型與未來 3D 掃描羽球模型放置處
- `Models/Environment/`: 暫時場地模型與未來地理建模/Google Maps 授權場景放置處
- `Materials/`: HDRP 材質
- `Prefabs/`: 玩家、AI、羽球、球場、HUD Prefab
- `UI/`: UI 資源
- `WeatherData/`: 氣象設定與金鑰範本（實際金鑰請放在受 `.gitignore` 保護的 `Secrets/` 目錄）
