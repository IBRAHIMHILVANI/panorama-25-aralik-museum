Shader "Antep Museum/Flag Cloth"
{
    // Procedural vertex-animated courtyard flag cloth driven by the shared global wind uniform.
    // The courtyard's hanging flags in the shared breeze (CourtyardBreeze: _AntepBreeze, _AntepBreezeTime), so they
    // follow the gusts the visitor hears, like the leaves. The generator (CampaignScenes.BuildFlags) writes for every
    // vertex where it sits on its own flag, so the cloth and the emblem sewn on it move as one piece:
    //   TEXCOORD1  x: 0 on the cable … 1 at the free edge;  y: 0 … 1 across the cloth;  z: the flag's own phase
    //   TEXCOORD2  the way the flag faces, in object space
    Properties
    {
        _BaseColor ("Cloth colour", Color) = (.78, .05, .08, 1)
        _Swing ("Swing of the free edge in metres", Range(0, .6)) = .26
        _Ripple ("Ripple depth in metres", Range(0, .2)) = .05
        _Size ("Width and height of one flag in metres", Vector) = (.6, .9, 0, 0)
        _Through ("Sunlight let through the cloth", Range(0, 1)) = .45
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float4 _Size;
            half _Swing;
            half _Ripple;
            half _Through;
        CBUFFER_END
        float4 _AntepBreeze;
        float _AntepBreezeTime;

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float4 hang : TEXCOORD1;
            float3 face : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            half fog : TEXCOORD2;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        // Moves a point of a flag with the breeze and turns its normal with the cloth's new slope.
        void FlagWind(inout float3 positionWS, inout float3 normalWS, float4 hang, float3 faceWS)
        {
            float wind = _AntepBreeze.z;                    // strength times gust; zero where no breeze runs
            float seed = hang.z * 6.2831853;
            float t = _AntepBreezeTime;
            float w = hang.x;
            float3 across = normalize(cross(float3(0, 1, 0), faceWS));
            // The wind leans the cloth to its lee side, and the flag swings about that lean like a slow pendulum.
            float meet = dot(_AntepBreeze.xy, faceWS.xz);
            float swing = .62 * sin(t * 1.7 + seed) + .38 * sin(t * 2.9 + seed * 1.6 + 1.3) + .5 * meet;
            // A ripple runs across the cloth and grows toward the free edge.
            float wave = hang.y * 5.2 + w * 2.4 - t * 4.6 + seed;
            float ripple = .7 * sin(wave) + .3 * sin(wave * 1.9 + 1.1);
            float rippleAcross = 5.2 * (.7 * cos(wave) + .57 * cos(wave * 1.9 + 1.1));
            float depth = wind * (_Swing * swing + _Ripple * ripple);
            float reach = depth * w;
            // Swung out, the free edge also rises a little, as cloth of a fixed length must.
            positionWS += faceWS * reach + float3(0, reach * reach * .55, 0);
            float slopeAcross = wind * _Ripple * w * rippleAcross / max(_Size.x, .01);
            float slopeDown = depth / max(_Size.y, .01);
            float side = dot(normalWS, faceWS) < 0 ? -1.0 : 1.0;
            normalWS = normalize(normalWS - side * (across * slopeAcross - float3(0, 1, 0) * slopeDown));
        }

        Varyings FlagVertex(Attributes v)
        {
            Varyings o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 position = TransformObjectToWorld(v.positionOS.xyz);
            float3 normal = TransformObjectToWorldNormal(v.normalOS);
            FlagWind(position, normal, v.hang, normalize(TransformObjectToWorldDir(v.face)));
            o.positionWS = position;
            o.normalWS = normal;
            o.positionCS = TransformWorldToHClip(position);
            o.fog = ComputeFogFactor(o.positionCS.z);
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "Cloth"
            Tags { "LightMode"="UniversalForward" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex FlagVertex
            #pragma fragment ClothFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            half4 ClothFragment(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                half3 n = normalize(i.normalWS) * (front ? 1.0h : -1.0h);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                // Thin cloth: the side away from the sun glows with what passes through.
                half lit = saturate(dot(n, sun.direction)) + _Through * saturate(dot(-n, sun.direction));
                half3 light = max(SampleSH(n), half3(.05h, .05h, .05h)) + sun.color * (sun.shadowAttenuation * lit);
                half3 color = MixFog(_BaseColor.rgb * light, i.fog);
                return half4(color, 1);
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
            #pragma vertex FlagVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            half4 DepthFragment(Varyings i) : SV_Target { return 0; }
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
                float3 position = TransformObjectToWorld(v.positionOS.xyz);
                float3 normal = TransformObjectToWorldNormal(v.normalOS);
                FlagWind(position, normal, v.hang, normalize(TransformObjectToWorldDir(v.face)));
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 direction = normalize(_LightPosition - position);
                #else
                    float3 direction = _LightDirection;
                #endif
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(position, normal, direction)));
                o.positionWS = position;
                o.normalWS = normal;
                o.fog = 0;
                return o;
            }
            half4 ShadowFragment(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
