using System;
using System.Collections.Generic;
using UnityEngine;

namespace CogVR.CogsData
{
    /// <summary>
    /// Represents a single slot on a Cogs puzzle board (flat or 3D cube/polyhedron).
    /// </summary>
    [Serializable]
    public class BoardSlotData
    {
        public int Index;
        public int Left = -1;
        public int Right = -1;
        public int Up = -1;
        public int Down = -1;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Position = Vector3.zero;
        /// <summary>4-bit mask: [0]=Left, [1]=Right, [2]=Up, [3]=Down.</summary>
        public string SlideMask = "0000";

        public bool CanSlideLeft => SlideMask.Length > 0 && SlideMask[0] == '1';
        public bool CanSlideRight => SlideMask.Length > 1 && SlideMask[1] == '1';
        public bool CanSlideUp => SlideMask.Length > 2 && SlideMask[2] == '1';
        public bool CanSlideDown => SlideMask.Length > 3 && SlideMask[3] == '1';
    }

    [Serializable]
    public class FinishConditionData
    {
        public string Type;
        public int Tile = -1;
        public string Comparison;
        public float TargetValue = 1.0f;
        public Dictionary<string, string> Extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    [Serializable]
    public class ModelDef
    {
        public string Name;
        public string MeshPath;
        public Vector4 TextureTransform = new Vector4(1, 0, 1, 0);
    }

    [Serializable]
    public class TextureDef
    {
        public string Name;
        public string FilePath;
    }

    [Serializable]
    public class MaterialDef
    {
        public string Name;
        public string Effect;
        public string BaseTexId;
        public string BumpTexId;
        public Color Diffuse = Color.white;
        public Color Ambient = new Color(0.1f, 0.1f, 0.1f, 1f);
        public float Bumpiness = -1f;   // BUMPINESS (normal map strength); -1 = not given
    }

    [Serializable]
    public class GadgetData
    {
        public string Type;
        public int Layer;
        public string MeshId;
        public string LibMesh;
        public string MaterialId;
        public string LibMaterial;
        public Vector3 Translate;
        public List<Vector4> Rotations = new List<Vector4>();
        public Vector3 Scale = Vector3.one;
        public Dictionary<string, string> Params = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public float GetFloat(string key, float fallback = 0f)
        {
            if (Params.TryGetValue(key, out string val))
            {
                var parts = val.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 &&
                    float.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float parsed))
                    return parsed;
            }
            return fallback;
        }

        public int GetInt(string key, int fallback = 0)
        {
            if (Params.TryGetValue(key, out string val))
            {
                var parts = val.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && int.TryParse(parts[0], out int parsed))
                    return parsed;
            }
            return fallback;
        }

        public string GetString(string key, string fallback = "")
        {
            return Params.TryGetValue(key, out string val) ? val : fallback;
        }
    }

    [Serializable]
    public class TileData
    {
        public string Name;
        /// <summary>Slot index, or -1 for static board boundary geometry.</summary>
        public int Position = -1;
        public List<GadgetData> Gadgets = new List<GadgetData>();
    }

    /// <summary>
    /// Complete parsed representation of a #cogs-puzzle v1.0 file.
    /// </summary>
    [Serializable]
    public class PuzzleData
    {
        public string Name;
        public Vector3 CameraPosition = new Vector3(0, 0, -10);
        public Vector3 LookAt = Vector3.zero;
        public Vector2 CameraRotate = Vector2.zero;
        public string Background;

        public List<BoardSlotData> BoardSlots = new List<BoardSlotData>();
        public List<FinishConditionData> FinishConditions = new List<FinishConditionData>();
        public List<ModelDef> Models = new List<ModelDef>();
        public List<TextureDef> Textures = new List<TextureDef>();
        public List<MaterialDef> Materials = new List<MaterialDef>();
        public List<string> Sounds = new List<string>();
        public List<TileData> Tiles = new List<TileData>();
        public List<int> Scramble = new List<int>();
        public List<int> ScrambleMoves = new List<int>();
        public List<int> ScrambleTime = new List<int>();
    }
}
