using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CogVR.CogsData
{
    /// <summary>
    /// One puzzle made by the main menu's Generate Puzzle button: a puzzle the player has
    /// already solved (the template), with a few of its pieces swapped for others from the same
    /// puzzle (so it solves differently) and new scrambles. The pieces are chosen, and each
    /// scramble made, the first time the puzzle is played (in each mode: normal, Time, Moves),
    /// with the template built behind the closed iris so the solver can measure them, and kept
    /// from then on.
    /// </summary>
    [Serializable]
    public class GeneratedPuzzleRecord
    {
        public int id;              // the level id (progress keys use it)
        public int templateId;      // the original level it is made from
        public int number;          // 2 for the first one made from a template ("Gears #2"), then 3...
        public int seed;
        public int[] scramble = Array.Empty<int>();        // tile slots, like the puzzle files' SCRAMBLE
        public int[] scrambleTime = Array.Empty<int>();
        public int[] scrambleMoves = Array.Empty<int>();
        /// <summary>Per tile: -1 keeps its own piece, else the tile whose piece it has instead.</summary>
        public int[] pieces = Array.Empty<int>();
        public bool piecesChosen;

        /// <summary>
        /// True once the pieces are settled (puzzles made before piece swaps came in keep their
        /// original pieces, so their scrambles still fit).
        /// </summary>
        public bool PiecesDecided => piecesChosen || HasScramble(0) || HasScramble(1) || HasScramble(2);

        /// <summary>0 normal, 1 Time, 2 Moves (PuzzleBoard.ScrambleKind).</summary>
        public int[] Scramble(int kind) => kind == 1 ? scrambleTime : kind == 2 ? scrambleMoves : scramble;

        public bool HasScramble(int kind)
        {
            var s = Scramble(kind);
            return s != null && s.Length > 0;
        }
    }

    /// <summary>The generated puzzles, kept in persistentDataPath/CogsGenerated.json.</summary>
    public static class CogsGeneratedPuzzles
    {
        /// <summary>Generated level ids start here, well clear of the original levels' ids.</summary>
        public const int FirstId = 100000;

        [Serializable]
        private class Store
        {
            public List<GeneratedPuzzleRecord> puzzles = new List<GeneratedPuzzleRecord>();
        }

        private static Store _store;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _store = null;

        private static string FilePath => Path.Combine(Application.persistentDataPath, "CogsGenerated.json");

        public static IReadOnlyList<GeneratedPuzzleRecord> All
        {
            get { Load(); return _store.puzzles; }
        }

        private static void Load()
        {
            if (_store != null) return;
            _store = new Store();
            try
            {
                if (File.Exists(FilePath))
                    _store = JsonUtility.FromJson<Store>(File.ReadAllText(FilePath)) ?? new Store();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CogVR] Generated puzzles couldn't be read: " + ex.Message);
                _store = new Store();
            }
            if (_store.puzzles == null) _store.puzzles = new List<GeneratedPuzzleRecord>();
        }

        private static void Save()
        {
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(_store, true));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CogVR] Generated puzzles couldn't be saved: " + ex.Message);
            }
        }

        /// <summary>How many puzzles have been generated from this template.</summary>
        public static int CountFrom(int templateId)
        {
            Load();
            int n = 0;
            foreach (var r in _store.puzzles) if (r.templateId == templateId) n++;
            return n;
        }

        /// <summary>Records a new puzzle made from <paramref name="template"/>; its scrambles come later.</summary>
        public static GeneratedPuzzleRecord Create(LevelEntry template, int seed)
        {
            Load();
            int id = FirstId;
            int number = 2;
            foreach (var r in _store.puzzles)
            {
                id = Math.Max(id, r.id + 1);
                if (r.templateId == template.Id) number = Math.Max(number, r.number + 1);
            }
            var rec = new GeneratedPuzzleRecord { id = id, templateId = template.Id, number = number, seed = seed };
            _store.puzzles.Add(rec);
            Save();
            return rec;
        }

        /// <summary>Keeps a scramble made for <paramref name="kind"/> (0 normal, 1 Time, 2 Moves).</summary>
        public static void SetScramble(GeneratedPuzzleRecord rec, int kind, int[] slots)
        {
            if (rec == null || slots == null) return;
            Load();
            if (kind == 1) rec.scrambleTime = slots;
            else if (kind == 2) rec.scrambleMoves = slots;
            else rec.scramble = slots;
            Save();
        }

        /// <summary>Keeps the piece swaps chosen for a puzzle (null: its own pieces).</summary>
        public static void SetPieces(GeneratedPuzzleRecord rec, int[] pieces)
        {
            if (rec == null) return;
            Load();
            rec.pieces = pieces ?? Array.Empty<int>();
            rec.piecesChosen = true;
            Save();
        }

        /// <summary>
        /// Gives each tile listed in <paramref name="pieces"/> a copy of another tile's piece (its
        /// gadgets and name), as the puzzle file had them. Returns how many tiles changed.
        /// </summary>
        public static int ApplyPieces(PuzzleData puzzle, int[] pieces)
        {
            if (puzzle == null || pieces == null || pieces.Length != puzzle.Tiles.Count) return 0;
            var original = new List<(string name, List<GadgetData> gadgets)>(puzzle.Tiles.Count);
            foreach (var t in puzzle.Tiles) original.Add((t.Name, t.Gadgets));
            int changed = 0;
            for (int i = 0; i < pieces.Length; i++)
            {
                int d = pieces[i];
                if (d < 0 || d >= puzzle.Tiles.Count || d == i) continue;
                puzzle.Tiles[i].Name = original[d].name;
                puzzle.Tiles[i].Gadgets = CloneGadgets(original[d].gadgets);
                changed++;
            }
            return changed;
        }

        public static List<GadgetData> CloneGadgets(List<GadgetData> src)
        {
            var list = new List<GadgetData>(src != null ? src.Count : 0);
            if (src == null) return list;
            foreach (var g in src)
            {
                if (g == null) continue;
                list.Add(new GadgetData
                {
                    Type = g.Type, Layer = g.Layer, MeshId = g.MeshId, LibMesh = g.LibMesh,
                    MaterialId = g.MaterialId, LibMaterial = g.LibMaterial,
                    Translate = g.Translate, Scale = g.Scale,
                    Rotations = new List<Vector4>(g.Rotations ?? new List<Vector4>()),
                    Params = new Dictionary<string, string>(g.Params ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase),
                });
            }
            return list;
        }

        /// <summary>
        /// Off: generated puzzles are left out of the level list (they stay saved). Set by the
        /// game manager before the catalog loads.
        /// </summary>
        public static bool Enabled = true;

        /// <summary>The list entry for a generated puzzle: the template's targets and hint, its own id and title.</summary>
        public static LevelEntry MakeEntry(GeneratedPuzzleRecord rec, LevelEntry template)
        {
            return new LevelEntry
            {
                Id = rec.id,
                StarsRequired = 0,
                TimeGold = template.TimeGold,
                TimeSilver = template.TimeSilver,
                TimeBronze = template.TimeBronze,
                MoveGold = template.MoveGold,
                MoveSilver = template.MoveSilver,
                MoveBronze = template.MoveBronze,
                PuzzlePath = template.PuzzlePath,
                Title = $"{template.Title} #{rec.number}",
                HintText = template.HintText,
                Generated = rec,
            };
        }

        /// <summary>Adds the generated puzzles after the original levels (skips any whose template is gone).</summary>
        public static void AppendTo(List<LevelEntry> levels)
        {
            if (!Enabled) return;
            if (levels == null) return;
            Load();
            var byId = new Dictionary<int, LevelEntry>();
            foreach (var e in levels) if (e != null && !e.IsGenerated) byId[e.Id] = e;
            foreach (var r in _store.puzzles)
                if (byId.TryGetValue(r.templateId, out var t)) levels.Add(MakeEntry(r, t));
        }
    }
}
