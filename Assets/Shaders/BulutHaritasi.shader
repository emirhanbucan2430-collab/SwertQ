// Atmosfer saçılımı + hacimsel bulutlar. Yarımküre haritasına karo karo çizilir; telefonda bu yüzden ucuzdur.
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
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "SwertQ.cginc"

            float4 _Wind;
            float3 _RealSun, _LightDir, _LightColor, _AmbTop, _AmbLow, _NightSky;
            float _SunPower, _MoonPower;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }

            // --- tek saçılımlı atmosfer (Rayleigh + Mie + ozon). Atmosphere.cs içindeki Scatter ile aynı.
            #define RP 6360e3
            #define RA 6420e3
            static const float3 BR = float3(5.8e-6, 13.5e-6, 33.1e-6);
            static const float3 BO = float3(0.65e-6, 1.9e-6, 0.085e-6);
            #define BM 5.0e-6
            float exitDist(float3 p, float3 d, float r) { float b = dot(p, d), c = dot(p, p) - r * r; return -b + sqrt(max(0, b * b - c)); }
            float3 sunTrans(float3 p, float3 s)
            {
                float b = dot(p, s), miss = sqrt(max(0, dot(p, p) - b * b));
                float shade = b > 0 ? 1 : smoothstep(RP - 14e3, RP + 9e3, miss);
                float L = exitDist(p, s, RA), dr = 0, dm = 0;
                [unroll] for (int i = 0; i < 5; i++) { float a = (i + 0.5) / 5; float h = max(0, length(p + s * L * a * a) - RP); float w = L * (2 * i + 1) / 25; dr += exp(-h / 8000) * w; dm += exp(-h / 1200) * w; }
                return exp(-(BR * dr + BO * dr + BM * 1.1 * dm)) * shade;
            }
            float3 scatter(float3 d, float3 s)
            {
                float3 p0 = float3(0, RP + 120, 0); float L = min(exitDist(p0, d, RA), 420e3);
                float c = dot(d, s), pr = 0.0597 * (1 + c * c), g = 0.76, pm = 0.119 * (1 - g * g) * (1 + c * c) / ((2 + g * g) * pow(max(1e-4, 1 + g * g - 2 * g * c), 1.5));
                float3 sum = 0; float dr = 0, dm = 0;
                [unroll] for (int i = 0; i < 12; i++)
                {
                    float a = (i + 0.5) / 12; float3 p = p0 + d * L * a * a; float w = L * (2 * i + 1) / 144, h = max(0, length(p) - RP);
                    float er = exp(-h / 8000) * w, em = exp(-h / 1200) * w; dr += er; dm += em;
                    float3 t = exp(-(BR * dr + BO * dr + BM * 1.1 * dm)) * sunTrans(p, s);
                    // ikinci saçılım yaklaşığı: gökyüzü simsiyah kalmasın
                    sum += t * (BR * er * (pr + 0.028) + BM * em * (pm + 0.02));
                }
                return sum;
            }

            float density(float3 p, float detail)
            {
                float3 q = p; q.xz += _Wind.xz;
                float tall, c = cloudCover(q.xz, _Wind.w, tall);
                float d = cloudShape(q, c, tall);
                if (detail > 0.5 && d > 0)
                {
                    float h = saturate((q.y - CLOUD_BASE) / (CLOUD_TOP - CLOUD_BASE));
                    float f = tex3Dlod(_Noise, float4(q / 780.0, 0)).g * 0.62 + tex3Dlod(_Noise, float4(q / 270.0 + 0.2, 0)).g * 0.38;
                    // altta lifli, üstte karnabahar
                    f = lerp(1 - f, f, saturate(h * 5));
                    d = saturate((d - f * 0.42 * (1 - d * 0.6)) / 0.72);
                }
                return d;
            }

            float hg(float c, float g) { float g2 = g * g; return (1 - g2) / pow(max(1e-3, 1 + g2 - 2 * g * c), 1.5) * 0.0796; }

            float4 frag(v2f i) : SV_Target
            {
                float2 p = (i.uv * 2 - 1) * 1.02;
                float r2 = min(dot(p, p), 0.9999);
                float3 dir = normalize(float3(2 * p.x, 1 - r2, 2 * p.y));
                float3 sky = scatter(dir, _RealSun) * _SunPower + _NightSky * (1 + 1.4 * pow(1 - dir.y, 4));
                if (_MoonPower > 0.001) sky += scatter(dir, _LightDir) * _MoonPower;

                // yüksek, ince sirrus
                float3 cp = dir * (8500 / (dir.y + 0.06)); cp.xz += _Wind.xz * 1.6;
                float s1 = tex3Dlod(_Noise, float4(cp.x / 21000, 0.42, cp.z / 7000, 0)).r, s2 = tex3Dlod(_Noise, float4(cp.x / 6100, 0.77, cp.z / 2300, 0)).g;
                float cir = smoothstep(0.52, 1.0, s1) * (0.35 + 0.65 * s2) * smoothstep(0.05, 0.3, dir.y) * 0.5;
                float c = dot(dir, _LightDir);
                sky = lerp(sky, _LightColor * (0.16 + 1.5 * hg(c, 0.6)) + _AmbTop * 0.5, cir * 0.62);

                float y = dir.y + 0.025;
                float t0 = CLOUD_BASE / y, t1 = min(CLOUD_TOP / y, t0 + 9000);
                const int STEPS = 44;
                float dt = (t1 - t0) / STEPS;
                float t = t0 + dt * frac(52.9829189 * frac(dot(floor(i.uv * 1024), float2(0.06711056, 0.00583715))));
                float3 light = 0; float trans = 1, meanT = 0, weight = 1e-4;
                [loop] for (int s = 0; s < STEPS && t < t1; s++)
                {
                    float3 q = dir * t; q.y = y * t;
                    float d = density(q, 1);
                    if (d > 0.005)
                    {
                        float tau = 0, ls = 55, lt = 40;
                        [unroll] for (int k = 0; k < 5; k++) { tau += density(q + _LightDir * lt, k < 2 ? 1 : 0) * ls; lt += ls; ls *= 1.85; }
                        tau *= 0.022;
                        // çoklu saçılım: üç oktav
                        float L = exp(-tau) * (hg(c, 0.78) * 0.55 + hg(c, -0.22) * 0.45)
                                + 0.55 * exp(-tau * 0.34) * (hg(c, 0.42) * 0.6 + hg(c, -0.1) * 0.4)
                                + 0.36 * exp(-tau * 0.1) * 0.0796;
                        float powder = lerp(1, 1 - exp(-d * 7), 0.55 * saturate(0.6 - c * 0.5));
                        float h = saturate((q.y - CLOUD_BASE) / (CLOUD_TOP - CLOUD_BASE));
                        float3 amb = lerp(_AmbLow, _AmbTop, smoothstep(0, 0.8, h)) * (0.35 + 0.65 * h) * (1 - 0.45 * d);
                        float3 S = _LightColor * L * powder * 13.0 + amb;
                        float a = 1 - exp(-d * dt * 0.021);
                        light += trans * a * S; meanT += trans * a * t; weight += trans * a;
                        trans *= 1 - a;
                        if (trans < 0.015) { trans = 0; break; }
                    }
                    t += dt;
                }
                // uzaktaki bulut havaya karışır
                float air = exp(-max(0, meanT / weight - 2500) / 15000);
                float cover = (1 - trans) * smoothstep(0.012, 0.075, dir.y);
                float3 cl = light / max(1 - trans, 1e-3);
                float3 col = lerp(sky, lerp(sky, cl, air), cover);
                return float4(min(col, 30), (1 - cover) * (1 - cir * 0.5));
            }
            ENDCG
        }
    }
}
