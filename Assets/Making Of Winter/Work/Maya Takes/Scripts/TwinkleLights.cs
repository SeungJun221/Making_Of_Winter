using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;

namespace MakingOfWinter
{
    /// <summary>
    /// Makes decoration lights twinkle on and off. The bulbs are split into groups, each group a submesh
    /// with its own material slot; every group blinks on its own rhythm, so the bulbs look individual.
    /// Runs on the timeline's time, so scrubbing and recording show the same twinkle.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Renderer))]
    public sealed class TwinkleLights : MonoBehaviour
    {
        [System.Serializable]
        public struct Group
        {
            [Tooltip("Material slot of the submesh holding this group's bulbs.")]
            public int materialIndex;
            [ColorUsage(false, true)] public Color emission;
            [Tooltip("0 blinks fully on and off; 1 stays steadily lit.")]
            [Range(0, 1)] public float steadiness;
        }

        public PlayableDirector sequence;
        public Group[] groups;
        [Tooltip("Average blinks per second.")]
        public float speed = .8f;
        [Tooltip("Brightness of a bulb while it is off.")]
        [Range(0, 1)] public float offLevel = .1f;
        [Tooltip("How soft the switch between on and off is.")]
        [Range(.01f, 1)] public float softness = .25f;
        public int seed = 1;

        [Header("Lights that follow the bulbs")]
        public Light[] lights;
        [Tooltip("Light intensity with every bulb fully on.")]
        public float[] lightIntensities;
        [Tooltip("How much the lights dim along with the bulbs.")]
        [Range(0, 1)] public float lightFollow = .4f;

        [Tooltip("Overall multiplier for bulbs and lights, e.g. driven brighter at night.")]
        [System.NonSerialized] public float brightness = 1;

        [System.NonSerialized] private Renderer target;
        [System.NonSerialized] private MaterialPropertyBlock block;

        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly List<TwinkleLights> active = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookRuntime() => Hook();

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditor() => Hook();
#endif

        private static void Hook()
        {
            RenderPipelineManager.beginContextRendering -= Apply;
            RenderPipelineManager.beginContextRendering += Apply;
        }

        private static void Apply(ScriptableRenderContext context, List<Camera> cameras)
        {
            foreach (var twinkle in active)
                twinkle.Refresh();
        }

        private void OnEnable() => active.Add(this);

        private void OnDisable()
        {
            active.Remove(this);
            if (target != null && groups != null)
                foreach (var group in groups)
                    target.SetPropertyBlock(null, group.materialIndex);
        }

        private void LateUpdate() => Refresh();

        public void Refresh()
        {
            if (!isActiveAndEnabled || groups == null)
                return;
            if (target == null)
                target = GetComponent<Renderer>();
            block ??= new MaterialPropertyBlock();

            float time = sequence != null ? (float)sequence.time : Application.isPlaying ? Time.time : 0;
            float total = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                float level = Mathf.Lerp(Brightness(i, time), 1, groups[i].steadiness);
                total += level;
                target.GetPropertyBlock(block, groups[i].materialIndex);
                block.SetColor(EmissionColor, groups[i].emission * (level * brightness));
                target.SetPropertyBlock(block, groups[i].materialIndex);
            }

            if (lights == null || lightIntensities == null)
                return;
            float average = groups.Length > 0 ? total / groups.Length : 1;
            for (int i = 0; i < lights.Length && i < lightIntensities.Length; i++)
                if (lights[i] != null)
                    lights[i].intensity = lightIntensities[i] * Mathf.Lerp(1, average, lightFollow) * brightness;
        }

        // Each group gets its own speed and phase from the seed, and switches between on and off.
        private float Brightness(int group, float time)
        {
            var random = new System.Random(seed * 7919 + group * 104729);
            float rate = speed * (.6f + .8f * (float)random.NextDouble());
            float phase = (float)random.NextDouble();
            float wave = Mathf.Sin(2 * Mathf.PI * (time * rate + phase));
            float on = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-softness, softness, wave));
            return Mathf.Lerp(offLevel, 1, on);
        }
    }
}
