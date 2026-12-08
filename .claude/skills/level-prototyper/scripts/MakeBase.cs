// Level Prototyper: one-time creation of Assets/Scenes/Prototypes/_PrototypeBase.unity.
// Copies "Testable Core", swaps its old player for the current Player prefab, strips the
// old level geometry, and makes sure a camera exists. Luke must play it once to verify.
// Run with: unity command script eval --file .claude/skills/level-prototyper/scripts/MakeBase.cs
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

const string Source = "Assets/Scenes/Miscellaneous/Testing Scenes/Testable Core.unity";
const string BasePath = "Assets/Scenes/Prototypes/_PrototypeBase.unity";
const string PlayerPrefab = "Assets/Player/Player.prefab";
const string CameraPrefab = "Assets/Managers/Prefabs/CameraDirector.prefab";

string Run()
{
    if (EditorApplication.isPlayingOrWillChangePlaymode) return "ERROR PLAYING: stop Play mode first";
    for (int i = 0; i < SceneManager.sceneCount; i++)
        if (SceneManager.GetSceneAt(i).isDirty) return "ERROR DIRTY: unsaved changes in " + SceneManager.GetSceneAt(i).path;
    if (File.Exists(BasePath)) return "ERROR EXISTS: " + BasePath + " already exists; delete it first to rebuild";

    Directory.CreateDirectory("Assets/Scenes/Prototypes");
    AssetDatabase.Refresh();
    if (!AssetDatabase.CopyAsset(Source, BasePath)) return "ERROR COPY_FAILED";
    var scene = EditorSceneManager.OpenScene(BasePath, OpenSceneMode.Single);
    var log = new List<string>();

    foreach (var go in scene.GetRootGameObjects())
    {
        if (go.name == "Player" || go.name == "Level Design")
        {
            log.Add("removed " + go.name);
            Object.DestroyImmediate(go);
        }
    }

    var player = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab), scene);
    player.name = "Player";
    player.transform.position = new Vector3(0f, 1f, 0f);
    log.Add("added Player prefab");

    bool hasCamera = scene.GetRootGameObjects().Any(g => g.GetComponentInChildren<Camera>(true) != null);
    if (!hasCamera)
    {
        var cam = AssetDatabase.LoadAssetAtPath<GameObject>(CameraPrefab);
        if (cam != null) { PrefabUtility.InstantiatePrefab(cam, scene); log.Add("added CameraDirector (no camera left)"); }
        else log.Add("WARNING no camera and CameraDirector prefab missing");
    }

    EditorSceneManager.SaveScene(scene);
    return "OK " + BasePath + " | " + string.Join("; ", log) +
           " | roots: " + string.Join(", ", scene.GetRootGameObjects().Select(g => g.name));
}

Run()
