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

        private Camera _cam;
        private MechanicalUiButton _heldButton;
        private MechanicalUiButton _hoverButton;

        private void Start()
        {
            if (puzzleBoard == null) puzzleBoard = FindObjectOfType<PuzzleBoard>();
            if (gameManager == null) gameManager = FindObjectOfType<CogVRGameManager>();
            _cam = Camera.main;

            bool noVR = forceNoVR || HasNoVRFlag() || !XRSettings.isDeviceActive;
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
                    _cam.transform.position = new Vector3(-0.28f, 1.24f, -0.95f);
                    if (puzzleBoard != null)
                        _cam.transform.LookAt(puzzleBoard.transform.position + new Vector3(-0.28f, 0.02f, 0f));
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

            // Scroll wheel: move board closer/farther
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f && !PuzzleBoard.ClockHeld)
            {
                Vector3 dir = (puzzleBoard.transform.position - _cam.transform.position).normalized;
                puzzleBoard.transform.position += dir * (-Mathf.Sign(scroll) * zoomSpeed);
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
        }
    }
}
