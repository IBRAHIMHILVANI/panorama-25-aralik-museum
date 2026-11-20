Shader "Antep Museum/Archive Glass"
{
    Properties
    {
        _BaseColor ("Glass tint", Color) = (0.68, 0.84, 0.77, 0.04)
        _RimColor ("Edge reflection", Color) = (0.74, 0.82, 0.80, 0.29)
        _RimStrength ("Grazing reflection", Range(0, 1)) = 0.68
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Name "CabinetGlass"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 2.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _RimColor;
                half _RimStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 Frag(Varyings v) : SV_Target
            {
                half3 normal = normalize(v.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(v.positionWS);
                half edge = 1.0h - saturate(abs(dot(normal, view)));
                half rim = edge * edge * edge * _RimStrength;
                return half4(lerp(_BaseColor.rgb, _RimColor.rgb, rim), saturate(_BaseColor.a + rim * _RimColor.a));
            }
            ENDHLSL
        }
    }
}
