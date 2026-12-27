using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using BadmintonGame.Environment;

namespace BadmintonGame.Editor
{
    /// <summary>
    /// Interactive double-precision alignment tool for fine-tuning the existing CesiumGeoreference
    /// (Google Photorealistic 3D Tiles) to match the exact outdoor badminton court in
    /// 桃園市桃園區介壽公園 without ever moving the badminton gameplay world from (0, 0, 0).
    /// </summary>
    public class JieshouParkAlignmentWindow : EditorWindow
    {
        private float horizontalStepMeters = 0.5f;
        private float verticalStepMeters = 0.1f;
        private float rotationStepDegrees = 1.0f;

        private string latInput = "";
        private string lonInput = "";
        private string heightInput = "";
        private string headingInput = "";
        private bool inputsSynced;

        [MenuItem("BadmintonGame/7. Open Jieshou Park Court Alignment Tool", false, 7)]
        [MenuItem("Tools/BadmintonGame/7. Open Jieshou Park Court Alignment Tool", false, 7)]
        public static void ShowWindow()
        {
            JieshouParkAlignmentWindow win = GetWindow<JieshouParkAlignmentWindow>("介壽公園羽球場精準對齊工具");
            win.minSize = new Vector2(400f, 520f);
            win.Show();
        }

        private void OnEnable()
        {
            inputsSynced = false;
        }

        private void OnGUI()
        {
            JieshouParkCesiumAligner aligner = FindAnyObjectByType<JieshouParkCesiumAligner>();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("桃園市桃園區介壽公園 · 真實 3D 羽球場對齊控制", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "本工具僅微調 CesiumGeoreference（雙精度經緯度、高度與方位角），\n" +
                "羽球場中心、物理碰撞器、球網與角色邏輯一律鎖定在 Unity (0, 0, 0)，絕不破壞遊戲邏輯。",
                MessageType.Info);

            if (aligner == null)
            {
                EditorGUILayout.Space(8);
                EditorGUILayout.HelpBox("目前場景尚未整合 JieshouParkCesiumAligner。請先執行整合工具。", MessageType.Warning);
                if (GUILayout.Button("立即執行：整合桃園介壽公園真實場景（先自動備份）", GUILayout.Height(34)))
                {
                    JieshouParkSceneIntegrationEditor.IntegrateJieshouParkIntoCurrentScene();
                    inputsSynced = false;
                }
                return;
            }

            if (!inputsSynced)
            {
                SyncStringsFromAligner(aligner);
            }

            EditorGUILayout.Space(6);
            DrawDoublePrecisionSection(aligner);

            EditorGUILayout.Space(8);
            DrawNudgeControls(aligner);

            EditorGUILayout.Space(8);
            DrawVisualAndQualitySection(aligner);

            EditorGUILayout.Space(8);
            DrawVerificationAndSaveSection(aligner);
        }

        private void DrawDoublePrecisionSection(JieshouParkCesiumAligner aligner)
        {
            EditorGUILayout.LabelField("1. 雙精度 WGS84 定位參數（避免 Inspector float 精度誤差）", EditorStyles.boldLabel);

            latInput = EditorGUILayout.TextField("Latitude (緯度 double)", latInput);
            lonInput = EditorGUILayout.TextField("Longitude (經度 double)", lonInput);
            heightInput = EditorGUILayout.TextField("Ground Height (橢球高 m)", heightInput);
            headingInput = EditorGUILayout.TextField("Court +Z Azimuth (方位角°)", headingInput);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("套用雙精度數值"))
            {
                if (double.TryParse(latInput, out double lat) &&
                    double.TryParse(lonInput, out double lon) &&
                    double.TryParse(heightInput, out double h) &&
                    double.TryParse(headingInput, out double az))
                {
                    Undo.RecordObject(aligner, "Apply Double Precision Origin");
                    if (aligner.Georeference != null) Undo.RecordObject(aligner.Georeference, "Update Georeference");
                    aligner.SetDoublePrecisionOrigin(lat, lon, h, az);
                    MarkAlignerDirty(aligner);
                    SyncStringsFromAligner(aligner);
                }
                else
                {
                    EditorUtility.DisplayDialog("數值格式錯誤", "請輸入有效的雙精度浮點數。", "確定");
                }
            }
            if (GUILayout.Button("讀取目前 Georeference"))
            {
                aligner.CaptureFromCurrentGeoreference();
                SyncStringsFromAligner(aligner);
            }
            if (GUILayout.Button("自動採樣真實地面高度"))
            {
                aligner.SampleGroundHeightNow();
                EditorApplication.delayCall += () =>
                {
                    if (aligner != null)
                    {
                        SyncStringsFromAligner(aligner);
                        Repaint();
                    }
                };
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField("狀態：", aligner.LastAlignmentNote, EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawNudgeControls(JieshouParkCesiumAligner aligner)
        {
            EditorGUILayout.LabelField("2. 球場方向與位置即時微調（以球場座標系為基準）", EditorStyles.boldLabel);

            // Step selector
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("平面步距 (m):", GUILayout.Width(95));
            foreach (float step in new[] { 0.05f, 0.25f, 0.5f, 1.0f, 5.0f })
            {
                GUI.backgroundColor = Mathf.Approximately(horizontalStepMeters, step) ? new Color(0.35f, 0.78f, 0.52f) : Color.white;
                if (GUILayout.Button($"{step:0.##}m"))
                {
                    horizontalStepMeters = step;
                }
            }
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();

            // Directional pad
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button($"▲ 往前 (+Z) {horizontalStepMeters:0.##}m", GUILayout.Width(170), GUILayout.Height(28)))
            {
                ApplyNudge(aligner, 0, horizontalStepMeters, 0);
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button($"◀ 往左 (-X) {horizontalStepMeters:0.##}m", GUILayout.Height(28)))
            {
                ApplyNudge(aligner, -horizontalStepMeters, 0, 0);
            }
            if (GUILayout.Button($"▶ 往右 (+X) {horizontalStepMeters:0.##}m", GUILayout.Height(28)))
            {
                ApplyNudge(aligner, horizontalStepMeters, 0, 0);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button($"▼ 往後 (-Z) {horizontalStepMeters:0.##}m", GUILayout.Width(170), GUILayout.Height(28)))
            {
                ApplyNudge(aligner, 0, -horizontalStepMeters, 0);
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);

            // Vertical height step
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("高度步距 (m):", GUILayout.Width(95));
            foreach (float vStep in new[] { 0.02f, 0.1f, 0.5f, 2.0f })
            {
                GUI.backgroundColor = Mathf.Approximately(verticalStepMeters, vStep) ? new Color(0.35f, 0.78f, 0.52f) : Color.white;
                if (GUILayout.Button($"{vStep:0.##}m"))
                {
                    verticalStepMeters = vStep;
                }
            }
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button($"↑ 降低真實地面 / 抬高球場 (+{verticalStepMeters:0.##}m)", GUILayout.Height(26)))
            {
                ApplyNudge(aligner, 0, 0, verticalStepMeters);
            }
            if (GUILayout.Button($"↓ 抬高真實地面 / 降低球場 (-{verticalStepMeters:0.##}m)", GUILayout.Height(26)))
            {
                ApplyNudge(aligner, 0, 0, -verticalStepMeters);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);

            // Rotation step
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("旋轉步距 (°):", GUILayout.Width(95));
            foreach (float rStep in new[] { 0.25f, 1.0f, 5.0f, 15.0f })
            {
                GUI.backgroundColor = Mathf.Approximately(rotationStepDegrees, rStep) ? new Color(0.35f, 0.78f, 0.52f) : Color.white;
                if (GUILayout.Button($"{rStep:0.##}°"))
                {
                    rotationStepDegrees = rStep;
                }
            }
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button($"↺ 方位角 -{rotationStepDegrees:0.##}°", GUILayout.Height(26)))
            {
                Undo.RecordObject(aligner, "Rotate Court Heading");
                aligner.NudgeCourtHeadingDegrees(-rotationStepDegrees);
                MarkAlignerDirty(aligner);
                SyncStringsFromAligner(aligner);
            }
            if (GUILayout.Button($"↻ 方位角 +{rotationStepDegrees:0.##}°", GUILayout.Height(26)))
            {
                Undo.RecordObject(aligner, "Rotate Court Heading");
                aligner.NudgeCourtHeadingDegrees(rotationStepDegrees);
                MarkAlignerDirty(aligner);
                SyncStringsFromAligner(aligner);
            }
            EditorGUILayout.EndHorizontal();

            // Quick presets matching OpenStreetMap-measured Jieshou Park court grid axes (~354° / 84° / 174° / 264°)
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("公園軸線快選:", GUILayout.Width(95));
            foreach (var preset in new (string label, double az)[] { ("354° 北", 354.0), ("84° 東", 84.0), ("174° 南", 174.0), ("264° 西", 264.0) })
            {
                if (GUILayout.Button(preset.label))
                {
                    Undo.RecordObject(aligner, "Snap Court Grid Heading");
                    aligner.SetDoublePrecisionOrigin(aligner.OriginLatitude, aligner.OriginLongitude, aligner.OriginGroundHeightMeters, preset.az);
                    MarkAlignerDirty(aligner);
                    SyncStringsFromAligner(aligner);
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawVisualAndQualitySection(JieshouParkCesiumAligner aligner)
        {
            EditorGUILayout.LabelField("3. 球場融入與 Google 3D Tiles 清晰度設定", EditorStyles.boldLabel);

            CourtVisualBlendMode nextMode = (CourtVisualBlendMode)EditorGUILayout.EnumPopup("球場外觀模式", aligner.VisualBlendMode);
            if (nextMode != aligner.VisualBlendMode)
            {
                Undo.RecordObject(aligner, "Change Court Blend Mode");
                aligner.SetVisualBlendMode(nextMode);
                MarkAlignerDirty(aligner);
            }

            float sink = EditorGUILayout.Slider("防重疊下沉間隙 (m)", (float)aligner.GroundSinkClearanceMeters, 0.0f, 0.40f);
            if (Mathf.Abs(sink - (float)aligner.GroundSinkClearanceMeters) > 0.001f)
            {
                aligner.SetGroundSinkClearance(sink);
                MarkAlignerDirty(aligner);
            }

            float sse = EditorGUILayout.Slider("Google 3D Tiles 精細度 (SSE)", aligner.MaximumScreenSpaceError, 2.0f, 12.0f);
            if (Mathf.Abs(sse - aligner.MaximumScreenSpaceError) > 0.05f)
            {
                aligner.SetTilesetScreenSpaceError(sse);
                MarkAlignerDirty(aligner);
            }
            EditorGUILayout.LabelField("數值越低近距離越清晰（建議 3.0~6.0 兼顧畫質與 FPS）", EditorStyles.miniLabel);
        }

        private void DrawVerificationAndSaveSection(JieshouParkCesiumAligner aligner)
        {
            bool verified = EditorGUILayout.ToggleLeft("我已在 Scene/Game 視窗確認球場與介壽公園真實場地對齊", aligner.AlignmentVerifiedByUser);
            if (verified != aligner.AlignmentVerifiedByUser)
            {
                Undo.RecordObject(aligner, "Toggle Alignment Verified");
                aligner.SetAlignmentVerified(verified);
                MarkAlignerDirty(aligner);
            }

            EditorGUILayout.Space(4);
            if (GUILayout.Button("儲存目前場景設定 (Save Scene)", GUILayout.Height(30)))
            {
                Scene active = SceneManager.GetActiveScene();
                EditorSceneManager.MarkSceneDirty(active);
                EditorSceneManager.SaveScene(active);
                Debug.Log($"[JieshouParkAlignment] 已儲存對齊設定：Lat={aligner.OriginLatitude:F8}, Lon={aligner.OriginLongitude:F8}, H={aligner.OriginGroundHeightMeters:F2}m, Heading={aligner.CourtForwardAzimuthDegrees:F2}°");
            }
        }

        private void ApplyNudge(JieshouParkCesiumAligner aligner, double rightM, double forwardM, double upM)
        {
            Undo.RecordObject(aligner, "Nudge Jieshou Park Alignment");
            if (aligner.Georeference != null)
            {
                Undo.RecordObject(aligner.Georeference, "Nudge Georeference");
            }
            aligner.NudgeCourtPositionMeters(rightM, forwardM, upM);
            MarkAlignerDirty(aligner);
            SyncStringsFromAligner(aligner);
        }

        private void SyncStringsFromAligner(JieshouParkCesiumAligner aligner)
        {
            latInput = aligner.OriginLatitude.ToString("F8");
            lonInput = aligner.OriginLongitude.ToString("F8");
            heightInput = aligner.OriginGroundHeightMeters.ToString("F3");
            headingInput = aligner.CourtForwardAzimuthDegrees.ToString("F2");
            inputsSynced = true;
        }

        private static void MarkAlignerDirty(JieshouParkCesiumAligner aligner)
        {
            EditorUtility.SetDirty(aligner);
            if (aligner.Georeference != null) EditorUtility.SetDirty(aligner.Georeference);
            if (aligner.PrimaryTileset != null) EditorUtility.SetDirty(aligner.PrimaryTileset);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }
    }
}
