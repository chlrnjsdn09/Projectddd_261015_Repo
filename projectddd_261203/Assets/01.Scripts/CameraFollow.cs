using UnityEngine;

/// <summary>
/// 카메라가 대상(Player)을 따라갑니다.
/// 시작할 때 카메라와 대상 사이의 거리/각도를 그대로 기억해서 유지하므로,
/// 씬에서 원하는 구도로 카메라를 먼저 배치해 두면 됩니다.
/// </summary>
public class CameraFollow : MonoBehaviour
{
    public Transform target;                 // 비워두면 "Player" 이름/태그로 자동 검색
    public float smoothTime = 0.15f;         // 0이면 즉시 따라감

    Vector3 offset;
    Vector3 velocity;

    void Start()
    {
        if (target == null)
        {
            GameObject found = GameObject.FindWithTag("Player");
            if (found == null) found = GameObject.Find("Player");
            if (found != null) target = found.transform;
        }

        if (target == null)
        {
            Debug.LogWarning("CameraFollow: 따라갈 대상(target)이 없습니다.", this);
            enabled = false;
            return;
        }

        offset = transform.position - target.position;
    }

    void LateUpdate()
    {
        Vector3 desired = target.position + offset;
        transform.position = smoothTime > 0f
            ? Vector3.SmoothDamp(transform.position, desired, ref velocity, smoothTime)
            : desired;
    }
}
