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
            SetBallsHidden(true);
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
                if (now < times[first] || now - shutter > times[last])
                    continue;
                for (int s = 0; s < samples; s++)
                {
                    float t = now - shutter * s / (samples - 1);
                    if (t < times[first] || t > times[last])
                        continue;
                    Sample(first, last, t, out var position, out var rotation, out var scale);
                    Graphics.DrawMesh(ballMesh, parent * Matrix4x4.TRS(position, rotation, scale), blurMaterial,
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
