Shader "Making Of Winter/Soft Falling Snow"
{
    Properties
    {
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Core ("Solid Core", Range(0, .9)) = .12
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            half4 _Tint;
            half _Core;

            struct Attributes
            {
                float3 position : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Interpolators
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Interpolators Vertex(Attributes input)
            {
                Interpolators result;
                result.position = TransformObjectToHClip(input.position);
                result.uv = input.uv;
                result.color = input.color;
                return result;
            }

            half4 Fragment(Interpolators input) : SV_Target
            {
                half radius = length(input.uv * 2 - 1);
                half softness = 1 - smoothstep(_Core, 1, radius);
                return half4(input.color.rgb * _Tint.rgb, input.color.a * softness * _Tint.a);
            }
            ENDHLSL
        }
    }
}
