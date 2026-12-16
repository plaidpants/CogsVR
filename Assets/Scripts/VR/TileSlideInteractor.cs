using CogVR.Simulation;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace CogVR.VR
{
    /// <summary>
    /// VR interactor for individual Cogs tiles. Supports XR Ray click and Direct hand poke/select.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class TileSlideInteractor : XRSimpleInteractable
    {
        private PuzzleBoard _board;
        private TileInstance _tile;

        public void Bind(PuzzleBoard board, TileInstance tile)
        {
            _board = board;
            _tile = tile;
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            if (_board == null || _tile == null)
                return;

            // Compute preferred slide direction from raycast hit point (or direct hand attach point)
            SlideDirection? preferred = null;
            if (args.interactorObject is XRRayInteractor rayInteractor &&
                rayInteractor.TryGetCurrent3DRaycastHit(out RaycastHit hit))
            {
                Vector3 localHit = _tile.transform.InverseTransformPoint(hit.point);
                if (Mathf.Abs(localHit.x) > Mathf.Abs(localHit.z) && Mathf.Abs(localHit.x) > 0.01f)
                    preferred = localHit.x > 0 ? SlideDirection.Left : SlideDirection.Right;
                else if (Mathf.Abs(localHit.z) > 0.01f)
                    preferred = localHit.z > 0 ? SlideDirection.Down : SlideDirection.Up;
            }
            else if (args.interactorObject is XRBaseInteractor baseInteractor)
            {
                Vector3 localHit = _tile.transform.InverseTransformPoint(baseInteractor.GetAttachTransform(this).position);
                if (Mathf.Abs(localHit.x) > Mathf.Abs(localHit.z) && Mathf.Abs(localHit.x) > 0.01f)
                    preferred = localHit.x > 0 ? SlideDirection.Left : SlideDirection.Right;
                else if (Mathf.Abs(localHit.z) > 0.01f)
                    preferred = localHit.z > 0 ? SlideDirection.Down : SlideDirection.Up;
            }

            if (_board.TrySlideTile(_tile, preferred))
            {
                if (args.interactorObject is XRBaseControllerInteractor controllerInteractor)
                    controllerInteractor.SendHapticImpulse(0.35f, 0.06f);
            }
        }
    }
}
