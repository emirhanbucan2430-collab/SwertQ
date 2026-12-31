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
        #pragma surface surf SwertQ fullforwardshadows nofog nolightmap nodynlightmap nodirlightmap nometa
        #pragma target 3.5
        #include "SwertQLit.cginc"
        sampler2D _MainTex, _BumpMap, _MetallicGlossMap;
        float3 _RimColor;
        struct Input { float2 uv_MainTex; float3 viewDir; float3 worldPos; float3 worldNormal; INTERNAL_DATA };
        void surf(Input IN, inout SurfaceOutputSwertQ o)
        {
            fixed3 c = tex2D(_MainTex, IN.uv_MainTex).rgb;
            fixed4 mg = tex2D(_MetallicGlossMap, IN.uv_MainTex);
            float dist = distance(IN.worldPos, _WorldSpaceCameraPos);
            o.Albedo = c * 1.55 + 0.022;
            // Uzakta normal zayıflar: kumaşta kum gibi titreme olmaz
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), lerp(1.1, 0.35, saturate((dist - 2.5) / 6)));
            o.Metallic = mg.r;
            o.Smoothness = mg.a * lerp(0.68, 0.42, saturate((dist - 2) / 6));
            float3 G = WorldNormalVector(IN, float3(0, 0, 1));
            float rim = pow(1 - saturate(dot(normalize(IN.viewDir), float3(0, 0, 1))), 4);
            o.Emission = _RimColor * rim * saturate(G.y * 0.5 + 0.55);
            // Koyu saç ve kumaşta gökyüzü pırıltısını kıs
            o.Occlusion = lerp(0.62, 1, saturate(dot(c, 0.6)));
            o.Alpha = 1;
            o.Sun = cloudShadow(IN.worldPos, _WorldSpaceLightPos0.xyz);
            o.WorldPos = IN.worldPos;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
