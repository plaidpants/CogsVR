using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace CogVR.VR
{
    /// <summary>
    /// The original game's fonts (Mary Jane Small Caps for the plates, Mary Jane Antique for the
    /// longer texts), made into TextMeshPro font assets at runtime from the TrueType files the
    /// importer extracts from the player's own Cogs data. Nothing of the fonts is in the repo.
    ///
    /// TextMeshPro 3.0.6 can only build a font asset from a Unity Font object, which can't be made
    /// from font data at runtime, so this loads the data into Unity's font engine, renders the
    /// characters the game uses into an SDF atlas up front and fills a static font asset's tables.
    /// The font engine's atlas call is internal (TextMeshPro itself calls it), so it is reached by
    /// reflection. Anything missing or failing leaves TextMeshPro's default font in place.
    /// </summary>
    public static class CogVRFonts
    {
        private const int SamplingPointSize = 56;
        private const int Padding = 6;
        private const int AtlasWidth = 1024;
        private const int MaxAtlasHeight = 4096;

        private static readonly Dictionary<string, TMP_FontAsset> _cache = new Dictionary<string, TMP_FontAsset>();

        /// <summary>The font asset for an extracted font (e.g. "MARYJSC"), or null.</summary>
        public static TMP_FontAsset Get(string fontName)
        {
            if (_cache.TryGetValue(fontName, out var cached)) return cached;
            TMP_FontAsset asset = null;
            try
            {
                string path = Path.Combine(CogsData.CogsRuntimeImporter.PersistentDataRoot, "fonts", fontName + ".ttf");
                if (File.Exists(path)) asset = Build(path, fontName);
                else Debug.LogWarning($"[CogVR] Original font {fontName} not found; keeping the default font.");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CogVR] Original font {fontName} not built: {ex.Message}");
                asset = null;
            }
            _cache[fontName] = asset;
            return asset;
        }

        /// <summary>The characters to render: printable ASCII, Latin-1 and common typographic marks.</summary>
        private static IEnumerable<uint> CharacterSet()
        {
            for (uint c = 32; c <= 126; c++) yield return c;
            for (uint c = 160; c <= 255; c++) yield return c;
            foreach (uint c in new uint[] { 0x2013, 0x2014, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2026, 0x20AC, 0x2122 })
                yield return c;
        }

        private static TMP_FontAsset Build(string fontPath, string fontName)
        {
            var template = TMP_Settings.defaultFontAsset;
            if (template == null || template.material == null) return Fail(fontName, "no default TextMeshPro font to copy the material from");

            ShaderUtilities.GetShaderPropertyIDs();
            // Loaded from the file, so the engine reads it itself. (From a byte array, the native
            // engine kept a face cached across Play sessions that pointed at the previous session's
            // freed buffer: its name read fine but no character could be found.)
            var glyphOf = new Dictionary<uint, uint>();
            FaceInfo face = default;
            for (int attempt = 0; attempt < 2 && glyphOf.Count == 0; attempt++)
            {
                if (attempt > 0) FontEngine.UnloadAllFontFaces();   // stale cached faces: start clean
                FontEngine.InitializeFontEngine();
                var err = FontEngine.LoadFontFace(fontPath, SamplingPointSize);
                if (err != FontEngineError.Success)
                {
                    if (attempt > 0) return Fail(fontName, "the font engine could not load it (" + err + ")");
                    continue;
                }
                face = FontEngine.GetFaceInfo();
                // Glyph index per character (characters the font lacks fall back to the default font).
                foreach (uint c in CharacterSet())
                    if (FontEngine.TryGetGlyphIndex(c, out uint g) && g != 0) glyphOf[c] = g;
            }
            var glyphIndexes = glyphOf.Values.Distinct().ToList();
            if (glyphIndexes.Count == 0) return Fail(fontName, "no characters found in it (face " + face.familyName + ")");

            var addGlyphs = typeof(FontEngine).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "TryAddGlyphsToTexture" && m.GetParameters().Length == 8
                                     && m.GetParameters()[0].ParameterType == typeof(List<uint>));
            if (addGlyphs == null) return Fail(fontName, "the font engine's atlas call was not found");

            // Render into the atlas, growing it until every glyph fits.
            Texture2D atlas = null;
            Glyph[] glyphs = null;
            List<GlyphRect> free = null, used = null;
            int height = 1024;
            for (; height <= MaxAtlasHeight; height *= 2)
            {
                if (atlas != null) UnityEngine.Object.Destroy(atlas);
                atlas = new Texture2D(AtlasWidth, height, TextureFormat.Alpha8, false) { name = fontName + " Atlas" };
                atlas.SetPixels32(new Color32[AtlasWidth * height]);
                free = new List<GlyphRect> { new GlyphRect(0, 0, AtlasWidth - 1, height - 1) };
                used = new List<GlyphRect>();
                var args = new object[] { new List<uint>(glyphIndexes), Padding, GlyphPackingMode.BestShortSideFit, free, used, GlyphRenderMode.SDFAA, atlas, null };
                bool all = (bool)addGlyphs.Invoke(null, args);
                glyphs = (Glyph[])args[7];
                if (all) break;
            }
            if (glyphs == null || glyphs.Length == 0) return Fail(fontName, "no glyphs could be rendered");
            atlas.Apply(false, false);

            var asset = ScriptableObject.CreateInstance<TMP_FontAsset>();
            asset.name = fontName + " (original)";
            SetField(asset, "m_Version", "1.1.0");   // current format: no "upgrade" of legacy data
            SetField(asset, "m_FaceInfo", face);
            SetField(asset, "m_AtlasWidth", AtlasWidth);
            SetField(asset, "m_AtlasHeight", atlas.height);
            SetField(asset, "m_AtlasPadding", Padding);
            SetField(asset, "m_AtlasRenderMode", GlyphRenderMode.SDFAA);
            SetField(asset, "m_AtlasTextures", new[] { atlas });
            SetField(asset, "m_FreeGlyphRects", free);
            SetField(asset, "m_UsedGlyphRects", used);

            var byIndex = new Dictionary<uint, Glyph>();
            foreach (var g in glyphs) if (g != null) byIndex[g.index] = g;
            asset.glyphTable.Clear();
            asset.glyphTable.AddRange(byIndex.Values);
            asset.characterTable.Clear();
            foreach (var kv in glyphOf)
                if (byIndex.TryGetValue(kv.Value, out var glyph))
                    asset.characterTable.Add(new TMP_Character(kv.Key, glyph));

            // Same shader and look as the default font's material (certain to be in the build).
            var mat = new Material(template.material) { name = fontName + " Material" };
            mat.SetTexture(ShaderUtilities.ID_MainTex, atlas);
            mat.SetFloat(ShaderUtilities.ID_TextureWidth, AtlasWidth);
            mat.SetFloat(ShaderUtilities.ID_TextureHeight, atlas.height);
            mat.SetFloat(ShaderUtilities.ID_GradientScale, Padding + 1);
            mat.SetFloat(ShaderUtilities.ID_WeightNormal, asset.normalStyle);
            mat.SetFloat(ShaderUtilities.ID_WeightBold, asset.boldStyle);
            asset.material = mat;

            asset.ReadFontAssetDefinition();
            Debug.Log($"[CogVR] Original font {fontName}: {asset.characterTable.Count} characters, atlas {AtlasWidth}x{atlas.height}.");
            return asset;
        }

        private static TMP_FontAsset Fail(string fontName, string why)
        {
            Debug.LogWarning($"[CogVR] Original font {fontName} not built: {why}; keeping the default font.");
            return null;
        }

        private static void SetField(object target, string field, object value)
        {
            var f = typeof(TMP_FontAsset).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) throw new MissingFieldException(nameof(TMP_FontAsset), field);
            f.SetValue(target, value);
        }
    }
}
