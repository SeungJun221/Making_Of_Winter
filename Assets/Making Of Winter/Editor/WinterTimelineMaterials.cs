using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MakingOfWinter.Editor
{
    [InitializeOnLoad]
    internal static class WinterTimelineMaterials
    {
        private static readonly HashSet<MayaTakePlayable> editedClips = new();
        private static bool saveQueued;

        static WinterTimelineMaterials()
        {
            Undo.postprocessModifications += CaptureInspectorEdits;
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorSceneManager.sceneSaving += CaptureScene;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += SaveEditedClips;
        }

        private static UndoPropertyModification[] CaptureInspectorEdits(UndoPropertyModification[] modifications)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return modifications;

            var renderers = new HashSet<Renderer>();
            foreach (var modification in modifications)
            {
                var change = modification.currentValue;
                if (change?.target is Renderer renderer &&
                    change.propertyPath.StartsWith("m_Materials", StringComparison.Ordinal))
                    renderers.Add(renderer);
            }
            foreach (var renderer in renderers)
            {
                if (renderer == null || EditorSceneManager.IsPreviewSceneObject(renderer.gameObject))
                    continue;
                var player = renderer.GetComponentInParent<MayaTakePlayer>(true);
                if (player == null || player.VisibleTake == null ||
                    !renderer.transform.IsChildOf(player.VisibleTake.transform))
                    continue;
                CapturePlayer(player, renderer);
            }
            return modifications;
        }

        private static void CaptureScene(Scene scene, string path)
        {
            if (Application.isPlaying || EditorSceneManager.IsPreviewScene(scene))
                return;
            foreach (var player in Players(scene))
                CapturePlayer(player);
        }

        private static void CapturePlayer(MayaTakePlayer player, Renderer changed = null)
        {
            var clip = player.ActiveTimelineClip;
            if (clip == null || !EditorUtility.IsPersistent(clip) || player.VisibleTake == null)
                return;

            var layout = clip.take.layout;
            var originals = layout.GetComponentsInChildren<Renderer>(true).ToDictionary(
                renderer => MayaTakeMaterialOverride.RendererPath(layout.transform, renderer));
            var assignments = clip.materialOverrides?.ToList() ?? new List<MayaTakeMaterialOverride>();
            bool dirty = false;
            var visible = player.VisibleTake;
            var renderers = changed != null ? new[] { changed } : visible.GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            {
                var path = MayaTakeMaterialOverride.RendererPath(visible.transform, renderer);
                if (!originals.TryGetValue(path, out var original))
                    continue;
                var materials = renderer.sharedMaterials;
                if (materials.Any(material => material != null && !EditorUtility.IsPersistent(material)))
                    continue;

                int index = assignments.FindIndex(assignment => assignment.rendererPath == path);
                if (index >= 0 && materials.SequenceEqual(assignments[index].materials))
                    continue;
                if (materials.SequenceEqual(original.sharedMaterials))
                {
                    if (index < 0)
                        continue;
                    assignments.RemoveAt(index);
                }
                else
                {
                    var assignment = new MayaTakeMaterialOverride { rendererPath = path, materials = materials };
                    if (index < 0)
                        assignments.Add(assignment);
                    else
                        assignments[index] = assignment;
                }
                dirty = true;
            }
            if (!dirty)
                return;

            Undo.RegisterCompleteObjectUndo(clip, "Change Timeline Shot Materials");
            clip.materialOverrides = assignments.ToArray();
            EditorUtility.SetDirty(clip);
            editedClips.Add(clip);
            QueueSave();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode)
                return;
            Undo.FlushUndoRecordObjects();
            for (int index = 0; index < SceneManager.sceneCount; index++)
                CaptureScene(SceneManager.GetSceneAt(index), null);
            SaveEditedClips();
        }

        private static void OnUndoRedo()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                foreach (var player in Players(SceneManager.GetSceneAt(index)))
                    player.RefreshTimelineMaterials(restoreDefaults: true);
            }
            QueueSave();
            SceneView.RepaintAll();
        }

        private static IEnumerable<MayaTakePlayer> Players(Scene scene)
        {
            if (!scene.isLoaded || EditorSceneManager.IsPreviewScene(scene))
                yield break;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var player in root.GetComponentsInChildren<MayaTakePlayer>())
                    yield return player;
            }
        }

        private static void QueueSave()
        {
            if (saveQueued)
                return;
            saveQueued = true;
            EditorApplication.delayCall += SaveEditedClips;
        }

        private static void SaveEditedClips()
        {
            EditorApplication.delayCall -= SaveEditedClips;
            saveQueued = false;
            editedClips.RemoveWhere(clip => clip == null);
            foreach (var clip in editedClips)
                AssetDatabase.SaveAssetIfDirty(clip);
        }
    }
}
