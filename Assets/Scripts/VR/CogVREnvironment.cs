using UnityEngine;
using UnityEngine.Rendering;

namespace CogVR.VR
{
    /// <summary>
    /// A dark stage: black background, almost no ambient light, and a warm spotlight on the
    /// area around the puzzle and the mechanical menus. Parts that slide in and out of view
    /// come from and go into the shadows instead of popping against a bright sky.
    /// Applied at runtime after the scene loads, so the scene file stays untouched.
    /// </summary>
    public static class CogVREnvironment
    {
        // Where the light is aimed: the puzzle (about 1 m ahead) and the menu rig behind it.
        private static readonly Vector3 StageCentre = new Vector3(0f, 1.2f, 1.25f);
        private static readonly Vector3 KeyLightPosition = new Vector3(0.2f, 2.9f, -0.4f);
        private const float KeyIntensity = 6f;
        private const float KeyRange = 8f;
        private const float KeyAngle = 72f;       // outer cone, degrees
        private const float KeyInnerAngle = 38f;  // full-brightness core
        private static readonly Color KeyColour = new Color(1f, 0.93f, 0.82f);
        private static readonly Color Ambient = new Color(0.035f, 0.03f, 0.026f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Apply()
        {
            // Black background, no sky.
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            foreach (var cam in Object.FindObjectsOfType<Camera>(true))
            {
                if (cam.targetTexture != null) continue;   // leave off-screen cameras alone
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
            }

            // Very dim ambient and reflections, so unlit corners fall into darkness.
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Ambient;
            var dim = MakeDimReflection();
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = dim;
            RenderSettings.reflectionIntensity = 1f;
            DynamicGI.UpdateEnvironment();

            // The scene has no baked lighting data, so on the headset glossy metal kept
            // reflecting Unity's built-in default sky regardless (the grey-blue edge glow the
            // original's players complained about). A reflection probe over the whole stage
            // overrides the default for everything inside it.
            var probeGo = new GameObject("CogVR Stage Reflection");
            probeGo.transform.position = StageCentre;
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Custom;
            probe.customBakedTexture = dim;
            probe.size = new Vector3(1000f, 1000f, 1000f);
            probe.boxProjection = false;
            probe.blendDistance = 0f;
            probe.importance = 100;
            probe.intensity = 1f;

            // The scene's sun goes out; one spotlight lights the stage.
            foreach (var light in Object.FindObjectsOfType<Light>(true))
                if (light.type == LightType.Directional) light.enabled = false;

            var go = new GameObject("CogVR Stage Light");
            go.transform.position = KeyLightPosition;
            go.transform.rotation = Quaternion.LookRotation(StageCentre - KeyLightPosition);
            var key = go.AddComponent<Light>();
            key.type = LightType.Spot;
            key.color = KeyColour;
            key.intensity = KeyIntensity;
            key.range = KeyRange;
            key.spotAngle = KeyAngle;
            key.innerSpotAngle = KeyInnerAngle;
            key.shadows = LightShadows.None;
            key.renderMode = LightRenderMode.ForcePixel;

            // The old debug panel (Prev/Next/Reset) is superseded by the mechanical menus.
            var oldHud = GameObject.Find("VR_HUD_Canvas");
            if (oldHud != null) oldHud.SetActive(false);
            _oldHud = oldHud;
        }

        private static GameObject _oldHud;

        /// <summary>Brings the old panel back when setup fails: it has the Retry button.</summary>
        public static void ShowSetupPanel()
        {
            if (_oldHud != null) _oldHud.SetActive(true);
        }

        /// <summary>A small, dark, warm environment for metal to reflect instead of the blue sky.</summary>
        private static Cubemap MakeDimReflection()
        {
            const int size = 8;
            var cube = new Cubemap(size, TextureFormat.RGBA32, false) { name = "CogVR_DimReflection" };
            var up = new Color(0.16f, 0.13f, 0.10f, 1f);
            var side = new Color(0.08f, 0.065f, 0.05f, 1f);
            var down = new Color(0.02f, 0.018f, 0.015f, 1f);
            var px = new Color[size * size];
            foreach (CubemapFace face in new[] { CubemapFace.PositiveX, CubemapFace.NegativeX, CubemapFace.PositiveY,
                                                 CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ })
            {
                for (int y = 0; y < size; y++)
                {
                    // Side faces fade from the warm top to the dark floor.
                    float t = y / (float)(size - 1);
                    Color c = face == CubemapFace.PositiveY ? up
                            : face == CubemapFace.NegativeY ? down
                            : Color.Lerp(up, down, t) * 0.5f + side * 0.5f;
                    for (int x = 0; x < size; x++) px[y * size + x] = c;
                }
                cube.SetPixels(px, face);
            }
            cube.Apply(false, true);
            return cube;
        }
    }
}
