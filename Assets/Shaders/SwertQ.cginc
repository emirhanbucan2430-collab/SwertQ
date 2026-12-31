#ifndef SWERTQ_INCLUDED
#define SWERTQ_INCLUDED
// Bulut şekli, atmosfer ve gökyüzü haritası: gökyüzü, zemin gölgesi ve yansıma aynı formülü kullanır.
#define CLOUD_BASE 1000.0
#define CLOUD_TOP 2700.0

sampler3D _Noise;
float4 _CloudWind;              // xz: anlık kayma (m), w: örtü
sampler2D _SkyA, _SkyB;         // rgb: atmosfer + bulut, a: geçirgenlik
float4 _SkyShiftA, _SkyShiftB;  // xz: harita çizildiğinden beri kayma
float _SkyBlend, _CloudEvolve;

float cloudCover(float2 xz, float cover, out float tall)
{
    float w1 = tex3Dlod(_Noise, float4(xz.x / 15000.0, 0.13, xz.y / 15000.0, 0)).r;
    float w2 = tex3Dlod(_Noise, float4(xz.x / 8200.0, 0.61, xz.y / 8200.0, 0)).r;
    tall = lerp(0.38, 1.0, smoothstep(0.35, 0.85, w2));
    return saturate(cover + (w1 - 0.5) * 0.85 + (w2 - 0.5) * 0.35);
}

float cloudShape(float3 q, float cover, float tall)
{
    float h = (q.y - CLOUD_BASE) / (CLOUD_TOP - CLOUD_BASE);
    if (h <= 0 || h >= 1) return 0;
    // _CloudEvolve: bulutlar yalnızca kaymaz, kabarıp dağılır
    float s = tex3Dlod(_Noise, float4(q / 4200.0 + float3(0, _CloudEvolve * 0.35, 0), 0)).r * 0.72 + tex3Dlod(_Noise, float4(q / 1500.0 + 0.37 + float3(0, _CloudEvolve, 0), 0)).r * 0.28;
    float profile = smoothstep(0.0, 0.07, h) * smoothstep(tall, tall * 0.35, h);
    return saturate((s * profile - (1 - cover)) / max(cover, 0.05));
}

// Yüzeye düşen bulut gölgesi
float cloudShadow(float3 w, float3 L)
{
    float3 q = w + L * ((CLOUD_BASE + 330 - w.y) / max(L.y, 0.12));
    q.xz += _CloudWind.xz;
    float tall; float c = cloudCover(q.xz, _CloudWind.w, tall);
    return lerp(1, 0.34, smoothstep(0.02, 0.4, cloudShape(q, c, 1)));
}

// Zeminin ıslaklığı: hem yüzey shader'ı hem ekran yansıması aynı maskeyi kullanır
float groundWet(float3 w, out float mac, out float mac2)
{
    mac = tex3Dlod(_Noise, float4(w / 19.0, 0)).r;
    mac2 = tex3Dlod(_Noise, float4(w / 6.3 + 0.3, 0)).r;
    return smoothstep(0.50, 0.76, mac * 0.72 + mac2 * 0.28);
}

float2 skyUV(float3 d) { return d.xz / (1 + max(d.y, 0)) / 1.02 * 0.5 + 0.5; }
float3 drift(float3 d, float2 shift)
{
    float3 p = d * (1700.0 / max(d.y, 0.05));
    p.xz += shift * smoothstep(0.03, 0.2, d.y);
    return normalize(p);
}
float4 skyMap(float3 d, float lod)
{
    d.y = max(d.y, 0.004); d = normalize(d);
    float4 a = tex2Dlod(_SkyA, float4(skyUV(drift(d, _SkyShiftA.xz)), 0, lod));
    float4 b = tex2Dlod(_SkyB, float4(skyUV(drift(d, _SkyShiftB.xz)), 0, lod));
    return lerp(a, b, _SkyBlend);
}
#endif
