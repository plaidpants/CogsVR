using System;
using System.IO;
using System.Text;
using CogVR.CogsData;
using CogVR.Simulation;
using CogVR.VR;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace CogVR.Editor
{
    /// <summary>
    /// Editor window to import the user's local Cogs Steam installation
    /// and configure the Quest-ready XR Origin, URP materials, and VR HUD scene.
    /// </summary>
    public class CogsImporterWindow : EditorWindow
    {
        private string _cogsInstallPath = @"C:\Program Files (x86)\Steam\steamapps\common\Cogs";
        private string _statusMessage = "Ready. Point to your local Cogs installation folder.";

        [MenuItem("Tools/Cogs VR/Import Original Game Files")]
        public static void ShowWindow()
        {
            GetWindow<CogsImporterWindow>("Cogs VR Importer");
        }

        [MenuItem("Tools/Cogs VR/Create Starter Scene")]
        public static void CreateStarterScene()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("CogVR", "Please exit Play Mode before rebuilding the scene.", "OK");
                return;
            }

            var (wood, iron, gold, pipe, steamMat) = EnsureURPAndMaterials();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Single key light from top-left-front with soft shadows
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.97f, 0.92f);
            light.intensity = 1.25f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.70f;
            light.shadowBias = 0.002f;
            light.shadowNormalBias = 0.01f;
            lightGo.transform.rotation = Quaternion.Euler(40f, 25f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.22f, 0.19f, 0.16f);
            RenderSettings.reflectionIntensity = 0.25f;

            // XR Interaction Manager
            var xrimGo = new GameObject("XR Interaction Manager");
            xrimGo.AddComponent<XRInteractionManager>();

            // XR Origin + Head Tracking + Left/Right Controllers
            var xrOriginGo = new GameObject("XR Origin (VR)");
            var xrOrigin = xrOriginGo.AddComponent<XROrigin>();
            xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

            var camOffsetGo = new GameObject("Camera Offset");
            camOffsetGo.transform.SetParent(xrOriginGo.transform, false);
            camOffsetGo.transform.localPosition = new Vector3(0f, 1.25f, 0f);
            xrOrigin.CameraFloorOffsetObject = camOffsetGo;

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.SetParent(camOffsetGo.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 100f;
            cam.clearFlags = CameraClearFlags.Skybox;
            camGo.AddComponent<AudioListener>();

            var tpd = camGo.AddComponent<TrackedPoseDriver>();
            tpd.positionInput = new InputActionProperty(new InputAction("HMD Pos", InputActionType.Value, "<XRHMD>/centerEyePosition"));
            tpd.rotationInput = new InputActionProperty(new InputAction("HMD Rot", InputActionType.Value, "<XRHMD>/centerEyeRotation"));
            xrOrigin.Camera = cam;

            CreateControllerHand("LeftHand Controller", "LeftHand", camOffsetGo.transform, iron);
            CreateControllerHand("RightHand Controller", "RightHand", camOffsetGo.transform, iron);

            // EventSystem for World-Space UI (supports both Quest XR rays and PC mouse clicks)
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            var uiMod = esGo.AddComponent<XRUIInputModule>();
            uiMod.enableMouseInput = true;

            // Asset Library with real URP materials
            var libGo = new GameObject("CogsAssetLibrary");
            var lib = libGo.AddComponent<CogsAssetLibrary>();
            var soLib = new SerializedObject(lib);
            soLib.FindProperty("woodMaterial").objectReferenceValue = wood;
            soLib.FindProperty("ironMaterial").objectReferenceValue = iron;
            soLib.FindProperty("goldMaterial").objectReferenceValue = gold;
            soLib.FindProperty("pipeMaterial").objectReferenceValue = pipe;
            soLib.FindProperty("steamParticleMaterial").objectReferenceValue = steamMat;
            soLib.ApplyModifiedProperties();

            // Puzzle Board placed right in front of the player at chest/eye height
            var boardGo = new GameObject("PuzzleBoard");
            boardGo.transform.position = new Vector3(0f, 1.20f, 0.58f);
            var board = boardGo.AddComponent<PuzzleBoard>();
            var boxManip = boardGo.AddComponent<PuzzleBoxManipulator>();

            // Game Manager + World-Space VR HUD + PC Editor Controls
            var gmGo = new GameObject("CogVRGameManager");
            var gm = gmGo.AddComponent<CogVRGameManager>();
            var pcInput = gmGo.AddComponent<PCDebugInput>();
            var soPc = new SerializedObject(pcInput);
            soPc.FindProperty("puzzleBoard").objectReferenceValue = board;
            soPc.FindProperty("gameManager").objectReferenceValue = gm;
            soPc.ApplyModifiedProperties();
            CreateVRHud(gm, lib, board, boxManip);

            Directory.CreateDirectory("Assets/Scenes");
            string scenePath = "Assets/Scenes/CogVRMain.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
            Debug.Log("[CogVR] Rebuilt CogVRMain.unity with XR Origin head tracking, Quest controllers, URP materials, and VR HUD.");
        }

        private static void CreateControllerHand(string name, string handTag, Transform parent, Material mat)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            go.transform.SetParent(parent, false);

            var ctrl = go.AddComponent<ActionBasedController>();
            ctrl.positionAction = new InputActionProperty(new InputAction($"{handTag}Pos", InputActionType.Value, $"<XRController>{{{handTag}}}/devicePosition"));
            ctrl.rotationAction = new InputActionProperty(new InputAction($"{handTag}Rot", InputActionType.Value, $"<XRController>{{{handTag}}}/deviceRotation"));
            ctrl.selectAction = new InputActionProperty(new InputAction($"{handTag}Sel", InputActionType.Button, $"<XRController>{{{handTag}}}/triggerPressed"));
            ctrl.activateAction = new InputActionProperty(new InputAction($"{handTag}Act", InputActionType.Button, $"<XRController>{{{handTag}}}/gripPressed"));
            ctrl.uiPressAction = new InputActionProperty(new InputAction($"{handTag}UI", InputActionType.Button, $"<XRController>{{{handTag}}}/triggerPressed"));

            var ray = go.AddComponent<XRRayInteractor>();
            ray.maxRaycastDistance = 5f;
            var lr = go.AddComponent<LineRenderer>();
            lr.startWidth = 0.005f;
            lr.endWidth = 0.002f;
            lr.sharedMaterial = mat;
            var vis = go.AddComponent<XRInteractorLineVisual>();
            vis.lineWidth = 0.004f;

            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "HandMarker";
            marker.transform.SetParent(go.transform, false);
            marker.transform.localScale = Vector3.one * 0.035f;
            DestroyImmediate(marker.GetComponent<Collider>());
            marker.GetComponent<MeshRenderer>().sharedMaterial = mat;

            go.SetActive(true);
        }

        private static void CreateVRHud(CogVRGameManager gm, CogsAssetLibrary lib, PuzzleBoard board, PuzzleBoxManipulator boxManip)
        {
            var canvasGo = new GameObject("VR_HUD_Canvas");
            canvasGo.transform.position = new Vector3(-0.92f, 1.24f, 0.55f);
            canvasGo.transform.rotation = Quaternion.Euler(0f, -20f, 0f);
            canvasGo.transform.localScale = Vector3.one * 0.001f;

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = Camera.main;
            var rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(420f, 300f);
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();
            canvasGo.AddComponent<TrackedDeviceGraphicRaycaster>();

            var panel = new GameObject("Panel");
            panel.transform.SetParent(canvasGo.transform, false);
            var pImg = panel.AddComponent<Image>();
            pImg.color = new Color(0.12f, 0.10f, 0.09f, 0.9f);
            var pRt = panel.GetComponent<RectTransform>();
            pRt.anchorMin = Vector2.zero;
            pRt.anchorMax = Vector2.one;
            pRt.offsetMin = Vector2.zero;
            pRt.offsetMax = Vector2.zero;

            var titleTmp = CreateHudText(panel.transform, "Title", new Vector2(0, 122), new Vector2(380, 32), 21, "Cogs VR");
            var movesTmp = CreateHudText(panel.transform, "Moves", new Vector2(0, 92), new Vector2(380, 24), 16, "Moves: 0   |   Time: 00:00");
            var targetTmp = CreateHudText(panel.transform, "Targets", new Vector2(0, 68), new Vector2(380, 22), 13, "Gold Target: --");
            targetTmp.color = new Color(0.95f, 0.78f, 0.30f);
            var statusTmp = CreateHudText(panel.transform, "Status", new Vector2(0, -4), new Vector2(374, 88), 13, "Point & trigger to slide tiles.");
            statusTmp.alignment = TextAlignmentOptions.Top;
            statusTmp.enableWordWrapping = true;

            var clockHud = canvasGo.AddComponent<SteampunkClockHud>();
            var soClock = new SerializedObject(clockHud);
            soClock.FindProperty("targetText").objectReferenceValue = targetTmp;
            soClock.ApplyModifiedProperties();

            CreateHudButton(panel.transform, "PrevBtn", new Vector2(-144, -112), "Prev", gm.PreviousLevel, 86f);
            CreateHudButton(panel.transform, "ResetBtn", new Vector2(-48, -112), "Reset", gm.RestartLevel, 86f);
            CreateHudButton(panel.transform, "SolveBtn", new Vector2(48, -112), "Solve", gm.SolvePuzzle, 86f);
            CreateHudButton(panel.transform, "NextBtn", new Vector2(144, -112), "Next", gm.NextLevel, 86f);

            var soGm = new SerializedObject(gm);
            soGm.FindProperty("assetLibrary").objectReferenceValue = lib;
            soGm.FindProperty("puzzleBoard").objectReferenceValue = board;
            soGm.FindProperty("boxManipulator").objectReferenceValue = boxManip;
            soGm.FindProperty("titleText").objectReferenceValue = titleTmp;
            soGm.FindProperty("movesText").objectReferenceValue = movesTmp;
            soGm.FindProperty("statusText").objectReferenceValue = statusTmp;
            soGm.FindProperty("clockHud").objectReferenceValue = clockHud;
            soGm.ApplyModifiedProperties();
        }

        private static TMP_Text CreateHudText(Transform parent, string name, Vector2 pos, Vector2 size, float fontSize, string text)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return tmp;
        }

        private static void CreateHudButton(Transform parent, string name, Vector2 pos, string label, UnityEngine.Events.UnityAction onClick, float width = 105f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.55f, 0.38f, 0.18f, 1f);
            var btn = go.AddComponent<Button>();
            UnityEditor.Events.UnityEventTools.AddPersistentListener(btn.onClick, onClick);
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(width, 44f);
            CreateHudText(go.transform, "Label", Vector2.zero, new Vector2(100, 40), 20, label);
        }

        private static (Material wood, Material iron, Material gold, Material pipe, Material steamMat) EnsureURPAndMaterials()
        {
            Directory.CreateDirectory("Assets/Settings");
            Directory.CreateDirectory("Assets/Materials");

            string urpPath = "Assets/Settings/CogVR_URP.asset";
            string rendererPath = "Assets/Settings/CogVR_Renderer.asset";
            var urp = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset
                      ?? AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(urpPath);

            if (urp == null || urp.scriptableRenderer == null)
            {
                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
                if (rendererData == null)
                {
                    rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                    AssetDatabase.CreateAsset(rendererData, rendererPath);
                }

                if (urp != null)
                    AssetDatabase.DeleteAsset(urpPath);

                urp = UniversalRenderPipelineAsset.Create(rendererData);
                AssetDatabase.CreateAsset(urp, urpPath);
                GraphicsSettings.defaultRenderPipeline = urp;
                QualitySettings.renderPipeline = urp;
            }

            if (urp != null)
            {
                urp.shadowDistance = 6f;
                urp.shadowCascadeCount = 4;
                var so = new SerializedObject(urp);
                var resProp = so.FindProperty("m_MainLightShadowmapResolution");
                if (resProp != null) resProp.intValue = 4096;
                var softProp = so.FindProperty("m_SoftShadowsSupported");
                if (softProp != null) softProp.boolValue = true;
                var qualityProp = so.FindProperty("m_SoftShadowQuality");
                if (qualityProp != null) qualityProp.intValue = 3; // High
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(urp);
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material wood = GetOrCreateMat("Assets/Materials/Wood.mat", lit, new Color(0.48f, 0.30f, 0.16f), 0.0f, 0.18f);
            Material iron = GetOrCreateMat("Assets/Materials/Iron.mat", lit, new Color(0.42f, 0.45f, 0.48f), 0.55f, 0.35f);
            Material gold = GetOrCreateMat("Assets/Materials/Gold.mat", lit, new Color(0.90f, 0.70f, 0.22f), 0.85f, 0.55f);
            Material pipe = GetOrCreateMat("Assets/Materials/Pipe.mat", lit, new Color(0.70f, 0.44f, 0.24f), 0.70f, 0.45f);

            Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            string steamPath = "Assets/Materials/SteamParticle.mat";
            var steamMat = AssetDatabase.LoadAssetAtPath<Material>(steamPath);
            if (steamMat == null)
            {
                steamMat = new Material(pShader);
                AssetDatabase.CreateAsset(steamMat, steamPath);
            }
            steamMat.color = new Color(1f, 1f, 1f, 0.55f);
            if (steamMat.HasProperty("_BaseColor")) steamMat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.55f));
            if (steamMat.HasProperty("_Surface")) steamMat.SetFloat("_Surface", 1f);
            if (steamMat.HasProperty("_Blend")) steamMat.SetFloat("_Blend", 0f);
            steamMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            steamMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            steamMat.SetInt("_ZWrite", 0);
            steamMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            steamMat.SetOverrideTag("RenderType", "Transparent");
            steamMat.renderQueue = 3000;
            EditorUtility.SetDirty(steamMat);

            AssetDatabase.SaveAssets();
            return (wood, iron, gold, pipe, steamMat);
        }

        private static Material GetOrCreateMat(string path, Shader shader, Color color, float metallic, float smoothness)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private void OnGUI()
        {
            GUILayout.Label("Cogs VR — Local Asset Importer", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Reads your local Cogs install and extracts puzzles, textures, and meshes into gitignored folders " +
                "(Assets/StreamingAssets/CogsData and Assets/Resources/CogsImported).",
                MessageType.Info);

            EditorGUILayout.BeginHorizontal();
            _cogsInstallPath = EditorGUILayout.TextField("Cogs Folder", _cogsInstallPath);
            if (GUILayout.Button("Browse", GUILayout.Width(70)))
            {
                string picked = EditorUtility.OpenFolderPanel("Select Cogs Installation Folder", _cogsInstallPath, "");
                if (!string.IsNullOrEmpty(picked))
                    _cogsInstallPath = picked;
            }
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(8);

            if (GUILayout.Button("1. Import Puzzles, Textures & Meshes", GUILayout.Height(34)))
                ImportFromLocalCogs();

            if (GUILayout.Button("2. Create / Rebuild VR Scene (CogVRMain.unity)", GUILayout.Height(30)))
                CreateStarterScene();

            GUILayout.Space(8);
            EditorGUILayout.HelpBox(_statusMessage, MessageType.None);
        }

        private void ImportFromLocalCogs()
        {
            string cogsDataDir = Path.Combine(_cogsInstallPath, "Cogs_Data");
            string resourcesAssets = Path.Combine(cogsDataDir, "resources.assets");
            string locDir = Path.Combine(_cogsInstallPath, "data", "loc");

            if (!File.Exists(resourcesAssets))
            {
                _statusMessage = $"Error: Could not find {resourcesAssets}";
                return;
            }

            string targetRoot = Path.Combine(Application.streamingAssetsPath, "CogsData");
            string puzzlesOut = Path.Combine(targetRoot, "puzzles");
            string locOut = Path.Combine(targetRoot, "loc");
            Directory.CreateDirectory(puzzlesOut);
            Directory.CreateDirectory(locOut);

            int puzzleCount = ExtractPuzzlesFromResourcesAssets(resourcesAssets, puzzlesOut);
            int locFiles = Directory.Exists(locDir) ? CopyTextFiles(locDir, locOut) : 0;
            var (texCount, meshCount, audioCount, prefabCount) = CogsUnityAssetExtractor.ExtractAll(cogsDataDir);

            AssetDatabase.Refresh();
            _statusMessage = $"Imported {puzzleCount} puzzles, {locFiles} loc files, {texCount} textures, {meshCount} meshes, {audioCount} audio clips, and {prefabCount} prefabs!";
            Debug.Log($"[CogVR] {_statusMessage}");
        }

        private static int ExtractPuzzlesFromResourcesAssets(string assetsPath, string outDir)
        {
            byte[] data = File.ReadAllBytes(assetsPath);
            byte[] signature = Encoding.ASCII.GetBytes("#cogs-puzzle v1.0");
            int count = 0;

            for (int i = 4; i <= data.Length - signature.Length; i++)
            {
                if (!MatchesAt(data, i, signature))
                    continue;

                int scriptLen = BitConverter.ToInt32(data, i - 4);
                if (scriptLen <= 0 || i + scriptLen > data.Length)
                    continue;

                string name = FindPrecedingAssetName(data, i - 4);
                if (string.IsNullOrEmpty(name))
                    name = $"puzzle_{count}";

                string scriptText = Encoding.UTF8.GetString(data, i, scriptLen);
                File.WriteAllText(Path.Combine(outDir, $"{SanitizeFileName(name)}.puzzle"), scriptText, Encoding.UTF8);
                count++;
                i += scriptLen;
            }

            return count;
        }

        private static string FindPrecedingAssetName(byte[] data, int scriptLenOffset)
        {
            for (int back = 8; back <= 96 && scriptLenOffset - back >= 0; back += 4)
            {
                int nameLen = BitConverter.ToInt32(data, scriptLenOffset - back);
                if (nameLen <= 1 || nameLen > 64)
                    continue;

                int padded = (nameLen + 3) & ~3;
                if (padded + 4 == back)
                    return Encoding.UTF8.GetString(data, scriptLenOffset - back + 4, nameLen);
            }
            return null;
        }

        private static bool MatchesAt(byte[] data, int offset, byte[] pattern)
        {
            for (int j = 0; j < pattern.Length; j++)
            {
                if (data[offset + j] != pattern[j])
                    return false;
            }
            return true;
        }

        private static int CopyTextFiles(string srcDir, string dstDir)
        {
            int copied = 0;
            foreach (string file in Directory.GetFiles(srcDir, "*.txt", SearchOption.AllDirectories))
            {
                string rel = file.Substring(srcDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string dest = Path.Combine(dstDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file, dest, true);
                copied++;
            }
            return copied;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }
    }
}
