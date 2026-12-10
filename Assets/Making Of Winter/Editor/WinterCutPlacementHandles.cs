using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace MakingOfWinter.Editor
{
    /// <summary>
    /// Scene view handles for re-placing characters per cut. Dragging writes into the placements
    /// of the Maya take clip under the Timeline playhead, so the change only affects that cut.
    /// </summary>
    [InitializeOnLoad]
    internal static class WinterCutPlacementHandles
    {
        private const string TimelinePath = "Assets/Making Of Winter/Work/Making Of Winter.playable";
        private const string MenuPath = "Tools/Making Of Winter/Cut Placement Handles";
        private const string Preference = "MakingOfWinter.CutPlacementHandles";
        private static readonly string[] CastPaths = { "Vanellope:Group", "Adorabeezle:Group" };

        private static bool enabled = EditorPrefs.GetBool(Preference, true);
        private static GUIStyle labelStyle;
        private static string dragKey;
        private static Quaternion dragTurn = Quaternion.identity;

        static WinterCutPlacementHandles()
        {
            SceneView.duringSceneGui += Draw;
            Undo.undoRedoPerformed += Rebuild;
        }

        [MenuItem(MenuPath)]
        private static void Toggle()
        {
            enabled = !enabled;
            EditorPrefs.SetBool(Preference, enabled);
            SceneView.RepaintAll();
        }

        [MenuItem(MenuPath, true)]
        private static bool ValidateToggle()
        {
            Menu.SetChecked(MenuPath, enabled);
            return true;
        }

        private static PlayableDirector WinterDirector()
        {
            var director = TimelineEditor.inspectedDirector;
            return director != null && director.playableGraph.IsValid() &&
                director.playableAsset is TimelineAsset timeline && AssetDatabase.GetAssetPath(timeline) == TimelinePath
                    ? director : null;
        }

        private static void Rebuild()
        {
            if (WinterDirector() == null)
                return;
            TimelineEditor.Refresh(RefreshReason.ContentsModified);
            SceneView.RepaintAll();
        }

        private static void Draw(SceneView view)
        {
            if (!enabled || EditorApplication.isPlayingOrWillChangePlaymode || WinterDirector() is not { } director)
                return;

            labelStyle ??= new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = Color.white } };
            var timeline = (TimelineAsset)director.playableAsset;
            double time = director.time;
            var cuts = new List<string>();
            foreach (var track in timeline.GetOutputTracks().OfType<MayaTakeTrack>())
            {
                var clip = track.muted ? null : track.GetClips().FirstOrDefault(c => time >= c.start && time < c.end);
                if (clip?.asset is not MayaTakePlayable cut || director.GetGenericBinding(track) is not MayaTakePlayer player ||
                    player.VisibleTake == null)
                    continue;
                cuts.Add(clip.displayName);
                foreach (var path in Paths(cut, player))
                    DrawHandle(director, cut, player, path);
            }

            if (cuts.Count == 0)
                return;
            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(10, 10, 360, 60));
            GUILayout.Label("Cut: " + string.Join(" + ", cuts) +
                "\nW: move + yellow ring turns · E: full rotation · this cut only, Ctrl+Z undoes.", EditorStyles.helpBox);
            GUILayout.EndArea();
            Handles.EndGUI();
        }

        private static IEnumerable<string> Paths(MayaTakePlayable cut, MayaTakePlayer player)
        {
            var existing = (cut.placements ?? new MayaPlacement[0]).Select(p => p.path).ToList();
            return existing.Concat(CastPaths.Where(path => !existing.Contains(path) && player.VisibleTake.transform.Find(path) != null));
        }

        private static void DrawHandle(PlayableDirector director, MayaTakePlayable cut, MayaTakePlayer player, string path)
        {
            var target = string.IsNullOrEmpty(path) ? player.VisibleTake.transform : player.VisibleTake.transform.Find(path);
            if (target == null)
                return;

            var anchor = Anchor(target);
            float size = HandleUtility.GetHandleSize(anchor);
            Handles.Label(anchor + Vector3.up * size * 1.3f, string.IsNullOrEmpty(path) ? "Whole take" : path.Replace(":Group", ""), labelStyle);

            // Rotation handles report the whole turn since the drag began, so only the change since last frame is applied.
            string handle = player.name + "/" + path;
            if (GUIUtility.hotControl == 0 || dragKey != handle)
                dragTurn = Quaternion.identity;
            var held = dragKey == handle ? dragTurn : Quaternion.identity;

            EditorGUI.BeginChangeCheck();
            var moved = anchor;
            Quaternion turned;
            if (Tools.current == Tool.Rotate)
                turned = Handles.RotationHandle(held, anchor);
            else
            {
                moved = Handles.PositionHandle(anchor, Quaternion.identity);
                Handles.color = new Color(1, .85f, .2f);
                turned = Handles.Disc(held, anchor, Vector3.up, size * 1.3f, false, 0);
            }
            if (!EditorGUI.EndChangeCheck())
                return;
            dragKey = handle;
            dragTurn = turned;
            turned *= Quaternion.Inverse(held);

            Undo.RecordObject(cut, "Re-place " + path + " in cut");

            // When the whole take turns during the cut, an offset inside it would swing around the take's
            // pivot. Moving the whole take instead keeps the character turning on the spot it was placed.
            var whole = string.IsNullOrEmpty(path) ? null : cut.placements?.FirstOrDefault(p => string.IsNullOrEmpty(p.path));
            if (whole?.keys != null && whole.keys.Any(k => Quaternion.Angle(Quaternion.Euler(k.euler), Quaternion.Euler(whole.keys[0].euler)) > .5f))
            {
                var takeParent = player.VisibleTake.transform.parent;
                var takeShift = takeParent != null ? takeParent.InverseTransformVector(moved - anchor) : moved - anchor;
                for (int i = 0; i < whole.keys.Length; i++)
                    whole.keys[i].position += takeShift;
                moved = anchor;
                if (Quaternion.Angle(turned, Quaternion.identity) < .001f)
                {
                    EditorUtility.SetDirty(cut);
                    director.Evaluate();
                    return;
                }
            }

            var placement = cut.placements?.FirstOrDefault(p => p.path == path);
            if (placement?.keys == null || placement.keys.Length == 0)
            {
                // First edit of this target in this cut: add a neutral key, then let the next drag frame move it.
                var placements = (cut.placements ?? new MayaPlacement[0]).Where(p => p.path != path).ToList();
                placements.Add(new MayaPlacement { path = path, keys = new[] { new MayaPlacementKey() } });
                cut.placements = placements.ToArray();
                EditorUtility.SetDirty(cut);
                TimelineEditor.Refresh(RefreshReason.ContentsModified);
                return;
            }
            if (!player.TryGetPlacementOrigin(path, out var origin, out _))
                return;

            var parent = target.parent;
            var parentRotation = parent != null ? parent.rotation : Quaternion.identity;
            var center = parent != null ? parent.InverseTransformPoint(anchor) : anchor;
            var shift = parent != null ? parent.InverseTransformVector(moved - anchor) : moved - anchor;
            var spin = Quaternion.Inverse(parentRotation) * turned * parentRotation;

            // Shift and turn every key about the character's feet, so authored motion inside the cut is kept.
            for (int i = 0; i < placement.keys.Length; i++)
            {
                var key = placement.keys[i];
                var rotation = Quaternion.Euler(key.euler);
                var newRotation = spin * rotation;
                var local = origin + key.position - rotation * placement.pivot;
                var newLocal = center + spin * (local - center) + shift;
                key.position = newLocal - origin + newRotation * placement.pivot;
                key.euler = newRotation.eulerAngles;
                placement.keys[i] = key;
            }
            EditorUtility.SetDirty(cut);
            director.Evaluate();
        }

        private static Vector3 Anchor(Transform target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !r.forceRenderingOff).ToArray();
            if (renderers.Length == 0)
                return target.position;
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1))
                bounds.Encapsulate(renderer.bounds);
            return new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        }
    }
}
