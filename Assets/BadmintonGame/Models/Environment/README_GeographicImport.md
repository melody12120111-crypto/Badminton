# 桃園市桃園區介壽公園 · 真實 3D 戶外羽球場整合說明

本專案已整合既有 **Cesium for Unity + Google Photorealistic 3D Tiles** 桃園介壽公園真實立體環境，並維持遊戲物理與視覺完全分離：

- **`VisualEnvironmentRoot`**：原本的 60×60m 暫時草地與場地（已關閉，避免遮擋 Game 視窗中的真實 Google 3D Tiles 公園、建築、道路與樹木）。
- **`RealGeographicEnvironmentRoot/JieshouCourtIntegration`**：
  - 貼地戶外壓克力球場與混凝土收邊基座（向下延伸 35cm 防浮空與防缺角），可於對齊工具切換為 `IntegratedOutdoorPad`（融入式戶外壓克力球場）或 `LinesAndNetOnly`（直接於 Google 3D 地表覆蓋標準 BWF 白線與球網）。
  - **零虛構公園、零虛構建物**：周圍建築、街道與樹木完全由已載入的 Google Photorealistic 3D Tiles 呈現，並維持圖資來源標示（`showCreditsOnScreen = true`）。
- **`JieshouParkCesiumAligner`**（掛載於 `BadmintonCourt`）：
  - 以 **雙精度 (`double`)** 控制既有 `CesiumGeoreference` 經緯度、橢球高度與方位角，遊戲核心世界（球場、碰撞器、角色、AI、球網）一律鎖定在 Unity `(0, 0, 0)`。
  - 自動將球場 `+Z` 羅盤方位角同步至 `WeatherManager`，使風向與真實公園方向一致。
  - 關閉 3D Tiles 碰撞網格（`createPhysicsMeshes = false`），並開啟 `ignoreKhrMaterialsUnlit = true` 以融入 HDRP 日照與陰雨天氣。
- **`LogicCollidersRoot`**：原有地面與球網物理碰撞器與 `CourtDimensions` 判定完全保留。

## Unity 選單操作
1. **`BadmintonGame → 6B. Integrate Taoyuan Jieshou Park Real Court (Backup & Apply)`**：自動備份目前場景至專案根目錄 `Backups/` 後，無破壞整合至目前開啟的 `OutdoorBadminton` 場景（保留現有 Cesium 設定與 Token）。
2. **`BadmintonGame → 7. Open Jieshou Park Court Alignment Tool`**：開啟雙精度對齊微調視窗，支援前後左右（0.05m～5m）、高度（0.02m～2m）、旋轉（0.25°～15°）、Google 3D Tiles 真實地面高度採樣、SSE 清晰度調整與外觀模式切換。
3. **`BadmintonGame → Weather → 1. Fetch Taoyuan (467050) Historical Data from CWA API`** / **`2A/2B. Import CODiS CSV`**：匯入桃園官方氣象站（新屋 `467050`／桃園 `C0C480`）歷史觀測資料至 `taoyuan_sunny_breezy.json` 與 `taoyuan_overcast_drizzle.json`（絕不捏造官方數值）。
4. **`BadmintonGame → 5. Run Gameplay Verification (Play Mode)`**：自動執行完整 Play Mode 驗證（包含真實場景整合、雨天非全黑檢查、物理、AI 對打、音訊與計分）。
