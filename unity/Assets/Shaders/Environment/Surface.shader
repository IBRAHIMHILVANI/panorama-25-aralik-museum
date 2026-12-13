// World-space triplanar finish for the museum's untextured architecture.
// The reconstruction meshes carry no usable UVs, so stone, plaster, timber and
// metal are projected in metres from a packed finish texture:
// RG = tangent normal XY, B = tone variation (0.5 neutral), A = gloss variation (0.5 neutral)
// Optional (keyword _SURFACE_ALBEDO): an sRGB colour picture of the same tile, projected
// exactly like the pack, and a projection frame turned about the vertical so slab courses
// and block joints follow the hall instead of the world axes. Without the keyword the
// shader is the same code as before: a finish without a picture renders as it always did.
Shader "Antep Museum/Surface"
{
    Properties
    {
        [Toggle(_VERTEX_TINT)] _VertexTint ("Baked individual colours", Float) = 0
        _BaseColor ("Colour", Color) = (0.7, 0.7, 0.7, 1)
        [NoScaleOffset] _SurfacePack ("Finish pack (RG normal, B tone, A gloss)", 2D) = "gray" {}
        _Tile ("Metres per tile", Float) = 1.6
        _ToneVariation ("Tone variation", Range(0, 1)) = 0.25
        _MacroVariation ("Large-scale variation", Range(0, 1)) = 0.18
        _NormalStrength ("Relief", Range(0, 3)) = 1
        _Smoothness ("Smoothness", Range(0, 1)) = 0.3
        _GlossVariation ("Gloss variation", Range(0, 1)) = 0.25
        _Metallic ("Metallic", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
        [Toggle(_PROJECTION_OBJECT)] _ObjectSpace ("Project in object space (moving objects)", Float) = 0
        [NoScaleOffset] _SurfaceAlbedo ("Colour picture (sRGB, same tile; optional)", 2D) = "white" {}
        [Toggle(_SURFACE_ALBEDO)] _UseAlbedo ("Use colour picture", Float) = 0
        _ProjectionFrame ("Frame: cos yaw, sin yaw, offset u, v (metres); picture only", Vector) = (1, 0, 0, 0)
        // Written by the look rig: the colour and surface the generator handed in, so a later dress
        // re-derives the finish from them instead of compounding its own adjustments.
        [HideInInspector] _FinishSource ("Look rig source colour (as read, no colour-space round trip)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _FinishSourceSurface ("Look rig source smoothness, metallic, hall + 1, stored", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" "UniversalMaterialType" = "Lit" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float _Tile;
            half _ToneVariation;
            half _MacroVariation;
            half _NormalStrength;
            half _Smoothness;
            half _GlossVariation;
            half _Metallic;
            half _Cull;
            half _ObjectSpace;
            float4 _ProjectionFrame;
            // _UseAlbedo (a keyword toggle), _FinishSource and _FinishSourceSurface (the look rig's bookkeeping)
            // are never read here; like URP Lit's _QueueOffset they stay out of the buffer (SRP batcher safe).
        CBUFFER_END

        TEXTURE2D(_SurfacePack); SAMPLER(sampler_SurfacePack);
        // The picture is read with the pack's sampler (both Repeat, trilinear, aniso 8 by the import
        // rules): one sampler slot fewer on GLES and Vulkan.
        TEXTURE2D(_SurfaceAlbedo);
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma shader_feature_local _PROJECTION_OBJECT
            #pragma shader_feature_local _VERTEX_TINT
            #pragma shader_feature_local_fragment _SURFACE_ALBEDO
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            #if defined(_VERTEX_TINT)
                half4 color : COLOR;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
            #if defined(_VERTEX_TINT)
                half3 tint : TEXCOORD5;
            #endif
            #if defined(_PROJECTION_OBJECT)
                float3 positionOS : TEXCOORD3;
                half3 normalOS : TEXCOORD4;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
            #if defined(_VERTEX_TINT)
                output.tint = input.color.rgb;
            #endif
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fogFactor = ComputeFogFactor(position.positionCS.z);
            #if defined(_PROJECTION_OBJECT)
                output.positionOS = input.positionOS.xyz;
                output.normalOS = input.normalOS;
            #endif
                return output;
            }

            half4 Frag(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half facing = IS_FRONT_VFACE(face, 1.0h, -1.0h);

                float scale = 1.0 / max(_Tile, 0.01);
            #if defined(_PROJECTION_OBJECT)
                // The finish rides with the object: project along its own axes.
                half3 flatNormal = normalize(input.normalOS) * facing;
                float3 p = input.positionOS * scale;
            #else
                half3 flatNormal = normalize(input.normalWS) * facing;
                float3 p = input.positionWS * scale;
            #endif
            #if defined(_SURFACE_ALBEDO)
                // Turn the projection frame about the vertical: its u axis runs along
                // (cos yaw, 0, sin yaw), so courses and joints follow the hall. Offset in metres.
                float2 axis = _ProjectionFrame.xy;
                p.xz = float2(dot(p.xz, axis), dot(p.xz, float2(-axis.y, axis.x))) + _ProjectionFrame.zw * scale;
                half2 turn = (half2)axis;
                flatNormal.xz = half2(dot(flatNormal.xz, turn), dot(flatNormal.xz, half2(-turn.y, turn.x)));
            #endif
                half3 weight = pow(abs(flatNormal), 4.0h);
                weight /= max(weight.x + weight.y + weight.z, 0.0001h);

                half4 sampleX = SAMPLE_TEXTURE2D(_SurfacePack, sampler_SurfacePack, p.zy);
                half4 sampleY = SAMPLE_TEXTURE2D(_SurfacePack, sampler_SurfacePack, p.xz);
                half4 sampleZ = SAMPLE_TEXTURE2D(_SurfacePack, sampler_SurfacePack, p.xy);
                half4 finish = sampleX * weight.x + sampleY * weight.y + sampleZ * weight.z;

                // A second, much larger projection breaks up visible repetition.
                float3 q = p * 0.137 + 0.31;
                half macro = SAMPLE_TEXTURE2D(_SurfacePack, sampler_SurfacePack, q.zy).b * weight.x
                           + SAMPLE_TEXTURE2D(_SurfacePack, sampler_SurfacePack, q.xz).b * weight.y
                           + SAMPLE_TEXTURE2D(_SurfacePack, sampler_SurfacePack, q.xy).b * weight.z;

                // Whiteout blend of the three projected normals.
                half3 nx = half3((sampleX.rg * 2.0h - 1.0h) * _NormalStrength, 1.0h);
                half3 ny = half3((sampleY.rg * 2.0h - 1.0h) * _NormalStrength, 1.0h);
                half3 nz = half3((sampleZ.rg * 2.0h - 1.0h) * _NormalStrength, 1.0h);
                nx = half3(nx.xy + flatNormal.zy, abs(nx.z) * flatNormal.x);
                ny = half3(ny.xy + flatNormal.xz, abs(ny.z) * flatNormal.y);
                nz = half3(nz.xy + flatNormal.xy, abs(nz.z) * flatNormal.z);
                half3 normalWS = normalize(nx.zyx * weight.x + ny.xzy * weight.y + nz.xyz * weight.z);
            #if defined(_SURFACE_ALBEDO)
                // Back from the turned frame.
                normalWS.xz = half2(normalWS.x * turn.x - normalWS.z * turn.y, normalWS.x * turn.y + normalWS.z * turn.x);
            #endif
            #if defined(_PROJECTION_OBJECT)
                normalWS = TransformObjectToWorldNormal(normalWS);
            #endif

                half tone = 1.0h + (finish.b - 0.5h) * 2.0h * _ToneVariation + (macro - 0.5h) * 2.0h * _MacroVariation;

                SurfaceData surface = (SurfaceData)0;
            #if defined(_SURFACE_ALBEDO)
                // Colour from the picture (sRGB import: linear here), on the same three projections.
                half3 picture = SAMPLE_TEXTURE2D(_SurfaceAlbedo, sampler_SurfacePack, p.zy).rgb * weight.x
                              + SAMPLE_TEXTURE2D(_SurfaceAlbedo, sampler_SurfacePack, p.xz).rgb * weight.y
                              + SAMPLE_TEXTURE2D(_SurfaceAlbedo, sampler_SurfacePack, p.xy).rgb * weight.z;
                surface.albedo = saturate(_BaseColor.rgb * picture * tone);
            #else
                surface.albedo = saturate(_BaseColor.rgb * tone);
            #endif
            #if defined(_VERTEX_TINT)
                surface.albedo *= input.tint;
            #endif
                surface.metallic = _Metallic;
                surface.smoothness = saturate(_Smoothness + (finish.a - 0.5h) * 2.0h * _GlossVariation);
                surface.occlusion = saturate(0.72h + finish.b * 0.56h);
                surface.normalTS = half3(0, 0, 1);
                surface.alpha = 1;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 colour = UniversalFragmentPBR(inputData, surface);
                colour.rgb = MixFog(colour.rgb, inputData.fogCoord);
                return half4(colour.rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings ShadowVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings DepthVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half DepthFrag(Varyings input) : SV_Target { return input.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex NormalsVert
            #pragma fragment NormalsFrag
            #pragma multi_compile_instancing

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; };

            Varyings NormalsVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 NormalsFrag(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                half3 normalWS = normalize(input.normalWS) * IS_FRONT_VFACE(face, 1.0h, -1.0h);
                return half4(normalWS, 0);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
