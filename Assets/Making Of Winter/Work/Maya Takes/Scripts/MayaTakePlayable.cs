using System;
using System.Collections.Generic;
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
        [HideInInspector] public MayaTakeMaterialOverride[] materialOverrides;

        public ClipCaps clipCaps => ClipCaps.ClipIn | ClipCaps.SpeedMultiplier | (loopPerformance ? ClipCaps.Looping : ClipCaps.None);

        public override double duration => take == null ? base.duration : take.frameCount / (double)take.framesPerSecond;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            var playable = ScriptPlayable<MayaTakeClip>.Create(graph);
            playable.GetBehaviour().source = this;
            playable.GetBehaviour().take = take;
            playable.GetBehaviour().loop = loopPerformance;
            playable.GetBehaviour().reverse = reversePerformance;
            playable.GetBehaviour().reverseHoldFrames = reverseHoldFrames;
            playable.GetBehaviour().placements = placements;
            return playable;
        }
    }

    internal sealed class MayaTakeClip : PlayableBehaviour
    {
        public MayaTakePlayable source;
        public MayaTakeAsset take;
        public bool loop;
        public bool reverse;
        public int reverseHoldFrames;
        public MayaPlacement[] placements;
    }

    [Serializable]
    public sealed class MayaTakeMaterialOverride
    {
        public string rendererPath;
        public Material[] materials;

        public static string RendererPath(Transform root, Renderer renderer)
        {
            var parts = new Stack<string>();
            for (var node = renderer.transform; node != root; node = node.parent)
            {
                var parent = node.parent;
                int occurrence = 0;
                for (int index = 0; index < node.GetSiblingIndex(); index++)
                {
                    if (parent.GetChild(index).name == node.name)
                        occurrence++;
                }
                parts.Push(Uri.EscapeDataString(node.name) + ":" + occurrence);
            }
            int componentIndex = Array.IndexOf(renderer.GetComponents<Renderer>(), renderer);
            return string.Join("/", parts) + "#" + componentIndex;
        }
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
