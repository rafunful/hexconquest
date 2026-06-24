using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// One-shot: creates a 3D Universal (Forward) renderer asset and repoints the URP pipeline
/// asset's renderer list at it, so directional lighting + depth/normals (outline) work.
/// The project shipped on the 2D Renderer, which can't light 3D meshes.
/// Invoke: Unity -batchmode -executeMethod SwitchToForwardRenderer.Run
/// </summary>
public static class SwitchToForwardRenderer
{
    public static void Run()
    {
        const string rendererPath = "Assets/Settings/ForwardRenderer.asset";

        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
        if (data == null)
        {
            if (!Directory.Exists("Assets/Settings")) Directory.CreateDirectory("Assets/Settings");
            data = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(data, rendererPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[SwitchRenderer] created " + rendererPath);
        }
        else Debug.Log("[SwitchRenderer] reusing existing " + rendererPath);

        var urp = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset
               ?? AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/UniversalRP.asset");
        if (urp == null) { Debug.LogError("[SwitchRenderer] URP asset not found"); EditorApplication.Exit(1); return; }

        var so   = new SerializedObject(urp);
        var list = so.FindProperty("m_RendererDataList");
        if (list == null || list.arraySize == 0) { Debug.LogError("[SwitchRenderer] m_RendererDataList missing"); EditorApplication.Exit(1); return; }

        list.GetArrayElementAtIndex(0).objectReferenceValue = data;
        var def = so.FindProperty("m_DefaultRendererIndex");
        if (def != null) def.intValue = 0;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(urp);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[SwitchRenderer] URP renderer[0] -> ForwardRenderer. Done.");
    }
}
