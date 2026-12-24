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

        [Header(Bokeh  Strength 0 to disable)]
        _BokehStrength ("Bokeh Strength (0 = 끔)", Range(0, 1)) = 0.4
        _BokehColor ("Bokeh Color (청록)", Color) = (0.1, 0.45, 0.62, 1)
        _BokehAccent ("Bokeh Accent (일부만 보라)", Color) = (0.34, 0.24, 0.62, 1)
        [IntRange] _BokehCount ("Bokeh Count", Range(0, 40)) = 26
        _BokehSize ("Bokeh Size (가장 큰 원의 반지름)", Range(0.3, 2.4)) = 2.1
        _BokehSpeed ("Bokeh Speed (가장 가까운 원의 속도)", Range(0, 1)) = 0.25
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
                half4 _BokehColor;
                half4 _BokehAccent;
                float _BokehStrength;
                float _BokehCount;
                float _BokehSize;
                float _BokehSpeed;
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

            // 초점이 맞지 않는 먼/가까운 플랑크톤. 가까울수록 크고 빠르게 흘러 층이 나뉘어 보인다
            float3 Bokeh(float2 world)
            {
                const float2 area = float2(26, 16); // 화면보다 넓은 순환 영역 (사라지고 나타나는 순간이 보이지 않게)
                float3 sum = 0;
                int count = (int)_BokehCount;
                for (int k = 1; k <= count; k++)
                {
                    float3 r = frac(k * float3(0.7548777, 0.5698403, 0.6180340)); // 고르게 흩어지는 수열
                    float nearness = r.z;                                          // 0 = 멀리, 1 = 가까이
                    float radius = _BokehSize * lerp(0.25, 1.0, nearness * nearness);
                    float2 center = r.xy * area + float2(1.0, 0.25) * (_Time.y * _BokehSpeed * lerp(0.15, 1.0, nearness));
                    center.y += sin(_Time.y * 0.2 + k * 2.4) * 0.25;
                    float2 d = world - center;
                    d -= area * round(d / area);
                    float disc = 1.0 - smoothstep(0.45, 1.0, length(d) / radius);
                    float pulse = 0.8 + 0.2 * sin(_Time.y * 0.5 + k * 1.7);
                    float3 tint = (k % 4 == 0) ? _BokehAccent.rgb : _BokehColor.rgb;
                    sum += tint * (disc * pulse * lerp(1.0, 0.65, nearness)); // 크게 번질수록 옅다
                }
                return sum;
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

                if (_BokehStrength > 0.0) color += Bokeh(i.world) * _BokehStrength;

                // 어두운 그라데이션의 색 띠 방지: 화면 밝기 1단계 정도의 미세한 노이즈
                float dither = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715)))) - 0.5;
                float3 s = max(sqrt(color) + dither / 255.0, 0.0);
                return half4(s * s, 1);
            }
            ENDHLSL
        }
    }
}
