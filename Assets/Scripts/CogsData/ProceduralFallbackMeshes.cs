using System.Collections.Generic;
using UnityEngine;

namespace CogVR.CogsData
{
    /// <summary>
    /// Generates crisp, flat-shaded procedural meshes for Cogs tiles, gears, and pipes
    /// when original meshes have not been extracted or as clean VR stand-ins.
    /// </summary>
    public static class ProceduralFallbackMeshes
    {
        private static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        public static Mesh GetTileBase()
        {
            if (Cache.TryGetValue("tileBase", out Mesh m)) return m;
            m = CreateBoxMesh(0.92f, 0.14f, 0.92f);
            m.name = "Procedural_TileBase";
            Cache["tileBase"] = m;
            return m;
        }

        public static Mesh GetGear(int teeth = 8)
        {
            string key = $"gear_{teeth}";
            if (Cache.TryGetValue(key, out Mesh m)) return m;
            m = CreateGearMesh(teeth, 0.34f, 0.46f, 0.09f);
            m.name = $"Procedural_Gear_{teeth}";
            Cache[key] = m;
            return m;
        }

        public static Mesh GetPipeSegment()
        {
            if (Cache.TryGetValue("pipe", out Mesh m)) return m;
            m = CreateBoxMesh(0.28f, 0.16f, 0.85f);
            m.name = "Procedural_Pipe";
            Cache["pipe"] = m;
            return m;
        }

        private static Mesh CreateBoxMesh(float sx, float sy, float sz)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var shared = go.GetComponent<MeshFilter>().sharedMesh;
            var mesh = Object.Instantiate(shared);
            Object.DestroyImmediate(go);

            var verts = mesh.vertices;
            for (int i = 0; i < verts.Length; i++)
                verts[i] = new Vector3(verts[i].x * sx, verts[i].y * sy, verts[i].z * sz);

            mesh.vertices = verts;
            mesh.RecalculateBounds();
            mesh.RecalculateNormals();
            return mesh;
        }

        private static Mesh CreateGearMesh(int teeth, float innerR, float outerR, float thickness)
        {
            int steps = teeth * 4;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float halfH = thickness * 0.5f;

            // Build per-segment flat-shaded triangles so gear teeth edges stay crisp
            Vector3 topCenter = new Vector3(0f, halfH, 0f);
            Vector3 botCenter = new Vector3(0f, -halfH, 0f);

            for (int i = 0; i < steps; i++)
            {
                int next = (i + 1) % steps;
                float a0 = (i / (float)steps) * Mathf.PI * 2f;
                float a1 = (next / (float)steps) * Mathf.PI * 2f;

                bool isTooth0 = (i % 4 == 1 || i % 4 == 2);
                bool isTooth1 = (next % 4 == 1 || next % 4 == 2);
                float r0 = isTooth0 ? outerR : innerR;
                float r1 = isTooth1 ? outerR : innerR;

                Vector3 t0 = new Vector3(Mathf.Cos(a0) * r0, halfH, Mathf.Sin(a0) * r0);
                Vector3 t1 = new Vector3(Mathf.Cos(a1) * r1, halfH, Mathf.Sin(a1) * r1);
                Vector3 b0 = new Vector3(t0.x, -halfH, t0.z);
                Vector3 b1 = new Vector3(t1.x, -halfH, t1.z);

                // Top cap triangle
                AddTri(verts, tris, topCenter, t1, t0);
                // Bottom cap triangle
                AddTri(verts, tris, botCenter, b0, b1);
                // Outer rim quad (2 flat-shaded triangles)
                AddTri(verts, tris, t0, t1, b1);
                AddTri(verts, tris, t0, b1, b0);
            }

            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddTri(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
        {
            int idx = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            tris.Add(idx);
            tris.Add(idx + 1);
            tris.Add(idx + 2);
        }
    }
}
