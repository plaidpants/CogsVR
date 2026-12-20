using System.IO;
using CogVR.CogsData;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// The puzzle's background picture (its file's BACKGROUND line: gears, pipes or scroll, in
    /// wood or metal, or the starfield), as one large dim panel far behind the puzzle and menus.
    /// The pictures are framed backdrops with their own painted light (they don't tile), so they
    /// are shown once, with the edges faded into the dark stage. Changes cross-fade through black.
    /// </summary>
    public class CogVRBackdrop : MonoBehaviour
    {
        // Behind the menu machine (about 1.4 m out, under a metre deep), centred on the stage.
        private static readonly Vector3 Position = new Vector3(0f, 1.5f, 7f);
        private const float Size = 10f;              // metres; the pictures are square
        private const float Brightness = 0.55f;      // sits back behind the lit puzzle
        private const float FadeSeconds = 0.6f;
        private const string MenuBackdrop = "gears-wood";

        private static CogVRBackdrop _instance;
        private Material _mat;
        private MeshRenderer _renderer;
        private CogsAssetLibrary _lib;
        private string _current, _pending;
        private float _level;                        // 0 black .. 1 full

        /// <summary>Shows the backdrop a puzzle names (or the menu one for null/empty).</summary>
        public static void Show(CogsAssetLibrary lib, string background)
        {
            if (lib == null) return;
            if (_instance == null) _instance = Create(lib);
            if (_instance == null) return;
            string name = Resolve(background);
            if (name == _instance._current && _instance._pending == null) return;
            _instance._pending = name;
        }

        /// <summary>The menu's backdrop, unless a puzzle's is already showing.</summary>
        public static void ShowForMenu(CogsAssetLibrary lib)
        {
            if (_instance != null && _instance._current != null) return;
            Show(lib, null);
        }

        private static CogVRBackdrop Create(CogsAssetLibrary lib)
        {
            var shader = Shader.Find("CogVR/Backdrop");
            if (shader == null)
            {
                Debug.LogWarning("[CogVR] Backdrop shader missing; no background.");
                return null;
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "CogVR_Backdrop";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetPositionAndRotation(Position, Quaternion.identity);   // quad faces -Z: the player
            go.transform.localScale = new Vector3(Size, Size, 1f);
            var b = go.AddComponent<CogVRBackdrop>();
            b._lib = lib;
            b._mat = new Material(shader) { name = "CogVR_Backdrop" };
            b._mat.color = Color.black;
            // Imported pictures are stored upside down: mirror V.
            b._mat.mainTextureScale = new Vector2(1f, -1f);
            b._mat.mainTextureOffset = new Vector2(0f, 1f);
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = b._mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;   // until a picture is in (the component keeps running)
            b._renderer = mr;
            return b;
        }

        /// <summary>"data/backgrounds/pipes-metal.dds" -> "pipes-metal"; older pictures the
        /// game no longer ships get the nearest one it does.</summary>
        private static string Resolve(string background)
        {
            if (string.IsNullOrEmpty(background)) return MenuBackdrop;
            string name = Path.GetFileNameWithoutExtension(background.Replace('\\', '/')).ToLowerInvariant();
            switch (name)
            {
                case "gears-wood": case "gears-metal":
                case "pipes-wood": case "pipes-metal":
                case "scroll-wood": case "scroll-metal":
                case "constellations":
                    return name;
                case "stars01": case "diagram-ship":
                    return "constellations";
                default:
                    return MenuBackdrop;   // background01/02, nuts01: from an older version
            }
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            if (_pending != null)
            {
                // Fade out, swap the picture, fade back in.
                _level = Mathf.MoveTowards(_level, 0f, dt / FadeSeconds);
                if (_level <= 0f)
                {
                    var tex = _lib != null ? _lib.FindTexture(_pending) : null;
                    _current = _pending;
                    _pending = null;
                    if (tex != null) _mat.mainTexture = tex;
                    _renderer.enabled = tex != null;
                }
            }
            else
            {
                _level = Mathf.MoveTowards(_level, 1f, dt / FadeSeconds);
            }
            float k = _level * Brightness;
            if (!Mathf.Approximately(_mat.color.r, k)) _mat.color = new Color(k, k, k, 1f);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (_mat != null) Destroy(_mat);
        }
    }
}
