// 카메라 바로 앞의 판에 그려서, 그때까지 그려진 화면(_CameraOpaqueTexture)을 크게 흐린 것으로 덮는다.
// WinterLensBlur 가 _Amount(0..1) 를 움직인다. 카메라의 Opaque Texture 가 켜져 있어야 한다.
Shader "Making Of Winter/Lens Blur Overlay"
{
    Properties
    {
        _Radius ("Radius (화면 높이 비율)", Float) = 0.035
        _Amount ("Amount", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+999" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One Zero

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float _Radius;
            float _Amount;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 screenPos : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.screenPos = ComputeScreenPos(o.positionCS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.screenPos.xy / i.screenPos.w;
                float aspect = _ScreenParams.y / _ScreenParams.x;
                float radius = _Radius * _Amount;

                half3 sum = SampleSceneColor(uv);
                float weight = 1;
                // 고리 5개 x 14방향 원형 샘플 (바깥으로 갈수록 가중치를 조금 낮춰 부드럽게)
                [unroll] for (int r = 1; r <= 5; r++)
                {
                    float ringRadius = radius * r / 5.0;
                    float ringWeight = 1.0 - r * 0.08;
                    [unroll] for (int k = 0; k < 14; k++)
                    {
                        float a = (k + r * 0.5) * 6.2831853 / 14.0;
                        float2 offset = float2(cos(a) * aspect, sin(a)) * ringRadius;
                        sum += SampleSceneColor(saturate(uv + offset)) * ringWeight;
                        weight += ringWeight;
                    }
                }
                return half4(sum / weight, 1);
            }
            ENDHLSL
        }
    }
}
