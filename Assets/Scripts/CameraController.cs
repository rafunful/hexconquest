using UnityEngine;

/// <summary>
/// Isometric camera pan (right-click drag / middle-drag / single-finger touch) and
/// zoom (scroll wheel / two-finger pinch).  Attach to the Main Camera.
///
/// Pan uses ray–plane intersection at Y = 0 so the finger/cursor always tracks
/// the exact world point it grabbed — no speed tuning needed.
/// </summary>
[RequireComponent(typeof(Camera))]
public class CameraController : MonoBehaviour
{
    [SerializeField] float _zoomMin  = 8f;    // close-up — about 3–4 hexes visible
    [SerializeField] float _zoomMax  = 95f;  // full 216×188 WU map overview
    [SerializeField] float _zoomStep = 14f;  // world units per scroll-wheel tick

    private Camera  _cam;
    private bool    _dragging;
    private Vector3 _dragAnchor;   // world-space point we grabbed

    void Awake() => _cam = GetComponent<Camera>();

    void Update()
    {
        MousePan();
        MouseZoom();
        TouchInput();
    }

    // ── Mouse ─────────────────────────────────────────────────────────────────

    void MousePan()
    {
        if (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2))
        {
            _dragAnchor = MapPlaneHit(Input.mousePosition);
            _dragging   = true;
        }
        if (_dragging && (Input.GetMouseButton(1) || Input.GetMouseButton(2)))
            transform.position += _dragAnchor - MapPlaneHit(Input.mousePosition);
        if (Input.GetMouseButtonUp(1) || Input.GetMouseButtonUp(2))
            _dragging = false;
    }

    void MouseZoom()
    {
        float s = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Abs(s) > 0.001f)
            Zoom(-s * _zoomStep);
    }

    // ── Touch ─────────────────────────────────────────────────────────────────

    void TouchInput()
    {
        if (Input.touchCount == 1)
        {
            var t = Input.GetTouch(0);
            if (t.phase == TouchPhase.Began)
            {
                _dragAnchor = MapPlaneHit(t.position);
                _dragging   = true;
            }
            if (_dragging && t.phase == TouchPhase.Moved)
                transform.position += _dragAnchor - MapPlaneHit(t.position);
        }

        if (Input.touchCount == 2)
        {
            var t0 = Input.GetTouch(0);
            var t1 = Input.GetTouch(1);
            float prev = ((t0.position - t0.deltaPosition) -
                          (t1.position - t1.deltaPosition)).magnitude;
            float curr = (t0.position - t1.position).magnitude;
            if (prev > 1f) Zoom((1f - curr / prev) * _cam.orthographicSize);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    void Zoom(float delta)
        => _cam.orthographicSize = Mathf.Clamp(_cam.orthographicSize + delta, _zoomMin, _zoomMax);

    /// <summary>
    /// Returns the world-space point where a screen-space ray intersects Y = 0.
    /// Falls back to the camera position if the ray is nearly parallel to the plane.
    /// </summary>
    Vector3 MapPlaneHit(Vector2 screen)
    {
        Ray   ray   = _cam.ScreenPointToRay(screen);
        float denom = ray.direction.y;
        if (Mathf.Abs(denom) < 1e-5f) return transform.position;
        float t = -ray.origin.y / denom;
        return ray.origin + ray.direction * t;
    }
}
