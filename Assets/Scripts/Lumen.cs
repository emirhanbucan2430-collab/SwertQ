using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// Işın izlemeli dinamik ışık: derinlik çıkar çıkmaz çalışır, yüzey shader'ları sonucu ortam ışığı olarak okur.
[RequireComponent(typeof(Camera))]
[DefaultExecutionOrder(10)]
public class Lumen : MonoBehaviour
{
    public Shader shader;
    public Atmosphere atmosphere;
    public PostEffects post;
    public Transform hero;
    public Texture3D field, fieldColor;
    public Vector3 fieldMin, fieldSize;
    public Color groundAlbedo = new Color(0.27f, 0.25f, 0.22f);
    [Range(0.5f, 3f)] public float gain = 1.25f;

    Camera cam;
    Material mat;
    CommandBuffer cb;
    readonly RenderTexture[] history = new RenderTexture[1];
    RenderTexture result, reflection;
    Matrix4x4 prevVP;
    Vector3 prevHero;
    bool valid;
    int frame;
    MovingPlatform[] movers;
    BoxCollider[] moverBoxes;
    Color[] moverColors;
    readonly Vector4[] boxPos = new Vector4[8], boxHalf = new Vector4[8], boxColor = new Vector4[8], lampPos = new Vector4[8], lampColor = new Vector4[8];
    readonly List<Light> near = new List<Light>();

    static readonly int Raw = Shader.PropertyToID("_LRaw"), Acc = Shader.PropertyToID("_LAcc"), Tmp = Shader.PropertyToID("_LTmp");

    void OnEnable()
    {
        cam = GetComponent<Camera>();
        mat = new Material(shader);
        cb = new CommandBuffer { name = "Işın izleme" };
        cam.AddCommandBuffer(CameraEvent.AfterDepthTexture, cb);
        Shader.SetGlobalTexture("_Field", field);
        Shader.SetGlobalTexture("_FieldColor", fieldColor);
        Shader.SetGlobalVector("_FieldMin", fieldMin);
        Shader.SetGlobalVector("_FieldSize", fieldSize);
    }

    void Start()
    {
        movers = FindObjectsByType<MovingPlatform>(FindObjectsSortMode.None);
        moverBoxes = new BoxCollider[movers.Length];
        moverColors = new Color[movers.Length];
        for (int i = 0; i < movers.Length; i++)
        {
            moverBoxes[i] = movers[i].GetComponent<BoxCollider>();
            moverColors[i] = movers[i].GetComponent<Renderer>().sharedMaterial.GetColor("_Color").linear * 0.75f;
        }
    }

    void OnDisable()
    {
        if (cam != null && cb != null) cam.RemoveCommandBuffer(CameraEvent.AfterDepthTexture, cb);
        Drop(ref history[0]); Drop(ref result); Drop(ref reflection);
        if (mat != null) Destroy(mat);
        Shader.SetGlobalFloat("_LumenOn", 0f);
    }

    static void Drop(ref RenderTexture t) { if (t != null) { t.Release(); Destroy(t); t = null; } }
    static RenderTexture Make(int w, int h)
    {
        RenderTexture t = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        t.Create();
        return t;
    }

    public void Cut() { valid = false; }

    // PostEffects.OnPreCull projeksiyonu kurduktan sonra çalışır
    void OnPreRender()
    {
        cb.Clear();
        bool on = post.Quality < 2;
        Shader.SetGlobalFloat("_LumenOn", on ? gain : 0f);
        if (!on) { valid = false; return; }

        int div = post.Quality == 0 ? 2 : 3, w = cam.pixelWidth / div, h = cam.pixelHeight / div;
        if (result == null || result.width != w || result.height != h)
        {
            Drop(ref history[0]); Drop(ref result); Drop(ref reflection);
            history[0] = Make(w, h);
            result = Make(w, h);
            result.filterMode = FilterMode.Point;
            reflection = Make(w, h);
            valid = false;
        }
        RenderTexture color = post.LastFrame;
        Vector3 hp = hero.position;
        if ((hp - prevHero).sqrMagnitude > 9f) valid = false;
        bool ok = valid && color != null;
        frame++;

        float th = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        Matrix4x4 toWorld = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
        Matrix4x4 vp = cam.nonJitteredProjectionMatrix * cam.worldToCameraMatrix;
        mat.SetVector("_LTan", new Vector4(th * cam.aspect, th, 1f / w, 1f / h));
        mat.SetMatrix("_LCamToWorld", toWorld);
        mat.SetMatrix("_LWorldToCam", toWorld.inverse);
        mat.SetMatrix("_LPrevVP", ok ? prevVP : vp);
        mat.SetFloat("_LFrame", frame % 4096);
        mat.SetFloat("_LValid", ok ? 1f : 0f);
        mat.SetVector("_LHeroMove", ok ? hp - prevHero : Vector3.zero);
        mat.SetVector("_HeroCap", new Vector4(hp.x, hp.y, hp.z, 0.24f));
        mat.SetVector("_LSun", (Vector4)(atmosphere.sun.color * atmosphere.sun.intensity));
        mat.SetVector("_LDir", atmosphere.LightDirection);
        mat.SetVector("_LSky", (Vector4)RenderSettings.ambientSkyColor);
        mat.SetVector("_LGround", (Vector4)RenderSettings.ambientGroundColor);
        mat.SetVector("_GroundAlbedo", (Vector4)groundAlbedo);
        mat.SetTexture("_PrevColor", ok ? (Texture)color : Texture2D.blackTexture);
        mat.SetTexture("_GIHistory", history[0]);
        if (post.Quality == 0) mat.EnableKeyword("IKI_SEKME"); else mat.DisableKeyword("IKI_SEKME");
        Movers();
        Lamps(hp);

        RenderTextureFormat f = RenderTextureFormat.ARGBHalf;
        cb.GetTemporaryRT(Raw, w, h, 0, FilterMode.Point, f, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(Acc, w, h, 0, FilterMode.Point, f, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(Tmp, w, h, 0, FilterMode.Point, f, RenderTextureReadWrite.Linear);
        cb.Blit(Texture2D.blackTexture, Raw, mat, 0);
        Step(w, h, 1);
        cb.Blit(Raw, Acc, mat, 1);
        cb.Blit(Acc, Tmp, mat, 2);
        cb.Blit(Tmp, history[0]);
        Step(w, h, 2);
        cb.Blit(Tmp, Acc, mat, 2);
        Step(w, h, 4);
        cb.Blit(Acc, Tmp, mat, 2);
        Step(w, h, 7);
        cb.Blit(Tmp, result, mat, 2);
        cb.Blit(Texture2D.blackTexture, reflection, mat, 3);
        cb.ReleaseTemporaryRT(Raw);
        cb.ReleaseTemporaryRT(Acc);
        cb.ReleaseTemporaryRT(Tmp);
        cb.SetGlobalTexture("_GITex", result);
        cb.SetGlobalTexture("_ReflTex", reflection);
        cb.SetGlobalVector("_GITex_Size", new Vector4(w, h, 1f / w, 1f / h));

        prevVP = vp;
        prevHero = hp;
        valid = true;
    }

    void Step(int w, int h, float s) { cb.SetGlobalVector("_LStep", new Vector4(1f / w, 1f / h, s, 0f)); }

    void Movers()
    {
        int n = Mathf.Min(movers.Length, 8);
        for (int i = 0; i < n; i++)
        {
            Transform t = movers[i].transform;
            Vector3 p = t.position, s = moverBoxes[i].size * 0.5f;
            float a = t.eulerAngles.y * Mathf.Deg2Rad;
            boxPos[i] = new Vector4(p.x, p.y, p.z, Mathf.Sin(a));
            boxHalf[i] = new Vector4(s.x, s.y, s.z, Mathf.Cos(a));
            boxColor[i] = new Vector4(moverColors[i].r, moverColors[i].g, moverColors[i].b, 0.3f);
        }
        mat.SetFloat("_BoxCount", n);
        mat.SetVectorArray("_BoxPos", boxPos);
        mat.SetVectorArray("_BoxHalf", boxHalf);
        mat.SetVectorArray("_BoxColor", boxColor);
    }

    void Lamps(Vector3 focus)
    {
        near.Clear();
        foreach (Light l in atmosphere.lamps) if (l != null && l.enabled) near.Add(l);
        near.Sort((a, b) => (a.transform.position - focus).sqrMagnitude.CompareTo((b.transform.position - focus).sqrMagnitude));
        int n = Mathf.Min(near.Count, 8);
        for (int i = 0; i < n; i++)
        {
            Vector3 p = near[i].transform.position;
            lampPos[i] = new Vector4(p.x, p.y, p.z, near[i].range);
            lampColor[i] = (Vector4)(near[i].color.linear * near[i].intensity);
        }
        mat.SetFloat("_LLampCount", n);
        mat.SetVectorArray("_LLampPos", lampPos);
        mat.SetVectorArray("_LLampColor", lampColor);
    }
}
