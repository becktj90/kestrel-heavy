// B4: haze between the eye and the scene. Density falls off with height over the ground (GroundFogPlan.cs is the same maths in
// C#), so the sum along a view ray has a closed form; four noise taps along the near part make it drift in wisps.
Shader "Kestrel/GroundFog"
{
    Properties
    {
        _Noise ("slope xy, height", 2D) = "gray" {}
        _FogColor ("horizon colour as drawn", Vector) = (0.8, 0.87, 0.95, 1)
        _FogSun ("sun colour, scatter", Vector) = (1, 1, 1, 0.3)
        _FogSunDir ("to sun", Vector) = (0, 1, 0, 0)
        _Layer ("ground y, layer m, density, clear m", Vector) = (0, 55, 0.001, 40)
        _Limit ("max opacity, time", Vector) = (0.86, 0, 0, 0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent-50" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Name "GroundFog"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_Noise); SAMPLER(sampler_Noise);
            CBUFFER_START(UnityPerMaterial)
                float4 _FogColor;
                float4 _FogSun;
                float4 _FogSunDir;
                float4 _Layer;
                float4 _Limit;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = float4(v.positionOS.xy, UNITY_NEAR_CLIP_VALUE, 1.0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(i.positionCS);
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float3 eye = GetCameraPositionWS();
                float3 to = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP) - eye;
                float dist = min(length(to), 30000.0);
                float3 dir = to / max(length(to), 1e-3);

                float t = max(0.0, dist - _Layer.w);
                float y0 = max(0.0, eye.y - _Layer.x + dir.y * _Layer.w);
                float k = dir.y / _Layer.y;
                float along = abs(k * t) < 1e-4 ? t : (1.0 - exp(-clamp(k * t, -30.0, 30.0))) / k;
                float tau = _Layer.z * exp(-y0 / _Layer.y) * along;

                // Wisps: how thick the layer is along the first kilometre, drifting with the wind.
                float reach = min(t, 1000.0);
                float wisp = 0.0;
                [unroll] for (int s = 0; s < 4; s++)
                {
                    float3 p = eye + dir * (_Layer.w + reach * (s + 0.5) * 0.25);
                    wisp += SAMPLE_TEXTURE2D_LOD(_Noise, sampler_Noise, p.xz * 0.0021 + float2(p.y * 0.006 + _Limit.y * 0.004, _Limit.y * 0.0025), 0).z;
                }
                tau *= lerp(1.0, clamp(wisp * 0.5 - 0.1, 0.35, 1.75), saturate(reach / 200.0));

                float a = min(_Limit.x, 1.0 - exp(-tau));
                clip(a - 0.003);
                float toward = saturate(dot(dir, normalize(_FogSunDir.xyz)));
                float3 col = _FogColor.rgb + _FogSun.rgb * (_FogSun.w * pow(toward, 6.0));
                return half4(min(col, 1.22), a);   // under the bloom's soft edge: haze never glows
            }
            ENDHLSL
        }
    }
    FallBack Off
}
