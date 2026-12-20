using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using TrackedPoseDriver = UnityEngine.InputSystem.XR.TrackedPoseDriver;

namespace CogVR.VR
{
    /// <summary>
    /// Runtime tweaks to the XR controller rays, applied after the scene loads so the scene
    /// file itself stays untouched:
    ///  * The ray starts from the controller's aim (pointer) pose instead of its grip pose,
    ///    so it points where the controller points rather than ~45 degrees upward.
    ///  * The grey marker spheres are replaced by a simple Quest-style controller model.
    ///  * The line no longer bends to the centre of whatever is selected: it stays straight
    ///    at the point you clicked, and doesn't follow a button that slides away.
    /// </summary>
    public static class CogVRControllerSetup
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Apply()
        {
            // Keep reading the headset and controller poses when the app loses input focus
            // (the Quest system menu opens over the game): otherwise the Input System stops
            // updating devices and the world freezes in front of you.
            if (InputSystem.settings != null)
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;

            foreach (var ray in Object.FindObjectsOfType<XRRayInteractor>(true))
            {
                var controller = ray.GetComponentInParent<XRBaseController>();
                string hand = ray.name.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) >= 0
                              || (controller != null && controller.name.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    ? "LeftHand" : "RightHand";

                // An aim-pose origin, tracked alongside the controller (same parent space).
                var aim = new GameObject($"{hand} Aim Origin");
                Transform space = controller != null ? controller.transform.parent : ray.transform.parent;
                aim.transform.SetParent(space, false);

                var posAction = new InputAction($"{hand}AimPosition", InputActionType.Value, $"<XRController>{{{hand}}}/pointerPosition", expectedControlType: "Vector3");
                var rotAction = new InputAction($"{hand}AimRotation", InputActionType.Value, $"<XRController>{{{hand}}}/pointerRotation", expectedControlType: "Quaternion");
                posAction.Enable();
                rotAction.Enable();

                var driver = aim.AddComponent<TrackedPoseDriver>();
                driver.positionInput = new InputActionProperty(posAction);
                driver.rotationInput = new InputActionProperty(rotAction);
                driver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
                driver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;

                // Until the aim pose arrives (or on runtimes without one), sit on the controller.
                aim.transform.position = ray.transform.position;
                aim.transform.rotation = ray.transform.rotation;
                aim.AddComponent<AimFallback>().Init(ray.transform, posAction, rotAction);

                ray.rayOriginTransform = aim.transform;

                var line = ray.GetComponent<XRInteractorLineVisual>();
                if (line != null)
                {
                    line.snapEndpointIfAvailable = false;
                    // While something is held, XRI bends the line toward the point that was grabbed;
                    // keep it a straight ray from the controller instead.
                    line.lineBendRatio = 1f;
                }

                if (controller != null)
                    BuildControllerModel(controller.transform, hand == "LeftHand");
            }
        }

        // ---------------------------------------------------------------- controller model

        private static Material _shell, _face, _accent;

        /// <summary>
        /// A simple Quest-style (Touch Plus) controller built from primitives on the grip pose,
        /// replacing the grey marker sphere. Local axes follow the OpenXR grip pose: +Z runs
        /// forward through the fist along the handle, +Y up toward the thumb.
        /// </summary>
        private static void BuildControllerModel(Transform grip, bool left)
        {
            var marker = grip.Find("HandMarker");
            if (marker != null) marker.gameObject.SetActive(false);
            if (grip.Find("CogVR Controller Model") != null) return;

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (_shell == null) _shell = MakeMat(lit, new Color(0.10f, 0.10f, 0.11f), 0.1f, 0.45f);
            if (_face == null) _face = MakeMat(lit, new Color(0.16f, 0.16f, 0.17f), 0.0f, 0.55f);
            if (_accent == null) _accent = MakeMat(lit, new Color(0.55f, 0.56f, 0.58f), 0.3f, 0.6f);

            var root = new GameObject("CogVR Controller Model").transform;
            root.SetParent(grip, false);
            float side = left ? 1f : -1f;   // the head leans toward the thumb (inside of the hand)

            // Handle: a slightly tapered capsule along the grip's forward axis, tilted back.
            Part(root, PrimitiveType.Capsule, _shell, new Vector3(0f, -0.005f, -0.015f),
                Quaternion.Euler(90f + 12f, 0f, 0f), new Vector3(0.034f, 0.052f, 0.036f));

            // Head: a rounded, flattened puck at the top front of the handle.
            var head = Part(root, PrimitiveType.Cylinder, _shell, new Vector3(0.004f * side, 0.022f, 0.032f),
                Quaternion.Euler(-28f, 0f, 0f), new Vector3(0.058f, 0.011f, 0.052f));
            // Face plate on top of the puck.
            Part(head, PrimitiveType.Cylinder, _face, new Vector3(0f, 1.0f, 0f), Quaternion.identity, new Vector3(0.92f, 0.08f, 0.92f));
            // Thumbstick: a short stem with a cap, toward the outer side.
            Part(head, PrimitiveType.Cylinder, _accent, new Vector3(-0.22f * side, 1.0f, -0.12f), Quaternion.identity, new Vector3(0.12f, 0.9f, 0.13f));
            Part(head, PrimitiveType.Cylinder, _shell, new Vector3(-0.22f * side, 1.65f, -0.12f), Quaternion.identity, new Vector3(0.30f, 0.35f, 0.33f));
            // Two face buttons toward the inner side.
            Part(head, PrimitiveType.Cylinder, _accent, new Vector3(0.20f * side, 1.05f, -0.18f), Quaternion.identity, new Vector3(0.17f, 0.25f, 0.19f));
            Part(head, PrimitiveType.Cylinder, _accent, new Vector3(0.24f * side, 1.05f, 0.16f), Quaternion.identity, new Vector3(0.17f, 0.25f, 0.19f));

            // Trigger under the front of the head, and the grip button on the handle's inner side.
            Part(root, PrimitiveType.Capsule, _accent, new Vector3(0f, -0.012f, 0.040f),
                Quaternion.Euler(35f, 0f, 0f), new Vector3(0.014f, 0.014f, 0.012f));
            Part(root, PrimitiveType.Cube, _face, new Vector3(0.016f * side, -0.008f, -0.006f),
                Quaternion.Euler(12f, 0f, 0f), new Vector3(0.006f, 0.022f, 0.040f));
        }

        private static Transform Part(Transform parent, PrimitiveType type, Material mat, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = type.ToString();
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);   // never block the rays
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        private static Material MakeMat(Shader shader, Color color, float metallic, float smoothness)
        {
            var m = new Material(shader) { name = "CogVR_Controller" };
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            return m;
        }

        /// <summary>Keeps the aim origin on the controller when no aim pose is being reported.</summary>
        private sealed class AimFallback : MonoBehaviour
        {
            private Transform _controller;
            private InputAction _pos, _rot;

            public void Init(Transform controller, InputAction pos, InputAction rot)
            {
                _controller = controller;
                _pos = pos;
                _rot = rot;
            }

            private void OnDestroy()
            {
                // The aim actions were made for this origin; let them go with it.
                _pos?.Dispose();
                _rot?.Dispose();
            }

            private void LateUpdate()
            {
                if (_controller == null) return;
                if (_pos == null || _pos.activeControl == null)
                {
                    transform.position = _controller.position;
                    transform.rotation = _controller.rotation;
                }
            }
        }
    }
}
