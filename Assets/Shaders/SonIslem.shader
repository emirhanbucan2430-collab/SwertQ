// Tek geçişte sis + hareket bulanıklığı; ayrıca bloom, ışık huzmesi, ton eşleme.
Shader "Hidden/SwertQ/SonIslem"
{
    Properties { _MainTex ("", 2D) = "white" {} }
    CGINCLUDE
    #pragma target 3.5
    #include "UnityCG.cginc"
    sampler2D _MainTex, _Bloom, _Rays, _GI;
    float4 _MainTex_TexelSize;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    sampler3D _Noise;
    float4x4 _CamToWorld, _PrevVP;
    float4 _TanHalf, _Hero, _FogWind, _SunScreen;    // _Hero: xyz ayak konumu, w yarıçap
    float3 _FogColor, _FogSun, _SunDir, _RayColor;
    float _FogDensity, _FogFalloff, _BlurAmount, _BloomAmount, _Frame, _GIAmount, _AOAmount;
    float4 _LightView, _BlurStep;     // güneş yönü (görüş uzayı), w: gücü
    float _Exposure;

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
    float3 worldRay(float2 uv) { return mul((float3x3)_CamToWorld, float3((uv * 2 - 1) * _TanHalf.xy, 1)); }
    float heroMask(float3 w)
    {
        float3 d = w - _Hero.xyz;
        return 1 - smoothstep(_Hero.w * 0.8, _Hero.w, length(d.xz)) * 1.0 * step(-0.2, d.y);
    }

    float3 fog(float3 col, float3 cam, float3 ray, float depth)
    {
        float3 v = ray * depth;
        float len = length(v);
        float sky = step(_ProjectionParams.z * 0.98, depth);
        // Yükseklikle seyrelen sis (analitik)
        float k = _FogFalloff, dy = v.y * k;
        float integral = abs(dy) > 1e-3 ? (1 - exp(-dy)) / dy : 1;
        // Rüzgarla akan sis kümeleri
        float3 q = cam + v * saturate(18 / len);
        float n = tex3Dlod(_Noise, float4((q + _FogWind.xyz) / 34, 0)).r;
        float a = 1 - exp(-_FogDensity * (0.7 + 0.6 * n) * len * exp(-cam.y * k) * integral);
        a = saturate(a) * (1 - sky);
        float s = pow(saturate(dot(v / len, _SunDir)), 8);
        return lerp(col, _FogColor + _FogSun * s, a);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass // 0: sis + hareket bulanıklığı
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float depth = eyeDepth(i.duv);
                float3 ray = worldRay(i.duv), cam = _WorldSpaceCameraPos;
                float3 w = cam + ray * depth;
                float4 pc = mul(_PrevVP, float4(w, 1));
                float2 prev = pc.xy / max(pc.w, 1e-3) * 0.5 + 0.5;
                float2 vel = (i.duv - prev) * _BlurAmount * step(0.01, pc.w);
                float sp = length(vel);
                vel *= min(sp, 0.035) / max(sp, 1e-5) * (1 - heroMask(w) * step(depth, 60));
                float3 col = tex2D(_MainTex, i.uv).rgb;
                float4 gi = tex2D(_GI, i.duv);
                // Yansıyan ışık, alan yüzeyin kendi rengiyle çarpılır
                float3 tint = col / (max(col.r, max(col.g, col.b)) + 0.12);
                float inside = step(depth, _ProjectionParams.z * 0.98);
                float3 lit = col * lerp(1, gi.a, _AOAmount) + gi.rgb * tint * _GIAmount;
                float3 gain = lerp(1, lit / max(col, 0.004), inside);
                col *= gain;
                if (dot(vel, vel) > 1e-6)
                {
                    float2 dir = i.uv.y == i.duv.y ? vel : float2(vel.x, -vel.y);
                    float dither = frac(52.9829189 * frac(dot(i.pos.xy + _Frame * 5.588, float2(0.06711056, 0.00583715)))) - 0.5;
                    float total = 1;
                    [unroll] for (int k = 0; k < 6; k++)
                    {
                        float f = (k + 0.5 + dither) / 6 - 0.5;
                        float2 o = dir * f, od = vel * f;
                        // Karakterin rengi arka plana bulaşmasın
                        float sd = eyeDepth(i.duv + od);
                        float keep = 1 - heroMask(cam + worldRay(i.duv + od) * sd) * step(sd, 60);
                        col += tex2Dlod(_MainTex, float4(i.uv + o, 0, 0)).rgb * gain * keep;
                        total += keep;
                    }
                    col /= total;
                }
                return float4(fog(col, cam, ray, depth), 1);
            }
            ENDCG
        }

        Pass // 1: parlak bölge + küçült
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy;
                float3 c = tex2D(_MainTex, i.uv + t * float2(-1, -1)).rgb + tex2D(_MainTex, i.uv + t * float2(1, -1)).rgb
                         + tex2D(_MainTex, i.uv + t * float2(-1, 1)).rgb + tex2D(_MainTex, i.uv + t * float2(1, 1)).rgb;
                c = min(c * 0.25, 8);
                float b = max(c.r, max(c.g, c.b));
                return float4(c * smoothstep(0.85, 1.7, b), 1);
            }
            ENDCG
        }

        Pass // 2: yumuşat (küçültme ve büyütmede)
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy * 1.2;
                float3 c = tex2D(_MainTex, i.uv).rgb * 2;
                c += tex2D(_MainTex, i.uv + t * float2(-1, -1)).rgb + tex2D(_MainTex, i.uv + t * float2(1, -1)).rgb;
                c += tex2D(_MainTex, i.uv + t * float2(-1, 1)).rgb + tex2D(_MainTex, i.uv + t * float2(1, 1)).rgb;
                return float4(c / 6, 1);
            }
            ENDCG
        }

        Pass // 3: ışık huzmeleri (güneşe doğru, derinlikle maskeli)
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target
            {
                float2 d = (_SunScreen.xy - i.duv) / 14 * 0.85;
                float dither = frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))));
                float2 uv = i.duv + d * dither; float sum = 0, w = 1;
                [unroll] for (int k = 0; k < 14; k++)
                {
                    float sky = step(0.98, Linear01Depth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv, 0, 0))));
                    float2 e = (uv - _SunScreen.xy) * float2(_SunScreen.w, 1);
                    float lum = dot(tex2Dlod(_MainTex, float4(uv.x, i.uv.y == i.duv.y ? uv.y : 1 - uv.y, 0, 0)).rgb, 0.33);
                    sum += sky * saturate(lum) * exp(-dot(e, e) * 7) * w;
                    w *= 0.93; uv += d;
                }
                return float4(_RayColor * sum / 9 * _SunScreen.z, 1);
            }
            ENDCG
        }

        Pass // 4: birleştir + ton eşleme + kenar karartma
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float3 aces(float3 x) { return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14)); }
            float4 frag(v2f i) : SV_Target
            {
                float3 c = tex2D(_MainTex, i.uv).rgb;
                c += tex2D(_Bloom, i.duv).rgb * _BloomAmount + tex2D(_Rays, i.duv).rgb;
                c = aces(c * _Exposure);
                float g = dot(c, float3(0.21, 0.72, 0.07));
                c = lerp(g.xxx, c, 1.12);
                float2 q = i.uv - 0.5;
                c *= 1 - dot(q, q) * 0.55;
                c += (frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715)))) - 0.5) / 255;
                return float4(c, 1);
            }
            ENDCG
        }

        Pass // 5: temas gölgesi (AO) + yüzeyden yüzeye renk yansıması
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float3 viewPos(float2 uv) { return float3((uv * 2 - 1) * _TanHalf.xy, 1) * eyeDepth(uv); }
            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.duv;
                float3 P = viewPos(uv);
                if (P.z > 75) return float4(0, 0, 0, 1);
                float2 px = (_ScreenParams.zw - 1) * 1.5;
                float3 r1 = viewPos(uv + float2(px.x, 0)) - P, l1 = P - viewPos(uv - float2(px.x, 0));
                float3 u1 = viewPos(uv + float2(0, px.y)) - P, d1 = P - viewPos(uv - float2(0, px.y));
                float3 N = normalize(cross(abs(u1.z) < abs(d1.z) ? u1 : d1, abs(r1.z) < abs(l1.z) ? r1 : l1));
                if (dot(N, P) > 0) N = -N;
                P += N * (0.004 + P.z * 0.0025);
                float noise = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(0.06711056, 0.00583715))));
                const float R = 1.7;
                float2 rad = min(R / (P.z * _TanHalf.xy) * 0.5, 0.28);
                float ao = 0, aw = 0; float3 gi = 0;
                [unroll] for (int k = 0; k < 12; k++)
                {
                    float f = (k + noise) / 12, a = k * 2.399963 + noise * 6.2831;
                    float sr = f * f * 0.92 + 0.03;
                    float2 suv = uv + float2(cos(a), sin(a)) * rad * sr;
                    if (any(suv != saturate(suv))) continue;
                    float3 v = viewPos(suv) - P;
                    float d2 = dot(v, v), d = sqrt(d2) + 1e-4, nd = dot(v, N) / d;
                    float range = saturate(1 - d2 / (R * R * 1.6));
                    float near = saturate(1 - d2 / 0.55);                // AO yalnızca yakın çevre
                    ao += saturate(nd - 0.06) * near; aw += 1;
                    // Uzak örnek daha geniş alanı temsil eder
                    float3 c = min(tex2Dlod(_MainTex, float4(suv.x, i.uv.y == i.duv.y ? suv.y : 1 - suv.y, 0, 0)).rgb, 2.5);
                    gi += c * saturate(nd) * range * (0.35 + 1.3 * f);
                }
                float occ = saturate(1 - ao / max(aw, 1) * 2.9);
                gi /= 12;

                // Güneşe doğru kısa ışın: ayak altı ve köşe temas gölgesi
                float hit = 0;
                if (_LightView.w > 0.01 && dot(N, _LightView.xyz) > 0.02)
                {
                    float len = 0.42, thick = 0.22;
                    [unroll] for (int s = 0; s < 8; s++)
                    {
                        float3 q = P + _LightView.xyz * len * (s + 0.35 + noise * 0.6) / 8;
                        float2 quv = q.xy / (q.z * _TanHalf.xy) * 0.5 + 0.5;
                        float dz = q.z - eyeDepth(quv);
                        hit = max(hit, step(0.012 + P.z * 0.002, dz) * step(dz, thick) * (1 - s / 9.0));
                    }
                }
                occ *= 1 - hit * 0.5 * _LightView.w;
                return float4(gi, occ);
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
                    float g = exp(-k * k * 0.16) * saturate(1 - abs(eyeDepth(i.duv + o) - z) / (0.06 + z * 0.02));
                    c += tex2Dlod(_MainTex, float4(i.uv + o, 0, 0)) * g; w += g;
                }
                return c / w;
            }
            ENDCG
        }
    }
}
