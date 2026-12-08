using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;

namespace MakingOfWinter
{
    /// <summary>
    /// A few big, soft snowflakes drifting down right in front of the lens for a moment. Placed from
    /// Timeline time, so scrubbing, preview and recording all match. Uses the falling-snow material,
    /// so the flakes take the same sunset tint as the rest of the snow.
    /// </summary>
    [ExecuteAlways]
    public sealed class WinterLensSnow : MonoBehaviour
    {
        public PlayableDirector sequence;
        public Camera lens;
        [Tooltip("Soft round flake material (Making Of Winter/Soft Falling Snow).")]
        public Material material;

        [Header("Timing (timeline seconds)")]
        [Tooltip("Flakes are only drawn inside this window, e.g. one cut.")]
        public float showFrom = 10.25f;
        public float showUntil = 14.583f;
        [Tooltip("Flakes start falling in from the top of the frame between these times.")]
        public float firstFlake = 10.35f;
        public float lastFlake = 12.4f;

        [Header("Flakes")]
        [Range(1, 40)] public int count = 11;
        public int seed = 266;
        [Tooltip("Seconds to fall through the frame.")]
        public Vector2 fallTime = new(1.7f, 2.8f);
        [Tooltip("Distance from the lens, in the camera's world units.")]
        public Vector2 distance = new(.18f, .9f);
        [Tooltip("Flake size as a fraction of the frame height; nearer flakes get the larger end.")]
        public Vector2 size = new(.035f, .11f);
        [Tooltip("Opacity; nearer, larger flakes are fainter, like out-of-focus bokeh.")]
        public Vector2 opacity = new(.35f, .85f);
        [Tooltip("Sideways sway as a fraction of the frame width.")]
        [Range(0, .2f)] public float sway = .04f;
        [Tooltip("Wind: how far each flake drifts sideways while falling through the frame, as a fraction of its width.")]
        [Range(-.5f, .5f)] public float wind;
        [Tooltip("How much of the flake is solid before its soft edge; larger hides more behind it.")]
        [Range(0, .9f)] public float core = .12f;
        [Tooltip("Optional horizontal place of each flake in the frame (0 left, 1 right), e.g. over a character. Negative or missing: random.")]
        public float[] across;
        [Tooltip("Optional timeline second each flake enters the top of the frame, to time it exactly. Negative or missing: spread between First and Last Flake.")]
        public float[] starts;

        private static readonly List<WinterLensSnow> active = new();
        private MaterialPropertyBlock properties;
        private Mesh quad;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookRuntime() => Hook();

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditor() => Hook();
#endif

        private static void Hook()
        {
            RenderPipelineManager.beginCameraRendering -= Draw;
            RenderPipelineManager.beginCameraRendering += Draw;
        }

        private static void Draw(ScriptableRenderContext context, Camera camera)
        {
            foreach (var snow in active)
                snow.DrawFor(camera);
        }

        private void OnEnable()
        {
            active.Add(this);
            properties ??= new MaterialPropertyBlock();
        }

        private void OnDisable()
        {
            active.Remove(this);
            if (quad != null)
            {
                if (Application.isPlaying)
                    Destroy(quad);
                else
                    DestroyImmediate(quad);
                quad = null;
            }
        }

        private void DrawFor(Camera camera)
        {
            if (sequence == null || material == null || lens == null || camera != lens)
                return;
            float now = (float)sequence.time;
            if (now < showFrom || now >= showUntil)
                return;
            // Unity's own null check, so a mesh destroyed elsewhere is rebuilt.
            if (quad == null)
                quad = BuildQuad();
            var tint = material.HasProperty("_Tint") ? material.GetColor("_Tint") : Color.white;
            float frame = 2 * Mathf.Tan(lens.fieldOfView * .5f * Mathf.Deg2Rad);
            var random = new System.Random(seed);
            for (int i = 0; i < count; i++)
            {
                // Spread the starts evenly with a little jitter, so the flakes never bunch up.
                float slot = count > 1 ? i / (count - 1f) : .5f;
                float start = Mathf.Lerp(firstFlake, lastFlake, slot) + (Next(random) - .5f) * (lastFlake - firstFlake) / count;
                float fall = Mathf.Lerp(fallTime.x, fallTime.y, Next(random));
                float near = Next(random);
                float x = Mathf.Lerp(.08f, .92f, Next(random));
                if (across != null && i < across.Length && across[i] >= 0)
                    x = across[i];
                if (starts != null && i < starts.Length && starts[i] >= 0)
                    start = starts[i];
                float phase = Next(random) * Mathf.PI * 2;
                float t = (now - start) / fall;
                if (t < 0 || t > 1)
                    continue;
                float depth = Mathf.Lerp(distance.y, distance.x, near);
                float diameter = Mathf.Lerp(size.x, size.y, near);
                // From just above the frame to just below it, swaying gently.
                float y = Mathf.Lerp(1 + diameter, -diameter, t);
                float drift = x + wind * (t - .5f) + sway * Mathf.Sin(phase + t * Mathf.PI * 2.2f);
                var position = lens.ViewportToWorldPoint(new Vector3(drift, y, depth));
                float world = diameter * frame * depth;
                var color = tint;
                color.a *= Mathf.Lerp(opacity.y, opacity.x, near);
                properties.SetColor("_Tint", color);
                properties.SetFloat("_Core", core);
                Graphics.DrawMesh(quad, Matrix4x4.TRS(position, lens.transform.rotation, Vector3.one * world), material,
                    gameObject.layer, camera, 0, properties, ShadowCastingMode.Off, false);
            }
        }

        private static float Next(System.Random random) => (float)random.NextDouble();

        private static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "Lens snowflake", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(new[] { new Vector3(-.5f, -.5f), new Vector3(.5f, -.5f), new Vector3(-.5f, .5f), new Vector3(.5f, .5f) });
            mesh.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
            mesh.SetColors(new[] { Color.white, Color.white, Color.white, Color.white });
            mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
