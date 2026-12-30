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
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _CloudA, _CloudB;
            float _CloudBlend, _Night;
            float3 _SkyZenith, _SkyHorizon, _SunDir, _SunDisc, _GlowColor;

            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            float hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }

            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float up = saturate(d.y);
                float3 col = lerp(_SkyHorizon, _SkyZenith, 1 - pow(1 - up, 3.2));
                float c = saturate(dot(d, _SunDir));
                col += _GlowColor * (pow(c, 6) * 0.35 + pow(c, 48) * 0.6);

                float3 cell = floor(d * 190);
                float star = step(0.9975, hash(cell)) * saturate(1 - length(frac(d * 190) - 0.5) * 2.4);
                col += star * _Night * 1.6 * smoothstep(0.02, 0.3, d.y);
                float3 disc = _SunDisc * smoothstep(0.99935, 0.99965, c);

                float2 uv = d.xz / (1 + max(d.y, 0)) / 1.02 * 0.5 + 0.5;
                float4 cl = lerp(tex2Dlod(_CloudA, float4(uv, 0, 0)), tex2Dlod(_CloudB, float4(uv, 0, 0)), _CloudBlend);
                float on = step(0.0, d.y);
                cl = lerp(float4(0, 0, 0, 1), cl, on);
                col = (col + disc) * cl.a + cl.rgb;
                col = lerp(col, _SkyHorizon, smoothstep(0.07, -0.02, d.y));
                return float4(col, 1);
            }
            ENDCG
        }
    }
}
