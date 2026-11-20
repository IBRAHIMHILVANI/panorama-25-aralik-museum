// Visible air under a gallery spot: an additive cone that is brightest along
// its axis and near the lamp, and fades to nothing at its silhouette, at its
// far end, where it meets any surface and where the camera walks into it, so
// no edge of the cone is ever seen. The mesh is a unit cone (apex at the
// origin, axis +Z, UV.y = distance along the axis) scaled per lamp.
Shader "Antep Museum/Scenery/Light Shaft"
{
    Properties
    {
        [HDR] _Color ("Light (pre-multiplied strength)", Color) = (0.08, 0.07, 0.06, 1)
        _EdgePower ("Silhouette softness", Range(0.5, 6)) = 2.2
        _Falloff ("Fade along the beam", Range(0.3, 5)) = 1.5
        _SoftDepth ("Fade into surfaces (m)", Float) = 0.6
        _NearFade ("Fade near the camera (m)", Float) = 1.4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+20" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Shaft"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _EdgePower;
                half _Falloff;
                float _SoftDepth;
                float _NearFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 alongDepth : TEXCOORD2;   // x distance along the beam 0..1, y eye depth
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.alongDepth = float2(input.uv.y, position.positionCS.w);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 normalWS = normalize(input.normalWS);
                half3 viewWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half facing = abs(dot(normalWS, viewWS));
                half edge = pow(max(facing, 0.0001h), _EdgePower);

                half along = saturate(input.alongDepth.x);
                half beam = smoothstep(0.0h, 0.07h, along) * pow(max(1.0h - along, 0.0001h), _Falloff);

                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float sceneDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                half meet = saturate((sceneDepth - input.alongDepth.y) / max(_SoftDepth, 0.01));
                half clear = saturate((input.alongDepth.y - 0.2) / max(_NearFade, 0.01));

                return half4(_Color.rgb * (edge * beam * meet * clear), 0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
