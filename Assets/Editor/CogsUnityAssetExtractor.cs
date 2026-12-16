using System;
using System.Collections.Generic;
using System.IO;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using Fmod5Sharp;
using Fmod5Sharp.FmodTypes;
using UnityEditor;
using UnityEngine;

namespace CogVR.Editor
{
    /// <summary>
    /// Extracts Texture2D, Mesh, and AudioClip assets from the user's local Cogs_Data/*.assets
    /// using AssetsTools.NET and Fmod5Sharp (Editor-only, never included in Quest builds).
    /// </summary>
    public static class CogsUnityAssetExtractor
    {
        public static (int textures, int meshes, int audio, int prefabs) ExtractAll(string cogsDataDir)
        {
            // The same class database the on-device importer uses (committed as a Resources TextAsset)
            string tpkPath = Path.Combine(Application.dataPath, "Resources/classdata.bytes");
            if (!File.Exists(tpkPath))
            {
                Debug.LogError($"[CogVR] Missing class database at {tpkPath}");
                return (0, 0, 0, 0);
            }

            string texOutDir = "Assets/Resources/CogsImported/Textures";
            string meshOutDir = "Assets/Resources/CogsImported/Models";
            string audioOutDir = "Assets/Resources/CogsImported/Audio";
            string prefabOutDir = "Assets/Resources/CogsImported/Prefabs";
            Directory.CreateDirectory(texOutDir);
            Directory.CreateDirectory(meshOutDir);
            Directory.CreateDirectory(audioOutDir);
            Directory.CreateDirectory(prefabOutDir);

            var am = new AssetsManager();
            am.LoadClassPackage(tpkPath);

            int texCount = 0;
            int meshCount = 0;
            int audioCount = 0;
            int prefabCount = 0;
            var seenTex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenMesh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenAudio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenPrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var texPathMap = new Dictionary<long, string>();
            var meshPathMap = new Dictionary<long, string>();

            string[] assetFiles = { "sharedassets0.assets", "resources.assets" };
            foreach (string fileName in assetFiles)
            {
                string fullPath = Path.Combine(cogsDataDir, fileName);
                if (!File.Exists(fullPath)) continue;

                var afileInst = am.LoadAssetsFile(fullPath, true);
                am.LoadClassDatabaseFromPackage(afileInst.file.Metadata.UnityVersion);

                texCount += ExtractTextures(am, afileInst, texOutDir, seenTex, texPathMap);
                meshCount += ExtractMeshes(am, afileInst, meshOutDir, seenMesh, meshPathMap);
                audioCount += ExtractAudio(am, afileInst, audioOutDir, seenAudio);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Mark extracted normal maps as NormalMap so URP unpacks them properly
            foreach (string pngPath in Directory.GetFiles(texOutDir, "*.png"))
            {
                string fname = Path.GetFileNameWithoutExtension(pngPath);
                if (fname.IndexOf("-normal", StringComparison.OrdinalIgnoreCase) < 0 &&
                    fname.IndexOf("bump", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                string assetPath = pngPath.Replace("\\", "/");
                if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer && importer.textureType != TextureImporterType.NormalMap)
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    importer.SaveAndReimport();
                }
            }

            // Reconstruct root GameObject hierarchies into Unity Prefabs
            string sharedPath = Path.Combine(cogsDataDir, "sharedassets0.assets");
            if (File.Exists(sharedPath))
            {
                var sharedInst = am.LoadAssetsFile(sharedPath, true);
                am.LoadClassDatabaseFromPackage(sharedInst.file.Metadata.UnityVersion);
                prefabCount = ExtractPrefabs(am, sharedInst, prefabOutDir, seenPrefabs, meshPathMap, texPathMap);
            }

            am.UnloadAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            return (texCount, meshCount, audioCount, prefabCount);
        }

        private static int ExtractTextures(AssetsManager am, AssetsFileInstance afileInst, string outDir, HashSet<string> seen, Dictionary<long, string> texPathMap)
        {
            int count = 0;
            foreach (var info in afileInst.file.GetAssetsOfType(AssetClassID.Texture2D))
            {
                try
                {
                    var baseField = am.GetBaseField(afileInst, info);
                    var texFile = TextureFile.ReadTextureFile(baseField);
                    string name = Sanitize(texFile.m_Name);
                    if (string.IsNullOrEmpty(name))
                        continue;

                    string assetPath = Path.Combine(outDir, $"{name}.png").Replace("\\", "/");
                    texPathMap[info.PathId] = assetPath;
                    if (!seen.Add(name))
                        continue;

                    byte[] rawPic = texFile.FillPictureData(afileInst);
                    if (rawPic == null || rawPic.Length == 0 || texFile.m_Width <= 0 || texFile.m_Height <= 0)
                        continue;

                    byte[] rgba = texFile.DecodeTextureRaw(rawPic, useBgra: false);
                    if (rgba == null || rgba.Length == 0)
                        continue;

                    // DecodeTextureRaw outputs top-to-bottom rows; Unity LoadRawTextureData expects bottom-to-top
                    int rowBytes = texFile.m_Width * 4;
                    byte[] flipped = new byte[rgba.Length];
                    for (int y = 0; y < texFile.m_Height; y++)
                    {
                        Buffer.BlockCopy(rgba, y * rowBytes, flipped, (texFile.m_Height - 1 - y) * rowBytes, rowBytes);
                    }

                    // Unity stores compressed normal maps in DXT5nm (R=255, G=Y, A=X); un-swizzle to tangent-space RGB
                    if (name.IndexOf("-normal", StringComparison.OrdinalIgnoreCase) >= 0 && flipped.Length >= 4 && flipped[0] == 255)
                    {
                        for (int i = 0; i + 3 < flipped.Length; i += 4)
                        {
                            byte nx = flipped[i + 3];
                            byte ny = flipped[i + 1];
                            float fx = (nx / 255f) * 2f - 1f;
                            float fy = (ny / 255f) * 2f - 1f;
                            float fz = Mathf.Sqrt(Mathf.Clamp01(1f - fx * fx - fy * fy));
                            flipped[i] = nx;
                            flipped[i + 1] = ny;
                            flipped[i + 2] = (byte)Mathf.Clamp(Mathf.RoundToInt((fz * 0.5f + 0.5f) * 255f), 0, 255);
                            flipped[i + 3] = 255;
                        }
                    }

                    var tex = new Texture2D(texFile.m_Width, texFile.m_Height, UnityEngine.TextureFormat.RGBA32, false);
                    tex.LoadRawTextureData(flipped);
                    tex.Apply();

                    byte[] png = tex.EncodeToPNG();
                    UnityEngine.Object.DestroyImmediate(tex);

                    File.WriteAllBytes(assetPath, png);
                    count++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[CogVR] Skipped Texture2D {info.PathId}: {ex.Message}");
                }
            }
            return count;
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
                    if (meshId == 0 || map.ContainsKey(meshId))
                        continue;

                    var goExt = am.GetExtAsset(afileInst, mf["m_GameObject"]);
                    if (goExt.baseField == null) continue;
                    string name = goExt.baseField["m_Name"].AsString;

                    // If child is named "default", walk up Transform -> m_Father to get the root prefab name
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

        private static int ExtractMeshes(AssetsManager am, AssetsFileInstance afileInst, string outDir, HashSet<string> seen, Dictionary<long, string> meshPathMap)
        {
            var meshNames = BuildMeshNameMap(am, afileInst);
            int count = 0;
            foreach (var info in afileInst.file.GetAssetsOfType(AssetClassID.Mesh))
            {
                try
                {
                    var baseField = am.GetBaseField(afileInst, info);
                    string rawName = baseField["m_Name"].AsString;
                    string name = meshNames.TryGetValue(info.PathId, out string mapped)
                        ? mapped
                        : (rawName == "default" ? $"mesh_{info.PathId}" : Sanitize(rawName));

                    if (string.IsNullOrEmpty(name))
                        continue;

                    string assetPath = $"{outDir}/{name}.asset";
                    meshPathMap[info.PathId] = assetPath;
                    if (!seen.Add(name))
                        continue;

                    var vertexData = baseField["m_VertexData"];
                    int vertexCount = vertexData["m_VertexCount"].AsInt;
                    byte[] vBytes = vertexData["m_DataSize"].AsByteArray;
                    var channels = vertexData["m_Channels"]["Array"];

                    // Unity 2019.3+ / 6000.x stores mesh vertex buffers in .resS via m_StreamData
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
                                fs.Read(vBytes, 0, (int)size);
                            }
                        }
                    }

                    if (vertexCount <= 0 || vBytes == null || vBytes.Length == 0 || channels.Children.Count == 0)
                        continue;

                    // Compute stride of stream 0 (low 4 bits of dimension = component count)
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
                        continue;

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
                    int indexFormat = baseField["m_IndexFormat"].AsInt; // 0 = UInt16, 1 = UInt32
                    int idxCount = indexFormat == 0 ? idxBytes.Length / 2 : idxBytes.Length / 4;
                    var indices = new int[idxCount];
                    for (int k = 0; k < idxCount; k++)
                    {
                        indices[k] = indexFormat == 0
                            ? BitConverter.ToUInt16(idxBytes, k * 2)
                            : BitConverter.ToInt32(idxBytes, k * 4);
                    }

                    var mesh = new Mesh { name = name };
                    if (vertexCount > 65535)
                        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                    mesh.vertices = verts;
                    if (norms != null) mesh.normals = norms;
                    if (uvs != null) mesh.uv = uvs;
                    mesh.triangles = indices;
                    if (norms == null) mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    if (uvs != null) mesh.RecalculateTangents();

                    AssetDatabase.CreateAsset(mesh, assetPath);
                    count++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[CogVR] Skipped Mesh {info.PathId}: {ex.Message}");
                }
            }
            return count;
        }

        private static int GetFormatByteSize(byte format) => format switch
        {
            0 => 4, // Float32
            1 => 2, // Float16
            2 => 1, // UNorm8
            3 => 1, // SNorm8
            4 => 2, // UNorm16
            5 => 2, // SNorm16
            6 => 1, // UInt8
            7 => 1, // SInt8
            8 => 2, // UInt16
            9 => 2, // SInt16
            10 => 4, // UInt32
            11 => 4, // SInt32
            _ => 4
        };

        private static float ReadComponent(byte[] buf, int off, byte format)
        {
            if (format == 1)
                return Mathf.HalfToFloat(BitConverter.ToUInt16(buf, off));
            return BitConverter.ToSingle(buf, off);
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

        private static int ExtractAudio(AssetsManager am, AssetsFileInstance afileInst, string outDir, HashSet<string> seen)
        {
            int count = 0;
            string dir = Path.GetDirectoryName(afileInst.path);

            foreach (var info in afileInst.file.GetAssetsOfType(AssetClassID.AudioClip))
            {
                try
                {
                    var bf = am.GetBaseField(afileInst, info);
                    string name = Sanitize(bf["m_Name"].AsString);
                    if (string.IsNullOrEmpty(name) || !seen.Add(name))
                        continue;

                    var res = bf["m_Resource"];
                    string source = res["m_Source"].AsString;
                    ulong offset = res["m_Offset"].AsULong;
                    ulong size = res["m_Size"].AsULong;
                    if (size == 0 || string.IsNullOrEmpty(source))
                        continue;

                    string resPath = Path.Combine(dir, Path.GetFileName(source));
                    if (!File.Exists(resPath))
                        continue;

                    byte[] fsbBytes = new byte[size];
                    using (var fs = File.OpenRead(resPath))
                    {
                        fs.Seek((long)offset, SeekOrigin.Begin);
                        fs.Read(fsbBytes, 0, (int)size);
                    }

                    var bank = FsbLoader.LoadFsbFromByteArray(fsbBytes);
                    if (bank != null &&
                        bank.Samples.Count > 0 &&
                        bank.Samples[0].RebuildAsStandardFileFormat(out byte[] decoded, out string ext))
                    {
                        string outPath = Path.Combine(outDir, $"{name}.{ext}");
                        File.WriteAllBytes(outPath, decoded);
                        count++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[CogVR] Skipped AudioClip {info.PathId}: {ex.Message}");
                }
            }

            return count;
        }

        private static int ExtractPrefabs(
            AssetsManager am,
            AssetsFileInstance afileInst,
            string outDir,
            HashSet<string> seen,
            Dictionary<long, string> meshPathMap,
            Dictionary<long, string> texPathMap)
        {
            int count = 0;
            string matOutDir = "Assets/Resources/CogsImported/Materials";
            Directory.CreateDirectory(matOutDir);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var matCache = new Dictionary<long, Material>();

            foreach (var tfInfo in afileInst.file.GetAssetsOfType(AssetClassID.Transform))
            {
                try
                {
                    var tfField = am.GetBaseField(afileInst, tfInfo);
                    if (tfField["m_Father"]["m_PathID"].AsLong != 0)
                        continue; // Only build from root GameObjects

                    var goExt = am.GetExtAsset(afileInst, tfField["m_GameObject"]);
                    if (goExt.baseField == null) continue;

                    string rootName = Sanitize(goExt.baseField["m_Name"].AsString);
                    if (string.IsNullOrEmpty(rootName) || rootName == "default" || !seen.Add(rootName))
                        continue;

                    var rootGo = BuildHierarchyRecursive(am, afileInst, tfField, goExt.baseField, meshPathMap, texPathMap, matCache, lit);
                    if (rootGo != null)
                    {
                        string prefabPath = $"{outDir}/{rootName}.prefab";
                        PrefabUtility.SaveAsPrefabAsset(rootGo, prefabPath);
                        UnityEngine.Object.DestroyImmediate(rootGo);
                        count++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[CogVR] Skipped Prefab {tfInfo.PathId}: {ex.Message}");
                }
            }
            return count;
        }

        private static GameObject BuildHierarchyRecursive(
            AssetsManager am,
            AssetsFileInstance afileInst,
            AssetTypeValueField tfField,
            AssetTypeValueField goField,
            Dictionary<long, string> meshPathMap,
            Dictionary<long, string> texPathMap,
            Dictionary<long, Material> matCache,
            Shader lit)
        {
            string name = goField["m_Name"].AsString;
            var go = new GameObject(string.IsNullOrEmpty(name) ? "Part" : name);

            var lp = tfField["m_LocalPosition"];
            var lr = tfField["m_LocalRotation"];
            var ls = tfField["m_LocalScale"];
            go.transform.localPosition = new Vector3(lp["x"].AsFloat, lp["y"].AsFloat, lp["z"].AsFloat);
            go.transform.localRotation = new Quaternion(lr["x"].AsFloat, lr["y"].AsFloat, lr["z"].AsFloat, lr["w"].AsFloat);
            go.transform.localScale = new Vector3(ls["x"].AsFloat, ls["y"].AsFloat, ls["z"].AsFloat);

            foreach (var compPtr in goField["m_Component"]["Array"].Children)
            {
                var compExt = am.GetExtAsset(afileInst, compPtr["component"]);
                if (compExt.baseField == null) continue;

                if (compExt.info.TypeId == (int)AssetClassID.MeshFilter)
                {
                    long meshId = compExt.baseField["m_Mesh"]["m_PathID"].AsLong;
                    if (meshPathMap.TryGetValue(meshId, out string meshAssetPath))
                    {
                        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshAssetPath);
                        if (mesh != null)
                            go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    }
                }
                else if (compExt.info.TypeId == (int)AssetClassID.MeshRenderer)
                {
                    var mr = go.AddComponent<MeshRenderer>();
                    var matArr = compExt.baseField["m_Materials"]["Array"].Children;
                    var mats = new Material[matArr.Count];
                    for (int m = 0; m < matArr.Count; m++)
                        mats[m] = ResolveOrBuildMaterial(am, afileInst, matArr[m], texPathMap, matCache, lit);
                    mr.sharedMaterials = mats;
                }
            }

            foreach (var childPtr in tfField["m_Children"]["Array"].Children)
            {
                var childTfExt = am.GetExtAsset(afileInst, childPtr);
                if (childTfExt.baseField == null) continue;
                var childGoExt = am.GetExtAsset(afileInst, childTfExt.baseField["m_GameObject"]);
                if (childGoExt.baseField == null) continue;

                var childGo = BuildHierarchyRecursive(am, afileInst, childTfExt.baseField, childGoExt.baseField, meshPathMap, texPathMap, matCache, lit);
                if (childGo != null)
                    childGo.transform.SetParent(go.transform, false);
            }

            return go;
        }

        private static Material ResolveOrBuildMaterial(
            AssetsManager am,
            AssetsFileInstance afileInst,
            AssetTypeValueField matPtr,
            Dictionary<long, string> texPathMap,
            Dictionary<long, Material> matCache,
            Shader lit)
        {
            long matId = matPtr["m_PathID"].AsLong;
            if (matId != 0 && matCache.TryGetValue(matId, out var cached))
                return cached;

            var mat = new Material(lit);
            if (matId != 0)
            {
                var matExt = am.GetExtAsset(afileInst, matPtr);
                if (matExt.baseField != null)
                {
                    mat.name = matExt.baseField["m_Name"].AsString;
                    var texEnvs = matExt.baseField["m_SavedProperties"]["m_TexEnvs"]["Array"].Children;
                    foreach (var te in texEnvs)
                    {
                        string prop = te["first"].AsString;
                        long texId = te["second"]["m_Texture"]["m_PathID"].AsLong;
                        if (texId != 0 && texPathMap.TryGetValue(texId, out string texPath))
                        {
                            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                            if (tex != null)
                            {
                                if (prop == "_BaseMap" || prop == "_MainTex")
                                {
                                    mat.mainTexture = tex;
                                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                                }
                                else if (prop == "_BumpMap" && mat.HasProperty("_BumpMap"))
                                {
                                    mat.SetTexture("_BumpMap", tex);
                                    mat.EnableKeyword("_NORMALMAP");
                                }
                            }
                        }
                    }
                }
                string matFileName = Sanitize(string.IsNullOrEmpty(mat.name) ? "mat" : mat.name);
                string matAssetPath = $"Assets/Resources/CogsImported/Materials/{matFileName}_{matId}.mat";
                if (!File.Exists(matAssetPath))
                    AssetDatabase.CreateAsset(mat, matAssetPath);
                else
                    mat = AssetDatabase.LoadAssetAtPath<Material>(matAssetPath) ?? mat;
                matCache[matId] = mat;
            }
            return mat;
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
