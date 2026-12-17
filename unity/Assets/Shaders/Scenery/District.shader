Shader "Antep Museum/Scenery/District"
{
    Properties
    {
        _BaseMap("Building texture", 2D) = "white" {}
        _Paving("Ground joints", Range(0,1)) = 0
        _Haze("Atmospheric perspective", Range(0,1)) = 0.9
        _Smoothness("Surface sheen", Range(0,1)) = 0.18
        [HideInInspector] _Cull("Cull", Float) = 0
        [HideInInspector] _BaseColor("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _Haze;
            half _Paving;
            half _Smoothness;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Input
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                half4 tint : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Output
            {
                float4 p : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 n : TEXCOORD1;
                half4 tint : COLOR;
                float2 uv : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Output Vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.world = TransformObjectToWorld(v.p.xyz);
                o.p = TransformWorldToHClip(o.world);
                o.n = TransformObjectToWorldNormal(v.n);
                o.tint = v.tint;
                o.uv = v.uv;
                o.screenPos = ComputeScreenPos(o.p);
                return o;
            }

            // Lightweight procedural micro-grain so broad architectural stone/stucco planes retain tactile depth.
            half MicroGrain(float3 w)
            {
                float3 p = w * 1.35;
                float a = sin(p.x * 1.7 + p.z * 1.3) * cos(p.y * 2.1 - p.x * 0.9);
                float b = sin(p.z * 4.3 - p.y * 3.7 + p.x * 2.9);
                return (half)(a * 0.022 + b * 0.012);
            }

            half4 Frag(Output i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half3 n = normalize(i.n) * IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.world);

                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half ndl = saturate(dot(n, sun.direction));

                // Sample URP Screen-Space Ambient Occlusion (enabled by our DepthNormals pass below).
                half aoDirect = 1.0h;
                half aoIndirect = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    float2 screenUV = i.screenPos.xy / max(i.screenPos.w, 1e-5);
                    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(screenUV);
                    aoDirect = ao.directAmbientOcclusion;
                    aoIndirect = ao.indirectAmbientOcclusion;
                #endif

                half3 ambient = SampleSH(n) * aoIndirect;
                half3 direct = sun.color * ndl * sun.shadowAttenuation * aoDirect;

                half3 surface = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * i.tint.rgb * _BaseColor.rgb;
                half smooth = _Smoothness;

                if (_Paving > 0.5h)
                {
                    float2 tile = i.world.xz * float2(1.25, 1.67);
                    float2 edge = abs(frac(tile + 0.5) - 0.5);
                    float2 px = max(fwidth(tile), float2(0.0005, 0.0005));
                    half joint = saturate(min(edge.x / px.x, edge.y / px.y));
                    // Subtle per-slab warm limestone variation to harmonize seamlessly with the entrance forecourt.
                    float2 cell = floor(tile + 0.5);
                    half slabVar = (half)(frac(sin(dot(cell, float2(12.9898, 78.233))) * 43758.5453) - 0.5) * 0.045h;
                    surface = lerp(surface, half3(0.70h, 0.69h, 0.66h), 0.24h) + slabVar;
                    surface *= 1.0h - 0.22h * (1.0h - joint) * saturate(0.046 / max(px.x, px.y));
                    smooth = 0.22h;
                }
                else
                {
                    surface *= 1.0h + MicroGrain(i.world);
                }

                // Subtle Fresnel sky bounce & sun specular highlight so masonry and facades never look chalky.
                half3 halfVec = normalize(sun.direction + viewDir);
                half specPow = lerp(12.0h, 48.0h, smooth);
                half spec = pow(saturate(dot(n, halfVec)), specPow) * smooth * 0.24h * sun.shadowAttenuation * aoDirect;
                half fresnel = pow(1.0h - saturate(dot(n, viewDir)), 4.0h) * smooth * 0.14h * aoIndirect;

                half3 c = surface * (0.12h * aoIndirect + 0.80h * (ambient + direct))
                        + sun.color * spec
                        + SampleSH(reflect(-viewDir, n)) * fresnel;

                // Preserve distant Gaziantep citadel silhouette without changing street-level fog.
                float d = length(i.world - _WorldSpaceCameraPos) * 0.00165 * _Haze;
                return half4(lerp(unity_FogColor.rgb, c, exp2(-d * d)), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Input
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Output
            {
                float4 p : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Output ShadowVert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 wp = TransformObjectToWorld(v.p.xyz);
                float3 wn = TransformObjectToWorldNormal(v.n);
                o.p = TransformWorldToHClip(ApplyShadowBias(wp, wn, _LightDirection));
                #if UNITY_REVERSED_Z
                    o.p.z = min(o.p.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    o.p.z = max(o.p.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return o;
            }

            half4 ShadowFrag(Output i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Input
            {
                float4 p : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Output
            {
                float4 p : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Output DepthVert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.p = TransformObjectToHClip(v.p.xyz);
                return o;
            }

            half4 DepthFrag(Output i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex DNVert
            #pragma fragment DNFrag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Input
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Output
            {
                float4 p : SV_POSITION;
                half3 n : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Output DNVert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.p = TransformObjectToHClip(v.p.xyz);
                o.n = TransformObjectToWorldNormal(v.n);
                return o;
            }

            half4 DNFrag(Output i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                half3 n = normalize(i.n) * IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                return half4(NormalizeNormalPerPixel(n), 0.0h);
            }
            ENDHLSL
        }
    }
}
