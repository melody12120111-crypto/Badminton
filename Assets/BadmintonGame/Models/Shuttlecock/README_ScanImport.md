# 第三階段：替換 3D 掃描羽球模型指南

目前 `Shuttlecock.prefab` 已將 **物理/碰撞** 與 **外觀模型** 完全分離：
- 根物件 `Shuttlecock`：`Rigidbody` + `SphereCollider` + `ShuttlecockPhysics` + `ShuttlecockVisualSwapper`
- 子物件 `VisualRoot`：
  - `PlaceholderShuttleVisual`（暫時羽球外觀）
  - `FlightTrail`（飛行尾跡）

## 替換步驟（不需修改任何遊戲邏輯）
1. 將 3D 掃描工具產出的羽球模型（`.fbx` / `.glb` / `.obj`）匯入本資料夾 `Assets/BadmintonGame/Models/Shuttlecock/`。
2. 開啟 `Assets/BadmintonGame/Prefabs/Shuttlecock.prefab`（或在場景中選取 `Shuttlecock` 物件）。
3. 在 `ShuttlecockVisualSwapper` 元件的 **Scanned Model Prefab** 欄位放入你的掃描模型。
4. 若掃描模型的軟木塞頭不是朝向 `+Z`，請調整 `Local Euler Offset`（例如 X 軸 `90` 或 `180` 度）使其球頭朝向 `+Z`。
5. `Auto Normalize Scale` 會自動將模型縮放為標準羽球長度（約 `0.085m`），並自動隱藏 `PlaceholderShuttleVisual` 及移除掃描模型上多餘的 Collider。
