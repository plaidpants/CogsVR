using System;
using CogVR.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace CogVR.VR
{
    /// <summary>
    /// Desktop / Unity Editor fallback controls when a VR headset is not connected or -noVR is passed.
    /// Left-click a tile to slide it; Right-drag to rotate the puzzle box; Scroll to zoom.
    /// </summary>
    public class PCDebugInput : MonoBehaviour
    {
        [SerializeField] private PuzzleBoard puzzleBoard;
        [SerializeField] private CogVRGameManager gameManager;
        [SerializeField] private bool forceNoVR;
        [SerializeField] private float rotateSpeed = 0.35f;
        [SerializeField] private float zoomSpeed = 0.08f;

        [Header("Desktop Camera Framing")]
        [SerializeField] private bool autoFrameDesktopCamera = true;
        [SerializeField] private float cameraLerpSpeed = 5.0f;
        [SerializeField] private float paddingMultiplier = 1.0f;

        public static bool IsDesktopMode { get; private set; }
        public static float DesktopPuzzleAnchorZ { get; private set; } = -0.95f;

        private Camera _cam;
        private CogsMenuController _menu;
        private MechanicalUiButton _heldButton;
        private MechanicalUiButton _hoverButton;

        private readonly System.Collections.Generic.Dictionary<string, (Vector3 pos, Quaternion rot)> _cachedScreenPoses =
            new System.Collections.Generic.Dictionary<string, (Vector3, Quaternion)>();
        private string _lastScreenKey;
        private bool _screenPoseCaptured;
        private bool _hasTargetPose;
        private Vector3 _targetCamPos;
        private Quaternion _targetCamRot;
        private CogsData.PuzzleData _framedPuzzle;
        private bool _hasFrozenPuzzleBounds;
        private Bounds _frozenPuzzleBounds;
        private bool _gameplayCameraLocked;

        private void Start()
        {
            if (puzzleBoard == null) puzzleBoard = FindObjectOfType<PuzzleBoard>();
            if (gameManager == null) gameManager = FindObjectOfType<CogVRGameManager>();
            _cam = Camera.main;

            bool noVR = forceNoVR || HasNoVRFlag() || !XRSettings.isDeviceActive;
            IsDesktopMode = noVR;
            if (noVR)
            {
                if (XRGeneralSettings.Instance != null && XRGeneralSettings.Instance.Manager != null &&
                    XRGeneralSettings.Instance.Manager.isInitializationComplete)
                {
                    XRGeneralSettings.Instance.Manager.StopSubsystems();
                    XRGeneralSettings.Instance.Manager.DeinitializeLoader();
                }

                // Hide un-tracked VR controller markers/rays in desktop mode
                foreach (var name in new[] { "LeftHand Controller", "RightHand Controller" })
                {
                    var ctrl = GameObject.Find(name);
                    if (ctrl != null) ctrl.SetActive(false);
                }

                if (_cam != null)
                {
                    var tpd = _cam.GetComponent<TrackedPoseDriver>();
                    if (tpd != null) tpd.enabled = false;

                    _cam.stereoTargetEye = StereoTargetEyeMask.None;
                    _cam.transform.position = new Vector3(-0.28f, 1.24f, DesktopPuzzleAnchorZ);
                    if (puzzleBoard != null)
                        _cam.transform.LookAt(puzzleBoard.transform.position + new Vector3(-0.28f, 0.02f, 0f));
                    _targetCamPos = _cam.transform.position;
                    _targetCamRot = _cam.transform.rotation;
                    _hasTargetPose = true;
                }
            }
        }

        private static bool HasNoVRFlag()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, "-noVR", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void Update()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (_cam == null) _cam = Camera.main;
            if (_cam == null || puzzleBoard == null) return;

            // Hover: let the mechanical button under the cursor glow
            {
                Ray hoverRay = _cam.ScreenPointToRay(mouse.position.ReadValue());
                MechanicalUiButton over = null;
                if (Physics.Raycast(hoverRay, out RaycastHit hoverHit, 20f))
                    over = hoverHit.collider.GetComponentInParent<MechanicalUiButton>();
                if (over != _hoverButton)
                {
                    if (_hoverButton != null) _hoverButton.ExternallyHovered = false;
                    _hoverButton = over;
                    if (_hoverButton != null) _hoverButton.ExternallyHovered = true;
                }
            }

            // Left click: press mechanical UI button or slide tile under cursor
            if (mouse.leftButton.wasPressedThisFrame)
            {
                Vector2 pos = mouse.position.ReadValue();
                Ray ray = _cam.ScreenPointToRay(pos);
                if (Physics.Raycast(ray, out RaycastHit hit, 20f))
                {
                    var uiBtn = hit.collider.GetComponentInParent<MechanicalUiButton>();
                    if (uiBtn != null)
                    {
                        _heldButton = uiBtn;
                        uiBtn.ExternallyHeld = true;
                        uiBtn.TriggerClick(hit.point);
                    }
                    else
                    {
                        var tile = hit.collider.GetComponentInParent<TileInstance>();
                        if (tile != null)
                            puzzleBoard.TrySlideTile(tile);
                    }
                }
            }

            if (_heldButton != null && !mouse.leftButton.isPressed)
            {
                _heldButton.ExternallyHeld = false;
                _heldButton.ExternalPointerRay = null;
                _heldButton = null;
            }
            else if (_heldButton != null)
            {
                // Lets dials follow the mouse while dragged.
                _heldButton.ExternalPointerRay = _cam.ScreenPointToRay(mouse.position.ReadValue());
            }

            // Right drag: rotate puzzle box around world up & camera right
            // (not while it is held behind the iris: starting, paused or finished)
            if (mouse.rightButton.isPressed && !PuzzleBoard.ClockHeld)
            {
                Vector2 delta = mouse.delta.ReadValue();
                puzzleBoard.transform.Rotate(Vector3.up, -delta.x * rotateSpeed, Space.World);
                puzzleBoard.transform.Rotate(_cam.transform.right, delta.y * rotateSpeed, Space.World);
            }

            // Scroll wheel: scroll the puzzle select list on Select, or zoom the puzzle board while playing
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                if (_menu == null) _menu = FindObjectOfType<CogsMenuController>();
                if (_menu == null || !_menu.TryScrollSelectList(scroll))
                {
                    if (!PuzzleBoard.ClockHeld)
                    {
                        Vector3 dir = (puzzleBoard.transform.position - _cam.transform.position).normalized;
                        puzzleBoard.transform.position += dir * (-Mathf.Sign(scroll) * zoomSpeed);
                    }
                }
            }

            // Keyboard shortcuts for quick testing
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.rKey.wasPressedThisFrame && gameManager != null) gameManager.RestartLevel();
                if (kb.sKey.wasPressedThisFrame && gameManager != null) gameManager.SolvePuzzle();
                if (kb.tKey.wasPressedThisFrame && gameManager != null) gameManager.PlayTuneSample();
                if (kb.rightArrowKey.wasPressedThisFrame && gameManager != null) gameManager.NextLevel();
                if (kb.leftArrowKey.wasPressedThisFrame && gameManager != null) gameManager.PreviousLevel();
            }

            if (IsDesktopMode && autoFrameDesktopCamera)
                UpdateDesktopCamera();
        }

        private void UpdateDesktopCamera()
        {
            if (_cam == null) return;
            if (_menu == null) _menu = FindObjectOfType<CogsMenuController>();
            if (_menu == null || !_menu.IsRunning) return;

            string screenKey = _menu.CurrentScreenKey;
            bool isGameplay = _menu.IsGameplayScreen;

            if (screenKey != _lastScreenKey)
            {
                _lastScreenKey = screenKey;
                _screenPoseCaptured = false;
                if (!isGameplay)
                {
                    _gameplayCameraLocked = false;
                    // If we visited this menu screen before, begin lerping toward its settled pose immediately
                    if (_cachedScreenPoses.TryGetValue(screenKey, out var cached))
                    {
                        _targetCamPos = cached.pos;
                        _targetCamRot = cached.rot;
                        _hasTargetPose = true;
                        _screenPoseCaptured = true;
                    }
                }
                else
                {
                    // Re-evaluate once for gameplay when entering Hud/Pause
                    if (puzzleBoard == null || puzzleBoard.CurrentPuzzle != _framedPuzzle)
                    {
                        _hasFrozenPuzzleBounds = false;
                        _gameplayCameraLocked = false;
                    }
                }
            }

            if (isGameplay)
            {
                // Detect level change while staying in gameplay
                if (puzzleBoard != null && puzzleBoard.CurrentPuzzle != null && puzzleBoard.CurrentPuzzle != _framedPuzzle)
                {
                    _framedPuzzle = puzzleBoard.CurrentPuzzle;
                    _hasFrozenPuzzleBounds = TryComputePuzzleBounds(out _frozenPuzzleBounds);
                    _gameplayCameraLocked = false;
                }

                // Wait until all HUD/iris motion stops, then lock the gameplay camera target once
                // so zooming/rotating the puzzle during play NEVER moves the camera.
                if (!_gameplayCameraLocked && !_menu.IsTransitioning &&
                    _menu.TryGetDesktopFocusBounds(_hasFrozenPuzzleBounds, _frozenPuzzleBounds, out Bounds b, out float pad))
                {
                    ComputeFramingPose(b, pad * paddingMultiplier, out _targetCamPos, out _targetCamRot);
                    _hasTargetPose = true;
                    if (_hasFrozenPuzzleBounds)
                        _gameplayCameraLocked = true;
                }
            }
            else if (!_screenPoseCaptured && !_menu.IsTransitioning)
            {
                // All menu motion has stopped: sample settled bounds once, cache, and lerp cleanly
                if (_menu.TryGetDesktopFocusBounds(false, default, out Bounds b, out float pad))
                {
                    ComputeFramingPose(b, pad * paddingMultiplier, out _targetCamPos, out _targetCamRot);
                    _cachedScreenPoses[screenKey] = (_targetCamPos, _targetCamRot);
                    _hasTargetPose = true;
                    _screenPoseCaptured = true;
                }
            }

            if (_hasTargetPose)
            {
                float t = 1f - Mathf.Exp(-cameraLerpSpeed * Time.deltaTime);
                _cam.transform.position = Vector3.Lerp(_cam.transform.position, _targetCamPos, t);
                _cam.transform.rotation = Quaternion.Slerp(_cam.transform.rotation, _targetCamRot, t);
            }
        }

        private bool TryComputePuzzleBounds(out Bounds bounds)
        {
            bounds = default;
            if (puzzleBoard == null) return false;
            var renderers = puzzleBoard.GetComponentsInChildren<MeshRenderer>(false);
            if (renderers == null || renderers.Length == 0) return false;
            bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return bounds.size.sqrMagnitude > 1e-4f;
        }

        private void ComputeFramingPose(Bounds bounds, float padding, out Vector3 pos, out Quaternion rot)
        {
            Vector3 center = bounds.center;
            float halfH = Mathf.Max(0.1f, bounds.extents.y * padding);
            float halfW = Mathf.Max(0.1f, bounds.extents.x * padding);
            float tanHalfV = Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanHalfH = tanHalfV * Mathf.Max(0.5f, _cam.aspect);
            float dist = Mathf.Max(halfH / tanHalfV, halfW / tanHalfH);
            pos = new Vector3(center.x, center.y, bounds.min.z - dist);
            rot = Quaternion.LookRotation((center - pos).normalized, Vector3.up);
        }
    }
}
