// Yol izleme (path tracing): piksel başına ışın + zamansal birikim + gürültü temizleme.
Shader "Hidden/SwertQ/Lumen"
{
    CGINCLUDE
    #pragma target 3.5
    #include "IsinIzleme.cginc"
    sampler2D _MainTex, _PrevColor, _GIHistory;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    float4 _MainTex_TexelSize, _LTan, _LStep, _LSize;       // _LSize: xy çözünürlük
    float4x4 _LCamToWorld, _LWorldToCam, _LPrevVP;
    float _LFrame, _LValid;
    float3 _LHeroMove;

    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
    v2f vert(appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
    float eye(float2 uv) { return LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv, 0, 0))); }
    float3 vpos(float2 uv) { return float3((uv * 2 - 1) * _LTan.xy, 1) * eye(uv); }
    float2 toUV(float3 q) { return q.xy / (q.z * _LTan.xy) * 0.5 + 0.5; }
    float3 vnormal(float2 uv, float3 P)
    {
        float2 e = _LTan.zw * 1.5;
        float3 r1 = vpos(uv + float2(e.x, 0)) - P, l1 = P - vpos(uv - float2(e.x, 0)), u1 = vpos(uv + float2(0, e.y)) - P, d1 = P - vpos(uv - float2(0, e.y));
        float3 N = normalize(cross(abs(u1.z) < abs(d1.z) ? u1 : d1, abs(r1.z) < abs(l1.z) ? r1 : l1));
        return dot(N, P) > 0 ? -N : N;
    }
    float3 toWorld(float3 P) { return mul(_LCamToWorld, float4(P, 1)).xyz; }
    float2 prevUV(float3 w) { float4 c = mul(_LPrevVP, float4(w, 1)); return c.w > 0.01 ? c.xy / c.w * 0.5 + 0.5 : -1; }
    float2 rnd(float2 pix, float k)
    {
        float f = _LFrame + k * 17;
        float a = frac(52.9829189 * frac(dot(floor(pix) + 5.588238 * fmod(f, 64), float2(0.06711056, 0.00583715))));
        float b = frac(52.9829189 * frac(dot(floor(pix).yx + 47.13 + 3.1415 * fmod(f, 61), float2(0.06711056, 0.00583715))));
        return float2(a, b);
    }
    float3 clampLum(float3 c, float m) { float l = max(c.r, max(c.g, c.b)); return c * min(1, m / max(l, 1e-4)); }

    // Vurulan nokta ekrandaysa önceki karenin gerçek rengi kullanılır: sonsuz sekme ve tam doku ayrıntısı
    bool onScreen(float3 w, float3 n, out float3 c)
    {
        c = 0; if (_LValid < 0.5) return false;
        float3 q = mul(_LWorldToCam, float4(w, 1)).xyz; if (q.z < 0.2) return false;
        float2 uv = toUV(q); if (any(uv < 0.01) || any(uv > 0.99)) return false;
        if (abs(eye(uv) - q.z) > 0.18 + q.z * 0.025) return false;
        float2 pu = prevUV(w); if (any(pu != saturate(pu))) return false;
        c = tex2Dlod(_PrevColor, float4(pu, 0, 0)).rgb; return true;
    }
    float3 radiance(float3 w, Hit h, float ambient) { float3 c; if (onScreen(w, h.n, c)) return c; return shade(w, h, ambient); }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass // 0: dağınık ışık için yol izleme
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ IKI_SEKME
            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv; float3 P = vpos(uv);
                if (P.z > 170) return float4(0, 0, 0, P.z);
                float3 N = vnormal(uv, P), wN = normalize(mul((float3x3)_LCamToWorld, N)), w = toWorld(P);
                float2 x = rnd(i.pos.xy, 0); float3 d = cosDir(wN, x);
                float3 vd = mul((float3x3)_LWorldToCam, d), S = P + N * (0.012 + P.z * 0.003);

                // Yakın çevre: derinlik tamponunda kısa ışın (ince ayrıntı ve temas gölgesi)
                float reach = 0.9; float j = frac(x.x * 13.7 + x.y * 7.3);
                [loop] for (int k = 0; k < 8; k++)
                {
                    float f = (k + j) / 8; float3 q = S + vd * reach * f * f; if (q.z < 0.1) break;
                    float2 quv = toUV(q); if (any(quv != saturate(quv))) break;
                    float dz = q.z - eye(quv);
                    if (dz > 0.008 + q.z * 0.002 && dz < 0.30)
                    {
                        float2 pu = prevUV(toWorld(vpos(quv)));
                        float3 c = _LValid > 0.5 && all(pu == saturate(pu)) ? tex2Dlod(_PrevColor, float4(pu, 0, 0)).rgb : _LGround * 0.3;
                        return float4(clampLum(c, 6), P.z);
                    }
                }
                Hit h; float3 ro = w + wN * 0.34, L;
                if (trace(ro, d, 60, h))
                {
                    float3 p = ro + d * h.t; 
                    #ifdef IKI_SEKME
                    float3 c;
                    if (onScreen(p, h.n, c)) L = c;
                    else
                    {
                        L = shade(p, h, 0.12);
                        float3 d2 = cosDir(h.n, rnd(i.pos.xy, 1)); Hit h2; float3 r2 = p + h.n * 0.34;
                        L += h.alb * (trace(r2, d2, 30, h2) ? radiance(r2 + d2 * h2.t, h2, 0.55) : skyMap(d2, 5).rgb);
                    }
                    #else
                    L = radiance(p, h, 0.6);
                    #endif
                }
                else L = skyMap(d, 4).rgb;
                return float4(clampLum(L, 6), P.z);
            }
            ENDCG
        }

        Pass // 1: zamansal birikim
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float4 c = tex2Dlod(_MainTex, float4(i.uv, 0, 0));
                if (c.a > 170 || _LValid < 0.5) return c;
                float3 w = toWorld(vpos(i.uv)), dh = w - _HeroCap.xyz;
                if (length(dh.xz) < 0.8 && dh.y > 0.03 && dh.y < 2.1) w -= _LHeroMove;
                float4 pc = mul(_LPrevVP, float4(w, 1)); float2 pu = pc.xy / max(pc.w, 1e-3) * 0.5 + 0.5;
                if (any(pu != saturate(pu))) return c;
                float4 h = tex2Dlod(_GIHistory, float4(pu, 0, 0));
                float ok = step(abs(h.a - pc.w), 0.12 + pc.w * 0.05);
                // Aniden değişen ışığa yetişsin
                float3 m1 = 0, m2 = 0; float2 t = _LStep.xy;
                [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++) { float3 s = tex2Dlod(_MainTex, float4(i.uv + t * float2(x, y) * 2, 0, 0)).rgb; m1 += s; m2 += s * s; }
                m1 /= 9; float3 dv = sqrt(max(0, m2 / 9 - m1 * m1)) * 2.2 + 0.03;
                h.rgb = lerp(h.rgb, clamp(h.rgb, m1 - dv, m1 + dv), 0.35);
                return float4(lerp(c.rgb, h.rgb, 0.93 * ok), c.a);
            }
            ENDCG
        }

        Pass // 2: kenara saygılı gürültü temizleme (à-trous)
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float4 c = tex2Dlod(_MainTex, float4(i.uv, 0, 0)); if (c.a > 170) return c;
                float3 P = vpos(i.uv), N = vnormal(i.uv, P); float3 s = c.rgb * 1.5; float w = 1.5, tol = 0.035 + P.z * 0.010;
                [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
                {
                    if (x == 0 && y == 0) continue;
                    float2 u = i.uv + _LStep.xy * _LStep.z * float2(x, y); float4 q = tex2Dlod(_MainTex, float4(u, 0, 0));
                    float3 Q = float3((u * 2 - 1) * _LTan.xy, 1) * q.a;
                    float g = saturate(1 - abs(dot(N, Q - P)) / tol) * (x * y == 0 ? 1 : 0.7) * step(q.a, 170);
                    s += q.rgb * g; w += g;
                }
                return float4(s / w, c.a);
            }
            ENDCG
        }

        Pass // 3: ıslak zeminde ışın izlemeli yansıma
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv; float3 P = vpos(uv); if (P.z > 80) return 0;
                float3 w = toWorld(P); if (abs(w.y) > 0.07) return 0;
                float a, b, wet = groundWet(w, a, b); float2 x = rnd(i.pos.xy, 3) - 0.5; float rough = lerp(0.13, 0.004, wet);
                float3 V = normalize(w - _WorldSpaceCameraPos), N = normalize(float3(x.x * rough, 1, x.y * rough)), R = reflect(V, N); R.y = max(R.y, 0.01); R = normalize(R);
                float3 vr = mul((float3x3)_LWorldToCam, R), S = P + mul((float3x3)_LWorldToCam, float3(0, 0.02, 0)); float t = 0.10 * (0.7 + x.x), pt = 0;
                [loop] for (int k = 0; k < 20; k++)
                {
                    float3 q = S + vr * t; if (q.z < 0.15) break; float2 quv = toUV(q); if (any(quv != saturate(quv))) break;
                    float dz = q.z - eye(quv);
                    if (dz > 0 && dz < 0.3 + t * 0.14)
                    {
                        float lo = pt, hi = t; [unroll] for (int r = 0; r < 4; r++) { float m = (lo + hi) * 0.5; float3 qm = S + vr * m; if (qm.z > eye(toUV(qm))) hi = m; else lo = m; }
                        float2 pu = prevUV(toWorld(vpos(toUV(S + vr * hi))));
                        if (_LValid > 0.5 && all(pu == saturate(pu))) return float4(clampLum(tex2Dlod(_PrevColor, float4(pu, 0, 0)).rgb, 10), 1);
                        break;
                    }
                    pt = t; t = t * 1.23 + 0.05;
                }
                // Ekran dışındaki nesne: mesafe alanında izle
                Hit h; float3 ro = w + float3(0, 0.30, 0);
                if (trace(ro, R, 55, h)) return float4(clampLum(radiance(ro + R * h.t, h, 0.65), 10), 1);
                return 0;
            }
            ENDCG
        }
    }
}
