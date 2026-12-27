// B8: soft copies of a fast piece along the path it took (MotionSmear.cs, SmearPlan.cs).
Shader "Kestrel/Smear"
{
    Properties
    {
        _Tint ("colour, strength", Color) = (1, 1, 1, 0)
        _Glow ("heat", Color) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Name "Smear"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float4 _Glow;
                float4x4 _Back;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 colour : COLOR; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 was = mul(_Back, float4(v.positionOS, 1)).xyz;
                o.positionCS = TransformObjectToHClip(lerp(v.positionOS, was, v.uv.x));
                float3 n = TransformObjectToWorldNormal(v.normalOS);
                Light sun = GetMainLight();
                float3 lit = _Tint.rgb * (0.35 + 0.65 * saturate(dot(n, sun.direction)) * saturate(sun.color));
                float fade = 1.0 - v.uv.x;
                o.colour = half4(lit + _Glow.rgb, _Tint.a * (0.06 + 0.4 * fade));
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return i.colour; }
            ENDHLSL
        }
    }
}
