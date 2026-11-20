// Soft darkening where furniture meets the floor. Every blob is a quad lying
// just above the floor whose vertices carry, in metres, the position inside
// the quad (UV0), the half size of the object's footprint (UV1) and, in UV2,
// how far the shade spreads past the footprint and its corner radius. Colour
// alpha is the strength. The result multiplies what is already on screen, so it works
// on any floor finish and never brightens anything.
Shader "Antep Museum/Scenery/Contact Shade"
{
    Properties
    {
        _Tint ("Darkest shade", Color) = (0.07, 0.06, 0.06, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "AlphaTest+40" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Shade"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 footprint : TEXCOORD1;
                float2 spreadRadius : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 placeFootprint : TEXCOORD0;   // xy position in the quad, zw footprint half size
                float4 spreadRadiusStrengthFog : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.placeFootprint = float4(input.uv, input.footprint);
                output.spreadRadiusStrengthFog = float4(input.spreadRadius, input.color.a, ComputeFogFactor(output.positionCS.z));
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float spread = max(input.spreadRadiusStrengthFog.x, 0.01);
                float radius = input.spreadRadiusStrengthFog.y;
                // Signed distance to the rounded footprint: negative under the object.
                float2 q = abs(input.placeFootprint.xy) - (input.placeFootprint.zw - radius);
                float signedDistance = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
                half shade = input.spreadRadiusStrengthFog.z * (1.0 - smoothstep(-0.5 * spread, spread, signedDistance));
                // Haze hides the shade at the same rate as the floor it lies on: mixing black
                // toward white fog gives how much is hidden (nothing when fog is off).
                half fogFactor = input.spreadRadiusStrengthFog.w;
                shade *= 1.0h - MixFogColor(half3(0, 0, 0), half3(1, 1, 1), fogFactor).r;
                return half4(lerp(half3(1, 1, 1), _Tint.rgb, shade), 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
