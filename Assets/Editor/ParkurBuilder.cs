using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Events;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// Projeyi ilk açılışta kurar: malzemeler, animator, sahne, mobil ayarlar.
/// Menü: Parkur > Sahneyi Yeniden Kur
public static class ParkurBuilder
{
    const string ScenePath = "Assets/Scenes/ParkurTest.unity";
    const string ModelPath = "Assets/Character/Heroine.fbx";
    const string GeneratedDir = "Assets/Generated";
    const int PlayerLayer = 2;   // Ignore Raycast: kamera ışını oyuncuya takılmaz

    // ---------- level.json ----------
    [Serializable] class Level
    {
        public float walkSpeed = 1.6f, runSpeed = 5.2f, sprintSpeed = 6.8f;   // klipler tam bu hızlara göre yazıldı
        public Item[] items;
        public Point[] points;
        public Sign[] signs;
    }
    [Serializable] class Item
    {
        public string name, mat;
        public Vector3 pos, size, rot, travel;
        public float period, phase, spin;
        public bool ghost, climb;
    }
    [Serializable] class Point { public string course, type; public Vector3 pos, size; public float yaw; }
    [Serializable] class Sign { public string text; public Vector3 pos; public float yaw, height; }

    [InitializeOnLoadMethod]
    static void AutoBuild()
    {
        if (Application.isBatchMode || File.Exists(ScenePath)) return;
        EditorApplication.delayCall += BuildWhenReady;
    }

    static void BuildWhenReady()
    {
        if (File.Exists(ScenePath)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.delayCall += BuildWhenReady;
            return;
        }
        Build();
    }

    [MenuItem("Parkur/Sahneyi Yeniden Kur")]
    static void Rebuild()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorUtility.DisplayDialog("Parkur", "ParkurTest sahnesi level.json dosyasından yeniden kurulacak. Sahnede elle yaptığın değişiklikler silinir.", "Kur", "Vazgeç"))
            Build();
    }

    static void Build()
    {
        ConfigureProject();
        Directory.CreateDirectory("Assets/Scenes");
        Directory.CreateDirectory(GeneratedDir);
        AssetDatabase.Refresh();

        ImportTexture("Assets/Textures/Yaprak.png", TextureImporterType.Default, true, 512);
        AssetImporter leaf = AssetImporter.GetAtPath("Assets/Textures/Yaprak.png");
        ((TextureImporter)leaf).alphaIsTransparency = true;
        ((TextureImporter)leaf).mipMapsPreserveCoverage = true;
        ((TextureImporter)leaf).alphaTestReferenceValue = 0.4f;
        leaf.SaveAndReimport();
        ImportNature();
        foreach (string set in new[] { "Zemin", "Panel", "Kaya", "Tas", "Kabuk" })
        {
            ImportTexture("Assets/Textures/" + set + "_M.png", TextureImporterType.Default, false, 1024);
            ImportTexture("Assets/Textures/" + set + "_N.png", TextureImporterType.NormalMap, false, 1024);
        }
        ImportTexture("Assets/Textures/UICircle.png", TextureImporterType.Sprite, true, 256);
        ImportTexture("Assets/Textures/UIRing.png", TextureImporterType.Sprite, true, 256);
        ImportTexture("Assets/Textures/UIArrow.png", TextureImporterType.Sprite, true, 128);
        ImportTexture("Assets/Character/Heroine_Color.png", TextureImporterType.Default, true, 2048);
        ImportTexture("Assets/Character/Heroine_Metallic.png", TextureImporterType.Default, false, 1024);
        ImportTexture("Assets/Character/Heroine_Normal.png", TextureImporterType.NormalMap, false, 1024);
        ImportModel();

        Level level = JsonUtility.FromJson<Level>(File.ReadAllText("Assets/Level/level.json"));

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Atmosphere air = BuildLighting(level);
        prims.Clear();
        BuildLevel(level);
        BuildNature(level, air);
        PlayerMotor player = BuildPlayer(level);
        BuildCamera(player, air);
        BuildInterface(player);

        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("Parkur sahnesi hazır: " + ScenePath + " — Play'e basabilirsin.");
    }

    // ---------- APK ----------
    [MenuItem("Parkur/Android APK Derle")]
    static void BuildApkFromMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!File.Exists(ScenePath)) Build();
        ConfigureProject();
        BuildApk("build/Android/SwertQ.apk");
    }

    static readonly List<string> problems = new List<string>();

    static void Problem(string message)
    {
        problems.Add(message);
        Debug.LogError(message);
    }

    /// Unity Build Automation ayarlarında "Pre-export method" olarak yazılır: ParkurBuilder.PreExport
    public static void PreExport()
    {
        problems.Clear();
        Build();
        if (problems.Count > 0) throw new Exception("Sahne kurulurken hata: " + string.Join(" | ", problems.ToArray()));
        if (!File.Exists(ScenePath)) throw new Exception("Sahne kaydedilemedi: " + ScenePath);
    }

    /// GitHub Actions bunu çağırır: sahneyi kurar, ardından APK üretir. Hata olursa derleme kırmızı biter.
    public static void BuildAndroidCI()
    {
        PreExport();
        string path = Argument("-customBuildPath", "build/Android/SwertQ.apk");
        int code;
        if (int.TryParse(Argument("-androidVersionCode", ""), out code) && code > 0)
            PlayerSettings.Android.bundleVersionCode = code;
        if (!BuildApk(path)) throw new Exception("APK derlenemedi, ayrıntı yukarıdaki kayıtta.");
    }

    static bool BuildApk(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        EditorUserBuildSettings.buildAppBundle = false;
        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = path,
            target = BuildTarget.Android,
            options = BuildOptions.None
        };
        BuildReport report = BuildPipeline.BuildPlayer(options);
        Debug.Log("APK sonucu: " + report.summary.result + " — " + path);
        return report.summary.result == BuildResult.Succeeded;
    }

    static string Argument(string name, string fallback)
    {
        string[] args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length && args[i + 1].Length > 0 ? args[i + 1] : fallback;
    }

    // ---------- Proje ayarları ----------
    static void ConfigureProject()
    {
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.companyName = "SwertQ";
        PlayerSettings.productName = "SwertQ";
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.swertq.game");
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.swertq.game");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

        // Mobilde HDR açık olsun: bloom ve parlak bulutlar için
        foreach (GraphicsTier tier in new[] { GraphicsTier.Tier1, GraphicsTier.Tier2, GraphicsTier.Tier3 })
        {
            TierSettings ts = EditorGraphicsSettings.GetTierSettings(BuildTargetGroup.Android, tier);
            ts.hdr = true;
            ts.hdrMode = CameraHDRMode.R11G11B10;
            ts.renderingPath = RenderingPath.Forward;
            ts.cascadedShadowMaps = true;
            EditorGraphicsSettings.SetTierSettings(BuildTargetGroup.Android, tier, ts);
        }

        // Dokunmatik arayüz eski Input Manager'ı kullanır; proje yalnızca yeni sistemdeyse "Both" yap
        UnityEngine.Object[] settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
        if (settings.Length > 0)
        {
            SerializedObject so = new SerializedObject(settings[0]);
            SerializedProperty handler = so.FindProperty("activeInputHandler");
            if (handler != null && handler.intValue == 1)
            {
                handler.intValue = 2;
                so.ApplyModifiedProperties();
                if (!Application.isBatchMode) EditorUtility.DisplayDialog("Parkur", "Girdi ayarı 'Both' yapıldı. Etkin olması için Unity'yi bir kez kapatıp aç.", "Tamam");
            }
        }
    }

    static void ImportTexture(string path, TextureImporterType type, bool sRGB, int maxSize)
    {
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { Problem("Doku bulunamadı: " + path); return; }
        ti.textureType = type;
        ti.maxTextureSize = maxSize;
        if (type == TextureImporterType.Sprite)
        {
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
        }
        else
        {
            if (type == TextureImporterType.Default) ti.sRGBTexture = sRGB;
            ti.mipmapEnabled = true;
            ti.anisoLevel = 8;
            ti.wrapMode = TextureWrapMode.Repeat;
            foreach (string platform in new[] { "Android", "iPhone" })
            {
                TextureImporterPlatformSettings p = ti.GetPlatformTextureSettings(platform);
                p.overridden = true;
                p.maxTextureSize = maxSize;
                p.format = TextureImporterFormat.ASTC_6x6;
                ti.SetPlatformTextureSettings(p);
            }
        }
        ti.SaveAndReimport();
    }

    const string NaturePath = "Assets/Models/Doga.fbx";

    static void ImportNature()
    {
        ModelImporter mi = AssetImporter.GetAtPath(NaturePath) as ModelImporter;
        if (mi == null) { Problem("Model bulunamadı: " + NaturePath); return; }
        mi.materialImportMode = ModelImporterMaterialImportMode.None;
        mi.importAnimation = false;
        mi.animationType = ModelImporterAnimationType.None;
        mi.isReadable = true;
        mi.importTangents = ModelImporterTangents.CalculateMikk;
        mi.SaveAndReimport();
    }

    static void ImportModel()
    {
        ModelImporter mi = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (mi == null) { Problem("Model bulunamadı: " + ModelPath); return; }
        mi.materialImportMode = ModelImporterMaterialImportMode.None;
        mi.importCameras = false;
        mi.importLights = false;
        mi.isReadable = false;
        mi.animationType = ModelImporterAnimationType.Generic;
        mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        mi.importAnimation = true;
        mi.animationCompression = ModelImporterAnimationCompression.Optimal;
        mi.animationRotationError = 0.15f;
        mi.animationPositionError = 0.15f;
        mi.SaveAndReimport();

        ModelImporterClipAnimation[] clips = mi.defaultClipAnimations;
        foreach (ModelImporterClipAnimation c in clips)
        {
            c.name = c.takeName.Substring(c.takeName.LastIndexOf('|') + 1);
            c.loopTime = c.name == "Idle" || c.name == "Walk" || c.name == "Run" || c.name == "Sprint" || c.name == "Slide" || c.name == "Hang";
        }
        mi.clipAnimations = clips;
        mi.SaveAndReimport();
    }

    // ---------- Malzemeler ----------
    static Shader FindShader(string name)
    {
        Shader sh = Shader.Find(name);
        if (sh == null) Problem("Shader bulunamadı: " + name);
        else if (ShaderUtil.ShaderHasError(sh)) Problem("Shader hatalı: " + name);
        return sh;
    }

    static Material NewMaterial(string name, string shaderName)
    {
        string path = GeneratedDir + "/" + name + ".mat";
        Shader shader = FindShader(shaderName);
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Texture2D Tex(string path) { return AssetDatabase.LoadAssetAtPath<Texture2D>(path); }

    static Color CourseColor(string key)
    {
        string hex;
        switch (key)
        {
            case "ground": hex = "#8F8A80"; break;
            case "wall": hex = "#8E8A84"; break;
            case "rock": hex = "#9A8C86"; break;
            case "green": hex = "#4DAA72"; break;
            case "blue": hex = "#4A86CF"; break;
            case "orange": hex = "#E88A42"; break;
            case "red": hex = "#D44F55"; break;
            case "purple": hex = "#8A66CC"; break;
            case "finish": hex = "#F2C83A"; break;
            default: hex = "#AEB6BF"; break;
        }
        Color c;
        ColorUtility.TryParseHtmlString(hex, out c);
        return c;
    }

    static Material CourseMaterial(string key)
    {
        Material m = NewMaterial("Mat_" + key, "SwertQ/Arena");
        m.SetColor("_Color", CourseColor(key));
        bool stone = key == "ground", rock = key == "wall" || key == "rock";
        string set = stone ? "Zemin" : rock ? "Kaya" : "Panel";
        m.SetTexture("_MainTex", Tex("Assets/Textures/" + set + "_M.png"));
        m.SetTexture("_BumpMap", Tex("Assets/Textures/" + set + "_N.png"));
        m.SetFloat("_Depth", stone ? 0.07f : rock ? 0.13f : 0.05f);
        m.SetFloat("_Moss", stone ? 0.36f : rock ? 0.55f : 0.08f);
        m.SetFloat("_Neon", stone || rock ? 0f : 1f);
        m.SetFloat("_Wet", stone ? 0.85f : key == "grey" ? 0.4f : 0f);
        return m;
    }

    static Material HeroMaterial()
    {
        Material m = NewMaterial("Mat_Heroine", "SwertQ/Karakter");
        m.SetTexture("_MainTex", Tex("Assets/Character/Heroine_Color.png"));
        m.SetTexture("_BumpMap", Tex("Assets/Character/Heroine_Normal.png"));
        m.SetTexture("_MetallicGlossMap", Tex("Assets/Character/Heroine_Metallic.png"));
        return m;
    }

    static Material SignMaterial() { return NewMaterial("Mat_Tabela", "SwertQ/Tabela"); }

    /// Bulut ve sisin kullandığı 64³ gürültü dokusu
    static Texture3D NoiseTexture()
    {
        const string path = GeneratedDir + "/Noise3D.asset";
        byte[] raw = File.ReadAllBytes("Assets/Textures/Noise3D.bytes");
        Texture3D t = new Texture3D(64, 64, 64, TextureFormat.RG16, false);
        t.wrapMode = TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Bilinear;
        t.SetPixelData(raw, 0);
        t.Apply(false, false);
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(t, path);
        return t;
    }

    // ---------- Sahne ----------
    static Atmosphere BuildLighting(Level level)
    {
        GameObject go = new GameObject("Güneş");
        Light l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.shadows = LightShadows.Soft;
        l.shadowStrength = 0.82f;
        l.shadowBias = 0.04f;
        l.shadowNormalBias = 0.3f;
        go.transform.rotation = Quaternion.Euler(40f, -35f, 0f);

        Material sky = NewMaterial("Sky", "SwertQ/Gokyuzu");
        RenderSettings.skybox = sky;
        RenderSettings.sun = l;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.fog = false;          // sis son işlemde, yüksekliğe göre hesaplanır

        // Gece yanan renkli lambalar: her parkurun başı ve sonu
        Transform root = new GameObject("Lambalar").transform;
        List<Light> lamps = new List<Light>();
        foreach (Point p in level.points)
        {
            if (p.type == "Checkpoint") continue;
            GameObject lamp = new GameObject("Lamba " + p.course);
            lamp.transform.SetParent(root, false);
            lamp.transform.position = p.pos + Vector3.up * 2.9f;
            Light pl = lamp.AddComponent<Light>();
            pl.type = LightType.Point;
            pl.range = 12f;
            pl.color = p.type == "Finish" ? CourseColor("finish") : CourseColor(ColorKey(level, p.course));
            pl.shadows = LightShadows.None;
            pl.renderMode = LightRenderMode.ForcePixel;   // karo sınırında ışık kesilmesin
            pl.enabled = false;
            lamps.Add(pl);
        }

        Atmosphere air = new GameObject("Atmosfer").AddComponent<Atmosphere>();
        air.sun = l;
        air.sky = sky;
        air.noise = NoiseTexture();
        air.cloudShader = FindShader("Hidden/SwertQ/BulutHaritasi");
        air.lamps = lamps.ToArray();
        return air;
    }

    static string ColorKey(Level level, string course)
    {
        Item first = level.items.FirstOrDefault(i => i.name.StartsWith(course + "/"));
        return first != null ? first.mat : "grey";
    }

    static void BuildLevel(Level level)
    {
        Transform root = new GameObject("Harita").transform;
        Dictionary<string, Transform> groups = new Dictionary<string, Transform>();
        Dictionary<string, Material> materials = new Dictionary<string, Material>();

        foreach (Item it in level.items)
        {
            string group = it.name.Split('/')[0];
            Transform parent;
            if (!groups.TryGetValue(group, out parent))
            {
                parent = new GameObject(group).transform;
                parent.SetParent(root, false);
                groups[group] = parent;
            }
            Material mat;
            if (!materials.TryGetValue(it.mat, out mat))
            {
                mat = CourseMaterial(it.mat);
                materials[it.mat] = mat;
            }

            GameObject go = new GameObject(it.name.Substring(it.name.IndexOf('/') + 1));
            go.transform.SetParent(parent, false);
            go.transform.position = it.pos;
            go.transform.rotation = Quaternion.Euler(it.rot);
            if (it.mat == "ground") GroundTiles(go.transform, it.size, mat);
            else
            {
                go.AddComponent<MeshFilter>().sharedMesh = BoxMesh(it.size);
                go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            }
            if (!it.ghost && it.mat != "ground" && it.period <= 0f && Mathf.Abs(it.spin) < 0.01f)
                AddPrim(it.pos, Quaternion.Euler(it.rot), it.size * 0.5f, 0f, CourseColor(it.mat).linear * (it.mat == "wall" || it.mat == "rock" ? 0.62f : 0.8f), it.mat == "wall" || it.mat == "rock" ? 0f : 0.35f);
            if (!it.ghost) go.AddComponent<BoxCollider>().size = it.size;
            if (it.climb) go.AddComponent<ClimbWall>();

            if (it.period > 0f || Mathf.Abs(it.spin) > 0f)
            {
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                MovingPlatform mp = go.AddComponent<MovingPlatform>();
                mp.travel = it.travel;
                mp.period = it.period > 0f ? it.period : 4f;
                mp.phase = it.phase;
                mp.spin = it.spin;
            }
            else
            {
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            }
        }

        Transform points = new GameObject("Noktalar").transform;
        points.SetParent(root, false);
        foreach (Point p in level.points)
        {
            GameObject go = new GameObject(p.course + " " + p.type);
            go.transform.SetParent(points, false);
            go.transform.SetPositionAndRotation(p.pos, Quaternion.Euler(0f, p.yaw, 0f));
            go.layer = PlayerLayer;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = p.size;
            box.center = new Vector3(0f, p.size.y * 0.5f, 0f);
            CoursePoint cp = go.AddComponent<CoursePoint>();
            cp.courseName = p.course;
            cp.type = (CoursePointType)Enum.Parse(typeof(CoursePointType), p.type);
        }

        Transform signs = new GameObject("Tabelalar").transform;
        signs.SetParent(root, false);
        foreach (Sign s in level.signs)
        {
            GameObject go = new GameObject(s.text, typeof(RectTransform), typeof(Canvas));
            go.transform.SetParent(signs, false);
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            RectTransform rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(800f, 150f);
            rt.localScale = Vector3.one * (s.height / 100f);
            rt.SetPositionAndRotation(s.pos, Quaternion.Euler(0f, s.yaw, 0f));
            // İki yüzlü: arkadan bakınca ters yazı görünmesin
            for (int side = 0; side < 2; side++)
            {
                Text t = NewText(go.transform, "Yazı", 90, TextAnchor.MiddleCenter);
                t.text = s.text;
                t.material = SignMaterial();
                Stretch((RectTransform)t.transform);
                t.transform.localRotation = Quaternion.Euler(0f, side * 180f, 0f);
            }
        }
    }

    /// Zemin karolara bölünür: her karo kendine en yakın lambaları alır, görünmeyen karo çizilmez.
    static void GroundTiles(Transform parent, Vector3 size, Material mat)
    {
        const float T = 8f;                 // 2 m'lik dokunun katı: ek yeri görünmez
        Mesh mesh = new Mesh { name = "Zemin karosu" };
        Vector3[] v = { new Vector3(0, 0, 0), new Vector3(0, 0, T), new Vector3(T, 0, T), new Vector3(T, 0, 0) };
        mesh.vertices = v;
        mesh.normals = Enumerable.Repeat(Vector3.up, 4).ToArray();
        mesh.uv = v.Select(p => new Vector2(p.x, p.z) * 0.5f).ToArray();
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        for (float x = -size.x / 2; x < size.x / 2 - 0.1f; x += T)
            for (float z = -size.z / 2; z < size.z / 2 - 0.1f; z += T)
            {
                GameObject g = new GameObject("Karo");
                g.transform.SetParent(parent, false);
                g.transform.localPosition = new Vector3(x, size.y / 2, z);
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                g.AddComponent<MeshRenderer>().sharedMaterial = mat;
            }
    }

    // ---------- Doğa ve kalıntılar ----------
    static Material StoneMaterial(string name, string set, Color color, float depth, float moss)
    {
        Material m = NewMaterial("Mat_" + name, "SwertQ/Arena");
        m.SetColor("_Color", color);
        m.SetTexture("_MainTex", Tex("Assets/Textures/" + set + "_M.png"));
        m.SetTexture("_BumpMap", Tex("Assets/Textures/" + set + "_N.png"));
        m.SetFloat("_Depth", depth);
        m.SetFloat("_Neon", 0f);
        m.SetFloat("_Wet", 0f);
        m.SetFloat("_Moss", moss);
        return m;
    }

    // ---------- Işın izleme için mesafe alanı ----------
    struct Prim { public Vector3 pos, half; public Quaternion inverse; public float round, glow; public Color color; public float reach; }
    static readonly List<Prim> prims = new List<Prim>();

    static void AddPrim(Vector3 pos, Quaternion rot, Vector3 half, float round, Color color, float glow)
    {
        prims.Add(new Prim { pos = pos, half = half - Vector3.one * round, inverse = Quaternion.Inverse(rot), round = round, color = color, glow = glow, reach = half.magnitude });
    }

    /// Modellerin kaba karşılığı: kutu, yuvarlatılmış kutu ve küre
    static void NaturePrims(string name, Matrix4x4 m, Quaternion q, float s)
    {
        Color marble = new Color(0.42f, 0.37f, 0.29f), stone = new Color(0.22f, 0.20f, 0.16f), leaf = new Color(0.075f, 0.13f, 0.025f), bark = new Color(0.09f, 0.06f, 0.04f);
        Action<Vector3, Vector3, float, Color, float> add = (c, h, r, col, g) => AddPrim(m.MultiplyPoint3x4(c), q, h * s, r * s, col, g);
        switch (name)
        {
            case "Sutun": add(new Vector3(0, 2.5f, 0), new Vector3(0.44f, 2.5f, 0.44f), 0.3f, marble, 0); add(new Vector3(0, 4.85f, 0), new Vector3(0.64f, 0.18f, 0.64f), 0, marble, 0); break;
            case "SutunKirik": add(new Vector3(0, 1.2f, 0), new Vector3(0.44f, 1.2f, 0.44f), 0.3f, marble, 0); break;
            case "Kemer":
                foreach (float x in new[] { -1.9f, 1.9f }) add(new Vector3(x, 1.85f, 0), new Vector3(0.5f, 1.85f, 0.5f), 0, marble, 0);
                for (int i = 0; i < 11; i++)
                {
                    float a = Mathf.PI * (i + 0.5f) / 11f;
                    if (i != 6 && i != 7) add(new Vector3(-1.9f * Mathf.Cos(a), 3.62f + 1.9f * Mathf.Sin(a), 0), new Vector3(0.36f, 0.36f, 0.48f), 0.1f, marble, 0);
                }
                break;
            case "Kaya1": add(new Vector3(0, 0.45f, 0), new Vector3(1.3f, 0.75f, 0.75f), 0.35f, stone, 0); break;
            case "Kaya2": add(new Vector3(0, 0.25f, 0), new Vector3(0.8f, 0.5f, 1.0f), 0.3f, stone, 0); break;
            case "Kaya3": add(new Vector3(0, 0.9f, 0), new Vector3(1.6f, 1.35f, 1.3f), 0.5f, stone, 0); break;
            case "Moloz": add(new Vector3(0, 0.2f, 0), new Vector3(0.75f, 0.35f, 0.75f), 0.2f, stone, 0); break;
            case "Fener": add(new Vector3(0, 0.25f, 0), new Vector3(0.3f, 0.3f, 0.3f), 0, stone, 0); break;
            case "Agac1Govde": case "Agac2Govde": add(new Vector3(0, 1.6f, 0), new Vector3(0.2f, 1.7f, 0.2f), 0.1f, bark, 0); break;
            case "Agac1Yaprak": add(new Vector3(0, 4.6f, 0), new Vector3(2.6f, 1.9f, 2.1f), 1.6f, leaf, 0); break;
            case "Agac2Yaprak": add(new Vector3(0, 4.9f, 0), new Vector3(2.0f, 2.2f, 2.2f), 1.7f, leaf, 0); break;
        }
    }

    static float Distance(Prim p, Vector3 w)
    {
        Vector3 q = p.inverse * (w - p.pos);
        q = new Vector3(Mathf.Abs(q.x) - p.half.x, Mathf.Abs(q.y) - p.half.y, Mathf.Abs(q.z) - p.half.z);
        return Vector3.Max(q, Vector3.zero).magnitude + Mathf.Min(0f, Mathf.Max(q.x, Mathf.Max(q.y, q.z))) - p.round;
    }

    static void BakeField(Lumen lumen)
    {
        const int NX = 328, NY = 40, NZ = 328;
        Vector3 size = new Vector3(114.8f, 14f, 114.8f), min = new Vector3(-57.4f, -0.1f, -57.4f);
        const float Band = 3f;
        float[] d = new float[NX * NY * NZ];
        int[] id = new int[d.Length];
        for (int i = 0; i < d.Length; i++) { d[i] = Band; id[i] = -1; }
        Vector3 cell = new Vector3(size.x / NX, size.y / NY, size.z / NZ);
        for (int n = 0; n < prims.Count; n++)
        {
            Prim p = prims[n];
            // Uzun duvarda bile yalnızca gereken hücreleri gez
            Vector3 ext = Vector3.zero;
            Quaternion rot = Quaternion.Inverse(p.inverse);
            for (int a = 0; a < 3; a++)
            {
                Vector3 axis = rot * (a == 0 ? Vector3.right : a == 1 ? Vector3.up : Vector3.forward) * (p.half[a] + p.round);
                ext += new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z));
            }
            ext += Vector3.one * Band;
            Vector3 lo = p.pos - ext - min, hi = p.pos + ext - min;
            int x0 = Mathf.Max(0, (int)(lo.x / cell.x)), x1 = Mathf.Min(NX - 1, (int)(hi.x / cell.x)), y0 = Mathf.Max(0, (int)(lo.y / cell.y)), y1 = Mathf.Min(NY - 1, (int)(hi.y / cell.y)), z0 = Mathf.Max(0, (int)(lo.z / cell.z)), z1 = Mathf.Min(NZ - 1, (int)(hi.z / cell.z));
            for (int z = z0; z <= z1; z++) for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                int k = x + NX * (y + NY * z);
                float v = Distance(p, min + new Vector3((x + 0.5f) * cell.x, (y + 0.5f) * cell.y, (z + 0.5f) * cell.z));
                if (v < d[k]) { d[k] = v; id[k] = n; }
            }
        }
        byte[] raw = new byte[d.Length];
        for (int i = 0; i < d.Length; i++) raw[i] = (byte)Mathf.RoundToInt(Mathf.Clamp01((d[i] + 1f) / 4f) * 255f);
        Color32[] col = new Color32[NX / 2 * (NY / 2) * (NZ / 2)];
        for (int z = 0; z < NZ / 2; z++) for (int y = 0; y < NY / 2; y++) for (int x = 0; x < NX / 2; x++)
        {
            float best = 1e9f;
            int from = -1;
            for (int c = 0; c < 8; c++)
            {
                int k = x * 2 + (c & 1) + NX * (y * 2 + (c >> 1 & 1) + NY * (z * 2 + (c >> 2 & 1)));
                if (id[k] >= 0 && d[k] < best) { best = d[k]; from = id[k]; }
            }
            if (from < 0) continue;
            Color a = prims[from].color;    // karekök: koyu renkte hassasiyet
            col[x + NX / 2 * (y + NY / 2 * z)] = new Color(Mathf.Sqrt(a.r), Mathf.Sqrt(a.g), Mathf.Sqrt(a.b), prims[from].glow);
        }
        lumen.field = SaveVolume("SahneSDF", NX, NY, NZ, TextureFormat.R8, t => t.SetPixelData(raw, 0));
        lumen.fieldColor = SaveVolume("SahneRenk", NX / 2, NY / 2, NZ / 2, TextureFormat.RGBA32, t => t.SetPixels32(col));
        lumen.fieldMin = min;
        lumen.fieldSize = size;
        Debug.Log("Mesafe alanı: " + prims.Count + " parça");
    }

    static Texture3D SaveVolume(string name, int x, int y, int z, TextureFormat f, Action<Texture3D> fill)
    {
        string path = GeneratedDir + "/" + name + ".asset";
        Texture3D t = new Texture3D(x, y, z, f, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        fill(t);
        t.Apply(false, true);
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(t, path);
        return t;
    }

    static void BuildNature(Level level, Atmosphere air)
    {
        GameObject kit = AssetDatabase.LoadAssetAtPath<GameObject>(NaturePath);
        if (kit == null) { Problem("Model bulunamadı: " + NaturePath); return; }
        System.Random rnd = new System.Random(11);
        Func<float, float, float> R = (a, b) => a + (float)rnd.NextDouble() * (b - a);
        Transform root = new GameObject("Doğa").transform;

        Material stone = StoneMaterial("Tas", "Tas", new Color(0.66f, 0.62f, 0.56f), 0.05f, 0.85f);
        Material marble = StoneMaterial("Mermer", "Tas", new Color(0.86f, 0.81f, 0.72f), 0.03f, 0.55f);
        Material bark = StoneMaterial("Kabuk", "Kabuk", new Color(0.55f, 0.42f, 0.31f), 0.05f, 0.5f);
        Material iron = StoneMaterial("Demir", "Tas", new Color(0.16f, 0.16f, 0.17f), 0f, 0f);
        Material glass = NewMaterial("Mat_FenerCam", "SwertQ/Isik");
        glass.SetColor("_Color", new Color(1f, 0.58f, 0.22f));
        Material leaves = NewMaterial("Mat_Yaprak", "SwertQ/Yaprak");
        leaves.SetTexture("_MainTex", Tex("Assets/Textures/Yaprak.png"));
        leaves.SetColor("_Color", new Color(1.15f, 1.15f, 0.8f));
        leaves.SetColor("_Tip", new Color(1.7f, 1.45f, 0.7f));
        leaves.SetFloat("_Wind", 0.09f);
        Material grass = NewMaterial("Mat_Cimen", "SwertQ/Yaprak");
        grass.SetColor("_Color", new Color(0.05f, 0.085f, 0.02f));
        grass.SetColor("_Tip", new Color(0.34f, 0.44f, 0.12f));
        grass.SetFloat("_Wind", 0.10f);
        grass.SetFloat("_Grass", 1f);
        grass.SetFloat("_Cutoff", 0.1f);

        // Parkurların üstüne ve koşu hatlarına bir şey koyma
        Func<Vector3, float, bool> free = (p, r) =>
        {
            if (p.magnitude < 6f + r || Mathf.Abs(p.x) > 55f - r * 0.4f || Mathf.Abs(p.z) > 55f - r * 0.4f) return false;
            foreach (float yaw in new[] { 0f, 45f, 90f, 180f, 270f })
            {
                Vector3 d = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                float along = Vector3.Dot(p, d);
                if (along > 0f && along < 47f && (p - d * along).magnitude < 3.2f + r) return false;
            }
            foreach (Item it in level.items)
            {
                if (it.mat == "ground") continue;
                for (int k = 0; k < (it.period > 0f ? 5 : 1); k++)
                {
                    Vector3 q = Quaternion.Inverse(Quaternion.Euler(0f, it.rot.y, 0f)) * (p - it.pos - it.travel * (k / 4f));
                    float dx = Mathf.Max(0f, Mathf.Abs(q.x) - it.size.x / 2), dz = Mathf.Max(0f, Mathf.Abs(q.z) - it.size.z / 2);
                    if (dx * dx + dz * dz < (r + 1.3f) * (r + 1.3f) && !it.name.Contains("Duvar")) return false;
                }
            }
            return true;
        };

        List<Vector4> placed = new List<Vector4>();
        Func<string, Vector3, float, float, Material, bool, GameObject> put = (name, pos, yaw, scale, mat, solid) =>
        {
            Transform src = kit.transform.Find(name);
            if (src == null) { Problem("Model parçası bulunamadı: " + name); return null; }
            GameObject holder = new GameObject(name);
            holder.transform.SetParent(root, false);
            holder.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            holder.transform.localScale = Vector3.one * scale;
            GameObject g = new GameObject("Model");
            g.transform.SetParent(holder.transform, false);
            g.transform.localRotation = src.localRotation;
            g.transform.localScale = src.localScale;
            Mesh mesh = src.GetComponent<MeshFilter>().sharedMesh;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (solid) g.AddComponent<MeshCollider>().sharedMesh = mesh;
            GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
            NaturePrims(name, Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale), Quaternion.Euler(0f, yaw, 0f), scale);
            return holder;
        };
        Action<Vector3, float> mark = (p, r) => placed.Add(new Vector4(p.x, p.y, p.z, r));
        Func<Vector3, float, bool> open = (p, r) => free(p, r) && placed.All(q => (new Vector3(q.x, 0f, q.z) - new Vector3(p.x, 0f, p.z)).magnitude > r + q.w);
        Func<float, float, Vector3> polar = (angle, radius) => Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;

        // Tapınak kalıntısı: merkezin çevresinde sütunlar ve fenerler
        List<Light> lamps = new List<Light>(air.lamps);
        for (int i = 0; i < 8; i++)
        {
            float a = 22.5f + 45f * i;
            Vector3 p = polar(a, 13.5f);
            if (open(p, 0.7f)) { put(i % 3 == 1 ? "SutunKirik" : "Sutun", p, R(0, 360), 1f, marble, true); mark(p, 0.9f); }
            p = polar(a, 20f);
            if (open(p, 0.4f))
            {
                float yaw = R(0, 360);
                put("Fener", p, yaw, 1f, iron, true);
                put("FenerCam", p, yaw, 1f, glass, false);
                mark(p, 0.5f);
                GameObject lamp = new GameObject("Fener ışığı");
                lamp.transform.SetParent(root, false);
                lamp.transform.position = p + Vector3.up * 3.0f;
                Light l = lamp.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = 10f;
                l.color = new Color(1f, 0.55f, 0.22f);
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.ForcePixel;
                l.enabled = false;
                lamps.Add(l);
            }
            p = polar(a, 28f);
            if (i % 2 == 0 && open(p, 2.4f)) { put("Kemer", p, a, 1.15f, marble, true); mark(p, 2.6f); }
            else if (open(p, 1f)) { put("Sutun", p, 0f, 1.1f, marble, true); mark(p, 1f); }
        }
        air.lamps = lamps.ToArray();

        // Ağaçlar: duvar boyunca ve içeride seyrek
        List<Vector3> trees = new List<Vector3>();
        for (float t = -48f; t <= 48f; t += 10.5f)
            foreach (int side in new[] { 0, 1, 2, 3 })
                trees.Add(Quaternion.Euler(0f, side * 90f, 0f) * new Vector3(t + R(-2.5f, 2.5f), 0f, R(47.5f, 51.5f)));
        for (int i = 0; i < 22; i++) trees.Add(polar(R(0, 360), R(22f, 44f)));
        foreach (Vector3 p in trees)
        {
            if (!open(p, 1.6f)) continue;
            string kind = rnd.Next(2) == 0 ? "Agac1" : "Agac2";
            float yaw = R(0, 360), scale = R(0.95f, 1.5f);
            put(kind + "Govde", p, yaw, scale, bark, true);
            put(kind + "Yaprak", p, yaw, scale, leaves, false);
            mark(p, 1.6f);
        }
        // Kayalar ve moloz
        for (int i = 0; i < 130 && placed.Count < 110; i++)
        {
            Vector3 p = i % 3 == 0 ? polar(R(0, 360), R(15f, 34f)) : new Vector3(R(-53f, 53f), 0f, R(-53f, 53f));
            string kind = new[] { "Kaya1", "Kaya2", "Kaya3", "Moloz", "Kaya2" }[rnd.Next(5)];
            float scale = R(0.65f, 1.25f), r = (kind == "Kaya3" ? 2.1f : 1.4f) * scale;
            if (!open(p, r)) continue;
            put(kind, p, R(0, 360), scale, stone, true);
            mark(p, r);
        }

        // Çimen: nesnelerin dibinde, duvar kenarında ve öbek öbek
        List<Vector3> tufts = new List<Vector3>();
        foreach (Vector4 q in placed)
            for (int k = 0; k < 20; k++) tufts.Add(new Vector3(q.x, 0f, q.z) + polar(R(0, 360), q.w * R(0.55f, 1.35f) + 0.12f));
        for (int k = 0; k < 9000; k++)
        {
            Vector3 p = new Vector3(R(-55.5f, 55.5f), 0f, R(-55.5f, 55.5f));
            float edge = Mathf.InverseLerp(47f, 55f, Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z)));
            float patch = Mathf.PerlinNoise(p.x * 0.13f + 40f, p.z * 0.13f + 11f) * 0.7f + Mathf.PerlinNoise(p.x * 0.5f, p.z * 0.5f) * 0.3f;
            if (patch + edge * 0.45f > 0.66f) tufts.Add(p);
        }
        Dictionary<int, List<CombineInstance>> chunks = new Dictionary<int, List<CombineInstance>>();
        Transform[] kinds = { kit.transform.Find("Ot1"), kit.transform.Find("Ot2") };
        foreach (Vector3 p in tufts)
        {
            if (Mathf.Abs(p.x) > 55.8f || Mathf.Abs(p.z) > 55.8f || p.magnitude < 4f) continue;
            bool blocked = false;
            foreach (Item it in level.items)
            {
                if (it.mat == "ground" || it.pos.y - it.size.y / 2 > 0.6f) continue;
                Vector3 q = Quaternion.Inverse(Quaternion.Euler(it.rot)) * (p - new Vector3(it.pos.x, 0f, it.pos.z));
                if (Mathf.Abs(q.x) < it.size.x / 2 + 0.05f && Mathf.Abs(q.z) < it.size.z / 2 + 0.05f) { blocked = true; break; }
            }
            if (blocked) continue;
            Transform src = kinds[rnd.Next(3) == 0 ? 1 : 0];
            int key = Mathf.FloorToInt((p.x + 56f) / 14f) * 100 + Mathf.FloorToInt((p.z + 56f) / 14f);
            if (!chunks.ContainsKey(key)) chunks[key] = new List<CombineInstance>();
            chunks[key].Add(new CombineInstance
            {
                mesh = src.GetComponent<MeshFilter>().sharedMesh,
                transform = Matrix4x4.TRS(p, Quaternion.Euler(0f, R(0, 360), 0f), Vector3.one * R(0.7f, 1.35f)) * Matrix4x4.TRS(Vector3.zero, src.localRotation, src.localScale)
            });
        }
        foreach (KeyValuePair<int, List<CombineInstance>> c in chunks)
        {
            Mesh m = new Mesh { name = "Çimen", indexFormat = IndexFormat.UInt32 };
            m.CombineMeshes(c.Value.ToArray(), true, true);
            GameObject g = new GameObject("Çimen " + c.Key);
            g.transform.SetParent(root, false);
            g.layer = 1;
            g.AddComponent<MeshFilter>().sharedMesh = m;
            MeshRenderer mr = g.AddComponent<MeshRenderer>();
            mr.sharedMaterial = grass;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }
        Debug.Log("Doğa: " + placed.Count + " nesne, " + chunks.Sum(c => c.Value.Count) + " çimen öbeği");
    }

    /// Doku ölçeği her kutuda aynı kalsın diye UV'leri metreyle hesaplanan kutu (1 tekrar = 2 m).
    static Mesh BoxMesh(Vector3 size)
    {
        Vector3[] normals = { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
        List<Vector3> v = new List<Vector3>();
        List<Vector3> n = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<Vector4> edge = new List<Vector4>();   // yüzdeki konum ve yarı boyut: kenar aşınması için
        List<int> tri = new List<int>();
        Vector3 h = size * 0.5f;
        foreach (Vector3 normal in normals)
        {
            Vector3 a = Mathf.Abs(normal.y) > 0.5f ? Vector3.right : Vector3.Cross(Vector3.up, normal);
            Vector3 b = Vector3.Cross(normal, a);
            float ha = Mathf.Abs(a.x) * h.x + Mathf.Abs(a.y) * h.y + Mathf.Abs(a.z) * h.z;
            float hb = Mathf.Abs(b.x) * h.x + Mathf.Abs(b.y) * h.y + Mathf.Abs(b.z) * h.z;
            float hn = Mathf.Abs(normal.x) * h.x + Mathf.Abs(normal.y) * h.y + Mathf.Abs(normal.z) * h.z;
            int i = v.Count;
            float[] sa = { -1f, 1f, 1f, -1f };
            float[] sb = { -1f, -1f, 1f, 1f };
            for (int k = 0; k < 4; k++)
            {
                v.Add(normal * hn + a * (ha * sa[k]) + b * (hb * sb[k]));
                n.Add(normal);
                uv.Add(new Vector2(ha * sa[k], hb * sb[k]) * 0.5f);
                edge.Add(new Vector4(ha * sa[k], hb * sb[k], ha, hb));
            }
            tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        Mesh m = new Mesh { name = "Kutu" };
        m.SetVertices(v);
        m.SetNormals(n);
        m.SetUVs(0, uv);
        m.SetUVs(1, edge);
        m.SetTriangles(tri, 0);
        m.RecalculateTangents();
        m.RecalculateBounds();
        return m;
    }

    // ---------- Oyuncu ----------
    static PlayerMotor BuildPlayer(Level level)
    {
        GameObject go = new GameObject("Oyuncu");
        go.tag = "Player";
        go.layer = PlayerLayer;
        go.transform.position = new Vector3(0f, 0.05f, 0f);

        CharacterController cc = go.AddComponent<CharacterController>();
        cc.height = 1.7f;
        cc.radius = 0.28f;
        cc.center = new Vector3(0f, 0.88f, 0f);
        cc.skinWidth = 0.03f;
        cc.stepOffset = 0.35f;
        cc.slopeLimit = 50f;
        cc.minMoveDistance = 0f;

        PlayerMotor motor = go.AddComponent<PlayerMotor>();
        motor.walkSpeed = level.walkSpeed;
        motor.runSpeed = level.runSpeed;
        motor.sprintSpeed = level.sprintSpeed;
        GameObject pivot = new GameObject("Gövde");
        pivot.transform.SetParent(go.transform, false);
        motor.visual = pivot.transform;

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (prefab != null)
        {
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            model.transform.SetParent(pivot.transform, false);
            model.name = "Model";
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PlayerLayer;
            Material hero = HeroMaterial();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = hero;
                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                if (smr != null)
                {
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = false;
                    // Güvenlik: içe aktarma ölçeği beklenmedikse modeli 1.7 m civarına getir
                    float h = Mathf.Max(smr.bounds.size.x, smr.bounds.size.y, smr.bounds.size.z);
                    if (h > 5f || (h > 0f && h < 0.6f)) model.transform.localScale *= 1.75f / h;
                }
            }
            Animator anim = model.GetComponent<Animator>();
            if (anim == null) anim = model.AddComponent<Animator>();
            anim.runtimeAnimatorController = BuildAnimator(level);
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            motor.animator = anim;
            model.AddComponent<BodyIK>().motor = motor;
        }
        return motor;
    }

    static AnimatorController BuildAnimator(Level level)
    {
        string path = GeneratedDir + "/Heroine.controller";
        AssetDatabase.DeleteAsset(path);
        AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(path);
        ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
        ctrl.AddParameter(new AnimatorControllerParameter { name = "Rate", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
        foreach (string n in new[] { "JumpTime", "AirMove", "ActionTime", "ClimbSide" })
            ctrl.AddParameter(n, AnimatorControllerParameterType.Float);

        AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview__")).ToArray();
        Func<string, AnimationClip> clip = delegate (string n)
        {
            AnimationClip found = clips.FirstOrDefault(c => c.name == n);
            if (found == null) Problem("Animasyon bulunamadı: " + n);
            return found;
        };

        BlendTree tree;
        AnimatorState loco = ctrl.CreateBlendTreeInController("Locomotion", out tree, 0);
        Blend(tree, "Speed", clip("Idle"), 0f, clip("Walk"), level.walkSpeed, clip("Run"), level.runSpeed, clip("Sprint"), level.sprintSpeed);
        loco.speedParameter = "Rate";
        loco.speedParameterActive = true;

        AnimatorState air = ctrl.CreateBlendTreeInController("Air", out tree, 0);
        Blend(tree, "AirMove", clip("AirStand"), 0f, clip("AirRun"), 1f);
        TimedBy(air, "JumpTime");            // havadaki poz dikey hızla ilerler

        AnimatorState climb = ctrl.CreateBlendTreeInController("Climb", out tree, 0);
        Blend(tree, "ClimbSide", clip("ClimbUp"), 0f, clip("ClimbSide"), 1f);
        TimedBy(climb, "ActionTime");        // tırmanma pozu alınan yolla ilerler

        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        foreach (string n in new[] { "Land", "Slide", "Hang" }) sm.AddState(n).motion = clip(n);
        foreach (string n in new[] { "Roll", "Vault", "Mantle" })
        {
            AnimatorState st = sm.AddState(n);
            st.motion = clip(n);
            TimedBy(st, "ActionTime");
        }
        sm.defaultState = loco;
        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    static void TimedBy(AnimatorState state, string parameter)
    {
        state.timeParameter = parameter;
        state.timeParameterActive = true;
    }

    static void Blend(BlendTree tree, string parameter, params object[] motionAndThreshold)
    {
        tree.blendType = BlendTreeType.Simple1D;
        tree.blendParameter = parameter;
        tree.useAutomaticThresholds = false;
        for (int i = 0; i < motionAndThreshold.Length; i += 2)
            tree.AddChild((Motion)motionAndThreshold[i], (float)motionAndThreshold[i + 1]);
    }

    static void BuildCamera(PlayerMotor player, Atmosphere air)
    {
        GameObject go = new GameObject("Kamera", typeof(Camera), typeof(AudioListener));
        go.tag = "MainCamera";
        Camera cam = go.GetComponent<Camera>();
        cam.fieldOfView = 58f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 200f;
        ThirdPersonCamera tpc = go.AddComponent<ThirdPersonCamera>();
        tpc.target = player;
        tpc.obstacles = ~(1 << PlayerLayer);
        go.transform.SetPositionAndRotation(new Vector3(0f, 2.7f, -4.4f), Quaternion.Euler(16f, 0f, 0f));
        player.cameraTransform = go.transform;
        PostEffects post = go.AddComponent<PostEffects>();
        post.shader = FindShader("Hidden/SwertQ/SonIslem");
        post.atmosphere = air;
        post.hero = player.transform;
        air.hero = player.transform;
        Lumen lumen = go.AddComponent<Lumen>();
        lumen.shader = FindShader("Hidden/SwertQ/Lumen");
        lumen.atmosphere = air;
        lumen.post = post;
        lumen.hero = player.transform;
        BakeField(lumen);
    }

    // ---------- Arayüz ----------
    static void BuildInterface(PlayerMotor player)
    {
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        GameObject canvasGo = new GameObject("Arayüz", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;

        Sprite circle = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Textures/UICircle.png");
        Sprite ringSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Textures/UIRing.png");
        Sprite arrow = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Textures/UIArrow.png");

        // Kamera alanı: tüm ekran, en arkada
        Image look = NewImage(canvasGo.transform, "Kamera Alanı", null, new Color(0f, 0f, 0f, 0f), true);
        Stretch(look.rectTransform);
        look.gameObject.AddComponent<TouchControls>().type = TouchControlType.Look;

        GameObject safeGo = new GameObject("Güvenli Alan", typeof(RectTransform));
        safeGo.transform.SetParent(canvasGo.transform, false);
        Stretch((RectTransform)safeGo.transform);
        safeGo.AddComponent<SafeArea>();
        Transform safe = safeGo.transform;

        // Joystick: ekranın sol %42'si
        Image stickArea = NewImage(safe, "Joystick Alanı", null, new Color(0f, 0f, 0f, 0f), true);
        stickArea.rectTransform.anchorMin = Vector2.zero;
        stickArea.rectTransform.anchorMax = new Vector2(0.42f, 0.75f);
        stickArea.rectTransform.offsetMin = Vector2.zero;
        stickArea.rectTransform.offsetMax = Vector2.zero;
        Image ring = NewImage(stickArea.transform, "Halka", ringSprite, new Color(1f, 1f, 1f, 0.55f), false);
        Place(ring.rectTransform, Vector2.zero, new Vector2(270f, 250f), new Vector2(320f, 320f));
        Image knob = NewImage(ring.transform, "Topuz", circle, new Color(1f, 1f, 1f, 0.75f), false);
        Place(knob.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(140f, 140f));
        TouchControls stick = stickArea.gameObject.AddComponent<TouchControls>();
        stick.type = TouchControlType.Joystick;
        stick.ring = ring.rectTransform;
        stick.knob = knob.rectTransform;

        // Zıplama
        Image jump = NewImage(safe, "Zıpla", circle, new Color(1f, 1f, 1f, 0.35f), true);
        Place(jump.rectTransform, new Vector2(1f, 0f), new Vector2(-210f, 210f), new Vector2(230f, 230f));
        jump.gameObject.AddComponent<TouchControls>().type = TouchControlType.Jump;
        Image icon = NewImage(jump.transform, "Ok", arrow, Color.white, false);
        Place(icon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(110f, 110f));

        // Kayma / takla
        Image slide = NewImage(safe, "Kay", circle, new Color(1f, 1f, 1f, 0.28f), true);
        Place(slide.rectTransform, new Vector2(1f, 0f), new Vector2(-440f, 150f), new Vector2(170f, 170f));
        slide.gameObject.AddComponent<TouchControls>().type = TouchControlType.Slide;
        Image slideIcon = NewImage(slide.transform, "Ok", arrow, Color.white, false);
        Place(slideIcon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(80f, 80f));
        slideIcon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 180f);

        // Yazılar
        Text timer = NewText(safe, "Süre", 54, TextAnchor.UpperCenter);
        Place(timer.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -65f), new Vector2(900f, 80f));
        Text message = NewText(safe, "Mesaj", 72, TextAnchor.MiddleCenter);
        Place(message.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -230f), new Vector2(1300f, 200f));

        CourseHUD hud = canvasGo.AddComponent<CourseHUD>();
        hud.player = player;
        hud.timerText = timer;
        hud.messageText = message;

        Button retry = NewButton(safe, "Kayıt noktası", new Vector2(-190f, -70f));
        UnityEventTools.AddPersistentListener(retry.onClick, hud.OnRetry);
        Button gfx = NewButton(safe, "Grafik: Ultra", new Vector2(-870f, -70f));
        hud.graphicsText = gfx.GetComponentInChildren<Text>();
        hud.post = Camera.main.GetComponent<PostEffects>();
        UnityEventTools.AddPersistentListener(gfx.onClick, hud.OnGraphics);
        Button home = NewButton(safe, "Merkez", new Vector2(-530f, -70f));
        UnityEventTools.AddPersistentListener(home.onClick, hud.OnHome);
    }

    static Button NewButton(Transform parent, string label, Vector2 position)
    {
        Image bg = NewImage(parent, label, null, new Color(0f, 0f, 0f, 0.45f), true);
        Place(bg.rectTransform, Vector2.one, position, new Vector2(320f, 90f));
        Button b = bg.gameObject.AddComponent<Button>();
        b.targetGraphic = bg;
        Navigation nav = b.navigation;
        nav.mode = Navigation.Mode.None;     // Boşluk tuşu düğmeyi tetiklemesin
        b.navigation = nav;
        Text t = NewText(bg.transform, "Yazı", 38, TextAnchor.MiddleCenter);
        t.text = label;
        Stretch(t.rectTransform);
        return b;
    }

    static Image NewImage(Transform parent, string name, Sprite sprite, Color color, bool raycast)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        Image img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = raycast;
        return img;
    }

    static Text NewText(Transform parent, string name, int size, TextAnchor anchor)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(Shadow));
        go.transform.SetParent(parent, false);
        Text t = go.GetComponent<Text>();
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.fontStyle = FontStyle.Bold;
        t.alignment = anchor;
        t.color = Color.white;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        go.GetComponent<Shadow>().effectDistance = new Vector2(3f, -3f);
        return t;
    }

    static void Stretch(RectTransform t)
    {
        t.anchorMin = Vector2.zero;
        t.anchorMax = Vector2.one;
        t.offsetMin = Vector2.zero;
        t.offsetMax = Vector2.zero;
    }

    static void Place(RectTransform t, Vector2 anchor, Vector2 position, Vector2 size)
    {
        t.anchorMin = anchor;
        t.anchorMax = anchor;
        t.pivot = new Vector2(0.5f, 0.5f);
        t.anchoredPosition = position;
        t.sizeDelta = size;
    }
}
