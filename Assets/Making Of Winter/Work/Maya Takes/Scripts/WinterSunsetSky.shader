Shader "Making Of Winter/Sunset Sky Blend"
{
    // A skybox that moves through three painted skies as the sunset advances: day, sunset, then dusk.
    Properties
    {
        [NoScaleOffset] _DayTex ("Day", Cube) = "grey" {}
        [NoScaleOffset] _SunsetTex ("Sunset", Cube) = "grey" {}
        [NoScaleOffset] _DuskTex ("Dusk", Cube) = "grey" {}
        _Blend ("Day > Sunset > Dusk", Range(0, 2)) = 0
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Exposure ("Exposure", Range(0, 4)) = 1
        _Rotation ("Rotation", Range(0, 360)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURECUBE(_DayTex);
            TEXTURECUBE(_SunsetTex);
            TEXTURECUBE(_DuskTex);
            SAMPLER(sampler_DayTex);

            CBUFFER_START(UnityPerMaterial)
                half _Blend;
                half4 _Tint;
                half _Exposure;
                float _Rotation;
            CBUFFER_END

            struct Attributes
            {
                float3 position : POSITION;
            };

            struct Interpolators
            {
                float4 position : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Interpolators Vertex(Attributes input)
            {
                Interpolators result;
                float angle = radians(_Rotation);
                float s = sin(angle), c = cos(angle);
                float3 p = input.position;
                result.position = TransformObjectToHClip(float3(c * p.x - s * p.z, p.y, s * p.x + c * p.z));
                result.direction = p;
                return result;
            }

            half4 Fragment(Interpolators input) : SV_Target
            {
                float3 direction = normalize(input.direction);
                half3 day = SAMPLE_TEXTURECUBE(_DayTex, sampler_DayTex, direction).rgb;
                half3 sunset = SAMPLE_TEXTURECUBE(_SunsetTex, sampler_DayTex, direction).rgb;
                half3 dusk = SAMPLE_TEXTURECUBE(_DuskTex, sampler_DayTex, direction).rgb;
                half3 sky = lerp(lerp(day, sunset, saturate(_Blend)), dusk, saturate(_Blend - 1));
                return half4(sky * _Tint.rgb * _Exposure, 1);
            }
            ENDHLSL
        }
    }
}
