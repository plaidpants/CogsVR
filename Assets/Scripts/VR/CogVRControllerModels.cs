using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// References to the Meta XR Core SDK's controller models (Packages/com.meta.xr.sdk.core/Meshes),
    /// kept in Resources so they ship in the build. Filled in by the editor
    /// (CogVRControllerModelsSync); the models themselves stay in the Meta package.
    /// </summary>
    public class CogVRControllerModels : ScriptableObject
    {
        public const string ResourceName = "CogVRControllerModels";

        public GameObject quest2Left, quest2Right;
        public GameObject touchPlusLeft, touchPlusRight;
        public GameObject touchProLeft, touchProRight;
        public GameObject quest1Left, quest1Right;

        public RuntimeAnimatorController quest2LeftAnim, quest2RightAnim;
        public RuntimeAnimatorController touchPlusLeftAnim, touchPlusRightAnim;
        public RuntimeAnimatorController touchProLeftAnim, touchProRightAnim;
        public RuntimeAnimatorController quest1LeftAnim, quest1RightAnim;

        public RuntimeAnimatorController GetAnimation(CogVRControllerModel model, bool left)
        {
            switch (model)
            {
                case CogVRControllerModel.Quest2: return left ? quest2LeftAnim : quest2RightAnim;
                case CogVRControllerModel.Quest3TouchPlus: return left ? touchPlusLeftAnim : touchPlusRightAnim;
                case CogVRControllerModel.QuestProTouchPro: return left ? touchProLeftAnim : touchProRightAnim;
                case CogVRControllerModel.Quest1: return left ? quest1LeftAnim : quest1RightAnim;
                default: return null;
            }
        }

        public GameObject Get(CogVRControllerModel model, bool left)
        {
            switch (model)
            {
                case CogVRControllerModel.Quest2: return left ? quest2Left : quest2Right;
                case CogVRControllerModel.Quest3TouchPlus: return left ? touchPlusLeft : touchPlusRight;
                case CogVRControllerModel.QuestProTouchPro: return left ? touchProLeft : touchProRight;
                case CogVRControllerModel.Quest1: return left ? quest1Left : quest1Right;
                default: return null;
            }
        }

        private static CogVRControllerModels _loaded;
        private static bool _tried;

        public static CogVRControllerModels Load()
        {
            if (!_tried || _loaded == null)
            {
                _tried = true;
                _loaded = Resources.Load<CogVRControllerModels>(ResourceName);
            }
            return _loaded;
        }
    }
}
