using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;
using BadmintonGame.Audio;
using BadmintonGame.Core;
using BadmintonGame.Physics;
using BadmintonGame.UI;
using BadmintonGame.Weather;

namespace BadmintonGame.Editor
{
    /// <summary>
    /// Non-destructive editor setup tool that:
    /// 1. Creates HDRP/Lit materials for Shuttlecock.obj and remaps its ModelImporter materials.
    /// 2. Updates Shuttlecock.prefab visuals (preserving Rigidbody, SphereCollider, and physics 100%).
    /// 3. Configures WAV AudioClip import settings and builds BadmintonAudioMixer.mixer with Master/BGM/Ambience/SFX groups.
    /// 4. Wires AudioManager into the existing OutdoorBadminton.unity scene without regenerating the scene.
    /// </summary>
    [InitializeOnLoad]
    public static class BadmintonAudioAndModelSetupEditor
    {
        private const string BaseFolder = "Assets/BadmintonGame";
        private const string MaterialsFolder = BaseFolder + "/Materials";
        private const string ModelsFolder = BaseFolder + "/Models";
        private const string PrefabsFolder = BaseFolder + "/Prefabs";
        private const string AudioFolder = BaseFolder + "/Audio";
        private const string ScenePath = BaseFolder + "/Scenes/OutdoorBadminton.unity";
        private const string ShuttleObjPath = ModelsFolder + "/Shuttlecock.obj";
        private const string ShuttlePrefabPath = PrefabsFolder + "/Shuttlecock.prefab";
        private const string AudioMixerPath = AudioFolder + "/BadmintonAudioMixer.mixer";

        private static readonly Vector3 RealisticLocalPosition = new Vector3(0f, 0f, 0.027f);
        private static readonly Vector3 RealisticLocalEuler = new Vector3(-90f, 0f, 0f);
        private const float RealisticTargetLengthMeters = 0.185f;

        private struct ShuttleMatSpec
        {
            public string SlotName;
            public string AssetFileName;
            public Color BaseColor;
            public float Smoothness;
            public bool DoubleSided;
        }

        private static readonly ShuttleMatSpec[] ShuttleMaterialSpecs =
        {
            new ShuttleMatSpec
            {
                SlotName = "Cork",
                AssetFileName = "Mat_ShuttleModel_Cork.mat",
                BaseColor = new Color(0.94f, 0.91f, 0.83f, 1f),
                Smoothness = 0.34f,
                DoubleSided = false
            },
            new ShuttleMatSpec
            {
                SlotName = "Band",
                AssetFileName = "Mat_ShuttleModel_Band.mat",
                BaseColor = new Color(0.11f, 0.17f, 0.13f, 1f),
                Smoothness = 0.42f,
                DoubleSided = false
            },
            new ShuttleMatSpec
            {
                SlotName = "Shaft",
                AssetFileName = "Mat_ShuttleModel_Shaft.mat",
                BaseColor = new Color(0.90f, 0.87f, 0.78f, 1f),
                Smoothness = 0.32f,
                DoubleSided = false
            },
            new ShuttleMatSpec
            {
                SlotName = "Feather",
                AssetFileName = "Mat_ShuttleModel_Feather.mat",
                BaseColor = new Color(0.98f, 0.97f, 0.94f, 1f),
                Smoothness = 0.18f,
                DoubleSided = true
            },
            new ShuttleMatSpec
            {
                SlotName = "Barb",
                AssetFileName = "Mat_ShuttleModel_Barb.mat",
                BaseColor = new Color(0.91f, 0.89f, 0.84f, 1f),
                Smoothness = 0.18f,
                DoubleSided = true
            },
            new ShuttleMatSpec
            {
                SlotName = "Thread",
                AssetFileName = "Mat_ShuttleModel_Thread.mat",
                BaseColor = new Color(0.84f, 0.82f, 0.74f, 1f),
                Smoothness = 0.22f,
                DoubleSided = false
            }
        };

        static BadmintonAudioAndModelSetupEditor()
        {
            EditorApplication.delayCall += AutoApplyIfPending;
        }

        private static void AutoApplyIfPending()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            {
                return;
            }

            bool needsMaterials = !File.Exists(Path.Combine(MaterialsFolder, "Mat_ShuttleModel_Feather.mat"));
            bool needsMixer = !File.Exists(AudioMixerPath);
            bool needsSceneAudio = false;

            Scene active = SceneManager.GetActiveScene();
            if (active.IsValid() && active.path == ScenePath && !active.isDirty)
            {
                needsSceneAudio = UnityEngine.Object.FindAnyObjectByType<AudioManager>() == null;
            }

            if (needsMaterials || needsMixer || needsSceneAudio)
            {
                ApplyAllNonDestructively(saveSceneOnlyIfClean: true);
            }
        }

        [MenuItem("BadmintonGame/6. Apply Shuttlecock Model & Audio System", false, 6)]
        [MenuItem("Tools/BadmintonGame/6. Apply Shuttlecock Model & Audio System", false, 6)]
        public static void ApplyFromMenu()
        {
            ApplyAllNonDestructively(saveSceneOnlyIfClean: false);
        }

        public static void ApplyAllNonDestructively(bool saveSceneOnlyIfClean = false)
        {
            AssetDatabase.Refresh();

            // 1. Create HDRP/Lit materials and remap Shuttlecock.obj
            Dictionary<string, Material> shuttleMats = CreateOrUpdateShuttleHdrpMaterials();
            RemapShuttleModelImporter(shuttleMats);

            // 2. Non-destructively update Shuttlecock.prefab visual model (preserve physics)
            UpdateShuttlecockPrefabVisual(shuttleMats);

            // 3. Configure WAV import settings and create/verify BadmintonAudioMixer.mixer
            ConfigureAudioClipImporters();
            AudioMixer mixer = CreateOrUpdateAudioMixer();

            // 4. Non-destructively wire AudioManager into OutdoorBadminton.unity
            WireAudioManagerIntoExistingScene(mixer, saveSceneOnlyIfClean);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[BadmintonAudioAndModelSetup] 已完成仿真羽球 HDRP 模型替換與音訊系統（AudioMixer / AudioManager / 14 份 WAV 音檔）無破壞整合！");
        }

        private static Dictionary<string, Material> CreateOrUpdateShuttleHdrpMaterials()
        {
            if (!Directory.Exists(MaterialsFolder))
            {
                Directory.CreateDirectory(MaterialsFolder);
            }

            Shader hdrpLit = Shader.Find("HDRP/Lit");
            if (hdrpLit == null)
            {
                Debug.LogError("[BadmintonAudioAndModelSetup] 找不到 HDRP/Lit Shader！");
            }

            var result = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

            foreach (ShuttleMatSpec spec in ShuttleMaterialSpecs)
            {
                string matPath = $"{MaterialsFolder}/{spec.AssetFileName}";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(hdrpLit != null ? hdrpLit : Shader.Find("Standard"));
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                else if (hdrpLit != null && mat.shader != hdrpLit)
                {
                    mat.shader = hdrpLit;
                }

                ConfigureHdrpOpaqueMaterial(mat, spec.BaseColor, spec.Smoothness, spec.DoubleSided);
                EditorUtility.SetDirty(mat);
                result[spec.SlotName] = mat;
            }

            AssetDatabase.SaveAssets();
            return result;
        }

        private static void ConfigureHdrpOpaqueMaterial(Material mat, Color color, float smoothness, bool doubleSided)
        {
            color.a = 1f;
            if (mat.HasProperty("_SurfaceType")) mat.SetFloat("_SurfaceType", 0f); // Opaque
            if (mat.HasProperty("_AlphaCutoffEnable")) mat.SetFloat("_AlphaCutoffEnable", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_EmissiveColor")) mat.SetColor("_EmissiveColor", Color.black);

            if (doubleSided)
            {
                if (mat.HasProperty("_DoubleSidedEnable")) mat.SetFloat("_DoubleSidedEnable", 1f);
                if (mat.HasProperty("_DoubleSidedNormalMode")) mat.SetFloat("_DoubleSidedNormalMode", 1f);
                if (mat.HasProperty("_CullMode")) mat.SetFloat("_CullMode", 0f);
                if (mat.HasProperty("_CullModeForward")) mat.SetFloat("_CullModeForward", 0f);
                if (mat.HasProperty("_OpaqueCullMode")) mat.SetFloat("_OpaqueCullMode", 0f);
                mat.EnableKeyword("_DOUBLESIDED_ON");
            }
            else
            {
                if (mat.HasProperty("_DoubleSidedEnable")) mat.SetFloat("_DoubleSidedEnable", 0f);
                if (mat.HasProperty("_CullMode")) mat.SetFloat("_CullMode", 2f);
                if (mat.HasProperty("_CullModeForward")) mat.SetFloat("_CullModeForward", 2f);
                if (mat.HasProperty("_OpaqueCullMode")) mat.SetFloat("_OpaqueCullMode", 2f);
                mat.DisableKeyword("_DOUBLESIDED_ON");
            }

            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 2225;
        }

        private static void RemapShuttleModelImporter(Dictionary<string, Material> shuttleMats)
        {
            ModelImporter importer = AssetImporter.GetAtPath(ShuttleObjPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[BadmintonAudioAndModelSetup] 找不到 {ShuttleObjPath} 的 ModelImporter。");
                return;
            }

            bool dirty = false;
            if (importer.addCollider)
            {
                importer.addCollider = false;
                dirty = true;
            }
            if (importer.materialImportMode != ModelImporterMaterialImportMode.ImportViaMaterialDescription)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                dirty = true;
            }

            var existingRemaps = importer.GetExternalObjectMap();
            foreach (var kv in shuttleMats)
            {
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key);
                if (!existingRemaps.TryGetValue(id, out UnityEngine.Object cur) || cur != kv.Value)
                {
                    importer.AddRemap(id, kv.Value);
                    dirty = true;
                }
            }

            if (dirty)
            {
                importer.SaveAndReimport();
            }
        }

        private static void UpdateShuttlecockPrefabVisual(Dictionary<string, Material> shuttleMats)
        {
            GameObject shuttleModelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ShuttleObjPath);
            if (shuttleModelAsset == null)
            {
                Debug.LogError($"[BadmintonAudioAndModelSetup] 無法載入羽球模型：{ShuttleObjPath}");
                return;
            }

            if (!File.Exists(ShuttlePrefabPath))
            {
                Debug.LogError($"[BadmintonAudioAndModelSetup] 找不到既有 Prefab：{ShuttlePrefabPath}");
                return;
            }

            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(ShuttlePrefabPath);
            try
            {
                ShuttlecockPhysics physics = prefabRoot.GetComponent<ShuttlecockPhysics>();
                ShuttlecockVisualSwapper swapper = prefabRoot.GetComponent<ShuttlecockVisualSwapper>();
                if (swapper == null)
                {
                    swapper = prefabRoot.AddComponent<ShuttlecockVisualSwapper>();
                }

                Transform visualRoot = physics != null && physics.VisualRoot != null
                    ? physics.VisualRoot
                    : prefabRoot.transform.Find("VisualRoot");

                if (visualRoot == null)
                {
                    Debug.LogError("[BadmintonAudioAndModelSetup] Shuttlecock.prefab 缺少 VisualRoot！");
                    return;
                }

                // Disable temporary placeholder visual (kept safely for reference/revert)
                Transform placeholder = visualRoot.Find("PlaceholderShuttleVisual");
                if (placeholder != null)
                {
                    placeholder.gameObject.SetActive(false);
                }

                // Remove any previous realistic visual instance to avoid duplicates
                for (int i = visualRoot.childCount - 1; i >= 0; i--)
                {
                    Transform child = visualRoot.GetChild(i);
                    if (child.name == ShuttlecockVisualSwapper.RealisticVisualObjectName || child.name == "ScannedShuttleVisual")
                    {
                        UnityEngine.Object.DestroyImmediate(child.gameObject);
                    }
                }

                // Instantiate Shuttlecock.obj cleanly as a visual child under VisualRoot
                GameObject realisticInstance = (GameObject)PrefabUtility.InstantiatePrefab(shuttleModelAsset, visualRoot);
                realisticInstance.name = ShuttlecockVisualSwapper.RealisticVisualObjectName;

                // Strip any stray colliders or rigidbodies from visual hierarchy
                foreach (Collider col in realisticInstance.GetComponentsInChildren<Collider>(true))
                {
                    if (!PrefabUtility.IsPartOfPrefabInstance(col))
                    {
                        UnityEngine.Object.DestroyImmediate(col);
                    }
                    else
                    {
                        col.enabled = false;
                    }
                }
                foreach (Rigidbody rb in realisticInstance.GetComponentsInChildren<Rigidbody>(true))
                {
                    if (!PrefabUtility.IsPartOfPrefabInstance(rb))
                    {
                        UnityEngine.Object.DestroyImmediate(rb);
                    }
                }

                // Build material override array
                var mappings = new ShuttlecockVisualSwapper.MaterialSlotMapping[ShuttleMaterialSpecs.Length];
                for (int i = 0; i < ShuttleMaterialSpecs.Length; i++)
                {
                    string slot = ShuttleMaterialSpecs[i].SlotName;
                    mappings[i] = new ShuttlecockVisualSwapper.MaterialSlotMapping
                    {
                        slotName = slot,
                        hdrpMaterial = shuttleMats[slot]
                    };
                }

                swapper.ConfigureModelSettings(
                    shuttleModelAsset,
                    RealisticLocalPosition,
                    RealisticLocalEuler,
                    normalizeScale: true,
                    targetLengthMeters: RealisticTargetLengthMeters,
                    materialOverrides: mappings,
                    existingChildInstance: realisticInstance);

                // Apply exact transform, scale normalization, and HDRP materials into the prefab
                swapper.EnsureRealisticVisualActive();

                EditorUtility.SetDirty(swapper);
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, ShuttlePrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static void ConfigureAudioClipImporters()
        {
            ConfigureFolderAudio(AudioFolder + "/BGM", isLoopingStream: true);
            ConfigureFolderAudio(AudioFolder + "/Ambience", isLoopingStream: true);
            ConfigureFolderAudio(AudioFolder + "/SFX", isLoopingStream: false);
        }

        private static void ConfigureFolderAudio(string folderPath, bool isLoopingStream)
        {
            if (!Directory.Exists(folderPath)) return;

            foreach (string file in Directory.GetFiles(folderPath, "*.wav"))
            {
                string assetPath = file.Replace("\\", "/");
                AudioImporter importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
                if (importer == null) continue;

                AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                bool changed = false;

                AudioClipLoadType desiredLoad = isLoopingStream
                    ? AudioClipLoadType.CompressedInMemory // Gapless looping in Unity
                    : AudioClipLoadType.DecompressOnLoad;  // Zero-latency instant SFX playback

                AudioCompressionFormat desiredFormat = isLoopingStream
                    ? AudioCompressionFormat.Vorbis
                    : AudioCompressionFormat.PCM;

                if (settings.loadType != desiredLoad)
                {
                    settings.loadType = desiredLoad;
                    changed = true;
                }
                if (settings.compressionFormat != desiredFormat)
                {
                    settings.compressionFormat = desiredFormat;
                    changed = true;
                }
                if (isLoopingStream && Math.Abs(settings.quality - 0.80f) > 0.02f)
                {
                    settings.quality = 0.80f;
                    changed = true;
                }
                if (!settings.preloadAudioData)
                {
                    settings.preloadAudioData = true;
                    changed = true;
                }

                if (changed)
                {
                    importer.defaultSampleSettings = settings;
                    importer.SaveAndReimport();
                }
            }
        }

        private static AudioMixer CreateOrUpdateAudioMixer()
        {
            if (!Directory.Exists(AudioFolder))
            {
                Directory.CreateDirectory(AudioFolder);
            }

            Assembly editorAsm = typeof(AudioImporter).Assembly;
            Type controllerType = editorAsm.GetType("UnityEditor.Audio.AudioMixerController");
            Type groupType = editorAsm.GetType("UnityEditor.Audio.AudioMixerGroupController");
            Type exposedParamType = editorAsm.GetType("UnityEditor.Audio.ExposedAudioParameter");

            if (controllerType == null || groupType == null || exposedParamType == null)
            {
                Debug.LogWarning("[BadmintonAudioAndModelSetup] 無法透過反射取得 UnityEditor.Audio.AudioMixerController，略過自動建立 AudioMixer。");
                return AssetDatabase.LoadAssetAtPath<AudioMixer>(AudioMixerPath);
            }

            UnityEngine.Object mixerObj = AssetDatabase.LoadAssetAtPath(AudioMixerPath, controllerType);
            if (mixerObj == null)
            {
                MethodInfo createMethod = controllerType.GetMethod(
                    "CreateMixerControllerAtPath",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (createMethod != null)
                {
                    mixerObj = createMethod.Invoke(null, new object[] { AudioMixerPath }) as UnityEngine.Object;
                }
            }

            if (mixerObj == null)
            {
                Debug.LogError("[BadmintonAudioAndModelSetup] 無法建立 BadmintonAudioMixer.mixer！");
                return null;
            }

            PropertyInfo masterProp = controllerType.GetProperty("masterGroup", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo getAllGroupsMethod = controllerType.GetMethod("GetAllAudioGroupsSlow", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            PropertyInfo exposedProp = controllerType.GetProperty("exposedParameters", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            MethodInfo createGroupMethod = controllerType.GetMethod("CreateNewGroup", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo addChildMethod = controllerType.GetMethod("AddChildToParent", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo addToViewMethod = controllerType.GetMethod("AddGroupToCurrentView", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo getGuidForVolMethod = groupType.GetMethod("GetGUIDForVolume", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            object masterGroup = masterProp?.GetValue(mixerObj);
            if (masterGroup == null)
            {
                return mixerObj as AudioMixer;
            }

            object FindOrCreateChildGroup(string groupName)
            {
                Array existing = getAllGroupsMethod?.Invoke(mixerObj, null) as Array;
                if (existing != null)
                {
                    foreach (object g in existing)
                    {
                        if (g is UnityEngine.Object uo && string.Equals(uo.name, groupName, StringComparison.OrdinalIgnoreCase))
                        {
                            return g;
                        }
                    }
                }

                if (createGroupMethod == null || addChildMethod == null) return null;
                object newGroup = createGroupMethod.Invoke(mixerObj, new object[] { groupName, false });
                if (newGroup != null)
                {
                    addChildMethod.Invoke(mixerObj, new object[] { newGroup, masterGroup });
                    try
                    {
                        addToViewMethod?.Invoke(mixerObj, new object[] { newGroup });
                    }
                    catch
                    {
                        // Unity 6.6 may throw IndexOutOfRangeException when no AudioMixer view window is open; group is still properly created.
                    }
                }
                return newGroup;
            }

            object bgmGroup = FindOrCreateChildGroup("BGM");
            object ambGroup = FindOrCreateChildGroup("Ambience");
            object sfxGroup = FindOrCreateChildGroup("SFX");

            // Expose MasterVolume, BGMVolume, AmbienceVolume, SFXVolume
            if (exposedProp != null && getGuidForVolMethod != null)
            {
                var desiredParams = new List<(string paramName, object group)>
                {
                    ("MasterVolume", masterGroup),
                    ("BGMVolume", bgmGroup),
                    ("AmbienceVolume", ambGroup),
                    ("SFXVolume", sfxGroup)
                };

                FieldInfo guidField = exposedParamType.GetField("guid", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                FieldInfo nameField = exposedParamType.GetField("name", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                if (guidField != null && nameField != null)
                {
                    Array paramArray = Array.CreateInstance(exposedParamType, desiredParams.Count);
                    int validCount = 0;

                    foreach (var item in desiredParams)
                    {
                        if (item.group == null) continue;
                        object volGuid = getGuidForVolMethod.Invoke(item.group, null);
                        object entry = Activator.CreateInstance(exposedParamType);
                        guidField.SetValue(entry, volGuid);
                        nameField.SetValue(entry, item.paramName);
                        paramArray.SetValue(entry, validCount++);
                    }

                    if (validCount == desiredParams.Count)
                    {
                        exposedProp.SetValue(mixerObj, paramArray);
                    }
                }
            }

            EditorUtility.SetDirty(mixerObj);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<AudioMixer>(AudioMixerPath);
        }

        private static void WireAudioManagerIntoExistingScene(AudioMixer mixer, bool saveSceneOnlyIfClean)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            bool openedTarget = false;

            if (!activeScene.IsValid() || activeScene.path != ScenePath)
            {
                if (saveSceneOnlyIfClean && activeScene.isDirty)
                {
                    Debug.LogWarning("[BadmintonAudioAndModelSetup] 目前場景有未儲存變更，請手動執行 BadmintonGame/6. Apply Shuttlecock Model & Audio System 以寫入 OutdoorBadminton.unity。");
                    return;
                }
                activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                openedTarget = true;
            }
            else if (saveSceneOnlyIfClean && activeScene.isDirty)
            {
                return;
            }

            GameObject worldRoot = GameObject.Find("BadmintonWorld");
            AudioManager audioMgr = UnityEngine.Object.FindAnyObjectByType<AudioManager>();
            if (audioMgr == null)
            {
                GameObject audioGo = new GameObject("AudioManager");
                if (worldRoot != null)
                {
                    audioGo.transform.SetParent(worldRoot.transform, false);
                }
                audioMgr = audioGo.AddComponent<AudioManager>();
            }

            BadmintonGameManager gm = UnityEngine.Object.FindAnyObjectByType<BadmintonGameManager>();
            WeatherManager wm = UnityEngine.Object.FindAnyObjectByType<WeatherManager>();
            ShuttlecockPhysics shuttle = UnityEngine.Object.FindAnyObjectByType<ShuttlecockPhysics>();

            AudioMixerGroup bgmGroup = FindMixerGroup(mixer, "BGM");
            AudioMixerGroup ambGroup = FindMixerGroup(mixer, "Ambience");
            AudioMixerGroup sfxGroup = FindMixerGroup(mixer, "SFX");

            audioMgr.ConfigureReferences(gm, wm, shuttle, mixer, bgmGroup, ambGroup, sfxGroup);
            audioMgr.ConfigureClips(
                sunnyBgm: LoadClip(AudioFolder + "/BGM/bgm_sunny_breezy.wav"),
                drizzleBgm: LoadClip(AudioFolder + "/BGM/bgm_overcast_drizzle.wav"),
                sunnyAmb: LoadClip(AudioFolder + "/Ambience/amb_sunny_birds_breeze.wav"),
                drizzleAmb: LoadClip(AudioFolder + "/Ambience/amb_drizzle_rain_wind.wav"),
                serve: LoadClip(AudioFolder + "/SFX/sfx_serve.wav"),
                normalHit: LoadClip(AudioFolder + "/SFX/sfx_hit_normal.wav"),
                smashHit: LoadClip(AudioFolder + "/SFX/sfx_hit_smash.wav"),
                shuttleLand: LoadClip(AudioFolder + "/SFX/sfx_shuttle_land.wav"),
                shuttleNet: LoadClip(AudioFolder + "/SFX/sfx_shuttle_net.wav"),
                playerScore: LoadClip(AudioFolder + "/SFX/sfx_score_player.wav"),
                aiScore: LoadClip(AudioFolder + "/SFX/sfx_score_ai.wav"),
                matchWin: LoadClip(AudioFolder + "/SFX/sfx_match_win.wav"),
                matchLose: LoadClip(AudioFolder + "/SFX/sfx_match_lose.wav"),
                uiClick: LoadClip(AudioFolder + "/SFX/sfx_ui_click.wav")
            );
            EditorUtility.SetDirty(audioMgr);

            // Also wire AudioManager reference onto existing BadmintonHUD without rebuilding HUD
            BadmintonHUD hud = UnityEngine.Object.FindAnyObjectByType<BadmintonHUD>();
            if (hud != null)
            {
                SerializedObject hudSo = new SerializedObject(hud);
                SerializedProperty audioProp = hudSo.FindProperty("audioManager");
                if (audioProp != null)
                {
                    audioProp.objectReferenceValue = audioMgr;
                    hudSo.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(hud);
                }
            }

            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene, ScenePath);

            if (openedTarget)
            {
                Debug.Log("[BadmintonAudioAndModelSetup] 已更新並儲存 OutdoorBadminton.unity（保留原有場景物件、光照、角色與氣象設定）。");
            }
        }

        private static AudioMixerGroup FindMixerGroup(AudioMixer mixer, string groupName)
        {
            if (mixer == null) return null;
            AudioMixerGroup[] matches = mixer.FindMatchingGroups(groupName);
            return matches != null && matches.Length > 0 ? matches[0] : null;
        }

        private static AudioClip LoadClip(string path)
        {
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null)
            {
                Debug.LogWarning($"[BadmintonAudioAndModelSetup] 找不到音訊檔：{path}");
            }
            return clip;
        }
    }
}
