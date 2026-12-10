using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    internal static class MayaTrimBaker
    {
        [MenuItem("Making Of Winter/Bake Take Trims")]
        private static void Bake()
        {
            var players = Object.FindObjectsByType<MayaTakePlayer>(FindObjectsSortMode.None);
            var bake = players.Select(p => p.trimBake).FirstOrDefault(b => b != null);
            if (bake == null)
            {
                Debug.LogError("No Maya Take Player has a Trim Bake assigned.");
                return;
            }
            MayaTakePlayer.ForgetMarks(measureOnly: true);
            foreach (var director in Object.FindObjectsByType<PlayableDirector>(FindObjectsSortMode.None))
            {
                if (director.playableAsset is not TimelineAsset timeline)
                    continue;
                double time = director.time;
                foreach (var player in players)
                    player.Clear();
                director.RebuildGraph();
                var starts = timeline.GetOutputTracks().OfType<MayaTakeTrack>().SelectMany(t => t.GetClips())
                    .Select(c => c.start).Distinct().OrderBy(t => t);
                foreach (var start in starts)
                {
                    director.time = start + 1e-3;
                    director.Evaluate();
                }
                director.time = time;
                director.Evaluate();
            }
            Undo.RecordObject(bake, "Bake Take Trims");
            bake.entries = MayaTakePlayer.MeasuredMarks()
                .Select(m => new MayaTrimBake.Entry { key = m.Key, trims = m.Value != null, marks = m.Value })
                .OrderBy(e => e.key).ToList();
            EditorUtility.SetDirty(bake);
            AssetDatabase.SaveAssets();
            MayaTakePlayer.ForgetMarks(measureOnly: false);
            Debug.Log($"Baked {bake.entries.Count} take trims into {AssetDatabase.GetAssetPath(bake)}.");
        }
    }
}
