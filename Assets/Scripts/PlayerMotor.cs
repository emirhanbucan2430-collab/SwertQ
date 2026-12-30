using UnityEngine;

/// Mobil üçüncü şahıs hareket: yürüme, koşma, zıplama, hareketli platform desteği.
[RequireComponent(typeof(CharacterController))]
public class PlayerMotor : MonoBehaviour
{
    [Header("Hareket")]
    public float walkSpeed = 1.6f;
    public float runSpeed = 5.2f;
    [Range(0.2f, 0.9f)] public float runThreshold = 0.55f;   // joystick bu orandan sonra koşar
    public float groundAcceleration = 26f;
    public float airAcceleration = 13f;
    public float turnTime = 0.08f;

    [Header("Zıplama")]
    public float jumpHeight = 1.6f;
    public float gravity = 24f;
    public float fallMultiplier = 1.3f;
    public float jumpCutMultiplier = 1.5f;   // düğme erken bırakılırsa kısa zıplar
    public float coyoteTime = 0.12f;         // kenardan sonra tolerans
    public float jumpBuffer = 0.15f;         // yere değmeden önce basma toleransı

    [Header("Animasyon")]
    public Animator animator;
    public float animatedRunSpeed = 5.2f;    // koşu klibinin tam oturduğu hız; runSpeed artarsa klip hızlanır

    [Header("Diğer")]
    public Transform cameraTransform;
    public float respawnBelowY = -5f;

    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int RateId = Animator.StringToHash("Rate");
    static readonly int JumpTimeId = Animator.StringToHash("JumpTime");
    static readonly int LocomotionState = Animator.StringToHash("Locomotion");
    static readonly int AirState = Animator.StringToHash("Air");
    static readonly int LandState = Animator.StringToHash("Land");

    enum Anim { Locomotion, Air, Land }

    CharacterController cc;
    Vector3 planarVelocity;
    float verticalVelocity, turnVelocity, animSpeed, jumpTime;
    float lastGrounded = -99f, lastJumpPressed = -99f, airStart, landUntil;
    bool grounded, jumping;
    MovingPlatform platform;
    Anim anim = Anim.Locomotion;
    Vector3 respawnPosition;
    Quaternion respawnRotation;

    public float PlanarSpeed { get { return planarVelocity.magnitude; } }
    public bool Grounded { get { return grounded; } }

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        respawnPosition = transform.position;
        respawnRotation = transform.rotation;
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
    }

    public void SetRespawn(Vector3 position, Quaternion rotation)
    {
        respawnPosition = position;
        respawnRotation = rotation;
    }

    public void Respawn()
    {
        cc.enabled = false;
        transform.SetPositionAndRotation(respawnPosition, respawnRotation);
        cc.enabled = true;
        planarVelocity = Vector3.zero;
        verticalVelocity = 0f;
        platform = null;
        jumping = false;
        if (cameraTransform != null)
        {
            ThirdPersonCamera cam = cameraTransform.GetComponent<ThirdPersonCamera>();
            if (cam != null) cam.SnapBehind();
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // Hareketli platformların bu kareki yerini fizik motoruna bildir
        Physics.SyncTransforms();

        // Platformla birlikte taşın
        if (platform != null && grounded)
        {
            Vector3 carry = platform.PointDelta(transform.position);
            cc.Move(carry);
            transform.Rotate(0f, platform.YawDelta, 0f);
        }

        // Kameraya göre yön
        Vector2 input = GameInput.Move;
        float amount = input.magnitude;
        Vector3 direction = Vector3.zero;
        if (amount > 0.05f)
        {
            float camYaw = cameraTransform != null ? cameraTransform.eulerAngles.y : 0f;
            direction = Quaternion.Euler(0f, camYaw, 0f) * new Vector3(input.x, 0f, input.y) / amount;
        }

        float targetSpeed = 0f;
        if (amount > 0.05f)
            targetSpeed = amount < runThreshold
                ? walkSpeed
                : Mathf.Lerp(walkSpeed, runSpeed, Mathf.InverseLerp(runThreshold, 0.9f, amount));

        float accel = grounded ? groundAcceleration : airAcceleration;
        planarVelocity = Vector3.MoveTowards(planarVelocity, direction * targetSpeed, accel * dt);

        if (direction != Vector3.zero)
        {
            float wantedYaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            float yaw = Mathf.SmoothDampAngle(transform.eulerAngles.y, wantedYaw, ref turnVelocity, grounded ? turnTime : turnTime * 2f);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        // Zıplama
        if (GameInput.ConsumeJump()) lastJumpPressed = Time.time;
        float jumpSpeed = Mathf.Sqrt(2f * gravity * jumpHeight);
        if (Time.time - lastJumpPressed < jumpBuffer && Time.time - lastGrounded < coyoteTime && !jumping)
        {
            verticalVelocity = jumpSpeed;
            if (platform != null)
            {
                Vector3 pv = platform.PointDelta(transform.position) / dt;
                pv.y = 0f;
                planarVelocity += Vector3.ClampMagnitude(pv, 4f);
            }
            platform = null;
            grounded = false;
            jumping = true;
            lastJumpPressed = -99f;
            lastGrounded = -99f;
            airStart = Time.time;
            jumpTime = 0f;
            Play(Anim.Air, 0.07f);
        }

        // Yerçekimi
        if (grounded && verticalVelocity <= 0f)
        {
            verticalVelocity = -3f;   // eğimde yere yapışık kal
        }
        else
        {
            float g = gravity;
            if (verticalVelocity <= 0f) g *= fallMultiplier;
            else if (jumping && !GameInput.JumpIsHeld) g *= jumpCutMultiplier;
            verticalVelocity = Mathf.Max(verticalVelocity - g * dt, -30f);
        }

        bool wasGrounded = grounded;
        float impact = -verticalVelocity;
        CollisionFlags flags = cc.Move((planarVelocity + Vector3.up * verticalVelocity) * dt);
        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;

        grounded = cc.isGrounded && verticalVelocity <= 0f;
        if (grounded)
        {
            lastGrounded = Time.time;
            jumping = false;
            FindPlatform();
        }
        else
        {
            if (wasGrounded)
            {
                airStart = Time.time;
                if (!jumping) verticalVelocity = Mathf.Max(verticalVelocity, 0f);
            }
            platform = null;
        }

        UpdateAnimator(dt, jumpSpeed, impact);

        if (transform.position.y < respawnBelowY) Respawn();
    }

    void FindPlatform()
    {
        platform = null;
        RaycastHit hit;
        Vector3 origin = transform.position + Vector3.up * (cc.radius + 0.1f);
        if (Physics.SphereCast(origin, cc.radius * 0.9f, Vector3.down, out hit, 0.35f, ~(1 << gameObject.layer), QueryTriggerInteraction.Ignore))
            platform = hit.collider.GetComponentInParent<MovingPlatform>();
    }

    void UpdateAnimator(float dt, float jumpSpeed, float impact)
    {
        if (animator == null) return;

        // Duvara dayanınca yerinde koşmasın diye gerçek hız kullanılır
        Vector3 v = cc.velocity;
        v.y = 0f;
        float actual = Mathf.Min(v.magnitude, planarVelocity.magnitude);
        animSpeed = Mathf.Lerp(animSpeed, actual, 1f - Mathf.Exp(-14f * dt));
        animator.SetFloat(SpeedId, animSpeed);

        // Klibin oturduğu hızın üstünde klibi hızlandır: ayaklar kaymaz
        animator.SetFloat(RateId, Mathf.Clamp(animSpeed / animatedRunSpeed, 1f, 1.6f));

        if (!grounded)
        {
            // Klip, dikey hıza bağlı ilerler: her yükseklikte doğru poz
            float wanted = Mathf.InverseLerp(jumpSpeed, -jumpSpeed * 1.1f, verticalVelocity);
            jumpTime = Mathf.MoveTowards(jumpTime, Mathf.Max(jumpTime, wanted), 4f * dt);
            // Basamak inerken havalanma pozuna geçme
            if (anim != Anim.Air && !jumping && Time.time - airStart > 0.1f)
            {
                jumpTime = 0.5f;
                Play(Anim.Air, 0.15f);
            }
            animator.SetFloat(JumpTimeId, Mathf.Min(jumpTime, 0.99f));
            return;
        }

        if (anim == Anim.Air)
        {
            if (animSpeed < 1f && impact > 4f)
            {
                landUntil = Time.time + 0.45f;
                Play(Anim.Land, 0.06f);
            }
            else Play(Anim.Locomotion, 0.14f);
        }
        else if (anim == Anim.Land && (Time.time > landUntil || planarVelocity.magnitude > 1f))
        {
            Play(Anim.Locomotion, 0.2f);
        }
    }

    void Play(Anim next, float fade)
    {
        anim = next;
        if (animator == null) return;
        int state = next == Anim.Air ? AirState : next == Anim.Land ? LandState : LocomotionState;
        animator.CrossFadeInFixedTime(state, fade, 0);
    }
}
