using System.Collections;
using UnityEngine;

/// <summary>
/// Isometric camera pan (right-click drag / middle-drag / single-finger touch) and
/// zoom (scroll wheel / two-finger pinch).  Attach to the Main Camera.
///
/// Pan uses ray–plane intersection at Y = 0 so the finger/cursor always tracks
/// the exact world point it grabbed — no speed tuning needed.
///
/// Also provides a scripted focus-to-hex move (FocusHex / RestoreView) used by the
/// hex building-management feature.  While InputLocked, manual pan/zoom is suspended.
/// </summary>
[RequireComponent(typeof(Camera))]
public class CameraController : MonoBehaviour
{
    [SerializeField] float _zoomMin  = 8f;    // close-up — about 3–4 hexes visible
    [SerializeField] float _zoomMax  = 120f; // full-map overview (room for the steeper angle)
    [SerializeField] float _zoomStep = 14f;  // world units per scroll-wheel tick

    private Camera  _cam;
    private bool    _dragging;
    private Vector3 _dragAnchor;   // world-space point we grabbed

    /// <summary>When true, manual pan/zoom is suspended (e.g. while managing a hex).</summary>
    public bool InputLocked { get; set; }

    private Vector3   _savedPos;
    private float     _savedSize;
    private bool      _hasSaved;
    private Coroutine _focusCo;

    void Awake() => _cam = GetComponent<Camera>();

    void Update()
    {
        if (InputLocked) return;
        MousePan();
        MouseZoom();
        TouchInput();
    }

    // ── Scripted focus (used by hex management) ─────────────────────────────────

    /// <summary>Smoothly frames a single hex; saves the prior view for RestoreView().</summary>
    public void FocusHex(HexTile tile, float targetSize = 11f, float dur = 0.45f,
                         System.Action onArrived = null)
    {
        if (tile == null) { onArrived?.Invoke(); return; }
        if (!_hasSaved) { _savedPos = transform.position; _savedSize = _cam.orthographicSize; _hasSaved = true; }
        Vector3 target = tile.transform.position - transform.forward * 60f;
        if (_focusCo != null) StopCoroutine(_focusCo);
        _focusCo = StartCoroutine(Tween(target, targetSize, dur, onArrived));
    }

    /// <summary>Returns to the view saved by the last FocusHex.</summary>
    public void RestoreView(float dur = 0.40f, System.Action onDone = null)
    {
        if (!_hasSaved) { onDone?.Invoke(); return; }
        if (_focusCo != null) StopCoroutine(_focusCo);
        _hasSaved = false;
        _focusCo = StartCoroutine(Tween(_savedPos, _savedSize, dur, onDone));
    }

    IEnumerator Tween(Vector3 toPos, float toSize, float dur, System.Action done)
    {
        Vector3 fromPos = transform.position;
        float   fromSize = _cam.orthographicSize;
        float   t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
            transform.position   = Vector3.Lerp(fromPos, toPos, k);
            _cam.orthographicSize = Mathf.Lerp(fromSize, toSize, k);
            yield return null;
        }
        transform.position    = toPos;
        _cam.orthographicSize = toSize;
        _focusCo = null;
        done?.Invoke();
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
        // Block map zoom when the cursor is over a UI element (Mac scroll-wheel testing) so scrolling
        // a panel doesn't also dolly the world camera. Mobile pinch (TouchInput) is unaffected.
        if (UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) return;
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
