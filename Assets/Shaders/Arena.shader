// Harita yüzeyleri: parallax derinlik, derz içine düşen gölge, aşınmış kenar, ıslaklık, gökyüzü yansıması.
Shader "SwertQ/Arena"
{
    Properties
    {
        _Color ("Renk", Color) = (1,1,1,1)
        _MainTex ("Ton (R) AO (G) Boya (B) Yükseklik (A)", 2D) = "gray" {}
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _Depth ("Derinlik (m)", Float) = 0.05
        _Neon ("Gece parıltısı", Float) = 0
        _Wet ("Islaklık", Range(0,1)) = 0
        _Moss ("Yosun", Range(0,1)) = 0
        _Bare ("Boyasız renk", Color) = (0.62,0.6,0.57,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf SwertQ fullforwardshadows vertex:vert nofog nolightmap nodynlightmap nodirlightmap nometa
        #pragma target 3.5
        #include "SwertQLit.cginc"
        sampler2D _MainTex, _BumpMap;
        fixed4 _Color, _Bare; float _Neon, _Glow, _Depth, _Wet, _Moss, _ParallaxSteps;
        struct Input { float2 uv_MainTex; float4 edge; float3 viewDir; float3 worldPos; float3 worldNormal; INTERNAL_DATA };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.edge = v.texcoord1;        // xy: yüzdeki konum (m), zw: yarı boyut
        }

        void surf(Input IN, inout SurfaceOutputSwertQ o)
        {
            float2 uv = IN.uv_MainTex;
            // Doku seviyesi elle: parallax kenarlarında titreme ve noktalanma olmaz
            float2 dx = ddx(uv) * 1024, dy = ddy(uv) * 1024;
            float la = dot(dx, dx), lb = dot(dy, dy);
            float lod = max(0, 0.5 * log2(max(1e-6, lerp(min(la, lb), max(la, lb), 0.45))) + 0.35);
            float3 V = normalize(IN.viewDir);
            float dist = distance(IN.worldPos, _WorldSpaceCameraPos);
            float near = saturate((17 - dist) / 7);
            float scale = _Depth * 0.5 * near;            // 1 uv = 2 m
            float2 span = V.xy / max(V.z, 0.22) * scale;
            float h = 1;

            if (near > 0.01)
            {
                int n = (int)clamp(lerp(_ParallaxSteps * 1.2, _ParallaxSteps * 0.6, V.z), 5, 24);
                float st = 1.0 / n, layer = 1, ph = 1;
                float2 p = uv;
                h = tex2Dlod(_MainTex, float4(p, 0, lod)).a;
                [loop] for (int i = 0; i < 24; i++)
                {
                    if (i >= n || h >= layer) break;
                    ph = h; layer -= st; p -= span * st;
                    h = tex2Dlod(_MainTex, float4(p, 0, lod)).a;
                }
                // Kesişimi ikili aramayla keskinleştir
                float2 pa = p + span * st, pb = p; float la1 = layer + st, lb1 = layer;
                [unroll] for (int r = 0; r < 4; r++)
                {
                    float2 pm = (pa + pb) * 0.5; float lm = (la1 + lb1) * 0.5;
                    if (tex2Dlod(_MainTex, float4(pm, 0, lod)).a >= lm) { pb = pm; lb1 = lm; } else { pa = pm; la1 = lm; }
                }
                p = pb;
                uv = p;
            }

            fixed4 m = tex2Dlod(_MainTex, float4(uv, 0, lod));
            float3 N = UnpackNormal(tex2Dlod(_BumpMap, float4(uv, 0, lod)));
            float3 T = WorldNormalVector(IN, float3(1, 0, 0)), B = WorldNormalVector(IN, float3(0, 1, 0)), G = WorldNormalVector(IN, float3(0, 0, 1));

            // Kenar pahı ve aşınma
            float2 e = IN.edge.zw - abs(IN.edge.xy);
            float2 bev = saturate(1 - e / 0.035) * step(0.01, IN.edge.zw);
            N.xy += sign(IN.edge.xy) * bev * bev * 0.9;
            float wear = saturate(1 - min(e.x, e.y) / (0.05 + 0.07 * m.r)) * step(0.45, m.a + 0.2 * m.r) * step(0.01, IN.edge.z);
            N = normalize(N);

            // Güneşe karşı yükseklik: derzler ve taşlar kendi gölgesini düşürür
            float sun = cloudShadow(IN.worldPos, _WorldSpaceLightPos0.xyz);
            #ifdef UNITY_PASS_FORWARDBASE
            if (near > 0.01)
            {
                float3 Lw = _WorldSpaceLightPos0.xyz;
                float3 L = float3(dot(Lw, T), dot(Lw, B), dot(Lw, G));
                if (L.z > 0.02)
                {
                    float2 ls = L.xy / max(L.z, 0.22) * scale;
                    float soft = lod + 1.3;      // gölge için yumuşak yükseklik
                    float occ = 0, h0 = tex2Dlod(_MainTex, float4(uv, 0, soft)).a;
                    [unroll] for (int k = 1; k <= 6; k++) { float f = k / 6.0 * (1 - h0); occ = max(occ, (tex2Dlod(_MainTex, float4(uv + ls * f, 0, soft)).a - h0 - f - 0.05) * (1.2 - k / 9.0)); }
                    sun *= 1 - smoothstep(0, 0.42, occ) * 0.88 * near;
                }
            }
            #endif

            // Büyük ölçekli ton farkı: tekrar belli olmasın
            float mac, mac2, wetness = groundWet(IN.worldPos, mac, mac2);
            float paint = m.b * (1 - wear * 0.85);
            float3 base = lerp(_Bare.rgb, _Color.rgb, lerp(1, paint, step(0.001, _Neon - 0.5)));
            float3 alb = base * m.r * 1.5 * lerp(0.74, 1.16, mac) * lerp(0.9, 1.08, mac2);
            alb = lerp(alb, alb * 1.35 + 0.03, wear * 0.6);
            float gloss = lerp(0.16, 0.44, saturate(m.r * 0.8 + paint * 0.35 - 0.2)) * lerp(0.8, 1.15, mac2);

            // Su birikintisi: alçak yerlerde, yalnızca yukarı bakan yüzeyde
            float wet = _Wet * wetness * saturate(G.y * 4 - 3);
            float low = tex2Dlod(_MainTex, float4(uv, 0, max(lod, 4.5))).a;
            float pool = smoothstep(0.35, 0.75, wet + 0.55 * (0.72 - low));
            // Yosun: derzlerde ve taşların üst yüzünde
            float mossN = tex3Dlod(_Noise, float4(IN.worldPos / 2.1 + 0.6, 0)).r;
            float moss = _Moss * smoothstep(0.42, 0.72, (1 - mac) * 0.55 + mossN * 0.3 + (1 - m.a) * 0.38 + G.y * 0.12 - 0.1) * saturate(G.y * 0.8 + 0.45);
            alb = lerp(alb, float3(0.095, 0.125, 0.035) * (0.45 + 1.1 * mossN) * (0.7 + 0.6 * m.r), moss * 0.92);
            gloss = lerp(gloss, 0.12, moss);
            alb *= 1 - 0.5 * wet;
            gloss = lerp(gloss, 0.72, wet * 0.8); gloss = lerp(gloss, 0.965, pool);
            N = normalize(lerp(N, float3(0, 0, 1), saturate(wet * 0.6 + pool)));

            o.Albedo = alb;
            o.Normal = N;
            o.Smoothness = gloss;
            o.Metallic = 0;
            o.Occlusion = lerp(m.g, 1, pool);
            o.Emission = _Color.rgb * smoothstep(0.34, 0.1, m.a) * saturate(_Neon) * _Glow;
            o.Alpha = 1;
            o.Sun = sun;
            o.WorldPos = IN.worldPos;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
