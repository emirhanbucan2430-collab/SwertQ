using UnityEngine;

/// Animasyondan sonra çalışır: ayakları basamağa/rampaya oturtur, başı kameranın baktığı yöne çevirir.
[DefaultExecutionOrder(50)]
public class BodyIK : MonoBehaviour
{
    public PlayerMotor motor;
    public float maxStep = 0.35f;

    Transform hips, head, neck;
    readonly Transform[] thigh = new Transform[2], shin = new Transform[2], foot = new Transform[2];
    readonly float[] offset = new float[2];
    float hipDrop, weight, look;
    int mask;

    void Awake()
    {
        mask = ~(1 << motor.gameObject.layer);
        foreach (Transform t in GetComponentsInChildren<Transform>())
        {
            switch (t.name)
            {
                case "Hips": hips = t; break;
                case "Head": head = t; break;
                case "neck": neck = t; break;
                case "LeftUpLeg": thigh[0] = t; break;
                case "LeftLeg": shin[0] = t; break;
                case "LeftFoot": foot[0] = t; break;
                case "RightUpLeg": thigh[1] = t; break;
                case "RightLeg": shin[1] = t; break;
                case "RightFoot": foot[1] = t; break;
            }
        }
        if (hips == null || head == null || neck == null || foot[0] == null || foot[1] == null || thigh[0] == null || thigh[1] == null || shin[0] == null || shin[1] == null) enabled = false;
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        bool on = motor.Grounded && motor.Current == PlayerMotor.Mode.Move;
        weight = Mathf.MoveTowards(weight, on ? 1f : 0f, dt * 6f);

        // Bakış
        float want = 0f;
        if (on && motor.cameraTransform != null)
        {
            float d = Mathf.DeltaAngle(motor.transform.eulerAngles.y, motor.cameraTransform.eulerAngles.y);
            want = Mathf.Abs(d) < 110f ? Mathf.Clamp(d, -55f, 55f) * 0.6f : 0f;
        }
        look = Mathf.Lerp(look, want, 1f - Mathf.Exp(-5f * dt));
        neck.rotation = Quaternion.AngleAxis(look * 0.4f, Vector3.up) * neck.rotation;
        head.rotation = Quaternion.AngleAxis(look * 0.6f, Vector3.up) * head.rotation;

        if (weight < 0.01f) { hipDrop = 0f; offset[0] = offset[1] = 0f; return; }
        float rootY = motor.transform.position.y;
        float k = 1f - Mathf.Exp(-16f * dt), low = 0f;
        for (int i = 0; i < 2; i++)
        {
            Vector3 p = foot[i].position;
            RaycastHit hit;
            float o = 0f;
            if (Physics.Raycast(new Vector3(p.x, rootY + maxStep + 0.1f, p.z), Vector3.down, out hit, maxStep * 2f + 0.1f, mask, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.6f)
                o = Mathf.Clamp(hit.point.y - rootY, -maxStep, maxStep);
            offset[i] = Mathf.Lerp(offset[i], o, k);
            low = Mathf.Min(low, offset[i]);
        }
        hipDrop = Mathf.Lerp(hipDrop, low, k);
        if (Mathf.Abs(hipDrop) < 0.004f && Mathf.Abs(offset[0]) < 0.004f && Mathf.Abs(offset[1]) < 0.004f) return;
        Vector3 a0 = foot[0].position, a1 = foot[1].position;
        hips.position += Vector3.up * (hipDrop * weight);
        Solve(0, a0 + Vector3.up * (offset[0] * weight));
        Solve(1, a1 + Vector3.up * (offset[1] * weight));
    }

    void Solve(int i, Vector3 target)
    {
        Quaternion keep = foot[i].rotation;
        Vector3 a = thigh[i].position, b = shin[i].position, c = foot[i].position;
        float ab = Vector3.Distance(a, b), bc = Vector3.Distance(b, c);
        float at = Mathf.Clamp(Vector3.Distance(a, target), 0.1f, (ab + bc) * 0.999f);
        Vector3 axis = Vector3.Cross(c - a, b - a);
        if (axis.sqrMagnitude < 1e-6f) axis = -motor.transform.right;
        axis.Normalize();
        float now = Vector3.Angle(c - a, b - a);
        float need = Mathf.Acos(Mathf.Clamp((ab * ab + at * at - bc * bc) / (2f * ab * at), -1f, 1f)) * Mathf.Rad2Deg;
        thigh[i].rotation = Quaternion.AngleAxis(need - now, axis) * thigh[i].rotation;
        b = shin[i].position;
        c = foot[i].position;
        Vector3 wantC = a + (c - a).normalized * at;
        // Diz açısı: ayak bileğini doğru uzaklığa getir
        Vector3 dirKnee = (b - a).normalized;
        Vector3 baseDir = Quaternion.AngleAxis(-need, axis) * dirKnee;
        wantC = a + baseDir * at;
        shin[i].rotation = Quaternion.FromToRotation(c - b, wantC - b) * shin[i].rotation;
        thigh[i].rotation = Quaternion.FromToRotation(foot[i].position - a, target - a) * thigh[i].rotation;
        foot[i].rotation = keep;
    }
}
