using System;
using System.Collections.Generic;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// A movable part of the mechanical menu. It plays CogsUiAnimClips on its transform.
    /// Frames are animated in absolute local coordinates (the clips hold the on-screen pose);
    /// buttons and other "relative" widgets add the clip's offset to their rest pose.
    /// The menu controller ticks every widget once per frame.
    /// </summary>
    public class CogsUiWidget
    {
        public readonly Transform Tf;
        public readonly Vector3 RestPosition;
        public readonly Quaternion RestRotation;
        protected readonly bool Relative;

        private CogsUiAnimClip _clip;
        private float _timeMs;
        private Action _onDone;

        public CogsUiWidget(Transform tf, bool relative)
        {
            Tf = tf;
            Relative = relative;
            if (tf != null)
            {
                RestPosition = tf.localPosition;
                RestRotation = tf.localRotation;
            }
            else
            {
                RestRotation = Quaternion.identity;
            }
        }

        public bool IsValid => Tf != null;
        public bool IsAnimating => _clip != null;
        public bool IsVisible => Tf != null && Tf.gameObject.activeSelf;

        /// <summary>True while a clip with a BLOCKTIME is still inside that time.</summary>
        public bool IsBlocking => _clip != null && _clip.BlockTimeMs > 0f && _timeMs < _clip.BlockTimeMs;

        public void Show() { if (Tf != null && !Tf.gameObject.activeSelf) Tf.gameObject.SetActive(true); }
        public void Hide() { if (Tf != null && Tf.gameObject.activeSelf) Tf.gameObject.SetActive(false); }

        /// <summary>Starts a clip; its first pose applies at once and holds during the delay.</summary>
        public void Play(CogsUiAnimClip clip, float delayMs = 0f, Action onDone = null)
        {
            if (Tf == null) return;
            if (clip == null)
            {
                onDone?.Invoke();
                return;
            }
            _clip = clip;
            _timeMs = -Mathf.Max(0f, delayMs);
            _onDone = onDone;
            Apply(0f);
        }

        public void Stop() { _clip = null; _onDone = null; }

        /// <summary>Back to the rest pose: zero for frames, the scene pose for relative widgets.</summary>
        public void AnimReset()
        {
            Stop();
            if (Tf == null) return;
            Tf.localPosition = Relative ? RestPosition : Vector3.zero;
            Tf.localRotation = Relative ? RestRotation : Quaternion.identity;
        }

        public virtual void Tick(float dtMs)
        {
            if (_clip == null || Tf == null) return;
            _timeMs += dtMs;
            Apply(Mathf.Max(0f, _timeMs));
            if (_timeMs >= _clip.DurationMs)
            {
                var done = _onDone;
                _clip = null;
                _onDone = null;
                done?.Invoke();
            }
        }

        private void Apply(float ms)
        {
            _clip.Evaluate(ms, out Vector3 pos, out Quaternion rot);
            if (Relative)
            {
                Tf.localPosition = RestPosition + pos;
                Tf.localRotation = RestRotation * rot;
            }
            else
            {
                Tf.localPosition = pos;
                Tf.localRotation = rot;
            }
        }
    }

    /// <summary>A panel that slides in with an intro clip and out with an extro clip.</summary>
    public class CogsUiFrame : CogsUiWidget
    {
        public CogsUiAnimClip IntroClip;
        public CogsUiAnimClip ExtroClip;
        public bool HideAfterExtro = true;
        public bool IsIn { get; private set; }

        public CogsUiFrame(Transform tf, CogsUiAnimClip intro, CogsUiAnimClip extro, bool hideAfterExtro = true)
            : base(tf, relative: false)
        {
            IntroClip = intro;
            ExtroClip = extro;
            HideAfterExtro = hideAfterExtro;
        }

        public void Intro(bool force = false, float delayMs = 0f, CogsUiAnimClip clipOverride = null)
        {
            if (!IsValid || (IsIn && !force)) return;
            IsIn = true;
            Show();
            Play(clipOverride ?? IntroClip, delayMs);
        }

        public void Extro(float delayMs = 0f)
        {
            if (!IsValid || !IsIn) return;
            IsIn = false;
            Play(ExtroClip, delayMs, () =>
            {
                if (HideAfterExtro && !IsIn) Hide();
            });
        }

        /// <summary>Hidden and out, with no animation (start-up state).</summary>
        public void HideNow()
        {
            Stop();
            IsIn = false;
            Hide();
        }
    }

    /// <summary>A round push button: a short push/release animation and a click callback.</summary>
    public class CogsUiButton : CogsUiWidget
    {
        public readonly MechanicalUiButton Interactable;
        private readonly CogsUiAnimClip _push;
        private readonly CogsUiAnimClip _release;

        public event Action<Vector3> Clicked;

        public CogsUiButton(Transform tf, MechanicalUiButton interactable, CogsUiAnimClip push, CogsUiAnimClip release)
            : base(tf, relative: true)
        {
            Interactable = interactable;
            _push = push;
            _release = release;
            if (interactable != null)
                interactable.BindAt(OnInteract);
        }

        private void OnInteract(Vector3 worldPoint)
        {
            Clicked?.Invoke(worldPoint);
        }

        public void AnimatePress()
        {
            Play(_push, 0f, () => Play(_release));
        }

        public bool Active
        {
            get => Tf != null && Tf.gameObject.activeSelf;
            set { if (Tf != null) Tf.gameObject.SetActive(value); }
        }
    }

    /// <summary>A dial whose indicator turns about its local Z toward a target angle.</summary>
    public class CogsUiKnob
    {
        public readonly Transform Collider;
        public readonly Transform Indicator;
        public readonly MechanicalUiButton Interactable;
        public bool IsHeld => Interactable != null && Interactable.IsHeld;
        private readonly Quaternion _rest;
        private float _from, _to, _current;
        private float _elapsed, _duration;

        public event Action<Vector3> Clicked;

        public CogsUiKnob(Transform colliderNode, Transform indicator, MechanicalUiButton interactable)
        {
            Collider = colliderNode;
            Indicator = indicator;
            _rest = indicator != null ? indicator.localRotation : Quaternion.identity;
            Interactable = interactable;
            if (interactable != null) interactable.BindAt(p => Clicked?.Invoke(p));
        }

        public float AngleDeg => _current;

        public void SetTarget(float degrees, float durationMs)
        {
            _from = _current;
            _to = degrees;
            _elapsed = 0f;
            _duration = Mathf.Max(0f, durationMs);
            if (_duration <= 0f) SetNow(degrees);
        }

        public void SetNow(float degrees)
        {
            _from = _to = _current = degrees;
            _duration = 0f;
            Apply();
        }

        public void Tick(float dtMs)
        {
            if (_duration <= 0f || Indicator == null) return;
            _elapsed += dtMs;
            float t = Mathf.Clamp01(_elapsed / _duration);
            _current = Mathf.Lerp(_from, _to, t);
            Apply();
            if (t >= 1f) _duration = 0f;
        }

        private void Apply()
        {
            if (Indicator != null)
                Indicator.localRotation = _rest * Quaternion.Euler(0f, 0f, _current);
        }
    }

    /// <summary>
    /// The eight-blade iris in front of the puzzle. Pause() closes it over about a second;
    /// Unpause() opens it and hides it once fully open.
    /// </summary>
    public class CogsUiIris
    {
        private const float PauseTimeMs = 1000f;
        private const float BladeScale = 7.1f;
        private const float OpenSpread = 1.8f;

        private readonly Transform _root;
        private readonly List<Transform> _blades;
        private readonly CogsUiFadeGroup _fade = new CogsUiFadeGroup();
        private readonly CogsUiFadeGroup _rimFade = new CogsUiFadeGroup();
        private float _pauseMs;      // 0 = closed, PauseTimeMs = open
        private bool _paused = true;

        // A thin metal rim round the iris: the blades are only seen inside it (a depth-only
        // annulus outside it hides the rest), so it reads as one round shutter. Opening, the
        // blades slide under the rim and fade, then the rim fades last.
        private Renderer _mask;
        // Rim radius as a fraction of the closed blades' outermost corners: where the shutter
        // still reads as solid all the way round (picked against the closed iris on Quest).
        private const float RimOfFarthest = 0.81f;
        private const float RimTubeFraction = 0.022f;     // tube radius as a fraction of the rim radius
        private static readonly Color RimColour = new Color(0.72f, 0.58f, 0.34f);

        public CogsUiIris(Transform root, List<Transform> blades)
        {
            _root = root;
            _blades = blades ?? new List<Transform>();
            if (root != null)
                foreach (var r in root.GetComponentsInChildren<Renderer>(true)) _fade.Add(r);
            Apply();
            try { BuildRim(); }
            catch (System.Exception ex) { Debug.LogWarning("[CogVR] Iris rim not built: " + ex.Message); }
            Apply();
        }

        /// <summary>
        /// Measures the closed iris (blades as they stand now, closed) in the root's space: the rim
        /// goes at a fixed fraction of the blades' outermost corners; the mask reaches as far as
        /// the blades ever go when open. The blades themselves are left as they are.
        /// </summary>
        private void BuildRim()
        {
            if (_root == null || _blades.Count == 0) return;
            float farthest = 0f, minZ = float.MaxValue;
            Material bladeMat = null;
            foreach (var blade in _blades)
            {
                if (blade == null) continue;
                foreach (var mf in blade.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null || !mesh.isReadable) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (bladeMat == null && mr != null) bladeMat = mr.sharedMaterial;
                    foreach (var v in mesh.vertices)
                    {
                        Vector3 p = _root.InverseTransformPoint(mf.transform.TransformPoint(v));
                        float rad = new Vector2(p.x, p.y).magnitude;
                        if (rad > farthest) farthest = rad;
                        if (p.z < minZ) minZ = p.z;
                    }
                }
            }
            if (farthest <= 0f || bladeMat == null) return;
            float rim = farthest * RimOfFarthest;
            float outer = farthest + BladeScale * OpenSpread + rim * 0.1f;   // as far as they ever slide
            float front = minZ - rim * 0.01f;                    // just in front of the blades (toward the player)
            float tube = rim * RimTubeFraction;

            var rimGo = new GameObject("CogVR_IrisRim");
            rimGo.transform.SetParent(_root, false);
            rimGo.transform.localPosition = new Vector3(0f, 0f, front);
            rimGo.AddComponent<MeshFilter>().sharedMesh = Torus(rim, tube, 128, 12);
            var rimMat = new Material(bladeMat.shader) { name = "CogVR_IrisRim" };
            rimMat.color = RimColour;
            if (rimMat.HasProperty("_BaseColor")) rimMat.SetColor("_BaseColor", RimColour);
            if (rimMat.HasProperty("_Metallic")) rimMat.SetFloat("_Metallic", 0.85f);
            if (rimMat.HasProperty("_Smoothness")) rimMat.SetFloat("_Smoothness", 0.7f);
            var rimR = rimGo.AddComponent<MeshRenderer>();
            rimR.sharedMaterial = rimMat;
            _rimFade.Add(rimR);

            var maskShader = Shader.Find("CogVR/DepthMask");
            if (maskShader == null) return;
            var maskGo = new GameObject("CogVR_IrisMask");
            maskGo.transform.SetParent(_root, false);
            maskGo.transform.localPosition = new Vector3(0f, 0f, front);
            maskGo.AddComponent<MeshFilter>().sharedMesh = Annulus(rim, outer, 128);
            _mask = maskGo.AddComponent<MeshRenderer>();
            _mask.sharedMaterial = new Material(maskShader) { name = "CogVR_IrisMask" };
            _mask.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Mesh Torus(float radius, float tube, int seg, int sides)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var c = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                for (int j = 0; j <= sides; j++)
                {
                    float b = j / (float)sides * Mathf.PI * 2f;
                    var dir = c * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    v.Add(c * radius + dir * tube);
                    n.Add(dir);
                }
            }
            int row = sides + 1;
            for (int i = 0; i < seg; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a = i * row + j, b = a + row;
                    t.Add(a); t.Add(b); t.Add(a + 1);
                    t.Add(b); t.Add(b + 1); t.Add(a + 1);
                }
            var m = new Mesh { name = "CogVR_IrisRim" };
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        private static Mesh Annulus(float inner, float outer, int seg)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var c = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                v.Add(c * inner); v.Add(c * outer);
            }
            for (int i = 0; i < seg; i++)
            {
                int a = i * 2;
                t.Add(a); t.Add(a + 2); t.Add(a + 1);
                t.Add(a + 1); t.Add(a + 2); t.Add(a + 3);
            }
            var m = new Mesh { name = "CogVR_IrisMask" };
            m.SetVertices(v); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        public bool IsPaused => _paused;
        public bool PauseComplete => _paused && _pauseMs <= 0f;
        public bool IsOpen => !_paused && _pauseMs >= PauseTimeMs;

        public void Pause() => _paused = true;
        public void Unpause() => _paused = false;

        public void Tick(float dtMs)
        {
            float before = _pauseMs;
            _pauseMs = Mathf.Clamp(_pauseMs + (_paused ? -dtMs : dtMs), 0f, PauseTimeMs);
            if (!Mathf.Approximately(before, _pauseMs) || (_root != null && _root.gameObject.activeSelf == IsOpen))
                Apply();
        }

        private void Apply()
        {
            bool visible = _pauseMs < PauseTimeMs;
            if (_root != null && _root.gameObject.activeSelf != visible)
                _root.gameObject.SetActive(visible);
            if (!visible) return;

            float f = _pauseMs / PauseTimeMs;
            // The blades slide under the rim and fade over the middle of the opening; the rim
            // stays until the end and fades last (and the other way round when closing).
            float bladeAlpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 0.8f, f));
            _fade.SetAlpha(bladeAlpha);
            _rimFade.SetAlpha(1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 1f, f)));
            // The mask only while blades show: it must never cut into the puzzle once open.
            if (_mask != null) _mask.enabled = bladeAlpha > 0.01f;
            int n = _blades.Count;
            for (int i = 0; i < n; i++)
            {
                var blade = _blades[i];
                if (blade == null) continue;
                float theta = (i - 2.5f) / 8f * Mathf.PI * 2f;
                float r = f * BladeScale * OpenSpread;
                blade.localPosition = new Vector3(r * Mathf.Cos(theta), r * Mathf.Sin(theta), 0f);
                blade.localRotation = Quaternion.AngleAxis(i / 8f * 360f, Vector3.forward);
                blade.localScale = new Vector3(BladeScale, BladeScale, 1f);
            }
        }
    }

    /// <summary>
    /// A mechanical number counter: a row of rolling digit drums. Each drum is the original
    /// counter digit mesh with the "counter" strip texture, scrolled to show its digit, so
    /// numbers roll over as they change. Timers show m:ss (the tens-of-seconds drum counts to 6).
    /// </summary>
    public class CogsUiCounter
    {
        private const float DigitWidth = 0.24f;
        private const float GapWidth = 0.08f;
        private const float RapidVelocity = 10f;   // digits per second

        private readonly bool _timer;
        private readonly bool _rapid;
        private readonly float[] _digits;
        private readonly Material[] _mats;
        private float _position;
        private int _value;

        public int Value
        {
            get => _value;
            set => _value = value;   // rapid counters spin to it; others roll up to it
        }

        public bool IsValid => _mats.Length > 0;

        public CogsUiCounter(Transform node, int numDigits, bool timer, bool rapid, Mesh digitMesh, Material template, Vector3 meshScale)
        {
            _timer = timer;
            _rapid = rapid;
            _digits = new float[numDigits];
            if (node == null || digitMesh == null || template == null)
            {
                _mats = Array.Empty<Material>();
                return;
            }
            _mats = new Material[numDigits];
            for (int i = 0; i < numDigits; i++)
            {
                var digit = new GameObject($"CogVR_Digit{i}");
                digit.transform.SetParent(node, false);
                float gap = timer && i < 2 ? GapWidth : 0f;
                digit.transform.localPosition = new Vector3((numDigits - i - 1) * DigitWidth + gap, 0f, 0f);
                var drum = new GameObject("default");
                drum.transform.SetParent(digit.transform, false);
                drum.transform.localScale = meshScale;
                drum.AddComponent<MeshFilter>().sharedMesh = digitMesh;
                var mr = drum.AddComponent<MeshRenderer>();
                _mats[i] = new Material(template);
                mr.sharedMaterial = _mats[i];
            }
            Apply();
        }

        /// <summary>Shows a number at once (-1 = blank).</summary>
        public void Set(int value)
        {
            _value = value;
            _position = value;
            if (_rapid) FillDigits(value);
            Apply();
        }

        /// <summary>Drives the drums directly from a continuous value (a running clock).</summary>
        public void SetPosition(float position)
        {
            _position = Mathf.Max(0f, position);
            _value = Mathf.FloorToInt(_position);
            Apply();
        }

        /// <summary>Starts the drums a little below the value so they roll up to it.</summary>
        public void Rollback(float diff)
        {
            _position = Mathf.Max(0f, _value - diff);
        }

        public void Tick(float dtMs)
        {
            if (_mats.Length == 0) return;
            float dt = dtMs / 1000f;
            if (_rapid)
            {
                int v = Mathf.Max(0, _value);
                bool moving = false;
                for (int i = 0; i < _digits.Length; i++)
                {
                    int radix = _timer && i == 1 ? 6 : 10;
                    int want = v % radix;
                    v /= radix;
                    if (Mathf.Approximately(_digits[i], want)) continue;
                    float next = (_digits[i] + RapidVelocity * dt) % radix;
                    bool passed = (_digits[i] < want && next > want) || (_digits[i] > want && next > want && next < _digits[i]);
                    _digits[i] = passed ? want : next;
                    moving |= !passed;
                }
                if (!moving) _position = _value;
                ApplyMaterials();
                return;
            }

            if (_value >= 0 && _position < _value)
            {
                float speed = 5f + Mathf.Max(0f, _value - _position - 3f);
                _position = Mathf.Min(_value, _position + speed * dt);
                Apply();
            }
        }

        private void FillDigits(int value)
        {
            int v = Mathf.Max(0, value);
            for (int i = 0; i < _digits.Length; i++)
            {
                int radix = _timer && i == 1 ? 6 : 10;
                _digits[i] = v % radix;
                v /= radix;
            }
        }

        private void Apply()
        {
            if (_rapid || _mats.Length == 0) { ApplyMaterials(); return; }

            // Lower drums roll smoothly; each higher drum turns over as the one below passes 9.
            float pos = _position;
            int n = _digits.Length;
            _digits[0] = pos % 10f;
            int j = 1;
            int place = 10;
            if (_timer)
            {
                if (n > 1)
                {
                    _digits[1] = (int)pos / 10 % 6;
                    if (_digits[0] >= 9f) _digits[1] += _digits[0] - 9f;
                }
                if (n > 2)
                {
                    _digits[2] = (int)pos / 60 % 10;
                    if (_digits[1] >= 5f) _digits[2] += _digits[1] - 5f;
                }
                place = 600;
                j = 3;
            }
            for (; j < n; j++)
            {
                _digits[j] = (int)pos / place % 10;
                if (_digits[j - 1] >= 9f) _digits[j] += _digits[j - 1] - 9f;
                place *= 10;
            }
            ApplyMaterials();
        }

        private void ApplyMaterials()
        {
            for (int i = 0; i < _mats.Length; i++)
            {
                var m = _mats[i];
                // Original mapping: scale (0.3, -0.2), offset y = -(digit - 0.5) / 10 (blank = -0.85).
                // The imported strip is stored upside down, so mirror V: scale y +0.2, offset 1 - y.
                Vector2 scale = new Vector2(0.3f, 0.2f);
                Vector2 offset;
                if (_value < 0) offset = new Vector2(0.1f, 1.85f);                               // blank face
                else if (_timer && i == 1) offset = new Vector2(0.1f, 1f + (_digits[i] - 0.5f) / 10f);  // 0-5 strip
                else offset = new Vector2(0.6f, 1f + (_digits[i] - 0.5f) / 10f);                 // 0-9 strip
                m.mainTextureScale = scale;
                m.mainTextureOffset = offset;
                if (m.HasProperty("_BaseMap"))
                {
                    m.SetTextureScale("_BaseMap", scale);
                    m.SetTextureOffset("_BaseMap", offset);
                }
            }
        }
    }

    /// <summary>
    /// A set of renderers and labels that can be faded together. While partly transparent,
    /// each renderer uses a transparent copy of its materials (made once, reused); at full
    /// opacity the original materials go back. Colour property blocks (award cogs) and
    /// TextMeshPro labels fade through their alpha.
    /// </summary>
    public class CogsUiFadeGroup
    {
        private sealed class Target
        {
            public Renderer Renderer;
            public TMPro.TMP_Text Text;
            public Material[] Original;
            public Material[] Faded;
            public float[] BaseAlpha;
            public string[] ColorProp;
        }

        private readonly List<Target> _targets = new List<Target>();
        private static MaterialPropertyBlock _block;
        private float _applied = 1f;

        public void Add(Renderer r)
        {
            if (r == null) return;
            var t = new Target { Renderer = r, Text = r.GetComponent<TMPro.TMP_Text>() };
            if (t.Text == null) t.Original = r.sharedMaterials;
            _targets.Add(t);
        }

        /// <summary>Destroys the faded material copies (for groups made for one-off fades).</summary>
        public void Dispose()
        {
            foreach (var t in _targets)
            {
                if (t.Faded == null) continue;
                // Put the originals back first, in case the part outlives the fade.
                if (t.Renderer != null && t.Original != null) t.Renderer.sharedMaterials = t.Original;
                foreach (var m in t.Faded) if (m != null) UnityEngine.Object.Destroy(m);
                t.Faded = null;
            }
            _targets.Clear();
            _applied = 1f;
        }

        public void SetAlpha(float a)
        {
            if (Mathf.Abs(a - _applied) < 0.01f && !(a >= 0.999f && _applied < 0.999f)) return;
            _applied = a;
            foreach (var t in _targets) Apply(t, a);
        }

        private static void Apply(Target t, float a)
        {
            if (t.Renderer == null) return;
            if (t.Text != null)
            {
                t.Text.alpha = a;
                return;
            }

            // Parts coloured through a property block (award cogs) carry their own alpha there.
            if (t.Renderer.HasPropertyBlock())
            {
                if (_block == null) _block = new MaterialPropertyBlock();
                t.Renderer.GetPropertyBlock(_block);
                foreach (string prop in new[] { "_BaseColor", "_Color" })
                {
                    if (!_block.HasColor(prop)) continue;
                    Color c = _block.GetColor(prop);
                    c.a = a;
                    _block.SetColor(prop, c);
                }
                t.Renderer.SetPropertyBlock(_block);
            }

            if (a >= 0.999f)
            {
                if (t.Faded != null && t.Renderer.sharedMaterial == t.Faded[0]) t.Renderer.sharedMaterials = t.Original;
                return;
            }
            // Starting a fade: if the part's materials were changed meanwhile (e.g. the challenge
            // button losing its padlock), fade from what it shows now.
            bool fading = t.Faded != null && t.Faded.Length > 0 && t.Renderer.sharedMaterial == t.Faded[0];
            if (!fading)
            {
                var current = t.Renderer.sharedMaterials;
                if (t.Original == null || !SameMaterials(current, t.Original))
                {
                    t.Original = current;
                    t.Faded = null;
                }
            }
            if (t.Faded == null) MakeFaded(t);
            for (int i = 0; i < t.Faded.Length; i++)
            {
                var m = t.Faded[i];
                if (m == null || t.ColorProp[i] == null) continue;
                Color c = m.GetColor(t.ColorProp[i]);
                c.a = t.BaseAlpha[i] * a;
                m.SetColor(t.ColorProp[i], c);
            }
            t.Renderer.sharedMaterials = t.Faded;
        }

        private static bool SameMaterials(Material[] a, Material[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>
        /// A part that is normally opaque still writes depth while fading, so the pieces behind
        /// and inside a panel don't show through it, and it draws just before the transparent
        /// queue so the panel's text (TextMeshPro, transparent queue) always lands on top of it.
        /// </summary>
        private static void KeepSolidWhileFading(Material m)
        {
            m.SetFloat("_ZWrite", 1f);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 10;
            // A solid part's texture alpha isn't transparency (the UI atlases keep other data
            // there), so the fade must come from the colour alone: otherwise a part at 97% shows
            // mostly see-through and snaps solid at the end of its swing.
            if (m.HasProperty("_IgnoreTexAlpha"))
                m.SetFloat("_IgnoreTexAlpha", 1f);                              // CogVR/Unlit
            else if (m.HasProperty("_BaseMap"))
            {
                // URP Lit multiplies the texture alpha in, and the shader option to skip it is a
                // keyword a Quest build may not include. Give the fading copy the same picture with
                // its alpha filled in instead.
                var tex = m.GetTexture("_BaseMap");
                var solid = OpaqueCopy(tex);
                if (solid != null)
                {
                    m.SetTexture("_BaseMap", solid);
                    if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", solid);
                }
            }
        }

        private static readonly Dictionary<Texture, RenderTexture> _opaqueCopies = new Dictionary<Texture, RenderTexture>();
        private static Material _opaqueBlit;

        // Static caches outlive a Play session when the Editor skips the domain reload.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOpaqueCopies()
        {
            foreach (var rt in _opaqueCopies.Values) if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
            _opaqueCopies.Clear();
            _opaqueBlit = null;
        }

        /// <summary>The texture with alpha 1 everywhere (made once per texture, on the GPU).</summary>
        private static Texture OpaqueCopy(Texture src)
        {
            if (src == null) return null;
            if (_opaqueCopies.TryGetValue(src, out var rt) && rt != null && rt.IsCreated()) return rt;
            if (_opaqueBlit == null)
            {
                var shader = Shader.Find("CogVR/Unlit");
                if (shader == null) return null;
                _opaqueBlit = new Material(shader) { name = "CogVR_OpaqueBlit" };
                _opaqueBlit.SetFloat("_IgnoreTexAlpha", 1f);
                _opaqueBlit.color = Color.white;
            }
            var desc = new RenderTextureDescriptor(src.width, src.height, RenderTextureFormat.ARGB32, 0)
            {
                sRGB = true,
                useMipMap = true,
                autoGenerateMips = true,
                msaaSamples = 1,
            };
            rt = new RenderTexture(desc)
            {
                name = src.name + "_Opaque",
                wrapMode = src.wrapMode,
                filterMode = src.filterMode,
                anisoLevel = src.anisoLevel,
            };
            rt.Create();
            Graphics.Blit(src, rt, _opaqueBlit);
            _opaqueCopies[src] = rt;
            return rt;
        }

        private static void MakeFaded(Target t)
        {
            int n = t.Original.Length;
            t.Faded = new Material[n];
            t.BaseAlpha = new float[n];
            t.ColorProp = new string[n];
            for (int i = 0; i < n; i++)
            {
                var src = t.Original[i];
                if (src == null) continue;
                var m = new Material(src) { name = src.name + "_Fade" };
                string prop = m.HasProperty("_BaseColor") ? "_BaseColor" : (m.HasProperty("_Color") ? "_Color" : null);
                t.ColorProp[i] = prop;
                t.BaseAlpha[i] = prop != null ? m.GetColor(prop).a : 1f;
                if (m.shader != null && m.shader.name == "CogVR/Unlit")
                {
                    if (m.GetFloat("_DstBlend") == 0f)   // opaque copy: blend by alpha while fading
                    {
                        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                        KeepSolidWhileFading(m);
                    }
                }
                else if (m.HasProperty("_Surface"))
                {
                    bool wasOpaque = m.GetFloat("_Surface") < 0.5f;
                    CogsMechanicalUiRig.MakeTransparent(m);
                    if (wasOpaque) KeepSolidWhileFading(m);
                }
                t.Faded[i] = m;
            }
        }
    }

    /// <summary>
    /// Fades a sliding panel in and out with distance: fully visible at its resting place and
    /// transparent once it has travelled most of the way to where its intro starts (off stage).
    /// Nested panels multiply their parent's fade.
    /// </summary>
    public class CogsUiFader
    {
        public readonly CogsUiFrame Frame;
        public CogsUiFader Parent;
        public float Alpha { get; private set; } = 1f;

        private readonly Vector3 _rest;
        private readonly float _travel;
        private readonly CogsUiFadeGroup _group = new CogsUiFadeGroup();

        public bool Enabled => _travel > 0.5f;

        public CogsUiFader(CogsUiFrame frame)
        {
            Frame = frame;
            var clip = frame.IntroClip;
            if (clip == null || frame.Tf == null) return;
            clip.Evaluate(0f, out Vector3 start, out _);
            clip.Evaluate(clip.DurationMs, out _rest, out _);
            _travel = Vector3.Distance(start, _rest);
        }

        /// <summary>Takes the renderers and labels that belong to this panel (not to a nested panel).</summary>
        public void Collect(HashSet<Transform> otherFrames)
        {
            if (Frame.Tf == null) return;
            foreach (var r in Frame.Tf.GetComponentsInChildren<Renderer>(true))
                if (NearestFrame(r.transform, otherFrames) == Frame.Tf) _group.Add(r);
        }

        private Transform NearestFrame(Transform t, HashSet<Transform> frames)
        {
            for (var p = t; p != null; p = p.parent)
                if (p == Frame.Tf || frames.Contains(p)) return p;
            return null;
        }

        public void Tick()
        {
            float own = 1f;
            if (Enabled && (Frame.Tf == null || !Frame.Tf.gameObject.activeInHierarchy))
            {
                // Hidden panels wait fully faded, so they appear transparent and come in solid.
                own = 0f;
            }
            else if (Enabled)
            {
                float d = Vector3.Distance(Frame.Tf.localPosition, _rest) / _travel;
                own = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.8f, d));
            }
            Alpha = own * (Parent != null ? Parent.Alpha : 1f);
            _group.SetAlpha(Alpha);
        }
    }
}
