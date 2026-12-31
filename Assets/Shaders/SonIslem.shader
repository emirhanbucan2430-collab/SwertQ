// Sinematik son işlem: renk sekmesi, temas gölgesi, ekran yansıması, hacimsel ışık, TAA, hareket bulanıklığı, bloom.
Shader "Hidden/SwertQ/SonIslem"
{
    Properties { _MainTex ("", 2D) = "white" {} }
    CGINCLUDE
    #pragma target 3.5
    #include "UnityCG.cginc"
    #include "SwertQ.cginc"
    sampler2D _MainTex, _Bloom, _GI, _SSR, _Vol, _History;
    float4 _MainTex_TexelSize;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    float4x4 _CamToWorld, _WorldToCam, _PrevVP;
    float4 _TanHalf, _Hero, _HeroMove, _FogWind, _LightView, _BlurStep;
    float3 _FogColor, _FogSun, _SunDir, _VolColor, _VolAmbient;
    float _FogDensity, _FogFalloff, _BlurAmount, _BloomAmount, _Frame, _GIAmount, _AOAmount, _SSRAmount, _Exposure, _HistoryWeight, _VolDensity, _GroundWet, _Sharp;
    float4 _LampPos[12], _LampColor[12]; float _LampCount;

    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 duv : TEXCOORD1; };
    v2f vert(appdata_img v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = o.duv = v.texcoord;
        #if UNITY_UV_STARTS_AT_TOP
        if (_MainTex_TexelSize.y < 0) o.duv.y = 1 - o.duv.y;
        #endif
        return o;
    }

    float eyeDepth(float2 uv) { return LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv, 0, 0))); }
    float3 viewPos(float2 uv) { return float3((uv * 2 - 1) * _TanHalf.xy, 1) * eyeDepth(uv); }
    float2 project(float3 q) { return q.xy / (q.z * _TanHalf.xy) * 0.5 + 0.5; }
    float3 worldRay(float2 uv) { return mul((float3x3)_CamToWorld, float3((uv * 2 - 1) * _TanHalf.xy, 1)); }
    float2 flip(v2f i, float2 duv) { return float2(duv.x, abs(i.uv.y - i.duv.y) < 1e-5 ? duv.y : 1 - duv.y); }
    float isSky(float z) { return step(_ProjectionParams.z * 0.98, z); }
    float ign(float2 p) { return frac(52.9829189 * frac(dot(floor(p) + _Frame * 5.588238, float2(0.06711056, 0.00583715)))); }
    float heroMask(float3 w)
    {
        float3 d = w - _Hero.xyz;
        return (1 - smoothstep(_Hero.w * 0.8, _Hero.w, length(d.xz))) * step(0.02, d.y) * step(d.y, 2.3);
    }
    float luma(float3 c) { return dot(c, float3(0.25, 0.6, 0.15)); }

    float3 viewNormal(float2 uv, float3 P)
    {
        float2 px = (_ScreenParams.zw - 1) * 1.5;
        float3 r1 = viewPos(uv + float2(px.x, 0)) - P, l1 = P - viewPos(uv - float2(px.x, 0));
        float3 u1 = viewPos(uv + float2(0, px.y)) - P, d1 = P - viewPos(uv - float2(0, px.y));
        float3 N = normalize(cross(abs(u1.z) < abs(d1.z) ? u1 : d1, abs(r1.z) < abs(l1.z) ? r1 : l1));
        return dot(N, P) > 0 ? -N : N;
    }

    float fogAmount(float3 cam, float3 v, float len)
    {
        float k = _FogFalloff, dy = v.y * k;
        float integral = abs(dy) > 1e-3 ? (1 - exp(-dy)) / dy : 1;
        float n = tex3Dlod(_Noise, float4((cam + v * saturate(18 / len) + _FogWind.xyz) / 34, 0)).r;
        return 1 - exp(-_FogDensity * (0.7 + 0.6 * n) * len * exp(-cam.y * k) * integral);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass // 0: ışığı birleştir (GI, AO, yansıma, sis, hacimsel ışık)
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float depth = eyeDepth(i.duv), sky = isSky(depth);
                float3 cam = _WorldSpaceCameraPos, v = worldRay(i.duv) * depth;
                float3 col = tex2D(_MainTex, i.uv).rgb;
                float4 gi = tex2D(_GI, i.duv), ssr = tex2D(_SSR, i.duv), vol = tex2D(_Vol, i.duv);
                float3 tint = col / (max(col.r, max(col.g, col.b)) + 0.10);
                float3 lit = col * lerp(1, gi.a, _AOAmount) + gi.rgb * tint * _GIAmount;
                lit = lerp(lit, ssr.rgb, ssr.a * _SSRAmount);
                float len = length(v);
                float a = saturate(fogAmount(cam, v, len));
                float s = pow(saturate(dot(v / len, _SunDir)), 8);
                lit = lerp(lit, _FogColor + _FogSun * s, a);
                col = lerp(lit, col, sky);
                return float4(min(col * vol.a + vol.rgb, 60), 1);
            }
            ENDCG
        }

        Pass // 1: parlak bölge
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy; float3 s = 0; float w = 0;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float3 c = min(tex2D(_MainTex, i.uv + t * float2(k % 2 * 2 - 1.0, k / 2 * 2 - 1.0)).rgb, 24);
                    float g = 1 / (1 + luma(c)); s += c * g; w += g;     // tek parlak piksel titremesin
                }
                s /= w; float b = max(s.r, max(s.g, s.b));
                return float4(s * max(smoothstep(0.75, 1.8, b), 0.035), 1);
            }
            ENDCG
        }

        Pass // 2: küçült / yumuşat
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy; float3 c = tex2D(_MainTex, i.uv).rgb * 4;
                c += tex2D(_MainTex, i.uv + t).rgb + tex2D(_MainTex, i.uv - t).rgb + tex2D(_MainTex, i.uv + t * float2(1, -1)).rgb + tex2D(_MainTex, i.uv + t * float2(-1, 1)).rgb;
                return float4(c / 8, 1);
            }
            ENDCG
        }

        Pass // 3: büyüt ve üstüne ekle (geniş bloom)
        {
            Blend One One
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy; float3 c = tex2D(_MainTex, i.uv).rgb * 4;
                c += (tex2D(_MainTex, i.uv + float2(t.x, 0)).rgb + tex2D(_MainTex, i.uv - float2(t.x, 0)).rgb + tex2D(_MainTex, i.uv + float2(0, t.y)).rgb + tex2D(_MainTex, i.uv - float2(0, t.y)).rgb) * 2;
                c += tex2D(_MainTex, i.uv + t).rgb + tex2D(_MainTex, i.uv - t).rgb + tex2D(_MainTex, i.uv + t * float2(1, -1)).rgb + tex2D(_MainTex, i.uv + t * float2(-1, 1)).rgb;
                return float4(c / 16 * 0.85, 1);
            }
            ENDCG
        }

        Pass // 4: son görüntü
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float3 film(float3 x)
            {
                // ACES uyumlu eğri (Hill): parlak renkler beyaza yumuşak kayar
                x = float3(dot(x, float3(0.59719, 0.35458, 0.04823)), dot(x, float3(0.07600, 0.90834, 0.01566)), dot(x, float3(0.02840, 0.13383, 0.83777)));
                x = (x * (x + 0.0245786) - 0.000090537) / (x * (0.983729 * x + 0.4329510) + 0.238081);
                return saturate(float3(dot(x, float3(1.60475, -0.53108, -0.07367)), dot(x, float3(-0.10208, 1.10813, -0.00605)), dot(x, float3(-0.00327, -0.07276, 1.07602))));
            }
            float4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy, q = i.uv - 0.5;
                float3 c = tex2D(_MainTex, i.uv).rgb;
                float3 a = tex2D(_MainTex, i.uv + float2(t.x, 0)).rgb, b = tex2D(_MainTex, i.uv - float2(t.x, 0)).rgb, d = tex2D(_MainTex, i.uv + float2(0, t.y)).rgb, e = tex2D(_MainTex, i.uv - float2(0, t.y)).rgb;
                float3 lo = min(c, min(min(a, b), min(d, e))), hi = max(c, max(max(a, b), max(d, e)));
                c = clamp(c + (c - (a + b + d + e) * 0.25) * _Sharp, lo, hi);
                c += tex2D(_Bloom, i.duv).rgb * _BloomAmount;
                c = film(c * _Exposure * 1.75);
                // Sinematik renk: gölgeler hafif soğuk, ışıklar sıcak
                float g = luma(c);
                c = lerp(g.xxx, c, 1.16);
                c *= lerp(float3(0.95, 0.99, 1.07), float3(1.04, 1.0, 0.95), smoothstep(0.05, 0.75, g));
                c = saturate(c); c = lerp(c, c * c * (3 - 2 * c), 0.22);
                c *= 1 - dot(q, q) * 0.5;
                c += (ign(i.pos.xy) - 0.5) / 200;
                return float4(c, 1);
            }
            ENDCG
        }

        Pass // 5: temas gölgesi + yüzeyden yüzeye renk
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.duv;
                float3 P = viewPos(uv);
                if (P.z > 90) return float4(0, 0, 0, 1);
                float3 N = viewNormal(uv, P);
                P += N * (0.004 + P.z * 0.0025);
                float noise = ign(i.pos.xy), rot = noise * 6.2831;
                const float R = 3.4;
                float2 rad = min(R / (P.z * _TanHalf.xy) * 0.5, 0.42);
                float ao = 0, aw = 0; float3 gi = 0;
                [unroll] for (int k = 0; k < 16; k++)
                {
                    float f = (k + frac(noise * 7.13)) / 16, a = k * 2.399963 + rot;
                    float sr = f * f * 0.95 + 0.012;
                    float2 suv = uv + float2(cos(a), sin(a)) * rad * sr;
                    if (any(suv != saturate(suv))) continue;
                    float3 v = viewPos(suv) - P;
                    float d2 = dot(v, v), d = sqrt(d2) + 1e-4, nd = dot(v, N) / d;
                    ao += saturate(nd - 0.05) * saturate(1 - d2 / 0.8); aw += 1;
                    float3 c = min(tex2Dlod(_MainTex, float4(flip(i, suv), 0, 0)).rgb, 5);
                    gi += c * saturate(nd * 1.15) * saturate(1 - d2 / (R * R * 1.5)) * (0.3 + 1.7 * f);
                }
                float occ = saturate(1 - ao / max(aw, 1) * 3.2);
                float hit = 0;
                if (_LightView.w > 0.01 && dot(N, _LightView.xyz) > 0.02)
                {
                    [unroll] for (int s = 0; s < 8; s++)
                    {
                        float3 q = P + _LightView.xyz * 0.5 * (s + 0.2 + noise) / 8;
                        float dz = q.z - eyeDepth(project(q));
                        hit = max(hit, step(0.012 + P.z * 0.002, dz) * step(dz, 0.25) * (1 - s / 9.0));
                    }
                }
                return float4(gi / 16, occ * (1 - hit * 0.6 * _LightView.w));
            }
            ENDCG
        }

        Pass // 6: derinliğe saygılı bulanıklaştırma
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float z = eyeDepth(i.duv), w = 1; float4 c = tex2D(_MainTex, i.uv);
                [unroll] for (int k = -3; k <= 3; k++)
                {
                    if (k == 0) continue;
                    float2 o = _BlurStep.xy * k;
                    float g = exp(-k * k * 0.15) * saturate(1 - abs(eyeDepth(i.duv + o) - z) / (0.08 + z * 0.03));
                    c += tex2Dlod(_MainTex, float4(i.uv + o, 0, 0)) * g; w += g;
                }
                return c / w;
            }
            ENDCG
        }

        Pass // 7: zamansal kenar yumuşatma (TAA)
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float3 toY(float3 c) { return float3(dot(c, float3(0.25, 0.5, 0.25)), dot(c, float3(0.5, 0, -0.5)), dot(c, float3(-0.25, 0.5, -0.25))); }
            float3 toRGB(float3 c) { return float3(c.x + c.y - c.z, c.x + c.z, c.x - c.y - c.z); }
            float3 pack(float3 c) { return c / (1 + luma(c)); }
            float3 unpack(float3 c) { return c / max(1e-3, 1 - luma(c)); }
            float4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy, at = abs(t);
                float3 c0 = tex2D(_MainTex, i.uv).rgb, m1 = 0, m2 = 0;
                float zmin = 1e9; float2 best = i.duv;
                [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
                {
                    float3 s = toY(pack(tex2Dlod(_MainTex, float4(i.uv + t * float2(x, y), 0, 0)).rgb)); m1 += s; m2 += s * s;
                    if (abs(x) + abs(y) != 1) { float2 d = i.duv + at * float2(x, y); float z = eyeDepth(d); if (z < zmin) { zmin = z; best = d; } }
                }
                float3 w = _WorldSpaceCameraPos + worldRay(best) * zmin;
                w -= _HeroMove.xyz * heroMask(w);
                float4 pc = mul(_PrevVP, float4(w, 1));
                float2 prev = i.duv + (pc.xy / max(pc.w, 1e-3) * 0.5 + 0.5 - best);
                float3 mean = m1 / 9, dev = sqrt(max(0, m2 / 9 - mean * mean)) * 1.15 + 0.002;
                float3 h = toY(pack(tex2Dlod(_History, float4(prev, 0, 0)).rgb));
                float3 v = h - mean, u = abs(v / dev); float m = max(u.x, max(u.y, u.z));
                h = m > 1 ? mean + v / m : h;
                float keep = _HistoryWeight * all(prev == saturate(prev)) * step(1e-3, pc.w);
                keep *= 1 - 0.35 * heroMask(w);
                return float4(max(0, unpack(toRGB(lerp(toY(pack(c0)), h, keep)))), 1);
            }
            ENDCG
        }

        Pass // 8: hareket bulanıklığı
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float depth = eyeDepth(i.duv); float3 cam = _WorldSpaceCameraPos, w = cam + worldRay(i.duv) * depth;
                float4 pc = mul(_PrevVP, float4(w, 1));
                float2 vel = (i.duv - (pc.xy / max(pc.w, 1e-3) * 0.5 + 0.5)) * _BlurAmount * step(0.01, pc.w);
                float sp = length(vel); vel *= min(sp, 0.045) / max(sp, 1e-5) * (1 - heroMask(w) * step(depth, 60));
                float3 col = tex2D(_MainTex, i.uv).rgb;
                if (dot(vel, vel) < 1e-6) return float4(col, 1);
                float2 dir = float2(vel.x, abs(i.uv.y - i.duv.y) < 1e-5 ? vel.y : -vel.y); float n = ign(i.pos.xy) - 0.5, total = 1;
                [unroll] for (int k = 0; k < 8; k++)
                {
                    float f = (k + 0.5 + n) / 8 - 0.5; float2 od = i.duv + vel * f; float sd = eyeDepth(od);
                    float keep = 1 - heroMask(cam + worldRay(od) * sd) * step(sd, 60);
                    col += tex2Dlod(_MainTex, float4(i.uv + dir * f, 0, 0)).rgb * keep; total += keep;
                }
                return float4(col / total, 1);
            }
            ENDCG
        }

        Pass // 9: ıslak zeminde ekran yansıması
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.duv; float3 P = viewPos(uv);
                if (P.z > 60) return 0;
                float3 w = mul(_CamToWorld, float4(P, 1)).xyz;
                if (abs(w.y) > 0.06) return 0;
                float3 Nw = mul((float3x3)_CamToWorld, viewNormal(uv, P));
                if (Nw.y < 0.8) return 0;
                float mac, mac2, wet = groundWet(w, mac, mac2) * _GroundWet;
                float noise = ign(i.pos.xy), noise2 = frac(noise * 17.31);
                // Kuru taşta dağınık, suda ayna gibi
                float rough = (1 - wet) * 0.10;
                float3 N = normalize(mul((float3x3)_WorldToCam, normalize(float3((noise - 0.5) * rough, 1, (noise2 - 0.5) * rough))));
                float3 V = normalize(P), R = reflect(V, N);
                float cosv = saturate(-dot(V, N)), fres = lerp(0.05, 1, pow(1 - cosv, 4));
                float power = fres * lerp(0.30, 1.35, wet);
                float3 S = P + N * 0.02; float t = 0.12 * (0.6 + noise * 0.8), pt = 0, found = 0; float2 hit = 0;
                [loop] for (int k = 0; k < 24; k++)
                {
                    float3 q = S + R * t; if (q.z < 0.15) break;
                    float2 quv = project(q); if (any(quv != saturate(quv))) break;
                    float dz = q.z - eyeDepth(quv);
                    if (dz > 0 && dz < 0.35 + t * 0.16)
                    {
                        float a = pt, b = t;
                        [unroll] for (int r = 0; r < 5; r++) { float m = (a + b) * 0.5; float3 qm = S + R * m; if (qm.z > eyeDepth(project(qm))) b = m; else a = m; }
                        hit = project(S + R * b); found = 1; break;
                    }
                    pt = t; t = t * 1.2 + 0.05;
                }
                if (found < 0.5) return 0;
                float2 e = smoothstep(0, 0.12, hit) * smoothstep(0, 0.12, 1 - hit);
                float3 c = min(tex2Dlod(_MainTex, float4(flip(i, hit), 0, 0)).rgb, 12);
                return float4(c, saturate(power * e.x * e.y * saturate(1.3 - t / 26)));
            }
            ENDCG
        }

        Pass // 10: hacimsel ışık: güneş huzmeleri gölge haritasından, lambaların hâlesi analitik
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ SUN_SHAFTS
            UNITY_DECLARE_SHADOWMAP(_SunShadow);
            float shadowAt(float3 w)
            {
                float4 d; float3 a;
                a = w - unity_ShadowSplitSpheres[0].xyz; d.x = dot(a, a); a = w - unity_ShadowSplitSpheres[1].xyz; d.y = dot(a, a);
                int c = d.x < unity_ShadowSplitSqRadii.x ? 0 : d.y < unity_ShadowSplitSqRadii.y ? 1 : 2;
                if (c == 2) return 1;
                float3 p = mul(unity_WorldToShadow[c], float4(w, 1)).xyz;
                return UNITY_SAMPLE_SHADOW(_SunShadow, p);
            }
            float4 frag(v2f i) : SV_Target
            {
                float depth = eyeDepth(i.duv); float3 cam = _WorldSpaceCameraPos, ray = worldRay(i.duv);
                float rl = length(ray), len = min(depth * rl, 70); float3 d = ray / rl;
                float3 sum = 0; float trans = 1;
                #ifdef SUN_SHAFTS
                float c = dot(d, _SunDir), g = 0.62, ph = (1 - g * g) / pow(max(1e-3, 1 + g * g - 2 * g * c), 1.5) * 0.35 + 0.22;
                const int STEPS = 14; float n = ign(i.pos.xy), prev = 0;
                [loop] for (int k = 0; k < STEPS; k++)
                {
                    float e = (k + 1.0) / STEPS; e = e * e * len; float ds = e - prev; float3 w = cam + d * (prev + ds * n); prev = e;
                    float dens = _VolDensity * exp(-max(0, w.y) * 0.13) * (0.45 + 1.1 * tex3Dlod(_Noise, float4((w + _FogWind.xyz * 1.4) / 13, 0)).r);
                    float a = 1 - exp(-dens * ds);
                    sum += trans * a * (_VolColor * ph * shadowAt(w) + _VolAmbient); trans *= 1 - a;
                }
                #endif
                // Nokta ışık hâlesi: ışın boyunca 1/r² integrali
                [loop] for (int l = 0; l < (int)_LampCount; l++)
                {
                    float3 q = cam - _LampPos[l].xyz; float b = dot(d, q), s2 = max(dot(q, q) - b * b, 0.02), s = sqrt(s2);
                    float I = (atan((len + b) / s) - atan(b / s)) / s;
                    sum += _LampColor[l].rgb * max(0, I - 0.05) * exp(-s * 0.35);
                }
                return float4(sum, trans);
            }
            ENDCG
        }
    }
}
