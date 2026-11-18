using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

/// <summary>Inspector for <see cref="MossMask"/>: resolution, what's painted, and quick buttons.</summary>
[CustomEditor(typeof(MossMask))]
[CanEditMultipleObjects]
public class MossMaskEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty("spritePixelsPerCell"));
        serializedObject.ApplyModifiedProperties();

        if (targets.Length == 1)
        {
            var mask = (MossMask)target;
            EditorGUILayout.LabelField("Painted", mask.IsPainted ? $"{mask.Width} x {mask.Height} cells" : "nothing yet");
        }

        EditorGUILayout.Space();
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Paint with Moss Brush"))
                ToolManager.SetActiveTool<MossBrushTool>();

            if (GUILayout.Button("Clear"))
            {
                foreach (Object t in targets)
                {
                    var mask = (MossMask)t;
                    Undo.RecordObject(mask, "Clear Moss");
                    mask.Clear();
                    if (PrefabUtility.IsPartOfPrefabInstance(mask))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(mask);
                }
                SceneView.RepaintAll();
            }
        }
    }
}
