using UnityEngine;
using UnityEngine.Rendering;

namespace MakingOfWinter
{
    [ExecuteAlways]
    public sealed class WinterRecBlackout : MonoBehaviour
    {
        public MeshRenderer viewfinder;
        public GameObject blackoutCue;
        public Material viewingMaterial;
        public Material blackoutMaterial;
        public Material poweredOffMaterial;
        public UnityEngine.Playables.PlayableDirector sequence;
        public double powerOffAt = -1;
        public bool directOverlay;

        private static Mesh quad;
        private static MaterialPropertyBlock overlayProperties;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookRuntime() => Hook();

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditor() => Hook();
#endif

        private static void Hook()
        {
            RenderPipelineManager.beginCameraRendering -= Apply;
            RenderPipelineManager.beginCameraRendering += Apply;
            RenderPipelineManager.endCameraRendering -= DrawOverlay;
            RenderPipelineManager.endCameraRendering += DrawOverlay;
        }

        private static void Apply(ScriptableRenderContext context, Camera camera)
        {
            if (camera.TryGetComponent<WinterRecBlackout>(out var state))
                state.Refresh();
        }

        private static void DrawOverlay(ScriptableRenderContext context, Camera camera)
        {
            if (!camera.TryGetComponent<WinterRecBlackout>(out var state) || !state.directOverlay ||
                !state.isActiveAndEnabled || state.CurrentMaterial() is not Material material)
                return;

            if (quad == null)
            {
                quad = new Mesh { name = "REC screen quad", hideFlags = HideFlags.HideAndDontSave };
                quad.vertices = new[]
                {
                    new Vector3(-.5f, -.5f), new Vector3(.5f, -.5f),
                    new Vector3(.5f, .5f), new Vector3(-.5f, .5f),
                };
                quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                overlayProperties = new MaterialPropertyBlock();
                quad.UploadMeshData(true);
            }

            bool flip = camera.targetTexture != null && SystemInfo.graphicsUVStartsAtTop;
            overlayProperties.SetFloat("_DirectOverlay", flip ? -1 : 1);
            var target = camera.targetTexture != null
                ? new RenderTargetIdentifier(camera.targetTexture)
                : new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
            var commands = CommandBufferPool.Get("REC Viewfinder");
            commands.SetRenderTarget(target);
            commands.SetViewport(camera.pixelRect);
            commands.DrawMesh(quad, Matrix4x4.identity, material, 0, 0, overlayProperties);
            context.ExecuteCommandBuffer(commands);
            CommandBufferPool.Release(commands);
            context.Submit();
        }

        private Material CurrentMaterial()
        {
            bool off = poweredOffMaterial != null && sequence != null && sequence.playableGraph.IsValid() &&
                powerOffAt >= 0 && sequence.time >= powerOffAt;
            return off ? poweredOffMaterial : blackoutCue != null && blackoutCue.activeSelf ? blackoutMaterial : viewingMaterial;
        }

        public void Refresh()
        {
            if (!directOverlay && viewfinder != null && blackoutCue != null)
            {
                var material = CurrentMaterial();
                if (material != null && viewfinder.sharedMaterial != material)
                    viewfinder.sharedMaterial = material;
            }
        }
    }
}
