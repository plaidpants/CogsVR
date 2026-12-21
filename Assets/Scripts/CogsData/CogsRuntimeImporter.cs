using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using Fmod5Sharp;
using StbImageWriteSharp;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace CogVR.CogsData
{
    [Serializable]
    public class RuntimePrefabInfo
    {
        public string Name;
        public string MeshName;
        public float ScaleX = 1f;
        public float ScaleY = 1f;
        public float ScaleZ = 1f;
        public string BaseTexName;
        public string BumpTexName;
        public float ColorR = 1f;
        public float ColorG = 1f;
        public float ColorB = 1f;
        public float ColorA = 1f;
        public float Metallic = 0f;
        public float Smoothness = 0.5f;
        public float BumpScale = 1f;   // normal map strength from the original material
    }

    [Serializable]
    public class RuntimePrefabCatalog
    {
        public List<RuntimePrefabInfo> Prefabs = new List<RuntimePrefabInfo>();
    }

    [Serializable]
    public class RuntimeUiSceneNode
    {
        public string Name;
        public int ParentIdx = -1;
        public bool IsActive = true;
        public float PosX, PosY, PosZ;
        public float RotX, RotY, RotZ, RotW = 1f;
        public float ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f;
        public string MeshName;
        public string ColliderMeshName;   // MeshCollider mesh on clickable UI parts (buttons, dials)
        public string BaseTexName;
        public string BumpTexName;
        public float TexScaleX = 1f, TexScaleY = 1f, TexOffsetX, TexOffsetY;   // base map tiling (UI atlases use y = -1)
        public float SmoothnessChannel;   // 0 = metallic alpha, 1 = albedo alpha
        public float Surface;             // 0 = opaque, 1 = transparent (e.g. the parchment scroll)
        public float BumpScale = 1f;      // normal map strength (the menu metal uses 0.1-0.5)
        public float ColorR = 1f, ColorG = 1f, ColorB = 1f, ColorA = 1f;
        public float Metallic;
        public float Smoothness = 0.5f;
    }

    [Serializable]
    public class RuntimeUiSceneCatalog
    {
        public List<RuntimeUiSceneNode> Nodes = new List<RuntimeUiSceneNode>();
    }

    /// <summary>
    /// On-device runtime importer for Meta Quest (Android) and PC.
    /// Reads the user's legally owned Cogs_Data folder from Application.persistentDataPath/Cogs_Data
    /// (or Steam on Windows), unpacks puzzles, loc files, textures, meshes, audio, and prefab metadata
    /// into persistentDataPath/CogsCache, and loads them into CogsAssetLibrary at runtime.
    /// </summary>
    public static class CogsRuntimeImporter
    {
        private const string CacheVersion = "v14";

        public static string PersistentDataRoot => Path.Combine(Application.persistentDataPath, "CogsData");
        public static string CacheRoot => Path.Combine(Application.persistentDataPath, "CogsCache");
        public static string ExpectedInstallPath => Path.Combine(Application.persistentDataPath, "Cogs_Data");

        public static bool IsCacheReady()
        {
            string marker = Path.Combine(CacheRoot, "cache_version.txt");
            string levelInfo = Path.Combine(PersistentDataRoot, "loc", "english", "levelInfo.txt");
            if (!(File.Exists(marker) &&
                  File.ReadAllText(marker).Trim() == CacheVersion &&
                  File.Exists(levelInfo)))
                return false;

            // If the Cogs_Data the cache was made from is still there and has changed (a newer copy was pushed),
            // the cache is stale. If it has been deleted to save space, the cache stays in use.
            string source = FindCogsDataDirectory();
            if (string.IsNullOrEmpty(source)) return true;
            string stampFile = Path.Combine(CacheRoot, SourceStampFile);
            string stamp = SourceStamp(source);
            if (!File.Exists(stampFile))
            {
                // caches made before the stamp existed: assume they match what is there now
                File.WriteAllText(stampFile, stamp, Encoding.UTF8);
                return true;
            }
            return File.ReadAllText(stampFile).Trim() == stamp;
        }

        private const string SourceStampFile = "source_stamp.txt";

        /// <summary>Size and modification time of the asset files the cache is built from.</summary>
        private static string SourceStamp(string cogsDataDir)
        {
            var sb = new StringBuilder();
            foreach (string name in new[] { "resources.assets", "sharedassets0.assets" })
            {
                var fi = new FileInfo(Path.Combine(cogsDataDir, name));
                if (fi.Exists) sb.Append(name).Append(':').Append(fi.Length).Append(':').Append(fi.LastWriteTimeUtc.Ticks).Append(';');
            }
            return sb.ToString();
        }

        public static string FindCogsDataDirectory()
        {
            var candidates = new List<string>
            {
                Path.Combine(Application.persistentDataPath, "Cogs_Data"),
                Path.Combine(Application.persistentDataPath, "Cogs", "Cogs_Data"),
                Application.persistentDataPath
            };

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            candidates.Add(@"C:\Program Files (x86)\Steam\steamapps\common\Cogs\Cogs_Data");
            candidates.Add(@"C:\Program Files\Steam\steamapps\common\Cogs\Cogs_Data");
#endif

            foreach (string dir in candidates)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                if (File.Exists(Path.Combine(dir, "resources.assets")) &&
                    File.Exists(Path.Combine(dir, "sharedassets0.assets")))
                {
                    return dir;
                }
            }
            return null;
        }

        /// <summary>
        /// Ensures Cogs assets are extracted into persistentDataPath/CogsCache (on first launch)
        /// and then loads all meshes, textures, audio clips, and prefab metadata into CogsAssetLibrary.
        /// Yields between items so VR head tracking remains smooth during first-time extraction.
        /// </summary>
        public static IEnumerator EnsureImportedAndLoad(
            CogsAssetLibrary library,
            Action<string> onStatus,
            Action<bool, string> onComplete)
        {
            if (!IsCacheReady())
            {
                string cogsDataDir = FindCogsDataDirectory();
                // a stale cache (changed Cogs_Data): start clean so no files from the old copy linger
                if (!string.IsNullOrEmpty(cogsDataDir) && Directory.Exists(CacheRoot))
                {
                    try { Directory.Delete(CacheRoot, true); }
                    catch (Exception ex) { Debug.LogWarning($"[CogVR] Couldn't clear the old cache: {ex.Message}"); }
                }
                if (string.IsNullOrEmpty(cogsDataDir))
                {
                    string msg =
                        "Cogs game files not found.\n" +
                        "Copy your Steam 'Cogs_Data' folder to:\n" +
                        ExpectedInstallPath + "\n" +
                        "Then press Retry.";
                    onStatus?.Invoke(msg);
                    onComplete?.Invoke(false, msg);
                    yield break;
                }

                bool extractOk = false;
                string extractErr = null;
                yield return ExtractAllCoroutine(cogsDataDir, onStatus, (ok, err) =>
                {
                    extractOk = ok;
                    extractErr = err;
                });

                if (!extractOk)
                {
                    onStatus?.Invoke(extractErr ?? "Import failed.");
                    onComplete?.Invoke(false, extractErr ?? "Import failed.");
                    yield break;
                }
            }

            yield return LoadFromCacheCoroutine(library, onStatus);
            onComplete?.Invoke(true, "Ready");
        }

        private static IEnumerator ExtractAllCoroutine(
            string cogsDataDir,
            Action<string> onStatus,
            Action<bool, string> onDone)
        {
            TextAsset tpkAsset = Resources.Load<TextAsset>("classdata");
            byte[] tpkBytes = tpkAsset != null ? tpkAsset.bytes : null;
            if (tpkBytes == null || tpkBytes.Length == 0)
            {
                string fallbackTpk = Path.Combine(Application.streamingAssetsPath, "classdata.tpk");
                if (File.Exists(fallbackTpk))
                    tpkBytes = File.ReadAllBytes(fallbackTpk);
            }

            if (tpkBytes == null || tpkBytes.Length == 0)
            {
                onDone?.Invoke(false, "Missing Resources/classdata.bytes in build. See setup guide.");
                yield break;
            }

            string persistentRoot = PersistentDataRoot;
            string cacheRoot = CacheRoot;
            string puzzlesOut = Path.Combine(persistentRoot, "puzzles");
            string locOut = Path.Combine(persistentRoot, "loc");
            string texOut = Path.Combine(cacheRoot, "Textures");
            string meshOut = Path.Combine(cacheRoot, "Meshes");
            string audioOut = Path.Combine(cacheRoot, "Audio");
            string fontOut = Path.Combine(persistentRoot, "fonts");
            Directory.CreateDirectory(fontOut);
            Directory.CreateDirectory(puzzlesOut);
            Directory.CreateDirectory(locOut);
            Directory.CreateDirectory(texOut);
            Directory.CreateDirectory(meshOut);
            Directory.CreateDirectory(audioOut);

            // Capture ASTC hardware support on the main thread before starting the background import.
            bool useAstc = CogsAstcEncoder.IsSupportedOnCurrentDevice();

            // Clear old cached textures so stale .png files from earlier cache versions don't coexist with .cgastc.
            try
            {
                foreach (string oldFile in Directory.GetFiles(texOut))
                    File.Delete(oldFile);
            }
            catch { }

            // Run the entire CPU/IO extraction on a background thread so Quest VR head tracking never locks up
            string bgStatus = "Importing Cogs puzzles & text...";
            RuntimePrefabCatalog catalog = null;
            RuntimeUiSceneCatalog uiSceneCatalog = null;
            string bgError = null;

            var extractTask = Task.Run(() =>
            {
                using (var astcSession = useAstc ? new CogsAstcEncoder.EncoderSession() : null)
                try
                {
                    string resourcesAssets = Path.Combine(cogsDataDir, "resources.assets");
                    int puzzleCount = ExtractPuzzlesFromResourcesAssets(resourcesAssets, puzzlesOut);

                    string locSrc = Path.Combine(cogsDataDir, "StreamingAssets", "data", "loc");
                    int locCount = Directory.Exists(locSrc) ? CopyTextFiles(locSrc, locOut) : 0;
                    Debug.Log($"[CogVR] Runtime extracted {puzzleCount} puzzles and {locCount} loc files.");

                    var am = new AssetsManager();
                    using (var tpkMs = new MemoryStream(tpkBytes))
                    {
                        am.LoadClassPackage(tpkMs);
                    }

                    var seenTex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var seenMesh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var seenAudio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var texNameMap = new Dictionary<long, string>();
                    var meshNameMap = new Dictionary<long, string>();
                    var sharedMeshNameMap = new Dictionary<long, string>();
                    var pngWriter = new ImageWriter();

                    string[] assetFiles = { "sharedassets0.assets", "resources.assets" };
                    int texCount = 0;
                    int astcTexCount = 0;
                    long totalRawTexBytes = 0;
                    long totalAstcTexBytes = 0;
                    int meshCount = 0;
                    int audioCount = 0;

                    foreach (string fileName in assetFiles)
                    {
                        string fullPath = Path.Combine(cogsDataDir, fileName);
                        if (!File.Exists(fullPath)) continue;

                        bgStatus = $"Opening {fileName}...";
                        var afileInst = am.LoadAssetsFile(fullPath, true);
                        am.LoadClassDatabaseFromPackage(afileInst.file.Metadata.UnityVersion);

                        // 2. Textures
                        var texInfos = afileInst.file.GetAssetsOfType(AssetClassID.Texture2D);
                        for (int i = 0; i < texInfos.Count; i++)
                        {
                            bgStatus = useAstc
                                ? $"Compressing textures ({i + 1}/{texInfos.Count})..."
                                : $"Importing textures ({texCount})...";
                            if (ExtractSingleTexture(am, afileInst, texInfos[i], texOut, seenTex, texNameMap, pngWriter, astcSession, out bool encodedAstc, out long rawBytes, out long astcBytes))
                            {
                                texCount++;
                                totalRawTexBytes += rawBytes;
                                if (encodedAstc)
                                {
                                    astcTexCount++;
                                    totalAstcTexBytes += astcBytes;
                                }
                            }
                        }

                        // 3. Meshes
                        var meshNameLookup = BuildMeshNameMap(am, afileInst);
                        var meshInfos = afileInst.file.GetAssetsOfType(AssetClassID.Mesh);
                        bool isShared = fileName.Equals("sharedassets0.assets", StringComparison.OrdinalIgnoreCase);
                        for (int i = 0; i < meshInfos.Count; i++)
                        {
                            bgStatus = $"Importing 3D meshes ({meshCount})...";
                            if (ExtractSingleMesh(am, afileInst, meshInfos[i], meshNameLookup, meshOut, seenMesh, isShared ? sharedMeshNameMap : meshNameMap))
                                meshCount++;
                        }
                        if (isShared)
                        {
                            foreach (var kv in sharedMeshNameMap)
                                meshNameMap[kv.Key] = kv.Value;
                        }

                        // 3b. Fonts (the original's TrueType files, for the menu labels)
                        foreach (var fontInfo in afileInst.file.GetAssetsOfType(AssetClassID.Font))
                            ExtractFont(am, afileInst, fontInfo, fontOut);

                        // 4. Audio
                        var audioInfos = afileInst.file.GetAssetsOfType(AssetClassID.AudioClip);
                        for (int i = 0; i < audioInfos.Count; i++)
                        {
                            bgStatus = $"Importing audio ({audioCount})...";
                            if (ExtractSingleAudio(am, afileInst, audioInfos[i], audioOut, seenAudio))
                                audioCount++;
                        }

                        // 4b. Embedded localization & font TextAssets (levelInfo.txt, stringLibrary.txt, font18.txt)
                        if (fileName.Equals("resources.assets", StringComparison.OrdinalIgnoreCase))
                        {
                            bgStatus = "Extracting level catalog & fonts...";
                            ExtractEnglishLocFromTextAssets(am, afileInst, Path.Combine(locOut, "english"), Path.Combine(persistentRoot, "ui"));
                        }
                    }

                    // 5. Prefab metadata (material + scale mappings)
                    bgStatus = "Building prefab catalog...";
                    string sharedPath = Path.Combine(cogsDataDir, "sharedassets0.assets");
                    var builtCatalog = new RuntimePrefabCatalog();
                    if (File.Exists(sharedPath))
                    {
                        var sharedInst = am.LoadAssetsFile(sharedPath, true);
                        am.LoadClassDatabaseFromPackage(sharedInst.file.Metadata.UnityVersion);
                        ExtractPrefabCatalog(am, sharedInst, sharedMeshNameMap, texNameMap, builtCatalog);
                    }

                    // 6. Original level0 mechanical UI scene hierarchy (menus, iris, HUD stand, debrief)
                    bgStatus = "Extracting mechanical UI scene...";
                    string level0Path = Path.Combine(cogsDataDir, "level0");
                    var builtUiScene = new RuntimeUiSceneCatalog();
                    if (File.Exists(level0Path))
                    {
                        var level0Inst = am.LoadAssetsFile(level0Path, true);
                        am.LoadClassDatabaseFromPackage(level0Inst.file.Metadata.UnityVersion);
                        ExtractLevel0UiScene(am, level0Inst, sharedMeshNameMap, builtUiScene);
                    }

                    am.UnloadAll();
                    catalog = builtCatalog;
                    uiSceneCatalog = builtUiScene;
                    string astcNote = astcTexCount > 0
                        ? $" ({astcTexCount} ASTC: {totalAstcTexBytes / 1048576f:F1} MB vs {totalRawTexBytes / 1048576f:F1} MB RGBA32)"
                        : "";
                    Debug.Log($"[CogVR] On-device import complete: {puzzleCount} puzzles, {texCount} textures{astcNote}, {meshCount} meshes, {audioCount} audio, {builtCatalog.Prefabs.Count} prefabs, {builtUiScene.Nodes.Count} UI scene nodes.");
                }
                catch (System.Threading.ThreadAbortException)
                {
                    // The Editor reloaded scripts (a code change) while the import was running in
                    // Play mode. Nothing is broken: the cache marker is only written on success,
                    // so the import simply runs again next time.
                    bgError = "interrupted by a script reload";
                    Debug.LogWarning("[CogVR] Import interrupted by a script reload; it will run again next time you enter Play mode.");
                }
                catch (Exception ex)
                {
                    bgError = ex.Message;
                    Debug.LogError($"[CogVR] Runtime import failed: {ex}");
                }
            });

            string lastShown = null;
            while (!extractTask.IsCompleted)
            {
                string cur = bgStatus;
                if (cur != lastShown)
                {
                    lastShown = cur;
                    onStatus?.Invoke(cur);
                }
                yield return null;
            }

            if (!string.IsNullOrEmpty(bgError) || catalog == null)
            {
                onDone?.Invoke(false, bgError ?? "Import failed.");
                yield break;
            }

            File.WriteAllText(Path.Combine(cacheRoot, "prefabs.json"), JsonUtility.ToJson(catalog, true), Encoding.UTF8);
            if (uiSceneCatalog != null && uiSceneCatalog.Nodes.Count > 0)
                File.WriteAllText(Path.Combine(cacheRoot, "ui_scene.json"), JsonUtility.ToJson(uiSceneCatalog), Encoding.UTF8);
            File.WriteAllText(Path.Combine(cacheRoot, SourceStampFile), SourceStamp(cogsDataDir), Encoding.UTF8);
            File.WriteAllText(Path.Combine(cacheRoot, "cache_version.txt"), CacheVersion, Encoding.UTF8);
            onDone?.Invoke(true, null);
        }

        private static IEnumerator LoadFromCacheCoroutine(CogsAssetLibrary library, Action<string> onStatus)
        {
            string texDir = Path.Combine(CacheRoot, "Textures");
            string meshDir = Path.Combine(CacheRoot, "Meshes");
            string audioDir = Path.Combine(CacheRoot, "Audio");
            string prefabsJsonPath = Path.Combine(CacheRoot, "prefabs.json");

            var frameSw = Stopwatch.StartNew();
            const long FrameBudgetMs = 6;

            // 1. Load Textures (time-sliced to <= 6 ms/frame to keep VR head tracking smooth)
            if (Directory.Exists(texDir))
            {
                string[] astcFiles = Directory.GetFiles(texDir, "*.cgastc");
                string[] pngs = Directory.GetFiles(texDir, "*.png");
                var loadedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int totalTexFiles = astcFiles.Length + pngs.Length;
                int loadedIdx = 0;
                int astcLoaded = 0, dxtLoaded = 0, rgbaLoaded = 0;
                long astcGpuBytes = 0, dxtGpuBytes = 0, rgbaGpuBytes = 0, equivRgbaBytes = 0;

                // 1a. Fast path: pre-compressed ASTC textures (.cgastc) loaded directly with LoadRawTextureData
                for (int i = 0; i < astcFiles.Length; i++, loadedIdx++)
                {
                    if (frameSw.ElapsedMilliseconds >= FrameBudgetMs)
                    {
                        onStatus?.Invoke($"Loading textures ({loadedIdx}/{totalTexFiles})...");
                        yield return null;
                        frameSw.Restart();
                    }
                    string name = Path.GetFileNameWithoutExtension(astcFiles[i]);
                    Texture2D tex = CogsAstcEncoder.LoadCachedAstcTexture(astcFiles[i], name, out long gpuBytes);
                    if (tex != null)
                    {
                        loadedNames.Add(name);
                        library.RegisterRuntimeTexture(name, tex);
                        astcLoaded++;
                        astcGpuBytes += gpuBytes;
                        equivRgbaBytes += CogsAstcEncoder.EstimateUncompressedMipBytes(tex.width, tex.height);
                    }
                }

                // 1b. Uncompressed PNG textures (Desktop Editor, or CPU-readback font/parchment textures on Quest)
                for (int i = 0; i < pngs.Length; i++, loadedIdx++)
                {
                    if (frameSw.ElapsedMilliseconds >= FrameBudgetMs)
                    {
                        onStatus?.Invoke($"Loading textures ({loadedIdx}/{totalTexFiles})...");
                        yield return null;
                        frameSw.Restart();
                    }
                    string name = Path.GetFileNameWithoutExtension(pngs[i]);
                    if (loadedNames.Contains(name)) continue;

                    bool isNormal = CogsAstcEncoder.IsNormalMapName(name);
                    byte[] bytes = File.ReadAllBytes(pngs[i]);
                    var tex = new Texture2D(2, 2, UnityEngine.TextureFormat.RGBA32, mipChain: true, linear: isNormal);
                    tex.name = name;
                    // Normal maps need their pixels once: the game's are stored packed (X in alpha, Y in
                    // green, red all white), which neither the desktop nor the Quest decoder reads as-is.
                    bool rewrite = isNormal;
#if !UNITY_ANDROID && !UNITY_IOS
                    // On Desktop/PC, compress eligible textures to DXT1/DXT5 via fast Texture2D.Compress(false)
                    // to avoid main-thread frame stutters in the Editor or over Link.
                    CogsAstcEncoder.ChooseEncoding(name, 256, 256, out _, out bool keepUncompressedDesktop, out _, out _);
                    bool tryDesktopCompress = !keepUncompressedDesktop;
#else
                    bool tryDesktopCompress = false;
#endif
                    // Keep readable only if we need to rewrite normal pixels or run Desktop DXT compression.
                    bool needReadable = rewrite || tryDesktopCompress;
                    if (tex.LoadImage(bytes, markNonReadable: !needReadable))
                    {
                        if (rewrite)
                        {
                            Color32[] px = tex.GetPixels32();
                            // Packed if red is (almost) always full: then X lives in alpha.
                            int samples = 0, whiteRed = 0;
                            for (int p = 0; p < px.Length; p += 97) { samples++; if (px[p].r >= 250) whiteRed++; }
                            bool packed = samples > 0 && whiteRed >= samples * 0.98f;
                            for (int p = 0; p < px.Length; p++)
                            {
                                byte nx = packed ? px[p].a : px[p].r;
                                byte ny = px[p].g;
#if !UNITY_ANDROID && !UNITY_IOS
                                // Desktop URP decodes DXT5nm style: X from alpha, Y from green.
                                px[p] = new Color32(255, ny, 255, nx);
#else
                                // Android/Quest decodes plain RGB tangent-space normals.
                                float x = nx / 127.5f - 1f, y = ny / 127.5f - 1f;
                                float z = Mathf.Sqrt(Mathf.Max(0f, 1f - x * x - y * y));
                                px[p] = new Color32(nx, ny, (byte)Mathf.RoundToInt((z * 0.5f + 0.5f) * 255f), 255);
#endif
                            }
                            tex.SetPixels32(px);
                            tex.Apply(true, !tryDesktopCompress);
                        }

                        bool desktopCompressed = false;
                        if (tryDesktopCompress && (tex.width % 4) == 0 && (tex.height % 4) == 0)
                        {
                            tex.Compress(false);
                            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                            desktopCompressed = tex.format == UnityEngine.TextureFormat.DXT1 || tex.format == UnityEngine.TextureFormat.DXT5;
                        }
                        else if (tryDesktopCompress)
                        {
                            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                        }

                        long rawBytes = CogsAstcEncoder.EstimateUncompressedMipBytes(tex.width, tex.height);
                        if (desktopCompressed)
                        {
                            dxtLoaded++;
                            dxtGpuBytes += tex.format == UnityEngine.TextureFormat.DXT1 ? rawBytes / 8 : rawBytes / 4;
                        }
                        else
                        {
                            rgbaLoaded++;
                            rgbaGpuBytes += rawBytes;
                        }
                        equivRgbaBytes += rawBytes;
                        library.RegisterRuntimeTexture(name, tex);
                    }
                    else
                    {
                        UnityEngine.Object.Destroy(tex);
                    }
                }

                long totalGpuBytes = astcGpuBytes + dxtGpuBytes + rgbaGpuBytes;
                Debug.Log($"[CogVR] Textures loaded: {astcLoaded} ASTC ({astcGpuBytes / 1048576f:F1} MB) + {dxtLoaded} DXT ({dxtGpuBytes / 1048576f:F1} MB) + {rgbaLoaded} RGBA32 ({rgbaGpuBytes / 1048576f:F1} MB) = {totalGpuBytes / 1048576f:F1} MB GPU vs {equivRgbaBytes / 1048576f:F1} MB uncompressed | Unity TexMem={Texture.currentTextureMemory / 1048576f:F1} MB, Alloc={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576f:F1} MB");
            }

            // 2. Load Binary Meshes (time-sliced)
            if (Directory.Exists(meshDir))
            {
                string[] meshFiles = Directory.GetFiles(meshDir, "*.cgmesh");
                for (int i = 0; i < meshFiles.Length; i++)
                {
                    if (frameSw.ElapsedMilliseconds >= FrameBudgetMs)
                    {
                        onStatus?.Invoke($"Loading 3D meshes ({i}/{meshFiles.Length})...");
                        yield return null;
                        frameSw.Restart();
                    }
                    string name = Path.GetFileNameWithoutExtension(meshFiles[i]);
                    Mesh mesh = ReadBinaryMesh(meshFiles[i], name);
                    if (mesh != null)
                        library.RegisterRuntimeMesh(name, mesh);
                }
            }

            // 3. Load Prefab Metadata & Mechanical UI Scene
            if (File.Exists(prefabsJsonPath))
            {
                onStatus?.Invoke("Loading prefab materials...");
                yield return null;
                var catalog = JsonUtility.FromJson<RuntimePrefabCatalog>(File.ReadAllText(prefabsJsonPath));
                if (catalog != null && catalog.Prefabs != null)
                {
                    foreach (var p in catalog.Prefabs)
                        library.RegisterRuntimePrefabInfo(p);
                }
            }

            string uiSceneJsonPath = Path.Combine(CacheRoot, "ui_scene.json");
            if (File.Exists(uiSceneJsonPath))
            {
                onStatus?.Invoke("Loading mechanical UI scene...");
                yield return null;
                var uiScene = JsonUtility.FromJson<RuntimeUiSceneCatalog>(File.ReadAllText(uiSceneJsonPath));
                if (uiScene != null && uiScene.Nodes != null && uiScene.Nodes.Count > 0)
                    library.RegisterRuntimeUiScene(uiScene);
            }

            // 4. Load Audio Clips: several requests in flight at once (they decode off the main thread), and the
            //    big Ogg files (the music) kept compressed in memory and decoded as they play.
            if (Directory.Exists(audioDir))
            {
                var audioFiles = new List<string>();
                audioFiles.AddRange(Directory.GetFiles(audioDir, "*.ogg"));
                audioFiles.AddRange(Directory.GetFiles(audioDir, "*.wav"));
                const int InFlight = 6;
                const long KeepCompressedBytes = 512 * 1024;
                var pending = new List<(UnityWebRequest req, string name)>();
                int next = 0, done = 0;
                while (done < audioFiles.Count)
                {
                    while (pending.Count < InFlight && next < audioFiles.Count)
                    {
                        string path = audioFiles[next++];
                        string ext = Path.GetExtension(path).ToLowerInvariant();
                        AudioType audioType = ext == ".wav" ? AudioType.WAV : AudioType.OGGVORBIS;
                        var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, audioType);
                        if (audioType == AudioType.OGGVORBIS && new FileInfo(path).Length >= KeepCompressedBytes &&
                            req.downloadHandler is DownloadHandlerAudioClip dh)
                            dh.compressed = true;
                        req.timeout = 10;
                        req.SendWebRequest();
                        pending.Add((req, Path.GetFileNameWithoutExtension(path)));
                    }

                    yield return null;

                    for (int i = pending.Count - 1; i >= 0; i--)
                    {
                        var (req, name) = pending[i];
                        if (!req.isDone) continue;
                        if (req.result == UnityWebRequest.Result.Success)
                        {
                            AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                            if (clip != null)
                            {
                                clip.name = name;
                                library.RegisterRuntimeAudio(name, clip);
                            }
                        }
                        else
                        {
                            Debug.LogWarning($"[CogVR] Couldn't load cached audio '{name}': {req.error}");
                        }
                        req.Dispose();
                        pending.RemoveAt(i);
                        done++;
                    }
                    onStatus?.Invoke($"Loading audio ({done}/{audioFiles.Count})...");
                }
            }
            onStatus?.Invoke("Loading level catalog...");
        }

        private static bool ExtractSingleTexture(
            AssetsManager am,
            AssetsFileInstance afileInst,
            AssetFileInfo info,
            string outDir,
            HashSet<string> seen,
            Dictionary<long, string> texNameMap,
            ImageWriter pngWriter,
            CogsAstcEncoder.EncoderSession astcSession,
            out bool encodedAstc,
            out long rawMipBytes,
            out long astcBytes)
        {
            encodedAstc = false;
            rawMipBytes = 0;
            astcBytes = 0;
            try
            {
                var baseField = am.GetBaseField(afileInst, info);
                var texFile = TextureFile.ReadTextureFile(baseField);
                string name = Sanitize(texFile.m_Name);
                if (string.IsNullOrEmpty(name))
                    return false;

                texNameMap[info.PathId] = name;
                if (!seen.Add(name))
                    return false;

                byte[] rawPic = texFile.FillPictureData(afileInst);
                if (rawPic == null || rawPic.Length == 0 || texFile.m_Width <= 0 || texFile.m_Height <= 0)
                    return false;

                byte[] rgba = texFile.DecodeTextureRaw(rawPic, useBgra: false);
                if (rgba == null || rgba.Length == 0)
                    return false;

                CogsAstcEncoder.ChooseEncoding(name, texFile.m_Width, texFile.m_Height,
                    out bool isNormal, out bool keepUncompressed, out int blockX, out int blockY);

                // Un-swizzle packed DXT5nm normal maps (red ~255, X in alpha, Y in green) to tangent-space RGB
                if (isNormal && rgba.Length >= 4)
                {
                    int samples = 0, whiteRed = 0;
                    for (int p = 0; p + 3 < rgba.Length; p += 97 * 4)
                    {
                        samples++;
                        if (rgba[p] >= 250) whiteRed++;
                    }
                    bool packed = samples > 0 && whiteRed >= samples * 0.98f;
                    if (packed)
                    {
                        for (int i = 0; i + 3 < rgba.Length; i += 4)
                        {
                            byte nx = rgba[i + 3];
                            byte ny = rgba[i + 1];
                            float fx = nx / 127.5f - 1f;
                            float fy = ny / 127.5f - 1f;
                            float fz = (float)Math.Sqrt(Math.Max(0f, Math.Min(1f, 1f - fx * fx - fy * fy)));
                            rgba[i] = nx;
                            rgba[i + 1] = ny;
                            rgba[i + 2] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((fz * 0.5f + 0.5f) * 255f)));
                            rgba[i + 3] = 255;
                        }
                    }
                }

                rawMipBytes = CogsAstcEncoder.EstimateUncompressedMipBytes(texFile.m_Width, texFile.m_Height);

                // On Quest (Android ARM64), compress directly to ASTC (.cgastc) with full mipmaps.
                // Rows stay in decoded bottom-to-top order (standing in for original materials' y = -1 tiling).
                if (astcSession != null && !keepUncompressed)
                {
                    string astcPath = Path.Combine(outDir, $"{name}.cgastc");
                    if (astcSession.EncodeAndWriteFile(rgba, texFile.m_Width, texFile.m_Height, blockX, blockY, isNormal, astcPath, out astcBytes))
                    {
                        encodedAstc = true;
                        return true;
                    }
                }

                // Fallback / Desktop / CPU-readback textures: write PNG
                using (var fs = File.Open(Path.Combine(outDir, $"{name}.png"), FileMode.Create, FileAccess.Write))
                {
                    pngWriter.WritePng(rgba, texFile.m_Width, texFile.m_Height, ColorComponents.RedGreenBlueAlpha, fs);
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CogVR] Runtime skipped Texture2D {info.PathId}: {ex.Message}");
                return false;
            }
        }

        private static bool ExtractSingleMesh(
            AssetsManager am,
            AssetsFileInstance afileInst,
            AssetFileInfo info,
            Dictionary<long, string> meshNames,
            string outDir,
            HashSet<string> seen,
            Dictionary<long, string> meshNameMap)
        {
            try
            {
                var baseField = am.GetBaseField(afileInst, info);
                string rawName = baseField["m_Name"].AsString;
                string name = meshNames.TryGetValue(info.PathId, out string mapped)
                    ? mapped
                    : (rawName == "default" ? $"mesh_{info.PathId}" : Sanitize(rawName));

                if (string.IsNullOrEmpty(name))
                    return false;

                meshNameMap[info.PathId] = name;
                if (!seen.Add(name))
                    return false;

                var vertexData = baseField["m_VertexData"];
                int vertexCount = vertexData["m_VertexCount"].AsInt;
                byte[] vBytes = vertexData["m_DataSize"].AsByteArray;
                var channels = vertexData["m_Channels"]["Array"];

                if ((vBytes == null || vBytes.Length == 0) && !baseField["m_StreamData"].IsDummy)
                {
                    var stream = baseField["m_StreamData"];
                    ulong offset = stream["offset"].AsULong;
                    uint size = stream["size"].AsUInt;
                    string resPath = stream["path"].AsString;
                    if (size > 0 && !string.IsNullOrEmpty(resPath))
                    {
                        string resFile = Path.Combine(Path.GetDirectoryName(afileInst.path), Path.GetFileName(resPath));
                        if (File.Exists(resFile))
                        {
                            using var fs = File.OpenRead(resFile);
                            fs.Seek((long)offset, SeekOrigin.Begin);
                            vBytes = new byte[size];
                            if (ReadFully(fs, vBytes) < vBytes.Length)
                                vBytes = null;   // cut short: skip this mesh rather than build it from zeros
                        }
                    }
                }

                if (vertexCount <= 0 || vBytes == null || vBytes.Length == 0 || channels.Children.Count == 0)
                    return false;

                int stride = 0;
                foreach (var ch in channels.Children)
                {
                    int dim = ch["dimension"].AsByte & 0xF;
                    if (ch["stream"].AsByte == 0 && dim > 0)
                    {
                        int end = ch["offset"].AsByte + dim * GetFormatByteSize(ch["format"].AsByte);
                        if (end > stride) stride = end;
                    }
                }
                if (stride <= 0 || stride * vertexCount > vBytes.Length)
                    return false;

                var posCh = channels[0];
                var normCh = channels.Children.Count > 1 ? channels[1] : null;
                var uvCh = channels.Children.Count > 4 ? channels[4] : null;

                var verts = new Vector3[vertexCount];
                var norms = normCh != null && (normCh["dimension"].AsByte & 0xF) >= 3 ? new Vector3[vertexCount] : null;
                var uvs = uvCh != null && (uvCh["dimension"].AsByte & 0xF) >= 2 ? new Vector2[vertexCount] : null;

                for (int v = 0; v < vertexCount; v++)
                {
                    int baseOff = v * stride;
                    verts[v] = ReadVec3(vBytes, baseOff + posCh["offset"].AsByte, posCh["format"].AsByte);
                    if (norms != null)
                        norms[v] = ReadVec3(vBytes, baseOff + normCh["offset"].AsByte, normCh["format"].AsByte);
                    if (uvs != null)
                        uvs[v] = ReadVec2(vBytes, baseOff + uvCh["offset"].AsByte, uvCh["format"].AsByte);
                }

                byte[] idxBytes = baseField["m_IndexBuffer"]["Array"].AsByteArray;
                int indexFormat = baseField["m_IndexFormat"].AsInt;
                int idxCount = indexFormat == 0 ? idxBytes.Length / 2 : idxBytes.Length / 4;
                var indices = new int[idxCount];
                for (int k = 0; k < idxCount; k++)
                {
                    indices[k] = indexFormat == 0
                        ? BitConverter.ToUInt16(idxBytes, k * 2)
                        : BitConverter.ToInt32(idxBytes, k * 4);
                }

                WriteBinaryMesh(Path.Combine(outDir, $"{name}.cgmesh"), verts, norms, uvs, indices);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CogVR] Runtime skipped Mesh {info.PathId}: {ex.Message}");
                return false;
            }
        }

        private static bool ExtractSingleAudio(
            AssetsManager am,
            AssetsFileInstance afileInst,
            AssetFileInfo info,
            string outDir,
            HashSet<string> seen)
        {
            try
            {
                var bf = am.GetBaseField(afileInst, info);
                string name = Sanitize(bf["m_Name"].AsString);
                if (string.IsNullOrEmpty(name) || !seen.Add(name))
                    return false;

                var res = bf["m_Resource"];
                string source = res["m_Source"].AsString;
                ulong offset = res["m_Offset"].AsULong;
                ulong size = res["m_Size"].AsULong;
                if (size == 0 || string.IsNullOrEmpty(source))
                    return false;

                string resPath = Path.Combine(Path.GetDirectoryName(afileInst.path), Path.GetFileName(source));
                if (!File.Exists(resPath))
                    return false;

                byte[] fsbBytes = new byte[size];
                using (var fs = File.OpenRead(resPath))
                {
                    fs.Seek((long)offset, SeekOrigin.Begin);
                    int got = ReadFully(fs, fsbBytes);
                    if (got < fsbBytes.Length)
                    {
                        Debug.LogWarning($"[CogVR] Audio '{name}' is cut short in {Path.GetFileName(resPath)} ({got} of {fsbBytes.Length} bytes); skipped.");
                        return false;
                    }
                }

                var bank = FsbLoader.LoadFsbFromByteArray(fsbBytes);
                if (bank != null &&
                    bank.Samples.Count > 0 &&
                    bank.Samples[0].RebuildAsStandardFileFormat(out byte[] decoded, out string ext))
                {
                    File.WriteAllBytes(Path.Combine(outDir, $"{name}.{ext}"), decoded);
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CogVR] Runtime skipped AudioClip {info.PathId}: {ex.Message}");
                return false;
            }
        }

        private static void ExtractLevel0UiScene(
            AssetsManager am,
            AssetsFileInstance level0Inst,
            Dictionary<long, string> sharedMeshNameMap,
            RuntimeUiSceneCatalog outCatalog)
        {
            foreach (var tfInfo in level0Inst.file.GetAssetsOfType(AssetClassID.Transform))
            {
                try
                {
                    var tf = am.GetBaseField(level0Inst, tfInfo);
                    if (tf["m_Father"]["m_PathID"].AsLong != 0)
                        continue;

                    var goExt = am.GetExtAsset(level0Inst, tf["m_GameObject"]);
                    if (goExt.baseField == null) continue;

                    if (string.Equals(goExt.baseField["m_Name"].AsString, "UI", StringComparison.OrdinalIgnoreCase))
                    {
                        WalkUiSceneRecursive(am, level0Inst, tf, goExt.baseField, -1, sharedMeshNameMap, outCatalog);
                        break;
                    }
                }
                catch { }
            }
        }

        private static void WalkUiSceneRecursive(
            AssetsManager am,
            AssetsFileInstance inst,
            AssetTypeValueField tfField,
            AssetTypeValueField goField,
            int parentIdx,
            Dictionary<long, string> sharedMeshNameMap,
            RuntimeUiSceneCatalog outCatalog)
        {
            var lp = tfField["m_LocalPosition"];
            var lr = tfField["m_LocalRotation"];
            var ls = tfField["m_LocalScale"];

            var node = new RuntimeUiSceneNode
            {
                Name = goField["m_Name"].AsString,
                ParentIdx = parentIdx,
                IsActive = goField["m_IsActive"].AsBool,
                PosX = lp["x"].AsFloat,
                PosY = lp["y"].AsFloat,
                PosZ = lp["z"].AsFloat,
                RotX = lr["x"].AsFloat,
                RotY = lr["y"].AsFloat,
                RotZ = lr["z"].AsFloat,
                RotW = lr["w"].AsFloat,
                ScaleX = ls["x"].AsFloat,
                ScaleY = ls["y"].AsFloat,
                ScaleZ = ls["z"].AsFloat
            };

            // UI text objects are RectTransforms: their x/y live in the anchored position
            // (anchors are centred on a non-rect parent, so it is the local x/y).
            var anchored = tfField["m_AnchoredPosition"];
            if (anchored != null && !anchored.IsDummy)
            {
                node.PosX = anchored["x"].AsFloat;
                node.PosY = anchored["y"].AsFloat;
            }

            foreach (var compPtr in goField["m_Component"]["Array"].Children)
            {
                try
                {
                    var compExt = am.GetExtAsset(inst, compPtr["component"]);
                    if (compExt.baseField == null) continue;

                    if (compExt.info.TypeId == (int)AssetClassID.MeshFilter)
                    {
                        var mExt = am.GetExtAsset(inst, compExt.baseField["m_Mesh"]);
                        if (mExt.info != null)
                        {
                            if (sharedMeshNameMap.TryGetValue(mExt.info.PathId, out string mapped))
                            {
                                node.MeshName = mapped;
                            }
                            else if (mExt.baseField != null)
                            {
                                string raw = mExt.baseField["m_Name"].AsString;
                                node.MeshName = raw == "default" ? $"mesh_{mExt.info.PathId}" : Sanitize(raw);
                            }
                        }
                    }
                    else if (compExt.info.TypeId == (int)AssetClassID.MeshCollider)
                    {
                        var cExt = am.GetExtAsset(inst, compExt.baseField["m_Mesh"]);
                        if (cExt.info != null)
                        {
                            if (sharedMeshNameMap.TryGetValue(cExt.info.PathId, out string mappedCol))
                                node.ColliderMeshName = mappedCol;
                            else if (cExt.baseField != null)
                            {
                                string raw = cExt.baseField["m_Name"].AsString;
                                node.ColliderMeshName = raw == "default" ? $"mesh_{cExt.info.PathId}" : Sanitize(raw);
                            }
                        }
                    }
                    else if (compExt.info.TypeId == (int)AssetClassID.MeshRenderer)
                    {
                        var matArr = compExt.baseField["m_Materials"]["Array"].Children;
                        if (matArr.Count > 0)
                        {
                            var matExt = am.GetExtAsset(inst, matArr[0]);
                            if (matExt.baseField != null)
                            {
                                var saved = matExt.baseField["m_SavedProperties"];
                                foreach (var te in saved["m_TexEnvs"]["Array"].Children)
                                {
                                    string prop = te["first"].AsString;
                                    var texPtr = te["second"]["m_Texture"];
                                    if (texPtr["m_PathID"].AsLong == 0) continue;
                                    var texExt = am.GetExtAsset(matExt.file, texPtr);
                                    if (texExt.baseField == null) continue;
                                    string tName = Sanitize(texExt.baseField["m_Name"].AsString);
                                    if (string.IsNullOrEmpty(tName)) continue;
                                    if (prop == "_BaseMap" || prop == "_MainTex")
                                    {
                                        node.BaseTexName = tName;
                                        var sc = te["second"]["m_Scale"];
                                        var of = te["second"]["m_Offset"];
                                        node.TexScaleX = sc["x"].AsFloat;
                                        node.TexScaleY = sc["y"].AsFloat;
                                        node.TexOffsetX = of["x"].AsFloat;
                                        node.TexOffsetY = of["y"].AsFloat;
                                    }
                                    else if (prop == "_BumpMap")
                                        node.BumpTexName = tName;
                                }
                                foreach (var fl in saved["m_Floats"]["Array"].Children)
                                {
                                    string prop = fl["first"].AsString;
                                    if (prop == "_Metallic") node.Metallic = fl["second"].AsFloat;
                                    else if (prop == "_Smoothness") node.Smoothness = fl["second"].AsFloat;
                                    else if (prop == "_SmoothnessTextureChannel") node.SmoothnessChannel = fl["second"].AsFloat;
                                    else if (prop == "_Surface") node.Surface = fl["second"].AsFloat;
                                    else if (prop == "_BumpScale") node.BumpScale = fl["second"].AsFloat;
                                }
                                foreach (var cl in saved["m_Colors"]["Array"].Children)
                                {
                                    string prop = cl["first"].AsString;
                                    if (prop == "_BaseColor" || prop == "_Color")
                                    {
                                        var c = cl["second"];
                                        node.ColorR = c["r"].AsFloat;
                                        node.ColorG = c["g"].AsFloat;
                                        node.ColorB = c["b"].AsFloat;
                                        node.ColorA = c["a"].AsFloat;
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            int myIdx = outCatalog.Nodes.Count;
            outCatalog.Nodes.Add(node);

            foreach (var childPtr in tfField["m_Children"]["Array"].Children)
            {
                try
                {
                    var childTfExt = am.GetExtAsset(inst, childPtr);
                    if (childTfExt.baseField == null) continue;
                    var childGoExt = am.GetExtAsset(inst, childTfExt.baseField["m_GameObject"]);
                    if (childGoExt.baseField == null) continue;
                    WalkUiSceneRecursive(am, inst, childTfExt.baseField, childGoExt.baseField, myIdx, sharedMeshNameMap, outCatalog);
                }
                catch { }
            }
        }

        private static void ExtractPrefabCatalog(
            AssetsManager am,
            AssetsFileInstance afileInst,
            Dictionary<long, string> meshNameMap,
            Dictionary<long, string> texNameMap,
            RuntimePrefabCatalog catalog)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tfInfo in afileInst.file.GetAssetsOfType(AssetClassID.Transform))
            {
                try
                {
                    var tfField = am.GetBaseField(afileInst, tfInfo);
                    if (tfField["m_Father"]["m_PathID"].AsLong != 0)
                        continue;

                    var goExt = am.GetExtAsset(afileInst, tfField["m_GameObject"]);
                    if (goExt.baseField == null) continue;

                    string rootName = Sanitize(goExt.baseField["m_Name"].AsString);
                    if (string.IsNullOrEmpty(rootName) || rootName == "default" || !seen.Add(rootName))
                        continue;

                    var info = new RuntimePrefabInfo { Name = rootName };
                    if (FindFirstMeshAndMaterialRecursive(am, afileInst, tfField, goExt.baseField, Vector3.one, meshNameMap, texNameMap, info))
                    {
                        catalog.Prefabs.Add(info);
                    }
                }
                catch { }
            }
        }

        private static bool FindFirstMeshAndMaterialRecursive(
            AssetsManager am,
            AssetsFileInstance afileInst,
            AssetTypeValueField tfField,
            AssetTypeValueField goField,
            Vector3 parentScale,
            Dictionary<long, string> meshNameMap,
            Dictionary<long, string> texNameMap,
            RuntimePrefabInfo outInfo)
        {
            var ls = tfField["m_LocalScale"];
            Vector3 curScale = Vector3.Scale(parentScale, new Vector3(ls["x"].AsFloat, ls["y"].AsFloat, ls["z"].AsFloat));

            bool foundMesh = false;
            foreach (var compPtr in goField["m_Component"]["Array"].Children)
            {
                var compExt = am.GetExtAsset(afileInst, compPtr["component"]);
                if (compExt.baseField == null) continue;

                if (compExt.info.TypeId == (int)AssetClassID.MeshFilter)
                {
                    long meshId = compExt.baseField["m_Mesh"]["m_PathID"].AsLong;
                    if (meshNameMap.TryGetValue(meshId, out string mName))
                    {
                        outInfo.MeshName = mName;
                        outInfo.ScaleX = curScale.x;
                        outInfo.ScaleY = curScale.y;
                        outInfo.ScaleZ = curScale.z;
                        foundMesh = true;
                    }
                }
                else if (compExt.info.TypeId == (int)AssetClassID.MeshRenderer)
                {
                    var matArr = compExt.baseField["m_Materials"]["Array"].Children;
                    if (matArr.Count > 0)
                    {
                        var matExt = am.GetExtAsset(afileInst, matArr[0]);
                        if (matExt.baseField != null)
                        {
                            var saved = matExt.baseField["m_SavedProperties"];
                            var texEnvs = saved["m_TexEnvs"]["Array"].Children;
                            foreach (var te in texEnvs)
                            {
                                string prop = te["first"].AsString;
                                var texPtr = te["second"]["m_Texture"];
                                long texId = texPtr["m_PathID"].AsLong;
                                if (texId != 0)
                                {
                                    string tName = null;
                                    var texExt = am.GetExtAsset(afileInst, texPtr);
                                    if (texExt.baseField != null)
                                        tName = Sanitize(texExt.baseField["m_Name"].AsString);
                                    if (string.IsNullOrEmpty(tName))
                                        texNameMap.TryGetValue(texId, out tName);
                                    if (!string.IsNullOrEmpty(tName))
                                    {
                                        if (prop == "_BaseMap" || prop == "_MainTex")
                                            outInfo.BaseTexName = tName;
                                        else if (prop == "_BumpMap")
                                            outInfo.BumpTexName = tName;
                                    }
                                }
                            }
                            var floats = saved["m_Floats"]["Array"].Children;
                            foreach (var fl in floats)
                            {
                                string prop = fl["first"].AsString;
                                if (prop == "_Metallic") outInfo.Metallic = fl["second"].AsFloat;
                                else if (prop == "_Smoothness") outInfo.Smoothness = fl["second"].AsFloat;
                                else if (prop == "_BumpScale") outInfo.BumpScale = fl["second"].AsFloat;
                            }
                            var colors = saved["m_Colors"]["Array"].Children;
                            foreach (var cl in colors)
                            {
                                string prop = cl["first"].AsString;
                                if (prop == "_BaseColor" || prop == "_Color")
                                {
                                    var c = cl["second"];
                                    outInfo.ColorR = c["r"].AsFloat;
                                    outInfo.ColorG = c["g"].AsFloat;
                                    outInfo.ColorB = c["b"].AsFloat;
                                    outInfo.ColorA = c["a"].AsFloat;
                                }
                            }
                        }
                    }
                }
            }

            if (foundMesh) return true;

            foreach (var childPtr in tfField["m_Children"]["Array"].Children)
            {
                var childTfExt = am.GetExtAsset(afileInst, childPtr);
                if (childTfExt.baseField == null) continue;
                var childGoExt = am.GetExtAsset(afileInst, childTfExt.baseField["m_GameObject"]);
                if (childGoExt.baseField == null) continue;

                if (FindFirstMeshAndMaterialRecursive(am, afileInst, childTfExt.baseField, childGoExt.baseField, curScale, meshNameMap, texNameMap, outInfo))
                    return true;
            }
            return false;
        }

        private static Dictionary<long, string> BuildMeshNameMap(AssetsManager am, AssetsFileInstance afileInst)
        {
            var map = new Dictionary<long, string>();
            foreach (var mfInfo in afileInst.file.GetAssetsOfType(AssetClassID.MeshFilter))
            {
                try
                {
                    var mf = am.GetBaseField(afileInst, mfInfo);
                    long meshId = mf["m_Mesh"]["m_PathID"].AsLong;
                    if (meshId == 0 || map.ContainsKey(meshId)) continue;

                    var goExt = am.GetExtAsset(afileInst, mf["m_GameObject"]);
                    if (goExt.baseField == null) continue;
                    string name = goExt.baseField["m_Name"].AsString;

                    if (string.IsNullOrEmpty(name) || name == "default")
                    {
                        var comps = goExt.baseField["m_Component"]["Array"].Children;
                        AssetTypeValueField tfField = null;
                        foreach (var c in comps)
                        {
                            var compExt = am.GetExtAsset(afileInst, c["component"]);
                            if (compExt.baseField != null && compExt.info.TypeId == (int)AssetClassID.Transform)
                            {
                                tfField = compExt.baseField;
                                break;
                            }
                        }

                        int guard = 0;
                        while (tfField != null && guard++ < 8)
                        {
                            long fatherId = tfField["m_Father"]["m_PathID"].AsLong;
                            if (fatherId == 0) break;
                            var fatherTf = am.GetExtAsset(afileInst, tfField["m_Father"]);
                            if (fatherTf.baseField == null) break;
                            tfField = fatherTf.baseField;
                            var parentGo = am.GetExtAsset(afileInst, tfField["m_GameObject"]);
                            if (parentGo.baseField != null)
                            {
                                string candidate = parentGo.baseField["m_Name"].AsString;
                                if (!string.IsNullOrEmpty(candidate) && candidate != "default")
                                    name = candidate;
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(name) && name != "default")
                        map[meshId] = Sanitize(name);
                }
                catch { }
            }
            return map;
        }

        private static void WriteBinaryMesh(string path, Vector3[] verts, Vector3[] norms, Vector2[] uvs, int[] indices)
        {
            using var bw = new BinaryWriter(File.Open(path, FileMode.Create, FileAccess.Write));
            bw.Write(verts.Length);
            bw.Write(norms != null);
            bw.Write(uvs != null);
            bw.Write(indices.Length);
            for (int i = 0; i < verts.Length; i++)
            {
                bw.Write(verts[i].x);
                bw.Write(verts[i].y);
                bw.Write(verts[i].z);
            }
            if (norms != null)
            {
                for (int i = 0; i < norms.Length; i++)
                {
                    bw.Write(norms[i].x);
                    bw.Write(norms[i].y);
                    bw.Write(norms[i].z);
                }
            }
            if (uvs != null)
            {
                for (int i = 0; i < uvs.Length; i++)
                {
                    bw.Write(uvs[i].x);
                    bw.Write(uvs[i].y);
                }
            }
            for (int i = 0; i < indices.Length; i++)
                bw.Write(indices[i]);
        }

        private static Mesh ReadBinaryMesh(string path, string name)
        {
            try
            {
                using var br = new BinaryReader(File.OpenRead(path));
                int vCount = br.ReadInt32();
                bool hasNorms = br.ReadBoolean();
                bool hasUvs = br.ReadBoolean();
                int idxCount = br.ReadInt32();

                var verts = new Vector3[vCount];
                for (int i = 0; i < vCount; i++)
                    verts[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                Vector3[] norms = null;
                if (hasNorms)
                {
                    norms = new Vector3[vCount];
                    for (int i = 0; i < vCount; i++)
                        norms[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                }

                Vector2[] uvs = null;
                if (hasUvs)
                {
                    uvs = new Vector2[vCount];
                    for (int i = 0; i < vCount; i++)
                        uvs[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                }

                var indices = new int[idxCount];
                for (int i = 0; i < idxCount; i++)
                    indices[i] = br.ReadInt32();

                var mesh = new Mesh { name = name };
                if (vCount > 65535)
                    mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = verts;
                if (norms != null) mesh.normals = norms;
                if (uvs != null) mesh.uv = uvs;
                mesh.triangles = indices;
                if (norms == null) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                if (uvs != null) mesh.RecalculateTangents();
                return mesh;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CogVR] Failed reading cached mesh {name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Writes a Font asset's embedded TrueType data to fonts/&lt;name&gt;.ttf.</summary>
        private static void ExtractFont(AssetsManager am, AssetsFileInstance afileInst, AssetFileInfo info, string outDir)
        {
            try
            {
                var bf = am.GetBaseField(afileInst, info);
                string name = bf["m_Name"].AsString;
                if (string.IsNullOrEmpty(name)) return;
                var arr = bf["m_FontData"]["Array"];
                byte[] data = null;
                try { data = arr.AsByteArray; } catch { }
                if (data == null || data.Length == 0)
                {
                    var kids = arr.Children;
                    data = new byte[kids.Count];
                    for (int i = 0; i < kids.Count; i++) data[i] = unchecked((byte)kids[i].AsInt);
                }
                if (data.Length < 12) return;   // no embedded font data
                foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                File.WriteAllBytes(Path.Combine(outDir, name + ".ttf"), data);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CogVR] Runtime skipped Font {info.PathId}: {ex.Message}");
            }
        }

        private static void ExtractEnglishLocFromTextAssets(AssetsManager am, AssetsFileInstance afileInst, string englishOutDir, string uiOutDir)
        {
            Directory.CreateDirectory(englishOutDir);
            Directory.CreateDirectory(uiOutDir);
            string levelInfoDest = Path.Combine(englishOutDir, "levelInfo.txt");
            string stringLibDest = Path.Combine(englishOutDir, "stringLibrary.txt");
            string font18Dest = Path.Combine(englishOutDir, "font18.txt");
            string uiAnimDest = Path.Combine(uiOutDir, "assetLibrary.txt");   // menu animations
            string symbolsDest = Path.Combine(uiOutDir, "fontSymbols24.txt"); // award symbol glyphs

            bool wroteLevelInfo = File.Exists(levelInfoDest);
            bool wroteStringLib = File.Exists(stringLibDest);
            bool wroteFont18 = File.Exists(font18Dest);
            bool wroteUiAnim = File.Exists(uiAnimDest);
            bool wroteSymbols = File.Exists(symbolsDest);

            foreach (var info in afileInst.file.GetAssetsOfType(AssetClassID.TextAsset))
            {
                if (wroteLevelInfo && wroteStringLib && wroteFont18 && wroteUiAnim && wroteSymbols)
                    break;
                try
                {
                    var bf = am.GetBaseField(afileInst, info);
                    string name = bf["m_Name"].AsString;
                    if (!wroteLevelInfo && string.Equals(name, "levelInfo", StringComparison.OrdinalIgnoreCase))
                    {
                        string text = bf["m_Script"].AsString;
                        if (!string.IsNullOrEmpty(text) && text.IndexOf("Rearrange the gears", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            File.WriteAllText(levelInfoDest, text, Encoding.UTF8);
                            wroteLevelInfo = true;
                        }
                    }
                    else if (!wroteStringLib && string.Equals(name, "stringLibrary", StringComparison.OrdinalIgnoreCase))
                    {
                        string text = bf["m_Script"].AsString;
                        if (!string.IsNullOrEmpty(text) && text.IndexOf("CHALLENGE LOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            File.WriteAllText(stringLibDest, text, Encoding.UTF8);
                            wroteStringLib = true;
                        }
                    }
                    else if (!wroteUiAnim && string.Equals(name, "assetLibrary", StringComparison.OrdinalIgnoreCase))
                    {
                        string text = bf["m_Script"].AsString;
                        if (!string.IsNullOrEmpty(text) && text.IndexOf("ANIMATIONCOUNT", StringComparison.Ordinal) >= 0)
                        {
                            File.WriteAllText(uiAnimDest, text, Encoding.UTF8);
                            wroteUiAnim = true;
                        }
                    }
                    else if (!wroteSymbols && string.Equals(name, "fontSymbols24", StringComparison.OrdinalIgnoreCase))
                    {
                        string text = bf["m_Script"].AsString;
                        if (!string.IsNullOrEmpty(text))
                        {
                            File.WriteAllText(symbolsDest, text, Encoding.UTF8);
                            wroteSymbols = true;
                        }
                    }
                    else if (!wroteFont18 && string.Equals(name, "font18", StringComparison.OrdinalIgnoreCase))
                    {
                        string text = bf["m_Script"].AsString;
                        if (!string.IsNullOrEmpty(text))
                        {
                            File.WriteAllText(font18Dest, text, Encoding.UTF8);
                            wroteFont18 = true;
                        }
                    }
                }
                catch { }
            }
        }

        private static int ExtractPuzzlesFromResourcesAssets(string assetsPath, string outDir)
        {
            byte[] data = File.ReadAllBytes(assetsPath);
            byte[] signature = Encoding.ASCII.GetBytes("#cogs-puzzle v1.0");
            int count = 0;

            for (int i = 4; i <= data.Length - signature.Length; i++)
            {
                if (!MatchesAt(data, i, signature)) continue;

                int scriptLen = BitConverter.ToInt32(data, i - 4);
                if (scriptLen <= 0 || i + scriptLen > data.Length) continue;

                string name = FindPrecedingAssetName(data, i - 4);
                if (string.IsNullOrEmpty(name)) name = $"puzzle_{count}";

                string scriptText = Encoding.UTF8.GetString(data, i, scriptLen);
                File.WriteAllText(Path.Combine(outDir, $"{Sanitize(name)}.puzzle"), scriptText, Encoding.UTF8);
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
                if (nameLen <= 1 || nameLen > 64) continue;

                int padded = (nameLen + 3) & ~3;
                if (padded + 4 == back)
                    return Encoding.UTF8.GetString(data, scriptLenOffset - back + 4, nameLen);
            }
            return null;
        }

        /// <summary>Stream.Read may return fewer bytes than asked for: keep reading until the buffer is full or the file ends.</summary>
        private static int ReadFully(Stream fs, byte[] buffer)
        {
            int got = 0;
            while (got < buffer.Length)
            {
                int n = fs.Read(buffer, got, buffer.Length - got);
                if (n <= 0) break;
                got += n;
            }
            return got;
        }

        private static bool MatchesAt(byte[] data, int offset, byte[] pattern)
        {
            for (int j = 0; j < pattern.Length; j++)
            {
                if (data[offset + j] != pattern[j]) return false;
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

        private static int GetFormatByteSize(byte format) => format switch
        {
            0 => 4,
            1 => 2,
            2 => 1,
            3 => 1,
            4 => 2,
            5 => 2,
            6 => 1,
            7 => 1,
            8 => 2,
            9 => 2,
            10 => 4,
            11 => 4,
            _ => 4
        };

        private static float ReadComponent(byte[] buf, int off, byte format)
        {
            if (format == 1) return HalfToFloatManaged(BitConverter.ToUInt16(buf, off));
            return BitConverter.ToSingle(buf, off);
        }

        private static float HalfToFloatManaged(ushort h)
        {
            int s = (h >> 15) & 1;
            int e = (h >> 10) & 0x1F;
            int f = h & 0x3FF;
            if (e == 0)
                return (s == 1 ? -1f : 1f) * (f / 1024f) * (1f / 16384f);
            if (e == 31)
                return f == 0 ? (s == 1 ? float.NegativeInfinity : float.PositiveInfinity) : float.NaN;
            int bits = (s << 31) | ((e + 112) << 23) | (f << 13);
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        private static Vector3 ReadVec3(byte[] buf, int off, byte format)
        {
            int step = GetFormatByteSize(format);
            return new Vector3(
                ReadComponent(buf, off, format),
                ReadComponent(buf, off + step, format),
                ReadComponent(buf, off + step * 2, format));
        }

        private static Vector2 ReadVec2(byte[] buf, int off, byte format)
        {
            int step = GetFormatByteSize(format);
            return new Vector2(
                ReadComponent(buf, off, format),
                ReadComponent(buf, off + step, format));
        }

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            foreach (char c in Path.GetInvalidFileNameChars())
                s = s.Replace(c, '_');
            return s.Trim();
        }
    }
}
