using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;

namespace MakingOfWinter
{
    /// <summary>
    /// Camera-style motion blur for the fast snowball barrage. Each ball is drawn several times across the
    /// shutter from Timeline time, so scrubbing, preview and recording all match.
    /// </summary>
    [ExecuteAlways]
    public sealed class WinterSnowballBlur : MonoBehaviour
    {
        public PlayableDirector sequence;
        public Mesh ballMesh;
        public Material blurMaterial;
        [Tooltip("The animated snowballs; they are hidden and drawn blurred instead.")]
        public Renderer[] balls;

        [Header("Baked flights (timeline seconds, local to this object's parent)")]
        public float[] times;
        public Vector3[] positions;
        public Quaternion[] rotations;
        public Vector3[] scales;
        public int[] flightStarts;

        [Header("Blur")]
        [Tooltip("Exposure time of one frame; 1/48 s is a 180° shutter at 24 fps.")]
        public float shutter = 1 / 48f;
        [Range(2, 32)] public int samples = 20;
        [Range(0, 1)] public float sampleOpacity = .16f;
        [Tooltip("Hide each ball (same index as its flight) only while its flight is drawn, so it shows normally before and after, e.g. while held.")]
        public bool hideOnlyInFlight;
        [Tooltip("Stretches each sample along its motion by speed times this many seconds, so a fast ball reads as a streak.")]
        [Min(0)] public float velocityStretch;

        private static readonly List<WinterSnowballBlur> active = new();
        private MaterialPropertyBlock properties;
        private Color baseColor = Color.white;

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
            foreach (var blur in active)
                blur.DrawFor(camera);
        }

        private void OnEnable()
        {
            active.Add(this);
            properties ??= new MaterialPropertyBlock();
            if (blurMaterial != null && blurMaterial.HasProperty("_BaseColor"))
                baseColor = blurMaterial.GetColor("_BaseColor");
            SetBallsHidden(!hideOnlyInFlight);
        }

        private void OnDisable()
        {
            active.Remove(this);
            SetBallsHidden(false);
        }

        private void SetBallsHidden(bool hidden)
        {
            if (balls == null)
                return;
            foreach (var ball in balls)
                if (ball != null)
                    ball.forceRenderingOff = hidden;
        }

        private void DrawFor(Camera camera)
        {
            if (sequence == null || ballMesh == null || blurMaterial == null || flightStarts == null)
                return;
            float now = (float)sequence.time;
            var parent = transform.parent != null ? transform.parent.localToWorldMatrix : Matrix4x4.identity;
            var color = baseColor;
            color.a = sampleOpacity;
            properties.SetColor("_BaseColor", color);

            for (int ball = 0; ball < flightStarts.Length; ball++)
            {
                int first = flightStarts[ball];
                int last = (ball + 1 < flightStarts.Length ? flightStarts[ball + 1] : times.Length) - 1;
                bool inFlight = now >= times[first] && now - shutter <= times[last];
                if (hideOnlyInFlight && balls != null && ball < balls.Length && balls[ball] != null)
                    balls[ball].forceRenderingOff = inFlight;
                if (!inFlight)
                    continue;
                for (int s = 0; s < samples; s++)
                {
                    float t = now - shutter * s / (samples - 1);
                    if (t < times[first] || t > times[last])
                        continue;
                    Sample(first, last, t, out var position, out var rotation, out var scale);
                    var matrix = Matrix4x4.TRS(position, rotation, scale);
                    if (velocityStretch > 0)
                    {
                        Sample(first, last, Mathf.Max(times[first], t - 1 / 120f), out var before, out _, out _);
                        Sample(first, last, Mathf.Min(times[last], t + 1 / 120f), out var after, out _, out _);
                        float span = Mathf.Min(times[last], t + 1 / 120f) - Mathf.Max(times[first], t - 1 / 120f);
                        var velocity = span > 1e-5f ? (after - before) / span : Vector3.zero;
                        float diameter = Mathf.Max(1e-4f, scale.magnitude / Mathf.Sqrt(3));
                        if (velocity.sqrMagnitude > 1e-6f)
                        {
                            var dir = velocity.normalized;
                            float extra = velocity.magnitude * velocityStretch / diameter;
                            // Stretch about the ball's centre along its direction of travel.
                            var stretch = Matrix4x4.identity;
                            for (int r = 0; r < 3; r++)
                                for (int c = 0; c < 3; c++)
                                    stretch[r, c] += extra * dir[r] * dir[c];
                            matrix = Matrix4x4.Translate(position) * stretch * Matrix4x4.Translate(-position) * matrix;
                        }
                    }
                    Graphics.DrawMesh(ballMesh, parent * matrix, blurMaterial,
                        gameObject.layer, camera, 0, properties, ShadowCastingMode.Off, false);
                }
            }
        }

        private void Sample(int first, int last, float time, out Vector3 position, out Quaternion rotation, out Vector3 scale)
        {
            int index = Array.BinarySearch(times, first, last - first + 1, time);
            if (index < 0)
                index = ~index - 1;
            index = Mathf.Clamp(index, first, last - 1);
            float weight = Mathf.InverseLerp(times[index], times[index + 1], time);
            position = Vector3.Lerp(positions[index], positions[index + 1], weight);
            rotation = Quaternion.Slerp(rotations[index], rotations[index + 1], weight);
            scale = Vector3.Lerp(scales[index], scales[index + 1], weight);
        }
    }
}
