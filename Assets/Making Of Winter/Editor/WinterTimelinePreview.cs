using System.Linq;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace MakingOfWinter.Editor
{
    [InitializeOnLoad]
    internal static class WinterTimelinePreview
    {
        private const string ScenePath = "Assets/Making Of Winter/Work/Making Of Winter.unity";
        private const string TimelinePath = "Assets/Making Of Winter/Work/Making Of Winter.playable";
        private const string MenuPath = "Tools/Making Of Winter/Keep Timeline Preview";
        private const string Preference = "MakingOfWinter.KeepTimelinePreview";

        private static bool enabled = EditorPrefs.GetBool(Preference, true);
        private static TimelineAsset inspected;
        private static bool isWinterTimeline;
        private static PlayableDirector previousDirector;
        private static TimelineClip previousClip;

        static WinterTimelinePreview() => EditorApplication.update += Synchronize;

        [MenuItem(MenuPath)]
        private static void Toggle()
        {
            enabled = !enabled;
            EditorPrefs.SetBool(Preference, enabled);
            previousDirector = null;
            previousClip = null;
            if (!enabled && isWinterTimeline && TimelineEditor.GetWindow() is { } window)
                window.locked = false;
        }

        [MenuItem(MenuPath, true)]
        private static bool ValidateToggle()
        {
            Menu.SetChecked(MenuPath, enabled);
            return true;
        }

        private static void Synchronize()
        {
            if (!enabled || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                return;

            var timeline = TimelineEditor.inspectedAsset;
            if (timeline != inspected)
            {
                inspected = timeline;
                isWinterTimeline = timeline != null && AssetDatabase.GetAssetPath(timeline) == TimelinePath;
                previousDirector = null;
                previousClip = null;
            }

            if (!isWinterTimeline || TimelineEditor.GetWindow() is not { } window)
                return;

            var director = TimelineEditor.inspectedDirector;
            bool needsBinding = director == null;
            if (needsBinding)
            {
                var scene = SceneManager.GetSceneByPath(ScenePath);
                if (!scene.isLoaded)
                    return;
                director = scene.GetRootGameObjects().Select(root => root.GetComponent<PlayableDirector>())
                    .FirstOrDefault(candidate => candidate != null && candidate.playableAsset == timeline);
            }

            if (director == null || !director.isActiveAndEnabled || director.playableAsset != timeline)
                return;

            var clip = TimelineEditor.selectedClip;
            if (clip?.parentTrack is not MayaTakeTrack { name: "Maya Source Takes" } track ||
                track.timelineAsset != timeline)
                clip = null;

            if (needsBinding)
                window.SetTimeline(director);
            if (!window.locked)
                window.locked = true;

            bool enteringTimeline = previousDirector != director || needsBinding;
            bool selectingCut = clip != null && (enteringTimeline || previousClip != clip);
            previousDirector = director;
            previousClip = clip;
            if (!enteringTimeline && !selectingCut)
                return;

            var controls = window.playbackControls;
            double time = controls.GetCurrentTime();
            if (selectingCut && (time < clip.start || time >= clip.end))
            {
                double frame = 1 / timeline.editorSettings.frameRate;
                controls.SetCurrentTime(clip.start + System.Math.Min(frame, clip.duration * .5));
            }

            if (selectingCut || time > 0)
            {
                TimelineEditor.Refresh(RefreshReason.SceneNeedsUpdate);
                if (director.state != PlayState.Playing)
                    director.Evaluate();
            }
        }
    }
}
