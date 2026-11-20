Shader "Antep Museum/Courtyard Leaves"
{
    Properties
    {
        _BaseMap ("Leaf color and cutout", 2D) = "white" {}
        _BaseColor ("Leaf tint", Color) = (0.38, 0.55, 0.26, 1)
        _Cutoff ("Alpha cutoff", Range(0,1)) = .42
        _Bend ("Bend distance in metres", Range(0,.5)) = .16
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Cutoff;
            half _Bend;
        CBUFFER_END
        float4 _AntepBreeze;
        float _AntepBreezeTime;

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        float3 WindPosition(float3 position, half weight, half phase)
        {
            // Red is bending weight (zero at the root); green is a per-plant phase.
            float seed = phase * 6.2831853;
            float rhythm = 0.72 + 0.24 * sin(seed + _AntepBreezeTime * 2.2) +
                0.10 * sin(seed * 1.7 + _AntepBreezeTime * 4.35 + dot(position.xz, float2(.16,.13)));
            float bend = _Bend * _AntepBreeze.z * weight * weight * rhythm;
            return position + float3(_AntepBreeze.x * bend, -.11 * bend, _AntepBreeze.y * bend);
        }
        Varyings LeavesVertex(Attributes v)
        {
            Varyings o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 pos = WindPosition(TransformObjectToWorld(v.positionOS.xyz), v.color.r, v.color.g);
            o.positionCS = TransformWorldToHClip(pos);
            o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
            o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            return o;
        }
        half4 LeafSample(float2 uv)
        {
            half4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
            clip(c.a - _Cutoff);
            return c;
        }
        ENDHLSL

        Pass
        {
            Name "Leaves"
            Tags { "LightMode"="UniversalForward" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex LeavesVertex
            #pragma fragment LeavesFragment
            #pragma multi_compile_instancing
            half4 LeavesFragment(Varyings i) : SV_Target
            {
                half4 c = LeafSample(i.uv);
                half3 n = normalize(i.normalWS);
                Light sun = GetMainLight();
                half facing = abs(dot(n, sun.direction));
                half3 irradiance = max(SampleSH(n), half3(.23,.23,.23)) + sun.color * (.32h + .53h * facing);
                return half4(c.rgb * irradiance, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex LeavesVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            half4 DepthFragment(Varyings i) : SV_Target { LeafSample(i.uv); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection;
            float3 _LightPosition;

            Varyings ShadowVertex(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 pos = WindPosition(TransformObjectToWorld(v.positionOS.xyz), v.color.r, v.color.g);
                float3 normal = TransformObjectToWorldNormal(v.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 direction = normalize(_LightPosition - pos);
                #else
                    float3 direction = _LightDirection;
                #endif
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(pos, normal, direction)));
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.normalWS = normal;
                return o;
            }
            half4 ShadowFragment(Varyings i) : SV_Target { LeafSample(i.uv); return 0; }
            ENDHLSL
        }
    }
}
