using UnityEngine;

/// Serbest koşu kontrolü: yürü, koş, sprint, zıpla, kay, takla at, engel aş, kenara asıl, duvara tırman.
[RequireComponent(typeof(CharacterController))]
public class PlayerMotor : MonoBehaviour
{
    public enum Mode { Move, Slide, Roll, Vault, Hang, Mantle, Climb }

    [Header("Hareket")]
    public float walkSpeed = 1.6f;
    public float runSpeed = 5.2f;
    public float sprintSpeed = 6.8f;
    [Range(0.2f, 0.9f)] public float runThreshold = 0.55f;
    public float sprintDelay = 0.9f;         // joystick tam itiliyken sprinte geçiş süresi
    public float groundAcceleration = 24f;
    public float airAcceleration = 13f;
    public float turnTime = 0.085f;

    [Header("Zıplama")]
    public float jumpHeight = 1.6f;
    public float gravity = 24f;
    public float fallMultiplier = 1.3f;
    public float jumpCutMultiplier = 1.5f;
    public float coyoteTime = 0.12f;
    public float jumpBuffer = 0.15f;

    [Header("Parkur")]
    public float slideTime = 0.8f;
    public float rollFallSpeed = 12.5f;      // bu hızdan sert inişte takla
    public float vaultMax = 1.05f;           // koşarken kendiliğinden aşılan engel
    public float climbSpeed = 1.5f;

    [Header("Bağlantılar")]
    public Animator animator;
    public Transform visual;                 // eğilme uygulanan gövde kökü
    public Transform cameraTransform;
    public float respawnBelowY = -5f;

    // Kliplerin yazıldığı ölçüler (anim.py ile aynı olmalı)
    const float HangHeight = 1.86f, WallGap = 0.36f, MantleForward = 0.70f, MantleTime = 0.95f;
    const float ClimbCycleUp = 0.62f, ClimbCycleSide = 0.52f, RollTime = 0.68f;
    const float StandHeight = 1.7f, LowHeight = 0.9f;

    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int RateId = Animator.StringToHash("Rate");
    static readonly int JumpTimeId = Animator.StringToHash("JumpTime");
    static readonly int AirMoveId = Animator.StringToHash("AirMove");
    static readonly int ActionTimeId = Animator.StringToHash("ActionTime");
    static readonly int ClimbSideId = Animator.StringToHash("ClimbSide");
    static readonly int Locomotion = Animator.StringToHash("Locomotion");
    static readonly int Air = Animator.StringToHash("Air");
    static readonly int Land = Animator.StringToHash("Land");
    static readonly int SlideAnim = Animator.StringToHash("Slide");
    static readonly int RollAnim = Animator.StringToHash("Roll");
    static readonly int VaultAnim = Animator.StringToHash("Vault");
    static readonly int HangAnim = Animator.StringToHash("Hang");
    static readonly int MantleAnim = Animator.StringToHash("Mantle");
    static readonly int ClimbAnim = Animator.StringToHash("Climb");

    struct Ledge { public Vector3 wall, normal; public float top; public Collider collider; public MovingPlatform platform; }

    CharacterController cc;
    Mode mode = Mode.Move;
    int animState;
    Vector3 planar, lastPlanar, respawnPosition, anchor, normal, actionFrom, actionTo;
    Quaternion respawnRotation, actionRotation;
    float vertical, turnVelocity, animSpeed, jumpTime, airMove, fullStick, lean, pitchLean, lastYaw, stepOffset;
    float lastGrounded = -99f, lastJump = -99f, lastSlide = -99f, airStart, landUntil, grabBlocked, actionTime, actionLength, climbPhase, climbSide;
    bool grounded, jumping;
    MovingPlatform platform;
    int solidMask;

    public float PlanarSpeed { get { return mode == Mode.Hang || mode == Mode.Climb || mode == Mode.Mantle ? 0f : planar.magnitude; } }
    public bool Grounded { get { return grounded; } }
    public Mode Current { get { return mode; } }
    /// Kamera sarsıntısı için son inişin şiddeti (0..1); okuyan sıfırlar.
    public float Impact { get; set; }

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        solidMask = ~(1 << gameObject.layer);
        respawnPosition = transform.position;
        respawnRotation = transform.rotation;
        lastYaw = transform.eulerAngles.y;
        animState = Locomotion;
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
        SetHeight(StandHeight);
        cc.enabled = true;
        planar = Vector3.zero;
        vertical = 0f;
        stepOffset = 0f;
        platform = null;
        jumping = false;
        mode = Mode.Move;
        lastYaw = transform.eulerAngles.y;
        Play(Locomotion, 0.1f);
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
        Physics.SyncTransforms();   // hareketli platformların bu kareki yeri

        Vector2 input = GameInput.Move;
        float amount = input.magnitude;
        Vector3 wish = Vector3.zero;
        if (amount > 0.05f)
        {
            float camYaw = cameraTransform != null ? cameraTransform.eulerAngles.y : 0f;
            wish = Quaternion.Euler(0f, camYaw, 0f) * new Vector3(input.x, 0f, input.y) / amount;
        }
        if (GameInput.ConsumeJump()) lastJump = Time.time;
        if (GameInput.ConsumeSlide()) lastSlide = Time.time;

        switch (mode)
        {
            case Mode.Move: UpdateMove(dt, wish, amount); break;
            case Mode.Slide: UpdateSlide(dt, wish); break;
            case Mode.Roll: UpdateRoll(dt, wish); break;
            case Mode.Vault: UpdateVault(dt); break;
            case Mode.Hang: UpdateHang(dt, wish, amount); break;
            case Mode.Mantle: UpdateMantle(dt); break;
            case Mode.Climb: UpdateClimb(dt, input); break;
        }
        UpdateBody(dt);
        if (transform.position.y < respawnBelowY) Respawn();
    }

    // ---------------------------------------------------------------- serbest hareket
    bool JumpQueued { get { return Time.time - lastJump < jumpBuffer; } }
    bool SlideQueued { get { return Time.time - lastSlide < 0.2f; } }
    float JumpSpeed { get { return Mathf.Sqrt(2f * gravity * jumpHeight); } }

    void UpdateMove(float dt, Vector3 wish, float amount)
    {
        RidePlatform();

        fullStick = amount > 0.93f && grounded ? fullStick + dt : amount > 0.93f ? fullStick : 0f;
        float target = 0f;
        if (amount > 0.05f)
        {
            target = amount < runThreshold ? walkSpeed : Mathf.Lerp(walkSpeed, runSpeed, Mathf.InverseLerp(runThreshold, 0.9f, amount));
            if (fullStick > sprintDelay) target = sprintSpeed;
        }
        float rate = grounded ? (target > runSpeed && planar.magnitude > runSpeed - 0.2f ? 3f : groundAcceleration) : airAcceleration;
        planar = Vector3.MoveTowards(planar, wish * target, rate * dt);
        Turn(wish, grounded ? turnTime : turnTime * 2f);

        if (JumpQueued && Time.time - lastGrounded < coyoteTime && !jumping)
        {
            // Önünde çıkılabilir duvar varsa zıplama yerine tırman
            Ledge up;
            Vector3 face = wish != Vector3.zero ? wish : transform.forward;
            if (FindLedge(face, 0.55f, vaultMax, 2.05f, out up)) { lastJump = -99f; StartMantle(up); return; }
            if (wish != Vector3.zero && TryClimbWall(face)) { lastJump = -99f; return; }
            Jump();
        }
        else if (SlideQueued && grounded)
        {
            lastSlide = -99f;
            if (planar.magnitude > 3f) StartSlide(); else StartRoll(wish);
            return;
        }

        if (wish != Vector3.zero && Time.time > grabBlocked && AutoParkour(wish, amount)) return;

        if (grounded && vertical <= 0f) vertical = -3f;
        else
        {
            float g = gravity;
            if (vertical <= 0f) g *= fallMultiplier;
            else if (jumping && !GameInput.JumpIsHeld) g *= jumpCutMultiplier;
            vertical = Mathf.Max(vertical - g * dt, -30f);
        }

        float impact = MoveBody(dt);
        AnimateMove(dt, wish, impact);
    }

    void Jump()
    {
        vertical = JumpSpeed;
        if (platform != null)
        {
            Vector3 pv = platform.PointDelta(transform.position) / Time.deltaTime;
            pv.y = 0f;
            planar += Vector3.ClampMagnitude(pv, 4f);
        }
        platform = null;
        grounded = false;
        jumping = true;
        lastJump = -99f;
        lastGrounded = -99f;
        airStart = Time.time;
        jumpTime = 0f;
        airMove = Mathf.InverseLerp(0.8f, 3f, planar.magnitude);
        Play(Air, 0.08f);
    }

    /// Koşarken alçak engeli aş, havadayken kenarı tut, tırmanılabilir duvara yapış.
    bool AutoParkour(Vector3 wish, float amount)
    {
        Ledge ledge;
        if (grounded)
        {
            if (planar.magnitude > 2.6f && FindLedge(wish, 0.25f + planar.magnitude * 0.07f, 0.42f, vaultMax, out ledge))
            {
                StartVault(ledge);
                return true;
            }
            return amount > 0.5f && TryClimbWall(wish);
        }
        if (vertical < 4f)
        {
            if (FindLedge(wish, 0.4f, 0.85f, 1.98f, out ledge))
            {
                if (ledge.top - transform.position.y > 1.35f) StartHang(ledge); else StartMantle(ledge);
                return true;
            }
            if (vertical < 0f && FindLedge(wish, 0.3f, 0.3f, 0.85f, out ledge)) { StartVault(ledge); return true; }
            return TryClimbWall(wish);
        }
        return false;
    }

    /// CharacterController'ı yürütür; yere yeni değdiyse çarpma hızını döndürür.
    float MoveBody(float dt)
    {
        bool was = grounded;
        float falling = -vertical, before = transform.position.y;
        CollisionFlags flags = cc.Move((planar + Vector3.up * vertical) * dt);
        if ((flags & CollisionFlags.Above) != 0 && vertical > 0f) vertical = 0f;
        grounded = cc.isGrounded && vertical <= 0f;
        if (grounded)
        {
            // Basamak ve rampa: gövde sıçramasın, yumuşak yükselsin
            float dy = transform.position.y - before;
            if (was && Mathf.Abs(dy) > 0.02f) stepOffset = Mathf.Clamp(stepOffset - dy, -0.4f, 0.4f);
            lastGrounded = Time.time;
            jumping = false;
            FindPlatform();
            return was ? 0f : falling;
        }
        if (was)
        {
            airStart = Time.time;
            if (!jumping) vertical = Mathf.Max(vertical, 0f);
        }
        platform = null;
        return 0f;
    }

    void AnimateMove(float dt, Vector3 wish, float impact)
    {
        Vector3 v = cc.velocity;
        v.y = 0f;
        float actual = Mathf.Min(v.magnitude, planar.magnitude);
        animSpeed = Mathf.Lerp(animSpeed, actual, 1f - Mathf.Exp(-12f * dt));
        animator.SetFloat(SpeedId, animSpeed);
        animator.SetFloat(RateId, Mathf.Clamp(animSpeed / sprintSpeed, 1f, 1.4f));

        if (!grounded)
        {
            float js = JumpSpeed;
            jumpTime = Mathf.MoveTowards(jumpTime, Mathf.Max(jumpTime, Mathf.InverseLerp(js, -js * 1.1f, vertical)), 4f * dt);
            airMove = Mathf.MoveTowards(airMove, Mathf.InverseLerp(0.8f, 3f, planar.magnitude), 3f * dt);
            if (animState != Air && !jumping && Time.time - airStart > 0.1f)
            {
                jumpTime = 0.5f;
                Play(Air, 0.18f);
            }
            animator.SetFloat(JumpTimeId, Mathf.Min(jumpTime, 0.99f));
            animator.SetFloat(AirMoveId, airMove);
            return;
        }
        if (impact > 3f) Impact = Mathf.InverseLerp(5f, 18f, impact);
        if (impact > rollFallSpeed && wish != Vector3.zero || impact > 3f && SlideQueued) { lastSlide = -99f; StartRoll(wish); return; }
        if (animState == Air)
        {
            if (animSpeed < 1f && impact > 4f) { landUntil = Time.time + 0.5f; Play(Land, 0.06f); }
            else Play(Locomotion, 0.13f);
        }
        else if (animState == Land && (Time.time > landUntil || planar.magnitude > 1f)) Play(Locomotion, 0.18f);
        else if (animState != Land && animState != Locomotion) Play(Locomotion, 0.15f);
    }

    // ---------------------------------------------------------------- kayma ve takla
    void StartSlide()
    {
        mode = Mode.Slide;
        actionTime = 0f;
        planar = planar.normalized * Mathf.Max(planar.magnitude + 1.2f, 6.5f);
        SetHeight(LowHeight);
        Play(SlideAnim, 0.12f);
    }

    void UpdateSlide(float dt, Vector3 wish)
    {
        RidePlatform();
        actionTime += dt;
        bool roof = Blocked();
        float speed = roof ? Mathf.Max(3.5f, planar.magnitude) : Mathf.MoveTowards(planar.magnitude, 3.2f, 4.5f * dt);
        Vector3 dir = planar.normalized;
        if (wish != Vector3.zero) dir = Vector3.RotateTowards(dir, wish, 1.4f * dt, 0f);
        planar = dir * speed;
        Turn(dir, turnTime);
        vertical = grounded ? -4f : vertical - gravity * fallMultiplier * dt;
        MoveBody(dt);
        if (roof) return;
        if (JumpQueued) { EndLow(); Jump(); return; }
        if (actionTime > slideTime || !grounded && Time.time - lastGrounded > 0.15f) { EndLow(); Play(grounded ? Locomotion : Air, 0.2f); }
    }

    void StartRoll(Vector3 wish)
    {
        mode = Mode.Roll;
        actionTime = 0f;
        Vector3 dir = wish != Vector3.zero ? wish : transform.forward;
        transform.rotation = Quaternion.LookRotation(dir);
        planar = dir * Mathf.Clamp(planar.magnitude, 4.6f, 6.4f);
        SetHeight(LowHeight);
        Play(RollAnim, 0.06f);
    }

    void UpdateRoll(float dt, Vector3 wish)
    {
        RidePlatform();
        actionTime += dt;
        vertical = grounded ? -4f : vertical - gravity * fallMultiplier * dt;
        MoveBody(dt);
        animator.SetFloat(ActionTimeId, Mathf.Clamp01(actionTime / RollTime) * 0.999f);
        if (actionTime < RollTime || Blocked()) return;
        EndLow();
        if (wish == Vector3.zero) planar *= 0.4f;
        Play(grounded ? Locomotion : Air, 0.12f);
    }

    void EndLow()
    {
        SetHeight(StandHeight);
        mode = Mode.Move;
        animSpeed = planar.magnitude;
        animator.SetFloat(SpeedId, animSpeed);
        jumpTime = 0.5f;
    }

    void SetHeight(float h)
    {
        cc.height = h;
        cc.center = new Vector3(0f, h * 0.5f + 0.03f, 0f);
    }

    /// Ayağa kalkacak yer yok mu?
    bool Blocked()
    {
        Vector3 p = transform.position;
        return Physics.CheckCapsule(p + Vector3.up * 0.6f, p + Vector3.up * (StandHeight - 0.25f), 0.22f, solidMask, QueryTriggerInteraction.Ignore);
    }

    // ---------------------------------------------------------------- kenar bulma
    bool FindLedge(Vector3 dir, float reach, float minHeight, float maxHeight, out Ledge ledge)
    {
        ledge = new Ledge();
        Vector3 p = transform.position;
        RaycastHit wall, top;
        const float r = 0.12f;
        if (!Physics.CapsuleCast(p + Vector3.up * 0.25f, p + Vector3.up * Mathf.Max(0.4f, maxHeight - r - 0.02f), r, dir, out wall, cc.radius + reach, solidMask, QueryTriggerInteraction.Ignore)) return false;
        Vector3 n = wall.normal;
        if (Mathf.Abs(n.y) > 0.35f)
        {
            // Kapsül üst köşeye değdi: yan yüzün normalini yatay ışınla bul
            if (!wall.collider.Raycast(new Ray(new Vector3(p.x, wall.point.y - 0.08f, p.z), dir), out wall, 3f) || Mathf.Abs(wall.normal.y) > 0.35f) return false;   // rampa engel sayılmaz
            n = wall.normal;
        }
        n.y = 0f;
        if (n.sqrMagnitude < 0.1f) return false;
        n.Normalize();
        if (Vector3.Dot(dir, -n) < 0.55f) return false;
        Vector3 above = wall.point - n * 0.2f;
        above.y = p.y + maxHeight + 0.25f;
        if (!Physics.Raycast(above, Vector3.down, out top, maxHeight + 0.2f, solidMask, QueryTriggerInteraction.Ignore)) return false;
        float h = top.point.y - p.y;
        if (h < minHeight || h > maxHeight || top.normal.y < 0.8f) return false;
        // Üstte ayakta duracak yer
        Vector3 stand = top.point - n * 0.12f;
        if (Physics.CheckCapsule(stand + Vector3.up * 0.4f, stand + Vector3.up * 1.4f, 0.2f, solidMask, QueryTriggerInteraction.Ignore)) return false;
        ledge.wall = wall.point;
        ledge.normal = n;
        ledge.top = top.point.y;
        ledge.collider = top.collider;
        ledge.platform = top.collider.GetComponentInParent<MovingPlatform>();
        return true;
    }

    void BeginScripted(Mode next)
    {
        mode = next;
        actionTime = 0f;
        actionFrom = transform.position;
        actionRotation = transform.rotation;
        grounded = false;
        jumping = false;
        vertical = 0f;
        cc.enabled = false;
        Impact = 0f;
    }

    void EndScripted(float forwardSpeed, float upSpeed)
    {
        cc.enabled = true;
        mode = Mode.Move;
        planar = transform.forward * forwardSpeed;
        vertical = upSpeed;
        animSpeed = forwardSpeed;
        animator.SetFloat(SpeedId, animSpeed);
        lastYaw = transform.eulerAngles.y;
        airStart = Time.time;
        jumpTime = 0.5f;
        platform = null;
        // Zemine otur ki bir kare "havada" görünmesin
        cc.Move(Vector3.down * 0.06f);
        grounded = upSpeed <= 0f && cc.isGrounded;
        if (grounded) lastGrounded = Time.time;
    }

    void CarryAnchor()
    {
        if (platform == null) return;
        Vector3 d = platform.PointDelta(anchor);
        anchor += d;
        actionFrom += d;
        actionTo += d;
        normal = Quaternion.Euler(0f, platform.YawDelta, 0f) * normal;
    }

    // ---------------------------------------------------------------- engel aşma
    void StartVault(Ledge l)
    {
        float speed = Mathf.Clamp(planar.magnitude, 4f, sprintSpeed);
        platform = l.platform;
        BeginScripted(Mode.Vault);
        normal = l.normal;
        anchor = l.wall;
        // İnce engelin arkasına in, kalınsa üstüne çık
        Vector3 beyond = l.wall - l.normal * 1.45f;
        beyond.y = l.top + 0.3f;
        RaycastHit ground;
        Vector3 on = l.wall - l.normal * 0.75f;
        on.y = l.top;
        actionTo = on;
        if (Physics.Raycast(beyond, Vector3.down, out ground, 3f, solidMask, QueryTriggerInteraction.Ignore) && ground.normal.y > 0.7f)
        {
            Vector3 far = ground.point;
            if (!Physics.CheckCapsule(far + Vector3.up * 0.45f, far + Vector3.up * 1.4f, 0.22f, solidMask, QueryTriggerInteraction.Ignore)) actionTo = far;
        }
        Vector3 flat = actionTo - actionFrom;
        flat.y = 0f;
        actionLength = Mathf.Clamp(flat.magnitude / speed, 0.34f, 0.6f);
        actionRotation = Quaternion.LookRotation(-l.normal);
        // Kavis, el engelin üstüne basacak kadar yükselsin
        float rise = l.top - Mathf.Min(actionFrom.y, actionTo.y);
        climbPhase = Mathf.Max(0.25f, rise - (Mathf.Max(actionFrom.y, actionTo.y) - Mathf.Min(actionFrom.y, actionTo.y)) * 0.6f);
        planar = -l.normal * speed;
        Play(VaultAnim, 0.08f);
    }

    void UpdateVault(float dt)
    {
        CarryAnchor();
        actionTime += dt;
        float t = Mathf.Clamp01(actionTime / actionLength);
        Vector3 p = Vector3.Lerp(actionFrom, actionTo, t);
        p.y = Mathf.Lerp(actionFrom.y, actionTo.y, Smooth(t)) + climbPhase * Mathf.Sin(Mathf.PI * t) * 0.75f;
        transform.SetPositionAndRotation(p, Quaternion.Slerp(transform.rotation, actionRotation, 1f - Mathf.Exp(-18f * dt)));
        animator.SetFloat(ActionTimeId, t * 0.999f);
        if (t < 1f) return;
        EndScripted(planar.magnitude, 0f);
        Play(Locomotion, 0.12f);
    }

    // ---------------------------------------------------------------- asılma ve çıkma
    void StartHang(Ledge l)
    {
        platform = l.platform;
        BeginScripted(Mode.Hang);
        SetLedge(l);
        Play(HangAnim, 0.1f);
    }

    void SetLedge(Ledge l)
    {
        normal = l.normal;
        anchor = l.wall + l.normal * WallGap;
        anchor.y = l.top - HangHeight;
    }

    void UpdateHang(float dt, Vector3 wish, float amount)
    {
        CarryAnchor();
        actionTime += dt;
        float k = Smooth(Mathf.Clamp01(actionTime / 0.14f));
        transform.SetPositionAndRotation(Vector3.Lerp(actionFrom, anchor, k), Quaternion.Slerp(actionRotation, Quaternion.LookRotation(-normal), k));
        if (actionTime < 0.22f) return;
        float toward = amount > 0.4f ? Vector3.Dot(wish, -normal) : 0f;
        if (toward > 0.5f || JumpQueued)
        {
            if (toward < -0.5f) { WallLeap(); return; }
            lastJump = -99f;
            mode = Mode.Mantle;
            actionTime = 0f;
            actionFrom = anchor;
            actionLength = 0f;
            Play(MantleAnim, 0.1f);
        }
        else if (toward < -0.6f || SlideQueued)
        {
            lastSlide = -99f;
            grabBlocked = Time.time + 0.45f;
            EndScripted(0f, -0.5f);
            Play(Air, 0.15f);
        }
    }

    void StartMantle(Ledge l)
    {
        float height = l.top - transform.position.y;
        platform = l.platform;
        BeginScripted(Mode.Mantle);
        SetLedge(l);
        // Alçak kenarda hareketin ortasından başla
        float t = 0f;
        while (t < 0.6f && MantleUp(t) < 1f - height / HangHeight) t += 0.01f;
        actionLength = t;                    // başlangıç zamanı (0..1)
        actionTime = t * MantleTime;
        Play(MantleAnim, 0.12f);
    }

    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    static float MantleUp(float t) { return Smooth((t - 0.06f) / 0.56f); }
    static float MantleFwd(float t) { return Smooth((t - 0.5f) / 0.42f); }

    void UpdateMantle(float dt)
    {
        CarryAnchor();
        actionTime += dt;
        float t = Mathf.Clamp01(actionTime / MantleTime);
        Vector3 p = anchor + Vector3.up * (HangHeight * MantleUp(t)) - normal * (MantleForward * MantleFwd(t));
        float k = Smooth(Mathf.Clamp01((t - actionLength) * MantleTime / 0.14f));
        transform.SetPositionAndRotation(k < 1f ? Vector3.Lerp(actionFrom, p, k) : p, Quaternion.Slerp(actionRotation, Quaternion.LookRotation(-normal), k));
        animator.SetFloat(ActionTimeId, t * 0.999f);
        // Oyuncu ilerlemek istiyorsa doğrulmayı bekletme
        bool go = t > 0.86f && GameInput.Move.magnitude > 0.4f;
        if (t < 1f && !go) return;
        EndScripted(go ? 2.2f : 0f, 0f);
        Play(Locomotion, go ? 0.2f : 0.15f);
    }

    // ---------------------------------------------------------------- duvara tırmanma
    bool WallAt(Vector3 origin, Vector3 dir, float distance, out RaycastHit hit)
    {
        return Physics.Raycast(origin, dir, out hit, distance, solidMask, QueryTriggerInteraction.Ignore) && hit.collider.GetComponent<ClimbWall>() != null;
    }

    bool TryClimbWall(Vector3 dir)
    {
        RaycastHit hit;
        if (Time.time < grabBlocked || !WallAt(transform.position + Vector3.up * 1.2f, dir, cc.radius + 0.35f, out hit)) return false;
        if (Vector3.Dot(dir, -hit.normal) < 0.6f) return false;
        platform = null;
        BeginScripted(Mode.Climb);
        normal = hit.normal;
        anchor = hit.point + normal * WallGap;
        anchor.y = transform.position.y + 0.25f;
        climbPhase = 0f;
        climbSide = 0f;
        Play(ClimbAnim, 0.14f);
        return true;
    }

    void UpdateClimb(float dt, Vector2 input)
    {
        actionTime += dt;
        Vector3 right = Vector3.Cross(Vector3.up, -normal);
        // Yatay yön kameraya göre
        float sideSign = cameraTransform != null && Vector3.Dot(cameraTransform.right, right) < -0.2f ? -1f : 1f;
        Vector2 move = actionTime < 0.2f ? Vector2.zero : new Vector2(input.x * sideSign, input.y);
        if (Mathf.Abs(move.x) < 0.25f) move.x = 0f;
        if (Mathf.Abs(move.y) < 0.25f) move.y = 0f;

        if (JumpQueued && actionTime > 0.15f) { WallLeap(); return; }
        if (SlideQueued) { lastSlide = -99f; DropFromWall(); return; }

        Vector3 next = anchor + (right * move.x * 0.8f + Vector3.up * move.y) * (climbSpeed * dt);
        RaycastHit hit;
        // Yana giderken duvar bitiyorsa dur
        if (move.x != 0f && !WallAt(next + Vector3.up * 1.2f + right * Mathf.Sign(move.x) * 0.28f, -normal, 0.9f, out hit)) { next.x = anchor.x; next.z = anchor.z; move.x = 0f; }
        if (move.y > 0f)
        {
            Ledge l;
            if (FindLedge(-normal, 0.35f, 1.2f, HangHeight + 0.02f, out l)) { climbPhase = 0f; StartMantle(l); return; }
            if (!WallAt(next + Vector3.up * 1.75f, -normal, 0.9f, out hit)) { next.y = anchor.y; move.y = 0f; }
        }
        else if (move.y < 0f && Physics.Raycast(anchor + Vector3.up * 0.3f, Vector3.down, 0.42f, solidMask, QueryTriggerInteraction.Ignore)) { DropFromWall(); return; }

        climbPhase += (next.y - anchor.y) / ClimbCycleUp - Vector3.Dot(next - anchor, right) / ClimbCycleSide;
        anchor = next;
        climbSide = Mathf.MoveTowards(climbSide, Mathf.Abs(move.x) > Mathf.Abs(move.y) ? 1f : 0f, 5f * dt);
        animator.SetFloat(ClimbSideId, climbSide);
        animator.SetFloat(ActionTimeId, Mathf.Repeat(climbPhase, 1f) * 0.999f);
        float k = Smooth(Mathf.Clamp01(actionTime / 0.18f));
        transform.SetPositionAndRotation(Vector3.Lerp(actionFrom, anchor, k), Quaternion.Slerp(actionRotation, Quaternion.LookRotation(-normal), k));
    }

    void DropFromWall()
    {
        grabBlocked = Time.time + 0.4f;
        EndScripted(0f, 0f);
        Play(Locomotion, 0.2f);
    }

    /// Duvardan geriye sıçra
    void WallLeap()
    {
        lastJump = -99f;
        grabBlocked = Time.time + 0.35f;
        transform.rotation = Quaternion.LookRotation(normal);
        EndScripted(5f, JumpSpeed * 0.85f);
        jumping = true;
        jumpTime = 0f;
        airMove = 1f;
        lastGrounded = -99f;
        Play(Air, 0.1f);
    }

    // ---------------------------------------------------------------- yardımcılar
    void RidePlatform()
    {
        if (platform == null || !grounded) return;
        cc.Move(platform.PointDelta(transform.position));
        transform.Rotate(0f, platform.YawDelta, 0f);
        lastYaw += platform.YawDelta;
    }

    void FindPlatform()
    {
        RaycastHit hit;
        Vector3 origin = transform.position + Vector3.up * (cc.radius + 0.1f);
        platform = Physics.SphereCast(origin, cc.radius * 0.9f, Vector3.down, out hit, 0.35f, solidMask, QueryTriggerInteraction.Ignore)
            ? hit.collider.GetComponentInParent<MovingPlatform>() : null;
    }

    void Turn(Vector3 dir, float time)
    {
        if (dir == Vector3.zero) return;
        float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0f, Mathf.SmoothDampAngle(transform.eulerAngles.y, yaw, ref turnVelocity, time), 0f);
    }

    /// Dönüşte içe yatma, hızlanınca öne eğilme, basamakta yumuşama.
    void UpdateBody(float dt)
    {
        if (visual == null) return;
        float yaw = transform.eulerAngles.y;
        float rate = Mathf.DeltaAngle(lastYaw, yaw) / dt;
        lastYaw = yaw;
        bool free = mode == Mode.Move || mode == Mode.Slide;
        float speed = planar.magnitude;
        float wantRoll = free && grounded ? Mathf.Clamp(-rate * speed * 0.011f, -17f, 17f) : 0f;
        float accel = Vector3.Dot(planar - lastPlanar, transform.forward) / dt;
        lastPlanar = planar;
        float wantPitch = free && grounded ? Mathf.Clamp(accel * 0.45f, -9f, 9f) : 0f;
        float s = 1f - Mathf.Exp(-9f * dt);
        lean = Mathf.Lerp(lean, wantRoll, s);
        pitchLean = Mathf.Lerp(pitchLean, wantPitch, s);
        stepOffset = Mathf.Lerp(stepOffset, 0f, 1f - Mathf.Exp(-14f * dt));
        visual.localRotation = Quaternion.Euler(pitchLean, 0f, lean);
        visual.localPosition = new Vector3(0f, stepOffset, 0f);
    }

    void Play(int state, float fade)
    {
        animState = state;
        if (animator != null) animator.CrossFadeInFixedTime(state, fade, 0);
    }
}
