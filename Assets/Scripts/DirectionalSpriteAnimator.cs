using UnityEngine;

/// <summary>
/// Billboarded directional sprite animator for the isometric hex scene.
///
/// Loads frames at runtime from  Resources/Sprites/{CharacterName}/{anim_dir}/{N}.png.
/// Five explicit directions are stored; the three "left" variants are obtained by
/// flipping the SpriteRenderer on X.
///
/// Screen-space axes for camera Euler(30, 45, 0):
///   screen-right = (worldX - worldZ) × 0.707
///   screen-up    = (worldX + worldZ) × 0.707   (away from camera = "up" on screen)
/// </summary>
public class DirectionalSpriteAnimator : MonoBehaviour
{
    public enum State { Idle, Walk, Attack }

    public string CharacterName = "Hero";

    private const float IDLE_FPS   = 6f;
    private const float WALK_FPS   = 10f;
    private const float ATTACK_FPS = 14f;
    private const float PIXELS_PER_UNIT = 64f;

    // Five explicit half-plane directions (mirrors cover the rest)
    private static readonly string[] Dirs = { "down", "down_right", "right", "up_right", "up" };

    private Sprite[][] _idleFrames = new Sprite[5][];
    private Sprite[][] _walkFrames = new Sprite[5][];  // uses "jump_*" source frames

    private SpriteRenderer _sr;
    private State _state   = State.Idle;
    private int   _dirIdx  = 2;      // 0=down … 4=up
    private bool  _flip    = false;
    private float _elapsed = 0f;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    void Awake()
    {
        _sr = gameObject.AddComponent<SpriteRenderer>();
        _sr.sortingLayerName = "Default";
        _sr.sortingOrder     = 20;
    }

    void Start()
    {
        LoadAllFrames();
    }

    void LateUpdate()
    {
        // Billboard — always face the camera
        if (Camera.main != null)
            transform.rotation = Quaternion.LookRotation(
                Camera.main.transform.forward,
                Camera.main.transform.up);

        float fps = _state == State.Idle   ? IDLE_FPS :
                    _state == State.Walk   ? WALK_FPS  : ATTACK_FPS;

        _elapsed += Time.deltaTime * fps;

        var frames = CurrentFrames();
        if (frames != null && frames.Length > 0)
            _sr.sprite = frames[(int)_elapsed % frames.Length];

        _sr.flipX = _flip;
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public void SetState(State s)
    {
        if (_state == s) return;
        _state   = s;
        _elapsed = 0f;
    }

    /// <summary>
    /// Updates the facing direction from a world-space movement vector (XZ).
    /// Call this each frame while the unit is moving.
    /// </summary>
    public void SetWorldMovement(Vector3 delta)
    {
        if (delta.sqrMagnitude < 0.001f) return;

        // Project world XZ onto isometric screen axes
        float sx = (delta.x - delta.z) * 0.7071f;   // positive = screen right
        float sy = (delta.x + delta.z) * 0.7071f;   // positive = screen up (away from cam)

        float angle = Mathf.Atan2(sy, sx) * Mathf.Rad2Deg;
        if (angle < 0f) angle += 360f;

        int octant = Mathf.RoundToInt(angle / 45f) % 8;
        // 0=right, 1=up-right, 2=up, 3=up-left, 4=left, 5=down-left, 6=down, 7=down-right
        switch (octant)
        {
            case 0: _dirIdx = 2; _flip = false; break;  // right
            case 1: _dirIdx = 3; _flip = false; break;  // up-right
            case 2: _dirIdx = 4; _flip = false; break;  // up
            case 3: _dirIdx = 3; _flip = true;  break;  // up-left (mirror up-right)
            case 4: _dirIdx = 2; _flip = true;  break;  // left    (mirror right)
            case 5: _dirIdx = 1; _flip = true;  break;  // down-left
            case 6: _dirIdx = 0; _flip = false; break;  // down
            default: _dirIdx = 1; _flip = false; break; // down-right
        }
    }

    // ── Frame loading ─────────────────────────────────────────────────────────

    Sprite[] CurrentFrames()
    {
        var pool = (_state == State.Idle) ? _idleFrames : _walkFrames;
        return (pool != null && _dirIdx < pool.Length) ? pool[_dirIdx] : null;
    }

    void LoadAllFrames()
    {
        for (int d = 0; d < Dirs.Length; d++)
        {
            _idleFrames[d] = LoadDir($"idle_{Dirs[d]}");
            _walkFrames[d] = LoadDir($"jump_{Dirs[d]}");
            // Walk falls back to idle if jump frames are missing
            if (_walkFrames[d] == null || _walkFrames[d].Length == 0)
                _walkFrames[d] = _idleFrames[d];
        }
    }

    Sprite[] LoadDir(string animName)
    {
        string path = $"Sprites/{CharacterName}/{animName}";
        var textures = Resources.LoadAll<Texture2D>(path);
        if (textures == null || textures.Length == 0) return null;

        // Sort numerically by filename (0.png, 1.png, ...)
        System.Array.Sort(textures, (a, b) =>
        {
            int ia = 0, ib = 0;
            int.TryParse(a.name, out ia);
            int.TryParse(b.name, out ib);
            return ia.CompareTo(ib);
        });

        var sprites = new Sprite[textures.Length];
        for (int i = 0; i < textures.Length; i++)
        {
            var tex = textures[i];
            sprites[i] = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.25f),   // pivot: slightly below centre-bottom
                PIXELS_PER_UNIT);
        }
        return sprites;
    }
}
