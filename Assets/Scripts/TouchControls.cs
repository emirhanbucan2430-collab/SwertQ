using UnityEngine;
using UnityEngine.EventSystems;

public enum TouchControlType { Joystick, Look, Jump, Slide }

/// Joystick, kamera sürükleme alanı ve zıplama düğmesi. Her biri kendi parmağını izler.
public class TouchControls : MonoBehaviour, IPointerDownHandler, IInitializePotentialDragHandler, IDragHandler, IPointerUpHandler
{
    public TouchControlType type;
    public RectTransform ring;     // yalnızca joystick
    public RectTransform knob;     // yalnızca joystick
    public float radius = 130f;
    public float deadZone = 0.12f;

    const int None = int.MinValue;
    int finger = None;
    Vector2 ringHome;

    void Awake()
    {
        if (ring != null) ringHome = ring.anchoredPosition;
    }

    public void OnPointerDown(PointerEventData e)
    {
        if (finger != None) return;
        finger = e.pointerId;
        if (type == TouchControlType.Jump)
        {
            GameInput.PressJump();
            transform.localScale = Vector3.one * 0.9f;
        }
        else if (type == TouchControlType.Slide)
        {
            GameInput.PressSlide();
            transform.localScale = Vector3.one * 0.9f;
        }
        else if (type == TouchControlType.Joystick)
        {
            // Joystick parmağın dokunduğu yere gelir
            Vector2 p;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, e.position, e.pressEventCamera, out p);
            ring.localPosition = p;
            knob.anchoredPosition = Vector2.zero;
        }
    }

    // Sürükleme eşiğini kaldır: ilk pikselden itibaren tepki verir
    public void OnInitializePotentialDrag(PointerEventData e) { e.useDragThreshold = false; }

    public void OnDrag(PointerEventData e)
    {
        if (e.pointerId != finger) return;
        if (type == TouchControlType.Look)
        {
            GameInput.AddLook(e.delta);
        }
        else if (type == TouchControlType.Joystick)
        {
            Vector2 p;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(ring, e.position, e.pressEventCamera, out p);
            Vector2 v = Vector2.ClampMagnitude(p / radius, 1f);
            knob.anchoredPosition = v * radius;
            float m = v.magnitude;
            GameInput.Stick = m < deadZone ? Vector2.zero : v / m * Mathf.InverseLerp(deadZone, 1f, m);
        }
    }

    public void OnPointerUp(PointerEventData e)
    {
        if (e.pointerId == finger) Release();
    }

    void OnDisable() { Release(); }

    void OnApplicationFocus(bool focused)
    {
        if (!focused) Release();
    }

    void Release()
    {
        if (finger == None) return;
        finger = None;
        if (type == TouchControlType.Jump)
        {
            GameInput.ReleaseJump();
            transform.localScale = Vector3.one;
        }
        else if (type == TouchControlType.Slide) transform.localScale = Vector3.one;
        else if (type == TouchControlType.Joystick)
        {
            GameInput.Stick = Vector2.zero;
            ring.anchoredPosition = ringHome;
            knob.anchoredPosition = Vector2.zero;
        }
    }
}
