using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;

namespace CogVR.VR
{
    /// <summary>
    /// Allows the player to grab/rotate the entire 3D Cogs puzzle box in VR
    /// via XRGrabInteractable or by using the Quest thumbstick.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class PuzzleBoxManipulator : XRGrabInteractable
    {
        [SerializeField] private float thumbstickRotateSpeed = 110f;
        [SerializeField] private float thumbstickMoveSpeed = 1.2f;
        [SerializeField] private float minZOffset = -0.9f;
        [SerializeField] private float maxZOffset = 2.2f;

        private Vector3 _defaultPosition;
        private Quaternion _defaultRotation;
        private Vector3 _initialPosition;
        private Quaternion _initialRotation;
        private InputAction _rightStickAction;
        private InputAction _leftStickAction;

        protected override void Awake()
        {
            base.Awake();
            _defaultPosition = transform.position;
            _defaultRotation = transform.rotation;
            _initialPosition = _defaultPosition;
            _initialRotation = _defaultRotation;

            var rb = GetComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = true;
            movementType = MovementType.Instantaneous;
            throwOnDetach = false;
            trackPosition = true;
            trackRotation = true;

            _rightStickAction = new InputAction("RightStick", InputActionType.Value, "<XRController>{RightHand}/thumbstick");
            _leftStickAction = new InputAction("LeftStick", InputActionType.Value, "<XRController>{LeftHand}/thumbstick");
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            _rightStickAction?.Enable();
            _leftStickAction?.Enable();
        }

        protected override void OnDisable()
        {
            _rightStickAction?.Disable();
            _leftStickAction?.Disable();
            base.OnDisable();
        }

        private void Update()
        {
            Transform cam = Camera.main != null ? Camera.main.transform : null;

            // Left joystick: rotate the puzzle
            Vector2 leftStick = _leftStickAction != null ? _leftStickAction.ReadValue<Vector2>() : Vector2.zero;
            if (leftStick.sqrMagnitude > 0.02f)
            {
                Vector3 rightAxis = cam != null ? cam.right : Vector3.right;
                transform.Rotate(Vector3.up, -leftStick.x * thumbstickRotateSpeed * Time.deltaTime, Space.World);
                transform.Rotate(rightAxis, leftStick.y * thumbstickRotateSpeed * Time.deltaTime, Space.World);
            }

            // Right joystick: X rotates left/right, Y moves closer/further along world Z (independent of gaze)
            Vector2 rightStick = _rightStickAction != null ? _rightStickAction.ReadValue<Vector2>() : Vector2.zero;
            if (Mathf.Abs(rightStick.x) > 0.1f)
            {
                transform.Rotate(Vector3.up, -rightStick.x * thumbstickRotateSpeed * Time.deltaTime, Space.World);
            }
            if (Mathf.Abs(rightStick.y) > 0.1f)
            {
                Vector3 nextPos = transform.position + Vector3.forward * (rightStick.y * thumbstickMoveSpeed * Time.deltaTime);
                nextPos.z = Mathf.Clamp(nextPos.z, _initialPosition.z + minZOffset, _initialPosition.z + maxZOffset);
                transform.position = nextPos;
            }
        }

        public void ResetPose()
        {
            transform.position = _initialPosition;
            transform.rotation = _initialRotation;
        }

        public void ResetPoseToDistance(float closestDistance = 1.0f)
        {
            transform.position = _defaultPosition;
            transform.rotation = _defaultRotation;

            var renderers = GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length > 0)
            {
                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);

                float camZ = PCDebugInput.IsDesktopMode
                    ? PCDebugInput.DesktopPuzzleAnchorZ
                    : (Camera.main != null ? Camera.main.transform.position.z : 0f);
                float currentClosestDist = bounds.min.z - camZ;
                transform.position += Vector3.forward * (closestDistance - currentClosestDist);
            }

            _initialPosition = transform.position;
            _initialRotation = transform.rotation;
        }
    }
}
