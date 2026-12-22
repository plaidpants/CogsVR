using TMPro;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// What the player sees while the game imports and loads their Cogs data: a title, the
    /// current step and a progress bar, floating in front of them (it follows the head lazily, so
    /// it is never lost behind them). Unlit, so it reads on the dark stage before any light is
    /// on the menus. On failure it shows the reason instead of the bar.
    /// </summary>
    public class CogVRLoadingPanel : MonoBehaviour
    {
        private const float Distance = 1.6f;       // metres in front of the eyes
        private const float BarWidth = 0.9f;
        private const float BarHeight = 0.03f;
        private const float FollowRate = 2.5f;     // how quickly it catches up with the head

        // Rough sizes of a first import (from the original data), for a steady bar while the
        // background import only reports counts.
        private const float ExpectedTextures = 95f, ExpectedMeshes = 124f, ExpectedAudio = 60f;

        private TextMeshPro _title, _status, _percent;
        private Transform _fill, _back;
        private float _progress, _shown;
        private bool _importing;   // a first-time import ran (the load then fills the rest)
        private bool _failed;

        private float _distance = Distance;

        public static CogVRLoadingPanel Create() => Create(Distance);

        /// <summary>A panel this far in front of the eyes (scaled so it looks the same size).</summary>
        public static CogVRLoadingPanel Create(float distance)
        {
            var go = new GameObject("CogVR_LoadingPanel");
            var panel = go.AddComponent<CogVRLoadingPanel>();
            panel._distance = Mathf.Max(0.3f, distance);
            go.transform.localScale = Vector3.one * (panel._distance / Distance);
            panel.Build();
            panel.PlaceInFront(snap: true);
            return panel;
        }

        private void Build()
        {
            _title = Text("Title", "Cogs VR", 1.4f, new Vector3(0f, 0.16f, 0f), new Color(0.95f, 0.78f, 0.42f));
            _title.fontStyle = FontStyles.Bold;
            _status = Text("Status", "Checking Cogs game files...", 0.5f, new Vector3(0f, 0.04f, 0f), new Color(0.88f, 0.85f, 0.8f));
            _percent = Text("Percent", string.Empty, 0.4f, new Vector3(0f, -0.1f, 0f), new Color(0.7f, 0.66f, 0.6f));

            _back = Quad("BarBack", new Color(0.16f, 0.13f, 0.1f), new Vector3(0f, -0.04f, 0.002f), new Vector2(BarWidth + 0.012f, BarHeight + 0.012f));
            _fill = Quad("BarFill", new Color(0.95f, 0.72f, 0.3f), new Vector3(0f, -0.04f, 0f), new Vector2(BarWidth, BarHeight));
            SetFill(0f);
        }

        private TextMeshPro Text(string name, string text, float size, Vector3 pos, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.rectTransform.sizeDelta = new Vector2(1.4f, 0.3f);
            tmp.fontSize = size;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = true;
            tmp.color = color.linear;   // vertex colours are taken as linear in this project
            tmp.text = text;
            return tmp;
        }

        private Transform Quad(string name, Color color, Vector3 pos, Vector2 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var shader = Shader.Find("CogVR/Unlit");
            if (shader != null)
            {
                var mat = new Material(shader) { color = color };
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                _mats.Add(mat);
            }
            return go.transform;
        }

        private void SetFill(float p)
        {
            p = Mathf.Clamp01(p);
            _fill.localScale = new Vector3(Mathf.Max(0.0001f, BarWidth * p), BarHeight, 1f);
            _fill.localPosition = new Vector3(-BarWidth * 0.5f + BarWidth * p * 0.5f, _fill.localPosition.y, 0f);
            _fill.gameObject.SetActive(p > 0.001f);
            _percent.text = _failed ? string.Empty : $"{Mathf.RoundToInt(p * 100f)}%";
        }

        /// <summary>Takes a status line from the importer/loader and moves the bar on.</summary>
        public void Report(string status)
        {
            if (_failed || string.IsNullOrEmpty(status)) return;
            _status.text = status;
            float p = Estimate(status);
            if (p > _progress) _progress = p;   // never runs backwards
        }

        /// <summary>Shows why loading stopped (e.g. no Cogs data found), in place of the bar.</summary>
        /// <summary>Status with an explicit progress (0..1), e.g. while a new puzzle is made.</summary>
        public void Report(string status, float progress)
        {
            if (_failed) return;
            if (!string.IsNullOrEmpty(status)) _status.text = status;
            if (progress > _progress) _progress = Mathf.Clamp01(progress);
        }

        public void SetTitle(string title)
        {
            if (_title != null && !string.IsNullOrEmpty(title)) _title.text = title;
        }

        public void ShowError(string message)
        {
            _failed = true;
            _title.text = "Cogs VR Setup";
            _status.text = message;
            _status.color = new Color(1f, 0.6f, 0.45f).linear;
            _back.gameObject.SetActive(false);
            _fill.gameObject.SetActive(false);
            _percent.text = string.Empty;
        }

        private readonly System.Collections.Generic.List<Material> _mats = new System.Collections.Generic.List<Material>();

        private void OnDestroy()
        {
            foreach (var m in _mats) if (m != null) Destroy(m);
        }

        public void Finish()
        {
            if (this != null) Destroy(gameObject);
        }

        private float Estimate(string s)
        {
            // First-time import (background thread): the first ~60% of the bar.
            if (s.StartsWith("Importing Cogs puzzles")) { _importing = true; return 0.03f; }
            if (s.StartsWith("Opening ")) { _importing = true; return 0.05f; }
            if (s.StartsWith("Importing textures")) { _importing = true; return 0.05f + 0.25f * Fraction(s, ExpectedTextures); }
            if (s.StartsWith("Importing 3D meshes")) { _importing = true; return 0.30f + 0.15f * Fraction(s, ExpectedMeshes); }
            if (s.StartsWith("Importing audio")) { _importing = true; return 0.45f + 0.10f * Fraction(s, ExpectedAudio); }
            if (s.StartsWith("Extracting level catalog")) { _importing = true; return 0.56f; }
            if (s.StartsWith("Building prefab catalog")) { _importing = true; return 0.58f; }
            if (s.StartsWith("Extracting mechanical UI")) { _importing = true; return 0.60f; }

            // Loading the cache: the whole bar, or the rest of it after an import.
            float l0 = _importing ? 0.62f : 0.02f, span = 1f - l0;
            if (s.StartsWith("Loading textures")) return l0 + span * 0.45f * Fraction(s, 1f);
            if (s.StartsWith("Loading 3D meshes")) return l0 + span * (0.45f + 0.20f * Fraction(s, 1f));
            if (s.StartsWith("Loading prefab materials")) return l0 + span * 0.67f;
            if (s.StartsWith("Loading mechanical UI")) return l0 + span * 0.72f;
            if (s.StartsWith("Loading audio")) return l0 + span * (0.75f + 0.20f * Fraction(s, 1f));
            if (s.StartsWith("Loading level catalog")) return l0 + span * 0.97f;
            return _progress;
        }

        /// <summary>"(12/95)" gives 12/95; "(12)" gives 12/expected.</summary>
        private static float Fraction(string s, float expected)
        {
            int open = s.LastIndexOf('('), close = s.LastIndexOf(')');
            if (open < 0 || close <= open) return 0f;
            string inner = s.Substring(open + 1, close - open - 1);
            int slash = inner.IndexOf('/');
            if (slash > 0)
            {
                if (float.TryParse(inner.Substring(0, slash), out float a) && float.TryParse(inner.Substring(slash + 1), out float b) && b > 0f)
                    return Mathf.Clamp01(a / b);
                return 0f;
            }
            return float.TryParse(inner, out float n) && expected > 0f ? Mathf.Clamp01(n / expected) : 0f;
        }

        private void Update()
        {
            _shown = Mathf.MoveTowards(_shown, _progress, Time.unscaledDeltaTime * 0.8f);
            if (!_failed) SetFill(_shown);
            PlaceInFront(snap: false);
        }

        private void PlaceInFront(bool snap)
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 targetPos = eye + fwd * _distance;
            var targetRot = Quaternion.LookRotation(fwd, Vector3.up);
            float k = snap ? 1f : 1f - Mathf.Exp(-FollowRate * Time.unscaledDeltaTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, targetPos, k), Quaternion.Slerp(transform.rotation, targetRot, k));
        }
    }
}
