// Tek geçişte sis + hareket bulanıklığı; ayrıca bloom, ışık huzmesi, ton eşleme.
Shader "Hidden/SwertQ/SonIslem"
{
    Properties { _MainTex ("", 2D) = "white" {} }
    CGINCLUDE
    #pragma target 3.0
    #include "UnityCG.cginc"
    sampler2D _MainTex, _Bloom, _Rays;
    float4 _MainTex_TexelSize;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    sampler3D _Noise;
    float4x4 _CamToWorld, _PrevVP;
    float4 _TanHalf, _Hero, _FogWind, _SunScreen;    // _Hero: xyz ayak konumu, w yarıçap
    float3 _FogColor, _FogSun, _SunDir, _RayColor;
    float _FogDensity, _FogFalloff, _BlurAmount, _BloomAmount, _Frame;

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
        float n = tex3Dlod(_Noise, float4((q + _FogWind.xyz) / 34, 0)).r + tex3Dlod(_Noise, float4((cam + v * saturate(42 / len) + _FogWind.xyz * 1.6) / 61, 0)).r;
        float a = 1 - exp(-_FogDensity * (0.35 + 0.75 * n) * len * exp(-cam.y * k) * integral);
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
                        col += tex2Dlod(_MainTex, float4(i.uv + o, 0, 0)).rgb * keep;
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
                c = aces(c * 0.86);
                float g = dot(c, float3(0.21, 0.72, 0.07));
                c = lerp(g.xxx, c, 1.12);
                float2 q = i.uv - 0.5;
                c *= 1 - dot(q, q) * 0.55;
                c += (frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715)))) - 0.5) / 255;
                return float4(c, 1);
            }
            ENDCG
        }
    }
}
