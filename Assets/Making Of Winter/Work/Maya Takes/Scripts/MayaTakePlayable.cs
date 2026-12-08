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
        [Tooltip("Take-frame spans whose motion is evened out by blending neighbouring frames (radius in frames).")]
        public MayaSmoothing[] smoothing;
        [Tooltip("Skin hidden where clothes cover it on the take's first frame, so it cannot poke through them later.")]
        public MayaCoveredSkin[] coveredSkin;
        [Tooltip("Hide the characters' scalps in this take, so skin shows where the hair is thin instead of the dark scalp.")]
        public bool hideScalps;
        [Tooltip("Per-character speed and looping inside this take (FBX takes), e.g. to quicken one character's motion.")]
        public MayaActorTiming[] actorTiming;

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
    public struct MayaSmoothing
    {
        [Tooltip("First and last take frame; the blend eases in and out at these ends.")]
        public int from;
        public int to;
        [Tooltip("How many frames on each side are blended in.")]
        [Min(1)] public int radius;
    }

    [Serializable]
    public struct MayaActorTiming
    {
        [Tooltip("Part of the FBX actor's path, e.g. Vanellope.")]
        public string actor;
        [Tooltip("Speed on top of the clip's own speed.")]
        [Min(.01f)] public float speed;
        [Tooltip("Loop the actor's motion from frame 0 to Loop End.")]
        public bool loop;
        [Min(1)] public int loopEnd;
        [Tooltip("Frames before Loop End that ease into the first pose, so the loop does not jump.")]
        [Min(0)] public int crossfade;
    }

    [Serializable]
    public struct MayaCoveredSkin
    {
        [Tooltip("Path under the take, e.g. Adorabeezle:Group/Adorabeezle FBX/Adorabeezle:Portable_new_Body_A_C.")]
        public string skin;
        [Tooltip("Paths of the clothes over it.")]
        public string[] clothes;
        [Tooltip("How far out from the skin the clothes may sit and still count as covering it.")]
        [Min(0)] public float reach;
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
