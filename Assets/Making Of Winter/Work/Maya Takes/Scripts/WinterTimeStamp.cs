using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;

namespace MakingOfWinter
{
    /// <summary>
    /// 캠코더처럼 화면 위쪽에 찍히는 날짜/시간 자막. 컷이 넘어갈 때마다 시간이 바뀐다.
    /// REC 표시처럼 후처리(블러, 피사계 심도)가 끝난 뒤에 화면 좌표로 직접 그려서 항상 또렷하게 보인다.
    /// 타임라인 시간만으로 계산하므로 플레이 모드, 타임라인 미리보기, 스크럽 모두 같은 결과가 나온다.
    /// </summary>
    [ExecuteAlways]
    public sealed class WinterTimeStamp : MonoBehaviour
    {
        [System.Serializable]
        public sealed class Stamp
        {
            [Tooltip("이 자막이 시작되는 타임라인 시간(초). 보통 컷 시작 시간")]
            public double time;
            public string text;
        }

        public PlayableDirector director;
        public Camera targetCamera;
        [Tooltip("카메라가 꺼지는 블랙아웃 동안 자막을 숨기기 위해 참조")]
        public WinterRecBlackout recBlackout;
        [Tooltip("비어 있으면 Unity 기본 폰트")]
        public Font font;
        [Tooltip("글자 높이 (화면 높이 비율)")]
        [Range(.01f, .15f)] public float height = .045f;
        [Tooltip("화면 위쪽 끝에서 글자 윗부분까지의 거리 (화면 높이 비율)")]
        [Range(0f, .5f)] public float topMargin = .06f;
        [Tooltip("글자 사이 간격 (글자 높이 비율)")]
        public float letterSpacing = .06f;
        public Color color = new Color(1f, 1f, 1f, .92f);
        public Color shadowColor = new Color(0f, 0f, 0f, .45f);
        [Tooltip("그림자 오프셋 (글자 높이 비율)")]
        public float shadowOffset = .06f;
        [Tooltip("컷이 바뀔 때 새 시간이 나타나는 데 걸리는 시간(초)")]
        [Min(0f)] public float fadeIn = .25f;
        public List<Stamp> stamps = new List<Stamp>();

        const int RasterSize = 64;
        static readonly List<WinterTimeStamp> Active = new List<WinterTimeStamp>();
        static readonly int FlipId = Shader.PropertyToID("_Flip");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");

        Mesh mesh;
        Material material;
        MaterialPropertyBlock block;
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<Color> colors = new List<Color>();
        readonly List<int> triangles = new List<int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void HookRuntime() => Hook();

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        static void HookEditor() => Hook();
#endif

        static void Hook()
        {
            RenderPipelineManager.endCameraRendering -= Draw;
            RenderPipelineManager.endCameraRendering += Draw;
        }

        void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }

        void OnDisable() => Active.Remove(this);

        void OnDestroy()
        {
            if (mesh != null) DestroyImmediate(mesh);
            if (material != null) DestroyImmediate(material);
        }

        /// <summary>현재 시간의 자막과 불투명도(0..1).</summary>
        public (string text, float alpha) Current()
        {
            if (director == null || stamps == null || stamps.Count == 0) return (null, 0f);
            double now = director.time;

            if (recBlackout != null)
            {
                if (recBlackout.blackoutCue != null && recBlackout.blackoutCue.activeSelf) return (null, 0f);
                if (recBlackout.powerOffAt >= 0 && now >= recBlackout.powerOffAt) return (null, 0f);
            }

            Stamp current = null;
            foreach (var s in stamps)
                if (s != null && s.time <= now && (current == null || s.time >= current.time))
                    current = s;
            if (current == null || string.IsNullOrEmpty(current.text)) return (null, 0f);

            float alpha = fadeIn <= 0f ? 1f : Mathf.Clamp01((float)(now - current.time) / fadeIn);
            return (current.text, alpha);
        }

        static void Draw(ScriptableRenderContext context, Camera camera)
        {
            foreach (var stamp in Active)
                if (stamp != null && stamp.isActiveAndEnabled && stamp.targetCamera == camera)
                    stamp.Render(context, camera);
        }

        void Render(ScriptableRenderContext context, Camera camera)
        {
            var (label, alpha) = Current();
            if (label == null || alpha <= 0.001f) return;

            var f = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) return;
            if (material == null)
            {
                var shader = Shader.Find("Making Of Winter/Time Stamp Text");
                if (shader == null) return;
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (mesh == null) mesh = new Mesh { name = "Time Stamp", hideFlags = HideFlags.HideAndDontSave };

            BuildMesh(f, label, alpha, camera.pixelRect.width / Mathf.Max(1f, camera.pixelRect.height));

            block ??= new MaterialPropertyBlock();
            bool flip = camera.targetTexture != null && SystemInfo.graphicsUVStartsAtTop;
            block.SetFloat(FlipId, flip ? -1 : 1);
            block.SetTexture(MainTexId, f.material.mainTexture);

            var target = camera.targetTexture != null
                ? new RenderTargetIdentifier(camera.targetTexture)
                : new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
            var commands = CommandBufferPool.Get("Time Stamp");
            commands.SetRenderTarget(target);
            commands.SetViewport(camera.pixelRect);
            commands.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, block);
            context.ExecuteCommandBuffer(commands);
            CommandBufferPool.Release(commands);
            context.Submit();
        }

        /// <summary>글자 메시를 화면 좌표(-1..1)로 만든다. 그림자를 먼저, 글자를 위에.</summary>
        void BuildMesh(Font f, string label, float alpha, float aspect)
        {
            f.RequestCharactersInTexture(label, RasterSize);
            // 화면 높이 1 = 좌표 2 이므로 높이 비율 * 2 가 좌표 단위의 글자 높이
            float unit = height * 2f / RasterSize;          // 래스터 픽셀 하나의 세로 크기 (좌표)
            float unitX = unit / aspect;                     // 가로는 화면 비율만큼 줄인다

            float width = 0f;
            foreach (var c in label)
                if (f.GetCharacterInfo(c, out var info, RasterSize))
                    width += info.advance + letterSpacing * RasterSize;
            width -= letterSpacing * RasterSize;

            float baseline = 1f - topMargin * 2f - height * 2f * .8f; // 윗부분이 topMargin 에 오도록 (글자 높이의 약 80%가 기준선 위)
            float startX = -width * unitX * .5f;

            vertices.Clear(); uvs.Clear(); colors.Clear(); triangles.Clear();
            var shadow = new Color(shadowColor.r, shadowColor.g, shadowColor.b, shadowColor.a * alpha);
            var main = new Color(color.r, color.g, color.b, color.a * alpha);
            float so = shadowOffset * height * 2f;
            AddGlyphs(f, label, startX + so / aspect, baseline - so, unitX, unit, shadow);
            AddGlyphs(f, label, startX, baseline, unitX, unit, main);

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(4, 4, 4));
        }

        void AddGlyphs(Font f, string label, float x, float y, float unitX, float unit, Color c)
        {
            foreach (var ch in label)
            {
                if (!f.GetCharacterInfo(ch, out var info, RasterSize)) continue;
                int i = vertices.Count;
                float x0 = x + info.minX * unitX, x1 = x + info.maxX * unitX;
                float y0 = y + info.minY * unit, y1 = y + info.maxY * unit;
                vertices.Add(new Vector3(x0, y0)); uvs.Add(info.uvBottomLeft);
                vertices.Add(new Vector3(x0, y1)); uvs.Add(info.uvTopLeft);
                vertices.Add(new Vector3(x1, y1)); uvs.Add(info.uvTopRight);
                vertices.Add(new Vector3(x1, y0)); uvs.Add(info.uvBottomRight);
                for (int k = 0; k < 4; k++) colors.Add(c);
                triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
                triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3);
                x += (info.advance + letterSpacing * RasterSize) * unitX;
            }
        }
    }
}
