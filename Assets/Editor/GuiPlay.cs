using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Opens the scene and ENTERS PLAY MODE in the GUI editor, with NO scripted automation,
/// so an external operator can drive the live game with the real mouse for UX auditing.
/// Invoke (GUI, NOT -batchmode): Unity -projectPath ... -executeMethod GuiPlay.Run
/// </summary>
public static class GuiPlay
{
    public static void Run()
    {
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions =
            EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        EditorApplication.EnterPlaymode();
        // Editor stays open and playing; no Exit — operator drives it.
    }
}
