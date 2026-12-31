#ifndef SWERTQ_RAYS
#define SWERTQ_RAYS
// Yazılımsal ışın izleme: sahnenin mesafe alanında (SDF) yürür. Lumen'in "global distance field" fikrinin mobil hâli.
#include "UnityCG.cginc"
#include "SwertQ.cginc"

sampler3D _Field;               // R8: (uzaklık + 1) / 4  metre
sampler3D _FieldColor;          // rgb: yüzey rengi, a: gece parıltısı
float3 _FieldMin, _FieldSize;
float4 _BoxPos[8], _BoxHalf[8], _BoxColor[8]; float _BoxCount;   // hareketli platformlar; pos.w: sin, half.w: cos
float4 _HeroCap;                // xyz ayak, w yarıçap
float3 _LSun, _LDir, _LSky, _LGround, _GroundAlbedo; float _Glow;
float4 _LLampPos[8], _LLampColor[8]; float _LLampCount;

struct Hit { float t; float3 n, alb; float glow; };

float field(float3 p)
{
    float3 u = (p - _FieldMin) / _FieldSize;
    float3 o = max(0, abs(u - 0.5) - 0.5) * _FieldSize;
    return tex3Dlod(_Field, float4(saturate(u), 0)).r * 4 - 1 + length(o);
}
float3 fieldNormal(float3 p)
{
    const float2 e = float2(0.28, -0.28);
    return normalize(e.xyy * field(p + e.xyy) + e.yyx * field(p + e.yyx) + e.yxy * field(p + e.yxy) + e.xxx * field(p + e.xxx) + 1e-5);
}

float rayBox(float3 ro, float3 rd, float4 pos, float4 h, out float3 n)
{
    float3 o = ro - pos.xyz; float s = pos.w, c = h.w;
    float3 lo = float3(c * o.x - s * o.z, o.y, s * o.x + c * o.z), ld = float3(c * rd.x - s * rd.z, rd.y, s * rd.x + c * rd.z);
    ld = abs(ld) < 1e-4 ? 1e-4 : ld;
    float3 m = 1 / ld, a = m * lo, k = abs(m) * h.xyz, t1 = -a - k, t2 = -a + k;
    float tn = max(max(t1.x, t1.y), t1.z), tf = min(min(t2.x, t2.y), t2.z);
    float3 ln = -sign(ld) * step(t1.yzx, t1.xyz) * step(t1.zxy, t1.xyz);
    n = float3(c * ln.x + s * ln.z, ln.y, -s * ln.x + c * ln.z);
    return tn > tf || tn < 0.02 ? 1e9 : tn;
}
float rayHero(float3 ro, float3 rd)
{
    // dik kapsül
    float3 pa = _HeroCap.xyz + float3(0, 0.30, 0); float h = 1.2, r = _HeroCap.w; float3 oa = ro - pa;
    float a = 1 - rd.y * rd.y, b = dot(rd, oa) - rd.y * oa.y, c = dot(oa, oa) - oa.y * oa.y - r * r, d = b * b - a * c;
    if (d < 0 || a < 1e-4) return 1e9;
    float t = (-b - sqrt(d)) / a, y = oa.y + t * rd.y;
    if (y > 0 && y < h) return t > 0.02 ? t : 1e9;
    float3 oc = oa - float3(0, y <= 0 ? 0 : h, 0); b = dot(rd, oc); c = dot(oc, oc) - r * r; d = b * b - c;
    return d > 0 && -b - sqrt(d) > 0.02 ? -b - sqrt(d) : 1e9;
}

bool trace(float3 ro, float3 rd, float tmax, out Hit h)
{
    h.t = tmax; h.n = float3(0, 1, 0); h.alb = _GroundAlbedo; h.glow = 0; bool found = false;
    if (rd.y < -1e-3) { float tg = -ro.y / rd.y; if (tg > 0 && tg < h.t) { h.t = tg; found = true; } }
    [loop] for (int i = 0; i < (int)_BoxCount; i++) { float3 n; float t = rayBox(ro, rd, _BoxPos[i], _BoxHalf[i], n); if (t < h.t) { h.t = t; h.n = n; h.alb = _BoxColor[i].rgb; h.glow = _BoxColor[i].a; found = true; } }
    float th = rayHero(ro, rd);
    if (th < h.t) { h.t = th; float3 q = ro + rd * th - _HeroCap.xyz; h.n = normalize(float3(q.x, 0, q.z) + 1e-4); h.alb = 0.045; h.glow = 0; found = true; }
    float t = 0; float top = _FieldMin.y + _FieldSize.y;
    [loop] for (int k = 0; k < 44; k++)
    {
        float3 p = ro + rd * t; if (t >= h.t || (p.y > top && rd.y > 0)) break;
        float d = field(p);
        if (d < 0.05 + t * 0.003)
        {
            h.t = t; h.n = fieldNormal(p); float4 c = tex3Dlod(_FieldColor, float4((p - h.n * 0.12 - _FieldMin) / _FieldSize, 0)); h.alb = c.rgb * c.rgb; h.glow = c.a; found = true; break;
        }
        t += max(d * 0.95, 0.10);
    }
    return found;
}

// Güneşe giden yol açık mı? k: yarı gölge genişliği
float visible(float3 ro, float3 rd, float tmax)
{
    if (rayHero(ro, rd) < 1e8) return 0;
    [loop] for (int i = 0; i < (int)_BoxCount; i++) { float3 n; if (rayBox(ro, rd, _BoxPos[i], _BoxHalf[i], n) < tmax) return 0; }
    float t = 0.12, res = 1, top = _FieldMin.y + _FieldSize.y;
    [loop] for (int k = 0; k < 22; k++)
    {
        float3 p = ro + rd * t; if (t > tmax || p.y > top) break;
        float d = field(p); res = min(res, 0.35 + 9 * d / t); if (d < 0.03) return 0;
        t += max(d, 0.14);
    }
    return saturate(res);
}

float3 skyLight(float3 n) { return lerp(_LGround, _LSky, n.y * 0.5 + 0.5); }
float3 lampLight(float3 p, float3 n)
{
    float3 c = 0;
    [loop] for (int i = 0; i < (int)_LLampCount; i++) { float3 v = _LLampPos[i].xyz - p; float d2 = dot(v, v), r = _LLampPos[i].w; float f = saturate(1 - d2 / (r * r)); c += _LLampColor[i].rgb * saturate(dot(n, v) / sqrt(d2 + 1e-3)) * f * f / (1 + d2 * 0.35); }
    return c;
}
// Işının çarptığı yüzeyin parlaklığı
float3 shade(float3 p, Hit h, float ambient)
{
    float nl = dot(h.n, _LDir); float3 e = skyLight(h.n) * ambient + lampLight(p, h.n);
    if (nl > 0) e += _LSun * nl * visible(p + h.n * 0.32, _LDir, 34) * cloudShadow(p, _LDir);
    return h.alb * e + h.alb * h.glow * _Glow * 1.6;
}
float3 cosDir(float3 n, float2 x)
{
    float a = x.x * 6.2831853, z = x.y * 2 - 1, r = sqrt(saturate(1 - z * z));
    return normalize(n * 1.0001 + float3(r * cos(a), r * sin(a), z));
}
#endif
