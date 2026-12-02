// Puddle surface for URP.
// - Irregular puddle shape from noise (every puddle looks different, based on where it is)
// - Mirror reflection from PlanarReflection.cs, stronger at shallow viewing angles (fresnel)
// - Optional animated rain ripples that distort the reflection
Shader "Custom/Puddle"
{
    Properties
    {
        [Header(Look)]
        _Tint ("Water Colour", Color) = (0.015, 0.02, 0.025, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.95
        _ReflectionStrength ("Reflection Strength", Range(0, 2)) = 1
        _MinReflection ("Reflection When Looking Down", Range(0, 1)) = 0.35
        _FresnelPower ("Fresnel Power", Range(0.5, 8)) = 4

        [Header(Shape)]
        _EdgeSoftness ("Edge Softness", Range(0.01, 0.5)) = 0.1
        _ShapeNoiseScale ("Shape Noise Scale", Float) = 1.5
        _ShapeNoiseAmount ("Shape Irregularity", Range(0, 1)) = 0.5

        [Header(Movement)]
        _Distortion ("Reflection Wobble", Range(0, 0.05)) = 0.004
        _RippleStrength ("Rain Ripples", Range(0, 1)) = 0.5
        _RippleScale ("Rain Ripple Density", Float) = 3
        _RippleSpeed ("Rain Ripple Speed", Float) = 1

        [Header(Fixes)]
        [Toggle] _FlipY ("Flip Reflection Upside Down", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Puddle"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_PlanarReflectionTexture);
            SAMPLER(sampler_PlanarReflectionTexture);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Opacity;
                half _ReflectionStrength;
                half _MinReflection;
                half _FresnelPower;
                half _EdgeSoftness;
                float _ShapeNoiseScale;
                half _ShapeNoiseAmount;
                half _Distortion;
                half _RippleStrength;
                float _RippleScale;
                float _RippleSpeed;
                half _FlipY;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.uv = input.uv;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            // ---- small noise helpers ----
            float PuddleHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float2 PuddleHash22(float2 p)
            {
                float n = PuddleHash21(p);
                return float2(n, PuddleHash21(p + n * 17.17));
            }

            float PuddleNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float a = PuddleHash21(i);
                float b = PuddleHash21(i + float2(1, 0));
                float c = PuddleHash21(i + float2(0, 1));
                float d = PuddleHash21(i + float2(1, 1));
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float PuddleFbm(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                [unroll] for (int k = 0; k < 3; k++)
                {
                    v += a * PuddleNoise(p);
                    p *= 2.03;
                    a *= 0.5;
                }
                return v / 0.875; // 0..1
            }

            // Expanding rings from raindrops landing at random spots and times
            float2 RainRipples(float2 p, float t)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                float2 total = 0;

                [unroll] for (int y = -1; y <= 1; y++)
                [unroll] for (int x = -1; x <= 1; x++)
                {
                    float2 c = cell + float2(x, y);
                    float2 centre = float2(x, y) + 0.2 + 0.6 * PuddleHash22(c);
                    float phase = frac(t + PuddleHash21(c + 7.1));
                    float2 d = f - centre;
                    float dist = length(d);
                    float radius = phase * 0.9;
                    float ring = exp(-pow((dist - radius) * 18.0, 2.0)) * (1.0 - phase);
                    total += (d / max(dist, 1e-4)) * ring;
                }
                return total;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // Puddle shape: a soft blob, roughened by world-space noise
                float2 c = i.uv * 2.0 - 1.0;
                float radial = 1.0 - length(c);
                float n = PuddleFbm(i.positionWS.xz * _ShapeNoiseScale);
                float shape = radial - 0.15 + (n - 0.5) * _ShapeNoiseAmount;
                float mask = smoothstep(0.0, _EdgeSoftness, shape);
                clip(mask - 0.001);

                // Rain ripples and a slow wobble bend the reflection
                float2 ripple = RainRipples(i.positionWS.xz * _RippleScale, _Time.y * _RippleSpeed) * _RippleStrength;
                float2 wobble = float2(PuddleNoise(i.positionWS.xz * 4.0 + _Time.y * 0.3),
                                       PuddleNoise(i.positionWS.xz * 4.0 - _Time.y * 0.3)) * 2.0 - 1.0;

                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                if (_FlipY > 0.5) screenUV.y = 1.0 - screenUV.y;
                float2 offset = ripple * 0.02 + wobble * _Distortion;
                half3 reflection = SAMPLE_TEXTURE2D(_PlanarReflectionTexture, sampler_PlanarReflectionTexture, screenUV + offset).rgb;

                // More reflection at shallow angles, like real water
                float3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 N = normalize(float3(-ripple.x * 0.3, 1.0, -ripple.y * 0.3));
                half fresnel = pow(1.0 - saturate(dot(N, V)), _FresnelPower);
                half reflectAmount = lerp(_MinReflection, 1.0, fresnel) * _ReflectionStrength;

                half3 col = _Tint.rgb + reflection * reflectAmount;
                col = MixFog(col, i.fogFactor);
                return half4(col, mask * _Opacity);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
