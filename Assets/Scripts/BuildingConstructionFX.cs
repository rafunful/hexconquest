using UnityEngine;

/// <summary>
/// Visual driver for a settlement while it is being built or upgraded: tints the whole
/// mesh a translucent yellow that slowly pulses, and floats a billboarded countdown
/// above it. Added by HexTile.SpawnSettlementVisual(construction:true) / SetSettlementUpgrading;
/// removed when the settlement completes (mesh rebuilt opaque) or is cancelled (destroyed).
/// </summary>
public class BuildingConstructionFX : MonoBehaviour
{
    private HexTile  _tile;
    private Material _mat;
    private TextMesh _tm;
    private GameObject _timer;
    private float    _t;

    static readonly Color YellowTint = new Color(1f, 0.85f, 0.15f);

    public void InitSettlement(HexTile tile) { Setup(tile); }

    void Setup(HexTile tile)
    {
        _tile = tile;

        // Unlit transparent material (Sprites/Default) — reliably renders as semi-transparent
        // yellow regardless of scene lighting; shared across all parts so they pulse together.
        _mat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
        _mat.color = new Color(YellowTint.r, YellowTint.g, YellowTint.b, 0.45f);
        _mat.renderQueue = 3000;

        foreach (var r in GetComponentsInChildren<Renderer>())
            if (r is MeshRenderer) r.sharedMaterial = _mat;

        BuildTimer();
    }

    void BuildTimer()
    {
        _timer = new GameObject("BuildTimer");
        _timer.transform.SetParent(transform, false);
        _timer.transform.localPosition = new Vector3(0f, 1.05f, 0f);

        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                 ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
        _tm = _timer.AddComponent<TextMesh>();
        _tm.font          = font;
        _tm.fontSize      = 64;
        _tm.characterSize = 0.08f;
        _tm.anchor        = TextAnchor.MiddleCenter;
        _tm.alignment     = TextAlignment.Center;
        _tm.fontStyle     = FontStyle.Bold;
        _tm.color         = new Color(1f, 0.92f, 0.25f);
        var mr = _timer.GetComponent<MeshRenderer>();
        if (font != null) mr.sharedMaterial = font.material;
        mr.sortingOrder = 60;
    }

    void Update()
    {
        _t += Time.deltaTime * 1.8f;                 // slow pulse
        if (_mat != null)
        {
            var c = _mat.color;
            c.a = 0.30f + 0.20f * Mathf.Sin(_t);     // ~0.10 … 0.50
            _mat.color = c;
        }
        if (_tm != null && _tile != null)
        {
            float left = _tile.SettleTimeRemaining;
            _tm.text = Mathf.CeilToInt(Mathf.Max(0f, left)) + "s";
        }
    }

    void LateUpdate()
    {
        if (_timer == null) return;
        var cam = Camera.main;
        if (cam != null) _timer.transform.rotation = cam.transform.rotation;  // billboard
    }
}
