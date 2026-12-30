using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Events;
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
        public float walkSpeed = 1.6f, runSpeed = 5.2f;            // oyundaki hız (m/sn)
        public float walkClipSpeed = 1.32f, runClipSpeed = 4.28f;  // kliplerin doğal hızı
        public Item[] items;
        public Point[] points;
        public Sign[] signs;
    }
    [Serializable] class Item
    {
        public string name, mat;
        public Vector3 pos, size, rot, travel;
        public float period, phase, spin;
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

        ImportTexture("Assets/Textures/Grid.png", TextureImporterType.Default, true, 512);
        ImportTexture("Assets/Textures/UICircle.png", TextureImporterType.Sprite, true, 256);
        ImportTexture("Assets/Textures/UIRing.png", TextureImporterType.Sprite, true, 256);
        ImportTexture("Assets/Textures/UIArrow.png", TextureImporterType.Sprite, true, 128);
        ImportTexture("Assets/Character/Heroine_Color.png", TextureImporterType.Default, true, 2048);
        ImportTexture("Assets/Character/Heroine_Metallic.png", TextureImporterType.Default, false, 1024);
        ImportTexture("Assets/Character/Heroine_Normal.png", TextureImporterType.NormalMap, false, 1024);
        ImportModel();

        Level level = JsonUtility.FromJson<Level>(File.ReadAllText("Assets/Level/level.json"));

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        BuildLighting();
        BuildLevel(level);
        PlayerMotor player = BuildPlayer(level);
        BuildCamera(player);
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
            ti.anisoLevel = 4;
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
        mi.SaveAndReimport();

        ModelImporterClipAnimation[] clips = mi.defaultClipAnimations;
        foreach (ModelImporterClipAnimation c in clips)
        {
            c.name = c.takeName.Substring(c.takeName.LastIndexOf('|') + 1);
            c.loopTime = c.name == "Idle" || c.name == "Walk" || c.name == "Run";
        }
        mi.clipAnimations = clips;
        mi.SaveAndReimport();
    }

    // ---------- Malzemeler ----------
    static bool ScriptablePipeline { get { return GraphicsSettings.currentRenderPipeline != null; } }

    static Material NewMaterial(string name)
    {
        string path = GeneratedDir + "/" + name + ".mat";
        Shader shader = Shader.Find(ScriptablePipeline ? "Universal Render Pipeline/Lit" : "Standard");
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        return m;
    }

    static void SetBase(Material m, Color color, Texture texture)
    {
        m.SetColor(ScriptablePipeline ? "_BaseColor" : "_Color", color);
        m.SetTexture(ScriptablePipeline ? "_BaseMap" : "_MainTex", texture);
    }

    static Material CourseMaterial(string key)
    {
        string hex;
        switch (key)
        {
            case "ground": hex = "#8C95A0"; break;
            case "wall": hex = "#5B6470"; break;
            case "green": hex = "#4FBF7A"; break;
            case "blue": hex = "#4A90E2"; break;
            case "orange": hex = "#F2994A"; break;
            case "red": hex = "#E05561"; break;
            case "finish": hex = "#F2D04A"; break;
            default: hex = "#C9CFD6"; break;
        }
        Color c;
        ColorUtility.TryParseHtmlString(hex, out c);
        Material m = NewMaterial("Mat_" + key);
        SetBase(m, c, AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Grid.png"));
        m.SetFloat(ScriptablePipeline ? "_Smoothness" : "_Glossiness", 0.15f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material HeroMaterial()
    {
        Material m = NewMaterial("Mat_Heroine");
        SetBase(m, Color.white, AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Character/Heroine_Color.png"));
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Character/Heroine_Normal.png"));
        m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Character/Heroine_Metallic.png"));
        m.EnableKeyword(ScriptablePipeline ? "_METALLICSPECGLOSSMAP" : "_METALLICGLOSSMAP");
        m.SetFloat(ScriptablePipeline ? "_Smoothness" : "_GlossMapScale", 0.8f);
        EditorUtility.SetDirty(m);
        return m;
    }

    // ---------- Sahne ----------
    static void BuildLighting()
    {
        GameObject go = new GameObject("Güneş");
        Light l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.color = new Color(1f, 0.96f, 0.88f);
        l.intensity = 1.25f;
        l.shadows = LightShadows.Soft;
        l.shadowStrength = 0.75f;
        go.transform.rotation = Quaternion.Euler(48f, -35f, 0f);

        Shader skyShader = Shader.Find("Skybox/Procedural");
        if (skyShader != null)
        {
            string path = GeneratedDir + "/Sky.mat";
            Material sky = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (sky == null)
            {
                sky = new Material(skyShader);
                AssetDatabase.CreateAsset(sky, path);
            }
            sky.SetFloat("_AtmosphereThickness", 0.7f);
            sky.SetFloat("_Exposure", 1.1f);
            sky.SetColor("_GroundColor", new Color(0.55f, 0.6f, 0.66f));
            RenderSettings.skybox = sky;
        }
        RenderSettings.sun = l;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.7f, 0.8f);
        RenderSettings.ambientEquatorColor = new Color(0.52f, 0.55f, 0.6f);
        RenderSettings.ambientGroundColor = new Color(0.35f, 0.35f, 0.37f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.7f, 0.78f, 0.86f);
        RenderSettings.fogStartDistance = 50f;
        RenderSettings.fogEndDistance = 140f;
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
            go.AddComponent<MeshFilter>().sharedMesh = BoxMesh(it.size);
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.AddComponent<BoxCollider>().size = it.size;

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
            Text t = NewText(go.transform, "Yazı", 90, TextAnchor.MiddleCenter);
            t.text = s.text;
            Stretch((RectTransform)t.transform);
        }
    }

    /// Doku ölçeği her kutuda aynı kalsın diye UV'leri metreyle hesaplanan kutu (1 tekrar = 2 m).
    static Mesh BoxMesh(Vector3 size)
    {
        Vector3[] normals = { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
        List<Vector3> v = new List<Vector3>();
        List<Vector3> n = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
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
            }
            tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        Mesh m = new Mesh { name = "Kutu" };
        m.SetVertices(v);
        m.SetNormals(n);
        m.SetUVs(0, uv);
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
        motor.animatedRunSpeed = level.runSpeed;

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (prefab != null)
        {
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            model.transform.SetParent(go.transform, false);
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
        ctrl.AddParameter("JumpTime", AnimatorControllerParameterType.Float);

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
        tree.blendType = BlendTreeType.Simple1D;
        tree.blendParameter = "Speed";
        tree.useAutomaticThresholds = false;
        tree.AddChild(clip("Idle"), 0f);
        tree.AddChild(clip("Walk"), level.walkSpeed);
        tree.AddChild(clip("Run"), level.runSpeed);
        // Klip temposunu oyun hızına oturt: ayaklar yerde kaymaz
        ChildMotion[] motions = tree.children;
        motions[1].timeScale = level.walkSpeed / level.walkClipSpeed;
        motions[2].timeScale = level.runSpeed / level.runClipSpeed;
        tree.children = motions;
        loco.speedParameter = "Rate";
        loco.speedParameterActive = true;

        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState air = sm.AddState("Air");
        air.motion = clip("JumpAir");
        air.timeParameter = "JumpTime";      // havadaki poz dikey hızla ilerler
        air.timeParameterActive = true;
        AnimatorState land = sm.AddState("Land");
        land.motion = clip("JumpLand");
        land.speed = 1.3f;
        sm.defaultState = loco;
        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    static void BuildCamera(PlayerMotor player)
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
