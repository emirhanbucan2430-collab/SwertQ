// Haritanın tüm yüzeyleri: beton dokusu, ızgara çizgileri, gece parlayan kenar.
Shader "SwertQ/Arena"
{
    Properties
    {
        _Color ("Renk", Color) = (1,1,1,1)
        _MainTex ("Izgara", 2D) = "white" {}
        _Detail ("Beton", 2D) = "gray" {}
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _Neon ("Gece parıltısı", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows nofog nolightmap nodynlightmap nodirlightmap nometa
        #pragma target 3.0
        sampler2D _MainTex, _Detail, _BumpMap;
        fixed4 _Color; float _Neon, _Glow;
        struct Input { float2 uv_MainTex; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.uv_MainTex;
            fixed3 grid = tex2D(_MainTex, uv).rgb;
            fixed det = tex2D(_Detail, uv * 0.73).r;
            fixed mac = tex2D(_Detail, uv * 0.057 + 0.31).r;
            float lineMask = saturate((grid.r - 0.93) * 18);
            o.Albedo = _Color.rgb * grid * (0.62 + 0.5 * det) * (0.72 + 0.55 * mac);
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, uv * 0.73), 0.8);
            o.Smoothness = lerp(0.12, 0.42, det * mac * 1.6);
            o.Metallic = 0;
            o.Emission = _Color.rgb * lineMask * _Neon * _Glow;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
