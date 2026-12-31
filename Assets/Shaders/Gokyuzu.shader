Shader "SwertQ/Gokyuzu"
{
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "SwertQ.cginc"

            float _Night;
            float3 _DiscDir, _DiscColor, _HazeColor, _RidgeColor;

            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.dir = v.vertex.xyz; return o; }

            float hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float ridge(float2 a, float k, float s)
            {
                float n = tex3Dlod(_Noise, float4(a.x * k + s, 0.5, a.y * k - s, 0)).r;
                float m = tex3Dlod(_Noise, float4(a.x * k * 3.1 + s, 0.2, a.y * k * 3.1, 0)).r;
                float f = tex3Dlod(_Noise, float4(a.x * k * 9, 0.8, a.y * k * 9 + s, 0)).g;
                return n * 0.62 + m * 0.27 + f * 0.11;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float4 m = skyMap(d, 0);
                float3 col = m.rgb;
                float c = dot(d, _DiscDir);

                float3 cell = floor(d * 210);
                float h = hash(cell);
                float star = step(0.9972, h) * saturate(1 - length(frac(d * 210) - 0.5) * 2.5) * (0.4 + 0.6 * frac(h * 971));
                col += star * _Night * 1.5 * m.a * smoothstep(0.03, 0.3, d.y);
                col += _DiscColor * smoothstep(0.99955, 0.99975, c) * m.a * m.a;

                // Ufukta iki sıra dağ: uzaklık hissi
                float2 az = normalize(d.xz);
                float e1 = 0.055 + 0.14 * ridge(az, 0.35, 0.3), e2 = 0.02 + 0.115 * ridge(az, 0.55, 0.8);
                float w = fwidth(d.y) * 1.2 + 1e-4;
                float3 r1 = lerp(_RidgeColor, _HazeColor, 0.78 - d.y * 1.2), r2 = lerp(_RidgeColor, _HazeColor, 0.55 - d.y * 1.6);
                col = lerp(col, r1, smoothstep(w, -w, d.y - e1) );
                col = lerp(col, r2, smoothstep(w, -w, d.y - e2));
                col = lerp(col, _HazeColor, smoothstep(0.045, -0.01, d.y));
                return float4(col, 1);
            }
            ENDCG
        }
    }
}
