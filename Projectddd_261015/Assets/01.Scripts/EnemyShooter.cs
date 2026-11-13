using UnityEngine;

/// <summary>
/// 제자리에 머물며 Player를 바라보고 일정 간격으로 총알을 발사한다.
/// </summary>
public class EnemyShooter : MonoBehaviour
{
    [SerializeField] private Transform player;
    [SerializeField] GameObject bulletPrefab;
    [SerializeField] float fireInterval = 1f;
    [SerializeField] float bulletSpeed = 5f;
    [SerializeField] float spawnDistance = 0.6f;
    [SerializeField] bool homingEnabled = true;
    [SerializeField] float homingTurnSpeed = 150f;
    [SerializeField] float homingDelay = 0f;

    float timer;

    void Awake()
    {
        if (player == null)
        {
            GameObject found = GameObject.FindWithTag("Player");
            if (found == null)
                found = GameObject.Find("Player");
            if (found != null)
                player = found.transform;
        }
    }

    /// <summary>
    /// 추격/조준 대상으로 사용할 Player Transform을 지정한다.
    /// </summary>
    public void SetPlayer(Transform target)
    {
        player = target;
    }

    void Update()
    {
        if (player == null || bulletPrefab == null)
            return;

        Vector2 dir = (Vector2)player.position - (Vector2)transform.position;
        if (dir.sqrMagnitude < 0.0001f)
            return;

        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
        transform.rotation = Quaternion.Euler(0f, 0f, angle);

        timer += Time.deltaTime;
        if (timer >= fireInterval)
        {
            timer = 0f;
            Fire(dir.normalized);
        }
    }

    void Fire(Vector2 direction)
    {
        Vector3 spawnPos = transform.position + (Vector3)(direction * spawnDistance);
        GameObject bullet = Instantiate(bulletPrefab, spawnPos, Quaternion.identity);
        Bullet bulletScript = bullet.GetComponent<Bullet>();
        if (bulletScript != null)
        {
            bulletScript.SetDirection(direction, bulletSpeed);
            bulletScript.ApplyHomingSettings(homingEnabled, homingTurnSpeed, homingDelay);
            bulletScript.SetHomingTarget(player);
        }
    }
}
