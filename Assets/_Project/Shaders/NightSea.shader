// Flow of Light — 밤바다 배경 (V01).
// 텍스처 없이 어두운 남색 그라데이션 위에 느린 물결 두 겹을 아주 약하게 더한다.
// 입자보다 먼저, 뒤쪽에 그려지는 불투명 배경이다.
Shader "FlowOfLight/NightSea"
{
    Properties
    {
        [Header(Depth Gradient)]
        _TopColor ("Top Color (수면 쪽)", Color) = (0.03, 0.115, 0.23, 1)
        _BottomColor ("Bottom Color (깊은 쪽)", Color) = (0.01, 0.028, 0.08, 1)
        _HalfHeight ("Half Height (카메라 크기와 같게)", Float) = 5

        [Header(Ripple)]
        _RippleColor ("Ripple Color", Color) = (0.12, 0.42, 0.58, 1)
        _RippleStrength ("Ripple Strength", Range(0, 1)) = 0.35
        _RippleScale ("Ripple Scale (클수록 촘촘)", Range(0.1, 3)) = 0.7
        _RippleSpeed ("Ripple Speed", Range(0, 1)) = 0.15
        _RippleStretch ("Ripple Stretch (가로로 늘어난 정도)", Range(1, 6)) = 2.5
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Background"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
        }

        ZWrite Off
        Cull Off

        Pass
        {
            Name "NightSea"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor;
                half4 _BottomColor;
                half4 _RippleColor;
                float _HalfHeight;
                float _RippleStrength;
                float _RippleScale;
                float _RippleSpeed;
                float _RippleStretch;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 world : TEXCOORD0;
            };

            Varyings vert(float4 positionOS : POSITION)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(positionOS.xyz);
                o.positionCS = TransformWorldToHClip(world);
                o.world = world.xy;
                return o;
            }

            float Hash(float2 p)
            {
                float3 q = frac(p.xyx * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            // 노이즈의 중간값을 따라 이어지는 부드러운 물결 능선 (0~1)
            float Crest(float2 p)
            {
                float n = Noise(p) * 0.7 + Noise(p * 2.1 + 17.3) * 0.3;
                float ridge = saturate(1.0 - abs(n - 0.5) * 4.0);
                return ridge * ridge * ridge;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float height = saturate(i.world.y / (2.0 * _HalfHeight) + 0.5); // 0 = 아래, 1 = 위
                float3 color = lerp(_BottomColor.rgb, _TopColor.rgb, height * height * (3.0 - 2.0 * height));

                // 크기와 방향이 다른 두 겹. 큰 물결이 작은 물결을 살짝 흔들어 격자 느낌을 없앤다
                float t = _Time.y * _RippleSpeed;
                float2 p = i.world * float2(1.0 / _RippleStretch, 1.0) * _RippleScale;
                float2 warp = float2(Noise(p * 0.6 + t * 0.5), Noise(p * 0.6 + 31.7 - t * 0.4)) - 0.5;
                float large = Crest(p * 0.7 + warp * 1.2 + float2(t * 0.5, t * 0.3));
                float small = Crest(p * 1.6 + warp * 2.0 + float2(-t * 0.6, t * 0.5) + 53.1);
                float ripple = large * 0.65 + small * 0.35;
                // 깊은 쪽으로 갈수록 물결이 사라진다
                color += _RippleColor.rgb * (ripple * _RippleStrength * lerp(0.12, 1.0, height) * 0.5);

                // 어두운 그라데이션의 색 띠 방지: 화면 밝기 1단계 정도의 미세한 노이즈
                float dither = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715)))) - 0.5;
                float3 s = max(sqrt(color) + dither / 255.0, 0.0);
                return half4(s * s, 1);
            }
            ENDHLSL
        }
    }
}
