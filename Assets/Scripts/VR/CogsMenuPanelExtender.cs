using System.Collections.Generic;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// Makes room on the main menu panel for a third button on its upper board (Generate Puzzle,
    /// under Challenge Mode). The panel is one mesh: two wooden boards on the front (Inventor and
    /// Challenge above the axle, How to Play / Options / Quit below) and one board on the back
    /// (Back, the two challenge cards, Time and Moves), with the brass plates painted into the
    /// texture. It flips about the axle at its middle, so it grows evenly and the axle stays put.
    ///  * Front: the upper board is replaced by a copy of the three-row lower board, mirrored top to
    ///    bottom (its outer corner brackets go to the top, its axle brackets to the axle; the rings
    ///    and plates are symmetric). The lower board drops so the two meet at the axle rod.
    ///  * Back: the two parchment challenge cards get taller: a band from their middle is copied in
    ///    (their side frames run straight, so it joins up; one faint seam on the parchment), and
    ///    the Back plate above and the Time/Moves plates below move out to the new edges.
    ///  * Buttons and labels move to their new rows: the lower ones with their board, Inventor and
    ///    Challenge to the copy's top two rows (Generate Puzzle takes the third); the COGS letters
    ///    above the panel are lifted a little to clear it.
    /// All measures are in the panel mesh's own space (the original's uiEntryMenu "default" mesh).
    /// </summary>
    public static class CogsMenuPanelExtender
    {
        private const float SeamY = 0.34f;               // between the upper (0.38..) and lower (..0.305) boards
        private const float FrontZ = -0.30f;             // the front boards are at z -0.63..-0.46
        private const float BackLine = -0.30f;           // back: across the middle of both cards (-1.19..1.33)
        private const float BackTop = 1.40f;             // back: things above this (the Back plate) move up
        private const float BackBottom = -1.15f;         // ... and below this (Time / Moves) move down; the cards' text stays
        private const float AxleX = 3.3f;                // the axle pegs stick out beyond the boards
        private const float LogoClearance = 0.26f;       // how much the panel's top can rise before the COGS letters lift

        // What the mesh rebuild worked out (panel mesh space).
        private static float _lowerShift;                // the lower board moves by this (down)
        private static float _topGrowth, _bottomGrowth;  // how far the top edge rises and the bottom edge drops
        private static float _generateY = float.NaN;     // the new third row on the upper board

        /// <summary>Extends the panel mesh and moves what sits on it. Returns false if the panel isn't as expected.</summary>
        public static bool Extend(Transform entry, Transform menu)
        {
            if (menu == null) return false;
            var mf = menu.Find("default") != null ? menu.Find("default").GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable)
            {
                Debug.LogWarning("[CogVR] Main menu panel mesh not found or not readable: Generate Puzzle gets no room.");
                return false;
            }

            // The buttons on each board, top to bottom (Inventor, Challenge; How to Play, Options, Quit).
            var upperButtons = new List<Transform>();
            var lowerButtons = new List<Transform>();
            foreach (Transform child in menu)
            {
                if (!child.name.StartsWith("uiButton", System.StringComparison.Ordinal) || child.localPosition.z >= 0f) continue;
                (child.localPosition.y > SeamY ? upperButtons : lowerButtons).Add(child);
            }
            upperButtons.Sort((a, b) => b.localPosition.y.CompareTo(a.localPosition.y));
            lowerButtons.Sort((a, b) => b.localPosition.y.CompareTo(a.localPosition.y));
            if (upperButtons.Count != 2 || lowerButtons.Count != 3)
            {
                Debug.LogWarning($"[CogVR] Main menu panel: expected 2 + 3 buttons, found {upperButtons.Count} + {lowerButtons.Count}.");
                return false;
            }

            var mesh = BuildExtendedMesh(mf.sharedMesh);
            if (mesh == null) return false;
            mf.sharedMesh = mesh;

            // The copy's rows are the lower board's, mirrored: its Quit row is the new top row.
            float RowY(Transform lower) => -(lower.localPosition.y + _lowerShift);
            float inventorY = upperButtons[0].localPosition.y, challengeY = upperButtons[1].localPosition.y;
            float inventorTo = RowY(lowerButtons[2]), challengeTo = RowY(lowerButtons[1]);
            _generateY = RowY(lowerButtons[0]);
            float splitY = (inventorY + challengeY) * 0.5f;

            float ShiftFor(Vector3 p)
            {
                if (p.z < 0f)
                {
                    if (p.y < SeamY) return _lowerShift;
                    return p.y > splitY ? inventorTo - inventorY : challengeTo - challengeY;
                }
                return p.y > BackTop ? _topGrowth : (p.y < BackBottom ? -_bottomGrowth : 0f);
            }

            // Buttons, labels and the rest on the panel move with the part they sit on.
            var moved = new List<Transform>();
            foreach (Transform child in menu)
            {
                if (child == mf.transform) continue;
                child.localPosition += new Vector3(0f, ShiftFor(child.localPosition), 0f);
                moved.Add(child);
            }
            // Labels the scene keeps elsewhere under the main menu frame (not under a moved part).
            if (entry != null)
            {
                foreach (var tf in entry.GetComponentsInChildren<Transform>(true))
                {
                    if (!tf.name.StartsWith("Text", System.StringComparison.Ordinal)) continue;
                    if (IsUnder(tf, moved) || !IsUnder(tf, new List<Transform> { entry })) continue;
                    Vector3 local = menu.InverseTransformPoint(tf.position);
                    if (Mathf.Abs(local.x) > 4f || Mathf.Abs(local.y) > 2.3f) continue;   // not on the panel
                    float dy = ShiftFor(local);
                    if (dy == 0f) continue;
                    tf.position += menu.TransformVector(new Vector3(0f, dy, 0f));
                }
                // The COGS letters hang just above the panel.
                float lift = Mathf.Max(0f, _topGrowth - LogoClearance);
                foreach (Transform child in entry)
                    if (child.name.StartsWith("uiLogo", System.StringComparison.Ordinal))
                        child.localPosition += new Vector3(0f, lift, 0f);
            }
            return true;
        }

        /// <summary>
        /// Adds the Generate Puzzle button and label, copies of Challenge Mode's, on the upper
        /// board's new third row (after Extend). Returns the new button's base, or null.
        /// </summary>
        public static Transform AddGenerateRow(Transform entry, Transform menu)
        {
            var challenge = menu != null ? menu.Find("uiButtonChallengeBase") : null;
            if (challenge == null || float.IsNaN(_generateY)) return null;
            float dy = _generateY - challenge.localPosition.y;
            var copy = Object.Instantiate(challenge.gameObject, challenge.parent, false);
            copy.name = "uiButtonGenerateBase";
            copy.transform.localPosition = challenge.localPosition + new Vector3(0f, dy, 0f);
            copy.transform.localRotation = challenge.localRotation;
            copy.transform.localScale = challenge.localScale;
            var inner = copy.transform.Find("buttonRound challenge");
            if (inner != null) inner.name = "buttonRound generate";

            Transform label = null;
            if (entry != null)
                foreach (var tf in entry.GetComponentsInChildren<Transform>(true))
                    if (tf.name == "TextChallengeMode") { label = tf; break; }
            if (label != null && label.parent != null)
            {
                var text = Object.Instantiate(label.gameObject, label.parent, false);
                text.name = "TextGeneratePuzzle";
                text.transform.localRotation = label.localRotation;
                text.transform.localScale = label.localScale;
                text.transform.position = label.position + menu.TransformVector(new Vector3(0f, dy, 0f));
            }
            return copy.transform;
        }

        private static bool IsUnder(Transform tf, List<Transform> roots)
        {
            for (var p = tf; p != null; p = p.parent)
                if (roots.Contains(p)) return true;
            return false;
        }

        // ---------------------------------------------------------------- mesh

        private sealed class Face
        {
            public float X0 = float.MaxValue, X1 = float.MinValue, Y0 = float.MaxValue, Y1 = float.MinValue, Z;
            public int Submesh = -1;
            public double[] U = new double[3], V = new double[3];   // uv = a*x + b*y + c
            public Vector3 Normal;
            public Vector4 Tangent;
            public bool Ccw;
        }

        private static Mesh BuildExtendedMesh(Mesh src)
        {
            var verts = new List<Vector3>(); src.GetVertices(verts);
            var normals = new List<Vector3>(); src.GetNormals(normals);
            var tangents = new List<Vector4>(); src.GetTangents(tangents);
            var uvs = new List<Vector2>(); src.GetUVs(0, uvs);
            if (verts.Count == 0 || uvs.Count != verts.Count) return null;
            bool hasN = normals.Count == verts.Count, hasT = tangents.Count == verts.Count;

            float zMax = float.MinValue, yMax = float.MinValue;
            foreach (var v in verts) { zMax = Mathf.Max(zMax, v.z); if (Mathf.Abs(v.x) < AxleX) yMax = Mathf.Max(yMax, v.y); }
            const float Eps = 0.004f;

            // Sort the triangles: the lower board (kept and mirrored), the upper board (dropped),
            // the back face (rebuilt in pieces) and the rest (axle, back slab sides, struts).
            var back = new Face { Z = zMax };
            var keep = new List<int>[src.subMeshCount];
            var lowerTris = new List<int>[src.subMeshCount];
            var isLower = new bool[verts.Count];
            float lowTop = float.MinValue, lowBottom = float.MaxValue;
            int upperCount = 0;
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                keep[sm] = new List<int>();
                lowerTris[sm] = new List<int>();
                var tris = src.GetTriangles(sm);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int ia = tris[t], ib = tris[t + 1], ic = tris[t + 2];
                    Vector3 a = verts[ia], b = verts[ib], c = verts[ic];
                    if (a.z < FrontZ && b.z < FrontZ && c.z < FrontZ)
                    {
                        if (Mathf.Max(a.y, Mathf.Max(b.y, c.y)) >= SeamY) { upperCount++; continue; }   // replaced
                        lowerTris[sm].Add(ia); lowerTris[sm].Add(ib); lowerTris[sm].Add(ic);
                        keep[sm].Add(ia); keep[sm].Add(ib); keep[sm].Add(ic);
                        foreach (int i in new[] { ia, ib, ic })
                        {
                            isLower[i] = true;
                            lowTop = Mathf.Max(lowTop, verts[i].y);
                            lowBottom = Mathf.Min(lowBottom, verts[i].y);
                        }
                        continue;
                    }
                    if (Mathf.Abs(a.z - zMax) < Eps && Mathf.Abs(b.z - zMax) < Eps && Mathf.Abs(c.z - zMax) < Eps)
                    {
                        if (back.Submesh < 0)
                        {
                            back.Submesh = sm;
                            if (!SolveUv(a, b, c, uvs[ia], uvs[ib], uvs[ic], back)) return null;
                            back.Normal = hasN ? normals[ia] : Vector3.forward;
                            back.Tangent = hasT ? tangents[ia] : new Vector4(1, 0, 0, 1);
                            back.Ccw = Vector3.Cross(b - a, c - a).z > 0f;
                        }
                        foreach (var p in new[] { a, b, c })
                        {
                            back.X0 = Mathf.Min(back.X0, p.x); back.X1 = Mathf.Max(back.X1, p.x);
                            back.Y0 = Mathf.Min(back.Y0, p.y); back.Y1 = Mathf.Max(back.Y1, p.y);
                        }
                        continue;
                    }
                    keep[sm].Add(ia); keep[sm].Add(ib); keep[sm].Add(ic);
                }
            }
            // Sanity: as measured from the original (lower board -2.14..0.305, back -2.14..2.13).
            if (back.Submesh < 0 || upperCount == 0 || lowTop < 0.2f || lowTop > SeamY || lowBottom > -1.5f
                || back.Y0 > BackLine - 1f || back.Y1 < BackLine + 1.5f)
            {
                Debug.LogWarning($"[CogVR] Main menu panel isn't laid out as expected (lower board {lowBottom:F2}..{lowTop:F2}, " +
                                 $"upper tris {upperCount}, back {back.Y0:F2}..{back.Y1:F2}).");
                return null;
            }

            // The lower board drops so its top meets the axle; its mirror image above meets it there.
            _lowerShift = -lowTop;
            _bottomGrowth = lowTop;
            _topGrowth = -(lowBottom - lowTop) - yMax;

            var outVerts = new List<Vector3>(verts.Count * 2);
            for (int i = 0; i < verts.Count; i++)
            {
                var v = verts[i];
                if (isLower[i]) v.y += _lowerShift;
                else if (Mathf.Abs(v.x) > AxleX) { }                                   // axle pegs
                else if (Mathf.Abs(v.y) < 0.16f && Mathf.Abs(v.z) < 0.15f) { }         // axle rod
                else v.y += v.y > 0f ? _topGrowth : -_bottomGrowth;                    // back slab, struts
                outVerts.Add(v);
            }
            var outN = new List<Vector3>(normals);
            var outT = new List<Vector4>(tangents);
            var outUv = new List<Vector2>(uvs);

            // The mirrored copy of the lower board (mirroring flips the winding and the tangent sign).
            var copyOf = new Dictionary<int, int>();
            int CopyVertex(int i)
            {
                if (copyOf.TryGetValue(i, out int j)) return j;
                j = outVerts.Count;
                var v = outVerts[i];
                outVerts.Add(new Vector3(v.x, -v.y, v.z));
                outUv.Add(uvs[i]);
                if (hasN) { var n = normals[i]; outN.Add(new Vector3(n.x, -n.y, n.z)); }
                if (hasT) { var t = tangents[i]; outT.Add(new Vector4(t.x, -t.y, t.z, -t.w)); }
                copyOf[i] = j;
                return j;
            }
            for (int sm = 0; sm < lowerTris.Length; sm++)
            {
                var l = lowerTris[sm];
                for (int t = 0; t + 2 < l.Count; t += 3)
                {
                    int a = CopyVertex(l[t]), b = CopyVertex(l[t + 1]), c = CopyVertex(l[t + 2]);
                    keep[sm].Add(a); keep[sm].Add(c); keep[sm].Add(b);
                }
            }

            void Piece(Face f, float x0, float x1, float gy0, float gy1, float sy0, float sy1)
            {
                if (x1 - x0 < 1e-4f || gy1 - gy0 < 1e-4f) return;
                int baseIdx = outVerts.Count;
                float[] xs = { x0, x1, x1, x0 };
                float[] gys = { gy0, gy0, gy1, gy1 };
                float[] sys = { sy0, sy0, sy1, sy1 };
                for (int k = 0; k < 4; k++)
                {
                    outVerts.Add(new Vector3(xs[k], gys[k], f.Z));
                    outUv.Add(new Vector2((float)(f.U[0] * xs[k] + f.U[1] * sys[k] + f.U[2]),
                                          (float)(f.V[0] * xs[k] + f.V[1] * sys[k] + f.V[2])));
                    if (hasN) outN.Add(f.Normal);
                    if (hasT) outT.Add(f.Tangent);
                }
                var list = keep[f.Submesh];
                if (f.Ccw) { list.Add(baseIdx); list.Add(baseIdx + 1); list.Add(baseIdx + 2); list.Add(baseIdx); list.Add(baseIdx + 2); list.Add(baseIdx + 3); }
                else { list.Add(baseIdx); list.Add(baseIdx + 2); list.Add(baseIdx + 1); list.Add(baseIdx); list.Add(baseIdx + 3); list.Add(baseIdx + 2); }
            }

            // Back: a band across the middle of the cards is copied in, as tall as the panel grew.
            float grow = _topGrowth + _bottomGrowth;
            Piece(back, back.X0, back.X1, back.Y0 - _bottomGrowth, BackLine - _bottomGrowth, back.Y0, BackLine);
            Piece(back, back.X0, back.X1, BackLine - _bottomGrowth, BackLine + _topGrowth, BackLine, BackLine + grow);
            Piece(back, back.X0, back.X1, BackLine + _topGrowth, back.Y1 + _topGrowth, BackLine, back.Y1);

            var mesh = new Mesh { name = src.name + "_Extended" };
            if (outVerts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(outVerts);
            if (hasN) mesh.SetNormals(outN);
            if (hasT) mesh.SetTangents(outT);
            mesh.SetUVs(0, outUv);
            mesh.subMeshCount = keep.Length;
            for (int sm = 0; sm < keep.Length; sm++) mesh.SetTriangles(keep[sm], sm, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The face's texture mapping as uv = a*x + b*y + c, from one of its triangles.</summary>
        private static bool SolveUv(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Face f)
        {
            double det = a.x * (b.y - c.y) - a.y * (b.x - c.x) + (b.x * c.y - c.x * b.y);
            if (System.Math.Abs(det) < 1e-9) return false;
            double[] Solve(double pa, double pb, double pc)
            {
                double A = (pa * (b.y - c.y) - a.y * (pb - pc) + (pb * c.y - pc * b.y)) / det;
                double B = (a.x * (pb - pc) - pa * (b.x - c.x) + (b.x * pc - c.x * pb)) / det;
                double C = (a.x * (b.y * pc - c.y * pb) - a.y * (b.x * pc - c.x * pb) + pa * (b.x * c.y - c.x * b.y)) / det;
                return new[] { A, B, C };
            }
            f.U = Solve(ua.x, ub.x, uc.x);
            f.V = Solve(ua.y, ub.y, uc.y);
            return true;
        }
    }
}
