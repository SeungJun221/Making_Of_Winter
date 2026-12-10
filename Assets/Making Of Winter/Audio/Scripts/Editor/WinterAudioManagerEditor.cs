using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    /// <summary>
    /// WinterAudioManager 인스펙터.
    /// - SFX Channels : 효과음 트랙마다 볼륨 / 뮤트(M) / 솔로(S)
    /// - SFX Sounds   : 타임라인에서 쓰는 소리 파일을 "종류별로 한 줄씩" 보여준다.
    ///                  한 줄을 바꾸면 그 소리를 쓰는 모든 클립(여러 트랙 포함)이 한 번에 바뀐다.
    /// </summary>
    [CustomEditor(typeof(WinterAudioManager))]
    public sealed class WinterAudioManagerEditor : UnityEditor.Editor
    {
        static readonly Dictionary<string, bool> Expanded = new Dictionary<string, bool>();

        /// <summary>같은 AudioClip 을 쓰는 타임라인 클립 묶음.</summary>
        sealed class SoundGroup
        {
            public AudioClip clip;
            public readonly List<TimelineClip> uses = new List<TimelineClip>();
            public readonly List<TrackAsset> tracks = new List<TrackAsset>();
            public int firstTrackOrder;
            public double firstStart;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "sfxChannels");
            serializedObject.ApplyModifiedProperties();

            var manager = (WinterAudioManager)target;
            var timeline = manager.startWithDirector != null ? manager.startWithDirector.playableAsset as TimelineAsset : null;

            DrawChannels(manager);
            DrawSounds(manager, timeline);
        }

        // ───────────────────────── 채널 (트랙별 볼륨) ─────────────────────────

        void DrawChannels(WinterAudioManager manager)
        {
            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("SFX Channels (트랙별 볼륨)", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Collect Scene SFX Sources")) manager.CollectSceneSfxSources();
                if (GUILayout.Button("Clear Solo", GUILayout.Width(90)))
                {
                    Undo.RecordObject(manager, "Clear Solo");
                    foreach (var c in manager.sfxChannels) if (c != null) c.solo = false;
                    Changed(manager);
                }
                if (GUILayout.Button("Unmute All", GUILayout.Width(90)))
                {
                    Undo.RecordObject(manager, "Unmute All");
                    foreach (var c in manager.sfxChannels) if (c != null) c.mute = false;
                    Changed(manager);
                }
            }

            if (manager.sfxChannels.Count == 0)
            {
                EditorGUILayout.HelpBox("효과음 채널이 없습니다. 'Collect Scene SFX Sources'를 눌러 수집하세요.", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                for (int i = 0; i < manager.sfxChannels.Count; i++)
                {
                    var channel = manager.sfxChannels[i];
                    if (channel != null) DrawChannel(manager, channel, i);
                }
            }
        }

        void DrawChannel(WinterAudioManager manager, WinterAudioManager.SfxChannel channel, int index)
        {
            var key = channel.source != null ? channel.source.gameObject.name : "#" + index;
            Expanded.TryGetValue(key, out bool open);

            using (new EditorGUILayout.HorizontalScope())
            {
                var label = string.IsNullOrEmpty(channel.name) ? "(이름 없음)" : channel.name;
                open = EditorGUILayout.Foldout(open, label, true);
                Expanded[key] = open;

                EditorGUI.BeginChangeCheck();
                float volume = EditorGUILayout.Slider(channel.volume, 0f, 1f, GUILayout.MinWidth(120));
                bool mute = GUILayout.Toggle(channel.mute, "M", EditorStyles.miniButtonLeft, GUILayout.Width(24));
                bool solo = GUILayout.Toggle(channel.solo, "S", EditorStyles.miniButtonRight, GUILayout.Width(24));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(manager, "SFX Channel");
                    channel.volume = volume;
                    channel.mute = mute;
                    channel.solo = solo;
                    Changed(manager);
                }
            }

            if (!open) return;

            EditorGUI.indentLevel++;
            EditorGUI.BeginChangeCheck();
            var newName = EditorGUILayout.TextField("Name", channel.name);
            var newSource = (AudioSource)EditorGUILayout.ObjectField("Audio Source", channel.source, typeof(AudioSource), true);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(manager, "SFX Channel");
                channel.name = newName;
                channel.source = newSource;
                Changed(manager);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("채널 삭제", EditorStyles.miniButton, GUILayout.Width(70)))
                {
                    Undo.RecordObject(manager, "Remove SFX Channel");
                    manager.sfxChannels.Remove(channel);
                    Changed(manager);
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUI.indentLevel--;
        }

        // ───────────────────────── 소리 (종류별 한 줄) ─────────────────────────

        void DrawSounds(WinterAudioManager manager, TimelineAsset timeline)
        {
            if (timeline == null) return;

            var groups = CollectSoundGroups(timeline);

            // 1) 이름의 번호/알파벳만 다른 소리끼리 먼저 한 종류로 묶고 (트랙과 상관없이)
            // 2) 그 종류 전체가 쓰이는 트랙 조합으로 섹션을 나눈다.
            //    → 변형 하나가 우연히 한 트랙에만 쓰여도 섹션이 갈라지지 않는다.
            var trackOrder = timeline.GetOutputTracks().Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i);
            var sections = groups
                .GroupBy(g => BaseName(g.clip))
                .GroupBy(type => string.Join(" + ", type.SelectMany(g => g.tracks).Distinct()
                    .OrderBy(t => trackOrder.TryGetValue(t, out var i) ? i : int.MaxValue).Select(t => t.name)))
                .OrderBy(s => s.Min(type => type.Min(g => g.firstTrackOrder)))
                .ToList();

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("SFX Sounds (소리 교체)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("섹션을 펼쳐서 소리 파일 칸에 새 파일을 끌어다 놓으면 그 소리가 쓰인 모든 곳이 바뀝니다.\n" +
                                    "번호/알파벳만 다른 변형(Step 1~5, Whip A/B …)은 한 줄로 묶여 있고, ▸ 를 펼치면 하나씩 바꿀 수 있습니다.", MessageType.None);

            foreach (var section in sections)
            {
                var types = section
                    .OrderBy(t => t.Min(g => g.firstStart))
                    .ToList();

                string key = "section:" + section.Key;
                Expanded.TryGetValue(key, out bool open);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    open = EditorGUILayout.Foldout(open, $"{section.Key}   ({types.Count}종)", true, EditorStyles.foldoutHeader);
                    Expanded[key] = open;
                    if (!open) continue;

                    foreach (var type in types)
                        DrawSoundType(manager, timeline, type.Key, type.OrderBy(g => g.clip != null ? g.clip.name : "").ToList());
                }
            }
        }

        /// <summary>"Packed Snow Step 3" → "Packed Snow Step", "Snowball Whip A" → "Snowball Whip".</summary>
        static string BaseName(AudioClip clip)
        {
            if (clip == null) return "(비어 있음)";
            var name = clip.name.Trim();
            var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*?)[\s_\-]+([0-9]+|[A-Za-z])$");
            return m.Success ? m.Groups[1].Value : name;
        }

        void DrawSoundType(WinterAudioManager manager, TimelineAsset timeline, string typeName, List<SoundGroup> variants)
        {
            if (variants.Count == 1)
            {
                DrawSoundRow(manager, timeline, variants[0].clip, false, variants[0].uses, variants[0].tracks, new[] { variants[0].clip }, null, typeName);
                return;
            }

            var uses = variants.SelectMany(v => v.uses).ToList();
            var tracks = variants.SelectMany(v => v.tracks).Distinct().ToList();
            var clips = variants.Select(v => v.clip).ToArray();

            string key = "type:" + typeName + ":" + string.Join(",", tracks.Select(t => t.name));
            Expanded.TryGetValue(key, out bool open);
            open = DrawSoundRow(manager, timeline, variants[0].clip, true, uses, tracks, clips, open, $"{typeName} (변형 {variants.Count})");
            Expanded[key] = open;

            if (!open) return;
            EditorGUI.indentLevel++;
            foreach (var v in variants)
                DrawSoundRow(manager, timeline, v.clip, false, v.uses, v.tracks, new[] { v.clip }, null);
            EditorGUI.indentLevel--;
        }

        static List<SoundGroup> CollectSoundGroups(TimelineAsset timeline)
        {
            var byClip = new Dictionary<AudioClip, SoundGroup>();
            var list = new List<SoundGroup>();
            SoundGroup empty = null;
            int order = 0;

            foreach (var track in timeline.GetOutputTracks())
            {
                order++;
                if (track is not AudioTrack) continue;
                foreach (var tc in track.GetClips())
                {
                    if (tc.asset is not AudioPlayableAsset asset) continue;
                    var clip = asset.clip;
                    SoundGroup g;
                    if (clip == null) g = empty ??= NewGroup(null, list, order, tc.start);
                    else if (!byClip.TryGetValue(clip, out g)) byClip[clip] = g = NewGroup(clip, list, order, tc.start);
                    g.uses.Add(tc);
                    if (!g.tracks.Contains(track)) g.tracks.Add(track);
                }
            }
            return list;
        }

        static SoundGroup NewGroup(AudioClip clip, List<SoundGroup> list, int order, double start)
        {
            var g = new SoundGroup { clip = clip, firstTrackOrder = order, firstStart = start };
            list.Add(g);
            return g;
        }

        /// <summary>
        /// 소리 한 줄: [▸ 이름] [소리 파일] ×N [볼륨] [▶].
        /// mixedClip 이면 여러 변형을 대표하는 줄 → 파일을 넣으면 모든 변형이 그 파일 하나로 바뀐다.
        /// foldout 이 null 이 아니면 앞에 펼침 화살표를 그리고 새 상태를 돌려준다.
        /// </summary>
        bool DrawSoundRow(WinterAudioManager manager, TimelineAsset timeline, AudioClip shown, bool mixedClip,
            List<TimelineClip> uses, List<TrackAsset> tracks, AudioClip[] previewClips, bool? foldout, string label = null)
        {
            bool open = foldout ?? false;
            var assets = uses.Select(u => (AudioPlayableAsset)u.asset).ToArray();

            using (new EditorGUILayout.HorizontalScope())
            {
                // 이름 칸 (변형 묶음이면 펼침 화살표 + 이름, 아니면 빈칸으로 줄 맞춤)
                var labelRect = GUILayoutUtility.GetRect(170f, EditorGUIUtility.singleLineHeight, GUILayout.Width(170f));
                if (foldout.HasValue)
                    open = EditorGUI.Foldout(labelRect, open, label, true);
                else if (label != null)
                    EditorGUI.LabelField(labelRect, label);

                // 소리 파일 (바꾸면 전부 교체)
                EditorGUI.showMixedValue = mixedClip;
                EditorGUI.BeginChangeCheck();
                var newClip = (AudioClip)EditorGUILayout.ObjectField(shown, typeof(AudioClip), false, GUILayout.MinWidth(130));
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck() && (mixedClip || newClip != shown))
                {
                    if (mixedClip && !EditorUtility.DisplayDialog("변형 통합",
                            $"변형 {previewClips.Length}개({uses.Count}곳)를 모두 '{(newClip != null ? newClip.name : "없음")}' 하나로 바꿀까요?",
                            "바꾸기", "취소"))
                        GUIUtility.ExitGUI();

                    // 짧은 효과음 자리에 긴 원본 녹음을 넣으려 할 때 경고
                    double longestSlot = uses.Max(u => u.duration);
                    if (newClip != null && newClip.length > 2.0 && newClip.length > longestSlot * 3 &&
                        !EditorUtility.DisplayDialog("긴 파일 경고",
                            $"'{newClip.name}'은(는) {newClip.length:0.0}초짜리 파일인데, 이 자리의 소리는 {longestSlot:0.00}초 정도입니다.\n\n" +
                            "클립은 항상 파일의 맨 처음부터 재생되므로, 여러 번 녹음된 원본을 그대로 넣으면 앞부분의 무음/다른 소리가 나옵니다.\n" +
                            "소리 하나만 잘라낸 짧은 파일을 넣는 것을 권장합니다.\n\n그래도 넣을까요?",
                            "그래도 넣기", "취소"))
                        GUIUtility.ExitGUI();

                    // 클립 길이/이름은 트랙 에셋에 저장되므로 트랙도 Undo 대상에 포함
                    var undoTargets = new List<Object>(assets) { timeline };
                    undoTargets.AddRange(tracks);
                    Undo.RecordObjects(undoTargets.ToArray(), "Replace SFX Sound");
                    foreach (var use in uses)
                    {
                        var so = new SerializedObject(use.asset);
                        so.FindProperty("m_Clip").objectReferenceValue = newClip;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        if (newClip != null)
                        {
                            // 새 소리 길이에 맞추되, 같은 트랙의 다음 클립과 겹치지 않게 자르고 끝을 살짝 페이드
                            double next = NextClipStart(use);
                            double dur = newClip.length;
                            use.clipIn = 0;
                            use.easeOutDuration = 0;
                            if (next > 0 && use.start + dur > next)
                            {
                                dur = System.Math.Max(0.1, next - use.start);
                                use.easeOutDuration = System.Math.Min(0.04, dur * 0.3);
                            }
                            use.duration = dur;
                            use.displayName = newClip.name;
                        }
                        EditorUtility.SetDirty(use.asset);
                    }
                    foreach (var t in tracks) EditorUtility.SetDirty(t);
                    EditorUtility.SetDirty(timeline);
                    RefreshTimeline(manager);
                    GUIUtility.ExitGUI(); // 묶음 구성이 바뀌었으므로 다시 그림
                }

                // 사용 횟수
                var times = string.Join(", ", uses.OrderBy(u => u.start).Select(u => u.start.ToString("0.0") + "s"));
                GUILayout.Label(new GUIContent("×" + uses.Count, "사용 위치: " + times), EditorStyles.miniLabel, GUILayout.Width(28));

                // 볼륨 (묶음 전체에 적용, 값이 서로 다르면 '—' 표시)
                float first = ClipVolume(assets[0]);
                EditorGUI.showMixedValue = assets.Any(a => !Mathf.Approximately(ClipVolume(a), first));
                EditorGUI.BeginChangeCheck();
                float v = EditorGUILayout.Slider(first, 0f, 1f, GUILayout.Width(150));
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObjects(assets, "SFX Sound Volume");
                    foreach (var a in assets)
                    {
                        var so = new SerializedObject(a);
                        so.FindProperty("m_ClipProperties.volume").floatValue = v;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(a);
                    }
                    RefreshTimeline(manager);
                }

                // 미리 듣기 (변형이 여러 개면 무작위)
                var playable = previewClips.Where(x => x != null).ToArray();
                using (new EditorGUI.DisabledScope(playable.Length == 0))
                    if (GUILayout.Button("▶", EditorStyles.miniButton, GUILayout.Width(24)))
                        PreviewClip(playable[Random.Range(0, playable.Length)]);
            }
            return open;
        }

        /// <summary>같은 트랙에서 이 클립 다음에 오는 클립의 시작 시간. 없으면 -1.</summary>
        static double NextClipStart(TimelineClip clip)
        {
            var track = clip.GetParentTrack();
            if (track == null) return -1;
            double next = -1;
            foreach (var other in track.GetClips())
                if (other != clip && other.start > clip.start + 1e-4 && (next < 0 || other.start < next))
                    next = other.start;
            return next;
        }

        static float ClipVolume(AudioPlayableAsset asset)
        {
            var p = new SerializedObject(asset).FindProperty("m_ClipProperties.volume");
            return p != null ? p.floatValue : 1f;
        }

        // ───────────────────────── 공용 ─────────────────────────

        /// <summary>에디터에서 클립 미리 듣기 (Unity 내부 AudioUtil 사용, 실패해도 무시).</summary>
        static void PreviewClip(AudioClip clip)
        {
            if (clip == null) return;
            var util = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
            if (util == null) return;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public;
            util.GetMethod("StopAllPreviewClips", flags)?.Invoke(null, null);
            var play = util.GetMethod("PlayPreviewClip", flags, null, new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);
            play?.Invoke(null, new object[] { clip, 0, false });
        }

        static void RefreshTimeline(WinterAudioManager manager)
        {
            if (manager.startWithDirector != null && manager.startWithDirector.playableGraph.IsValid())
                manager.startWithDirector.RebuildGraph();
            TimelineEditor.Refresh(RefreshReason.ContentsModified);
        }

        static void Changed(WinterAudioManager manager)
        {
            manager.ApplySfxChannels();
            EditorUtility.SetDirty(manager);
            foreach (var c in manager.sfxChannels)
                if (c != null && c.source != null) EditorUtility.SetDirty(c.source);
        }
    }
}
