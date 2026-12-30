using UnityEngine;

/// Üçüncü şahıs kamera: sağ tarafı sürükleyerek döner, duvarların içine girmez.
public class ThirdPersonCamera : MonoBehaviour
{
    public PlayerMotor target;
    public float distance = 4.6f;
    public float height = 1.45f;
    public float degreesPerScreenHeight = 170f;
    public float minPitch = -15f;
    public float maxPitch = 65f;
    public float autoAlignDelay = 1.5f;
    public float autoAlignSpeed = 45f;
    public LayerMask obstacles = ~0;

    float yaw, pitch = 16f, currentDistance, lastLook = -99f;
    Vector3 pivot, pivotVelocity;

    void Start()
    {
        SnapBehind();
    }

    public void SnapBehind()
    {
        if (target == null) return;
        yaw = target.transform.eulerAngles.y;
        pitch = 16f;
        pivot = target.transform.position + Vector3.up * height;
        pivotVelocity = Vector3.zero;
        currentDistance = distance;
        Apply();
    }

    void LateUpdate()
    {
        if (target == null) return;

        Vector2 look = GameInput.ConsumeLook() * (degreesPerScreenHeight / Mathf.Max(1, Screen.height));
        if (look.sqrMagnitude > 0.0001f)
        {
            yaw += look.x;
            pitch -= look.y;
            lastLook = Time.time;
        }
        else if (Time.time - lastLook > autoAlignDelay && target.PlanarSpeed > 2f)
        {
            // Oyuncu kameraya dokunmuyorsa yavaşça arkaya geç (kameraya doğru koşarken dönme)
            float diff = Mathf.DeltaAngle(yaw, target.transform.eulerAngles.y);
            if (Mathf.Abs(diff) < 120f)
                yaw += Mathf.Clamp(diff, -1f, 1f) * autoAlignSpeed * Mathf.Clamp01(Mathf.Abs(diff) / 40f) * Time.deltaTime;
        }
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

        Vector3 goal = target.transform.position + Vector3.up * height;
        pivot = Vector3.SmoothDamp(pivot, goal, ref pivotVelocity, 0.06f);

        Vector3 back = Quaternion.Euler(pitch, yaw, 0f) * Vector3.back;
        float wanted = distance;
        RaycastHit hit;
        if (Physics.SphereCast(pivot, 0.22f, back, out hit, distance, obstacles, QueryTriggerInteraction.Ignore))
            wanted = Mathf.Max(0.8f, hit.distance);
        // Engel gelince hemen yaklaş, kalkınca yavaşça uzaklaş
        currentDistance = wanted < currentDistance ? wanted : Mathf.MoveTowards(currentDistance, wanted, 6f * Time.deltaTime);
        Apply();
    }

    void Apply()
    {
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(pivot + rot * Vector3.back * currentDistance, rot);
    }
}
