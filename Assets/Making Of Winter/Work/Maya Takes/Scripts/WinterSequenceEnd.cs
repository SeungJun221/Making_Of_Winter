using UnityEngine;
using UnityEngine.Playables;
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

        PlayableDirector director;
        bool ended;

        PlayableDirector Director => director != null ? director : director = GetComponent<PlayableDirector>();

        void OnEnable() => ended = false;

        void Update()
        {
            if (!Application.isPlaying || !endPlaybackWhenFinished || ended) return;
            var d = Director;
            if (d == null || d.playableAsset == null) return;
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
