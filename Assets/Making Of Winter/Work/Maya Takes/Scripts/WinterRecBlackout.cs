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
        }

        private static void Apply(ScriptableRenderContext context, Camera camera)
        {
            if (camera.TryGetComponent<WinterRecBlackout>(out var state))
                state.Refresh();
        }

        public void Refresh()
        {
            if (viewfinder != null && blackoutCue != null)
            {
                bool off = poweredOffMaterial != null && sequence != null && sequence.playableGraph.IsValid() &&
                    powerOffAt >= 0 && sequence.time >= powerOffAt;
                var material = off ? poweredOffMaterial : blackoutCue.activeSelf ? blackoutMaterial : viewingMaterial;
                if (material != null && viewfinder.sharedMaterial != material)
                    viewfinder.sharedMaterial = material;
            }
        }
    }
}
