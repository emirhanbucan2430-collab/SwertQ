// Hacimsel bulutlar: gökyüzü yarımküresini küçük bir haritaya ışın yürüterek çizer.
// C# tarafı haritayı karo karo günceller, bu yüzden telefonda ucuzdur.
Shader "Hidden/SwertQ/BulutHaritasi"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler3D _Noise;               // r: Perlin-Worley, g: ince Worley
            float4 _Wind;                   // xz kayma (m), w: örtü 0..1
            float3 _SunDir, _SunColor, _SkyTop, _SkyLow;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            #define BASE 900.0
            #define TOP 1900.0

            float density(float3 p, float detail)
            {
                float h = saturate((p.y - BASE) / (TOP - BASE));
                float3 q = p; q.xz += _Wind.xz;
                float big = tex3Dlod(_Noise, float4(q.xz / 9000.0, 0.37, 0).xzyw).r;
                float cover = saturate(_Wind.w + (big - 0.5) * 0.9);
                float shape = tex3Dlod(_Noise, float4(q / 2600.0, 0)).r;
                // Altı düz, üstü kabarık bulut profili
                float profile = smoothstep(0.0, 0.10, h) * smoothstep(1.0, 0.35, h);
                float d = saturate((shape * profile - (1.0 - cover)) / max(cover, 0.05));
                if (detail > 0.5 && d > 0.0)
                {
                    float fine = tex3Dlod(_Noise, float4(q / 620.0, 0)).g;
                    d = saturate(d - (1.0 - d) * fine * 0.55);
                }
                return d;
            }

            float hg(float c, float g) { float g2 = g * g; return (1 - g2) / pow(max(1e-3, 1 + g2 - 2 * g * c), 1.5) * 0.25; }

            float4 frag(v2f i) : SV_Target
            {
                float2 p = (i.uv * 2 - 1) * 1.02;
                float r2 = dot(p, p);
                float3 dir = normalize(float3(2 * p.x, 1 - r2, 2 * p.y));
                if (dir.y < 0.015) return float4(0, 0, 0, 1);

                float y = dir.y + 0.03;     // ufukta sonsuza gitmesin
                float t0 = BASE / y, t1 = min(TOP / y, t0 + 5200);
                const int STEPS = 26;
                float dt = (t1 - t0) / STEPS;
                float jitter = frac(52.9829189 * frac(dot(floor(i.uv * 512), float2(0.06711056, 0.00583715))));
                float t = t0 + dt * jitter;

                float c = dot(dir, _SunDir);
                float phase = lerp(hg(c, 0.72), hg(c, -0.18), 0.45) + 0.06;
                float trans = 1; float3 light = 0;
                [loop] for (int s = 0; s < STEPS; s++)
                {
                    float3 q = dir * t; q.y = y * t;
                    float d = density(q, 1);
                    if (d > 0.01)
                    {
                        float sun = 0, ls = 70;
                        [unroll] for (int k = 0; k < 4; k++) { sun += density(q + _SunDir * ls, 0) * ls; ls *= 1.9; }
                        float tau = sun * 0.011;
                        float beer = max(exp(-tau), exp(-tau * 0.22) * 0.55);
                        float powder = 1 - exp(-d * 5.0);
                        float h = saturate((q.y - BASE) / (TOP - BASE));
                        float3 amb = lerp(_SkyLow, _SkyTop, h) * (0.45 + 0.55 * h);
                        float3 L = _SunColor * beer * phase * (0.45 + 0.55 * powder) * 5.2 + amb;
                        float a = 1 - exp(-d * dt * 0.013);
                        light += trans * a * L;
                        trans *= 1 - a;
                        if (trans < 0.02) break;
                    }
                    t += dt;
                }
                float fade = smoothstep(0.015, 0.14, dir.y);
                return float4(light * fade, lerp(1, trans, fade));
            }
            ENDCG
        }
    }
}
