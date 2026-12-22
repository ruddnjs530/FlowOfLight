// Flow of Light — 입자/궤적/링 공용 가산(Additive) 발광 셰이더.
// 텍스처 없이 UV로 부드러운 빛 모양을 만든다.
//  - Radial = 1 : 파티클용 원형 글로우 (UV 중심으로부터 거리)
//  - Radial = 0 : Trail/Line용 띠 형태 글로우 (UV.y 기준 가로 단면)
Shader "FlowOfLight/AdditiveGlow"
{
    Properties
    {
        [HDR] _Color ("Color (HDR)", Color) = (1, 1, 1, 1)
        _Intensity ("Intensity", Float) = 1
        [Toggle] _Radial ("Radial Falloff (Particles)", Float) = 1
        _Softness ("Softness", Range(0.5, 4)) = 1.6
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Blend SrcAlpha One
        ZWrite Off
        Cull Off

        Pass
        {
            Name "Glow"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity;
                half _Radial;
                half _Softness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.color = input.color;
                o.uv = input.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float d = (_Radial > 0.5h) ? length(i.uv - 0.5) * 2.0 : abs(i.uv.y - 0.5) * 2.0;
                half a = pow(saturate(1.0 - d), _Softness);
                half3 rgb = i.color.rgb * _Color.rgb * _Intensity;
                return half4(rgb, i.color.a * _Color.a * a);
            }
            ENDHLSL
        }
    }
}
