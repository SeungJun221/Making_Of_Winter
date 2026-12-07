using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace MakingOfWinter
{
    [ExecuteAlways]
    [RequireComponent(typeof(Volume))]
    public sealed class WinterOpeningFocus : MonoBehaviour
    {
        [Range(0, 1)] public float defocus;
        [Min(.1f)] public float subjectDistance = 1.45f;

        private Volume lens;
        private DepthOfField depthOfField;
        private float previousAmount = -1;
        private float previousDistance = -1;

        private void OnEnable() => Apply();
        private void OnDidApplyAnimationProperties() => Apply();

        private void LateUpdate()
        {
            if (previousAmount != defocus || previousDistance != subjectDistance)
                Apply();
        }

        private void OnDisable()
        {
            if (lens != null)
                lens.weight = 0;
            previousAmount = -1;
        }

        public void Apply()
        {
            if (lens == null)
                lens = GetComponent<Volume>();
            if (lens.sharedProfile == null)
                return;
            if (depthOfField == null && !lens.profile.TryGet(out depthOfField))
                return;

            previousAmount = defocus;
            previousDistance = subjectDistance;
            var amount = Mathf.Clamp01(defocus);
            lens.weight = amount > 0.003f ? 1 : 0;
            depthOfField.gaussianStart.value = Mathf.Lerp(subjectDistance * 1.08f, 0.035f, amount);
            depthOfField.gaussianEnd.value = Mathf.Lerp(subjectDistance * 1.65f, 0.25f, amount);
            depthOfField.gaussianMaxRadius.value = Mathf.Lerp(.5f, 1.5f, amount);
        }
    }
}
