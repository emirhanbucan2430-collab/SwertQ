using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// CI testi: sahneyi kurar, oyunu gerçekten oynatır, parkurları bir botla bitirir ve görüntü kaydeder.
public static class PlayTest
{
    [Serializable] class Level { public Item[] items; public Point[] points; }
    [Serializable] class Item { public string name; public Vector3 pos, size, rot; }
    [Serializable] class Point { public string course, type; public Vector3 pos; public float yaw; }

    const string Out = "build/test";
    static readonly List<string> errors = new List<string>();
    static StreamWriter log;
    static IEnumerator<bool> script;
    static PlayerMotor player;
    static Camera cam;
    static Atmosphere air;
    static Level level;
    static float clock;
    static int lastFrame = -1;
    static double started, lastBeat, lastAsk;
    const double Limit = 15 * 60;

    public static void Run()
    {
        ParkurBuilder.PreExport();
        // CI'da ekran kartı yok: gökyüzü haritasını küçült
        UnityEngine.Object.FindFirstObjectByType<Atmosphere>().mapSize = 110;
        Directory.CreateDirectory(Out);
        log = new StreamWriter(Out + "/log.txt");
        level = JsonUtility.FromJson<Level>(File.ReadAllText("Assets/Level/level.json"));
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        Application.logMessageReceived += delegate (string m, string s, LogType t)
        {
            if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert) { errors.Add(m); Write("HATA " + m + " " + s.Split('\n')[0]); }
        };
        started = EditorApplication.timeSinceStartup;
        Write("oyun moduna giriliyor, " + SystemInfo.graphicsDeviceName + " " + SystemInfo.graphicsDeviceType);
        EditorApplication.update += Tick;
    }

    static void Write(string s) { s = string.Format("[{0:0}s k{1}] ", EditorApplication.timeSinceStartup - started, Time.frameCount) + s; log.WriteLine(s); log.Flush(); Console.WriteLine("BOT " + s); }

    static void Tick()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now - lastBeat > 20) { lastBeat = now; Write("nabız oynuyor=" + EditorApplication.isPlaying); }
        if (now - started > Limit) { Write("SÜRE DOLDU"); log.Close(); EditorApplication.update -= Tick; EditorApplication.Exit(0); return; }
        if (!EditorApplication.isPlaying)
        {
            // executeMethod sırasında verilen istek açılışta yutulabiliyor: olana kadar yeniden iste
            if (script == null && now - lastAsk > 5 && !EditorApplication.isCompiling && !EditorApplication.isUpdating) { lastAsk = now; EditorApplication.isPlaying = true; }
            return;
        }
        if (Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;
        try
        {
            if (script == null)
            {
                Time.captureFramerate = 30;
                player = UnityEngine.Object.FindFirstObjectByType<PlayerMotor>();
                cam = Camera.main;
                air = UnityEngine.Object.FindFirstObjectByType<Atmosphere>();
                script = Scenario();
            }
            if (script.MoveNext()) return;
        }
        catch (Exception e) { Write("BOT HATASI " + e); errors.Add(e.Message); }
        Write("SON hata sayısı " + errors.Count);
        log.Close();
        EditorApplication.update -= Tick;
        EditorApplication.Exit(0);
    }

    static void Shot(string name, int w, int h, float side = 0f, bool still = true)
    {
        PostEffects post = cam.GetComponent<PostEffects>();
        Vector3 p = cam.transform.position;
        Quaternion r = cam.transform.rotation;
        if (side != 0f)
        {
            Vector3 focus = player.transform.position + Vector3.up * 0.95f;
            Vector3 dir = Quaternion.Euler(0f, side, 0f) * player.transform.forward;
            cam.transform.position = focus + dir * 3.3f + Vector3.up * 0.35f;
            cam.transform.rotation = Quaternion.LookRotation(focus - cam.transform.position);
        }
        RenderTexture rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        cam.targetTexture = rt;
        // Durağan karede TAA otursun; hareketli karede önceki kareden devam et
        if (still) post.Cut();
        for (int k = 0; k < (still ? (w > 500 ? 22 : 6) : 1); k++) cam.Render();
        cam.targetTexture = null;
        RenderTexture.active = rt;
        Texture2D t = new Texture2D(w, h, TextureFormat.RGB24, false);
        t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        t.Apply();
        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(rt);
        if (name != null) File.WriteAllBytes(Out + "/" + name + ".jpg", t.EncodeToJPG(88));
        UnityEngine.Object.Destroy(t);
        cam.transform.SetPositionAndRotation(p, r);
    }

    static IEnumerable<bool> Wait(int frames) { for (int i = 0; i < frames; i++) yield return true; }

    static void Place(Vector3 pos, float yaw)
    {
        GameInput.Stick = Vector2.zero;
        player.SetRespawn(pos, Quaternion.Euler(0f, yaw, 0f));
        player.Respawn();
    }

    static IEnumerator<bool> Scenario()
    {
        foreach (bool _ in Wait(5)) yield return true;
        // Görüntü: günün saatleri
        air.freeze = true;
        float[] hours = { 0.40f, 0.40f, 0.40f, 0.29f, 0.29f, 0.95f, 0.95f };
        Vector4[] spots = { new Vector4(2f, 0.05f, 4f, 20f), new Vector4(-6f, 0.05f, 6f, 300f), new Vector4(9f, 0.05f, -14f, 140f), new Vector4(-8f, 0.05f, -8f, 62f), new Vector4(-20f, 0.05f, 12f, 100f), new Vector4(-3f, 0.05f, -9f, 25f), new Vector4(-8f, 0.05f, 12f, 340f) };
        for (int i = 0; i < hours.Length; i++)
        {
            Place(spots[i], spots[i].w);
            if (i == 0 || hours[i] != hours[i - 1]) air.SetTime(hours[i]);
            foreach (bool _ in Wait(8)) yield return true;
            Shot("saat" + i, 960, 540);
        }
        air.freeze = true;
        Shot("yuz", 640, 640, 14f);
        yield return true;

        // Sprint: hareket bulanıklığı ve yandan koşu
        Place(new Vector3(-9f, 0.05f, -34f), 0f);
        for (int f = 0; f < 90; f++)
        {
            GameInput.Stick = new Vector2(f > 62 ? 0.75f : 0f, f > 62 ? 0.66f : 1f);
            if (f == 57 || f == 58) Shot(f == 58 ? "sprint_arka" : null, 960, 540, 0f, f == 57);
            if (f >= 20 && f <= 48 && f % 4 == 0) Shot("kosu" + ((f - 20) / 4), 300, 300, 80f);
            if (f == 70) Shot("viraj", 960, 540);
            yield return true;
        }
        foreach (string course in new[] { "Tırmanış" })
        {
            IEnumerator<bool> run = RunCourse(course);
            while (run.MoveNext()) yield return true;
        }
    }

    static IEnumerator<bool> RunCourse(string course)
    {
        Point start = level.points.First(p => p.course == course && p.type == "Start");
        Point finish = level.points.First(p => p.course == course && p.type == "Finish");
        string[] skip = { "Direk", "Kiriş", "Engel", "Tutamak", "Kapı ayağı", "Gövde", "Tepe", "Kayma kapısı" };
        List<Vector3> path = new List<Vector3>();
        foreach (Item it in level.items.Where(i => i.name.StartsWith(course + "/")))
        {
            string label = it.name.Substring(it.name.IndexOf(' ') + 1);
            if (skip.Contains(label)) continue;
            path.Add(it.pos + Vector3.up * it.size.y * 0.5f);
        }
        path.Add(finish.pos);
        Quaternion face = Quaternion.Euler(0f, start.yaw, 0f);
        Place(start.pos - face * Vector3.forward * 2f, start.yaw);
        int next = 0, frame = 0, shot = 0;
        bool done = false;
        PlayerMotor.Mode mode = PlayerMotor.Mode.Move;
        float stuck = 0f;
        Vector3 before = player.transform.position;
        while (frame < 30 * 45 && !done)
        {
            Vector3 p = player.transform.position;
            Vector3 to = path[next] - p;
            float dy = to.y;
            to.y = 0f;
            if (to.magnitude < 0.75f && Mathf.Abs(dy) < 0.6f)
            {
                next++;
                if (next >= path.Count) { done = true; break; }
                continue;
            }
            Vector3 dir = to.normalized;
            float mag = course == "Denge" || course == "Kule" ? 0.82f : 1f;
            Vector3 local = Quaternion.Euler(0f, -cam.transform.eulerAngles.y, 0f) * dir;
            GameInput.Stick = new Vector2(local.x, local.z) * mag;
            if (player.Current == PlayerMotor.Mode.Climb) GameInput.Stick = new Vector2(0f, 1f);
            GameInput.JumpHeld = true;
            int mask = ~(1 << player.gameObject.layer);
            if (player.Grounded && player.Current == PlayerMotor.Mode.Move)
            {
                bool gap = !Physics.Raycast(p + dir * 0.42f + Vector3.up * 0.3f, Vector3.down, 0.8f, mask, QueryTriggerInteraction.Ignore);
                bool drop = dy < -1.5f;
                RaycastHit hit;
                bool high = Physics.Raycast(p + Vector3.up * 1.4f, dir, out hit, 0.75f, mask, QueryTriggerInteraction.Ignore);
                bool step = dy > 1.05f && to.magnitude < 2.2f;
                if (gap && !drop || step || high && hit.collider.GetComponent<ClimbWall>() == null) GameInput.PressJump();
                bool roof = Physics.Raycast(p + Vector3.up * 1.4f, dir, 1.9f, mask, QueryTriggerInteraction.Ignore);
                bool open = !Physics.Raycast(p + Vector3.up * 0.5f, dir, 3f, mask, QueryTriggerInteraction.Ignore);
                if (roof && open) GameInput.PressSlide();
            }
            if (player.Current != mode)
            {
                mode = player.Current;
                Write(string.Format("{0} t={1:0.00} {2} konum={3}", course, frame / 30f, mode, p.ToString("F2")));
            }
            if (course == "Tırmanış" && frame % 9 == 0) Shot(string.Format("tir{0:00}_{1}", shot++, mode), 300, 300, mode == PlayerMotor.Mode.Climb ? 130f : 75f);
            else if (course == "Isınma" && (frame == 74 || frame == 75)) Shot(frame == 75 ? "isinma" : null, 960, 540);
            else if (course == "Kule" && (frame == 240)) Shot("kule", 960, 540);
            frame++;
            stuck = (p - before).magnitude < 0.01f ? stuck + 1f / 30f : 0f;
            before = p;
            if (stuck > 5f) break;
            yield return true;
        }
        GameInput.Stick = Vector2.zero;
        GameInput.JumpHeld = false;
        Write(string.Format("SONUC {0}: {1} süre={2:0.0} hedef={3}/{4} konum={5}", course, done ? "BİTTİ" : "TAKILDI", frame / 30f, next, path.Count, player.transform.position.ToString("F2")));
        if (!done) Shot("takildi_" + (course == "Tırmanış" ? "tir" : course == "Isınma" ? "isi" : course.ToLowerInvariant()), 640, 360);
        foreach (bool _ in Wait(12)) yield return true;
    }
}
