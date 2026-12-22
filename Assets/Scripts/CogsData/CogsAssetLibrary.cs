using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace CogVR.CogsData
{
    /// <summary>
    /// Resolves imported Cogs puzzles, localization files, meshes, textures, and materials at runtime
    /// from Application.persistentDataPath/CogsData or Application.streamingAssetsPath/CogsData.
    /// </summary>
    public class CogsAssetLibrary : MonoBehaviour
    {
        public static CogsAssetLibrary Instance { get; private set; }

        public List<LevelEntry> Levels { get; private set; } = new List<LevelEntry>();
        public bool IsReady { get; private set; }

        [Header("Materials (assign real URP assets to prevent Quest shader stripping)")]
        [SerializeField] private Material woodMaterial;
        [SerializeField] private Material ironMaterial;
        [SerializeField] private Material goldMaterial;
        [SerializeField] private Material pipeMaterial;
        [SerializeField] private Material steamParticleMaterial;

        public Material SteamParticleMaterial => steamParticleMaterial;

        private string _persistentRoot;
        private string _streamingRoot;
        private string _stringLibraryText;
        private string _font18MetricsText;
        private readonly Dictionary<string, Texture2D> _scrollerTexCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, Mesh> _importedMeshes = new Dictionary<string, Mesh>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Texture2D> _importedTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AudioClip> _importedAudio = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GameObject> _importedPrefabs = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RuntimePrefabInfo> _runtimePrefabs = new Dictionary<string, RuntimePrefabInfo>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Material> _runtimePrefabMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Material> _materialCache = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

        public RuntimeUiSceneCatalog RuntimeUiScene { get; private set; }

        /// <summary>Menu animation definitions (assetLibrary.txt from the player's Cogs_Data), or null.</summary>
        public string UiAnimationText { get; private set; }

        /// <summary>Glyph rectangles for the award-symbol font (fontSymbols24.txt), or null.</summary>
        public string SymbolFontMetricsText { get; private set; }

        private Dictionary<string, string> _stringTable;
        public bool HasImportedAssets => _importedMeshes.Count > 0 && _importedTextures.Count > 0;
        public event Action OnAssetsLoaded;

        public void RegisterRuntimeUiScene(RuntimeUiSceneCatalog scene)
        {
            RuntimeUiScene = scene;
        }

        public void RegisterRuntimeTexture(string name, Texture2D tex)
        {
            if (!string.IsNullOrEmpty(name) && tex != null)
                _importedTextures[name] = tex;
        }

        public void RegisterRuntimeMesh(string name, Mesh mesh)
        {
            if (!string.IsNullOrEmpty(name) && mesh != null)
                _importedMeshes[name] = mesh;
        }

        public void RegisterRuntimeAudio(string name, AudioClip clip)
        {
            if (!string.IsNullOrEmpty(name) && clip != null)
                _importedAudio[name] = clip;
        }

        /// <summary>Imported prefab summary (mesh, textures, material values) by prefab name, or null.</summary>
        public RuntimePrefabInfo FindPrefabInfo(string name)
        {
            return !string.IsNullOrEmpty(name) && _runtimePrefabs.TryGetValue(name, out var info) ? info : null;
        }

        public void RegisterRuntimePrefabInfo(RuntimePrefabInfo info)
        {
            if (info != null && !string.IsNullOrEmpty(info.Name))
                _runtimePrefabs[info.Name] = info;
        }

        public Mesh FindMesh(params string[] names)
        {
            foreach (string n in names)
            {
                if (!string.IsNullOrEmpty(n) && _importedMeshes.TryGetValue(n, out var m))
                    return m;
            }
            return null;
        }

        public Texture2D FindTexture(params string[] names)
        {
            foreach (string n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                var t = FindImportedTexture(n);
                if (t != null) return t;
            }
            return null;
        }

        public IEnumerator EnsureAssetsReady(Action<string> onStatus, Action<bool, string> onComplete)
        {
            if (HasImportedAssets)
            {
                OnAssetsLoaded?.Invoke();
                onComplete?.Invoke(true, "Ready");
                yield break;
            }

            bool ok = false;
            string msg = null;
            yield return CogsRuntimeImporter.EnsureImportedAndLoad(this, onStatus, (success, statusMsg) =>
            {
                ok = success;
                msg = statusMsg;
            });

            if (ok)
                OnAssetsLoaded?.Invoke();
            onComplete?.Invoke(ok, msg);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            _persistentRoot = Path.Combine(Application.persistentDataPath, "CogsData");
            _streamingRoot = Path.Combine(Application.streamingAssetsPath, "CogsData");
            EnsureDefaultMaterials();
            IndexResourcesAssets();
        }

        private void IndexResourcesAssets()
        {
            foreach (var mesh in Resources.LoadAll<Mesh>("CogsImported/Models"))
                _importedMeshes[mesh.name] = mesh;

            foreach (var tex in Resources.LoadAll<Texture2D>("CogsImported/Textures"))
                _importedTextures[tex.name] = tex;

            foreach (var clip in Resources.LoadAll<AudioClip>("CogsImported/Audio"))
                _importedAudio[clip.name] = clip;

            foreach (var prefab in Resources.LoadAll<GameObject>("CogsImported/Prefabs"))
                _importedPrefabs[prefab.name] = prefab;

            if (_importedMeshes.Count > 0 || _importedTextures.Count > 0 || _importedAudio.Count > 0 || _importedPrefabs.Count > 0)
                Debug.Log($"[CogVR] Indexed {_importedMeshes.Count} meshes, {_importedTextures.Count} textures, {_importedAudio.Count} audio clips, {_importedPrefabs.Count} prefabs.");
        }

        private static ModelDef FindModelDef(PuzzleData puzzle, string meshId)
        {
            if (puzzle == null || string.IsNullOrEmpty(meshId)) return null;
            var byName = puzzle.Models.Find(m => string.Equals(m.Name, meshId, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName;
            if (int.TryParse(meshId, out int idx) && idx >= 0 && idx < puzzle.Models.Count)
                return puzzle.Models[idx];
            return null;
        }

        private static MaterialDef FindMaterialDef(PuzzleData puzzle, string matId)
        {
            if (puzzle == null || string.IsNullOrEmpty(matId)) return null;
            var byName = puzzle.Materials.Find(m => string.Equals(m.Name, matId, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName;
            if (int.TryParse(matId, out int idx) && idx >= 0 && idx < puzzle.Materials.Count)
                return puzzle.Materials[idx];
            return null;
        }

        public Material ResolvePrefabMaterial(PuzzleData puzzle, GadgetData gadget)
        {
            // Keep puzzle-local named MATERIAL overrides (like matFrame -> pyramid.dds) and wood/tile tuned materials
            if (!string.IsNullOrEmpty(gadget.MaterialId) && puzzle != null &&
                puzzle.Materials.Exists(m => !string.IsNullOrEmpty(m.Name) && string.Equals(m.Name, gadget.MaterialId, StringComparison.OrdinalIgnoreCase)))
                return null;

            string matHint = ((!string.IsNullOrEmpty(gadget.LibMaterial) ? gadget.LibMaterial : gadget.MaterialId) ?? "").ToLowerInvariant();
            if (matHint.Contains("wood") || matHint.Contains("tile"))
                return null;

            var prefab = ResolvePrefab(puzzle, gadget);
            if (prefab != null)
            {
                var mr = prefab.GetComponentInChildren<MeshRenderer>();
                return mr != null ? mr.sharedMaterial : null;
            }

            var rtPrefab = ResolveRuntimePrefabInfo(puzzle, gadget);
            if (rtPrefab != null)
                return GetOrCreateRuntimePrefabMaterial(rtPrefab);

            return null;
        }

        public Vector3 ResolvePrefabMeshScale(PuzzleData puzzle, GadgetData gadget, Mesh resolvedMesh)
        {
            if (resolvedMesh == null || resolvedMesh.name.StartsWith("Procedural", StringComparison.OrdinalIgnoreCase))
                return Vector3.one;

            var prefab = ResolvePrefab(puzzle, gadget);
            if (prefab != null)
            {
                var mf = prefab.GetComponentInChildren<MeshFilter>();
                if (mf != null)
                {
                    Vector3 s = mf.transform.localScale;
                    if (mf.transform != prefab.transform)
                        s = Vector3.Scale(s, prefab.transform.localScale);
                    return s;
                }
            }

            var rtPrefab = ResolveRuntimePrefabInfo(puzzle, gadget);
            if (rtPrefab != null)
                return new Vector3(rtPrefab.ScaleX, rtPrefab.ScaleY, rtPrefab.ScaleZ);

            // Imported .obj meshes in Unity have X negated on the Mesh asset and (-1, 1, 1) on the prefab child
            return new Vector3(-1f, 1f, 1f);
        }

        private const float DarkStageMetalScale = 0.75f;
        private const float DarkStageGlossBoost = 0.1f;

        private Material GetOrCreateRuntimePrefabMaterial(RuntimePrefabInfo info)
        {
            if (info == null) return null;
            if (_runtimePrefabMaterials.TryGetValue(info.Name, out var cached))
                return cached;

            Shader lit = (woodMaterial != null && woodMaterial.shader != null)
                ? woodMaterial.shader
                : (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            var mat = new Material(lit) { name = info.Name + "_Mat" };

            // The original material's colour and finish (copper pipes, glossy balloons...). The stage
            // is dark with little to reflect, so strong metal would read dull: trade a little of the
            // metal for a sharper highlight from the stage light.
            var col = new Color(info.ColorR, info.ColorG, info.ColorB, 1f);
            mat.color = col;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", info.Metallic * DarkStageMetalScale);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", Mathf.Min(0.92f, info.Smoothness + DarkStageGlossBoost));

            Texture2D albedo = FindImportedTexture(info.BaseTexName);
            if (albedo != null)
            {
                mat.mainTexture = albedo;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            }

            bool sameAsAlbedo = !string.IsNullOrEmpty(info.BumpTexName) &&
                                string.Equals(info.BumpTexName, info.BaseTexName, StringComparison.OrdinalIgnoreCase);
            Texture2D bump = sameAsAlbedo ? null : FindImportedTexture(info.BumpTexName);
            if (bump != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", bump);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", info.BumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }

            _runtimePrefabMaterials[info.Name] = mat;
            return mat;
        }

        private RuntimePrefabInfo ResolveRuntimePrefabInfo(PuzzleData puzzle, GadgetData gadget)
        {
            if (_runtimePrefabs.Count == 0) return null;

            string matHint = ((!string.IsNullOrEmpty(gadget.LibMaterial) ? gadget.LibMaterial : gadget.MaterialId) ?? "").ToLowerInvariant();
            string baseName = null;

            var modelDef = FindModelDef(puzzle, gadget.MeshId);
            if (modelDef != null && !string.IsNullOrEmpty(modelDef.MeshPath))
                baseName = Path.GetFileNameWithoutExtension(modelDef.MeshPath);

            if (string.IsNullOrEmpty(baseName))
                baseName = gadget.LibMesh;

            if (string.IsNullOrEmpty(baseName))
                return null;

            string lower = baseName.ToLowerInvariant();
            if (lower == "balloon")
            {
                if (matHint.Contains("red") && _runtimePrefabs.TryGetValue("balloonRed", out var r)) return r;
                if (matHint.Contains("blue") && _runtimePrefabs.TryGetValue("balloonBlue", out var b)) return b;
                if (matHint.Contains("yellow") && _runtimePrefabs.TryGetValue("balloonYellow", out var y)) return y;
                if (_runtimePrefabs.TryGetValue("balloonGreen", out var g)) return g;
            }
            if (lower == "bell01")
            {
                if (matHint.Contains("gold") && _runtimePrefabs.TryGetValue("chimeGold", out var cg)) return cg;
                if (matHint.Contains("copper") && _runtimePrefabs.TryGetValue("chimeCopper", out var cc)) return cc;
                if (_runtimePrefabs.TryGetValue("chimeSilver", out var cs)) return cs;
            }
            if (lower == "meshgear" || lower == "gear03")
            {
                if (matHint.Contains("gold") && _runtimePrefabs.TryGetValue("gear03gold", out var gg)) return gg;
                if (matHint.Contains("copper") && _runtimePrefabs.TryGetValue("gear03Copper", out var gc)) return gc;
                if (_runtimePrefabs.TryGetValue("gear03", out var gs)) return gs;
            }

            if (_runtimePrefabs.TryGetValue(baseName, out var exact))
                return exact;

            string alias = MapMeshAlias(baseName);
            if (!string.IsNullOrEmpty(alias) && _runtimePrefabs.TryGetValue(alias, out var aliased))
                return aliased;

            string compact = lower.Replace("-", "").Replace("_", "");
            foreach (var kv in _runtimePrefabs)
            {
                if (kv.Key.ToLowerInvariant().Replace("-", "").Replace("_", "") == compact)
                    return kv.Value;
            }
            return null;
        }

        public GameObject ResolvePrefab(PuzzleData puzzle, GadgetData gadget)
        {
            if (_importedPrefabs.Count == 0) return null;

            string matHint = ((!string.IsNullOrEmpty(gadget.LibMaterial) ? gadget.LibMaterial : gadget.MaterialId) ?? "").ToLowerInvariant();
            string baseName = null;

            var modelDef = FindModelDef(puzzle, gadget.MeshId);
            if (modelDef != null && !string.IsNullOrEmpty(modelDef.MeshPath))
                baseName = Path.GetFileNameWithoutExtension(modelDef.MeshPath);

            if (string.IsNullOrEmpty(baseName))
                baseName = gadget.LibMesh;

            if (string.IsNullOrEmpty(baseName))
                return null;

            // Color/material-specific prefab variants (balloons, chimes, gears, splitGears)
            string lower = baseName.ToLowerInvariant();
            if (lower == "balloon")
            {
                if (matHint.Contains("red") && _importedPrefabs.TryGetValue("balloonRed", out var r)) return r;
                if (matHint.Contains("blue") && _importedPrefabs.TryGetValue("balloonBlue", out var b)) return b;
                if (matHint.Contains("yellow") && _importedPrefabs.TryGetValue("balloonYellow", out var y)) return y;
                if (_importedPrefabs.TryGetValue("balloonGreen", out var g)) return g;
            }
            if (lower == "bell01")
            {
                if (matHint.Contains("gold") && _importedPrefabs.TryGetValue("chimeGold", out var cg)) return cg;
                if (matHint.Contains("copper") && _importedPrefabs.TryGetValue("chimeCopper", out var cc)) return cc;
                if (_importedPrefabs.TryGetValue("chimeSilver", out var cs)) return cs;
            }
            if (lower == "meshgear" || lower == "gear03")
            {
                if (matHint.Contains("gold") && _importedPrefabs.TryGetValue("gear03gold", out var gg)) return gg;
                if (matHint.Contains("copper") && _importedPrefabs.TryGetValue("gear03Copper", out var gc)) return gc;
                if (_importedPrefabs.TryGetValue("gear03", out var gs)) return gs;
            }

            if (_importedPrefabs.TryGetValue(baseName, out var exact))
                return exact;

            string alias = MapMeshAlias(baseName);
            if (!string.IsNullOrEmpty(alias) && _importedPrefabs.TryGetValue(alias, out var aliased))
                return aliased;

            // Normalized lookup against _importedPrefabs
            string compact = lower.Replace("-", "").Replace("_", "");
            foreach (var kv in _importedPrefabs)
            {
                if (kv.Key.ToLowerInvariant().Replace("-", "").Replace("_", "") == compact)
                    return kv.Value;
            }

            return null;
        }

        public AudioClip ResolveAudio(params string[] names)
        {
            foreach (string n in names)
            {
                if (!string.IsNullOrEmpty(n) && _importedAudio.TryGetValue(n, out var clip))
                    return clip;
            }
            return null;
        }

        public Material CreateCreditsScrollerMaterial(string libStringKey, Material baseParchmentMat)
        {
            if (string.IsNullOrEmpty(libStringKey))
                libStringKey = "strCredits";

            Shader litShader = baseParchmentMat != null && baseParchmentMat.shader != null
                ? baseParchmentMat.shader
                : (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            Material mat = baseParchmentMat != null ? new Material(baseParchmentMat) : new Material(litShader);

            if (!_scrollerTexCache.TryGetValue(libStringKey, out Texture2D creditsTex) || creditsTex == null)
            {
                creditsTex = BuildCreditsScrollerTexture(libStringKey);
                if (creditsTex != null)
                    _scrollerTexCache[libStringKey] = creditsTex;
            }

            if (creditsTex != null)
            {
                mat.mainTexture = creditsTex;
                mat.mainTextureScale = new Vector2(1f, 0.25f);
                mat.mainTextureOffset = Vector2.zero;
                if (mat.HasProperty("_BaseMap"))
                {
                    mat.SetTexture("_BaseMap", creditsTex);
                    mat.SetTextureScale("_BaseMap", new Vector2(1f, 0.25f));
                    mat.SetTextureOffset("_BaseMap", Vector2.zero);
                }
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", Color.white);
                mat.color = Color.white;
            }

            return mat;
        }

        private Texture2D BuildCreditsScrollerTexture(string libStringKey)
        {
            if (string.IsNullOrEmpty(_stringLibraryText))
            {
                string p1 = Path.Combine(_persistentRoot ?? "", "loc/english/stringLibrary.txt");
                string p2 = Path.Combine(_streamingRoot ?? "", "loc/english/stringLibrary.txt");
                if (File.Exists(p1)) _stringLibraryText = File.ReadAllText(p1);
                else if (File.Exists(p2)) _stringLibraryText = File.ReadAllText(p2);
            }
            if (string.IsNullOrEmpty(_font18MetricsText))
            {
                string f1 = Path.Combine(_persistentRoot ?? "", "loc/english/font18.txt");
                string f2 = Path.Combine(_streamingRoot ?? "", "loc/english/font18.txt");
                if (File.Exists(f1)) _font18MetricsText = File.ReadAllText(f1);
                else if (File.Exists(f2)) _font18MetricsText = File.ReadAllText(f2);
            }

            if (!_importedTextures.TryGetValue("font18black", out Texture2D fontTex) || fontTex == null)
                fontTex = Resources.Load<Texture2D>("CogsImported/Textures/font18black");
            if (!_importedTextures.TryGetValue("parchment", out Texture2D parchTex) || parchTex == null)
                parchTex = Resources.Load<Texture2D>("CogsImported/Textures/parchment");

            if (fontTex == null || string.IsNullOrEmpty(_stringLibraryText) || string.IsNullOrEmpty(_font18MetricsText))
                return null;

            string rawCredits = ExtractLibraryString(_stringLibraryText, libStringKey);
            if (string.IsNullOrEmpty(rawCredits))
                return null;

            RectInt[] glyphs = ParseFontMetrics(_font18MetricsText);
            Color32[] fontPx = ReadTexturePixelsSafe(fontTex, out int fontW, out int fontH);

            const int dstW = 1024;
            const int dstH = 4096;
            var dstPx = new Color32[dstW * dstH];

            if (parchTex != null)
            {
                Color32[] parchPx = ReadTexturePixelsSafe(parchTex, out int pw, out int ph);
                for (int y = 0; y < dstH; y++)
                {
                    int py = ((y * ph) / dstW) % ph;
                    int pRow = py * pw;
                    int dRow = y * dstW;
                    for (int x = 0; x < dstW; x++)
                    {
                        int px = (x * pw) / dstW;
                        Color32 c = parchPx[pRow + px];
                        if (c.a < 255)
                        {
                            int pa = c.a;
                            int invPa = 255 - pa;
                            c.r = (byte)((c.r * pa + 55 * invPa) / 255);
                            c.g = (byte)((c.g * pa + 34 * invPa) / 255);
                            c.b = (byte)((c.b * pa + 14 * invPa) / 255);
                            c.a = 255;
                        }
                        dstPx[dRow + x] = c;
                    }
                }
            }
            else
            {
                var cream = new Color32(245, 222, 168, 255);
                for (int i = 0; i < dstPx.Length; i++) dstPx[i] = cream;
            }

            // Render centered credit lines using Cogs' embedded bitmap font & flourishes (scale ~0.72 to fit 4096px cleanly)
            const float glyphScale = 0.70f;
            const int baseLineStep = 37;
            const int spaceAdvance = 14;
            const int charGap = 2;

            string[] lines = rawCredits.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int cursorY = 24;

            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line))
                {
                    cursorY += baseLineStep;
                    continue;
                }

                int totalW = 0;
                int maxH = 0;
                for (int i = 0; i < line.Length; i++)
                {
                    int code = line[i];
                    if (code == ' ')
                    {
                        totalW += spaceAdvance;
                        continue;
                    }
                    if (code >= 0 && code < glyphs.Length && glyphs[code].width > 0 && glyphs[code].height > 0)
                    {
                        int gw = Mathf.Max(1, Mathf.RoundToInt(glyphs[code].width * glyphScale));
                        int gh = Mathf.Max(1, Mathf.RoundToInt(glyphs[code].height * glyphScale));
                        totalW += gw + charGap;
                        if (gh > maxH) maxH = gh;
                    }
                }
                if (totalW > charGap) totalW -= charGap;
                if (maxH == 0)
                {
                    cursorY += baseLineStep;
                    continue;
                }

                int drawX = (dstW - totalW) / 2;
                int lineAdvance = Mathf.Max(baseLineStep, maxH + 8);

                for (int i = 0; i < line.Length; i++)
                {
                    int code = line[i];
                    if (code == ' ')
                    {
                        drawX += spaceAdvance;
                        continue;
                    }
                    if (code < 0 || code >= glyphs.Length) continue;
                    RectInt gr = glyphs[code];
                    if (gr.width <= 0 || gr.height <= 0) continue;

                    int gw = Mathf.Max(1, Mathf.RoundToInt(gr.width * glyphScale));
                    int gh = Mathf.Max(1, Mathf.RoundToInt(gr.height * glyphScale));
                    int yOffset = (maxH - gh) / 2;

                    for (int dy = 0; dy < gh; dy++)
                    {
                        int dstY = cursorY + yOffset + dy;
                        if (dstY < 0 || dstY >= dstH) continue;
                        float syF = gr.yMin + (dy + 0.5f) / glyphScale;
                        int sy = Mathf.Clamp(Mathf.FloorToInt(syF), 0, fontH - 1);
                        int srcRow = sy * fontW;
                        int dstRow = dstY * dstW;

                        for (int dx = 0; dx < gw; dx++)
                        {
                            int dstX = drawX + dx;
                            if (dstX < 0 || dstX >= dstW) continue;
                            float sxF = gr.xMin + (dx + 0.5f) / glyphScale;
                            int sx = Mathf.Clamp(Mathf.FloorToInt(sxF), 0, fontW - 1);
                            Color32 fg = fontPx[srcRow + sx];
                            if (fg.a <= 4) continue;

                            // Warm dark sepia-black engraving ink blended smoothly onto parchment
                            Color32 bg = dstPx[dstRow + dstX];
                            int a = fg.a;
                            int invA = 255 - a;
                            int inkR = Mathf.Min(255, fg.r + 28);
                            int inkG = Mathf.Min(255, fg.g + 18);
                            int inkB = Mathf.Min(255, fg.b + 10);
                            dstPx[dstRow + dstX] = new Color32(
                                (byte)((inkR * a + bg.r * invA) / 255),
                                (byte)((inkG * a + bg.g * invA) / 255),
                                (byte)((inkB * a + bg.b * invA) / 255),
                                255);
                        }
                    }

                    drawX += gw + charGap;
                }

                cursorY += lineAdvance;
            }

            var outTex = new Texture2D(dstW, dstH, TextureFormat.RGBA32, true);
            outTex.name = $"CreditsScroll_{libStringKey}";
            outTex.wrapMode = TextureWrapMode.Repeat;
            outTex.filterMode = FilterMode.Trilinear;
            outTex.anisoLevel = 4;
            outTex.SetPixels32(dstPx);
            outTex.Apply(true, false);
            return outTex;
        }

        /// <summary>
        /// Looks up an entry of stringLibrary.txt by its exact key (e.g. "strBack").
        /// The file is a list of keys, each followed by a quoted (possibly multi-line) string.
        /// </summary>
        public string GetLibraryString(string key)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(_stringLibraryText))
                return null;
            if (_stringTable == null)
                _stringTable = ParseStringLibrary(_stringLibraryText);
            return _stringTable.TryGetValue(key, out string s) ? s : null;
        }

        private static Dictionary<string, string> ParseStringLibrary(string text)
        {
            var table = new Dictionary<string, string>(StringComparer.Ordinal);
            string lastToken = null;
            int i = 0;
            int n = text.Length;
            while (i < n)
            {
                char c = text[i];
                if (c == '"')
                {
                    int end = text.IndexOf('"', i + 1);
                    if (end < 0) break;
                    if (!string.IsNullOrEmpty(lastToken) && !table.ContainsKey(lastToken))
                        table[lastToken] = text.Substring(i + 1, end - i - 1).Replace("\r\n", "\n").Replace('\r', '\n');
                    lastToken = null;
                    i = end + 1;
                }
                else if (char.IsWhiteSpace(c))
                {
                    i++;
                }
                else
                {
                    int start = i;
                    while (i < n && !char.IsWhiteSpace(text[i]) && text[i] != '"') i++;
                    lastToken = text.Substring(start, i - start);
                }
            }
            return table;
        }

        private static string ExtractLibraryString(string libText, string key)
        {
            int idx = libText.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int firstQuote = libText.IndexOf('"', idx + key.Length);
            if (firstQuote < 0) return null;
            int endQuote = libText.IndexOf('"', firstQuote + 1);
            if (endQuote < 0) return null;
            return libText.Substring(firstQuote + 1, endQuote - firstQuote - 1);
        }

        private static RectInt[] ParseFontMetrics(string metricsText)
        {
            string[] lines = metricsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2) return Array.Empty<RectInt>();
            int count = int.TryParse(lines[0].Trim(), out int c) ? c : (lines.Length - 1);
            var rects = new RectInt[Mathf.Max(count, lines.Length)];
            for (int i = 1; i < lines.Length && (i - 1) < rects.Length; i++)
            {
                string[] p = lines[i].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 4 &&
                    int.TryParse(p[0], out int x1) &&
                    int.TryParse(p[1], out int y1) &&
                    int.TryParse(p[2], out int x2) &&
                    int.TryParse(p[3], out int y2) &&
                    x2 > x1 && y2 > y1)
                {
                    rects[i - 1] = new RectInt(x1, y1, x2 - x1, y2 - y1);
                }
            }
            return rects;
        }

        private static Color32[] ReadTexturePixelsSafe(Texture2D tex, out int w, out int h)
        {
            w = tex.width;
            h = tex.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var readable = new Texture2D(w, h, TextureFormat.RGBA32, false);
            readable.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            readable.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            Color32[] px = readable.GetPixels32();
            Destroy(readable);
            return px;
        }

        private void EnsureDefaultMaterials()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                         ?? Shader.Find("Standard");

            if (woodMaterial == null) woodMaterial = CreateTintMaterial(urpLit, new Color(0.48f, 0.30f, 0.16f), 0.1f, 0.35f);
            if (ironMaterial == null) ironMaterial = CreateTintMaterial(urpLit, new Color(0.38f, 0.40f, 0.43f), 0.85f, 0.55f);
            if (goldMaterial == null) goldMaterial = CreateTintMaterial(urpLit, new Color(0.88f, 0.68f, 0.20f), 0.9f, 0.72f);
            if (pipeMaterial == null) pipeMaterial = CreateTintMaterial(urpLit, new Color(0.68f, 0.42f, 0.24f), 0.8f, 0.6f);
        }

        private static Material CreateTintMaterial(Shader shader, Color color, float metallic, float smoothness)
        {
            var mat = new Material(shader);
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            return mat;
        }

        public IEnumerator LoadLevelCatalog(Action onLoaded = null)
        {
            string levelInfoText = null;
            yield return ReadRelativeText("loc/english/levelInfo.txt", text => levelInfoText = text);
            yield return ReadRelativeText("loc/english/stringLibrary.txt", text => _stringLibraryText = text);
            yield return ReadRelativeText("loc/english/font18.txt", text => _font18MetricsText = text);
            yield return ReadRelativeText("ui/assetLibrary.txt", text => UiAnimationText = text);
            yield return ReadRelativeText("ui/fontSymbols24.txt", text => SymbolFontMetricsText = text);
            _stringTable = null;

            if (!string.IsNullOrEmpty(levelInfoText))
            {
                Levels = LevelInfoParser.Parse(levelInfoText);
                int originals = Levels.Count;
                CogsGeneratedPuzzles.AppendTo(Levels);
                Debug.Log($"[CogVR] Loaded {originals} levels from CogsData" +
                          (Levels.Count > originals ? $", plus {Levels.Count - originals} generated." : "."));
            }
            else
            {
                Debug.LogWarning("[CogVR] Could not find CogsData/loc/english/levelInfo.txt.");
            }

            IsReady = true;
            onLoaded?.Invoke();
        }

        public IEnumerator LoadPuzzle(string puzzlePath, Action<PuzzleData> onLoaded)
        {
            string normalized = puzzlePath.Replace("\\", "/");
            if (normalized.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring("data/".Length);
            if (!normalized.EndsWith(".puzzle", StringComparison.OrdinalIgnoreCase))
                normalized += ".puzzle";

            string text = null;
            yield return ReadRelativeText(normalized, t => text = t);

            if (string.IsNullOrEmpty(text))
            {
                Debug.LogError($"[CogVR] Puzzle not found: {normalized}");
                onLoaded?.Invoke(null);
                yield break;
            }

            var puzzle = PuzzleParser.Parse(Path.GetFileNameWithoutExtension(normalized), text);
            onLoaded?.Invoke(puzzle);
        }

        public Material ResolveMaterial(PuzzleData puzzle, string matId, string libMatId)
        {
            string key = (!string.IsNullOrEmpty(libMatId) ? libMatId : matId) ?? string.Empty;
            string cacheKey = $"{puzzle?.Name ?? "lib"}::{key}";
            if (_materialCache.TryGetValue(cacheKey, out var cached))
                return cached;

            Material baseMat = woodMaterial;
            string lower = key.ToLowerInvariant();
            if (lower.Contains("gold")) baseMat = goldMaterial;
            else if (lower.Contains("gear") || lower.Contains("iron") || lower.Contains("metal")) baseMat = ironMaterial;
            else if (lower.Contains("pipe") || lower.Contains("copper") || lower.Contains("brass")) baseMat = pipeMaterial;

            string baseTexName = null;
            string bumpTexName = null;

            // 1. Check puzzle-local MATERIAL -> TEXTURE definitions (by name or 0-based index)
            var matDef = FindMaterialDef(puzzle, matId);
            if (matDef != null)
            {
                if (!string.IsNullOrEmpty(matDef.BaseTexId))
                {
                    var texDef = puzzle.Textures.Find(t => string.Equals(t.Name, matDef.BaseTexId, StringComparison.OrdinalIgnoreCase));
                    if (texDef != null && !string.IsNullOrEmpty(texDef.FilePath))
                        baseTexName = Path.GetFileNameWithoutExtension(texDef.FilePath);
                    else
                        baseTexName = Path.GetFileNameWithoutExtension(matDef.BaseTexId);
                }
                if (!string.IsNullOrEmpty(matDef.BumpTexId))
                {
                    var bumpDef = puzzle.Textures.Find(t => string.Equals(t.Name, matDef.BumpTexId, StringComparison.OrdinalIgnoreCase));
                    if (bumpDef != null && !string.IsNullOrEmpty(bumpDef.FilePath))
                        bumpTexName = Path.GetFileNameWithoutExtension(bumpDef.FilePath);
                    else
                        bumpTexName = Path.GetFileNameWithoutExtension(matDef.BumpTexId);
                }
            }

            // 2. Shared library material defaults
            if (string.IsNullOrEmpty(baseTexName))
            {
                if (lower.Contains("tile") || lower.Contains("wood"))
                {
                    baseTexName = "woodtile01";
                    bumpTexName = "woodtile01-normal";
                }
                else if (lower.Contains("frame"))
                {
                    baseTexName = "pyramid";
                    bumpTexName = "pyramid-normal";
                }
                else if (lower.Contains("gear") && !lower.Contains("gold"))
                {
                    baseTexName = "gear02";
                    bumpTexName = "scratches01-normal";
                }
                else if (lower.Contains("pipe") || lower.Contains("copper"))
                {
                    baseTexName = "copper";
                    bumpTexName = null;
                }
            }

            Texture2D albedo = FindImportedTexture(baseTexName);
            if (albedo != null)
            {
                var customMat = new Material(baseMat);
                Color tint = Color.white;
                float metallic = 0f;
                float smoothness = 0.5f;
                float bumpScale = 0.7f;

                if (lower.Contains("tile") || lower.Contains("wood"))
                {
                    metallic = 0f;
                    smoothness = 0.64f;
                    bumpScale = 1.0f;
                }
                else if (lower.Contains("frame"))
                {
                    metallic = 0.459f;
                    smoothness = 0.522f;
                    bumpScale = 0.7f;
                }
                else if (lower.Contains("gear") && !lower.Contains("gold"))
                {
                    tint = new Color(0.85f, 0.85f, 0.85f, 1f);
                    metallic = 0.53f;
                    smoothness = 0.394f;
                    bumpScale = 0.7f;
                }
                else if (lower.Contains("pipe") || lower.Contains("copper"))
                {
                    // The original's copper (metallic 0.8, smoothness 0.6, grey 0.63), a touch
                    // glossier and lighter for the dark stage, which has little to reflect.
                    tint = new Color(0.75f, 0.75f, 0.75f, 1f);
                    metallic = 0.8f;
                    smoothness = 0.72f;
                    bumpScale = 0.1f;
                }
                else if (lower.Contains("balloon"))
                {
                    // The puzzles give balloons a strong, tight highlight (specular 1.0, power 64).
                    metallic = 0.1f;
                    smoothness = 0.85f;
                }

                customMat.color = tint;
                if (customMat.HasProperty("_BaseColor")) customMat.SetColor("_BaseColor", tint);
                if (customMat.HasProperty("_Metallic")) customMat.SetFloat("_Metallic", metallic);
                if (customMat.HasProperty("_Smoothness")) customMat.SetFloat("_Smoothness", smoothness);
                customMat.mainTexture = albedo;
                if (customMat.HasProperty("_BaseMap")) customMat.SetTexture("_BaseMap", albedo);

                // Skip _BumpMap when BUMPID reuses the albedo texture (e.g. balloon materials with BUMPINESS 0.0)
                bool sameAsAlbedo = !string.IsNullOrEmpty(bumpTexName) &&
                                    string.Equals(bumpTexName, baseTexName, StringComparison.OrdinalIgnoreCase);
                Texture2D bump = sameAsAlbedo ? null : FindImportedTexture(bumpTexName);
                // The puzzle's own BUMPINESS, when it gives one, is the original strength.
                if (matDef != null && matDef.Bumpiness >= 0f) bumpScale = matDef.Bumpiness;
                if (bump != null && customMat.HasProperty("_BumpMap") && bumpScale > 0f)
                {
                    customMat.SetTexture("_BumpMap", bump);
                    if (customMat.HasProperty("_BumpScale")) customMat.SetFloat("_BumpScale", bumpScale);
                    customMat.EnableKeyword("_NORMALMAP");
                }

                // Cogs' tile.obj maps u=1..0 across -X..+X; mirror U on wood/tile to match original grain
                if (lower.Contains("tile") || lower.Contains("wood"))
                {
                    customMat.mainTextureScale = new Vector2(-1f, 1f);
                    if (customMat.HasProperty("_BaseMap"))
                        customMat.SetTextureScale("_BaseMap", new Vector2(-1f, 1f));
                }

                _materialCache[cacheKey] = customMat;
                return customMat;
            }

            return baseMat;
        }

        private Texture2D FindImportedTexture(string baseName)
        {
            if (string.IsNullOrEmpty(baseName))
                return null;
            if (_importedTextures.TryGetValue(baseName, out var exact))
                return exact;
            if (_importedTextures.TryGetValue(baseName + "-ipad", out var ipad))
                return ipad;
            return null;
        }

        public Mesh ResolveMesh(PuzzleData puzzle, GadgetData gadget)
        {
            // 1. Try imported mesh by ModelDef filename or 0-based index (e.g. data/models/board4x4.obj -> board4x4)
            var modelDef = FindModelDef(puzzle, gadget.MeshId);
            if (modelDef != null && !string.IsNullOrEmpty(modelDef.MeshPath))
            {
                string meshName = Path.GetFileNameWithoutExtension(modelDef.MeshPath);
                if (_importedMeshes.TryGetValue(meshName, out var imported))
                    return imported;

                string alias = MapMeshAlias(meshName);
                if (!string.IsNullOrEmpty(alias) && _importedMeshes.TryGetValue(alias, out var aliased))
                    return aliased;
            }

            // 2. Try imported mesh by LibMesh name or alias
            if (!string.IsNullOrEmpty(gadget.LibMesh))
            {
                if (_importedMeshes.TryGetValue(gadget.LibMesh, out var libImported))
                    return libImported;

                string lm = gadget.LibMesh.ToLowerInvariant();
                if (lm.Contains("tile") || lm.Contains("block"))
                {
                    string k = lm.Contains("block") ? "block" : "tile";
                    if (_importedMeshes.TryGetValue(k, out var tileMesh))
                        return tileMesh;
                }
                if (lm.Contains("gear"))
                {
                    int teeth = gadget.GetInt("TEETH", 8);
                    string gearKey = teeth == 12 ? "gear12" : (teeth == 16 ? "gear16a" : "gear03Dark");
                    if (_importedMeshes.TryGetValue(gearKey, out var gearMesh))
                        return gearMesh;
                }
                if (lm.Contains("cube") && _importedMeshes.TryGetValue("boardCube3x3", out var cubeMesh))
                    return cubeMesh;
                if (lm.Contains("axis") && _importedMeshes.TryGetValue("axis02Copper", out var axisMesh))
                    return axisMesh;
                if (lm == "meshpipel" && _importedMeshes.TryGetValue("pipe02l", out var pL))
                    return pL;
                if (lm == "meshpipei" && _importedMeshes.TryGetValue("pipe02i", out var pI))
                    return pI;
                if (lm == "meshpipet" && _importedMeshes.TryGetValue("pipe02t", out var pT))
                    return pT;
                if (lm == "meshpipex" && _importedMeshes.TryGetValue("pipe02x", out var pX))
                    return pX;
            }

            // 3. Fallback to procedural mesh
            string key = (!string.IsNullOrEmpty(gadget.LibMesh) ? gadget.LibMesh : gadget.MeshId) ?? string.Empty;
            string lower = key.ToLowerInvariant();
            if (gadget.Type == "gear" || lower.Contains("gear"))
                return ProceduralFallbackMeshes.GetGear(gadget.GetInt("TEETH", 8));
            if (gadget.Type == "pipe" || lower.Contains("pipe"))
                return ProceduralFallbackMeshes.GetPipeSegment();

            return ProceduralFallbackMeshes.GetTileBase();
        }

        private string MapMeshAlias(string meshName)
        {
            string lower = meshName.ToLowerInvariant();
            switch (lower)
            {
                case "board01-tex-norm":
                case "board3x3-01":
                case "board3x4-01": return "board3x4";
                case "board3x4-02": return "board3x4-2";
                case "board4x4diag": return "board4x4-diag";
                case "board5x5-01": return "board5x5";
                case "board-cube": return "boardCube3x3";
                case "board-cube4x4": return "boardCube4x4";
                case "board-cylinder": return "boardCylinder";
                case "board-disk": return "boardDisk";
                case "board-pyramid":
                case "heli-pyramid01": return "boardPyramid";
                case "pyramid-basic": return "boardPyramidBasic";
                case "rocketship-body": return "boardRocket";
                case "box-top": return "boxTop";
                case "bell01": return "chimeSilver";
                case "hammer01": return "hammerRight";
                case "axis01":
                case "axis02":
                case "axis03": return "axis02Copper";
                case "gear03": return "gear03Dark";
                case "gear03-inverted": return "gearInvCopper";
                case "gear12a": return "gear12";
                case "gear1to3-02": return "gear1to2-01";
                case "gear3to1-02": return "gear2to1-01";
                case "gear40": return "gear39";
                case "gearshielded": return "gearDriver";
                case "outer-gear64": return "outerGear64";
                case "outer-gear64-wings": return "outerGear64Wings";
                case "splitgear12a": return "splitGear12Gold";
                case "splitgear20a": return "splitGear20aSilver";
                case "splitgear20b": return "splitGear20bGold";
                case "splitgear20c": return "splitGear20cGold";
                case "balloon": return "balloonGreen";
                case "blockpod": return "block";
                case "defaulttile":
                case "imagetile":
                case "slider-beveled":
                case "slider-textured2":
                case "slider-z": return "tile";
                case "clock-face": return "clockFace";
                case "clockhandsync": return "clockHand";
                case "jack1":
                case "jack2": return "jack";
                case "scrollsheetgadget": return "scroller";
                case "pipe-3edge": return "pipe3Edge";
                case "pipe60b": return "pipe60";
                case "pipe-60s": return "pipe60s";
                case "spinner-engine": return "spinnerEngine";
                case "meshpipel": return "pipe02l";
                case "meshpipei": return "pipe02i";
                case "meshpipet": return "pipe02t";
                case "meshpipex": return "pipe02x";
                case "meshtile": return "tile";
                case "meshblock": return "block";
                case "meshboardcube": return "boardCube3x3";
            }

            if (lower.StartsWith("heli-blades")) return "blades";
            if (lower.StartsWith("prop-small")) return "propSmallGold";

            // Normalized fallback: strip hyphens/underscores and check _importedMeshes
            string compact = lower.Replace("-", "").Replace("_", "");
            foreach (var kv in _importedMeshes)
            {
                if (kv.Key.ToLowerInvariant().Replace("-", "").Replace("_", "") == compact)
                    return kv.Key;
            }
            return null;
        }

        private IEnumerator ReadRelativeText(string relativePath, Action<string> onResult)
        {
            string persistentFile = Path.Combine(_persistentRoot, relativePath);
            if (File.Exists(persistentFile))
            {
                onResult?.Invoke(File.ReadAllText(persistentFile));
                yield break;
            }

            string streamingFile = Path.Combine(_streamingRoot, relativePath);
            if (streamingFile.Contains("://") || streamingFile.Contains("jar:"))
            {
                using (UnityWebRequest req = UnityWebRequest.Get(streamingFile))
                {
                    yield return req.SendWebRequest();
                    if (req.result == UnityWebRequest.Result.Success)
                        onResult?.Invoke(req.downloadHandler.text);
                    else
                        onResult?.Invoke(null);
                }
            }
            else if (File.Exists(streamingFile))
            {
                onResult?.Invoke(File.ReadAllText(streamingFile));
            }
            else
            {
                onResult?.Invoke(null);
            }
        }
    }
}
