using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Playables;

namespace MakingOfWinter
{
    /// <summary>
    /// BGM과 효과음(SFX)을 한 곳에서 다루는 오디오 허브.
    ///
    /// 구조
    ///   Winter Audio Mixer
    ///     Master  (노출 파라미터: MasterVolume)
    ///       BGM   (노출 파라미터: BGMVolume)  ← bgmSource
    ///       SFX   (노출 파라미터: SFXVolume)  ← 타임라인 효과음 트랙의 AudioSource들, PlaySFX()
    ///
    /// 인스펙터의 볼륨/뮤트 값은 에디트 모드(타임라인 미리보기)와 플레이 모드 모두에서 즉시 반영된다.
    /// 코드에서는 WinterAudioManager.Instance 를 통해 제어한다.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class WinterAudioManager : MonoBehaviour
    {
        public enum Channel { Master, BGM, SFX }

        const float MinDecibels = -80f;

        public static WinterAudioManager Instance { get; private set; }

        [Header("Mixer")]
        public AudioMixer mixer;
        public AudioMixerGroup bgmGroup;
        public AudioMixerGroup sfxGroup;
        public string masterParameter = "MasterVolume";
        public string bgmParameter = "BGMVolume";
        public string sfxParameter = "SFXVolume";

        [Header("Volume (0 = 무음, 1 = 원본)")]
        [Range(0f, 1f)] public float masterVolume = 1f;
        [Range(0f, 1f)] public float bgmVolume = 0.45f;
        [Range(0f, 1f)] public float sfxVolume = 1f;
        public bool muteMaster;
        public bool muteBgm;
        public bool muteSfx;

        [Header("BGM")]
        public AudioSource bgmSource;
        public AudioClip bgmClip;
        [Tooltip("플레이 시작 시 BGM을 자동 재생")]
        public bool playBgmOnStart = true;
        [Tooltip("지정하면 이 타임라인이 재생될 때 BGM이 함께 시작된다 (playBgmOnStart 대신)")]
        public PlayableDirector startWithDirector;
        [Tooltip("BGM 시작 지연 (초)")]
        [Min(0f)] public float bgmStartDelay;
        [Min(0f)] public float bgmFadeIn = 1.5f;
        [Tooltip("반복하지 않을 때, 곡이 끝나기 이 시간(초) 전부터 자연스럽게 페이드 아웃")]
        [Min(0f)] public float bgmEndFadeOut = 4f;
        public bool loopBgm;

        [Header("BGM 엔딩 (타임라인 기준)")]
        [Tooltip("지정하면 이 블랙아웃(카메라 전원 꺼짐)이 시작되는 순간부터 BGM 페이드 아웃 시작")]
        public WinterRecBlackout fadeOutBeforeBlackout;
        [Tooltip("블랙아웃을 안 쓸 때 직접 지정하는 페이드 아웃 시작 시간(타임라인 초). -1 이면 사용 안 함")]
        public double bgmEndAtTimelineTime = -1;
        [Tooltip("엔딩 페이드 아웃 길이(초). 검정 화면 길이와 같으면 화면이 끝날 때 음악도 0이 된다")]
        [Min(0f)] public float bgmEndingFade = 2f;

        /// <summary>효과음 채널 하나 = AudioSource 하나 (보통 타임라인 오디오 트랙 하나).</summary>
        [System.Serializable]
        public sealed class SfxChannel
        {
            public string name;
            public AudioSource source;
            [Range(0f, 1f)] public float volume = 1f;
            public bool mute;
            [Tooltip("켜면 솔로인 채널만 들린다 (확인용)")]
            public bool solo;
        }

        [Header("SFX")]
        [Tooltip("효과음 채널들. 인스펙터의 'Collect Scene SFX Sources' 버튼으로 자동 수집")]
        public List<SfxChannel> sfxChannels = new List<SfxChannel>();
        [Tooltip("PlaySFX()용으로 미리 만들어 둘 AudioSource 개수")]
        [Min(1)] public int sfxPoolSize = 8;

        // BGM 페이드 상태 (bgmSource.volume 을 0..1 로 움직인다. 전체 크기는 믹서의 BGMVolume 이 담당)
        float fadeFrom, fadeTo, fadeDuration, fadeElapsed;
        bool fading, stopAfterFade;
        float pendingStartTime = -1f;
        bool endFadeStarted;

        readonly List<AudioSource> sfxPool = new List<AudioSource>();
        int sfxPoolCursor;

        // ───────────────────────── Unity ─────────────────────────

        void OnEnable()
        {
            Instance = this;
            ApplyMixerVolumes();
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
            if (startWithDirector != null) startWithDirector.played -= OnDirectorPlayed;
        }

        void OnValidate()
        {
            ApplyMixerVolumes();
            ApplySfxChannels();
        }

        void Start()
        {
            if (!Application.isPlaying) return;

            RouteSfxSources();
            if (bgmSource != null)
            {
                bgmSource.outputAudioMixerGroup = bgmGroup;
                bgmSource.playOnAwake = false;
                bgmSource.spatialBlend = 0f;
            }

            if (startWithDirector != null)
            {
                startWithDirector.played += OnDirectorPlayed;
                if (startWithDirector.state == PlayState.Playing) OnDirectorPlayed(startWithDirector);
            }
            else if (playBgmOnStart)
            {
                ScheduleBgm();
            }
        }

        void Update()
        {
            // 에디트 모드에서도 인스펙터 값이 믹서에 반영되도록 매 프레임 적용 (SetFloat 은 가볍다)
            ApplyMixerVolumes();
            ApplySfxChannels();
            if (!Application.isPlaying || bgmSource == null) return;

            float dt = Time.unscaledDeltaTime;

            if (pendingStartTime >= 0f && Time.unscaledTime >= pendingStartTime)
            {
                pendingStartTime = -1f;
                PlayBGM(bgmClip, bgmFadeIn);
            }

            if (fading)
            {
                fadeElapsed += dt;
                float t = fadeDuration <= 0f ? 1f : Mathf.Clamp01(fadeElapsed / fadeDuration);
                bgmSource.volume = Mathf.Lerp(fadeFrom, fadeTo, t);
                if (t >= 1f)
                {
                    fading = false;
                    if (stopAfterFade) { bgmSource.Stop(); stopAfterFade = false; }
                }
            }

            // 타임라인 엔딩 페이드 아웃: 블랙아웃(검정 화면)이 시작되는 순간부터 bgmEndingFade 초 동안
            double fadeStartAt = BgmEndingTime;
            if (fadeStartAt >= 0 && !endFadeStarted && bgmSource.isPlaying && startWithDirector != null)
            {
                double late = startWithDirector.time - fadeStartAt;
                if (late >= 0)
                {
                    endFadeStarted = true;
                    StartFade(bgmSource.volume, 0f, Mathf.Max(0f, bgmEndingFade - (float)late), stopAfter: true);
                }
            }

            // 곡 끝부분 자동 페이드 아웃 (2분으로 자른 곡이 뚝 끊기지 않도록)
            if (!bgmSource.loop && bgmSource.isPlaying && bgmSource.clip != null && !endFadeStarted && bgmEndFadeOut > 0f)
            {
                float remaining = bgmSource.clip.length - bgmSource.time;
                if (remaining <= bgmEndFadeOut)
                {
                    endFadeStarted = true;
                    StartFade(bgmSource.volume, 0f, remaining, stopAfter: true);
                }
            }
        }

        /// <summary>BGM 엔딩 페이드 아웃이 시작되는 타임라인 시간. 없으면 -1.</summary>
        public double BgmEndingTime =>
            fadeOutBeforeBlackout != null && fadeOutBeforeBlackout.powerOffAt >= 0 ? fadeOutBeforeBlackout.powerOffAt : bgmEndAtTimelineTime;

        void OnDirectorPlayed(PlayableDirector director)
        {
            if (bgmSource != null && bgmSource.isPlaying) return;
            ScheduleBgm();
        }

        void ScheduleBgm()
        {
            if (bgmStartDelay > 0f) pendingStartTime = Time.unscaledTime + bgmStartDelay;
            else PlayBGM(bgmClip, bgmFadeIn);
        }

        // ───────────────────────── 볼륨 API ─────────────────────────

        /// <summary>채널 볼륨(0..1)을 설정. 설정 메뉴 슬라이더 등에 연결하면 된다.</summary>
        public void SetVolume(Channel channel, float linear01)
        {
            linear01 = Mathf.Clamp01(linear01);
            switch (channel)
            {
                case Channel.Master: masterVolume = linear01; break;
                case Channel.BGM: bgmVolume = linear01; break;
                case Channel.SFX: sfxVolume = linear01; break;
            }
            ApplyMixerVolumes();
        }

        public float GetVolume(Channel channel) => channel switch
        {
            Channel.Master => masterVolume,
            Channel.BGM => bgmVolume,
            _ => sfxVolume,
        };

        public void SetMute(Channel channel, bool mute)
        {
            switch (channel)
            {
                case Channel.Master: muteMaster = mute; break;
                case Channel.BGM: muteBgm = mute; break;
                case Channel.SFX: muteSfx = mute; break;
            }
            ApplyMixerVolumes();
        }

        // UI 슬라이더(OnValueChanged) 에 바로 연결할 수 있는 단축 메서드
        public void SetMasterVolume(float v) => SetVolume(Channel.Master, v);
        public void SetBgmVolume(float v) => SetVolume(Channel.BGM, v);
        public void SetSfxVolume(float v) => SetVolume(Channel.SFX, v);

        const string PrefsPrefix = "MakingOfWinter.Audio.";

        /// <summary>현재 볼륨/뮤트 값을 PlayerPrefs 에 저장.</summary>
        public void SaveSettings()
        {
            PlayerPrefs.SetFloat(PrefsPrefix + "Master", masterVolume);
            PlayerPrefs.SetFloat(PrefsPrefix + "BGM", bgmVolume);
            PlayerPrefs.SetFloat(PrefsPrefix + "SFX", sfxVolume);
            PlayerPrefs.SetInt(PrefsPrefix + "MuteMaster", muteMaster ? 1 : 0);
            PlayerPrefs.SetInt(PrefsPrefix + "MuteBGM", muteBgm ? 1 : 0);
            PlayerPrefs.SetInt(PrefsPrefix + "MuteSFX", muteSfx ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>PlayerPrefs 에 저장된 값이 있으면 불러온다.</summary>
        public void LoadSettings()
        {
            masterVolume = PlayerPrefs.GetFloat(PrefsPrefix + "Master", masterVolume);
            bgmVolume = PlayerPrefs.GetFloat(PrefsPrefix + "BGM", bgmVolume);
            sfxVolume = PlayerPrefs.GetFloat(PrefsPrefix + "SFX", sfxVolume);
            muteMaster = PlayerPrefs.GetInt(PrefsPrefix + "MuteMaster", muteMaster ? 1 : 0) == 1;
            muteBgm = PlayerPrefs.GetInt(PrefsPrefix + "MuteBGM", muteBgm ? 1 : 0) == 1;
            muteSfx = PlayerPrefs.GetInt(PrefsPrefix + "MuteSFX", muteSfx ? 1 : 0) == 1;
            ApplyMixerVolumes();
        }

        public void ApplyMixerVolumes()
        {
            if (mixer == null) return;
            SetParameter(masterParameter, muteMaster ? 0f : masterVolume);
            SetParameter(bgmParameter, muteBgm ? 0f : bgmVolume);
            SetParameter(sfxParameter, muteSfx ? 0f : sfxVolume);
        }

        void SetParameter(string parameter, float linear01)
        {
            if (!string.IsNullOrEmpty(parameter)) mixer.SetFloat(parameter, LinearToDecibels(linear01));
        }

        /// <summary>0..1 볼륨을 믹서용 dB 로 변환 (사람 귀에 자연스러운 로그 스케일).</summary>
        public static float LinearToDecibels(float linear01) =>
            linear01 <= 0.0001f ? MinDecibels : Mathf.Max(MinDecibels, 20f * Mathf.Log10(linear01));

        // ───────────────────────── BGM API ─────────────────────────

        /// <summary>BGM 재생. clip 이 null 이면 bgmClip 을 사용. 다른 곡이 재생 중이면 교체.</summary>
        public void PlayBGM(AudioClip clip = null, float fadeIn = 0f)
        {
            if (bgmSource == null) return;
            clip = clip != null ? clip : bgmClip;
            if (clip == null) return;

            pendingStartTime = -1f;
            endFadeStarted = false;
            bgmSource.clip = clip;
            bgmSource.loop = loopBgm;
            bgmSource.time = 0f;
            bgmSource.volume = fadeIn > 0f ? 0f : 1f;
            bgmSource.Play();
            StartFade(bgmSource.volume, 1f, fadeIn, stopAfter: false);
        }

        public void StopBGM(float fadeOut = 0f)
        {
            if (bgmSource == null) return;
            pendingStartTime = -1f;
            if (fadeOut <= 0f) { fading = false; bgmSource.Stop(); return; }
            StartFade(bgmSource.volume, 0f, fadeOut, stopAfter: true);
        }

        public void PauseBGM() { if (bgmSource != null) bgmSource.Pause(); }
        public void ResumeBGM() { if (bgmSource != null) bgmSource.UnPause(); }

        /// <summary>BGM 을 잠깐 줄이거나(대사 구간 등) 되돌릴 때. target 은 0..1 (믹서 BGM 볼륨에 곱해짐).</summary>
        public void FadeBGM(float target01, float duration)
        {
            if (bgmSource == null) return;
            StartFade(bgmSource.volume, Mathf.Clamp01(target01), duration, stopAfter: false);
        }

        public bool IsBgmPlaying => bgmSource != null && bgmSource.isPlaying;

        void StartFade(float from, float to, float duration, bool stopAfter)
        {
            fadeFrom = from;
            fadeTo = to;
            fadeDuration = duration;
            fadeElapsed = 0f;
            stopAfterFade = stopAfter;
            fading = true;
            if (duration <= 0f && bgmSource != null)
            {
                bgmSource.volume = to;
                fading = false;
                if (stopAfter) bgmSource.Stop();
            }
        }

        // ───────────────────────── SFX API ─────────────────────────

        /// <summary>2D 효과음 1회 재생 (SFX 그룹으로 출력).</summary>
        public AudioSource PlaySFX(AudioClip clip, float volume = 1f, float pitch = 1f)
        {
            if (clip == null) return null;
            var source = NextPooledSource();
            source.transform.localPosition = Vector3.zero;
            source.spatialBlend = 0f;
            source.pitch = pitch;
            source.PlayOneShot(clip, volume);
            return source;
        }

        /// <summary>월드 위치에서 3D 효과음 1회 재생 (SFX 그룹으로 출력).</summary>
        public AudioSource PlaySFXAt(AudioClip clip, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            if (clip == null) return null;
            var source = NextPooledSource();
            source.transform.position = position;
            source.spatialBlend = 1f;
            source.pitch = pitch;
            source.PlayOneShot(clip, volume);
            return source;
        }

        /// <summary>목록에서 무작위 클립 재생 (발소리처럼 변주가 필요할 때).</summary>
        public AudioSource PlayRandomSFX(IReadOnlyList<AudioClip> clips, float volume = 1f, float pitchJitter = 0.05f)
        {
            if (clips == null || clips.Count == 0) return null;
            return PlaySFX(clips[Random.Range(0, clips.Count)], volume, 1f + Random.Range(-pitchJitter, pitchJitter));
        }

        AudioSource NextPooledSource()
        {
            if (sfxPool.Count == 0)
            {
                for (int i = 0; i < sfxPoolSize; i++)
                {
                    var go = new GameObject("SFX Voice " + i) { hideFlags = HideFlags.DontSave };
                    go.transform.SetParent(transform, false);
                    var s = go.AddComponent<AudioSource>();
                    s.playOnAwake = false;
                    s.outputAudioMixerGroup = sfxGroup;
                    sfxPool.Add(s);
                }
            }

            // 비어 있는 보이스를 우선 사용, 모두 바쁘면 가장 오래된 것을 재사용
            for (int i = 0; i < sfxPool.Count; i++)
            {
                var s = sfxPool[(sfxPoolCursor + i) % sfxPool.Count];
                if (!s.isPlaying) { sfxPoolCursor = (sfxPoolCursor + i + 1) % sfxPool.Count; return s; }
            }
            var oldest = sfxPool[sfxPoolCursor];
            sfxPoolCursor = (sfxPoolCursor + 1) % sfxPool.Count;
            oldest.Stop();
            return oldest;
        }

        // ───────────────────────── SFX 채널 API ─────────────────────────

        /// <summary>이름(오브젝트 이름)으로 효과음 채널을 찾는다. 없으면 null.</summary>
        public SfxChannel FindSfxChannel(string channelName)
        {
            foreach (var c in sfxChannels)
                if (c != null && c.name == channelName) return c;
            return null;
        }

        public void SetSfxChannelVolume(string channelName, float volume01)
        {
            var c = FindSfxChannel(channelName);
            if (c == null) return;
            c.volume = Mathf.Clamp01(volume01);
            ApplySfxChannels();
        }

        public void SetSfxChannelMute(string channelName, bool mute)
        {
            var c = FindSfxChannel(channelName);
            if (c == null) return;
            c.mute = mute;
            ApplySfxChannels();
        }

        /// <summary>채널 설정(볼륨/뮤트/솔로)을 각 AudioSource 에 반영.</summary>
        public void ApplySfxChannels()
        {
            bool anySolo = false;
            foreach (var c in sfxChannels)
                if (c != null && c.solo && c.source != null) { anySolo = true; break; }

            foreach (var c in sfxChannels)
            {
                if (c == null || c.source == null) continue;
                bool silent = c.mute || (anySolo && !c.solo);
                float target = silent ? 0f : c.volume;
                if (!Mathf.Approximately(c.source.volume, target)) c.source.volume = target;
                if (sfxGroup != null && c.source.outputAudioMixerGroup != sfxGroup) c.source.outputAudioMixerGroup = sfxGroup;
            }
        }

        /// <summary>모든 효과음 채널의 출력을 SFX 그룹으로 연결.</summary>
        public void RouteSfxSources() => ApplySfxChannels();

        /// <summary>
        /// 씬의 AudioSource 를 효과음 채널로 수집. 이미 있는 채널의 설정은 유지하고,
        /// 새 채널은 AudioSource 의 현재 볼륨을 그대로 가져온다.
        /// </summary>
        [ContextMenu("Collect Scene SFX Sources")]
        public void CollectSceneSfxSources()
        {
#if UNITY_EDITOR
            UnityEditor.Undo.RecordObject(this, "Collect SFX Sources");
#endif
            sfxChannels.RemoveAll(c => c == null || c.source == null);

            // 타임라인 트랙 순서대로 먼저 넣고, 타임라인에 없는 AudioSource 는 뒤에 붙인다
            var ordered = new List<AudioSource>();
            if (startWithDirector != null && startWithDirector.playableAsset is UnityEngine.Timeline.TimelineAsset timeline)
                foreach (var track in timeline.GetOutputTracks())
                    if (track is UnityEngine.Timeline.AudioTrack && startWithDirector.GetGenericBinding(track) is AudioSource bound && !ordered.Contains(bound))
                        ordered.Add(bound);
            foreach (var s in FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
                if (!ordered.Contains(s)) ordered.Add(s);

            foreach (var s in ordered)
            {
                if (s == bgmSource || s.transform.parent == transform || s.gameObject.scene != gameObject.scene) continue;
                if (sfxChannels.Exists(c => c.source == s)) continue;
                sfxChannels.Add(new SfxChannel { name = s.gameObject.name, source = s, volume = s.volume });
            }
            sfxChannels.Sort((a, b) => ordered.IndexOf(a.source).CompareTo(ordered.IndexOf(b.source)));
#if UNITY_EDITOR
            foreach (var c in sfxChannels) UnityEditor.Undo.RecordObject(c.source, "Route SFX Sources");
#endif
            ApplySfxChannels();
#if UNITY_EDITOR
            foreach (var c in sfxChannels) UnityEditor.EditorUtility.SetDirty(c.source);
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }
    }
}
