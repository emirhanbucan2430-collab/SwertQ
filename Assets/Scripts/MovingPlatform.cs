using UnityEngine;

/// Gidip gelen ve/veya dönen platform. Oyuncu hareketi PointDelta ile taşınır.
[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(Rigidbody))]
public class MovingPlatform : MonoBehaviour
{
    public Vector3 travel;            // başlangıçtan uzaklık
    public float period = 4f;         // gidiş-dönüş süresi (sn)
    public float phase;               // 0..1
    public float spin;                // derece/sn

    Vector3 origin;
    Quaternion startRotation;
    Vector3 lastPosition;
    Quaternion lastRotation;

    void Awake()
    {
        origin = transform.position;
        startRotation = transform.rotation;
        lastPosition = origin;
        lastRotation = startRotation;
    }

    void Update()
    {
        lastPosition = transform.position;
        lastRotation = transform.rotation;
        float t = Time.time;
        // Kosinüs: uçlarda yumuşak yavaşlar
        float k = 0.5f - 0.5f * Mathf.Cos((t / Mathf.Max(0.1f, period) + phase) * Mathf.PI * 2f);
        transform.SetPositionAndRotation(origin + travel * k, Quaternion.Euler(0f, spin * t, 0f) * startRotation);
    }

    /// Platform üstündeki bir noktanın bu karede ne kadar taşındığı.
    public Vector3 PointDelta(Vector3 worldPoint)
    {
        Vector3 local = Quaternion.Inverse(lastRotation) * (worldPoint - lastPosition);
        return transform.rotation * local + transform.position - worldPoint;
    }

    public float YawDelta
    {
        get { return Mathf.DeltaAngle(lastRotation.eulerAngles.y, transform.eulerAngles.y); }
    }
}
