Shader "Making Of Winter/Vlog Viewfinder"
{
    Properties
    {
        [Toggle] _Blackout ("REC over black", Float) = 0
        _CameraOffset ("Local camera offset", Float) = 0.2
        [HideInInspector] _DirectOverlay ("Direct screen overlay", Float) = 0
        _BlinkPeriod ("REC dot blink period (seconds, 0 = steady)", Float) = 1
        _BlinkOn ("REC dot on fraction", Range(0.1, 0.95)) = 0.6
        _RecScale ("REC dot and lettering size", Range(0.5, 3)) = 1
        _RecGap ("Extra space between REC dot and lettering", Range(0, 20)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Overlay" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Blackout;
                float _CameraOffset;
                float _DirectOverlay;
                float _BlinkPeriod;
                float _BlinkOn;
                float _RecScale;
                float _RecGap;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 cameraOS = TransformWorldToObject(GetCameraPositionWS());
                bool direct = abs(_DirectOverlay) > 0.5;
                bool recordingCamera = direct || distance(cameraOS, float3(0.0, 0.0, -_CameraOffset)) < 0.004;
                float ySign = direct ? _DirectOverlay : _ProjectionParams.x;
                float2 clipXY = input.positionOS.xy * float2(2.0, 2.0 * ySign);
                output.positionCS = float4(recordingCamera ? clipXY : float2(3.0, 3.0), 0.5, 1.0);
                output.uv = input.uv;
                return output;
            }

            float Stroke(float2 p, float2 a, float2 b, float width)
            {
                float2 segment = b - a;
                float fraction = saturate(dot(p - a, segment) / dot(segment, segment));
                float t = length(p - a - fraction * segment);
                float aa = max(fwidth(t), 0.75);
                return 1.0 - smoothstep(width - aa * 0.5, width + aa * 0.5, t);
            }

            float RecText(float2 p)
            {
                float r = Stroke(p, float2(0, 15), float2(0, 0), 1.45);
                r = max(r, Stroke(p, float2(0, 0), float2(8, 0), 1.45));
                r = max(r, Stroke(p, float2(8, 0), float2(10, 2), 1.45));
                r = max(r, Stroke(p, float2(10, 2), float2(10, 6), 1.45));
                r = max(r, Stroke(p, float2(10, 6), float2(8, 8), 1.45));
                r = max(r, Stroke(p, float2(8, 8), float2(0, 8), 1.45));
                r = max(r, Stroke(p, float2(5, 8), float2(10, 15), 1.45));

                float e = Stroke(p, float2(17, 0), float2(17, 15), 1.45);
                e = max(e, Stroke(p, float2(17, 0), float2(27, 0), 1.45));
                e = max(e, Stroke(p, float2(17, 7.5), float2(25, 7.5), 1.45));
                e = max(e, Stroke(p, float2(17, 15), float2(27, 15), 1.45));

                float c = Stroke(p, float2(43, 0), float2(35, 0), 1.45);
                c = max(c, Stroke(p, float2(35, 0), float2(33, 2), 1.45));
                c = max(c, Stroke(p, float2(33, 2), float2(33, 13), 1.45));
                c = max(c, Stroke(p, float2(33, 13), float2(35, 15), 1.45));
                c = max(c, Stroke(p, float2(35, 15), float2(43, 15), 1.45));
                return max(max(r, e), c);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 extent = float2(_ScreenParams.x / _ScreenParams.y, 1.0) * 1080.0;
                float2 p = float2(input.uv.x, 1.0 - input.uv.y) * extent;
                float2 edge = min(p, extent - p);
                float2 corner = edge - float2(36.0, 35.0);
                float mask = max(Stroke(corner, float2(0, 0), float2(24, 0), 1.15),
                    Stroke(corner, float2(0, 0), float2(0, 24), 1.15)) * 0.58 * (1.0 - _Blackout);

                // REC indicator (red dot + lettering) is scaled around its top-left corner, so it grows away from the frame corner.
                float2 recAnchor = float2(48.0, 62.0);
                float2 rp = recAnchor + (p - recAnchor) / max(_RecScale, 0.01);

                float dotDistance = length(rp - float2(56.0, 71.0));
                float signal = 1.0 - smoothstep(5.4, 7.2, dotDistance);
                // The red dot blinks like a camera that is recording; a short fade keeps it from popping.
                if (_BlinkPeriod > 0.0)
                {
                    float phase = frac(_Time.y / _BlinkPeriod);
                    float fade = 0.06 / max(_BlinkPeriod, 0.06);
                    signal *= smoothstep(0.0, fade, phase) * (1.0 - smoothstep(_BlinkOn, _BlinkOn + fade, phase));
                }
                float lettering = RecText(rp - float2(72.0 + _RecGap, 63.5));
                float ink = max(max(mask, lettering * 0.95), signal);
                float shade = 0.38 * RecText(rp - float2(73.0 + _RecGap, 65.0));
                float3 foreground = lerp(float3(0.94, 0.97, 1.0), float3(1.0, 0.025, 0.046), signal);
                if (_Blackout > 1.5)
                    return half4(0, 0, 0, 1);
                if (_Blackout > 0.5)
                    return half4(foreground * ink, 1.0);
                return half4(foreground * (ink / max(ink + shade * (1.0 - ink), 0.001)), max(ink, shade));
            }
            ENDHLSL
        }
    }
}
