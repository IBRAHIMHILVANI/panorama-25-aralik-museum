// Distant city: skyline blocks, minarets and the citadel mound beyond the
// modelled streets. One draw call for the whole ring: vertex colour carries the
// wall tint (alpha = how much of the window grid shows), lighting is the sun
// and sky without shadows, and the base sinks into haze so the ring reads as
// far away. The ring never depends on the camera's far plane: a piece beyond it
// is drawn just inside, on the same sight line, and fogged by its true distance.
Shader "Antep Museum/Scenery/Skyline"
{
    Properties
    {
        [NoScaleOffset] _Facade ("Window grid (RGB tone, A glass)", 2D) = "white" {}
        _Haze ("Haze at the base", Range(0, 1)) = 0.3
        _HazeHeight ("Haze height in metres", Float) = 24
        _GroundLevel ("Ground level", Float) = 0
        _Glint ("Sky reflected in glass", Range(0, 1)) = 0.3
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+20" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half _Haze;
            float _HazeHeight;
            float _GroundLevel;
            half _Glint;
        CBUFFER_END

        TEXTURE2D(_Facade); SAMPLER(sampler_Facade);

        // View-space position with everything past nine tenths of the far plane folded
        // into the last tenth. Scaling along the sight line leaves the picture unchanged,
        // and the fold keeps nearer pieces in front of farther ones.
        float3 SettleInsideFarPlane(float3 positionVS)
        {
            float farPlane = _ProjectionParams.z;
            float start = farPlane * 0.9;
            float span = farPlane * 0.095;
            float depth = -positionVS.z;
            if (depth > start)
                positionVS *= (start + span * (1.0 - exp((start - depth) / span))) / depth;
            return positionVS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                float2 heightFog : TEXCOORD3;   // x world height, y fog factor at the true distance
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 positionVS = TransformWorldToView(positionWS);
                float fogFactor = ComputeFogFactor(TransformWViewToHClip(positionVS).z);
                output.positionCS = TransformWViewToHClip(SettleInsideFarPlane(positionVS));
                output.uv = input.uv;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.color = input.color;
                output.heightFog = float2(positionWS.y, fogFactor);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 normalWS = normalize(input.normalWS);
                half4 facade = SAMPLE_TEXTURE2D(_Facade, sampler_Facade, input.uv);
                half3 albedo = input.color.rgb * lerp(half3(1, 1, 1), facade.rgb, input.color.a);

                Light sun = GetMainLight();
                half3 light = SampleSH(normalWS) + sun.color * (saturate(dot(normalWS, sun.direction)) * sun.distanceAttenuation);
                half3 colour = albedo * light;
                colour += unity_FogColor.rgb * (facade.a * input.color.a * _Glint);

                half haze = _Haze * saturate(1.0 - (input.heightFog.x - _GroundLevel) / max(_HazeHeight, 0.01));
                colour = lerp(colour, half3(unity_FogColor.rgb), haze);
                half fogFactor = input.heightFog.y;
                colour = MixFog(colour, fogFactor);
                return half4(colour, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings DepthVert(Attributes input)
            {
                Varyings output;
                float3 positionVS = TransformWorldToView(TransformObjectToWorld(input.positionOS.xyz));
                output.positionCS = TransformWViewToHClip(SettleInsideFarPlane(positionVS));
                return output;
            }

            half DepthFrag(Varyings input) : SV_Target { return input.positionCS.z; }
            ENDHLSL
        }
    }
    FallBack Off
}
