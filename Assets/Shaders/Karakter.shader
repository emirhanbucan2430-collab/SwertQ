Shader "SwertQ/Karakter"
{
    Properties
    {
        _MainTex ("Renk", 2D) = "white" {}
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _MetallicGlossMap ("Metal (R) Parlaklık (A)", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows nofog nolightmap nodynlightmap nodirlightmap nometa
        #pragma target 3.0
        sampler2D _MainTex, _BumpMap, _MetallicGlossMap;
        float3 _RimColor;
        struct Input { float2 uv_MainTex; float3 viewDir; float3 worldNormal; INTERNAL_DATA };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed3 c = tex2D(_MainTex, IN.uv_MainTex).rgb;
            fixed4 mg = tex2D(_MetallicGlossMap, IN.uv_MainTex);
            // Siyah kumaş tamamen ezilmesin
            o.Albedo = c * 1.12 + 0.012;
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), 1.15);
            o.Metallic = mg.r;
            o.Smoothness = mg.a * 0.85;
            float rim = pow(1 - saturate(dot(normalize(IN.viewDir), o.Normal)), 3.5);
            float up = saturate(WorldNormalVector(IN, o.Normal).y * 0.5 + 0.6);
            o.Emission = _RimColor * rim * up;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
