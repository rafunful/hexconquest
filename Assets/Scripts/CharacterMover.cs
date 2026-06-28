using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Manages two independent armies on the map.
/// Army 0 = blue soldiers, Army 1 = orange soldiers.
/// All methods that touch a specific army take an armyIndex parameter.
/// </summary>
public class CharacterMover : MonoBehaviour
{
    [SerializeField] private float _secsPerHex = 0.30f;

    private const int ARMY_COUNT = 5;

    private GameObject[]              _armyRoots       = new GameObject[ARMY_COUNT];
    private GameObject[]              _aboveTextRoots  = new GameObject[ARMY_COUNT];
    private TextMesh[]                _aboveTextMeshes = new TextMesh[ARMY_COUNT];
    private GameObject[]              _carriedIconGOs  = new GameObject[ARMY_COUNT];
    private GameObject[]              _selDiscs        = new GameObject[ARMY_COUNT];
    private DirectionalSpriteAnimator[] _animators     = new DirectionalSpriteAnimator[ARMY_COUNT];
    private GameObject[]              _clickZones      = new GameObject[ARMY_COUNT];  // SphereCollider GOs
    private GameObject[]              _banners         = new GameObject[ARMY_COUNT];  // parked-on-settlement flags
    private bool[]                    _parked          = new bool[ARMY_COUNT];

    // Character sprites per army (must exist under Resources/Sprites/). Only Hero/Skeleton/Monster
    // folders exist; armies 3-4 reuse names so they still render (no missing-folder crash).
    private static readonly string[] ArmyCharacters = { "Hero", "Skeleton", "Monster", "Hero", "Skeleton" };

    // Tint colours kept for selection disc only (one per army; extended to 5)
    private static readonly Color[] ArmyColors =
    {
        new Color(0.20f, 0.60f, 0.95f),
        new Color(0.95f, 0.55f, 0.15f),
        new Color(0.45f, 0.85f, 0.40f),
        new Color(0.80f, 0.40f, 0.85f),
        new Color(0.90f, 0.80f, 0.25f),
    };

    // ── Public API ────────────────────────────────────────────────────────────

    public void SpawnAt(int armyIdx, HexTile tile)
    {
        if (_armyRoots[armyIdx] != null) Destroy(_armyRoots[armyIdx]);

        var root = new GameObject($"Army{armyIdx}");
        root.transform.position = TileTop(tile);
        _armyRoots[armyIdx] = root;

        Color c = ArmyColors[armyIdx];

        // Sprite billboard — single directional animated character
        var spriteGO = new GameObject("Sprite");
        spriteGO.transform.SetParent(root.transform, false);
        spriteGO.transform.localPosition = new Vector3(0f, 0f, 0f);
        var anim = spriteGO.AddComponent<DirectionalSpriteAnimator>();
        anim.CharacterName = ArmyCharacters[armyIdx];
        _animators[armyIdx] = anim;

        // Invisible SphereCollider + ArmyClickHandler so clicking the army selects it
        var clickGO = new GameObject("ArmyClickZone");
        clickGO.transform.SetParent(root.transform, false);
        var sc = clickGO.AddComponent<SphereCollider>();
        sc.center = new Vector3(0f, 0.35f, 0f);
        sc.radius = 0.60f;
        var handler = clickGO.AddComponent<ArmyClickHandler>();
        handler.Init(armyIdx);
        _clickZones[armyIdx] = clickGO;

        // Selection disc (flat cylinder under the army)
        _selDiscs[armyIdx] = BuildSelectionDisc(root, c);
        _selDiscs[armyIdx].SetActive(false);

        _parked[armyIdx] = false;
        if (_banners[armyIdx] != null) { Destroy(_banners[armyIdx]); _banners[armyIdx] = null; }
    }

    // ── Parked-on-settlement banner (see docs/P1_DESIGN_clicks.md) ──────────────

    /// <summary>Radius from hex centre to the far (+X/+Z) corner where the banner is planted.</summary>
    const float BANNER_RADIUS = 1.55f;   // ≈ BigRadius(2.5) * 0.62

    /// <summary>
    /// Parks/un-parks an army on a settlement. Parked: click-sphere OFF + walking sprite
    /// HIDDEN + a clickable banner planted at the hex far corner. Un-parked: the reverse.
    /// </summary>
    public void SetParkedOnSettlement(int armyIdx, bool parked)
    {
        if (armyIdx < 0 || armyIdx >= ARMY_COUNT) return;
        if (_armyRoots[armyIdx] == null) return;
        _parked[armyIdx] = parked;

        if (_clickZones[armyIdx] != null)
        {
            var sc = _clickZones[armyIdx].GetComponent<SphereCollider>();
            if (sc != null) sc.enabled = !parked;   // never shadow the hex slab while parked
        }
        if (_animators[armyIdx] != null)
            _animators[armyIdx].gameObject.SetActive(!parked);   // army shown as banner instead

        if (parked)
        {
            if (_banners[armyIdx] == null) _banners[armyIdx] = BuildBanner(_armyRoots[armyIdx], armyIdx);
            _banners[armyIdx].SetActive(true);
        }
        else if (_banners[armyIdx] != null)
        {
            _banners[armyIdx].SetActive(false);
        }
    }

    public bool IsArmyParked(int armyIdx) =>
        armyIdx >= 0 && armyIdx < ARMY_COUNT && _parked[armyIdx];

    /// <summary>Shows/hides an army's ENTIRE map presence (walking sprite, parked banner, click zone,
    /// selection disc) by toggling its root. An army with 0 men (the two empty armies that spawn at
    /// founding, or a wiped army) renders nothing until the player trains units into it — the per-child
    /// states (parked banner vs sprite) are preserved across hide/show. See GameManager.RefreshParked.</summary>
    public void SetArmyVisible(int armyIdx, bool visible)
    {
        if (armyIdx < 0 || armyIdx >= ARMY_COUNT) return;
        if (_armyRoots[armyIdx] != null && _armyRoots[armyIdx].activeSelf != visible)
            _armyRoots[armyIdx].SetActive(visible);
    }

    GameObject BuildBanner(GameObject root, int armyIdx)
    {
        // Far-corner offset; two armies on one hex get ~45°-split corners so flags stay
        // disjoint (audit m1): idx0 → normalize(1,0,0.4), idx1 → normalize(0.4,0,1).
        Vector3 dir = (armyIdx == 0) ? new Vector3(1f, 0f, 0.4f) : new Vector3(0.4f, 0f, 1f);
        dir = dir.normalized * BANNER_RADIUS;

        var banner = new GameObject("ArmyBanner");
        banner.transform.SetParent(root.transform, false);
        // root sits at TileTop (tile.y + 0.55); offset back to tile-local then to far corner.
        banner.transform.localPosition = new Vector3(dir.x, -0.55f, dir.z);

        Color c = ArmyColors[armyIdx];

        // Pole (thin, tall) — clears whole-hex Town/Keep roofs; capital corner towers ~y0.95.
        var pole = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pole.name = "Pole";
        pole.transform.SetParent(banner.transform, false);
        pole.transform.localPosition = new Vector3(0f, 0.85f, 0f);
        pole.transform.localScale    = new Vector3(0.06f, 1.7f, 0.06f);
        Destroy(pole.GetComponent<Collider>());
        pole.GetComponent<Renderer>().sharedMaterial = MakeMat(new Color(0.30f, 0.22f, 0.12f));

        // Flag cloth (tinted to army colour)
        var flag = GameObject.CreatePrimitive(PrimitiveType.Cube);
        flag.name = "Flag";
        flag.transform.SetParent(banner.transform, false);
        flag.transform.localPosition = new Vector3(0.27f, 1.55f, 0f);
        flag.transform.localScale    = new Vector3(0.5f, 0.34f, 0.04f);
        Destroy(flag.GetComponent<Collider>());
        flag.GetComponent<Renderer>().sharedMaterial =
            MakeMat(new Color(c.r * 1.2f, c.g * 1.2f, c.b * 1.2f, 1f));

        // Click target: a small BoxCollider on the flag only (kept small/high so its screen
        // box stays disjoint from the settlement centre below).
        var hit = new GameObject("BannerHit");
        hit.transform.SetParent(banner.transform, false);
        hit.transform.localPosition = new Vector3(0.27f, 1.55f, 0f);
        var bc = hit.AddComponent<BoxCollider>();
        bc.size = new Vector3(0.55f, 0.45f, 0.18f);
        hit.AddComponent<ArmyBanner>().Init(armyIdx);

        return banner;
    }

    /// <summary>Base per-hex animation duration (before R5 ArmyMapSpeed scaling).</summary>
    public float BaseSecsPerHex => _secsPerHex;

    /// <summary>R5 — <paramref name="secsPerHex"/> overrides the per-hex animation duration (≤0 ⇒ default
    /// <see cref="_secsPerHex"/>). Pathing/distance is UNCHANGED; only per-hex duration scales.</summary>
    public void MoveAlongPath(int armyIdx, List<HexTile> path, Action onComplete, float secsPerHex = 0f)
    {
        if (_armyRoots[armyIdx] == null) { onComplete?.Invoke(); return; }
        StartCoroutine(MoveRoutine(armyIdx, path, onComplete, secsPerHex > 0f ? secsPerHex : _secsPerHex));
    }

    // ── Per-army status text ──────────────────────────────────────────────────

    public void ShowAboveText(int armyIdx, string text)
    {
        if (_aboveTextRoots[armyIdx] == null) CreateAboveText(armyIdx);
        _aboveTextMeshes[armyIdx].text = text;
        _aboveTextRoots[armyIdx].SetActive(true);
        UpdateAboveTextPose(armyIdx);
    }

    public void HideAboveText(int armyIdx)
    {
        if (_aboveTextRoots[armyIdx] != null)
            _aboveTextRoots[armyIdx].SetActive(false);
    }

    // ── Per-army carried resource icon ────────────────────────────────────────

    public void ShowCarriedResource(int armyIdx, ResourceType type)
    {
        HideCarriedResource(armyIdx);
        if (_armyRoots[armyIdx] == null) return;

        var iconGO = new GameObject("CarriedIcon");
        iconGO.transform.SetParent(_armyRoots[armyIdx].transform, false);
        iconGO.transform.localPosition = new Vector3(0f, 1.10f, 0f);
        _carriedIconGOs[armyIdx] = iconGO;

        Color col;
        PrimitiveType pt;
        if (type == ResourceType.Wheat)      { col = new Color(1f, 0.85f, 0.10f); pt = PrimitiveType.Sphere; }
        else if (type == ResourceType.Tree)  { col = new Color(0.12f, 0.52f, 0.12f); pt = PrimitiveType.Cylinder; }
        else                                 { col = new Color(0.55f, 0.55f, 0.58f); pt = PrimitiveType.Sphere; }

        var prim = GameObject.CreatePrimitive(pt);
        prim.transform.SetParent(iconGO.transform, false);
        prim.transform.localScale = Vector3.one * 0.22f;
        Destroy(prim.GetComponent<Collider>());
        prim.GetComponent<Renderer>().sharedMaterial = MakeMat(col);
    }

    public void HideCarriedResource(int armyIdx)
    {
        if (_carriedIconGOs[armyIdx] != null)
        {
            Destroy(_carriedIconGOs[armyIdx]);
            _carriedIconGOs[armyIdx] = null;
        }
    }

    // ── Per-army floating reward text ─────────────────────────────────────────

    public void ShowFloatingReward(int armyIdx, string text)
    {
        if (_armyRoots[armyIdx] == null) return;
        StartCoroutine(FloatTextRoutine(text,
            _armyRoots[armyIdx].transform.position + Vector3.up * 1.8f));
    }

    // ── Selection disc ────────────────────────────────────────────────────────

    public void SetArmySelected(int armyIdx, bool selected)
    {
        if (_selDiscs[armyIdx] != null)
            _selDiscs[armyIdx].SetActive(selected);
    }

    // ── Despawn ───────────────────────────────────────────────────────────────

    /// <summary>Removes the army sprite from the map (used when army is eliminated).</summary>
    public void DespawnArmy(int armyIdx)
    {
        if (_armyRoots[armyIdx] != null)
        {
            Destroy(_armyRoots[armyIdx]);
            _armyRoots[armyIdx] = null;
        }
        if (_aboveTextRoots[armyIdx] != null)
        {
            Destroy(_aboveTextRoots[armyIdx]);
            _aboveTextRoots[armyIdx] = null;
            _aboveTextMeshes[armyIdx] = null;
        }
        // Clear child refs so null-check guards work correctly after Destroy
        _selDiscs[armyIdx]   = null;
        _animators[armyIdx]  = null;
        _clickZones[armyIdx] = null;
        _banners[armyIdx]    = null;   // destroyed with the root (it was a child)
        _parked[armyIdx]     = false;
    }

    /// <summary>True if the army's root GameObject still exists on the map.</summary>
    public bool IsArmyAlive(int armyIdx) => _armyRoots[armyIdx] != null;

    // ── Attack animation ──────────────────────────────────────────────────────

    public void PlayAttackAnim(int armyIdx)
        => _animators[armyIdx]?.SetState(DirectionalSpriteAnimator.State.Attack);

    public void StopAttackAnim(int armyIdx)
        => _animators[armyIdx]?.SetState(DirectionalSpriteAnimator.State.Idle);

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    void Update()
    {
        for (int i = 0; i < ARMY_COUNT; i++)
            if (_aboveTextRoots[i] != null && _aboveTextRoots[i].activeSelf)
                UpdateAboveTextPose(i);
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    static Vector3 TileTop(HexTile tile) =>
        tile.transform.position + new Vector3(0f, 0.55f, 0f);

    IEnumerator MoveRoutine(int armyIdx, List<HexTile> path, Action onComplete, float secsPerHex)
    {
        if (secsPerHex <= 0f) secsPerHex = _secsPerHex;
        var root = _armyRoots[armyIdx];
        var anim = _animators[armyIdx];
        anim?.SetState(DirectionalSpriteAnimator.State.Walk);

        foreach (var tile in path)
        {
            if (root == null) break;
            Vector3 from = root.transform.position;
            Vector3 to   = TileTop(tile);
            float   t    = 0f;
            anim?.SetWorldMovement(to - from);

            while (t < 1f)
            {
                t += Time.deltaTime / secsPerHex;
                float s = Mathf.Clamp01(t);
                s = s * s * (3f - 2f * s); // smoothstep
                if (root != null) root.transform.position = Vector3.Lerp(from, to, s);
                yield return null;
            }
            if (root != null) root.transform.position = to;
        }

        anim?.SetState(DirectionalSpriteAnimator.State.Idle);
        onComplete?.Invoke();
    }

    IEnumerator FloatTextRoutine(string text, Vector3 startPos)
    {
        var go = new GameObject("FloatText");
        go.transform.position = startPos;

        var tm = go.AddComponent<TextMesh>();
        tm.text          = text;
        tm.characterSize = 0.09f;
        tm.fontSize      = 40;
        tm.anchor        = TextAnchor.MiddleCenter;
        tm.color         = new Color(1f, 0.95f, 0.30f);
        tm.fontStyle     = FontStyle.Bold;

        FaceCam(go);

        float dur = 2f, elapsed = 0f;
        while (elapsed < dur)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / dur;
            go.transform.position = startPos + Vector3.up * (t * 1.8f);
            var c = tm.color;
            tm.color = new Color(c.r, c.g, c.b, 1f - t);
            FaceCam(go);
            yield return null;
        }
        Destroy(go);
    }

    void CreateAboveText(int armyIdx)
    {
        var root = new GameObject($"AboveText{armyIdx}");
        var tm   = root.AddComponent<TextMesh>();
        tm.characterSize = 0.07f;
        tm.fontSize      = 40;
        tm.anchor        = TextAnchor.MiddleCenter;
        tm.color         = Color.white;
        tm.fontStyle     = FontStyle.Bold;
        _aboveTextRoots[armyIdx]  = root;
        _aboveTextMeshes[armyIdx] = tm;
    }

    void UpdateAboveTextPose(int armyIdx)
    {
        var root = _armyRoots[armyIdx];
        var textRoot = _aboveTextRoots[armyIdx];
        if (root == null || textRoot == null) return;
        textRoot.transform.position = root.transform.position + Vector3.up * 1.35f;
        FaceCam(textRoot);
    }

    static void FaceCam(GameObject go)
    {
        if (Camera.main == null) return;
        go.transform.rotation = Quaternion.LookRotation(
            Camera.main.transform.forward,
            Camera.main.transform.up);
    }

    GameObject BuildSelectionDisc(GameObject parent, Color c)
    {
        var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        disc.name = "SelDisc";
        disc.transform.SetParent(parent.transform, false);
        disc.transform.localPosition = new Vector3(0f, 0.01f, 0f);
        disc.transform.localScale    = new Vector3(0.85f, 0.015f, 0.85f);
        Destroy(disc.GetComponent<Collider>());
        disc.GetComponent<Renderer>().sharedMaterial =
            MakeMat(new Color(c.r * 1.4f, c.g * 1.4f, c.b * 1.4f, 1f));
        return disc;
    }

    static Material MakeMat(Color color)
    {
        var mat = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        mat.color = color;
        return mat;
    }
}
