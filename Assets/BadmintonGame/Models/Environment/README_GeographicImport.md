# 第四階段：替換真實地理場景指南

目前 `BadmintonCourt.prefab` 已將 **場地視覺模型** 與 **遊戲物理/規則邊界** 完全分離：
- `VisualEnvironmentRoot`：暫時戶外草地、球場、線條與球網外觀。
- `RealGeographicEnvironmentRoot`：未來合法授權 Google Maps 地理資料 / GIS 3D 模型的預留容器。
- `LogicCollidersRoot`：獨立的地面與球網碰撞器（搭配 `CourtDimensions` 的數學邊界判定）。

## 替換步驟（不需修改任何遊戲邏輯）
1. 將合法授權的戶外場景模型匯入本資料夾 `Assets/BadmintonGame/Models/Environment/`。
2. 在場景中展開 `BadmintonCourt` → `RealGeographicEnvironmentRoot`，將真實地理場景拖入並對齊球場中心點 `(0, 0, 0)`、讓球網沿著 `X` 軸（`Z = 0`）。
3. 在 `BadmintonCourt` 的 `GeographicCourtAligner` 元件上：
   - 勾選 `Use Real Geographic Scene`（會自動關閉暫時外觀並顯示真實地理場景）。
   - 設定 `Court Forward Azimuth Degrees`（球場 `+Z` 方向在真實世界中的羅盤方位角，`0` = 正北、`90` = 正東），系統會自動將中央氣象署風向精準轉換成球場內的側風/順逆風！
