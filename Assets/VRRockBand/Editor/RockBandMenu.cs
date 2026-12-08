// VR Rock Band — editor helpers.
// Menu: VR Rock Band > Create Webcam Scene  (copies the course Gesture-basic scene, which already
//       has the MediaPipe webcam tracker set up, and adds the band)
//       VR Rock Band > Add Band To Current Scene  (e.g. a Quest/XR Origin scene)
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRRockBand.EditorTools
{
    public static class RockBandMenu
    {
        const string GestureScene = "Assets/327_CourseMaterial/05_Gesture/Gesture-basic.unity";
        const string SceneFolder = "Assets/VRRockBand/Scenes";
        const string ScenePath = SceneFolder + "/VRRockBand_Webcam.unity";

        [MenuItem("VR Rock Band/Create Webcam Scene")]
        public static void CreateWebcamScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!AssetDatabase.IsValidFolder(SceneFolder)) AssetDatabase.CreateFolder("Assets/VRRockBand", "Scenes");

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GestureScene) != null)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null) AssetDatabase.CopyAsset(GestureScene, ScenePath);
                EditorSceneManager.OpenScene(ScenePath);
            }
            else
            {
                Debug.LogWarning("Course Gesture-basic scene not found; creating an empty scene (mouse simulation only).");
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects);
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
            }
            AddBandToCurrentScene();
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
        }

        [MenuItem("VR Rock Band/Add Band To Current Scene")]
        public static void AddBandToCurrentScene()
        {
            if (Object.FindAnyObjectByType<RockBandGame>() != null)
            {
                Debug.Log("This scene already has a RockBandGame.");
                return;
            }
            var go = new GameObject("VR Rock Band");
            go.AddComponent<AudioSource>();
            go.AddComponent<RockBandSynth>();
            go.AddComponent<BandHands>();
            go.AddComponent<RockBandGame>();
            Undo.RegisterCreatedObjectUndo(go, "Add VR Rock Band");
            Selection.activeGameObject = go;
            EditorSceneManager.MarkSceneDirty(go.scene);
        }
    }
}
