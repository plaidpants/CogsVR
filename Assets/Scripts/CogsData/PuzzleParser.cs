using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace CogVR.CogsData
{
    /// <summary>
    /// Parses Cogs #cogs-puzzle v1.0 text definitions into PuzzleData.
    /// </summary>
    public static class PuzzleParser
    {
        public static PuzzleData Parse(string puzzleName, string content)
        {
            var puzzle = new PuzzleData { Name = puzzleName };
            if (string.IsNullOrWhiteSpace(content))
                return puzzle;

            var lines = StripCommentsAndNormalize(content);
            int i = 0;

            while (i < lines.Count)
            {
                string line = lines[i];
                string[] tokens = SplitTokens(line);
                if (tokens.Length == 0)
                {
                    i++;
                    continue;
                }

                string cmd = tokens[0].ToUpperInvariant();
                switch (cmd)
                {
                    case "CAMERA":
                        puzzle.CameraPosition = ParseVec3(tokens, 1);
                        i++;
                        break;
                    case "LOOKAT":
                        puzzle.LookAt = ParseVec3(tokens, 1);
                        i++;
                        break;
                    case "CAMERAROTATE":
                        puzzle.CameraRotate = new Vector2(ParseFloat(tokens, 1), ParseFloat(tokens, 2));
                        i++;
                        break;
                    case "BACKGROUND":
                        puzzle.Background = tokens.Length > 1 ? tokens[1] : string.Empty;
                        i++;
                        break;
                    case "BOARDCOUNT":
                        int boardCount = ParseInt(tokens, 1);
                        i++;
                        ParseBoardSlots(lines, ref i, boardCount, puzzle.BoardSlots);
                        break;
                    case "FINISHCONDITIONS":
                        int fcCount = ParseInt(tokens, 1);
                        i++;
                        ParseFinishConditions(lines, ref i, fcCount, puzzle.FinishConditions);
                        break;
                    case "MODELCOUNT":
                        int modelCount = ParseInt(tokens, 1);
                        i++;
                        ParseModels(lines, ref i, modelCount, puzzle.Models);
                        break;
                    case "TEXTURECOUNT":
                        int texCount = ParseInt(tokens, 1);
                        i++;
                        ParseTextures(lines, ref i, texCount, puzzle.Textures);
                        break;
                    case "MATERIALCOUNT":
                        int matCount = ParseInt(tokens, 1);
                        i++;
                        ParseMaterials(lines, ref i, matCount, puzzle.Materials);
                        break;
                    case "SOUNDCOUNT":
                        int soundCount = ParseInt(tokens, 1);
                        i++;
                        ParseSounds(lines, ref i, soundCount, puzzle.Sounds);
                        break;
                    case "TILECOUNT":
                        int tileCount = ParseInt(tokens, 1);
                        i++;
                        ParseTiles(lines, ref i, tileCount, puzzle.Tiles);
                        break;
                    case "SCRAMBLE":
                        for (int k = 1; k < tokens.Length; k++)
                        {
                            if (int.TryParse(tokens[k], out int sPos))
                                puzzle.Scramble.Add(sPos);
                        }
                        i++;
                        break;
                    case "SCRAMBLEMOVES":
                        for (int k = 1; k < tokens.Length; k++)
                        {
                            if (int.TryParse(tokens[k], out int smPos))
                                puzzle.ScrambleMoves.Add(smPos);
                        }
                        i++;
                        break;
                    case "SCRAMBLETIME":
                        for (int k = 1; k < tokens.Length; k++)
                        {
                            if (int.TryParse(tokens[k], out int stPos))
                                puzzle.ScrambleTime.Add(stPos);
                        }
                        i++;
                        break;
                    default:
                        i++;
                        break;
                }
            }

            return puzzle;
        }

        private static void ParseBoardSlots(List<string> lines, ref int i, int count, List<BoardSlotData> outList)
        {
            for (int n = 0; n < count && i < lines.Count; n++, i++)
            {
                string[] t = SplitTokens(lines[i]);
                if (t.Length < 12) continue;

                // Cogs uses quaternion (w, x, y, z) or (x, y, z, w) - note 0.707 -0.707 0 0 is 90deg X rotation
                float q0 = ParseFloat(t, 4);
                float q1 = ParseFloat(t, 5);
                float q2 = ParseFloat(t, 6);
                float q3 = ParseFloat(t, 7);

                var slot = new BoardSlotData
                {
                    Index = n,
                    Left = ParseInt(t, 0),
                    Right = ParseInt(t, 1),
                    Up = ParseInt(t, 2),
                    Down = ParseInt(t, 3),
                    Rotation = new Quaternion(q1, q2, q3, q0),
                    Position = new Vector3(ParseFloat(t, 8), ParseFloat(t, 9), ParseFloat(t, 10)),
                    SlideMask = t[11]
                };
                outList.Add(slot);
            }
        }

        private static void ParseFinishConditions(List<string> lines, ref int i, int count, List<FinishConditionData> outList)
        {
            for (int n = 0; n < count && i < lines.Count; n++)
            {
                string[] header = SplitTokens(lines[i]);
                var fc = new FinishConditionData
                {
                    Type = header.Length > 1 ? header[1] : "unknown"
                };
                i++;
                var block = ReadBlock(lines, ref i);
                bool enabled = true;
                foreach (var kv in block)
                {
                    string key = kv.Key.ToLowerInvariant();
                    if (key == "enabled" && kv.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase))
                    {
                        enabled = false;
                    }
                    else if (key == "tile" || key == "tileid" || key == "pipetile" || key == "chimetile")
                    {
                        var parts = SplitTokens(kv.Value);
                        if (parts.Length > 0 && int.TryParse(parts[0], out int tileIdx))
                            fc.Tile = tileIdx;
                    }
                    else if (key == "comparison")
                    {
                        var parts = SplitTokens(kv.Value);
                        fc.Comparison = parts.Length > 0 ? parts[0] : kv.Value;
                        if (parts.Length > 1 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float cmpVal))
                            fc.TargetValue = cmpVal;
                    }
                    else if (key == "target" || key == "value" || key == "speed" || key == "numleaks")
                    {
                        var parts = SplitTokens(kv.Value);
                        if (parts.Length > 0 && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                            fc.TargetValue = v;
                    }
                    else
                        fc.Extra[kv.Key] = kv.Value;
                }
                if (enabled)
                    outList.Add(fc);
            }
        }

        private static void ParseModels(List<string> lines, ref int i, int count, List<ModelDef> outList)
        {
            for (int n = 0; n < count && i < lines.Count; n++)
            {
                i++; // MODEL {
                var block = ReadBlock(lines, ref i);
                var m = new ModelDef();
                if (block.TryGetValue("NAME", out string name)) m.Name = name;
                if (block.TryGetValue("MESH", out string mesh)) m.MeshPath = mesh;
                outList.Add(m);
            }
        }

        private static void ParseTextures(List<string> lines, ref int i, int count, List<TextureDef> outList)
        {
            for (int n = 0; n < count && i < lines.Count; n++)
            {
                i++; // TEXTURE {
                var block = ReadBlock(lines, ref i);
                var tex = new TextureDef();
                if (block.TryGetValue("NAME", out string name)) tex.Name = name;
                if (block.TryGetValue("TXFILE", out string file)) tex.FilePath = file;
                outList.Add(tex);
            }
        }

        private static void ParseMaterials(List<string> lines, ref int i, int count, List<MaterialDef> outList)
        {
            for (int n = 0; n < count && i < lines.Count; n++)
            {
                i++; // MATERIAL {
                var block = ReadBlock(lines, ref i);
                var mat = new MaterialDef();
                if (block.TryGetValue("NAME", out string name)) mat.Name = name;
                if (block.TryGetValue("EFFECT", out string eff)) mat.Effect = eff;
                if (block.TryGetValue("BASEID", out string b)) mat.BaseTexId = b;
                else if (block.TryGetValue("TXFILE", out string txFile)) mat.BaseTexId = txFile;
                if (block.TryGetValue("BUMPID", out string bump)) mat.BumpTexId = bump;
                if (block.TryGetValue("DIFFUSE", out string diff))
                    mat.Diffuse = ParseColor(SplitTokens(diff), 0);
                if (block.TryGetValue("BUMPINESS", out string bumpiness))
                {
                    var bt = SplitTokens(bumpiness);
                    if (bt.Length > 0 && float.TryParse(bt[0], System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float bv))
                        mat.Bumpiness = bv;
                }
                outList.Add(mat);
            }
        }

        private static void ParseSounds(List<string> lines, ref int i, int count, List<string> outList)
        {
            for (int n = 0; n < count && i < lines.Count; n++)
            {
                i++; // SOUND {
                var block = ReadBlock(lines, ref i);
                outList.Add(block.TryGetValue("WAVFILE", out string wav) ? wav : string.Empty);
            }
        }

        private static void ParseTiles(List<string> lines, ref int i, int count, List<TileData> outList)
        {
            for (int n = 0; n < count && i < lines.Count; n++)
            {
                TileData tile = new TileData();

                // Read POSITION and LAYERCOUNT
                while (i < lines.Count)
                {
                    string[] t = SplitTokens(lines[i]);
                    if (t.Length == 0) { i++; continue; }
                    string cmd = t[0].ToUpperInvariant();
                    if (cmd == "POSITION")
                    {
                        tile.Position = ParseInt(t, 1);
                        i++;
                    }
                    else if (cmd == "NAME")
                    {
                        tile.Name = t.Length > 1 ? t[1] : string.Empty;
                        i++;
                    }
                    else if (cmd == "LAYERCOUNT")
                    {
                        int layerCount = ParseInt(t, 1);
                        i++;
                        for (int l = 0; l < layerCount && i < lines.Count; l++)
                        {
                            string[] gHeader = SplitTokens(lines[i]);
                            if (gHeader.Length == 0) { i++; l--; continue; }
                            if (gHeader[0].Equals("NAME", StringComparison.OrdinalIgnoreCase))
                            {
                                tile.Name = gHeader.Length > 1 ? gHeader[1] : string.Empty;
                                i++;
                                l--;
                                continue;
                            }
                            string gType = gHeader.Length > 1 ? gHeader[1] : "geometry";
                            i++;
                            var block = ReadBlockList(lines, ref i);
                            var gadget = new GadgetData { Type = gType };
                            foreach (var kv in block)
                            {
                                string k = kv.Key.ToUpperInvariant();
                                if (k == "LAYER" && int.TryParse(kv.Value, out int layer)) gadget.Layer = layer;
                                else if (k == "MESHID") gadget.MeshId = kv.Value;
                                else if (k == "LIBMESH") gadget.LibMesh = kv.Value;
                                else if (k == "MATERIAL") gadget.MaterialId = kv.Value;
                                else if (k == "LIBMATERIAL") gadget.LibMaterial = kv.Value;
                                else if (k == "TRANSLATE") gadget.Translate = ParseVec3(SplitTokens(kv.Value), 0);
                                else if (k == "ROTATE")
                                {
                                    var rt = SplitTokens(kv.Value);
                                    gadget.Rotations.Add(new Vector4(ParseFloat(rt, 0), ParseFloat(rt, 1), ParseFloat(rt, 2), ParseFloat(rt, 3)));
                                }
                                else if (k == "SCALE") gadget.Scale = ParseVec3(SplitTokens(kv.Value), 0, 1f);
                                else gadget.Params[kv.Key] = kv.Value;
                            }
                            tile.Gadgets.Add(gadget);
                        }
                        break;
                    }
                    else
                    {
                        break;
                    }
                }

                outList.Add(tile);
            }
        }

        private static Dictionary<string, string> ReadBlock(List<string> lines, ref int i)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in ReadBlockList(lines, ref i))
                dict[kv.Key] = kv.Value;
            return dict;
        }

        private static List<KeyValuePair<string, string>> ReadBlockList(List<string> lines, ref int i)
        {
            var list = new List<KeyValuePair<string, string>>();
            while (i < lines.Count)
            {
                string line = lines[i].Trim();
                i++;
                if (line == "}")
                    break;
                if (line == "{" || line == "EDIT")
                    continue;

                int spaceIdx = line.IndexOfAny(new[] { ' ', '\t' });
                if (spaceIdx > 0)
                {
                    string key = line.Substring(0, spaceIdx).Trim();
                    string val = line.Substring(spaceIdx + 1).Trim();
                    list.Add(new KeyValuePair<string, string>(key, val));
                }
                else if (line.Length > 0)
                {
                    list.Add(new KeyValuePair<string, string>(line, "true"));
                }
            }
            return list;
        }

        private static List<string> StripCommentsAndNormalize(string content)
        {
            var result = new List<string>();
            foreach (string rawLine in content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int hash = rawLine.IndexOf('#');
                string clean = (hash >= 0 ? rawLine.Substring(0, hash) : rawLine).Trim();
                if (!string.IsNullOrEmpty(clean))
                    result.Add(clean);
            }
            return result;
        }

        private static string[] SplitTokens(string line) =>
            line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        private static int ParseInt(string[] t, int idx, int fallback = 0) =>
            idx < t.Length && int.TryParse(t[idx], out int v) ? v : fallback;

        private static float ParseFloat(string[] t, int idx, float fallback = 0f) =>
            idx < t.Length && float.TryParse(t[idx], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        private static Vector3 ParseVec3(string[] t, int start, float fallback = 0f) =>
            new Vector3(ParseFloat(t, start, fallback), ParseFloat(t, start + 1, fallback), ParseFloat(t, start + 2, fallback));

        private static Color ParseColor(string[] t, int start) =>
            new Color(ParseFloat(t, start, 1f), ParseFloat(t, start + 1, 1f), ParseFloat(t, start + 2, 1f), ParseFloat(t, start + 3, 1f));
    }
}
