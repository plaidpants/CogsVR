using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CogVR.CogsData
{
    /// <summary>
    /// Metadata for a single level entry parsed from Cogs' levelInfo.txt.
    /// </summary>
    [Serializable]
    public class LevelEntry
    {
        public int Id;
        public int StarsRequired;
        public int MoveGold;
        public int MoveSilver;
        public int MoveBronze;
        public int TimeGold;
        public int TimeSilver;
        public int TimeBronze;
        public string PuzzlePath;
        public string Title;
        public string HintText;

        /// <summary>Set on puzzles made by Generate Puzzle (CogsGeneratedPuzzles); null on the originals.</summary>
        public GeneratedPuzzleRecord Generated;
        public bool IsGenerated => Generated != null;
    }

    /// <summary>
    /// Parses Cogs' #cogs-levels v1.0 localization/levelInfo.txt format.
    /// </summary>
    public static class LevelInfoParser
    {
        public static List<LevelEntry> Parse(string content)
        {
            var levels = new List<LevelEntry>();
            if (string.IsNullOrWhiteSpace(content))
                return levels;

            int index = 0;
            int length = content.Length;

            // Skip header lines starting with '#' or blank lines until the level count
            SkipWhitespaceAndComments(content, ref index);
            if (!TryReadInt(content, ref index, out _))
                return levels;

            while (index < length)
            {
                SkipWhitespaceAndComments(content, ref index);
                if (index >= length)
                    break;

                if (!TryReadInt(content, ref index, out int id))
                    break;

                var entry = new LevelEntry
                {
                    Id = id,
                    StarsRequired = ReadIntOrDefault(content, ref index),
                    TimeGold = ReadIntOrDefault(content, ref index),
                    TimeSilver = ReadIntOrDefault(content, ref index),
                    TimeBronze = ReadIntOrDefault(content, ref index),
                    MoveGold = ReadIntOrDefault(content, ref index),
                    MoveSilver = ReadIntOrDefault(content, ref index),
                    MoveBronze = ReadIntOrDefault(content, ref index),
                    PuzzlePath = ReadQuotedString(content, ref index),
                    Title = ReadQuotedString(content, ref index),
                    HintText = ReadQuotedString(content, ref index)
                };

                // Remastered levelInfo.txt entries can include an extra quoted hint string (mobile/touch variant)
                while (index < length)
                {
                    SkipWhitespaceAndComments(content, ref index);
                    if (index < length && content[index] == '"')
                        ReadQuotedString(content, ref index);
                    else
                        break;
                }

                levels.Add(entry);
            }

            return levels;
        }

        private static void SkipWhitespaceAndComments(string s, ref int i)
        {
            while (i < s.Length)
            {
                if (char.IsWhiteSpace(s[i]))
                {
                    i++;
                    continue;
                }
                if (s[i] == '#')
                {
                    while (i < s.Length && s[i] != '\n')
                        i++;
                    continue;
                }
                break;
            }
        }

        private static bool TryReadInt(string s, ref int i, out int value)
        {
            SkipWhitespaceAndComments(s, ref i);
            int start = i;
            if (i < s.Length && s[i] == '-')
                i++;
            while (i < s.Length && char.IsDigit(s[i]))
                i++;

            if (i > start && int.TryParse(s.Substring(start, i - start), out value))
                return true;

            value = 0;
            return false;
        }

        private static int ReadIntOrDefault(string s, ref int i)
        {
            return TryReadInt(s, ref i, out int v) ? v : 0;
        }

        private static string ReadQuotedString(string s, ref int i)
        {
            SkipWhitespaceAndComments(s, ref i);
            if (i >= s.Length || s[i] != '"')
                return string.Empty;

            i++; // skip opening quote
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\r')
                {
                    i++;
                    continue;
                }
                sb.Append(s[i]);
                i++;
            }
            if (i < s.Length && s[i] == '"')
                i++;

            return sb.ToString();
        }
    }
}
