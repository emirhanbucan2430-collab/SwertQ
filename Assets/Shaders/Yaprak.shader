// Yaprak ve çimen: rüzgar, arkadan vuran ışığı geçirme
Shader "SwertQ/Yaprak"
{
    Properties
    {
        _MainTex ("Yaprak", 2D) = "white" {}
        _Color ("Renk", Color) = (1,1,1,1)
        _Tip ("Uç rengi", Color) = (1,1,1,1)
        _Cutoff ("Kesme", Range(0,1)) = 0.4
        _Wind ("Rüzgar", Float) = 0.12
        _Grass ("Çimen", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Leaf vertex:vert addshadow alphatest:_Cutoff nofog nolightmap nodynlightmap nodirlightmap nometa
        #pragma target 3.5
        #include "SwertQLit.cginc"
        sampler2D _MainTex; fixed4 _Color, _Tip; float _Wind, _Grass;
        struct Input { float2 uv_MainTex; float4 color : COLOR; float3 worldPos; };

        half4 LightingLeaf(SurfaceOutputSwertQ s, float3 V, UnityGI gi)
        {
            gi.light.color *= s.Sun;
            half4 c = LightingStandard(toStandard(s), V, gi);
            // Işık yaprağın içinden geçer
            float back = pow(saturate(dot(V, -normalize(gi.light.dir + s.Normal * 0.35))), 3) + 0.16 * saturate(-dot(s.Normal, gi.light.dir));
            c.rgb += s.Albedo * float3(1.25, 1.35, 0.55) * gi.light.color * back * 1.5;
            return c;
        }
        void LightingLeaf_GI(SurfaceOutputSwertQ s, UnityGIInput data, inout UnityGI gi) { LightingStandard_GI(toStandard(s), data, gi); gi.indirect.specular = 0;
            #ifdef UNITY_PASS_FORWARDBASE
            if (_LumenOn > 0.01) { float z; float2 uv = screenUV(s.WorldPos, z); gi.indirect.diffuse = lerp(gi.indirect.diffuse, tracedLight(uv, z) * _LumenOn, 0.75) * s.Occlusion; }
            #endif
        }

        void vert(inout appdata_full v)
        {
            float3 w = mul(unity_ObjectToWorld, v.vertex).xyz;
            float t = _Time.y, p = v.color.g * 6.28;
            float gust = 0.55 + 0.45 * sin(t * 0.7 + w.x * 0.11 + w.z * 0.07);
            float3 o = float3(sin(t * 1.9 + w.x * 0.5 + p), 0.35 * sin(t * 2.7 + p * 2), cos(t * 1.6 + w.z * 0.5 + p)) * gust;
            float k = _Wind * (_Grass > 0.5 ? v.color.r * v.color.r : 1);
            v.vertex.xyz += mul((float3x3)unity_WorldToObject, o * k);
        }

        void surf(Input IN, inout SurfaceOutputSwertQ o)
        {
            fixed4 t = tex2D(_MainTex, IN.uv_MainTex);
            fixed3 c = lerp(_Color.rgb, _Tip.rgb, _Grass > 0.5 ? IN.color.r : IN.color.g);
            o.Albedo = (_Grass > 0.5 ? 1 : t.rgb) * c * (0.75 + 0.5 * IN.color.g);
            o.Alpha = _Grass > 0.5 ? 1 : t.a;
            o.Smoothness = 0.22; o.Metallic = 0;
            o.Occlusion = _Grass > 0.5 ? lerp(0.35, 1, IN.color.r) : 0.85;
            o.Emission = 0;
            o.Sun = cloudShadow(IN.worldPos, _WorldSpaceLightPos0.xyz);
            o.WorldPos = IN.worldPos;
        }
        ENDCG
    }
    FallBack "Transparent/Cutout/Diffuse"
}
