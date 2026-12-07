using UnityEditor;
using UnityEngine;

namespace MakingOfWinter.Editor
{
    [CustomEditor(typeof(MayaTakePlayer))]
    internal sealed class MayaTakePreviewEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var playback = (MayaTakePlayer)target;
            var changed = DrawDefaultInspector();
            if (playback.fallbackMap == null || Application.isPlaying)
                return;
            if (GUILayout.Button(playback.editableCast != null ? "Show Both Characters" : "Show Ski Resort Only"))
            {
                Undo.RecordObject(playback,"Change Maya scene preview");
                playback.editorPreview = null;
                playback.editorPreviewFrame = 0;
                EditorUtility.SetDirty(playback);
                changed = true;
            }
            if (changed || GUILayout.Button("Show Selected Take in Scene View"))
            {
                EditorApplication.delayCall += () =>
                {
                    if (playback == null || Application.isPlaying)
                        return;
                    playback.RefreshEditorPreview();
                    SceneView.RepaintAll();
                };
            }
        }
    }
}
