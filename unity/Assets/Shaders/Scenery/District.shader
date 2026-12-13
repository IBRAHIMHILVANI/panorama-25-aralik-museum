Shader "Antep Museum/Scenery/District"
{
    Properties
    {
        _BaseMap("Building texture", 2D) = "white" {}
        _Paving("Ground joints",Range(0,1)) = 0
        _Haze("Atmospheric perspective", Range(0,1)) = 0.9
        [HideInInspector] _Cull("Cull", Float) = 0
        [HideInInspector] _BaseColor("Tint",Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                half _Haze;
                half _Paving;
            CBUFFER_END
            struct Input { float4 p:POSITION; float3 n:NORMAL; half4 tint:COLOR; float2 uv:TEXCOORD0; };
            struct Output
            {
                float4 p:SV_POSITION;
                float3 world:TEXCOORD0;
                half3 n:TEXCOORD1;
                half4 tint:COLOR;
                float2 uv:TEXCOORD2;
            };
            Output Vert(Input v)
            {
                Output o;
                o.world=TransformObjectToWorld(v.p.xyz);
                o.p=TransformWorldToHClip(o.world);
                o.n=TransformObjectToWorldNormal(v.n);
                o.tint=v.tint;
                o.uv=v.uv;
                return o;
            }
            half4 Frag(Output i, FRONT_FACE_TYPE facing:FRONT_FACE_SEMANTIC):SV_Target
            {
                half3 n=normalize(i.n)*IS_FRONT_VFACE(facing,1,-1);
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 light=SampleSH(n)+sun.color*saturate(dot(n,sun.direction))*sun.shadowAttenuation;
                half3 surface=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb*i.tint.rgb;
                if (_Paving > .5h)
                {
                    float2 tile=i.world.xz*float2(1.25,1.67);
                    float2 edge=abs(frac(tile+.5)-.5);
                    float2 px=max(fwidth(tile),float2(.0005,.0005));
                    half joint=saturate(min(edge.x/px.x,edge.y/px.y));
                    surface=lerp(surface,half3(.49,.49,.47),.35h);
                    surface*=1.0h-.28h*(1.0h-joint)*saturate(.046/max(px.x,px.y));
                }
                half3 c=surface*(.13h+.78h*light);
                // The fort sits over half a kilometre away. Preserve its silhouette
                // without changing the indoor or the street-level fog settings.
                float d=length(i.world-_WorldSpaceCameraPos)*.00165*_Haze;
                return half4(lerp(unity_FogColor.rgb,c,exp2(-d*d)),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
