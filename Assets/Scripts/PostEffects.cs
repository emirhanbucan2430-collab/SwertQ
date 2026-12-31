using UnityEngine;
using UnityEngine.Rendering;

/// Sinematik görüntü zinciri. Kameraya takılır; kaliteyi oyuncu seçer, kendiliğinden kısılmaz.
[RequireComponent(typeof(Camera))]
public class PostEffects : MonoBehaviour
{
    public static readonly string[] QualityNames = { "Ultra", "Yüksek", "Orta" };

    public Shader shader;
    public Atmosphere atmosphere;
    public Transform hero;
    [Range(0f, 1f)] public float motionBlur = 0.7f;
    [Range(0f, 1f)] public float bloom = 0.16f;
    [Range(0f, 6f)] public float colorBounce = 3.6f;   // yüzeyden yüzeye yansıyan renk
    [Range(0f, 1f)] public float contactShadow = 1f;
    [Range(0f, 1f)] public float reflections = 1f;     // ıslak zeminde ekran yansıması
    public float volumetric = 0.0048f;                  // hacimsel ışığın yoğunluğu
    public float fogDensity = 0.00035f;
    public float fogFalloff = 0.05f;

    public int Quality { get; private set; }
    /// Önceki karenin temiz görüntüsü: ışınlar buradan renk alır.
    public RenderTexture LastFrame { get { return valid ? history : null; } }

    Camera cam;
    Material mat;
    Matrix4x4 lastVP;
    Vector3 lastHero;
    RenderTexture history;
    CommandBuffer shadowCopy;
    bool valid;
    int frame;
    readonly Vector4[] lampPos = new Vector4[12], lampColor = new Vector4[12];

    void OnEnable()
    {
        cam = GetComponent<Camera>();
        cam.depthTextureMode |= DepthTextureMode.Depth;
        cam.allowHDR = true;
        float[] cull = new float[32];
        cull[1] = 48f;                                  // çimen yalnızca yakında
        cam.layerCullDistances = cull;
        cam.layerCullSpherical = true;
        cam.allowMSAA = false;                          // kenarları TAA yumuşatır
        mat = new Material(shader);
        // Güneşin gölge haritasını hacimsel ışığa da ver
        shadowCopy = new CommandBuffer { name = "Gölge haritası" };
        shadowCopy.SetGlobalTexture("_SunShadow", BuiltinRenderTextureType.CurrentActive);
        atmosphere.sun.AddCommandBuffer(LightEvent.AfterShadowMap, shadowCopy);
        SetQuality(PlayerPrefs.GetInt("grafik", 0));
    }

    void OnDisable()
    {
        if (atmosphere != null && atmosphere.sun != null && shadowCopy != null) atmosphere.sun.RemoveCommandBuffer(LightEvent.AfterShadowMap, shadowCopy);
        if (history != null) { history.Release(); Destroy(history); history = null; }
        if (mat != null) Destroy(mat);
        cam.ResetProjectionMatrix();
    }

    public void SetQuality(int level)
    {
        Quality = Mathf.Clamp(level, 0, 2);
        PlayerPrefs.SetInt("grafik", Quality);
        Shader.SetGlobalFloat("_ParallaxSteps", Quality == 0 ? 22f : Quality == 1 ? 16f : 9f);
        QualitySettings.antiAliasing = 0;
        QualitySettings.shadowResolution = Quality == 2 ? ShadowResolution.High : ShadowResolution.VeryHigh;
        QualitySettings.lodBias = Quality == 0 ? 2f : 1.2f;
        QualitySettings.pixelLightCount = Quality == 2 ? 2 : 4;
        if (Application.isMobilePlatform)
        {
            int w = Display.main.systemWidth, h = Display.main.systemHeight;
            if (w < h) { int s = w; w = h; h = s; }
            float k = Mathf.Min(1f, (Quality == 0 ? 1080f : Quality == 1 ? 864f : 720f) / h);
            Screen.SetResolution(Mathf.RoundToInt(w * k), Mathf.RoundToInt(h * k), true);
        }
        atmosphere.lampShadows = Quality < 2;
        valid = false;
    }

    /// Işınlanınca eski kareden iz kalmasın.
    public void Cut() { valid = false; }

    static float Halton(int i, int b) { float f = 1f, r = 0f; while (i > 0) { f /= b; r += f * (i % b); i /= b; } return r; }

    void OnPreCull()
    {
        // TAA: her karede piksel altı kaydırma
        cam.ResetProjectionMatrix();
        cam.nonJitteredProjectionMatrix = cam.projectionMatrix;
        frame++;
        int n = frame % 8 + 1;
        Matrix4x4 p = cam.projectionMatrix;
        p.m02 += (Halton(n, 2) - 0.5f) * 2f / Mathf.Max(1, cam.pixelWidth);
        p.m12 += (Halton(n, 3) - 0.5f) * 2f / Mathf.Max(1, cam.pixelHeight);
        cam.projectionMatrix = p;
        cam.useJitteredProjectionMatrixForTransparentRendering = true;
    }

    void OnRenderImage(RenderTexture src, RenderTexture dst)
    {
        int w = src.width, h = src.height;
        Matrix4x4 vp = cam.nonJitteredProjectionMatrix * cam.worldToCameraMatrix;
        if (history == null || history.width != w || history.height != h)
        {
            if (history != null) { history.Release(); Destroy(history); }
            history = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            history.Create();
            valid = false;
        }
        Vector3 hp = hero.position;
        if (valid && (hp - lastHero).sqrMagnitude > 9f) valid = false;
        float shutter = Mathf.Clamp(1f / 60f / Mathf.Max(Time.deltaTime, 1f / 240f), 0.4f, 1.5f);
        mat.SetMatrix("_PrevVP", valid ? lastVP : vp);
        mat.SetVector("_HeroMove", valid ? hp - lastHero : Vector3.zero);
        mat.SetFloat("_BlurAmount", valid ? motionBlur * 1.6f * shutter : 0f);
        mat.SetFloat("_HistoryWeight", valid ? 0.9f : 0f);
        lastVP = vp;
        lastHero = hp;

        float th = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        Matrix4x4 toWorld = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
        mat.SetVector("_TanHalf", new Vector4(th * cam.aspect, th, 0f, 0f));
        mat.SetMatrix("_CamToWorld", toWorld);
        mat.SetMatrix("_WorldToCam", toWorld.inverse);
        mat.SetVector("_Hero", new Vector4(hp.x, hp.y, hp.z, 0.95f));
        mat.SetFloat("_Frame", frame % 16);
        mat.SetFloat("_FogDensity", fogDensity);
        mat.SetFloat("_FogFalloff", fogFalloff);
        mat.SetVector("_FogColor", (Vector4)atmosphere.FogColor);
        mat.SetVector("_FogSun", (Vector4)atmosphere.FogSun);
        mat.SetVector("_FogWind", new Vector4(Time.time * 0.9f, Time.time * -0.12f, Time.time * 0.5f, 0f));
        mat.SetVector("_SunDir", atmosphere.LightDirection);
        mat.SetFloat("_GroundWet", 0.9f);
        mat.SetFloat("_Sharp", 0.55f);
        Vector3 lv = transform.InverseTransformDirection(atmosphere.LightDirection);
        mat.SetVector("_LightView", new Vector4(lv.x, lv.y, lv.z, atmosphere.LightPower));

        // Yarım çözünürlük: temas gölgesi + renk sekmesi
        int gd = Quality == 2 ? 3 : 2;
        RenderTexture gi = Temp(w / gd, h / gd, RenderTextureFormat.ARGBHalf);
        // Işın izleme açıkken (Ultra/Yüksek) ışık zaten yüzeyde; yalnızca Orta kalitede ekran tabanlı yedek çalışır
        bool traced = Quality < 2;
        if (!traced) { Graphics.Blit(src, gi, mat, 5); Smooth(gi); }
        mat.SetTexture("_GI", gi);
        mat.SetFloat("_GIAmount", traced ? 0f : colorBounce);
        mat.SetFloat("_AOAmount", traced ? 0f : contactShadow);

        RenderTexture ssr = Temp(w / gd, h / gd, RenderTextureFormat.ARGBHalf);
        if (!traced) Graphics.Blit(src, ssr, mat, 9);
        mat.SetTexture("_SSR", ssr);
        mat.SetFloat("_SSRAmount", traced ? 0f : reflections);

        // Çeyrek çözünürlük: hacimsel ışık
        if (atmosphere.sun.intensity > 0.02f) mat.EnableKeyword("SUN_SHAFTS"); else mat.DisableKeyword("SUN_SHAFTS");
        mat.SetFloat("_VolDensity", volumetric);
        mat.SetVector("_VolColor", (Vector4)atmosphere.VolumeColor);
        mat.SetVector("_VolAmbient", (Vector4)atmosphere.FogColor * 0.05f);
        int count = 0;
        foreach (Light l in atmosphere.lamps)
        {
            if (l == null || !l.enabled || count == 12) continue;
            Vector3 p = l.transform.position;
            if ((p - transform.position).sqrMagnitude > 50f * 50f) continue;
            lampPos[count] = p;
            lampColor[count++] = (Vector4)(l.color * l.intensity * 0.022f);
        }
        mat.SetFloat("_LampCount", count);
        mat.SetVectorArray("_LampPos", lampPos);
        mat.SetVectorArray("_LampColor", lampColor);
        RenderTexture vol = Temp(w / 4, h / 4, RenderTextureFormat.ARGBHalf);
        Graphics.Blit(src, vol, mat, 10);
        Smooth(vol);
        mat.SetTexture("_Vol", vol);

        RenderTexture lit = Temp(w, h, RenderTextureFormat.ARGBHalf), taa = Temp(w, h, RenderTextureFormat.ARGBHalf);
        Graphics.Blit(src, lit, mat, 0);
        mat.SetTexture("_History", history);
        Graphics.Blit(lit, taa, mat, 7);
        Graphics.Blit(taa, history);
        lit.DiscardContents();
        Graphics.Blit(taa, lit, mat, 8);

        // Geniş bloom
        const int Levels = 5;
        RenderTexture[] b = levels;
        for (int i = 0; i < Levels; i++)
        {
            b[i] = Temp(w >> (i + 1), h >> (i + 1), RenderTextureFormat.ARGBHalf);
            Graphics.Blit(i == 0 ? lit : b[i - 1], b[i], mat, i == 0 ? 1 : 2);
        }
        for (int i = Levels - 2; i >= 0; i--) Graphics.Blit(b[i + 1], b[i], mat, 3);
        mat.SetTexture("_Bloom", b[0]);
        mat.SetFloat("_BloomAmount", bloom * Mathf.Lerp(1f, 1.7f, atmosphere.Night));
        Graphics.Blit(lit, dst, mat, 4);

        for (int i = 0; i < Levels; i++) RenderTexture.ReleaseTemporary(b[i]);
        RenderTexture.ReleaseTemporary(lit);
        RenderTexture.ReleaseTemporary(taa);
        RenderTexture.ReleaseTemporary(gi);
        RenderTexture.ReleaseTemporary(ssr);
        RenderTexture.ReleaseTemporary(vol);
        cam.ResetProjectionMatrix();
        valid = true;
    }

    readonly RenderTexture[] levels = new RenderTexture[5];

    void Smooth(RenderTexture t)
    {
        RenderTexture s = Temp(t.width, t.height, t.format);
        mat.SetVector("_BlurStep", new Vector4(1f / t.width, 0f, 0f, 0f));
        Graphics.Blit(t, s, mat, 6);
        mat.SetVector("_BlurStep", new Vector4(0f, 1f / t.height, 0f, 0f));
        Graphics.Blit(s, t, mat, 6);
        RenderTexture.ReleaseTemporary(s);
    }

    static RenderTexture Temp(int w, int h, RenderTextureFormat f)
    {
        RenderTexture t = RenderTexture.GetTemporary(Mathf.Max(4, w), Mathf.Max(4, h), 0, f, RenderTextureReadWrite.Linear);
        t.filterMode = FilterMode.Bilinear;
        t.wrapMode = TextureWrapMode.Clamp;
        return t;
    }
}
