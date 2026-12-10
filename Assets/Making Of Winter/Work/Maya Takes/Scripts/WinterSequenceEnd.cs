using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    /// <summary>
    /// 영상 엔딩 관리.
    /// - 타임라인 길이를 "블랙아웃 시작 + blackoutSeconds" 로 맞춘다 (검정 화면 길이 고정).
    /// - 타임라인이 끝나면 재생을 종료한다 (에디터: Play 모드 종료 / 빌드: 앱 종료).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(PlayableDirector))]
    public sealed class WinterSequenceEnd : MonoBehaviour
    {
        [Tooltip("검정 화면을 만드는 블랙아웃 (powerOffAt 시점부터 검정)")]
        public WinterRecBlackout blackout;
        [Tooltip("마지막 검정 화면 유지 시간(초)")]
        [Min(0f)] public float blackoutSeconds = 2f;
        [Tooltip("타임라인이 끝나면 Play 모드를 끄거나(에디터) 앱을 종료(빌드)")]
        public bool endPlaybackWhenFinished = true;

        [Tooltip("타임라인 재생 전에 검은 화면과 무음을 유지하는 시간(초)")]
        [Min(0f)] public float openingBlackSeconds;

        PlayableDirector director;
        bool openingStarted;
        bool opening;
        bool previousAudioPause;
        double openingUntil;
        bool ended;

        PlayableDirector Director => director != null ? director : director = GetComponent<PlayableDirector>();

        void OnEnable()
        {
            ended = false;
            openingStarted = false;
        }

        void OnDisable() => FinishOpening();

        void DrawOpeningBlack(ScriptableRenderContext context, Camera camera)
        {
            if (blackout == null || blackout.gameObject != camera.gameObject)
                return;

            var target = camera.targetTexture != null
                ? new RenderTargetIdentifier(camera.targetTexture)
                : new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
            var commands = CommandBufferPool.Get("Opening black");
            commands.SetRenderTarget(target);
            commands.ClearRenderTarget(false, true, Color.black);
            context.ExecuteCommandBuffer(commands);
            CommandBufferPool.Release(commands);
            context.Submit();
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            var d = Director;
            if (d == null || d.playableAsset == null) return;

            if (!openingStarted && openingBlackSeconds > 0f)
            {
                openingStarted = true;
                opening = true;
                openingUntil = Time.timeAsDouble + openingBlackSeconds;
                previousAudioPause = AudioListener.pause;
                AudioListener.pause = true;
                RenderPipelineManager.endCameraRendering += DrawOpeningBlack;
                d.Stop();
                d.time = 0;
                return;
            }
            if (opening)
            {
                if (Time.timeAsDouble < openingUntil)
                    return;
                FinishOpening();
                d.Play();
            }

            if (!endPlaybackWhenFinished || ended) return;
            if (d.state == PlayState.Playing && d.time >= d.duration - 1e-4)
            {
                ended = true;
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
        }

        void FinishOpening()
        {
            if (!opening)
                return;
            RenderPipelineManager.endCameraRendering -= DrawOpeningBlack;
            AudioListener.pause = previousAudioPause;
            opening = false;
        }

#if UNITY_EDITOR
        void OnValidate() => UnityEditor.EditorApplication.delayCall += SyncTimelineLength;

        /// <summary>타임라인 길이를 블랙아웃 시작 + blackoutSeconds 로 맞춘다.</summary>
        [ContextMenu("Sync Timeline Length")]
        public void SyncTimelineLength()
        {
            if (this == null || blackout == null || blackout.powerOffAt < 0) return;
            if (Director == null || Director.playableAsset is not TimelineAsset timeline) return;

            double target = blackout.powerOffAt + blackoutSeconds;
            if (timeline.durationMode == TimelineAsset.DurationMode.FixedLength &&
                System.Math.Abs(timeline.fixedDuration - target) < 1e-4)
                return;

            UnityEditor.Undo.RecordObject(timeline, "Sync Timeline Length");
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = target;
            UnityEditor.EditorUtility.SetDirty(timeline);
            if (Director.playableGraph.IsValid()) Director.RebuildGraph();
        }
#endif
    }
}
