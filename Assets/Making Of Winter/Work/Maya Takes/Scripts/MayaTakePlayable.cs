using System;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    [Serializable]
    public sealed class MayaTakePlayable : PlayableAsset, ITimelineClipAsset
    {
        public MayaTakeAsset take;
        public bool loopPerformance;
        public bool reversePerformance;
        [Min(0)] public int reverseHoldFrames;
        public MayaPlacement[] placements;

        public ClipCaps clipCaps => ClipCaps.ClipIn | ClipCaps.SpeedMultiplier | (loopPerformance ? ClipCaps.Looping : ClipCaps.None);

        public override double duration => take == null ? base.duration : take.frameCount / (double)take.framesPerSecond;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            var playable = ScriptPlayable<MayaTakeClip>.Create(graph);
            playable.GetBehaviour().take = take;
            playable.GetBehaviour().loop = loopPerformance;
            playable.GetBehaviour().reverse = reversePerformance;
            playable.GetBehaviour().reverseHoldFrames = reverseHoldFrames;
            playable.GetBehaviour().source = this;
            return playable;
        }
    }

    internal sealed class MayaTakeClip : PlayableBehaviour
    {
        public MayaTakeAsset take;
        public bool loop;
        public bool reverse;
        public int reverseHoldFrames;
        public MayaTakePlayable source;
        // Read live so placement edits and undo show without rebuilding the graph.
        public MayaPlacement[] placements => source != null ? source.placements : null;
    }

    [Serializable]
    public sealed class MayaPlacement
    {
        public string path;
        public Vector3 pivot;
        public MayaPlacementKey[] keys;
    }

    [Serializable]
    public struct MayaPlacementKey
    {
        public float time;
        public Vector3 position;
        public Vector3 euler;
    }
}
