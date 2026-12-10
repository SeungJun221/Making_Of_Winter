using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    /// <summary>
    /// 지정한 컷(타임라인 클립 이름) 동안 이 오브젝트의 AudioSource(BGM) 볼륨을 잠깐 줄였다가,
    /// 다음 컷이 시작되면 원래대로 되돌린다.
    /// 타임라인 시간만으로 계산하므로 플레이 모드, 타임라인 미리보기, 스크럽 모두 같은 결과가 나온다.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(AudioSource))]
    public sealed class WinterBgmCutDuck : MonoBehaviour
    {
        [System.Serializable]
        public sealed class Duck
        {
            [Tooltip("컷 트랙의 클립 이름 (예: Making_Of_Winter_16)")]
            public string cut;
            [Tooltip("이 컷 동안의 BGM 크기 (1 = 그대로, 0 = 무음)")]
            [Range(0f, 1f)] public float volume = 0.4f;
            [Tooltip("컷 시작부터 줄어드는 데 걸리는 시간(초)")]
            [Min(0f)] public float fadeDown = 0.6f;
            [Tooltip("다음 컷 시작부터 원래 볼륨으로 돌아오는 데 걸리는 시간(초)")]
            [Min(0f)] public float fadeUp = 1f;
        }

        [Tooltip("컷 시간을 읽을 타임라인. 비어 있으면 씬의 타임라인을 찾는다")]
        public PlayableDirector director;
        [Tooltip("평소 BGM 크기")]
        [Range(0f, 1f)] public float baseVolume = 1f;
        public List<Duck> ducks = new List<Duck> { new Duck { cut = "Making_Of_Winter_16" } };

        AudioSource source;
        readonly Dictionary<string, (double start, double end)> ranges = new Dictionary<string, (double, double)>();

        void OnEnable()
        {
            source = GetComponent<AudioSource>();
#if UNITY_EDITOR
            // 에디트 모드에서는 Update 가 매 프레임 돌지 않으므로 타임라인 미리보기 중에도 따라가도록 에디터 루프에서 갱신
            UnityEditor.EditorApplication.update -= EditorTick;
            UnityEditor.EditorApplication.update += EditorTick;
#endif
            Apply();
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= EditorTick;
#endif
            if (source != null) source.volume = baseVolume;
        }

#if UNITY_EDITOR
        void EditorTick()
        {
            if (this == null) { UnityEditor.EditorApplication.update -= EditorTick; return; }
            if (!Application.isPlaying) Apply();
        }
#endif

        void LateUpdate() => Apply();

        void Apply()
        {
            if (source == null) source = GetComponent<AudioSource>();
            float v = baseVolume * Factor();
            if (!Mathf.Approximately(source.volume, v)) source.volume = v;
        }

        /// <summary>현재 타임라인 시간에 맞는 배율 (0..1).</summary>
        public float Factor()
        {
            var d = FindDirector();
            if (d == null || ducks == null || ducks.Count == 0) return 1f;
            // 에디트 모드에서는 컷을 옮길 수 있으므로 매번 다시 찾는다
            if (!Application.isPlaying || ranges.Count == 0) FindRanges(d);

            double time = d.time;
            float factor = 1f;
            foreach (var duck in ducks)
            {
                if (duck == null || string.IsNullOrEmpty(duck.cut) || !ranges.TryGetValue(duck.cut, out var r)) continue;
                if (time < r.start) continue;

                float t = time < r.end
                    ? (duck.fadeDown <= 0f ? 1f : Mathf.Clamp01((float)(time - r.start) / duck.fadeDown))
                    : (duck.fadeUp <= 0f ? 0f : 1f - Mathf.Clamp01((float)(time - r.end) / duck.fadeUp));
                factor = Mathf.Min(factor, Mathf.Lerp(1f, duck.volume, Mathf.SmoothStep(0f, 1f, t)));
            }
            return factor;
        }

        PlayableDirector FindDirector()
        {
            if (director == null)
                foreach (var d in FindObjectsByType<PlayableDirector>(FindObjectsSortMode.None))
                    if (d.playableAsset is TimelineAsset) { director = d; break; }
            return director;
        }

        void FindRanges(PlayableDirector d)
        {
            ranges.Clear();
            if (d.playableAsset is not TimelineAsset timeline) return;
            foreach (var track in timeline.GetOutputTracks())
            {
                if (track is AudioTrack) continue;
                foreach (var clip in track.GetClips())
                    foreach (var duck in ducks)
                        if (duck != null && duck.cut == clip.displayName && !ranges.ContainsKey(duck.cut))
                            ranges[duck.cut] = (clip.start, clip.end);
            }
        }

        void OnValidate() => ranges.Clear();
    }
}
