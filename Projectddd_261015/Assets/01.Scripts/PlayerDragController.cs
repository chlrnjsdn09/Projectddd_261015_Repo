using UnityEngine;

/// <summary>
/// Player를 커서(마우스/터치) 드래그로 직접 움직이는 컨트롤러.
/// BoxCollider2D가 필요하며, 클릭 지점과 오브젝트 중심의 오프셋을 유지해 자연스럽게 따라오게 한다.
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class PlayerDragController : MonoBehaviour
{
    [SerializeField] bool clampToCamera = true;
    [SerializeField] float padding = 0.5f;

    Camera mainCam;
    Collider2D col;
    bool dragging;
    Vector3 offset;

    void Awake()
    {
        mainCam = Camera.main;
        if (mainCam == null)
            mainCam = FindFirstObjectByType<Camera>();
        col = GetComponent<Collider2D>();
    }

    void Update()
    {
        if (mainCam == null || col == null)
            return;

        // --- Touch ---
        if (Input.touchCount > 0)
        {
            Touch touch = Input.GetTouch(0);
            Vector3 world = ScreenToWorld(touch.position);
            if (touch.phase == TouchPhase.Began)
            {
                if (col.OverlapPoint(world))
                {
                    dragging = true;
                    offset = transform.position - world;
                }
            }
            else if ((touch.phase == TouchPhase.Moved || touch.phase == TouchPhase.Stationary) && dragging)
            {
                MoveTo(world + offset);
            }
            else if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
            {
                dragging = false;
            }
            return;
        }

        // --- Mouse ---
        if (Input.GetMouseButtonDown(0))
        {
            Vector3 world = ScreenToWorld(Input.mousePosition);
            if (col.OverlapPoint(world))
            {
                dragging = true;
                offset = transform.position - world;
            }
        }
        else if (Input.GetMouseButton(0) && dragging)
        {
            MoveTo(ScreenToWorld(Input.mousePosition) + offset);
        }
        else if (Input.GetMouseButtonUp(0))
        {
            dragging = false;
        }
    }

    Vector3 ScreenToWorld(Vector3 screenPos)
    {
        screenPos.z = Mathf.Abs(mainCam.transform.position.z - transform.position.z);
        Vector3 world = mainCam.ScreenToWorldPoint(screenPos);
        world.z = 0f;
        return world;
    }

    void MoveTo(Vector3 target)
    {
        target.z = 0f;
        if (clampToCamera && mainCam != null && mainCam.orthographic)
        {
            float halfH = mainCam.orthographicSize;
            float halfW = halfH * mainCam.aspect;
            Vector3 camPos = mainCam.transform.position;
            target.x = Mathf.Clamp(target.x, camPos.x - halfW + padding, camPos.x + halfW - padding);
            target.y = Mathf.Clamp(target.y, camPos.y - halfH + padding, camPos.y + halfH - padding);
        }
        transform.position = target;
    }
}
