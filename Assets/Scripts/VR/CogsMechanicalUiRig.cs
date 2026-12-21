using System;
using System.Collections.Generic;
using CogVR.CogsData;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace CogVR.VR
{
    /// <summary>
    /// Clickable VR / PC interactable attached to reconstructed Cogs 3D mechanical buttons.
    /// The click reports where the ray hit, for dials and lists that care about position.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class MechanicalUiButton : XRSimpleInteractable
    {
        private Action _onClick;
        private Action<Vector3> _onClickAt;

        /// <summary>Set by desktop input while the mouse button is held on this control.</summary>
        public bool ExternallyHeld { get; set; }

        /// <summary>True while a controller (or the mouse) is still pressing this control.</summary>
        public bool IsHeld => isSelected || ExternallyHeld;

        /// <summary>Set by desktop input while the mouse button is held on this control (for dragging).</summary>
        public Ray? ExternalPointerRay { get; set; }

        /// <summary>The pointing ray of whatever is pressing this control right now (controller or mouse).</summary>
        public bool TryGetPointerRay(out Ray ray)
        {
            if (ExternallyHeld && ExternalPointerRay.HasValue)
            {
                ray = ExternalPointerRay.Value;
                return true;
            }
            foreach (var interactor in interactorsSelecting)
            {
                if (interactor is XRRayInteractor rayInteractor)
                {
                    Transform o = rayInteractor.rayOriginTransform != null ? rayInteractor.rayOriginTransform : rayInteractor.transform;
                    ray = new Ray(o.position, o.forward);
                    return true;
                }
            }
            ray = default;
            return false;
        }

        /// <summary>Set by desktop input while the mouse cursor is over this control.</summary>
        public bool ExternallyHovered { get; set; }

        /// <summary>Whether the control can be pushed right now (screen, input lock). Null = always.</summary>
        public Func<bool> CanInteract { get; set; }

        // ---- hover glow: a lit copy of each material, swapped in while pointed at
        private static readonly Color GlowColor = new Color(0.30f, 0.24f, 0.13f, 1f);
        private static readonly Dictionary<Material, Material> GlowMaterials = new Dictionary<Material, Material>();
        [NonSerialized] private Renderer[] _glowRenderers;
        [NonSerialized] private Material[][] _normalMaterials;
        [NonSerialized] private bool _glowing;

        private void LateUpdate()
        {
            bool want = (isHovered || ExternallyHovered) && (CanInteract == null || CanInteract());
            if (want != _glowing)
            {
                SetGlow(want);
                if (want) Tick();
            }
        }

        /// <summary>
        /// A short haptic tick on the controller pointing at the control, as it lights up (only
        /// controls that can be pushed right now glow, so disabled ones and the puzzle stay quiet).
        /// </summary>
        private void Tick()
        {
            foreach (var interactor in interactorsHovering)
                if (interactor is XRBaseControllerInteractor controller)
                    CogVRControllerSetup.Pulse(controller, 0.3f, 0.04f);
        }

        protected override void OnDisable()
        {
            if (_glowing) SetGlow(false);
            ExternallyHovered = false;
            base.OnDisable();
        }

        private void SetGlow(bool on)
        {
            _glowing = on;
            // (Rebuilt if missing: a script reload during Play mode restores some fields but not others.)
            if (_glowRenderers == null || _normalMaterials == null || _normalMaterials.Length != _glowRenderers.Length)
            {
                var list = new List<Renderer>();
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                {
                    if (r.GetComponent<TMPro.TMP_Text>() != null) continue;   // leave labels alone
                    list.Add(r);
                }
                _glowRenderers = list.ToArray();
                _normalMaterials = new Material[_glowRenderers.Length][];
            }
            // Remember what each part shows right now (it may have changed since the last hover).
            if (on)
                for (int i = 0; i < _glowRenderers.Length; i++)
                    if (_glowRenderers[i] != null) _normalMaterials[i] = _glowRenderers[i].sharedMaterials;

            for (int i = 0; i < _glowRenderers.Length; i++)
            {
                var r = _glowRenderers[i];
                if (r == null) continue;
                var src = _normalMaterials[i];
                if (src == null) continue;
                if (!on) { r.sharedMaterials = src; continue; }

                // Draw each mesh once more with an additive, unlit copy of its own texture on
                // top: a warm brightening that doesn't depend on the scene lights or on
                // lighting-shader options a Quest build may strip.
                var glow = GlowOf(src.Length > 0 ? src[0] : null);
                if (glow == null) continue;
                var mats = new Material[src.Length + 1];
                for (int m = 0; m < src.Length; m++) mats[m] = src[m];
                mats[src.Length] = glow;
                r.sharedMaterials = mats;
            }
        }

        private static Material GlowOf(Material src)
        {
            if (src != null && GlowMaterials.TryGetValue(src, out var glow) && glow != null) return glow;
            Shader unlit = Shader.Find("CogVR/Unlit");
            if (unlit == null) return null;
            glow = new Material(unlit) { name = (src != null ? src.name : "Plain") + "_Glow" };
            Texture tex = null;
            Vector2 scale = Vector2.one, offset = Vector2.zero;
            if (src != null)
            {
                string prop = src.HasProperty("_BaseMap") ? "_BaseMap" : (src.HasProperty("_MainTex") ? "_MainTex" : null);
                if (prop != null)
                {
                    tex = src.GetTexture(prop);
                    scale = src.GetTextureScale(prop);
                    offset = src.GetTextureOffset(prop);
                }
            }
            glow.mainTexture = tex != null ? tex : Texture2D.whiteTexture;
            glow.mainTextureScale = scale;
            glow.mainTextureOffset = offset;
            glow.SetColor("_Color", tex != null ? GlowColor : GlowColor * 0.5f);
            glow.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            glow.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            glow.SetFloat("_ZWrite", 0f);
            glow.SetFloat("_DepthOffset", -1f);
            glow.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            if (src != null) GlowMaterials[src] = glow;
            return glow;
        }

        public void Bind(Action onClick)
        {
            _onClick = onClick;
        }

        public void BindAt(Action<Vector3> onClickAt)
        {
            _onClickAt = onClickAt;
        }

        public void TriggerClick()
        {
            TriggerClick(transform.position);
        }

        public void TriggerClick(Vector3 worldPoint)
        {
            _onClickAt?.Invoke(worldPoint);
            _onClick?.Invoke();
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            Vector3 point = transform.position;
            if (args.interactorObject is XRRayInteractor ray && ray.TryGetCurrent3DRaycastHit(out RaycastHit hit))
                point = hit.point;
            if (args.interactorObject is XRBaseControllerInteractor ctrl)
                ctrl.SendHapticImpulse(0.35f, 0.05f);
            TriggerClick(point);
        }
    }

    /// <summary>
    /// Rebuilds the original Cogs level0 mechanical UI hierarchy at runtime from ui_scene.json
    /// (extracted from the player's own Cogs_Data, so nothing copyrighted ships in the repo/APK).
    /// It only builds the scene; CogsMenuController animates it and runs the menus.
    /// </summary>
    public class CogsMechanicalUiRig : MonoBehaviour
    {
        [Header("VR Rig Placement")]
        [SerializeField] private Vector3 rigWorldPosition = new Vector3(0f, 1.25f, 1.40f);
        [SerializeField] private float rigScale = 0.105f;

        public bool IsBuilt { get; private set; }
        public float RigScale => rigScale;
        public CogsAssetLibrary Library { get; private set; }
        public Transform UiRoot => _uiRoot;

        private Transform _uiRoot;
        private readonly Dictionary<string, Transform> _byPath = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private readonly Dictionary<Transform, RuntimeUiSceneNode> _nodeOf = new Dictionary<Transform, RuntimeUiSceneNode>();
        private readonly Dictionary<string, Material> _matCache = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

        public bool BuildFromLibrary(CogsAssetLibrary library)
        {
            if (IsBuilt || library == null || library.RuntimeUiScene == null || library.RuntimeUiScene.Nodes == null || library.RuntimeUiScene.Nodes.Count == 0)
                return IsBuilt;

            Library = library;
            var nodes = library.RuntimeUiScene.Nodes;
            var created = new Transform[nodes.Count];
            var paths = new string[nodes.Count];
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                string name = string.IsNullOrEmpty(n.Name) ? $"UiNode_{i}" : n.Name;
                var go = new GameObject(name);
                bool hasParent = n.ParentIdx >= 0 && n.ParentIdx < i;
                Transform parent = hasParent ? created[n.ParentIdx] : transform;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = new Vector3(n.PosX, n.PosY, n.PosZ);
                go.transform.localRotation = new Quaternion(n.RotX, n.RotY, n.RotZ, n.RotW);
                go.transform.localScale = new Vector3(n.ScaleX, n.ScaleY, n.ScaleZ);
                go.SetActive(n.IsActive);

                if (!string.IsNullOrEmpty(n.MeshName))
                {
                    Mesh mesh = library.FindMesh(n.MeshName);
                    if (mesh != null)
                    {
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = GetOrCreateUiMaterial(library, litShader, n);
                    }
                }

                created[i] = go.transform;
                _nodeOf[go.transform] = n;

                // Paths are relative to the "UI" root, e.g. "uiFrameSelectBase/uiSelect".
                if (!hasParent)
                    paths[i] = string.Empty;
                else
                    paths[i] = string.IsNullOrEmpty(paths[n.ParentIdx]) ? name : paths[n.ParentIdx] + "/" + name;
                if (!string.IsNullOrEmpty(paths[i]) && !_byPath.ContainsKey(paths[i]))
                    _byPath[paths[i]] = go.transform;
            }

            _uiRoot = created[0];
            _uiRoot.localPosition = Vector3.zero;
            _uiRoot.localRotation = Quaternion.identity;
            _uiRoot.localScale = Vector3.one;

            transform.position = rigWorldPosition;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one * rigScale;

            IsBuilt = true;
            Debug.Log($"[CogVR] Reconstructed original Cogs mechanical UI scene ({nodes.Count} nodes) in VR.");
            return true;
        }

        /// <summary>Finds a node by its path under the UI root, e.g. "uiFrameHudBase/uiFrameHud".</summary>
        public Transform Find(string path)
        {
            if (string.IsNullOrEmpty(path)) return _uiRoot;
            return _byPath.TryGetValue(path, out var tf) ? tf : null;
        }

        /// <summary>Depth-first search for a descendant by exact name (includes inactive nodes).</summary>
        public static Transform FindDescendant(Transform root, string name)
        {
            if (root == null) return null;
            for (int i = 0; i < root.childCount; i++)
            {
                var c = root.GetChild(i);
                if (c.name == name) return c;
                var deep = FindDescendant(c, name);
                if (deep != null) return deep;
            }
            return null;
        }

        public RuntimeUiSceneNode NodeOf(Transform tf)
        {
            return tf != null && _nodeOf.TryGetValue(tf, out var n) ? n : null;
        }

        /// <summary>
        /// Makes a node clickable: a MeshCollider with the original collision mesh when the
        /// cache has it, else the node's (or its first child's) visible mesh, else a box.
        /// </summary>
        public MechanicalUiButton MakeClickable(Transform tf)
        {
            if (tf == null) return null;
            var existing = tf.GetComponent<MechanicalUiButton>();
            if (existing != null) return existing;

            if (tf.GetComponent<Collider>() == null)
            {
                Mesh colMesh = null;
                var node = NodeOf(tf);
                if (node != null && !string.IsNullOrEmpty(node.ColliderMeshName) && Library != null)
                    colMesh = Library.FindMesh(node.ColliderMeshName);

                if (colMesh == null)
                {
                    var mf = tf.GetComponent<MeshFilter>();
                    if (mf != null) colMesh = mf.sharedMesh;
                }

                if (colMesh != null)
                {
                    tf.gameObject.AddComponent<MeshCollider>().sharedMesh = colMesh;
                }
                else
                {
                    // Child meshes (e.g. "default" under "buttonRound"): fit a box to them in tf's space.
                    var filters = tf.GetComponentsInChildren<MeshFilter>(true);
                    bool any = false;
                    var b = new Bounds();
                    foreach (var f in filters)
                    {
                        if (f.sharedMesh == null) continue;
                        var mb = f.sharedMesh.bounds;
                        for (int c = 0; c < 8; c++)
                        {
                            Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                            Vector3 p = tf.InverseTransformPoint(f.transform.TransformPoint(corner));
                            if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                            else b.Encapsulate(p);
                        }
                    }
                    var box = tf.gameObject.AddComponent<BoxCollider>();
                    if (any)
                    {
                        box.center = b.center;
                        box.size = Vector3.Max(b.size, Vector3.one * 0.05f);
                    }
                }
            }

            return tf.gameObject.AddComponent<MechanicalUiButton>();
        }

        /// <summary>
        /// Completes a part that was only modelled where the original's fixed camera could see it
        /// (e.g. the half gear at the foot of the timer tower). The largest round component is
        /// copied, turned about its own vertical axis by a whole number of teeth, and only the
        /// copied triangles that land in the missing arc are kept, so nothing doubles up or
        /// z-fights. Other pieces in the mesh (the panel brackets) are left alone.
        /// </summary>
        public static bool CompleteRoundPart(MeshFilter mf, float turnDegrees)
        {
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable || mf.sharedMesh.subMeshCount != 1) return false;
            var src = mf.sharedMesh;
            var v = src.vertices;
            var n = src.normals;
            var t4 = src.tangents;
            var uv = src.uv;
            var tris = src.triangles;
            if (v.Length == 0 || tris.Length == 0) return false;

            // Connected pieces, welding vertices that share a position.
            var weld = new Dictionary<Vector3Int, int>();
            var parent = new int[v.Length];
            int Find(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            for (int i = 0; i < v.Length; i++)
            {
                var key = new Vector3Int(Mathf.RoundToInt(v[i].x * 1000f), Mathf.RoundToInt(v[i].y * 1000f), Mathf.RoundToInt(v[i].z * 1000f));
                if (weld.TryGetValue(key, out int w)) parent[i] = w; else { weld[key] = i; parent[i] = i; }
            }
            for (int i = 0; i < tris.Length; i += 3)
            {
                int a = Find(tris[i]);
                for (int k = 1; k < 3; k++) { int b = Find(tris[i + k]); if (b != a) parent[b] = a; }
            }

            // The round part: the piece with the widest footprint (front-to-back span).
            var zMin = new Dictionary<int, float>();
            var zMax = new Dictionary<int, float>();
            foreach (int idx in tris)
            {
                int c = Find(idx);
                float z = v[idx].z;
                zMin[c] = zMin.TryGetValue(c, out float lo) ? Mathf.Min(lo, z) : z;
                zMax[c] = zMax.TryGetValue(c, out float hi) ? Mathf.Max(hi, z) : z;
            }
            int gear = -1; float best = 0f;
            foreach (var kv in zMin)
            {
                float span = zMax[kv.Key] - kv.Value;
                if (span > best) { best = span; gear = kv.Key; }
            }
            if (gear < 0) return false;

            // Its axis (centre in XZ) and the arc it already covers.
            float minZ = float.MaxValue, maxZ = float.MinValue, minX = float.MaxValue, maxX = float.MinValue;
            foreach (int idx in tris)
            {
                if (Find(idx) != gear) continue;
                minZ = Mathf.Min(minZ, v[idx].z); maxZ = Mathf.Max(maxZ, v[idx].z);
                minX = Mathf.Min(minX, v[idx].x); maxX = Mathf.Max(maxX, v[idx].x);
            }
            float radius = (maxZ - minZ) * 0.5f;
            // The cut is on one X side; the other side reaches the full radius. Of the two possible
            // centres, the right one keeps every vertex within the radius.
            float midZ = (maxZ + minZ) * 0.5f;
            float FarthestFrom(float cx)
            {
                float far = 0f;
                foreach (int idx in tris)
                    if (Find(idx) == gear) far = Mathf.Max(far, new Vector2(v[idx].x - cx, v[idx].z - midZ).magnitude);
                return far;
            }
            float cA = maxX - radius, cB = minX + radius;
            var centre = new Vector2(FarthestFrom(cA) <= FarthestFrom(cB) ? cA : cB, midZ);
            // The missing arc is the widest angular gap between its outer vertices (wrap-safe).
            var angles = new List<float>();
            foreach (int idx in tris)
            {
                if (Find(idx) != gear) continue;
                var d = new Vector2(v[idx].x, v[idx].z) - centre;
                if (d.magnitude < radius * 0.5f) continue;
                angles.Add(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            }
            if (angles.Count < 3) return false;
            angles.Sort();
            float gapStart = angles[angles.Count - 1], gapLen = angles[0] + 360f - gapStart;
            for (int i = 1; i < angles.Count; i++)
            {
                float g = angles[i] - angles[i - 1];
                if (g > gapLen) { gapLen = g; gapStart = angles[i - 1]; }
            }
            if (gapLen < 10f) return false;   // already complete

            var q = Quaternion.AngleAxis(-turnDegrees, Vector3.up);   // +turn in atan2(z, x) terms
            var nv = new List<Vector3>(v); var nn = new List<Vector3>(n); var nt = new List<Vector4>(t4); var nuv = new List<Vector2>(uv);
            var ntris = new List<int>(tris);
            Vector3 pivot = new Vector3(centre.x, 0f, centre.y);
            for (int i = 0; i < tris.Length; i += 3)
            {
                if (Find(tris[i]) != gear) continue;
                Vector3 c = Vector3.zero;
                var p = new Vector3[3];
                for (int k = 0; k < 3; k++) { p[k] = q * (v[tris[i + k]] - pivot) + pivot; c += p[k]; }
                c /= 3f;
                var dc = new Vector2(c.x - centre.x, c.z - centre.y);
                float ang = Mathf.Atan2(dc.y, dc.x) * Mathf.Rad2Deg;
                float into = Mathf.Repeat(ang - gapStart, 360f);
                bool inMissingArc = dc.magnitude >= radius * 0.25f && into > 0.5f && into < gapLen - 0.5f;
                if (!inMissingArc) continue;
                for (int k = 0; k < 3; k++)
                {
                    int s0 = tris[i + k];
                    ntris.Add(nv.Count);
                    nv.Add(p[k]);
                    nn.Add(n.Length > s0 ? q * n[s0] : Vector3.up);
                    if (t4.Length > s0) { var tv = q * new Vector3(t4[s0].x, t4[s0].y, t4[s0].z); nt.Add(new Vector4(tv.x, tv.y, tv.z, t4[s0].w)); }
                    if (uv.Length > s0) nuv.Add(uv[s0]);
                }
            }

            var mesh = new Mesh { name = src.name + "_Complete" };
            if (nv.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(nv);
            if (nn.Count == nv.Count) mesh.SetNormals(nn);
            if (nt.Count == nv.Count) mesh.SetTangents(nt);
            if (nuv.Count == nv.Count) mesh.SetUVs(0, nuv);
            mesh.SetTriangles(ntris, 0);
            mesh.RecalculateBounds();
            mf.sharedMesh = mesh;
            return true;
        }

        public static void MakeTransparent(Material mat)
        {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        private Material GetOrCreateUiMaterial(CogsAssetLibrary library, Shader litShader, RuntimeUiSceneNode n)
        {
            string key = $"{n.BaseTexName}|{n.BumpTexName}|{n.ColorR:F2},{n.ColorG:F2},{n.ColorB:F2}|{n.Metallic:F2}|{n.Smoothness:F2}|{n.TexScaleX},{n.TexScaleY},{n.TexOffsetX},{n.TexOffsetY}|{n.SmoothnessChannel}|{n.Surface}|{n.BumpScale:F2}";
            if (_matCache.TryGetValue(key, out var cached))
                return cached;

            var mat = new Material(litShader) { name = $"UiMat_{n.BaseTexName}" };
            Color col = new Color(n.ColorR, n.ColorG, n.ColorB, n.ColorA <= 0.01f ? 1f : n.ColorA);
            mat.color = col;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", n.Metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", n.Smoothness);
            if (n.SmoothnessChannel > 0.5f && mat.HasProperty("_SmoothnessTextureChannel"))
            {
                mat.SetFloat("_SmoothnessTextureChannel", 1f);
                mat.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            }

            if (n.Surface > 0.5f) MakeTransparent(mat);

            // Imported textures are stored upside down relative to the original (see the
            // importer), so the original tiling/offset is mirrored in V: v' = 1 - v.
            // (The UI atlases use tiling y = -1, which comes out as plain 1 here.)
            var tiling = new Vector2(n.TexScaleX, -n.TexScaleY);
            var offset = new Vector2(n.TexOffsetX, 1f - n.TexOffsetY);
            if (Mathf.Abs(n.TexScaleX) < 1e-6f && Mathf.Abs(n.TexScaleY) < 1e-6f) { tiling = Vector2.one; offset = Vector2.zero; }
            mat.mainTextureScale = tiling;
            mat.mainTextureOffset = offset;
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTextureScale("_BaseMap", tiling);
                mat.SetTextureOffset("_BaseMap", offset);
            }

            Texture2D albedo = library.FindTexture(n.BaseTexName);
            if (albedo != null)
            {
                mat.mainTexture = albedo;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            }

            bool sameAsAlbedo = !string.IsNullOrEmpty(n.BumpTexName) &&
                                string.Equals(n.BumpTexName, n.BaseTexName, StringComparison.OrdinalIgnoreCase);
            Texture2D bump = sameAsAlbedo ? null : library.FindTexture(n.BumpTexName);
            if (bump != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", bump);
                // The original's per-material strength: the title letters and frames use 0.1,
                // most metal 0.2-0.7, so full strength made them far too bumpy.
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", n.BumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }

            _matCache[key] = mat;
            return mat;
        }
    }
}
