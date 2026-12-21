using System;
using System.Collections.Generic;
using CogVR.CogsData;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CogVR.VR
{
    /// <summary>Which controller model to show. Auto picks the one that matches the headset.</summary>
    public enum CogVRControllerModel
    {
        Auto,
        Quest2,
        Quest3TouchPlus,
        QuestProTouchPro,
        Quest1,
        Simple,
    }

    /// <summary>
    /// Shows the Meta controller model that matches the headset, reskinned in Cogs materials:
    /// a wooden body, Quest 2's ring included, as if carved from one block (the plain wood of
    /// the original menu panels), copper trigger and grip, a brass thumbstick, and the original
    /// dark button caps with their
    /// A/B/X/Y labels. Meta's own animation controllers move the buttons, triggers and stick.
    ///
    /// The Meta mesh is one piece with one material, so its parts are worked out here: anything
    /// skinned to a button, trigger or stick bone is that part; the rest of the shell is wood.
    /// </summary>
    public sealed class CogVRControllerSkin : MonoBehaviour
    {
        private const int Wood = 0, Iron = 1, Face = 2, Ring = 3, Copper = 4, Cap = 5, Stick = 6, MatCount = 7;

        private static readonly List<CogVRControllerSkin> All = new List<CogVRControllerSkin>();
        private static CogVRControllerModel _override = CogVRControllerModel.Auto;
        private static readonly Dictionary<Mesh, Processed> ProcessedMeshes = new Dictionary<Mesh, Processed>();
        private static Material[] _mats;
        private static bool _texturesApplied;
        private static string _deviceModel;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            All.Clear();
            _override = CogVRControllerModel.Auto;
            ProcessedMeshes.Clear();
            _mats = null;
            _texturesApplied = false;
            _deviceModel = null;
        }

        /// <summary>Forces a model (for testing controllers you don't have). Rebuilds the models in place.</summary>
        public static CogVRControllerModel Override
        {
            get => _override;
            set
            {
                if (_override == value) return;
                _override = value;
                foreach (var s in All.ToArray())
                    if (s != null) s.Build();
            }
        }

        private bool _left;
        private bool _hasBuilt;
        private CogVRControllerModel _built;
        private float _nextCheck;
        private Rig _rig;
        private Animator _animator;
        private InputAction _trigger, _grip, _primary, _secondary, _stick, _stickClick, _menu;

        public static CogVRControllerSkin Attach(Transform root, bool left)
        {
            var s = root.gameObject.AddComponent<CogVRControllerSkin>();
            s._left = left;
            s.CreateActions();
            s.Build();
            return s;
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void OnDestroy()
        {
            foreach (var a in new[] { _trigger, _grip, _primary, _secondary, _stick, _stickClick, _menu })
                a?.Dispose();
        }

        // ---------------------------------------------------------------- building

        private void Build()
        {
            var choice = Resolve();
            if (_hasBuilt && choice == _built) return;
            _hasBuilt = true;
            _built = choice;
            _rig = null;
            _animator = null;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }

            var models = CogVRControllerModels.Load();
            var prefab = models != null ? models.Get(choice, _left) : null;
            if (prefab == null)
            {
                if (choice != CogVRControllerModel.Simple)
                    Debug.Log($"[CogVR] No Meta controller model for {choice}; using the simple controller.");
                CogVRControllerSetup.BuildProceduralModel(transform, _left);
                return;
            }

            var inst = Instantiate(prefab, transform, false);
            inst.name = prefab.name;
            // Meta's models are authored in the legacy (VrApi) controller frame; the XR controller
            // here follows the OpenXR grip pose. Meta's own OVRInput uses this offset between them.
            var gripToModel = Matrix4x4.TRS(new Vector3(0f, -0.03f, -0.04f), new Quaternion(-0.5f, 0f, 0f, 0.86603f), Vector3.one).inverse;
            inst.transform.localPosition = gripToModel.GetColumn(3);
            inst.transform.localRotation = gripToModel.rotation;

            foreach (var col in inst.GetComponentsInChildren<Collider>(true)) Destroy(col);

            // Meta's animation controller for this model, driven by the same parameters its
            // OVRControllerHelper sets. Without one, fall back to moving the bones here.
            var animCtrl = models.GetAnimation(choice, _left);
            _animator = inst.GetComponentInChildren<Animator>(true);
            if (_animator != null && animCtrl != null)
            {
                _animator.runtimeAnimatorController = animCtrl;
                _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            else
            {
                foreach (var anim in inst.GetComponentsInChildren<Animator>(true)) Destroy(anim);
                _animator = null;
            }

            Skin(inst);
            Debug.Log($"[CogVR] Controller model: {prefab.name}" + (_override == CogVRControllerModel.Auto ? $" (device '{DeviceModel()}')" : " (forced)"));
        }

        private void Skin(GameObject inst)
        {
            var mats = Materials();
            SkinnedMeshRenderer main = null;
            int best = -1;
            foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null || !HasBone(smr, "thumbstick")) continue;
                if (smr.sharedMesh.vertexCount > best) { best = smr.sharedMesh.vertexCount; main = smr; }
            }

            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (r == main) continue;
                Mesh m = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                // Battery indicators and other small extras: hide them.
                if (m == null || m.vertexCount < 40) { r.enabled = false; continue; }
                r.sharedMaterial = mats[Wood];
            }

            if (main == null) return;
            Processed p = null;
            try { p = Process(main); }
            catch (Exception e) { Debug.LogWarning("[CogVR] Couldn't reskin the controller model: " + e.Message); }
            if (p == null) { main.sharedMaterial = mats[Wood]; return; }

            var perModel = (Material[])mats.Clone();
            if (p.CapMaterial != null) perModel[Cap] = p.CapMaterial;
            main.sharedMesh = p.Mesh;
            main.sharedMaterials = perModel;
            main.updateWhenOffscreen = true;
            if (_animator == null) _rig = new Rig(main, p);
        }

        private static bool HasBone(SkinnedMeshRenderer smr, string part)
        {
            foreach (var b in smr.bones)
                if (b != null && b.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // ---------------------------------------------------------------- model choice

        private static CogVRControllerModel Resolve()
        {
            return _override != CogVRControllerModel.Auto ? _override : Detect();
        }

        private static CogVRControllerModel Detect()
        {
            foreach (var d in InputSystem.devices)
            {
                string s = (d.layout ?? "") + " " + (d.description.product ?? "") + " " + (d.name ?? "");
                if (Has(s, "TouchPro") || Has(s, "Touch Pro")) return CogVRControllerModel.QuestProTouchPro;
                if (Has(s, "TouchPlus") || Has(s, "Touch Plus")) return CogVRControllerModel.Quest3TouchPlus;
            }

            string model = DeviceModel();
            if (Has(model, "Quest 2")) return CogVRControllerModel.Quest2;
            if (Has(model, "Quest Pro")) return CogVRControllerModel.QuestProTouchPro;
            if (Has(model, "Quest 3")) return CogVRControllerModel.Quest3TouchPlus;
            string trimmed = model.Trim();
            if (trimmed.Equals("Quest", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("Oculus Quest", StringComparison.OrdinalIgnoreCase))
                return CogVRControllerModel.Quest1;
            return CogVRControllerModel.Quest3TouchPlus;
        }

        private static bool Has(string s, string part) => s != null && s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string DeviceModel()
        {
            if (_deviceModel != null) return _deviceModel;
            _deviceModel = "";
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var build = new AndroidJavaClass("android.os.Build"))
                    _deviceModel = build.GetStatic<string>("MODEL") ?? "";
            }
            catch (Exception) { }
#endif
            if (string.IsNullOrEmpty(_deviceModel)) _deviceModel = SystemInfo.deviceModel ?? "";
            return _deviceModel;
        }

        // ---------------------------------------------------------------- per frame

        private void Update()
        {
            // Pro controllers can connect a moment after start: look again for a little while.
            if (_override == CogVRControllerModel.Auto && Time.unscaledTime >= _nextCheck && Time.unscaledTime < 30f)
            {
                _nextCheck = Time.unscaledTime + 2f;
                if (Resolve() != _built) Build();
            }
            ApplyTexturesIfReady();
            Update_Animator();
        }

        private static readonly int ParamButton1 = Animator.StringToHash("Button 1");
        private static readonly int ParamButton2 = Animator.StringToHash("Button 2");
        private static readonly int ParamButton3 = Animator.StringToHash("Button 3");
        private static readonly int ParamJoyX = Animator.StringToHash("Joy X");
        private static readonly int ParamJoyY = Animator.StringToHash("Joy Y");
        private static readonly int ParamTrigger = Animator.StringToHash("Trigger");
        private static readonly int ParamGrip = Animator.StringToHash("Grip");

        private void Update_Animator()
        {
            if (_animator == null || !_animator.isActiveAndEnabled) return;
            Vector2 stick = _stick != null ? _stick.ReadValue<Vector2>() : Vector2.zero;
            _animator.SetFloat(ParamButton1, Read(_primary) > 0.5f ? 1f : 0f);
            _animator.SetFloat(ParamButton2, Read(_secondary) > 0.5f ? 1f : 0f);
            _animator.SetFloat(ParamButton3, Read(_menu) > 0.5f ? 1f : 0f);
            _animator.SetFloat(ParamJoyX, stick.x);
            _animator.SetFloat(ParamJoyY, stick.y);
            _animator.SetFloat(ParamTrigger, Read(_trigger));
            _animator.SetFloat(ParamGrip, Read(_grip));
        }

        private void LateUpdate()
        {
            if (_rig == null || !_rig.Valid) return;
            _rig.Apply(
                Read(_trigger), Read(_grip),
                Read(_primary) > 0.5f, Read(_secondary) > 0.5f, Read(_menu) > 0.5f,
                _stick != null ? _stick.ReadValue<Vector2>() : Vector2.zero,
                Read(_stickClick) > 0.5f);
        }

        private static float Read(InputAction a) => a != null ? a.ReadValue<float>() : 0f;

        private void CreateActions()
        {
            string hand = _left ? "LeftHand" : "RightHand";
            InputAction Act(string control, string type)
            {
                var a = new InputAction($"{hand}Model_{control}", InputActionType.PassThrough, $"<XRController>{{{hand}}}/{control}", expectedControlType: type);
                a.Enable();
                return a;
            }
            _trigger = Act("trigger", "Axis");
            _grip = Act("grip", "Axis");
            _primary = Act("primaryButton", "Button");
            _secondary = Act("secondaryButton", "Button");
            _stick = Act("thumbstick", "Vector2");
            _stickClick = Act("thumbstickClicked", "Button");
            if (_left) _menu = Act("menu", "Button");   // the right Meta button belongs to the system
        }

        // ---------------------------------------------------------------- materials

        private static Material[] Materials()
        {
            if (_mats != null) return _mats;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _mats = new Material[MatCount];
            _mats[Wood] = Mat(lit, "Wood", new Color(0.36f, 0.19f, 0.11f), 0.0f, 0.45f);
            _mats[Iron] = Mat(lit, "Iron", new Color(0.13f, 0.12f, 0.11f), 0.7f, 0.45f);
            _mats[Face] = Mat(lit, "Face", new Color(0.22f, 0.2f, 0.18f), 0.5f, 0.5f);
            _mats[Ring] = Mat(lit, "Ring", new Color(0.72f, 0.58f, 0.34f), 0.85f, 0.7f);
            _mats[Copper] = Mat(lit, "Copper", new Color(0.72f, 0.40f, 0.24f), 0.8f, 0.65f);
            _mats[Cap] = Mat(lit, "Cap", new Color(0.06f, 0.05f, 0.05f), 0.3f, 0.75f);
            _mats[Stick] = Mat(lit, "Stick", new Color(0.85f, 0.7f, 0.4f), 0.9f, 0.8f);
            _texturesApplied = false;
            return _mats;
        }

        private static Material Mat(Shader shader, string name, Color c, float metallic, float smoothness)
        {
            var m = new Material(shader) { name = "CogVR_Controller_" + name };
            m.color = c;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            return m;
        }

        /// <summary>Once the user's Cogs data has loaded, put its textures on the controller materials.</summary>
        private static void ApplyTexturesIfReady()
        {
            if (_texturesApplied || _mats == null) return;
            var lib = CogsAssetLibrary.Instance;
            if (lib == null || !lib.HasImportedAssets) return;
            _texturesApplied = true;
            // The plain wood strip down the left of the menu atlas (above the gold), the wood of the
            // original menu panels; the grain runs along V. The import stores textures upside down,
            // so in the stored copy it is the bottom half.
            var panel = lib.FindTexture("uiEntry");
            if (panel != null)
            {
                SetTex(_mats[Wood], panel, new Color(1.05f, 1.0f, 0.97f));
                SetRect(_mats[Wood], new Rect(8f / 1024f, 8f / 1024f, 252f / 1024f, 514f / 1024f));
            }
            else SetTex(_mats[Wood], lib.FindTexture("gears-wood", "pipes-wood"), new Color(1.1f, 1.05f, 1f));
            SetTex(_mats[Ring], lib.FindTexture("bronze"), new Color(0.86f, 0.74f, 0.52f));
            SetTex(_mats[Stick], lib.FindTexture("bronze"), new Color(0.95f, 0.85f, 0.62f));
            SetTex(_mats[Copper], lib.FindTexture("copper"), new Color(1f, 0.9f, 0.85f));
        }

        private static void SetRect(Material m, Rect r)
        {
            foreach (var prop in new[] { "_BaseMap", "_MainTex" })
            {
                if (!m.HasProperty(prop)) continue;
                m.SetTextureScale(prop, r.size);
                m.SetTextureOffset(prop, r.position);
            }
        }

        private static void SetTex(Material m, Texture2D tex, Color tint)
        {
            if (m == null || tex == null) return;
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            m.color = tint;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
        }

        // ---------------------------------------------------------------- mesh processing

        private sealed class Processed
        {
            public Mesh Mesh;
            public int StickBone = -1, TriggerBone = -1, GripBone = -1, PrimaryBone = -1, SecondaryBone = -1, MenuBone = -1;
            public Vector3 Up, Forward, Right;      // mesh space: face normal, toward the front, toward the right
            public float Unit;                      // spacing of the two face buttons (mesh units)
            public Vector3 TriggerAxis;             // mesh space hinge axis; positive angle pulls the trigger in
            public Vector3 GripPush;                // mesh space travel of the grip button
            public Material CapMaterial;            // the original texture (button labels) on the caps
        }

        private const int RoleBody = 0, RoleStick = 1, RoleTrigger = 2, RoleGrip = 3, RolePrimary = 4, RoleSecondary = 5, RoleMenu = 6;

        private static int RoleOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return RoleBody;
            if (Has(name, "thumbstick")) return RoleStick;
            if (Has(name, "trigger_front")) return RoleTrigger;
            if (Has(name, "trigger_grip")) return RoleGrip;
            if (Has(name, "button_x") || Has(name, "button_a")) return RolePrimary;
            if (Has(name, "button_y") || Has(name, "button_b")) return RoleSecondary;
            if (Has(name, "button_oculus") || Has(name, "button_menu")) return RoleMenu;
            return RoleBody;
        }

        private static Processed Process(SkinnedMeshRenderer smr)
        {
            var src = smr.sharedMesh;
            if (ProcessedMeshes.TryGetValue(src, out var cached)) return cached;
            if (!src.isReadable) { Debug.LogWarning($"[CogVR] Controller mesh {src.name} isn't readable."); return null; }

            var bones = smr.bones;
            var bind = src.bindposes;
            var weights = src.boneWeights;
            var verts = src.vertices;
            var normals = src.normals;
            var srcUv = src.uv;
            var tris = src.triangles;
            if (bind.Length != bones.Length || weights.Length != verts.Length) return null;

            var p = new Processed();
            var roles = new int[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                roles[i] = RoleOf(bones[i] != null ? bones[i].name : null);
                switch (roles[i])
                {
                    case RoleStick: p.StickBone = i; break;
                    case RoleTrigger: p.TriggerBone = i; break;
                    case RoleGrip: p.GripBone = i; break;
                    case RolePrimary: p.PrimaryBone = i; break;
                    case RoleSecondary: p.SecondaryBone = i; break;
                    case RoleMenu: p.MenuBone = i; break;
                }
            }
            if (p.StickBone < 0 || p.PrimaryBone < 0 || p.SecondaryBone < 0) return null;

            Vector3 BonePos(int b) => bind[b].inverse.MultiplyPoint3x4(Vector3.zero);
            var vRole = new int[verts.Length];
            for (int i = 0; i < verts.Length; i++) vRole[i] = roles[weights[i].boneIndex0];

            Vector3 Centroid(int role)
            {
                Vector3 sum = Vector3.zero; int n = 0;
                for (int i = 0; i < verts.Length; i++) if (vRole[i] == role) { sum += verts[i]; n++; }
                return n > 0 ? sum / n : Vector3.zero;
            }

            Vector3 stick = BonePos(p.StickBone), bx = BonePos(p.PrimaryBone), by = BonePos(p.SecondaryBone);
            Vector3 third = p.MenuBone >= 0 ? BonePos(p.MenuBone) : stick;
            Vector3 up = Vector3.Cross(by - bx, third - bx).normalized;
            if (Vector3.Dot(Centroid(RoleStick) - stick, up) < 0f) up = -up;   // the stick cap sits above the face
            float unit = Mathf.Max(1e-5f, Vector3.Distance(bx, by));

            // The bottom of the handle: the body point farthest from the stick.
            Vector3 bottom = stick; float far = -1f;
            for (int i = 0; i < verts.Length; i++)
            {
                if (vRole[i] != RoleBody) continue;
                float d = (verts[i] - stick).sqrMagnitude;
                if (d > far) { far = d; bottom = verts[i]; }
            }
            Vector3 fwd = Vector3.ProjectOnPlane(stick - bottom, up).normalized;
            if (fwd.sqrMagnitude < 0.5f) fwd = Vector3.ProjectOnPlane(Vector3.forward, up).normalized;
            Vector3 right = Vector3.Cross(up, fwd).normalized;
            p.Up = up; p.Forward = fwd; p.Right = right; p.Unit = unit;

            // ---- classify the triangles
            int triCount = tris.Length / 3;
            var cls = new int[triCount];
            var axis = new int[triCount];
            for (int t = 0; t < triCount; t++)
            {
                int a = tris[t * 3], b = tris[t * 3 + 1], c = tris[t * 3 + 2];
                int ra = vRole[a], rb = vRole[b], rc = vRole[c];
                Vector3 pa = verts[a], pb = verts[b], pc = verts[c];
                Vector3 tn = Vector3.Cross(pb - pa, pc - pa);
                tn = tn.sqrMagnitude > 0f ? tn.normalized : up;

                int k;
                if (ra == RoleStick || rb == RoleStick || rc == RoleStick) k = Stick;
                else if (IsAny(RoleTrigger, ra, rb, rc) || IsAny(RoleGrip, ra, rb, rc)) k = Copper;
                else if (IsAny(RolePrimary, ra, rb, rc) || IsAny(RoleSecondary, ra, rb, rc) || IsAny(RoleMenu, ra, rb, rc)) k = Cap;
                else k = Wood;                                                // the shell, Quest 2's ring included
                cls[t] = k;

                if (k == Cap || k == Wood) axis[t] = 3;                       // own mapping (below)
                else
                {
                    float dx = Mathf.Abs(Vector3.Dot(tn, right)), dy = Mathf.Abs(Vector3.Dot(tn, up)), dz = Mathf.Abs(Vector3.Dot(tn, fwd));
                    axis[t] = dx >= dy && dx >= dz ? 0 : (dy >= dz ? 1 : 2);
                }
            }

            // ---- wood: wrapped round the handle, grain along it. U is the angle round the handle's
            // axis folded at the back and front (0..1..0), so there is no seam.
            Vector3 along = (stick - bottom).normalized;
            Vector3 acrossA = Vector3.ProjectOnPlane(right, along).normalized;
            Vector3 acrossB = Vector3.Cross(along, acrossA);
            Vector3 axisPoint = Vector3.zero; int bodyCount = 0;
            float aMin = float.MaxValue, aMax = float.MinValue;
            for (int i = 0; i < verts.Length; i++)
            {
                if (vRole[i] != RoleBody) continue;
                axisPoint += verts[i]; bodyCount++;
                float a = Vector3.Dot(verts[i], along);
                aMin = Mathf.Min(aMin, a); aMax = Mathf.Max(aMax, a);
            }
            if (bodyCount > 0) axisPoint /= bodyCount;
            float aSpan = Mathf.Max(1e-6f, aMax - aMin);
            Vector2 WoodUv(Vector3 v)
            {
                Vector3 d = Vector3.ProjectOnPlane(v - axisPoint, along);
                float ang = Mathf.Abs(Mathf.Atan2(Vector3.Dot(d, acrossB), Vector3.Dot(d, acrossA))) / Mathf.PI;
                return new Vector2(ang, (Vector3.Dot(v, along) - aMin) / aSpan);
            }
            bool hasUv = srcUv != null && srcUv.Length == verts.Length;

            // ---- per-material bounds in the controller frame, so each texture spans its part once
            var min = new Vector3[MatCount];
            var max = new Vector3[MatCount];
            for (int k = 0; k < MatCount; k++) { min[k] = Vector3.one * float.MaxValue; max[k] = Vector3.one * float.MinValue; }
            Vector3 Frame(Vector3 v) => new Vector3(Vector3.Dot(v, right), Vector3.Dot(v, up), Vector3.Dot(v, fwd));
            for (int t = 0; t < triCount; t++)
                for (int j = 0; j < 3; j++)
                {
                    Vector3 f = Frame(verts[tris[t * 3 + j]]);
                    min[cls[t]] = Vector3.Min(min[cls[t]], f);
                    max[cls[t]] = Vector3.Max(max[cls[t]], f);
                }
            var extent = new float[MatCount];
            for (int k = 0; k < MatCount; k++)
            {
                Vector3 e = max[k] - min[k];
                extent[k] = k == Face ? Mathf.Max(e.x, e.z) : Mathf.Max(e.x, Mathf.Max(e.y, e.z));
                if (!(extent[k] > 1e-6f)) extent[k] = 1f;
            }

            // ---- new mesh: vertices split by material and projection axis
            var map = new Dictionary<long, int>();
            var pos = new List<Vector3>(verts.Length * 2);
            var nor = new List<Vector3>(verts.Length * 2);
            var uv = new List<Vector2>(verts.Length * 2);
            var bw = new List<BoneWeight>(verts.Length * 2);
            var sub = new List<int>[MatCount];
            for (int k = 0; k < MatCount; k++) sub[k] = new List<int>();
            bool hasNormals = normals != null && normals.Length == verts.Length;

            for (int t = 0; t < triCount; t++)
            {
                int k = cls[t], ax = axis[t];
                for (int j = 0; j < 3; j++)
                {
                    int vi = tris[t * 3 + j];
                    long key = ((long)vi << 6) | ((long)k << 3) | (long)ax;
                    if (!map.TryGetValue(key, out int ni))
                    {
                        ni = pos.Count;
                        map[key] = ni;
                        pos.Add(verts[vi]);
                        nor.Add(hasNormals ? normals[vi] : up);
                        bw.Add(weights[vi]);
                        if (k == Wood) uv.Add(WoodUv(verts[vi]));
                        else if (k == Cap) uv.Add(hasUv ? srcUv[vi] : Vector2.zero);
                        else
                        {
                            Vector3 f = Frame(verts[vi]) - min[k];
                            float e = extent[k];
                            Vector2 coord = ax == 0 ? new Vector2(f.z, f.y) : ax == 1 ? new Vector2(f.x, f.z) : new Vector2(f.x, f.y);
                            uv.Add(coord / e);
                        }
                    }
                    sub[k].Add(ni);
                }
            }

            var mesh = new Mesh { name = src.name + "_Cogs" };
            if (pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(pos);
            mesh.SetNormals(nor);
            mesh.SetUVs(0, uv);
            mesh.boneWeights = bw.ToArray();
            mesh.bindposes = bind;
            mesh.subMeshCount = MatCount;
            for (int k = 0; k < MatCount; k++) mesh.SetTriangles(sub[k], k, false);
            mesh.RecalculateBounds();
            p.Mesh = mesh;
            p.CapMaterial = CapMaterial(smr.sharedMaterial);

            // ---- how the moving parts move
            if (p.TriggerBone >= 0)
            {
                Vector3 pivot = BonePos(p.TriggerBone);
                Vector3 r = Centroid(RoleTrigger) - pivot;
                Vector3 toward = p.GripBone >= 0 ? BonePos(p.GripBone) - pivot : -fwd;
                Vector3 ax = Vector3.Cross(r, toward);
                p.TriggerAxis = ax.sqrMagnitude > 1e-10f ? ax.normalized : right;
            }
            if (p.GripBone >= 0)
            {
                Vector3 inward = Centroid(RoleBody) - Centroid(RoleGrip);
                inward = Vector3.ProjectOnPlane(inward, up);
                p.GripPush = inward.sqrMagnitude > 1e-10f ? inward.normalized * (0.15f * unit) : Vector3.zero;
            }

            ProcessedMeshes[src] = p;
            return p;
        }

        /// <summary>The button caps keep Meta's own texture, for the letters on them.</summary>
        private static Material CapMaterial(Material original)
        {
            Texture tex = null;
            if (original != null)
            {
                tex = original.mainTexture;
                if (tex == null)
                    foreach (string prop in original.GetTexturePropertyNames())
                    {
                        if (prop.IndexOf("Bump", StringComparison.OrdinalIgnoreCase) >= 0 || prop.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        tex = original.GetTexture(prop);
                        if (tex != null) break;
                    }
            }
            if (tex == null) return null;
            var m = new Material(Materials()[Cap]) { name = "CogVR_Controller_CapLabels" };
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            var c = new Color(1.2f, 1.2f, 1.2f);
            m.color = c;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            return m;
        }

        private static bool IsAny(int role, int a, int b, int c) => a == role || b == role || c == role;

        // ---------------------------------------------------------------- moving parts

        private sealed class Rig
        {
            private readonly Transform _space;
            private readonly Processed _p;
            private readonly Transform[] _bones;
            private readonly Vector3[] _basePos;
            private readonly Quaternion[] _baseRot;

            public bool Valid => _space != null;

            public Rig(SkinnedMeshRenderer smr, Processed p)
            {
                _space = smr.transform;
                _p = p;
                _bones = smr.bones;
                _basePos = new Vector3[_bones.Length];
                _baseRot = new Quaternion[_bones.Length];
                for (int i = 0; i < _bones.Length; i++)
                {
                    if (_bones[i] == null) continue;
                    _basePos[i] = _bones[i].localPosition;
                    _baseRot[i] = _bones[i].localRotation;
                }
            }

            private Transform Reset(int i)
            {
                if (i < 0 || i >= _bones.Length || _bones[i] == null) return null;
                _bones[i].localPosition = _basePos[i];
                _bones[i].localRotation = _baseRot[i];
                return _bones[i];
            }

            private void Press(int i, bool down)
            {
                var b = Reset(i);
                if (b != null && down) b.position += _space.TransformVector(-_p.Up * (0.12f * _p.Unit));
            }

            public void Apply(float trigger, float grip, bool primary, bool secondary, bool menu, Vector2 stick, bool stickDown)
            {
                Press(_p.PrimaryBone, primary);
                Press(_p.SecondaryBone, secondary);
                Press(_p.MenuBone, menu);

                var t = Reset(_p.TriggerBone);
                if (t != null && trigger > 0.001f)
                    t.rotation = Quaternion.AngleAxis(18f * Mathf.Clamp01(trigger), _space.TransformDirection(_p.TriggerAxis)) * t.rotation;

                var g = Reset(_p.GripBone);
                if (g != null && grip > 0.001f)
                    g.position += _space.TransformVector(_p.GripPush * Mathf.Clamp01(grip));

                var s = Reset(_p.StickBone);
                if (s != null)
                {
                    Vector3 up = _space.TransformDirection(_p.Up);
                    Vector3 tilt = Vector3.ClampMagnitude(stick, 1f);
                    if (tilt.sqrMagnitude > 1e-6f)
                    {
                        Vector3 toward = _space.TransformDirection(_p.Right) * tilt.x + _space.TransformDirection(_p.Forward) * tilt.y;
                        Vector3 ax = Vector3.Cross(up, toward);
                        if (ax.sqrMagnitude > 1e-10f)
                            s.rotation = Quaternion.AngleAxis(16f * toward.magnitude, ax.normalized) * s.rotation;
                    }
                    if (stickDown) s.position += _space.TransformVector(-_p.Up * (0.08f * _p.Unit));
                }
            }
        }
    }
}
