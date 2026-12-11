Shader "CalibrationArena/MetricGrid"
{
    Properties
    {
        _MinorColor ("Minor grid", Color) = (0.48,0.61,0.73,0.8)
        _MajorColor ("Major grid", Color) = (0.19,0.37,0.57,1)
        _MinorSpacing ("Minor spacing (m)", Float) = 0.05
        _MajorSpacing ("Major spacing (m)", Float) = 0.1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _MinorColor;
                half4 _MajorColor;
                float _MinorSpacing;
                float _MajorSpacing;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 metric : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 metric : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.metric = input.metric;
                return output;
            }
            float GridCoverage(float2 metric, float spacing, float minimumPixels)
            {
                float2 footprint = max(fwidth(metric), 0.000001);
                float2 distance = abs(frac(metric / spacing + 0.5) - 0.5) * spacing;
                float2 halfWidth = footprint * minimumPixels * 0.5;
                float2 coverage = 1.0 - smoothstep(max(0.0, halfWidth - footprint * 0.5),
                    halfWidth + footprint * 0.5, distance);
                return max(coverage.x, coverage.y);
            }
            half4 Frag(Varyings input) : SV_Target
            {
                float minor = GridCoverage(input.metric, _MinorSpacing, 0.8);
                float major = GridCoverage(input.metric, _MajorSpacing, 1.45);
                half alpha = max(minor * _MinorColor.a, major * _MajorColor.a);
                return half4(lerp(_MinorColor.rgb, _MajorColor.rgb, major), alpha);
            }
            ENDHLSL
        }
    }
}
