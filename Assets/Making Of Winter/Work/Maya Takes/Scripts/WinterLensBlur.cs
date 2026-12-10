using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace MakingOfWinter
{
    /// <summary>
    /// 카메라가 초점을 찾을 때처럼 화면 전체를 강하게 흐리게 하는 렌즈 블러.
    /// Opening Focus(가우시안)보다 훨씬 강하게 흐려지도록 Bokeh 피사계 심도를 쓴다.
    /// 타임라인 애니메이션 트랙에서 Blur 값(0 = 또렷, 1 = 최대로 흐림)을 움직인다.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Volume))]
    public sealed class WinterLensBlur : MonoBehaviour
    {
        [Range(0, 1)] public float blur;
        [Tooltip("Blur 1 일 때의 렌즈 초점 거리(mm). 클수록 더 심하게 흐려진다 (최대 300)")]
        [Range(20, 300)] public float maxFocalLength = 300f;
        [Tooltip("초점이 맞는 거리(m). 아주 가깝게 두면 화면 전체가 흐려진다")]
        [Min(.1f)] public float focusDistance = .1f;
        [Tooltip("카메라 앞에서 화면 전체를 크게 흐리는 판 (Lens Blur Overlay 셰이더). 피사계 심도만으로는 부족한 흐림을 더한다")]
        public MeshRenderer overlay;
        [Tooltip("Blur 1 일 때 화면을 흐리는 반경 (화면 높이 비율)")]
        [Range(0, .1f)] public float overlayRadius = .035f;

        private static readonly int AmountId = Shader.PropertyToID("_Amount");
        private static readonly int RadiusId = Shader.PropertyToID("_Radius");
        private MaterialPropertyBlock block;
        private Volume lens;
        private DepthOfField depthOfField;
        private float previous = -1;

        private void OnEnable() => Apply();
        private void OnDidApplyAnimationProperties() => Apply();

        private void LateUpdate()
        {
            if (previous != blur)
                Apply();
        }

        private void OnDisable()
        {
            if (lens != null)
                lens.weight = 0;
            if (overlay != null)
                overlay.enabled = false;
            previous = -1;
        }

        public void Apply()
        {
            if (overlay != null)
            {
                var amountOverlay = Mathf.Clamp01(blur);
                bool visible = amountOverlay > 0.003f;
                if (overlay.enabled != visible)
                    overlay.enabled = visible;
                block ??= new MaterialPropertyBlock();
                block.SetFloat(AmountId, amountOverlay);
                block.SetFloat(RadiusId, overlayRadius);
                overlay.SetPropertyBlock(block);
            }

            if (lens == null)
                lens = GetComponent<Volume>();
            if (lens.sharedProfile == null)
                return;
            if (depthOfField == null && !lens.sharedProfile.TryGet(out depthOfField))
                return;

            previous = blur;
            var amount = Mathf.Clamp01(blur);
            lens.weight = amount > 0.003f ? 1 : 0;
            depthOfField.mode.Override(DepthOfFieldMode.Bokeh);
            depthOfField.focusDistance.Override(focusDistance);
            depthOfField.aperture.Override(1f);
            // 부드럽게 커지도록 제곱 곡선
            depthOfField.focalLength.Override(Mathf.Lerp(1f, maxFocalLength, amount * amount));
        }
    }
}
