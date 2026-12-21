using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

namespace CogVR.VR
{
    /// <summary>
    /// Puts the player at the stage's origin, facing the machine, whatever their spot in the room.
    /// The XR Origin uses Floor tracking, where the Quest's origin is the middle of the boundary
    /// facing the boundary's front, not where the player stands; the stage (menus 1.4 m ahead,
    /// the puzzle, the iris) is built around world (0, y, 0) facing +Z. So once head tracking is
    /// live, the origin is turned and moved under the head (height kept as tracked), and again
    /// whenever the Quest recentres (holding the Oculus button, or waking from sleep).
    /// Applied at runtime, so the scene file stays untouched.
    /// </summary>
    public class CogVRRecenter : MonoBehaviour
    {
        private const int SettleFrames = 10;     // let the first poses arrive before trusting them
        private const float MaxWaitSeconds = 5f;

        private XROrigin _origin;
        private readonly List<XRInputSubsystem> _inputs = new List<XRInputSubsystem>();
        private bool _pending;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var origin = Object.FindObjectOfType<XROrigin>();
            if (origin == null) return;
            var r = origin.gameObject.AddComponent<CogVRRecenter>();
            r._origin = origin;
        }

        private void OnEnable()
        {
            SubsystemManager.GetInstances(_inputs);
            foreach (var s in _inputs) s.trackingOriginUpdated += OnTrackingOriginUpdated;
            Request();
        }

        private void OnDisable()
        {
            foreach (var s in _inputs) if (s != null) s.trackingOriginUpdated -= OnTrackingOriginUpdated;
            _inputs.Clear();
        }

        // The runtime moved its origin (a recentre): line the stage up with the player again.
        private void OnTrackingOriginUpdated(XRInputSubsystem _) => Request();

        private void Request()
        {
            if (_pending || !isActiveAndEnabled) return;
            _pending = true;
            StartCoroutine(AlignWhenTracked());
        }

        private IEnumerator AlignWhenTracked()
        {
            float waited = 0f;
            int stable = 0;
            while (stable < SettleFrames && waited < MaxWaitSeconds)
            {
                yield return null;
                waited += Time.unscaledDeltaTime;
                stable = HeadTracked() ? stable + 1 : 0;
            }
            _pending = false;
            Align();
        }

        private static bool HeadTracked()
        {
            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            return head.isValid && head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
        }

        /// <summary>Head at world (0, its height, 0), looking along +Z (turning about the vertical only).</summary>
        private void Align()
        {
            if (_origin == null || _origin.Camera == null) return;
            Transform cam = _origin.Camera.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            if (fwd.sqrMagnitude > 1e-4f)
                _origin.RotateAroundCameraUsingOriginUp(-Vector3.SignedAngle(Vector3.forward, fwd, Vector3.up));
            Vector3 head = cam.position;
            _origin.MoveCameraToWorldLocation(new Vector3(0f, head.y, 0f));
            Debug.Log($"[CogVR] Stage lined up with the player (head height {head.y:0.00} m).");
        }
    }
}
