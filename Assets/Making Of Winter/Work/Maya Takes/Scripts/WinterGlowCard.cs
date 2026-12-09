using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MakingOfWinter
{
    /// <summary>
    /// A soft halo quad around a light source that always faces the rendering camera, so distant lamps read
    /// as glowing even when their emissive part is only a few pixels.
    /// </summary>
    [ExecuteAlways]
    public sealed class WinterGlowCard : MonoBehaviour
    {
        private static readonly List<WinterGlowCard> active = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookRuntime() => Hook();

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditor() => Hook();
#endif

        private static void Hook()
        {
            RenderPipelineManager.beginCameraRendering -= Face;
            RenderPipelineManager.beginCameraRendering += Face;
        }

        private static void Face(ScriptableRenderContext context, Camera camera)
        {
            foreach (var card in active)
                card.transform.rotation = Quaternion.LookRotation(card.transform.position - camera.transform.position, camera.transform.up);
        }

        private void OnEnable() => active.Add(this);

        private void OnDisable() => active.Remove(this);
    }
}
