// B3: smoke particles placed by the vertex stage (GpuSmoke.cs builds the mesh, GpuSmokePlan.cs is the same maths in C#).
Shader "Kestrel/GpuSmoke"
{
    Properties
    {
        _Noise ("slope xy, height", 2D) = "gray" {}
        _Clock ("time, stop", Vector) = (0, 0, 0, 0)
        _Move ("reach, rise, rests on ground", Vector) = (30, 5, 1, 0)
        _Size ("start, end, life", Vector) = (5, 20, 6, 0)
        _Lit ("sunlit, opacity", Color) = (1, 1, 1, 0.9)
        _Shade ("shaded", Color) = (0.5, 0.5, 0.55, 1)
        _Fire ("fire colour, reach", Vector) = (0, 0, 0, 10)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Name "Smoke"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Noise); SAMPLER(sampler_Noise);
            CBUFFER_START(UnityPerMaterial)
                float4 _Clock;
                float4 _Move;
                float4 _Size;
                float4 _Lit;
                float4 _Shade;
                float4 _Fire;
            CBUFFER_END

            struct Attributes
            {
                float3 start : POSITION;
                float3 heading : NORMAL;
                float4 seed : TEXCOORD0;   // corner xy, phase, random
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 corner : TEXCOORD0;
                float4 noiseUv : TEXCOORD1;   // uv, sin, cos of the sprite's turn
                float4 look : TEXCOORD2;      // alpha, erosion, height over the ground in sizes, fire
                float3 sunVS : TEXCOORD3;
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                float life = _Size.z, phase = v.seed.z, rnd = v.seed.w;
                float cycle = floor(_Clock.x / life - phase);
                float birth = (cycle + phase) * life;
                if (cycle < 0.0 || birth > _Clock.y) { o.positionCS = float4(0, 0, -10, 1); return o; }
                float age = saturate((_Clock.x - birth) / life);

                float travel = (1.0 - exp(-3.0 * age)) / (1.0 - exp(-3.0));
                float size = lerp(_Size.x, _Size.y, sqrt(age)) * (0.7 + 0.6 * rnd);
                float3 p = v.start + v.heading * (_Move.x * travel);
                p.y += _Move.y * age * age * (0.4 + rnd) + _Move.z * size * 0.32;   // rolls out along the ground, then lifts
                float3 centre = TransformObjectToWorld(p);
                float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz;
                float3 world = centre + (right * v.seed.x + up * v.seed.y) * (size * 0.5);

                float depth = -TransformWorldToView(centre).z;
                float clear = smoothstep(0.35, 1.1, depth / size);   // never a wall of smoke on the lens, and no cost there
                float alpha = _Lit.a * smoothstep(0.0, 0.06, age) * (1.0 - smoothstep(0.45, 1.0, age)) * clear;
                if (alpha < 0.004) { o.positionCS = float4(0, 0, -10, 1); return o; }

                o.positionCS = TransformWorldToHClip(world);
                o.corner = v.seed.xy;
                float turn = rnd * 6.2831853 + age * (rnd - 0.5) * 3.0;
                float s, c; sincos(turn, s, c);
                float2 q = float2(c * v.seed.x - s * v.seed.y, s * v.seed.x + c * v.seed.y);
                o.noiseUv = float4(q * 0.34 + float2(rnd * 7.31, rnd * 3.17 + age * 0.35), s, c);
                float ground = _Move.z > 0.5 ? (TransformWorldToObject(world).y / (size * 0.22)) : 1.0;
                float fromFire = length(p.xz);
                o.look = float4(alpha, 0.25 + 0.6 * age, ground, exp(-fromFire / _Fire.w));
                o.sunVS = TransformWorldToViewDir(GetMainLight().direction);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r2 = dot(i.corner, i.corner);
                clip(1.0 - r2);
                float3 noise = SAMPLE_TEXTURE2D(_Noise, sampler_Noise, i.noiseUv.xy).xyz;
                // Edges are eaten away by the noise as the puff ages, so it billows and tears instead of fading as a disc.
                float density = saturate((1.0 - sqrt(r2)) * 1.9 + (noise.z - 0.5) * 1.5 - i.look.y * 0.35);
                float a = i.look.x * smoothstep(0.0, 0.55, density) * saturate(i.look.z);
                clip(a - 0.004);
                float2 slope = noise.xy * 2.0 - 1.0;
                slope = float2(i.noiseUv.w * slope.x + i.noiseUv.z * slope.y, -i.noiseUv.z * slope.x + i.noiseUv.w * slope.y);
                float3 n = normalize(float3(i.corner - slope * 0.8, sqrt(1.0 - r2) + 0.25));
                float light = saturate(dot(n, i.sunVS) * 0.55 + 0.45);
                light *= 0.75 + 0.5 * (noise.z - 0.25);
                float3 col = lerp(_Shade.rgb, _Lit.rgb, saturate(light));
                col += _Fire.rgb * i.look.w * (0.65 - 0.35 * n.y);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
