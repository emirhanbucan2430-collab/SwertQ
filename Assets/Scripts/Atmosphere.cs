using UnityEngine;

/// Fiziksel atmosfer ve gün döngüsü. Güneş rengi, gökyüzü, ortam ışığı, sis ve zeminden seken ışık
/// aynı saçılım hesabından çıkar; bu yüzden günün her saatinde birbirine uyar.
[DefaultExecutionOrder(-100)]
public class Atmosphere : MonoBehaviour
{
    public Light sun;
    public Texture3D noise;
    public Shader cloudShader;
    public Material sky;
    public Light[] lamps;
    public Transform hero;
    [HideInInspector] public bool lampShadows = true;
    [Range(0f, 1f)] public float time = 0.345f;  // 0 gece yarısı, 0.25 doğuş, 0.5 öğle, 0.75 batış
    public float dayLength = 300f;               // bir gün kaç saniye
    [Range(0f, 1f)] public float coverage = 0.50f;
    public float wind = 20f;
    public int mapSize = 1024;
    public bool freeze;                          // test için: saat ve bulutlar durur

    const float SkyPower = 16f, SunLight = 3.0f;
    const int TilesX = 8, TilesY = 16;           // kare başına bir karo

    public Vector3 SunDirection { get; private set; }
    public Vector3 LightDirection { get; private set; }
    public float LightPower { get; private set; }
    public Color FogColor { get; private set; }
    public Color FogSun { get; private set; }
    public Color VolumeColor { get; private set; }
    public float Night { get; private set; }

    readonly RenderTexture[] maps = new RenderTexture[3];
    readonly float[] mapTravel = new float[3];
    Material cloud;
    int tile, writing = 2;
    float blend, travelled = 5200f;
    Vector3 lightColor, ambientTop, ambientLow, nightSky;
    float sunPower, moonPower, evolve;

    /// Hava değişir: bulut örtüsü birkaç dakikada açılıp kapanır.
    float Cover { get { return coverage + 0.10f * Mathf.Sin(evolve * 9f) + 0.05f * Mathf.Sin(evolve * 23f + 1f); } }

    void OnEnable()
    {
        cloud = new Material(cloudShader);
        RenderTextureFormat f = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
        for (int i = 0; i < 3; i++)
        {
            maps[i] = new RenderTexture(mapSize, mapSize, 0, f, RenderTextureReadWrite.Linear);
            maps[i].useMipMap = true;            // pürüzlü yüzeylerde bulanık yansıma için
            maps[i].autoGenerateMips = false;
            maps[i].filterMode = FilterMode.Trilinear;
            maps[i].wrapMode = TextureWrapMode.Clamp;
            maps[i].Create();
        }
        Shader.SetGlobalTexture("_Noise", noise);
        Refresh();
    }

    void OnDisable()
    {
        for (int i = 0; i < 3; i++) if (maps[i] != null) maps[i].Release();
        Destroy(cloud);
    }

    public void SetTime(float t)
    {
        time = Mathf.Repeat(t, 1f);
        Refresh();
    }

    void Refresh()
    {
        UpdateLight();
        BeginMap(0);
        for (int i = 0; i < TilesX * TilesY; i++) DrawTile(maps[0], i);
        maps[0].GenerateMips();
        for (int m = 1; m < 3; m++)
        {
            Graphics.Blit(maps[0], maps[m]);
            maps[m].GenerateMips();
            mapTravel[m] = mapTravel[0];
        }
        writing = 2;
        tile = 0;
        blend = 0f;
        Bind();
    }

    void Update()
    {
        if (freeze) { UpdateLight(); Bind(); return; }
        time = Mathf.Repeat(time + Time.deltaTime / Mathf.Max(10f, dayLength), 1f);
        travelled += wind * Time.deltaTime;
        evolve += Time.deltaTime * 0.0045f;
        UpdateLight();
        if (tile == 0) BeginMap(writing);
        DrawTile(maps[writing], tile);
        tile++;
        blend = tile / (float)(TilesX * TilesY);
        if (tile == TilesX * TilesY)
        {
            maps[writing].GenerateMips();
            tile = 0;
            writing = (writing + 1) % 3;
            blend = 0f;
        }
        Bind();
    }

    static Vector4 WindAt(float d) { return new Vector4(d, 0f, d * 0.45f, 0f); }

    void Bind()
    {
        int a = (writing + 1) % 3, b = (writing + 2) % 3;
        Shader.SetGlobalTexture("_SkyA", maps[a]);
        Shader.SetGlobalTexture("_SkyB", maps[b]);
        // Harita çizildiğinden beri bulutların aldığı yol: bulutlar takılmadan kayar
        Shader.SetGlobalVector("_SkyShiftA", WindAt(travelled - mapTravel[a]));
        Shader.SetGlobalVector("_SkyShiftB", WindAt(travelled - mapTravel[b]));
        Shader.SetGlobalFloat("_SkyBlend", blend);
        Vector4 w = WindAt(travelled);
        w.w = Cover;
        Shader.SetGlobalVector("_CloudWind", w);
        Shader.SetGlobalFloat("_CloudEvolve", evolve);
    }

    void BeginMap(int index)
    {
        mapTravel[index] = travelled;
        Vector4 w = WindAt(travelled);
        w.w = Cover;
        cloud.SetVector("_Wind", w);
        cloud.SetFloat("_CloudEvolve", evolve);
        cloud.SetVector("_RealSun", SunDirection);
        cloud.SetVector("_LightDir", LightDirection);
        cloud.SetVector("_LightColor", lightColor);
        cloud.SetVector("_AmbTop", ambientTop);
        cloud.SetVector("_AmbLow", ambientLow);
        cloud.SetVector("_NightSky", nightSky);
        cloud.SetFloat("_SunPower", sunPower);
        cloud.SetFloat("_MoonPower", moonPower);
    }

    void DrawTile(RenderTexture target, int index)
    {
        float sx = 1f / TilesX, sy = 1f / TilesY;
        float x = index % TilesX * sx, y = index / TilesX * sy;
        RenderTexture old = RenderTexture.active;
        RenderTexture.active = target;
        GL.PushMatrix();
        GL.LoadOrtho();
        cloud.SetPass(0);
        GL.Begin(GL.QUADS);
        GL.TexCoord2(x, y); GL.Vertex3(x, y, 0.5f);
        GL.TexCoord2(x + sx, y); GL.Vertex3(x + sx, y, 0.5f);
        GL.TexCoord2(x + sx, y + sy); GL.Vertex3(x + sx, y + sy, 0.5f);
        GL.TexCoord2(x, y + sy); GL.Vertex3(x, y + sy, 0.5f);
        GL.End();
        GL.PopMatrix();
        RenderTexture.active = old;
    }

    // ---------------- BulutHaritasi.shader içindeki atmosferin aynısı ----------------
    const float RP = 6360e3f, RA = 6420e3f, BM = 5e-6f;
    static readonly Vector3 BR = new Vector3(5.8e-6f, 13.5e-6f, 33.1e-6f), BO = new Vector3(0.65e-6f, 1.9e-6f, 0.085e-6f);

    static Vector3 Exp(Vector3 v) { return new Vector3(Mathf.Exp(v.x), Mathf.Exp(v.y), Mathf.Exp(v.z)); }
    static float Exit(Vector3 p, Vector3 d) { float b = Vector3.Dot(p, d); return -b + Mathf.Sqrt(Mathf.Max(0f, b * b - (p.sqrMagnitude - RA * RA))); }

    static Vector3 SunTransmittance(Vector3 p, Vector3 s)
    {
        float b = Vector3.Dot(p, s), miss = Mathf.Sqrt(Mathf.Max(0f, p.sqrMagnitude - b * b));
        float shade = b > 0f ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RP - 14e3f, RP + 9e3f, miss));
        float L = Exit(p, s), dr = 0f, dm = 0f;
        for (int i = 0; i < 5; i++)
        {
            float a = (i + 0.5f) / 5f, h = Mathf.Max(0f, (p + s * (L * a * a)).magnitude - RP), w = L * (2 * i + 1) / 25f;
            dr += Mathf.Exp(-h / 8000f) * w;
            dm += Mathf.Exp(-h / 1200f) * w;
        }
        return Exp(-(BR * dr + BO * dr + Vector3.one * (BM * 1.1f * dm))) * shade;
    }

    static Vector3 Scatter(Vector3 d, Vector3 s)
    {
        Vector3 p0 = new Vector3(0f, RP + 120f, 0f), sum = Vector3.zero;
        float L = Mathf.Min(Exit(p0, d), 420e3f), c = Vector3.Dot(d, s), dr = 0f, dm = 0f;
        const float g = 0.76f;
        float pr = 0.0597f * (1f + c * c);
        float pm = 0.119f * (1f - g * g) * (1f + c * c) / ((2f + g * g) * Mathf.Pow(Mathf.Max(1e-4f, 1f + g * g - 2f * g * c), 1.5f));
        for (int i = 0; i < 12; i++)
        {
            float a = (i + 0.5f) / 12f, w = L * (2 * i + 1) / 144f;
            Vector3 p = p0 + d * (L * a * a);
            float h = Mathf.Max(0f, p.magnitude - RP), er = Mathf.Exp(-h / 8000f) * w, em = Mathf.Exp(-h / 1200f) * w;
            dr += er;
            dm += em;
            Vector3 t = Vector3.Scale(Exp(-(BR * dr + BO * dr + Vector3.one * (BM * 1.1f * dm))), SunTransmittance(p, s));
            sum += Vector3.Scale(t, BR * (er * (pr + 0.028f)) + Vector3.one * (BM * em * (pm + 0.02f)));
        }
        return sum;
    }

    static Color ToColor(Vector3 v) { return new Color(v.x, v.y, v.z, 1f); }
    static Vector3 At(float x, float y, float z) { return new Vector3(x, y, z).normalized; }

    void UpdateLight()
    {
        float a = (time - 0.25f) * Mathf.PI * 2f;
        Vector3 s = new Vector3(Mathf.Cos(a) * 0.86f, Mathf.Sin(a), 0.5f).normalized;
        SunDirection = s;
        float h = s.y;
        Night = Mathf.InverseLerp(0.03f, -0.17f, h);
        bool moon = h < -0.06f;
        Vector3 md = new Vector3(-s.x, Mathf.Max(0.35f, -s.y), s.z).normalized;
        LightDirection = moon ? md : new Vector3(s.x, Mathf.Max(0.085f, s.y), s.z).normalized;

        Vector3 ground = new Vector3(0f, RP + 120f, 0f);
        float moonUp = Mathf.InverseLerp(-0.06f, -0.22f, h);
        Vector3 direct = moon
            ? new Vector3(0.42f, 0.56f, 0.95f) * (0.34f * moonUp)
            : SunTransmittance(ground, At(s.x, Mathf.Max(h, 0.012f), s.z)) * (SunLight * Mathf.InverseLerp(-0.06f, 0.05f, h));
        float peak = Mathf.Max(direct.x, Mathf.Max(direct.y, direct.z));
        LightPower = Mathf.Clamp01(peak / 0.9f);
        sun.transform.rotation = Quaternion.LookRotation(-LightDirection);
        sun.color = peak > 1e-4f ? ToColor(direct / peak) : Color.black;
        sun.intensity = peak;

        sunPower = SkyPower;
        moonPower = moon ? 0.055f * moonUp : 0f;
        nightSky = new Vector3(0.0045f, 0.0075f, 0.0175f) * Mathf.Lerp(0.15f, 1f, Night);

        // Gökyüzünden ortam ışığı ve ufuk rengi
        Vector3 side = At(s.x, 0f, s.z), across = At(-s.z, 0f, s.x);
        Vector3 zenith = Sky(Vector3.up), mid = (Sky(At(side.x, 0.9f, side.z)) + Sky(At(-side.x, 0.9f, -side.z))) * 0.5f;
        Vector3 toSun = Sky(At(side.x, 0.07f, side.z)), away = Sky(At(-side.x, 0.07f, -side.z)), flank = Sky(At(across.x, 0.07f, across.z));
        Vector3 horizon = (away + flank * 2f) / 3f;
        Vector3 avg = zenith * 0.35f + mid * 0.4f + (horizon + toSun * 0.35f) * 0.2f;
        // Bulutlar ışığı dağıtıp beyazlatır
        avg = Vector3.Lerp(avg, direct * 0.17f + avg * 0.5f, 0.35f);
        avg += new Vector3(0.042f, 0.058f, 0.1f) * Night;
        // Güneş vuran zeminden seken sıcak ışık
        Vector3 bounce = Vector3.Scale(new Vector3(0.34f, 0.32f, 0.29f), direct * (Mathf.Max(0f, LightDirection.y) * 0.8f) + avg);

        RenderSettings.ambientSkyColor = ToColor(avg * 1.15f);
        RenderSettings.ambientEquatorColor = ToColor((avg * 0.55f + horizon * 0.25f + bounce * 0.4f) * 0.95f);
        RenderSettings.ambientGroundColor = ToColor(bounce);

        lightColor = direct;
        ambientTop = avg * 1.25f;
        ambientLow = horizon * 0.35f + bounce * 0.75f;

        FogColor = ToColor(horizon * 0.92f);
        FogSun = ToColor(Vector3.Max(Vector3.zero, toSun - horizon) * 0.8f);
        // Alçak güneşte huzmeler belirginleşir
        VolumeColor = ToColor(direct * (moon ? 0.9f : Mathf.Lerp(1.0f, 0.62f, Mathf.InverseLerp(0.1f, 0.6f, h))));

        Shader.SetGlobalFloat("_Glow", Mathf.Lerp(0.35f, 3.4f, Night));
        Shader.SetGlobalVector("_RimColor", (avg * 0.55f + direct * 0.1f) * Mathf.Lerp(1.3f, 2.4f, Night));
        Shader.SetGlobalFloat("_Exposure", Mathf.Lerp(0.66f, 1.4f, Night));
        sky.SetFloat("_Night", Night);
        sky.SetVector("_DiscDir", moon ? md : s);
        sky.SetVector("_DiscColor", moon ? new Vector3(1.5f, 1.7f, 2f) * moonUp : direct * 14f);
        sky.SetVector("_HazeColor", (Vector4)FogColor);
        sky.SetVector("_RidgeColor", avg * 0.22f + bounce * 0.12f);

        UpdateLamps();
    }

    /// Lambalar alev gibi titrer; oyuncuya en yakın olan gerçek gölge düşürür.
    void UpdateLamps()
    {
        if (lamps == null) return;
        bool on = Night > 0.02f;
        Light nearest = null;
        float best = 1e9f, second = 1e9f;
        for (int i = 0; i < lamps.Length; i++)
        {
            Light l = lamps[i];
            if (l == null) continue;
            if (l.enabled != on) l.enabled = on;
            if (!on) continue;
            float n = Mathf.PerlinNoise(Time.time * 3.1f, i * 7.7f);
            l.intensity = Night * 3.2f * (0.88f + 0.24f * n);
            float d = hero != null ? (l.transform.position - hero.position).magnitude : 1e9f;
            if (d < best) { second = best; best = d; nearest = l; } else if (d < second) second = d;
        }
        if (!on) return;
        for (int i = 0; i < lamps.Length; i++)
        {
            Light l = lamps[i];
            if (l == null) continue;
            bool shadow = l == nearest && best < l.range * 1.1f && lampShadows;
            // Sıra başka lambaya geçerken gölge yumuşakça söner
            if (shadow) l.shadowStrength = 0.9f * Mathf.Clamp01((second - best) / 1.5f) * Mathf.Clamp01((l.range * 1.1f - best) / 2f);
            LightShadows mode = shadow ? LightShadows.Soft : LightShadows.None;
            if (l.shadows != mode) l.shadows = mode;
        }
    }

    Vector3 Sky(Vector3 d)
    {
        Vector3 c = Scatter(d, SunDirection) * sunPower + nightSky;
        return moonPower > 0f ? c + Scatter(d, LightDirection) * moonPower : c;
    }
}
