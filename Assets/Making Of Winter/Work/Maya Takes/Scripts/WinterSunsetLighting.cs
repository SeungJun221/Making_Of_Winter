using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    /// <summary>
    /// Holds the ski resort at bright midday, then eases it into a darkening sunset from the middle
    /// of the film to the end. Each cut holds nearly steady light; the sunset advances mostly at cuts.
    /// </summary>
    [ExecuteAlways]
    public sealed class WinterSunsetLighting : MonoBehaviour
    {
        [System.Serializable]
        public struct CutTone
        {
            [Tooltip("Clip name on the cut track.")]
            public string cut;
            [Tooltip("0 keeps the sunset colour; 1 makes sunlight and white balance neutral for close-ups.")]
            [Range(0, 1)] public float neutralize;
            [Tooltip("Pushes this cut further into the sunset (darker, warmer); negative brings it back toward daylight.")]
            [Range(-.3f, .3f)] public float deepen;
        }

        public PlayableDirector sequence;
        [Tooltip("Timeline seconds where the sunset begins. Before this the scene stays at full daylight.")]
        public float sunsetStart = 30.958f;
        [Tooltip("How far the sunset has already gone in the first sunset cut, so it shows from that cut on.")]
        [Range(0, .5f)] public float sunsetFirstStep = .15f;
        [Tooltip("Timeline seconds where the sunset reaches its darkest.")]
        public float sunsetEnd = 59.67f;
        [Tooltip("Track whose clips mark the cuts.")]
        public string cutTrackName = "Maya Source Takes";
        [Tooltip("How much of the change toward the next cut happens inside a cut. 0 holds each cut steady.")]
        [Range(0, 1)] public float driftWithinCut = .1f;
        [Tooltip("The sunset stops deepening once this cut starts; after it only After Hold Darkening is added.")]
        public string holdCut = "Making_Of_Winter_21";
        [Range(0, .3f)] public float afterHoldDarkening = .04f;
        [Tooltip("Cuts that carry on the light of the cut before them: the sunset does not step at their start.")]
        public string[] continuousCuts = { "Making_Of_Winter_16" };
        [Tooltip("Per-cut colour relief, e.g. so skin in a close-up does not read as red.")]
        public CutTone[] cutTones;
        public Color neutralSun = new(1f, .88f, .8f);

        [Header("Lights")]
        public Light sun;
        public Light fill;
        public Gradient sunColor;
        public AnimationCurve sunIntensity = new(new Keyframe(0, 1.9f), new Keyframe(1, .3f));
        public AnimationCurve sunElevation = new(new Keyframe(0, 58), new Keyframe(1, 4));
        public float sunAzimuth = 208;
        public Gradient fillColor;
        public AnimationCurve fillIntensity = new(new Keyframe(0, .6f), new Keyframe(1, .12f));

        [Header("Environment")]
        public Gradient ambientColor;
        public Gradient fogColor;
        public AnimationCurve fogDensity = new(new Keyframe(0, .0008f), new Keyframe(1, .0035f));
        public AnimationCurve reflectionIntensity = new(new Keyframe(0, 1), new Keyframe(1, .3f));
        public Material sky;
        public Gradient skyTint;
        public AnimationCurve skyExposure = new(new Keyframe(0, 1.5f), new Keyframe(1, .45f));
        public AnimationCurve atmosphereThickness = new(new Keyframe(0, .8f), new Keyframe(1, 2.2f));
        [Tooltip("For a painted sky (Making Of Winter/Sunset Sky Blend): 0 day, 1 sunset, 2 dusk, over the sunset.")]
        public AnimationCurve paintedSkyBlend = new(new Keyframe(0, 0), new Keyframe(.55f, 1), new Keyframe(1, 1.7f));
        [Tooltip("For a painted sky: brightness over the sunset, so the sky darkens with the scene.")]
        public AnimationCurve paintedSkyExposure = new(new Keyframe(0, 1), new Keyframe(.55f, .95f), new Keyframe(1, .6f));
        [Tooltip("Falling snow is unlit, so it is tinted to sit inside the light.")]
        public Material snow;
        public Gradient snowTint;

        [Header("Grade")]
        public VolumeProfile grade;
        public AnimationCurve postExposure = new(new Keyframe(0, .35f), new Keyframe(1, -.9f));
        public AnimationCurve whiteBalance = new(new Keyframe(0, -4), new Keyframe(1, 28));
        [Tooltip("White balance tint over the sunset; positive leans magenta, so the warmth reads red rather than yellow.")]
        public AnimationCurve whiteBalanceTint = new(new Keyframe(0, 0), new Keyframe(1, 0));

        [Header("Preview")]
        [Range(0, 1)] public float progress;

        [System.NonSerialized] private readonly List<double> cutStarts = new();
        [System.NonSerialized] private PlayableAsset cachedTimeline;
        [System.NonSerialized] private string cachedLayout;
        [System.NonSerialized] private double holdTime = -1;
        [System.NonSerialized] private readonly List<TimelineClip> cutClips = new();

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
            foreach (var lighting in active)
                lighting.Refresh();
        }

        private static readonly List<WinterSunsetLighting> active = new();

        private void OnEnable() => active.Add(this);

        private void OnDisable() => active.Remove(this);

        private void LateUpdate() => Refresh();

        public void Refresh()
        {
            if (!isActiveAndEnabled)
                return;
            CutTone tone = default;
            if (sequence != null)
            {
                float sunset = Progress(sequence.time); // also reads the cuts ToneAt uses
                tone = ToneAt(sequence.time);
                progress = Mathf.Clamp01(sunset + tone.deepen);
            }
            Evaluate(progress);
            if (sequence != null)
                Neutralize(tone.neutralize);
        }

        private CutTone ToneAt(double time)
        {
            if (cutTones == null || cutTones.Length == 0)
                return default;
            var clip = cutClips.FirstOrDefault(c => time >= c.start && time < c.end);
            if (clip == null)
                return default;
            foreach (var tone in cutTones)
                if (tone.cut == clip.displayName)
                    return tone;
            return default;
        }

        private void Neutralize(float amount)
        {
            if (amount <= 0)
                return;
            if (sun != null)
                sun.color = Color.Lerp(sun.color, neutralSun, amount);
            if (grade != null && grade.TryGet<WhiteBalance>(out var balance))
            {
                balance.temperature.value = Mathf.Lerp(balance.temperature.value, 0, amount);
                balance.tint.value = Mathf.Lerp(balance.tint.value, 0, amount);
            }
        }

        private float Progress(double time)
        {
            CacheCuts();
            int cut = cutStarts.FindLastIndex(start => start <= time);
            if (cut < 0)
                return Sunset(time);
            double start = cutStarts[cut];
            double end = cut + 1 < cutStarts.Count ? cutStarts[cut + 1] : sequence.duration;
            float within = end > start ? (float)((time - start) / (end - start)) : 0;
            // Centred on the middle of the cut, so each cut sits halfway between its neighbours and the steps stay even.
            return Sunset(start + (end - start) * (.5 + driftWithinCut * (Mathf.Clamp01(within) - .5)));
        }

        private float Sunset(double time)
        {
            if (holdTime >= 0 && time > holdTime)
            {
                float extra = sequence.duration > holdTime ? Mathf.InverseLerp((float)holdTime, (float)sequence.duration, (float)time) : 1;
                return Mathf.Min(1, Curve(holdTime) + afterHoldDarkening * extra);
            }
            return Curve(time);
        }

        private float Curve(double time)
        {
            if (time < sunsetStart - 1e-3)
                return 0;
            if (sunsetEnd <= sunsetStart)
                return 1;
            return Mathf.Lerp(sunsetFirstStep, 1, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(sunsetStart, sunsetEnd, (float)time)));
        }

        private void CacheCuts()
        {
            var timeline = sequence.playableAsset as TimelineAsset;
            var track = timeline == null ? null : timeline.GetOutputTracks().FirstOrDefault(t => t.name == cutTrackName);
            var clips = track == null ? new List<TimelineClip>() : track.GetClips().ToList();
            // Re-read whenever clips move, so retiming the edit re-spaces the steps.
            var continuous = continuousCuts ?? System.Array.Empty<string>();
            string layout = string.Join(",", clips.Select(c => c.start.ToString("F3") + "-" + c.end.ToString("F3")))
                + "|" + string.Join(",", continuous);
            if (timeline == cachedTimeline && layout == cachedLayout)
                return;
            cachedTimeline = timeline;
            cachedLayout = layout;
            cutClips.Clear();
            cutClips.AddRange(clips);
            var hold = clips.FirstOrDefault(c => c.displayName == holdCut);
            holdTime = hold != null ? hold.start : -1;
            cutStarts.Clear();
            // A gap between takes is its own shot, so take ends count as cuts too; slivers belong to the shot before.
            var bounds = clips.SelectMany(c => new[] { c.start, c.end }).Where(t => t < sequence.duration - 1e-3)
                .Select(t => System.Math.Round(t, 3)).Distinct().OrderBy(t => t).ToList();
            var carried = clips.Where(c => continuous.Contains(c.displayName)).Select(c => System.Math.Round(c.start, 3)).ToList();
            bounds.RemoveAll(t => t > 0 && carried.Contains(t));
            for (int i = 0; i < bounds.Count; i++)
            {
                double next = i + 1 < bounds.Count ? bounds[i + 1] : sequence.duration;
                if (i == 0 || next - bounds[i] >= .5)
                    cutStarts.Add(bounds[i]);
            }
        }

        public void Evaluate(float t)
        {
            if (sun != null)
            {
                sun.color = sunColor.Evaluate(t);
                sun.intensity = sunIntensity.Evaluate(t);
                sun.transform.rotation = Quaternion.Euler(sunElevation.Evaluate(t), sunAzimuth, 0);
            }
            if (fill != null)
            {
                fill.color = fillColor.Evaluate(t);
                fill.intensity = fillIntensity.Evaluate(t);
            }

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambientColor.Evaluate(t);
            RenderSettings.fogColor = fogColor.Evaluate(t);
            RenderSettings.fogDensity = fogDensity.Evaluate(t);
            RenderSettings.reflectionIntensity = reflectionIntensity.Evaluate(t);

            if (snow != null && snowTint != null)
                snow.SetColor("_Tint", snowTint.Evaluate(t));

            if (sky != null && sky.HasProperty("_Blend"))
            {
                sky.SetFloat("_Blend", paintedSkyBlend.Evaluate(t));
                sky.SetFloat("_Exposure", paintedSkyExposure.Evaluate(t));
            }
            else if (sky != null)
            {
                sky.SetColor("_SkyTint", skyTint.Evaluate(t));
                sky.SetFloat("_Exposure", skyExposure.Evaluate(t));
                sky.SetFloat("_AtmosphereThickness", atmosphereThickness.Evaluate(t));
            }

            if (grade != null)
            {
                if (grade.TryGet<ColorAdjustments>(out var color))
                {
                    color.postExposure.overrideState = true;
                    color.postExposure.value = postExposure.Evaluate(t);
                }
                if (grade.TryGet<WhiteBalance>(out var balance))
                {
                    balance.temperature.overrideState = true;
                    balance.temperature.value = whiteBalance.Evaluate(t);
                    balance.tint.overrideState = true;
                    balance.tint.value = whiteBalanceTint.Evaluate(t);
                }
            }
        }
    }
}
