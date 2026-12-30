using UnityEngine;

/// Arayüzü çentik ve yuvarlak köşelerin içinde tutar.
public class SafeArea : MonoBehaviour
{
    Rect applied;

    void Update()
    {
        Rect r = Screen.safeArea;
        if (r == applied || Screen.width == 0 || Screen.height == 0) return;
        applied = r;
        RectTransform t = (RectTransform)transform;
        t.anchorMin = new Vector2(r.xMin / Screen.width, r.yMin / Screen.height);
        t.anchorMax = new Vector2(r.xMax / Screen.width, r.yMax / Screen.height);
        t.offsetMin = Vector2.zero;
        t.offsetMax = Vector2.zero;
    }
}
