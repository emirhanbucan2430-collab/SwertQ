#ifndef SWERTQ_LIT_INCLUDED
#define SWERTQ_LIT_INCLUDED
#include "UnityPBSLighting.cginc"
#include "SwertQ.cginc"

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
    gi.indirect.specular = sky * s.Occlusion;
    #endif
}
#endif
