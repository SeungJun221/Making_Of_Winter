using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    [TrackClipType(typeof(MayaTakePlayable))]
    [TrackBindingType(typeof(MayaTakePlayer))]
    [TrackColor(0.27f, 0.52f, 0.63f)]
    public sealed class MayaTakeTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject owner, int inputCount)
        {
            return ScriptPlayable<MayaTakeMixer>.Create(graph, inputCount);
        }
    }

    internal sealed class MayaTakeMixer : PlayableBehaviour
    {
        private MayaTakePlayer player;
        private MayaTakeClip previous;

        public override void ProcessFrame(Playable mixer, FrameData info, object playerData)
        {
            player = playerData as MayaTakePlayer;
            if (player == null)
                return;
            player.BeginTimelineSample(mixer.GetGraph());
            for (int index = 0; index < mixer.GetInputCount(); index++)
            {
                if (mixer.GetInputWeight(index) <= 0)
                    continue;
                var input = (ScriptPlayable<MayaTakeClip>)mixer.GetInput(index);
                var clip = input.GetBehaviour();
                var source = clip.take;
                if (source != null)
                {
                    if (clip != previous)
                        player.ResetPlacement();
                    var seconds = Mathf.Max(0, (float)input.GetTime());
                    if (clip.reverse)
                    {
                        var hold=clip.reverseHoldFrames/source.framesPerSecond;
                        seconds=Mathf.Max(0,(source.frameCount-1)/source.framesPerSecond-Mathf.Max(0,seconds-hold));
                    }
                    int frame = Mathf.RoundToInt(seconds * source.framesPerSecond);
                    if (clip.loop && source.frameCount > 1)
                        frame %= source.frameCount - 1;
                    player.SetActorTiming(clip.source != null ? clip.source.actorTiming : null);
                    player.Sample(source, frame, clip.source != null ? clip.source.smoothing : null);
                    player.HideCoveredSkin(clip.source != null ? clip.source.coveredSkin : null);
                    player.HideScalps(clip.source != null && clip.source.hideScalps);
                    player.ApplyPlacement(clip.placements, seconds);
                    player.ApplyActorControls();
                    player.SampleEnvironment();
                    previous = clip;
                }
                return;
            }
            previous = null;
            player.ShowGap();
            player.SampleEnvironment();
        }

        public override void OnGraphStop(Playable mixer) => RestorePreview();

        public override void OnPlayableDestroy(Playable mixer) => RestorePreview();

        private void RestorePreview()
        {
            if (player != null)
            {
                player.ResetPlacement();
                player.RefreshEditorPreview();
                player = null;
            }
            previous = null;
        }
    }
}
