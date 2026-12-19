using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// One transform animation for the mechanical menu, parsed at runtime from the
    /// assetLibrary.txt that the importer copies out of the player's own Cogs_Data.
    ///
    /// Two key formats appear in that file:
    ///  * Channel curves: "TX|TY|TZ|RX|RY|RZ n { frame value tanIn tanOut ... }".
    ///    Frames are 30 fps, tangents are slope angles in degrees, rotations are in
    ///    degrees. TZ, RX and RY are mirrored for Unity's left-handed axes.
    ///  * Older POSKEY/ROTKEY lists: millisecond times, a position, and a quaternion
    ///    written w x y z, with smooth slopes taken from the neighbouring keys.
    /// Both are evaluated with cubic Hermite segments and hold their end values.
    /// </summary>
    public sealed class CogsUiAnimClip
    {
        private struct CurveKey
        {
            public float T;        // ms
            public float V;
            public float SlopeIn;  // units per ms
            public float SlopeOut; // units per ms
        }

        private struct VecKey
        {
            public float T;        // ms
            public Vector4 V;
            public Vector4 D;      // per ms
        }

        private const int TX = 0, TY = 1, TZ = 2, RX = 3, RY = 4, RZ = 5;
        private static readonly string[] ChannelNames = { "TX", "TY", "TZ", "RX", "RY", "RZ" };
        private static readonly bool[] ChannelMirrored = { false, false, true, true, true, false };

        private readonly CurveKey[][] _channels = new CurveKey[6][];
        private VecKey[] _posKeys;
        private VecKey[] _rotKeys;
        private bool _legacy;

        public string Name { get; private set; }
        public float DurationMs { get; private set; }
        public float BlockTimeMs { get; private set; }

        public bool IsDone(float ms) => ms >= DurationMs;

        public void Evaluate(float ms, out Vector3 position, out Quaternion rotation)
        {
            if (_legacy)
            {
                Vector4 p = EvalVec(_posKeys, ms);
                Vector4 q = EvalVec(_rotKeys, ms);
                position = new Vector3(p.x, p.y, p.z);
                float len = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                rotation = len > 1e-6f ? new Quaternion(q.x / len, q.y / len, q.z / len, q.w / len) : Quaternion.identity;
                return;
            }

            position = new Vector3(EvalCurve(_channels[TX], ms), EvalCurve(_channels[TY], ms), EvalCurve(_channels[TZ], ms));
            rotation = Quaternion.Euler(EvalCurve(_channels[RX], ms), EvalCurve(_channels[RY], ms), EvalCurve(_channels[RZ], ms));
        }

        private static float Hermite(float p0, float p1, float m0, float m1, float u)
        {
            float u2 = u * u;
            float u3 = u2 * u;
            float a = 2f * p0 - 2f * p1 + m0 + m1;
            float b = -3f * p0 + 3f * p1 - 2f * m0 - m1;
            return a * u3 + b * u2 + m0 * u + p0;
        }

        private static float EvalCurve(CurveKey[] keys, float ms)
        {
            if (keys == null || keys.Length == 0) return 0f;
            if (ms <= keys[0].T) return keys[0].V;
            int last = keys.Length - 1;
            if (ms >= keys[last].T) return keys[last].V;
            int i = 0;
            while (i + 1 < last && ms >= keys[i + 1].T) i++;
            CurveKey k0 = keys[i], k1 = keys[i + 1];
            float seg = k1.T - k0.T;
            if (seg <= 0f) return k1.V;
            return Hermite(k0.V, k1.V, k0.SlopeOut * seg, k1.SlopeIn * seg, (ms - k0.T) / seg);
        }

        private static Vector4 EvalVec(VecKey[] keys, float ms)
        {
            if (keys == null || keys.Length == 0) return new Vector4(0f, 0f, 0f, 1f);
            if (ms <= keys[0].T) return keys[0].V;
            int last = keys.Length - 1;
            if (ms >= keys[last].T) return keys[last].V;
            int i = 0;
            while (i + 1 < last && ms >= keys[i + 1].T) i++;
            VecKey k0 = keys[i], k1 = keys[i + 1];
            float seg = k1.T - k0.T;
            if (seg <= 0f) return k1.V;
            float u = (ms - k0.T) / seg;
            return new Vector4(
                Hermite(k0.V.x, k1.V.x, k0.D.x * seg, k1.D.x * seg, u),
                Hermite(k0.V.y, k1.V.y, k0.D.y * seg, k1.D.y * seg, u),
                Hermite(k0.V.z, k1.V.z, k0.D.z * seg, k1.D.z * seg, u),
                Hermite(k0.V.w, k1.V.w, k0.D.w * seg, k1.D.w * seg, u));
        }

        private static void FillSlopes(VecKey[] keys)
        {
            if (keys == null) return;
            for (int i = 0; i < keys.Length; i++)
            {
                if (i == 0 || i == keys.Length - 1)
                {
                    keys[i].D = Vector4.zero;
                    continue;
                }
                float span = keys[i + 1].T - keys[i - 1].T;
                keys[i].D = span > 0f ? (keys[i + 1].V - keys[i - 1].V) / span : Vector4.zero;
            }
        }

        // ---------------------------------------------------------------- parsing

        /// <summary>Parses every ANIMATION block in the text, keyed by NAME.</summary>
        public static Dictionary<string, CogsUiAnimClip> ParseLibrary(string text)
        {
            var result = new Dictionary<string, CogsUiAnimClip>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return result;

            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            int i = 0;
            while (i < lines.Length)
            {
                string line = lines[i].Trim();
                i++;
                if (!line.StartsWith("ANIMATION", StringComparison.Ordinal)) continue;

                var clip = new CogsUiAnimClip();
                var pos = new List<VecKey>();
                var rot = new List<VecKey>();

                while (i < lines.Length)
                {
                    string l = lines[i].Trim();
                    i++;
                    if (l.Length == 0) continue;
                    if (l == "}") break;

                    string[] tok = Split(l);
                    if (tok.Length == 0) continue;
                    switch (tok[0])
                    {
                        case "NAME":
                            if (tok.Length > 1) clip.Name = tok[1];
                            break;
                        case "BLOCKTIME":
                            if (tok.Length > 1) clip.BlockTimeMs = F(tok[1]);
                            break;
                        case "POSKEY":
                            if (tok.Length >= 5)
                                pos.Add(new VecKey { T = F(tok[1]), V = new Vector4(F(tok[2]), F(tok[3]), F(tok[4]), 0f) });
                            break;
                        case "ROTKEY":
                            // written w x y z
                            if (tok.Length >= 6)
                                rot.Add(new VecKey { T = F(tok[1]), V = new Vector4(F(tok[3]), F(tok[4]), F(tok[5]), F(tok[2])) });
                            break;
                        case "NUMKEYS":
                        case "LOOP":
                            break;
                        default:
                            int ch = Array.IndexOf(ChannelNames, tok[0]);
                            if (ch >= 0 && tok.Length >= 2)
                                i = ReadChannel(lines, i, ch, (int)F(tok[1]), clip);
                            break;
                    }
                }

                if (pos.Count > 0 || rot.Count > 0)
                {
                    clip._legacy = true;
                    clip._posKeys = pos.ToArray();
                    clip._rotKeys = rot.ToArray();
                    FillSlopes(clip._posKeys);
                    FillSlopes(clip._rotKeys);
                    foreach (var k in clip._posKeys) clip.DurationMs = Mathf.Max(clip.DurationMs, k.T);
                    foreach (var k in clip._rotKeys) clip.DurationMs = Mathf.Max(clip.DurationMs, k.T);
                }

                if (!string.IsNullOrEmpty(clip.Name))
                    result[clip.Name] = clip;
            }
            return result;
        }

        private static int ReadChannel(string[] lines, int i, int ch, int count, CogsUiAnimClip clip)
        {
            float sign = ChannelMirrored[ch] ? -1f : 1f;
            var keys = new List<CurveKey>(count);
            while (i < lines.Length && keys.Count < count)
            {
                string l = lines[i].Trim();
                i++;
                if (l.Length == 0) continue;
                if (l == "}") return i;
                string[] tok = Split(l);
                if (tok.Length < 4) continue;
                float t = F(tok[0]) * 1000f / 30f;
                keys.Add(new CurveKey
                {
                    T = t,
                    V = sign * F(tok[1]),
                    SlopeIn = sign * SlopeFromAngle(F(tok[2])),
                    SlopeOut = sign * SlopeFromAngle(F(tok[3]))
                });
                clip.DurationMs = Mathf.Max(clip.DurationMs, t);
            }
            // consume the closing brace of the channel
            while (i < lines.Length)
            {
                string l = lines[i].Trim();
                i++;
                if (l == "}") break;
                if (l.Length > 0) { i--; break; }
            }
            clip._channels[ch] = keys.ToArray();
            return i;
        }

        // A tangent angle in degrees, as value units per 30 fps frame, converted to units per ms.
        private static float SlopeFromAngle(float degrees)
        {
            float clamped = Mathf.Clamp(degrees, -89.9f, 89.9f);
            return Mathf.Tan(clamped * Mathf.Deg2Rad) * 30f / 1000f;
        }

        private static string[] Split(string l) =>
            l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        private static float F(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
    }
}
