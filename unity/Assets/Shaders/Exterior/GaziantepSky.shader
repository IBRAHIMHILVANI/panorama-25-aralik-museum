Shader "Antep Museum/Exterior/Gaziantep Sky"
{
    Properties
    {
        _ZenithColor("Zenith color", Color) = (0.24, 0.46, 0.78, 1)
        _HorizonColor("Horizon color", Color) = (0.76, 0.85, 0.94, 1)
        _GroundColor("Ground color", Color) = (0.48, 0.45, 0.40, 1)
        _SunTint("Sun tint", Color) = (1.0, 0.94, 0.80, 1)
        _SunSize("Sun size", Range(0.01, 0.12)) = 0.038
        _Exposure("Exposure", Range(0.5, 2.0)) = 1.12
        _CloudCoverage("Cloud coverage", Range(0.0, 1.0)) = 0.44
        _CloudSoftness("Cloud softness", Range(0.05, 0.6)) = 0.28
        _CloudSpeed("Cloud drift speed", Range(0.0, 0.05)) = 0.0045
        _CloudBright("Cloud sun tint", Color) = (1.0, 0.98, 0.94, 1)
        _CloudShade("Cloud shadow tint", Color) = (0.70, 0.77, 0.86, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "GaziantepSky"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _HorizonColor;
                half4 _GroundColor;
                half4 _SunTint;
                half4 _CloudBright;
                half4 _CloudShade;
                half _SunSize;
                half _Exposure;
                half _CloudCoverage;
                half _CloudSoftness;
                half _CloudSpeed;
            CBUFFER_END

            struct Input
            {
                float4 pos : POSITION;
            };

            struct Output
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            Output Vert(Input v)
            {
                Output o;
                o.pos = TransformObjectToHClip(v.pos.xyz);
                o.dir = v.pos.xyz;
                return o;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float CloudFbm(float2 p)
            {
                float sum = 0.0;
                float amp = 0.52;
                float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                [unroll]
                for (int k = 0; k < 4; k++)
                {
                    sum += amp * ValueNoise(p);
                    p = mul(rot, p) * 2.07 + float2(13.7, 9.2);
                    amp *= 0.48;
                }
                return sum;
            }

            half4 Frag(Output i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float y = d.y;

                // Rayleigh-like sky dome gradient from warm horizon to crisp Mediterranean blue zenith.
                half skyT = pow(saturate(y), 0.52h);
                half3 sky = lerp(_HorizonColor.rgb, _ZenithColor.rgb, skyT);

                // Warm horizon glow belt right above the skyline.
                half horizonBand = exp2(-abs(y) * 9.5h);
                sky = lerp(sky, _HorizonColor.rgb * half3(1.04h, 1.01h, 0.96h), horizonBand * 0.42h);

                // Ground hemisphere softly blends into horizon haze.
                half groundT = smoothstep(0.0h, -0.22h, (half)y);
                sky = lerp(sky, _GroundColor.rgb, groundT);

                // Main directional sun scattering + soft golden halo + crisp sun disc.
                float3 sunDir = length(_MainLightPosition.xyz) > 0.001 ? normalize(_MainLightPosition.xyz) : normalize(float3(0.45, 0.58, -0.68));
                float sunDot = saturate(dot(d, sunDir));
                half mieWide = pow((half)sunDot, 6.0h) * 0.22h;
                half mieHalo = pow((half)sunDot, 42.0h) * 0.48h;
                float sunAngle = acos(clamp(dot(d, sunDir), -1.0, 1.0));
                half sunDisc = 1.0h - smoothstep(_SunSize * 0.62h, _SunSize * 1.15h, (half)sunAngle);
                sky += _SunTint.rgb * (mieWide + mieHalo) * smoothstep(-0.08h, 0.14h, (half)y);

                // Procedural high-altitude cumulus + wispy cirrus clouds on a gently curved sky dome.
                if (y > 0.015)
                {
                    float domeY = y + 0.14;
                    float2 uv = (d.xz / domeY) * 0.58 + float2(_Time.y * _CloudSpeed, _Time.y * _CloudSpeed * 0.35);

                    float baseN = CloudFbm(uv * 1.15);
                    float wispN = CloudFbm(uv * 2.65 + float2(4.2, -2.8));
                    float shape = baseN * 0.72 + wispN * 0.28;

                    float threshold = 1.0 - _CloudCoverage;
                    half density = (half)smoothstep(threshold - _CloudSoftness * 0.45, threshold + _CloudSoftness, shape);

                    // Fade smoothly near the horizon so clouds merge cleanly behind distant hills & skyline.
                    half altitudeMask = smoothstep(0.03h, 0.17h, (half)y);
                    density *= altitudeMask * 0.82h;

                    // Directional self-shading toward the sun.
                    float2 sunStep = sunDir.xz * 0.085;
                    float litSample = CloudFbm((uv + sunStep) * 1.15) * 0.72 + CloudFbm((uv + sunStep) * 2.65 + float2(4.2, -2.8)) * 0.28;
                    half selfLit = saturate(0.58h + (half)(shape - litSample) * 1.8h + pow((half)sunDot, 4.0h) * 0.38h);

                    half3 cloudCol = lerp(_CloudShade.rgb, _CloudBright.rgb, selfLit);
                    // Silver lining near sun direction.
                    cloudCol += _SunTint.rgb * pow((half)sunDot, 14.0h) * 0.28h;

                    sky = lerp(sky, cloudCol, density);
                    sunDisc *= (1.0h - density * 0.72h);
                }

                sky += _SunTint.rgb * sunDisc * 2.4h * smoothstep(-0.02h, 0.05h, (half)y);
                return half4(sky * _Exposure, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback "Skybox/Procedural"
}
