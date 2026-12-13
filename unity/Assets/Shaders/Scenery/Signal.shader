Shader "Antep Museum/Scenery/Signal"
{
    Properties { _Cycle("Intersection time",Float) = 44 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Cycle;
            struct Input {float4 p:POSITION; float4 color:COLOR; float2 clock:TEXCOORD0;};
            struct Output {float4 p:SV_POSITION; float4 color:COLOR; float2 clock:TEXCOORD0;};
            Output Vert(Input v)
            {
                Output o;
                o.p=TransformObjectToHClip(v.p.xyz);
                o.color=v.color;
                o.clock=v.clock;
                return o;
            }
            half4 Frag(Output i):SV_Target
            {
                // One shared clock per intersection. Short all-red clearance
                // between directions. Pedestrians have a dedicated last phase.
                float t=_Cycle;
                bool lit=t>=i.clock.x && t<i.clock.y;
                if(i.color.a<.5)lit=!lit;
                return half4(lit?i.color.rgb*3.25+.028:i.color.rgb*.052+.007,1);
            }
            ENDHLSL
        }
    }
}
