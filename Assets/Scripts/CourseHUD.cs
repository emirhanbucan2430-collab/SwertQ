using UnityEngine;
using UnityEngine.UI;

/// Süre, en iyi derece ve mesajlar. Süre, başlangıç alanından geçince başlar.
public class CourseHUD : MonoBehaviour
{
    public static CourseHUD Instance { get; private set; }

    public Text timerText;
    public Text messageText;
    public PlayerMotor player;
    public int targetFrameRate = 60;
    public int maxShortSide = 900;

    string course;
    float startTime, messageUntil;
    int shownTenths = -1;
    Vector3 homePosition;
    Quaternion homeRotation;

    void Awake()
    {
        Instance = this;
        Application.targetFrameRate = targetFrameRate;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
        // Hangi kalite seviyesi seçili olursa olsun mobil için dengeli değerler
        QualitySettings.vSyncCount = 0;
        QualitySettings.shadowDistance = 40f;
        QualitySettings.skinWeights = SkinWeights.FourBones;
        QualitySettings.antiAliasing = 2;
        QualitySettings.shadows = ShadowQuality.All;
        QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
        QualitySettings.shadowCascades = 2;
        QualitySettings.pixelLightCount = 2;
        // Çok yüksek çözünürlüklü ekranlarda kısa kenarı sınırla: efektler akıcı kalsın
        int shortSide = Mathf.Min(Screen.width, Screen.height);
        if (Application.isMobilePlatform && shortSide > maxShortSide)
        {
            float k = maxShortSide / (float)shortSide;
            Screen.SetResolution(Mathf.RoundToInt(Screen.width * k), Mathf.RoundToInt(Screen.height * k), true);
        }
        homePosition = player.transform.position;
        homeRotation = player.transform.rotation;
        timerText.text = "";
        Show("Bir parkur seç!", 4f);
    }

    void Update()
    {
        if (course != null)
        {
            // Metni yalnızca değişince yaz: her kare çöp üretme
            int tenths = Mathf.FloorToInt((Time.time - startTime) * 10f);
            if (tenths != shownTenths)
            {
                shownTenths = tenths;
                timerText.text = course + "   " + Format(tenths / 10f);
            }
        }
        if (messageUntil > 0f && Time.time > messageUntil)
        {
            messageUntil = 0f;
            messageText.text = "";
        }
    }

    public void Reached(CoursePoint point, PlayerMotor who)
    {
        Transform t = point.transform;
        switch (point.type)
        {
            case CoursePointType.Start:
                course = point.courseName;
                startTime = Time.time;
                shownTenths = -1;
                who.SetRespawn(t.position, t.rotation);
                Show(course + ": başla!", 1.5f);
                break;
            case CoursePointType.Checkpoint:
                if (course != point.courseName) return;
                who.SetRespawn(t.position, t.rotation);
                Show("Kayıt noktası", 1.5f);
                break;
            case CoursePointType.Finish:
                if (course != point.courseName) return;
                Finish(Time.time - startTime);
                break;
        }
    }

    void Finish(float time)
    {
        string key = "best_" + course;
        float best = PlayerPrefs.GetFloat(key, float.MaxValue);
        bool record = time < best;
        if (record)
        {
            PlayerPrefs.SetFloat(key, time);
            PlayerPrefs.Save();
            best = time;
        }
        Show(course + " bitti: " + Format(time) + (record ? "\nYeni rekor!" : "\nEn iyi: " + Format(best)), 5f);
        timerText.text = "";
        course = null;
    }

    /// Düğme: son kayıt noktasına dön
    public void OnRetry() { player.Respawn(); }

    /// Düğme: merkeze dön
    public void OnHome()
    {
        course = null;
        timerText.text = "";
        player.SetRespawn(homePosition, homeRotation);
        player.Respawn();
    }

    void Show(string text, float seconds)
    {
        messageText.text = text;
        messageUntil = Time.time + seconds;
    }

    static string Format(float s)
    {
        int m = (int)(s / 60f);
        return m.ToString("00") + ":" + (s - m * 60).ToString("00.0");
    }
}
