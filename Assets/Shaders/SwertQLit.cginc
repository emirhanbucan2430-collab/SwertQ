#ifndef SWERTQ_LIT_INCLUDED
#define SWERTQ_LIT_INCLUDED
#include "UnityPBSLighting.cginc"
#include "SwertQ.cginc"

// Lumen.cs sonuçları: ışın izlemeli ortam ışığı ve yansıma
sampler2D _GITex, _ReflTex; float4 _GITex_Size; float _LumenOn;

float2 screenUV(float3 w, out float z)
{
    float4 c = mul(UNITY_MATRIX_VP, float4(w, 1)), s = ComputeScreenPos(c); z = c.w; return s.xy / s.w;
}
// Yarım çözünürlükten derinliğe göre büyüt: kenarda ışık taşmaz
half3 tracedLight(float2 uv, float z)
{
    float2 p = uv * _GITex_Size.xy - 0.5, f = frac(p), b = (floor(p) + 0.5) * _GITex_Size.zw; half3 sum = 0; float ws = 1e-5;
    [unroll] for (int y = 0; y < 2; y++) [unroll] for (int x = 0; x < 2; x++)
    {
        half4 g = tex2Dlod(_GITex, float4(b + float2(x, y) * _GITex_Size.zw, 0, 0));
        float w = (x ? f.x : 1 - f.x) * (y ? f.y : 1 - f.y) + 0.02; w /= 0.02 + abs(g.a - z) / z; sum += g.rgb * w; ws += w;
    }
    return sum / ws;
}

struct SurfaceOutputSwertQ
{
    fixed3 Albedo; float3 Normal; half3 Emission; half Metallic; half Smoothness; half Occlusion; fixed Alpha;
    half Sun;        // yüzeyin kendi gölgesi x bulut gölgesi
    float3 WorldPos;
};

SurfaceOutputStandard toStandard(SurfaceOutputSwertQ s)
{
    SurfaceOutputStandard o;
    o.Albedo = s.Albedo; o.Normal = s.Normal; o.Emission = s.Emission; o.Metallic = s.Metallic;
    o.Smoothness = s.Smoothness; o.Occlusion = s.Occlusion; o.Alpha = s.Alpha;
    return o;
}

half4 LightingSwertQ(SurfaceOutputSwertQ s, float3 viewDir, UnityGI gi)
{
    gi.light.color *= s.Sun;
    return LightingStandard(toStandard(s), viewDir, gi);
}

void LightingSwertQ_GI(SurfaceOutputSwertQ s, UnityGIInput data, inout UnityGI gi)
{
    LightingStandard_GI(toStandard(s), data, gi);
    #ifdef UNITY_PASS_FORWARDBASE
    // Gökyüzünü (bulutlarıyla) yansıt; pürüzlü yüzeyde bulanık mip
    float3 r = reflect(-data.worldViewDir, s.Normal);
    float rough = 1 - s.Smoothness;
    half3 sky = skyMap(r, rough * (1.7 - 0.7 * rough) * 7.0).rgb;
    sky = lerp(unity_AmbientGround.rgb, sky, smoothstep(-0.25, 0.12, r.y));
    if (_LumenOn > 0.01)
    {
        float z; float2 uv = screenUV(s.WorldPos, z);
        half3 light = tracedLight(uv, z);
        gi.indirect.diffuse = light * _LumenOn * lerp(0.35, 1, s.Occlusion);
        // Parlak yüzey ışın izlemeli yansımayı, mat yüzey çevresindeki gerçek ışığı yansıtır
        half4 rf = tex2Dlod(_ReflTex, float4(uv + s.Normal.xz * 0.025, 0, 0));
        float occl = saturate(dot(light, 0.33) / max(1e-3, dot(unity_AmbientSky.rgb, 0.33)));
        sky = lerp(sky * lerp(1, occl, rough), rf.rgb, rf.a * saturate(s.Smoothness * 2 - 0.25));
    }
    gi.indirect.specular = sky * s.Occlusion;
    #endif
}
#endif
