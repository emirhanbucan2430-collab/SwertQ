using UnityEngine;

/// Gün döngüsü: güneş/ay, ortam ışığı, sis rengi, gece yanan neonlar ve hacimsel bulut haritası.
[DefaultExecutionOrder(-100)]
public class Atmosphere : MonoBehaviour
{
    public Light sun;
    public Texture3D noise;
    public Shader cloudShader;
    public Material sky;
    public Light[] lamps;
    [Range(0f, 1f)] public float time = 0.34f;   // 0 gece yarısı, 0.25 doğuş, 0.5 öğle, 0.75 batış
    public float dayLength = 300f;               // bir gün kaç saniye
    [Range(0f, 1f)] public float coverage = 0.56f;
    public float wind = 16f;
    public int mapSize = 384;

    public Vector3 SunDirection { get; private set; }
    public Color FogColor { get; private set; }
    public Color FogSun { get; private set; }
    public Color RayColor { get; private set; }
    public float Night { get; private set; }

    const int Tiles = 4;                         // harita 4x4 karoda, kare başına bir karo
    readonly RenderTexture[] maps = new RenderTexture[3];
    Material cloud;
    int tile, writing;
    float blend, travelled;
    Vector4 windNow;
    float lampPower = -1f;

    static readonly int CloudA = Shader.PropertyToID("_CloudA"), CloudB = Shader.PropertyToID("_CloudB"), CloudBlend = Shader.PropertyToID("_CloudBlend");

    void OnEnable()
    {
        cloud = new Material(cloudShader);
        RenderTextureFormat f = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
        for (int i = 0; i < 3; i++)
        {
            maps[i] = new RenderTexture(mapSize, mapSize, 0, f, RenderTextureReadWrite.Linear);
            maps[i].filterMode = FilterMode.Bilinear;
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

    /// Saati ayarlar ve bulutları baştan çizer.
    public void SetTime(float t)
    {
        time = Mathf.Repeat(t, 1f);
        Refresh();
    }

    void Refresh()
    {
        UpdateLight();
        for (int m = 0; m < 3; m++)
        {
            BeginMap();
            for (int i = 0; i < Tiles * Tiles; i++) DrawTile(maps[m], i);
        }
        writing = 2;
        tile = 0;
        blend = 1f;
        Bind();
    }

    void Update()
    {
        time = Mathf.Repeat(time + Time.deltaTime / Mathf.Max(10f, dayLength), 1f);
        travelled += wind * Time.deltaTime;
        UpdateLight();

        // Yeni harita arka planda çizilirken eskisinden yenisine geç
        if (tile == 0) BeginMap();
        DrawTile(maps[writing], tile);
        tile++;
        blend = tile / (float)(Tiles * Tiles);
        if (tile == Tiles * Tiles)
        {
            tile = 0;
            writing = (writing + 1) % 3;
            blend = 0f;
        }
        Bind();
    }

    void Bind()
    {
        sky.SetTexture(CloudA, maps[(writing + 1) % 3]);
        sky.SetTexture(CloudB, maps[(writing + 2) % 3]);
        sky.SetFloat(CloudBlend, blend);
    }

    void BeginMap()
    {
        windNow = new Vector4(travelled, 0f, travelled * 0.45f, coverage);
        cloud.SetVector("_Wind", windNow);
        cloud.SetVector("_SunDir", LightDirection);
        cloud.SetVector("_SunColor", cloudSun);
        cloud.SetVector("_SkyTop", cloudTop);
        cloud.SetVector("_SkyLow", cloudLow);
        cloud.SetTexture("_Noise", noise);
    }

    void DrawTile(RenderTexture target, int index)
    {
        float s = 1f / Tiles;
        float x = index % Tiles * s, y = index / Tiles * s;
        RenderTexture old = RenderTexture.active;
        RenderTexture.active = target;
        GL.PushMatrix();
        GL.LoadOrtho();
        cloud.SetPass(0);
        GL.Begin(GL.QUADS);
        GL.TexCoord2(x, y); GL.Vertex3(x, y, 0.5f);
        GL.TexCoord2(x + s, y); GL.Vertex3(x + s, y, 0.5f);
        GL.TexCoord2(x + s, y + s); GL.Vertex3(x + s, y + s, 0.5f);
        GL.TexCoord2(x, y + s); GL.Vertex3(x, y + s, 0.5f);
        GL.End();
        GL.PopMatrix();
        RenderTexture.active = old;
    }

    Vector3 LightDirection;
    Vector4 cloudSun, cloudTop, cloudLow;

    static Color Mix(Color night, Color dusk, Color day, float height)
    {
        return height < 0.12f ? Color.Lerp(night, dusk, Mathf.InverseLerp(-0.18f, 0.12f, height)) : Color.Lerp(dusk, day, Mathf.InverseLerp(0.12f, 0.5f, height));
    }

    void UpdateLight()
    {
        float a = (time - 0.25f) * Mathf.PI * 2f;
        Vector3 s = new Vector3(Mathf.Cos(a) * 0.86f, Mathf.Sin(a), 0.5f).normalized;
        SunDirection = s;
        float h = s.y;
        Night = Mathf.InverseLerp(0.05f, -0.16f, h);
        bool moon = h < -0.06f;
        Vector3 dir = moon ? new Vector3(-s.x, Mathf.Max(0.35f, -s.y), s.z).normalized : new Vector3(s.x, Mathf.Max(0.09f, s.y), s.z).normalized;
        LightDirection = dir;

        Color sunColor = moon ? new Color(0.5f, 0.64f, 1f) : Color.Lerp(new Color(1f, 0.5f, 0.24f), new Color(1f, 0.95f, 0.86f), Mathf.InverseLerp(0.02f, 0.45f, h));
        // Güneş-ay geçişinde ışık sıfıra iner: gölge zıplaması görünmez
        float power = moon ? 0.42f * Mathf.InverseLerp(-0.06f, -0.2f, h) : 1.55f * Mathf.InverseLerp(-0.06f, 0.2f, h);
        sun.transform.rotation = Quaternion.LookRotation(-dir);
        sun.color = sunColor;
        sun.intensity = power;

        Color zenith = Mix(new Color(0.012f, 0.02f, 0.055f), new Color(0.13f, 0.2f, 0.42f), new Color(0.12f, 0.3f, 0.66f), h);
        Color horizon = Mix(new Color(0.035f, 0.055f, 0.11f), new Color(0.78f, 0.42f, 0.27f), new Color(0.56f, 0.7f, 0.86f), h);
        Color glow = moon ? new Color(0.06f, 0.08f, 0.14f) : Color.Lerp(new Color(1.1f, 0.42f, 0.14f), new Color(0.5f, 0.45f, 0.36f), Mathf.InverseLerp(0.05f, 0.5f, h)) * Mathf.InverseLerp(-0.2f, 0.02f, h);
        FogColor = Color.Lerp(horizon, zenith, 0.22f);
        FogSun = glow * 0.55f;
        RayColor = moon ? Color.black : sunColor * Mathf.InverseLerp(0f, 0.12f, h) * Mathf.Lerp(0.85f, 0.35f, Mathf.InverseLerp(0.15f, 0.7f, h));

        RenderSettings.ambientSkyColor = Mix(new Color(0.09f, 0.13f, 0.24f), new Color(0.42f, 0.38f, 0.46f), new Color(0.5f, 0.6f, 0.76f), h);
        RenderSettings.ambientEquatorColor = Mix(new Color(0.07f, 0.09f, 0.16f), new Color(0.44f, 0.32f, 0.29f), new Color(0.42f, 0.46f, 0.52f), h);
        RenderSettings.ambientGroundColor = Mix(new Color(0.04f, 0.045f, 0.07f), new Color(0.2f, 0.16f, 0.16f), new Color(0.26f, 0.26f, 0.27f), h);

        cloudSun = (Vector4)(sunColor * (moon ? 0.35f : 1.5f * Mathf.InverseLerp(-0.1f, 0.15f, h)));
        cloudTop = (Vector4)Color.Lerp(zenith, horizon, 0.45f);
        cloudLow = (Vector4)(Color.Lerp(horizon, zenith, 0.35f) * 0.8f);

        sky.SetVector("_SkyZenith", (Vector4)zenith);
        sky.SetVector("_SkyHorizon", (Vector4)horizon);
        sky.SetVector("_SunDir", moon ? dir : s);
        sky.SetVector("_SunDisc", (Vector4)(moon ? new Color(1.6f, 1.8f, 2.2f) : sunColor * 9f));
        sky.SetVector("_GlowColor", (Vector4)glow);
        sky.SetFloat("_Night", Night);
        Shader.SetGlobalFloat("_Glow", Mathf.Lerp(0.05f, 2.6f, Night));
        Shader.SetGlobalVector("_RimColor", (Vector4)(Color.Lerp(horizon, sunColor, 0.3f) * Mathf.Lerp(0.5f, 1.6f, Night)));

        if (Mathf.Abs(lampPower - Night) > 0.01f && lamps != null)
        {
            lampPower = Night;
            foreach (Light l in lamps)
            {
                if (l == null) continue;
                l.enabled = Night > 0.02f;
                l.intensity = Night * 2.4f;
            }
        }
    }
}
