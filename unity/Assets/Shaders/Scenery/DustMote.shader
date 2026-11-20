// Dust catching a gallery spot: tiny additive discs drawn by a particle
// system. The disc is computed from the quad's UV, so no texture is needed;
// motes fade where they meet a surface and before they reach the camera.
Shader "Antep Museum/Scenery/Dust Mote"
{
    Properties
    {
        _Strength ("Brightness", Range(0, 4)) = 0.6
        _SoftDepth ("Fade into surfaces (m)", Float) = 0.25
        _NearFade ("Fade near the camera (m)", Float) = 0.9
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+30" "IgnoreProjector" = "True" "PreviewType" = "Plane" }

        Pass
        {
            Name "Motes"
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
                half _Strength;
                float _SoftDepth;
                float _NearFade;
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
                half4 color : TEXCOORD0;
                float3 uvDepth : TEXCOORD1;   // xy quad UV, z eye depth
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.uvDepth = float3(input.uv, output.positionCS.w);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half2 offset = input.uvDepth.xy * 2.0h - 1.0h;
                half disc = saturate(1.0h - dot(offset, offset));
                disc *= disc;

                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float sceneDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                half meet = saturate((sceneDepth - input.uvDepth.z) / max(_SoftDepth, 0.01));
                half clear = saturate((input.uvDepth.z - 0.25) / max(_NearFade, 0.01));

                half glow = disc * input.color.a * _Strength * meet * clear;
                return half4(input.color.rgb * glow, 0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
