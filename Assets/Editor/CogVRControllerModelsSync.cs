using CogVR.VR;
using UnityEditor;
using UnityEngine;

namespace CogVR.EditorTools
{
    /// <summary>
    /// Keeps Assets/Resources/CogVRControllerModels.asset pointing at the Meta XR Core SDK's
    /// controller models, so the game can load them at runtime. Runs whenever scripts reload;
    /// the asset holds references only, none of Meta's data.
    /// </summary>
    [InitializeOnLoad]
    internal static class CogVRControllerModelsSync
    {
        private const string AssetPath = "Assets/Resources/" + CogVRControllerModels.ResourceName + ".asset";
        private const string Meshes = "Packages/com.meta.xr.sdk.core/Meshes/";

        static CogVRControllerModelsSync()
        {
            EditorApplication.delayCall += Sync;
        }

        [MenuItem("CogVR/Refresh Controller Models")]
        private static void Sync()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            var models = AssetDatabase.LoadAssetAtPath<CogVRControllerModels>(AssetPath);
            bool created = false;
            if (models == null)
            {
                if (Load("OculusTouchForQuest2/OculusTouchForQuest2_Left.fbx") == null)
                    return;   // the Meta package isn't installed (yet)
                models = ScriptableObject.CreateInstance<CogVRControllerModels>();
                created = true;
            }

            bool changed = false;
            changed |= Set(ref models.quest2Left, "OculusTouchForQuest2/OculusTouchForQuest2_Left.fbx");
            changed |= Set(ref models.quest2Right, "OculusTouchForQuest2/OculusTouchForQuest2_Right.fbx");
            changed |= Set(ref models.touchPlusLeft, "MetaQuestTouchPlus/MetaQuestTouchPlus_Left.fbx");
            changed |= Set(ref models.touchPlusRight, "MetaQuestTouchPlus/MetaQuestTouchPlus_Right.fbx");
            changed |= Set(ref models.touchProLeft, "MetaQuestTouchPro/MetaQuestTouchPro_Left.fbx");
            changed |= Set(ref models.touchProRight, "MetaQuestTouchPro/MetaQuestTouchPro_Right.fbx");
            changed |= Set(ref models.quest1Left, "OculusTouchForQuestAndRiftS/OculusTouchForQuestAndRiftS_Left.fbx");
            changed |= Set(ref models.quest1Right, "OculusTouchForQuestAndRiftS/OculusTouchForQuestAndRiftS_Right.fbx");
            changed |= Set(ref models.quest2LeftAnim, "OculusTouchForQuest2/Animation/OculusTouchQuest2LeftAnimation.controller");
            changed |= Set(ref models.quest2RightAnim, "OculusTouchForQuest2/Animation/OculusTouchQuest2RightAnimation.controller");
            changed |= Set(ref models.touchPlusLeftAnim, "MetaQuestTouchPlus/Animation/MetaQuestTouchPlusLeftAnimation.controller");
            changed |= Set(ref models.touchPlusRightAnim, "MetaQuestTouchPlus/Animation/MetaQuestTouchPlusRightAnimation.controller");
            changed |= Set(ref models.touchProLeftAnim, "MetaQuestTouchPro/Animation/MetaQuestTouchProLeftAnimation.controller");
            changed |= Set(ref models.touchProRightAnim, "MetaQuestTouchPro/Animation/MetaQuestTouchProRightAnimation.controller");
            changed |= Set(ref models.quest1LeftAnim, "OculusTouchForQuestAndRiftS/Animation/OculusTouchQuestAndRiftSLeftAnimation.controller");
            changed |= Set(ref models.quest1RightAnim, "OculusTouchForQuestAndRiftS/Animation/OculusTouchQuestAndRiftSRightAnimation.controller");

            if (created)
            {
                AssetDatabase.CreateAsset(models, AssetPath);
                AssetDatabase.SaveAssets();
                Debug.Log("[CogVR] Created " + AssetPath + " (Meta controller models).");
            }
            else if (changed)
            {
                EditorUtility.SetDirty(models);
                AssetDatabase.SaveAssets();
            }
        }

        private static GameObject Load(string rel) => AssetDatabase.LoadAssetAtPath<GameObject>(Meshes + rel);

        private static bool Set<T>(ref T field, string rel) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Meshes + rel);
            if (asset == null || field == asset) return false;
            field = asset;
            return true;
        }
    }
}
