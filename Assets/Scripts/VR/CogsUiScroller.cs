using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// The puzzle-select scroll: level names and award symbols drawn into a render texture
    /// shown on the scroll sheet, with the parchment background scrolling underneath.
    /// Lines are 48 texels apart on a 512-texel-wide sheet, like the original; the knobs
    /// scroll (hold to keep going), the slider jumps, and clicking a line selects it.
    /// </summary>
    public class CogsUiScroller
    {
        /// <summary>Releases the render texture, materials, meshes and the off-stage studio.</summary>
        public void Dispose()
        {
            if (_rt != null) { _rt.Release(); UnityEngine.Object.Destroy(_rt); }
            foreach (var m in new[] { _quadMat, _highlightMat, _symbolMat }) if (m != null) UnityEngine.Object.Destroy(m);
            if (_highlightMesh != null) UnityEngine.Object.Destroy(_highlightMesh);
            if (_symbolMesh != null) UnityEngine.Object.Destroy(_symbolMesh);
            if (_curvedMesh != null) UnityEngine.Object.Destroy(_curvedMesh);
            if (_studio != null) UnityEngine.Object.Destroy(_studio.gameObject);
        }

        private const int TexWidth = 512;
        private const int LineHeight = 48;
        private const int FirstLine = 40;       // top padding before line 0
        private const int EndPadding = 75;
        private const int LeftX = 25;
        private const int TitleWidth = 350;
        private const int SymbolsX = 380;
        private const float MaxSpeed = 1.5f;    // visible heights per second
        private const float Accel = 0.002f;     // per ms
        private const float Decel = 0.004f;     // per ms
        private static readonly RectInt HighlightRect = new RectInt(0, 959, 512, 64); // in font18black

        public event Action<int> LineClicked;

        private readonly int _texHeight;
        private readonly RenderTexture _rt;
        private readonly Transform _quad;
        private readonly Material _quadMat;
        private readonly Material _highlightMat;
        private readonly Material _symbolMat;
        private readonly Texture2D _symbolTex;
        private readonly RectInt[] _symbolRects;
        private readonly List<TextMeshPro> _rows = new List<TextMeshPro>();
        private readonly Mesh _highlightMesh = new Mesh();
        private readonly Mesh _symbolMesh = new Mesh();

        // The list drawn on the original's curved text sheet (it rolls round the scroll's ends),
        // rather than on the flat stand-in quad. Clicks map through the sheet's profile.
        private readonly Mesh _curvedMesh;
        private readonly Transform _sheetTf;
        private readonly float[] _profileY, _profileV;   // sheet-local y -> texture v (0 top .. 1 bottom)

        // An off-stage "studio" far below the scene: the list is laid out there in texel units
        // and photographed into the render texture by its own camera, so the text renders
        // exactly as it would on screen (sharp SDF edges, nothing global touched).
        private static readonly Vector3 StudioOrigin = new Vector3(0f, -5000f, 0f);
        private readonly Transform _studio;
        private readonly Camera _studioCam;
        private readonly GameObject _highlightGo;
        private readonly Material _background;
        private readonly Vector2 _backgroundOffset;
        private readonly Transform _sliderIndicator;
        private readonly Vector3 _sliderTop, _sliderBottom;
        private readonly CogsUiKnob _knobUp, _knobDown;

        private string[] _titles = Array.Empty<string>();
        private string[] _symbols = Array.Empty<string>();
        private int _selected = -1;
        private float _scroll;           // in visible heights, like the original
        private float _velocity;         // visible heights per second
        private float? _target;          // smooth jump target
        private int _holdDir;            // -1 up, +1 down, 0 none
        private bool _dirty = true;
        private readonly Color _inkNormal, _inkSelected;

        public int Selected => _selected;
        public bool IsValid => _rt != null;

        public CogsUiScroller(Transform frame, Transform rigRoot, float rigScale, Transform textSheet, Renderer background,
            Transform sliderIndicator, CogsUiKnob knobUp, CogsUiKnob knobDown,
            Texture2D font18, Texture2D symbolTex, string symbolMetrics, Color inkNormal, Color inkSelected)
        {
            _inkNormal = inkNormal;
            _inkSelected = inkSelected;
            _knobUp = knobUp;
            _knobDown = knobDown;

            // Size the sheet from the original text sheet's bounds (square texels, 512 wide).
            var renderers = textSheet != null ? textSheet.GetComponentsInChildren<Renderer>(true) : Array.Empty<Renderer>();
            if (renderers.Length == 0 && background != null) renderers = new[] { background };
            if (renderers.Length == 0) return;
            Bounds wb = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) wb.Encapsulate(renderers[i].bounds);
            foreach (var r in renderers) if (r != background) r.enabled = false;   // its texture was a runtime render target

            // The original text sheet: a strip that runs flat down the scroll and curls back over
            // both rollers, its V running evenly along it from top (0) to bottom (1).
            MeshRenderer sheetR = null;
            foreach (var r in renderers)
                if (r != background && r is MeshRenderer mr && r.GetComponent<MeshFilter>()?.sharedMesh != null) { sheetR = mr; break; }
            Mesh sheetMesh = sheetR != null ? sheetR.GetComponent<MeshFilter>().sharedMesh : null;
            float arc = 0f, width = 0f;
            if (sheetMesh != null && sheetMesh.isReadable && sheetMesh.vertexCount >= 4 && sheetMesh.uv != null && sheetMesh.uv.Length == sheetMesh.vertexCount)
            {
                var verts = sheetMesh.vertices;
                var uvs = sheetMesh.uv;
                Vector3 sc = sheetR.transform.lossyScale;
                Vector3 Scaled(Vector3 v) => new Vector3(v.x * sc.x, v.y * sc.y, v.z * sc.z);
                var left = new List<int>();
                for (int i = 0; i < verts.Length; i++) if (uvs[i].x < 0.5f) left.Add(i);
                left.Sort((a, b) => uvs[a].y.CompareTo(uvs[b].y));
                for (int i = 1; i < left.Count; i++) arc += (Scaled(verts[left[i]]) - Scaled(verts[left[i - 1]])).magnitude;
                float vSpan = left.Count > 1 ? uvs[left[left.Count - 1]].y - uvs[left[0]].y : 0f;
                width = Mathf.Abs(sheetMesh.bounds.size.x * sc.x);
                if (left.Count >= 2 && vSpan > 0.5f && arc > 1e-5f && width > 1e-5f)
                {
                    arc /= vSpan;   // per whole texture
                    _profileY = new float[left.Count];
                    _profileV = new float[left.Count];
                    for (int i = 0; i < left.Count; i++) { _profileY[i] = verts[left[i]].y; _profileV[i] = uvs[left[i]].y; }

                    // Our render target has its top row at v = 1; the sheet's top is v = 0.
                    _curvedMesh = UnityEngine.Object.Instantiate(sheetMesh);
                    _curvedMesh.name = "CogVR_PuzzleScrollSheet";
                    var flipped = new Vector2[uvs.Length];
                    for (int i = 0; i < uvs.Length; i++) flipped[i] = new Vector2(uvs[i].x, 1f - uvs[i].y);
                    _curvedMesh.uv = flipped;
                    _sheetTf = sheetR.transform;
                }
            }

            _texHeight = _curvedMesh != null
                ? Mathf.Clamp(Mathf.RoundToInt(TexWidth * arc / width), 128, 1024)
                : Mathf.Clamp(Mathf.RoundToInt(TexWidth * wb.size.y / Mathf.Max(1e-5f, wb.size.x)), 128, 1024);
            _rt = new RenderTexture(TexWidth, _texHeight, 0, RenderTextureFormat.ARGB32) { name = "CogVR_PuzzleScroll", useMipMap = false };
            _rt.Create();

            Shader sprite = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            _quadMat = new Material(sprite) { mainTexture = _rt, renderQueue = 3010 };
            _highlightMat = new Material(sprite) { mainTexture = font18 };
            _symbolTex = symbolTex;
            _symbolMat = new Material(sprite) { mainTexture = symbolTex };
            _symbolRects = ParseRects(symbolMetrics);

            // A quad over the sheet's front, facing the player, travelling with the select frame.
            var go = new GameObject("CogVR_PuzzleScroll");
            _quad = go.transform;
            _quad.SetParent(frame, false);
            _quad.position = wb.center - rigRoot.forward * (wb.extents.z + 0.002f);
            _quad.rotation = rigRoot.rotation;
            Vector3 ps = frame.lossyScale;
            _quad.localScale = new Vector3(wb.size.x / Mathf.Max(1e-5f, Mathf.Abs(ps.x)), wb.size.y / Mathf.Max(1e-5f, Mathf.Abs(ps.y)), 1f / Mathf.Max(1e-5f, Mathf.Abs(ps.z)));
            go.AddComponent<MeshFilter>().sharedMesh = BuildQuad();
            var quadR = go.AddComponent<MeshRenderer>();
            quadR.sharedMaterial = _quadMat;
            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(1f, 1f, 0.01f);

            if (_curvedMesh != null)
            {
                // Draw on the curved sheet; the quad stays only as the click target.
                sheetR.GetComponent<MeshFilter>().sharedMesh = _curvedMesh;
                sheetR.sharedMaterial = _quadMat;
                sheetR.enabled = true;
                quadR.enabled = false;
                Debug.Log($"[CogVR] Puzzle list drawn on the curved scroll sheet ({TexWidth}x{_texHeight}).");
            }

            if (background != null)
            {
                _background = background.material;   // own instance, its offset scrolls
                _backgroundOffset = _background.HasProperty("_BaseMap") ? _background.GetTextureOffset("_BaseMap") : _background.mainTextureOffset;
            }

            _sliderIndicator = sliderIndicator;
            if (sliderIndicator != null)
            {
                // The handle's travel, in its parent's space (top and bottom of the slot).
                _sliderTop = new Vector3(0f, 1.05f, 0f);
                _sliderBottom = new Vector3(0f, -1.05f, 0f);
                sliderIndicator.localPosition = _sliderTop;
            }

            // The studio: 1 unit = 1 texel, x right from the left edge, y down from the top edge
            // (stored as -y). Its camera looks at exactly the texture's rectangle.
            _studio = new GameObject("CogVR_PuzzleScrollStudio").transform;
            _studio.position = StudioOrigin;
            var camGo = new GameObject("CogVR_PuzzleScrollCamera");
            camGo.transform.SetParent(_studio, false);
            camGo.transform.localPosition = new Vector3(TexWidth * 0.5f, -_texHeight * 0.5f, -50f);
            _studioCam = camGo.AddComponent<Camera>();
            _studioCam.enabled = false;              // rendered on demand
            _studioCam.orthographic = true;
            _studioCam.orthographicSize = _texHeight * 0.5f;
            _studioCam.nearClipPlane = 1f;
            _studioCam.farClipPlane = 100f;
            _studioCam.clearFlags = CameraClearFlags.SolidColor;
            _studioCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _studioCam.allowHDR = false;
            _studioCam.allowMSAA = false;
            _studioCam.stereoTargetEye = StereoTargetEyeMask.None;
            _studioCam.targetTexture = _rt;

            _highlightGo = new GameObject("CogVR_ScrollHighlight");
            _highlightGo.transform.SetParent(_studio, false);
            _highlightGo.transform.localPosition = new Vector3(0f, 0f, 5f);   // behind the text
            _highlightGo.AddComponent<MeshFilter>().sharedMesh = _highlightMesh;
            _highlightGo.AddComponent<MeshRenderer>().sharedMaterial = _highlightMat;
            var symGo = new GameObject("CogVR_ScrollSymbols");
            symGo.transform.SetParent(_studio, false);
            symGo.AddComponent<MeshFilter>().sharedMesh = _symbolMesh;
            symGo.AddComponent<MeshRenderer>().sharedMaterial = _symbolMat;

            // The original's lettering for the titles (null keeps the default font).
            var titleFont = CogVRFonts.Get("MARYJ_");
            int rows = _texHeight / LineHeight + 2;
            for (int i = 0; i < rows; i++)
            {
                var rowGo = new GameObject($"CogVR_ScrollRow{i}");
                rowGo.transform.SetParent(_studio, false);
                var tmp = rowGo.AddComponent<TextMeshPro>();
                if (titleFont != null) tmp.font = titleFont;
                tmp.enableWordWrapping = false;
                tmp.overflowMode = TextOverflowModes.Ellipsis;
                tmp.alignment = TextAlignmentOptions.MidlineLeft;
                tmp.rectTransform.pivot = new Vector2(0f, 0.5f);
                tmp.fontSize = 30f;
                tmp.rectTransform.sizeDelta = new Vector2(TitleWidth, LineHeight);
                tmp.text = string.Empty;
                _rows.Add(tmp);
            }

            // Size the type so a line of text is ~30 texels tall, measured from the font itself.
            var probe = _rows[0];
            probe.text = "Hg";
            probe.ForceMeshUpdate();
            float lineH = probe.textInfo.lineCount > 0 ? probe.textInfo.lineInfo[0].lineHeight : 0f;
            float scale = lineH > 1e-4f ? 30f / lineH : 1f;
            foreach (var r in _rows)
            {
                r.transform.localScale = new Vector3(scale, scale, 1f);
                r.rectTransform.sizeDelta = new Vector2(TitleWidth / scale, LineHeight / scale);
                r.text = string.Empty;
            }
        }

        public Collider ClickCollider => _quad != null ? _quad.GetComponent<Collider>() : null;
        public MechanicalUiButton Interactable { get; set; }

        private float VisibleLines => _texHeight / (float)LineHeight;
        private float MaxScroll => Mathf.Max(0f, (FirstLine + EndPadding + _titles.Length * LineHeight) / (float)_texHeight - 1f);

        public void SetLines(string[] titles, string[] symbols)
        {
            _titles = titles ?? Array.Empty<string>();
            _symbols = symbols ?? new string[_titles.Length];
            _scroll = Mathf.Clamp(_scroll, 0f, MaxScroll);
            _dirty = true;
        }

        public void Select(int line)
        {
            _selected = _titles.Length == 0 ? -1 : Mathf.Clamp(line, 0, _titles.Length - 1);
            _dirty = true;
        }

        /// <summary>Centres a line (immediately or with a short glide).</summary>
        public void JumpTo(int line, bool smooth)
        {
            if (_titles.Length == 0) return;
            line = Mathf.Clamp(line, 0, _titles.Length - 1);
            float px = FirstLine + line * LineHeight + LineHeight / 2f - _texHeight / 2f;
            float target = Mathf.Clamp(px / _texHeight, 0f, MaxScroll);
            _velocity = 0f;
            if (smooth) _target = target;
            else { _target = null; _scroll = target; _dirty = true; }
        }

        /// <summary>Knob press: a nudge, and keeps scrolling while held.</summary>
        public void Nudge(int dir)
        {
            _target = null;
            _velocity = Mathf.Clamp(_velocity + dir * 0.6f, -MaxSpeed, MaxSpeed);
        }

        public void SetHold(int dir) => _holdDir = dir;

        /// <summary>Slider click: jump to that fraction of the list.</summary>
        public void SliderTo(float fraction01)
        {
            _velocity = 0f;
            _target = Mathf.Clamp01(fraction01) * MaxScroll;
        }

        public void ClickAt(Vector3 worldPoint)
        {
            if (_quad == null || _titles.Length == 0) return;
            float v;
            if (_sheetTf != null && _profileY != null)
                v = SheetV(_sheetTf.InverseTransformPoint(worldPoint).y);
            else
                v = 0.5f - _quad.InverseTransformPoint(worldPoint).y;   // quad spans -0.5..0.5
            float yPx = v * _texHeight + _scroll * _texHeight;
            int line = Mathf.FloorToInt((yPx - FirstLine) / LineHeight);
            if (line >= 0 && line < _titles.Length) LineClicked?.Invoke(line);
        }

        /// <summary>Texture V (0 top .. 1 bottom) at a sheet-local height, along its profile.</summary>
        private float SheetV(float y)
        {
            int n = _profileY.Length;
            // The profile runs top (v 0, high y) to bottom (v 1, low y).
            if (y >= _profileY[0]) return _profileV[0];
            for (int i = 1; i < n; i++)
            {
                if (y >= _profileY[i])
                {
                    float span = _profileY[i - 1] - _profileY[i];
                    float t = span > 1e-6f ? (_profileY[i - 1] - y) / span : 0f;
                    return Mathf.Lerp(_profileV[i - 1], _profileV[i], t);
                }
            }
            return _profileV[n - 1];
        }

        public void Tick(float dtMs)
        {
            if (_rt == null) return;
            float before = _scroll;

            if (_holdDir != 0)
            {
                _target = null;
                _velocity = Mathf.Clamp(_velocity + _holdDir * dtMs * Accel, -MaxSpeed, MaxSpeed);
            }
            else if (_velocity > 0f) _velocity = Mathf.Max(0f, _velocity - dtMs * Decel);
            else if (_velocity < 0f) _velocity = Mathf.Min(0f, _velocity + dtMs * Decel);

            if (_target.HasValue)
            {
                _scroll = Mathf.MoveTowards(_scroll, _target.Value, Mathf.Max(0.002f, Mathf.Abs(_target.Value - _scroll) * 8f) * dtMs / 1000f);
                if (Mathf.Abs(_scroll - _target.Value) < 0.0005f) { _scroll = _target.Value; _target = null; }
            }
            else if (_velocity != 0f)
            {
                _scroll += _velocity * dtMs / 1000f;
                if (_scroll <= 0f || _scroll >= MaxScroll) { _scroll = Mathf.Clamp(_scroll, 0f, MaxScroll); _velocity = 0f; }
            }

            if (!Mathf.Approximately(before, _scroll))
            {
                _dirty = true;
                float max = MaxScroll;
                if (_sliderIndicator != null)
                    _sliderIndicator.localPosition = Vector3.Lerp(_sliderTop, _sliderBottom, max > 0f ? _scroll / max : 0f);
                float knobDeg = -_scroll * 10f * Mathf.Rad2Deg;
                _knobUp?.SetNow(knobDeg);
                _knobDown?.SetNow(knobDeg);
                if (_background != null)
                {
                    // Mirrored V (see the importer), so the original's minus becomes a plus.
                    var off = _backgroundOffset + new Vector2(0f, _scroll * _texHeight / 1024f);
                    if (_background.HasProperty("_BaseMap")) _background.SetTextureOffset("_BaseMap", off);
                    _background.mainTextureOffset = off;
                }
            }

            if (_dirty && _quad.gameObject.activeInHierarchy) Render();
        }

        // ---------------------------------------------------------------- drawing

        private void Render()
        {
            _dirty = false;
            float scrollPx = _scroll * _texHeight;
            int first = Mathf.Max(0, Mathf.FloorToInt((scrollPx - FirstLine) / LineHeight));

            var hv = new List<Vector3>(); var huv = new List<Vector2>(); var hi = new List<int>();
            var sv = new List<Vector3>(); var suv = new List<Vector2>(); var si = new List<int>();

            int row = 0;
            for (int line = first; line < _titles.Length && row < _rows.Count; line++)
            {
                float y = FirstLine + line * LineHeight - scrollPx;   // top of the line, texels from the top
                if (y > _texHeight) break;
                if (y + LineHeight < 0f) continue;

                bool sel = line == _selected;
                if (sel && _highlightMat.mainTexture != null)
                    AddQuad(hv, huv, hi, LeftX, y, TexWidth - 50, LineHeight, HighlightRect, _highlightMat.mainTexture);

                var tmp = _rows[row++];
                tmp.gameObject.SetActive(true);
                tmp.fontStyle = sel ? FontStyles.Bold : FontStyles.Normal;
                tmp.color = sel ? _inkSelected : _inkNormal;
                tmp.text = _titles[line] ?? string.Empty;
                tmp.transform.localPosition = new Vector3(LeftX + 8f, -(y + LineHeight * 0.5f), 0f);

                string syms = line < _symbols.Length ? _symbols[line] : null;
                if (!string.IsNullOrEmpty(syms) && _symbolTex != null && _symbolRects.Length > 0)
                {
                    float x = SymbolsX;
                    foreach (char c in syms)
                    {
                        if (c == '\0') break;
                        int code = c < _symbolRects.Length ? c : 0;
                        RectInt r = _symbolRects[code];
                        if (r.width <= 0 && r.height <= 0) { x += 42; continue; }
                        if (r.height > 0)
                            AddQuad(sv, suv, si, x, y + (LineHeight - r.height) * 0.5f, r.width, r.height, r, _symbolTex);
                        x += r.width;
                    }
                }
            }
            for (int i = row; i < _rows.Count; i++) _rows[i].gameObject.SetActive(false);

            FillMesh(_highlightMesh, hv, huv, hi);
            FillMesh(_symbolMesh, sv, suv, si);

            _studio.gameObject.SetActive(true);
            _studioCam.Render();
        }

        private static void AddQuad(List<Vector3> v, List<Vector2> uv, List<int> idx, float x, float y, float w, float h, RectInt src, Texture tex)
        {
            int b = v.Count;
            float tw = tex.width, th = tex.height;
            float u0 = src.x / tw, u1 = (src.x + src.width) / tw;
            // Imported textures are stored upside down, so a texel row counted from the top of
            // the original image sits at v = row / height.
            float vTop = src.y / th, vBot = (src.y + src.height) / th;
            // Studio space has y up, so a row "y texels down" sits at -y.
            v.Add(new Vector3(x, -y, 0f)); uv.Add(new Vector2(u0, vTop));
            v.Add(new Vector3(x + w, -y, 0f)); uv.Add(new Vector2(u1, vTop));
            v.Add(new Vector3(x + w, -(y + h), 0f)); uv.Add(new Vector2(u1, vBot));
            v.Add(new Vector3(x, -(y + h), 0f)); uv.Add(new Vector2(u0, vBot));
            idx.Add(b); idx.Add(b + 2); idx.Add(b + 1);
            idx.Add(b); idx.Add(b + 3); idx.Add(b + 2);
        }

        private static void FillMesh(Mesh mesh, List<Vector3> v, List<Vector2> uv, List<int> idx)
        {
            mesh.Clear();
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            var colors = new Color[v.Count];
            for (int i = 0; i < colors.Length; i++) colors[i] = Color.white;
            mesh.colors = colors;
            mesh.SetTriangles(idx, 0);
        }

        private static Mesh BuildQuad()
        {
            var m = new Mesh { name = "CogVR_ScrollQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Glyph rectangles (left top right bottom, texels from the top-left), one per character code.</summary>
        private static RectInt[] ParseRects(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<RectInt>();
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            if (!int.TryParse(lines[0].Trim(), out int count) || count <= 0) return Array.Empty<RectInt>();
            var rects = new RectInt[count];
            for (int i = 0; i < count && i + 1 < lines.Length; i++)
            {
                string[] p = lines[i + 1].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 4 && int.TryParse(p[0], out int l) && int.TryParse(p[1], out int t) &&
                    int.TryParse(p[2], out int r) && int.TryParse(p[3], out int b))
                    rects[i] = new RectInt(l, t, r - l, b - t);
            }
            return rects;
        }
    }
}
