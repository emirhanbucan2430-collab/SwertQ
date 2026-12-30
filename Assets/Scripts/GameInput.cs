using UnityEngine;

/// Dokunmatik arayüz ile klavye/fareyi tek noktada toplar.
public static class GameInput
{
    public static Vector2 Stick;          // Sanal joystick yazar (-1..1)
    public static bool JumpHeld;          // Zıplama düğmesi basılı mı
    static Vector2 lookDelta;             // Bu karedeki kamera sürüklemesi (piksel)
    static bool jumpQueued, slideQueued;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        Stick = Vector2.zero;
        JumpHeld = false;
        lookDelta = Vector2.zero;
        jumpQueued = slideQueued = false;
    }

    public static void AddLook(Vector2 pixels) { lookDelta += pixels; }
    public static void PressJump() { jumpQueued = true; JumpHeld = true; }
    public static void PressSlide() { slideQueued = true; }
    public static void ReleaseJump() { JumpHeld = false; }

    public static Vector2 ConsumeLook()
    {
        Vector2 d = lookDelta;
        lookDelta = Vector2.zero;
        return d;
    }

    public static Vector2 Move
    {
        get
        {
            Vector2 v = Stick;
#if ENABLE_LEGACY_INPUT_MANAGER
            // Editörde test: WASD / oklar, Sol Shift = yürüme
            Vector2 k = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            if (k.sqrMagnitude > 0.01f)
                v = Vector2.ClampMagnitude(k, 1f) * (Input.GetKey(KeyCode.LeftShift) ? 0.4f : 1f);
#endif
            return Vector2.ClampMagnitude(v, 1f);
        }
    }

    public static bool ConsumeJump()
    {
        bool j = jumpQueued;
        jumpQueued = false;
#if ENABLE_LEGACY_INPUT_MANAGER
        j |= Input.GetKeyDown(KeyCode.Space);
#endif
        return j;
    }

    public static bool ConsumeSlide()
    {
        bool s = slideQueued;
        slideQueued = false;
#if ENABLE_LEGACY_INPUT_MANAGER
        s |= Input.GetKeyDown(KeyCode.C) || Input.GetKeyDown(KeyCode.LeftControl);
#endif
        return s;
    }

    public static bool JumpIsHeld
    {
        get
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return JumpHeld || Input.GetKey(KeyCode.Space);
#else
            return JumpHeld;
#endif
        }
    }
}
