using UnityEngine;

public enum CoursePointType { Start, Checkpoint, Finish }

/// Parkurun başlangıç, ara kayıt ve bitiş alanları (tetikleyici).
[RequireComponent(typeof(BoxCollider))]
public class CoursePoint : MonoBehaviour
{
    public string courseName;
    public CoursePointType type;

    void OnTriggerEnter(Collider other)
    {
        PlayerMotor player = other.GetComponent<PlayerMotor>();
        if (player == null || CourseHUD.Instance == null) return;
        CourseHUD.Instance.Reached(this, player);
    }
}
