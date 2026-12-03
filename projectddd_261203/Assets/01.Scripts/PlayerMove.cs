using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// WASD 이동 + Space 점프 + 충돌 처리. (새 Input System 사용)
/// Rigidbody 물리로 움직이기 때문에 벽/큐브 등 Collider가 있는 오브젝트에 막히고,
/// Rigidbody가 달린 오브젝트는 밀 수 있습니다.
/// 카메라가 바라보는 방향 기준으로 움직이므로 쿼터뷰(아이소메트릭) 카메라에서도 자연스럽습니다.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CapsuleCollider))]
public class PlayerMove : MonoBehaviour
{
    [Header("이동")]
    public float moveSpeed = 5f;
    public float turnSpeed = 720f;              // 초당 회전 각도
    public bool cameraRelative = true;          // 카메라 방향 기준으로 이동할지

    [Header("점프")]
    public float jumpHeight = 1.5f;             // 점프 최고 높이(유닛)
    public float fallMultiplier = 2f;           // 떨어질 때 더 빨리 떨어지게 (묵직한 느낌)
    public float coyoteTime = 0.1f;             // 발판에서 막 떨어진 직후에도 점프 허용하는 시간
    public float jumpBufferTime = 0.1f;         // 착지 직전에 누른 점프도 인정하는 시간

    [Header("바닥 체크")]
    public LayerMask groundMask = ~0;           // 바닥으로 인정할 레이어 (기본: 전부)
    public float groundCheckDistance = 0.1f;

    [Header("충돌")]
    public bool logCollisions = false;          // 부딪힌 오브젝트 이름을 Console에 출력

    [Header("참조 (비워두면 자동)")]
    public Transform cameraTransform;

    public bool IsGrounded { get; private set; }

    Rigidbody rb;
    CapsuleCollider capsule;
    Vector3 moveDir;
    float lastGroundedTime = -999f;
    float lastJumpPressedTime = -999f;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();

        rb.constraints = RigidbodyConstraints.FreezeRotation;     // 넘어지지 않게
        rb.interpolation = RigidbodyInterpolation.Interpolate;    // 카메라 추적 시 떨림 방지
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // 빠를 때 벽 뚫림 방지

        // 마찰 0 재질: 공중에서 벽에 붙어 멈추는 현상 방지
        if (capsule.sharedMaterial == null)
        {
            var mat = new PhysicsMaterial("PlayerNoFriction");
            mat.dynamicFriction = 0f;
            mat.staticFriction = 0f;
            mat.frictionCombine = PhysicsMaterialCombine.Minimum;
            capsule.material = mat;
        }

        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
    }

    void Update()
    {
        Keyboard kb = Keyboard.current;
        Vector2 input = ReadWASD(kb);

        if (cameraRelative && cameraTransform != null)
        {
            Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(cameraTransform.right, Vector3.up).normalized;
            moveDir = forward * input.y + right * input.x;
        }
        else
        {
            moveDir = new Vector3(input.x, 0f, input.y);
        }
        if (moveDir.sqrMagnitude > 1f) moveDir.Normalize();

        if (kb != null && kb.spaceKey.wasPressedThisFrame) lastJumpPressedTime = Time.time;
    }

    void FixedUpdate()
    {
        CheckGround();

        // 수평 이동 (수직 속도는 물리에 맡김)
        Vector3 v = rb.linearVelocity;
        v.x = moveDir.x * moveSpeed;
        v.z = moveDir.z * moveSpeed;

        // 점프
        bool canJump = Time.time - lastGroundedTime <= coyoteTime;
        bool wantsJump = Time.time - lastJumpPressedTime <= jumpBufferTime;
        if (canJump && wantsJump)
        {
            v.y = Mathf.Sqrt(2f * jumpHeight * -Physics.gravity.y);
            lastJumpPressedTime = -999f;
            lastGroundedTime = -999f;     // 공중 연속 점프 방지
        }

        rb.linearVelocity = v;

        // 떨어질 때 중력 추가
        if (rb.linearVelocity.y < 0f)
            rb.AddForce(Physics.gravity * (fallMultiplier - 1f), ForceMode.Acceleration);

        // 이동 방향으로 몸 돌리기
        if (moveDir.sqrMagnitude > 0.001f)
        {
            Quaternion target = Quaternion.LookRotation(moveDir, Vector3.up);
            rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, target, turnSpeed * Time.fixedDeltaTime));
        }
    }

    void CheckGround()
    {
        // 캡슐 아래쪽 반구 위치에서 아래로 짧게 SphereCast
        Vector3 center = transform.TransformPoint(capsule.center);
        float scale = Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
        float radius = capsule.radius * scale * 0.95f;
        float halfHeight = capsule.height * transform.lossyScale.y * 0.5f;
        Vector3 origin = center + Vector3.down * (halfHeight - radius - 0.02f);

        IsGrounded = false;
        RaycastHit[] hits = Physics.SphereCastAll(origin, radius, Vector3.down, groundCheckDistance + 0.02f, groundMask, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit h in hits)
        {
            if (h.collider == capsule || h.collider.transform.IsChildOf(transform)) continue;
            if (h.normal.y < 0.6f) continue;   // 가파른 벽은 바닥 아님
            IsGrounded = true;
            break;
        }

        if (IsGrounded && rb.linearVelocity.y <= 0.01f) lastGroundedTime = Time.time;
    }

    void OnCollisionEnter(Collision collision)
    {
        if (logCollisions) Debug.Log($"[Player] 충돌: {collision.gameObject.name}", collision.gameObject);
    }

    static Vector2 ReadWASD(Keyboard kb)
    {
        if (kb == null) return Vector2.zero;

        float x = 0f, y = 0f;
        if (kb.wKey.isPressed) y += 1f;
        if (kb.sKey.isPressed) y -= 1f;
        if (kb.dKey.isPressed) x += 1f;
        if (kb.aKey.isPressed) x -= 1f;
        return new Vector2(x, y);
    }
}
