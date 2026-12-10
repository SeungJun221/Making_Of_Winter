using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    /// <summary>
    /// 사진 찍는 순간의 짧은 흰 화면 플래시.
    /// 카메라 바로 앞에서 화면을 덮는 판(이 오브젝트의 MeshRenderer)의 불투명도를 타임라인 시간으로 계산하므로
    /// 플레이 모드, 타임라인 미리보기, 스크럽 모두 같은 결과가 나온다.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class WinterShutterFlash : MonoBehaviour
    {
        [System.Serializable]
        public sealed class Flash
        {
            [Tooltip("플래시 시각 (타임라인 초)")]
            public double time;
            [Tooltip("가장 밝을 때의 불투명도 (0..1)")]
            [Range(0f, 1f)] public float strength = 0.55f;
            [Tooltip("사라지는 데 걸리는 시간(초)")]
            [Min(0.01f)] public float fadeOut = 0.3f;
        }

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        [Tooltip("시간을 읽을 타임라인. 비어 있으면 씬의 타임라인을 찾는다")]
        public PlayableDirector director;
        public Color color = Color.white;
        public List<Flash> flashes = new List<Flash> { new Flash { time = 50.40 } };

        MeshRenderer meshRenderer;
        MaterialPropertyBlock block;

        void OnEnable()
        {
#if UNITY_EDITOR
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
        }

#if UNITY_EDITOR
        void EditorTick()
        {
            if (this == null) { UnityEditor.EditorApplication.update -= EditorTick; return; }
            if (!Application.isPlaying) Apply();
        }
#endif

        void LateUpdate() => Apply();

        /// <summary>현재 타임라인 시간의 플래시 불투명도 (0..1).</summary>
        public float Alpha()
        {
            if (director == null)
                foreach (var d in FindObjectsByType<PlayableDirector>(FindObjectsSortMode.None))
                    if (d.playableAsset is TimelineAsset) { director = d; break; }
            if (director == null || flashes == null) return 0f;

            double now = director.time;
            float alpha = 0f;
            foreach (var f in flashes)
            {
                if (f == null) continue;
                double dt = now - f.time;
                if (dt < 0 || dt > f.fadeOut) continue;
                float k = 1f - (float)(dt / f.fadeOut);
                alpha = Mathf.Max(alpha, f.strength * k * k); // 번쩍 켜졌다가 빠르게 사라짐
            }
            return alpha;
        }

        void Apply()
        {
            if (meshRenderer == null) meshRenderer = GetComponent<MeshRenderer>();
            block ??= new MaterialPropertyBlock();

            float alpha = Alpha();
            bool visible = alpha > 0.001f;
            if (meshRenderer.enabled != visible) meshRenderer.enabled = visible;
            if (!visible) return;

            var c = color;
            c.a = alpha;
            block.SetColor(BaseColor, c);
            meshRenderer.SetPropertyBlock(block);
        }
    }
}
