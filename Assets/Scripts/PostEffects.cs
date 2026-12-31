using UnityEngine;

/// Sis, hareket bulanıklığı, ışık huzmesi, bloom ve ton eşleme. Kameraya takılır.
[RequireComponent(typeof(Camera))]
public class PostEffects : MonoBehaviour
{
    public Shader shader;
    public Atmosphere atmosphere;
    public Transform hero;
    [Range(0f, 1f)] public float motionBlur = 0.55f;
    [Range(0f, 1f)] public float bloom = 0.26f;
    [Range(0f, 3f)] public float colorBounce = 2.3f;   // yüzeyden yüzeye yansıyan renk
    [Range(0f, 1f)] public float contactShadow = 0.92f;
    public float fogDensity = 0.0019f;
    public float fogFalloff = 0.05f;

    /// 0 tam kalite; telefon yetişemezse kendiliğinden artar.
    public int QualityLevel { get; private set; }
    float slow;

    Camera cam;
    Material mat;
    Matrix4x4 lastVP;
    int lastFrame = -10;

    void OnEnable()
    {
        cam = GetComponent<Camera>();
        cam.depthTextureMode |= DepthTextureMode.Depth;
        cam.allowHDR = true;
        mat = new Material(shader);
    }

    void Start() { ApplyQuality(); }

    void Update()
    {
        // 45 FPS altı birkaç saniye sürerse bir kademe hafiflet
        if (!Application.isMobilePlatform || Time.timeSinceLevelLoad < 4f || QualityLevel >= 3) return;
        slow = Mathf.Clamp(slow + (Time.unscaledDeltaTime > 1f / 45f ? 1f : -0.6f) * Mathf.Min(Time.unscaledDeltaTime, 0.1f), 0f, 3f);
        if (slow < 3f) return;
        slow = 0f;
        QualityLevel++;
        ApplyQuality();
    }

    void ApplyQuality()
    {
        Shader.SetGlobalFloat("_ParallaxSteps", QualityLevel == 0 ? 20f : QualityLevel == 1 ? 12f : 7f);
        if (QualityLevel == 2) { QualitySettings.antiAliasing = 0; Screen.SetResolution(Screen.width * 5 / 6, Screen.height * 5 / 6, true); }
    }

    void OnDisable() { if (mat != null) Destroy(mat); }

    /// Işınlanmadan sonra bir kare bulanıklık olmasın.
    public void Cut() { lastFrame = -10; }

    void OnRenderImage(RenderTexture src, RenderTexture dst)
    {
        Matrix4x4 vp = cam.projectionMatrix * cam.worldToCameraMatrix;
        bool cut = Time.frameCount - lastFrame > 2;
        // Bulanıklık kare hızından bağımsız: 1/60 sn'lik perde gibi ölç
        float shutter = Mathf.Clamp(1f / 60f / Mathf.Max(Time.deltaTime, 1f / 240f), 0.4f, 1.5f);
        mat.SetMatrix("_PrevVP", cut ? vp : lastVP);
        mat.SetFloat("_BlurAmount", cut ? 0f : motionBlur * 1.6f * shutter);
        if (Time.frameCount != lastFrame) lastVP = vp;
        lastFrame = Time.frameCount;

        float th = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        mat.SetVector("_TanHalf", new Vector4(th * cam.aspect, th, 0f, 0f));
        mat.SetMatrix("_CamToWorld", Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one));
        Vector3 h = hero.position;
        mat.SetVector("_Hero", new Vector4(h.x, h.y, h.z, 0.95f));
        mat.SetFloat("_Frame", Time.frameCount % 8);
        mat.SetFloat("_FogDensity", fogDensity * Mathf.Lerp(1f, 1.3f, atmosphere.Night));
        mat.SetFloat("_FogFalloff", fogFalloff);
        mat.SetVector("_FogColor", (Vector4)atmosphere.FogColor);
        mat.SetVector("_FogSun", (Vector4)atmosphere.FogSun);
        mat.SetVector("_FogWind", new Vector4(Time.time * 0.9f, Time.time * -0.12f, Time.time * 0.5f, 0f));
        mat.SetVector("_SunDir", atmosphere.SunDirection);
        mat.SetFloat("_BloomAmount", bloom);

        int w = src.width, ht = src.height;
        // Temas gölgesi ve renk yansıması: yarım çözünürlük + iki yönlü bulanıklık
        bool gi = QualityLevel < 3;
        int gd = QualityLevel == 0 ? 2 : 3;
        RenderTexture g1 = null;
        if (gi)
        {
            Vector3 lv = transform.InverseTransformDirection(atmosphere.LightDirection);
            mat.SetVector("_LightView", new Vector4(lv.x, lv.y, lv.z, atmosphere.LightPower));
            g1 = Temp(w / gd, ht / gd, RenderTextureFormat.ARGBHalf);
            RenderTexture g2 = Temp(w / gd, ht / gd, RenderTextureFormat.ARGBHalf);
            Graphics.Blit(src, g1, mat, 5);
            mat.SetVector("_BlurStep", new Vector4(1f / g1.width, 0f, 0f, 0f));
            Graphics.Blit(g1, g2, mat, 6);
            mat.SetVector("_BlurStep", new Vector4(0f, 1f / g1.height, 0f, 0f));
            g1.DiscardContents();
            Graphics.Blit(g2, g1, mat, 6);
            RenderTexture.ReleaseTemporary(g2);
            mat.SetTexture("_GI", g1);
        }
        mat.SetFloat("_GIAmount", gi ? colorBounce : 0f);
        mat.SetFloat("_AOAmount", gi ? contactShadow : 0f);

        RenderTexture main = RenderTexture.GetTemporary(w, ht, 0, src.format);
        Graphics.Blit(src, main, mat, 0);

        RenderTexture b1 = Temp(w / 4, ht / 4, src.format), b2 = Temp(w / 8, ht / 8, src.format), b3 = Temp(w / 16, ht / 16, src.format);
        Graphics.Blit(main, b1, mat, 1);
        Graphics.Blit(b1, b2, mat, 2);
        Graphics.Blit(b2, b3, mat, 2);
        Graphics.Blit(b3, b2, mat, 2);
        b1.DiscardContents();
        Graphics.Blit(b2, b1, mat, 2);

        RenderTexture rays = Temp(w / 4, ht / 4, src.format);
        Vector3 sunPoint = cam.WorldToViewportPoint(transform.position + atmosphere.SunDirection * 100f);
        float facing = Mathf.InverseLerp(0.15f, 0.6f, Vector3.Dot(transform.forward, atmosphere.SunDirection)) * (sunPoint.z > 0f ? 1f : 0f);
        if (facing > 0f && atmosphere.RayColor.maxColorComponent > 0.01f)
        {
            mat.SetVector("_SunScreen", new Vector4(sunPoint.x, sunPoint.y, facing, cam.aspect));
            mat.SetVector("_RayColor", (Vector4)atmosphere.RayColor);
            Graphics.Blit(main, rays, mat, 3);
        }
        else Graphics.Blit(Texture2D.blackTexture, rays);

        mat.SetTexture("_Bloom", b1);
        mat.SetTexture("_Rays", rays);
        Graphics.Blit(main, dst, mat, 4);
        if (g1 != null) RenderTexture.ReleaseTemporary(g1);
        RenderTexture.ReleaseTemporary(main);
        RenderTexture.ReleaseTemporary(b1);
        RenderTexture.ReleaseTemporary(b2);
        RenderTexture.ReleaseTemporary(b3);
        RenderTexture.ReleaseTemporary(rays);
    }

    static RenderTexture Temp(int w, int h, RenderTextureFormat f)
    {
        RenderTexture t = RenderTexture.GetTemporary(Mathf.Max(8, w), Mathf.Max(8, h), 0, f);
        t.filterMode = FilterMode.Bilinear;
        t.wrapMode = TextureWrapMode.Clamp;
        return t;
    }
}
