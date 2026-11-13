using UnityEngine;

/// <summary>
/// 발사된 총알을 지정 방향으로 이동시키고 수명이 다하면 제거한다.
/// homingEnabled가 켜져 있고 타겟이 있으면 매 프레임 제한 각속도로 방향을 꺾는다.
/// </summary>
public class Bullet : MonoBehaviour
{
    [SerializeField] float speed = 5f;
    [SerializeField] float lifeTime = 3f;
    [SerializeField] bool homingEnabled = true;
    [SerializeField] float turnSpeed = 150f;
    [SerializeField] float homingDelay = 0f;

    Transform target;
    Vector2 direction = Vector2.up;
    float age;

    public void SetDirection(Vector2 dir, float speedOverride = -1f)
    {
        if (dir.sqrMagnitude > 0.0001f)
            direction = dir.normalized;
        if (speedOverride > 0f)
            speed = speedOverride;
        if (direction != Vector2.zero)
            transform.up = direction;
    }

    public void SetHomingTarget(Transform t)
    {
        target = t;
    }

    public void ApplyHomingSettings(bool enabled, float turnSpeedDeg, float delay)
    {
        homingEnabled = enabled;
        turnSpeed = turnSpeedDeg;
        homingDelay = delay;
    }

    void Update()
    {
        age += Time.deltaTime;

        if (homingEnabled && target != null && age >= homingDelay)
        {
            Vector2 toTarget = (Vector2)target.position - (Vector2)transform.position;
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                float current = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
                float desired = Mathf.Atan2(toTarget.y, toTarget.x) * Mathf.Rad2Deg;
                float next = Mathf.MoveTowardsAngle(current, desired, turnSpeed * Time.deltaTime);
                direction = new Vector2(Mathf.Cos(next * Mathf.Deg2Rad), Mathf.Sin(next * Mathf.Deg2Rad));
                transform.up = direction;
            }
        }

        transform.Translate(direction.normalized * speed * Time.deltaTime, Space.World);
        if (age >= lifeTime)
            Destroy(gameObject);
    }
}
