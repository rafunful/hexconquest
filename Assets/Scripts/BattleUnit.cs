using UnityEngine;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// One combatant in the auto-battle arena.
///
/// Visual: billboard sprite, shadow disc, HP bar, hit-flash, death-burst particles.
/// AI:     Hex-based movement — units start and end at hex centres (one hex at a time).
///         Only one unit may occupy a hex. Attacks only when stationary at a hex centre.
///         Melee range = 1 hex; Ranged range = 3 hexes.
///         Melee units that have no empty adjacent hex near the enemy wait in place.
/// </summary>
public class BattleUnit : MonoBehaviour
{
    // ── Tuning ────────────────────────────────────────────────────────────────
    private const float HP_BAR_W    = 0.9f;
    private const float HP_BAR_H    = 0.09f;
    private const float SPRITE_PPU  = 64f;
    private const float SWORD_SCALE = 1.10f;
    private const float ARCH_SCALE  = 0.90f;

    // ── Public state ──────────────────────────────────────────────────────────
    public UnitData Data       { get; private set; }
    public bool     IsAttacker { get; private set; }
    public bool     IsDead     { get; private set; }

    // R5 — live headcount derived from the HP pool (top-down attrition). Damage falls as men die.
    // Data.Men stays IMMUTABLE during the battle; this is the live read. At Men=1 this is 1 until HP hits 0.
    public int LiveMen => (Data == null || Data.PerManHP <= 0f)
        ? 0
        : Mathf.Max(0, Mathf.CeilToInt(Data.CurrentHP / Data.PerManHP));

    // Hex the unit currently occupies (or is moving toward). -1 = unregistered.
    public int CurrentHexKey { get; set; } = -1;

    // ── AI state machine ──────────────────────────────────────────────────────
    private enum AiState { Idle, Moving }
    private AiState _aiState    = AiState.Idle;
    private int     _nextHexKey = -1;
    private float   _moveT      = 0f;
    private Vector3 _moveFrom;
    private Vector3 _moveTo;

    // R4 — ranged units (Archer/Siege/Mage) fire projectiles; melee (Sword/Spear/Knight) close in.
    private bool IsRanged => Data.Type == UnitData.UnitType.Archer
                          || Data.Type == UnitData.UnitType.Siege
                          || Data.Type == UnitData.UnitType.Mage;

    // Hex attack range: melee = 1 adjacent hex; ranged = up to 3 hexes
    private int AttackHexRange => IsRanged ? 3 : 1;

    private List<BattleUnit> _enemies;
    private BattleUnit       _target;
    private float            _attackTimer;
    private bool             _isMoving;

    // ── Sprite ────────────────────────────────────────────────────────────────
    private GameObject     _spriteGO;
    private SpriteRenderer _sr;
    private Sprite[]       _idleFrames;
    private Sprite[]       _walkFrames;
    private Sprite[]       _curFrames;
    private float          _spriteElapsed;
    private float          _spriteFPS;

    // ── HP bar ────────────────────────────────────────────────────────────────
    private GameObject _hpBarRoot;
    private GameObject _hpBarFill;
    private Material   _fillMat;
    private TextMesh   _hpBarLabel;   // tiny "x123" men-count under the bar
    private int        _lastShownMen = -1;

    // ── Shadow ────────────────────────────────────────────────────────────────
    private GameObject _shadow;

    // ── Public Init ───────────────────────────────────────────────────────────

    // Transient combat modifiers from territory buildings (never written back to UnitData).
    private float _atkMult = 1f;
    private float _defMult = 1f;

    public void Init(UnitData data, bool isAttacker)
    {
        Data         = data;
        IsAttacker   = isAttacker;
        _attackTimer = Random.Range(0f, data.AttackCooldown * 0.6f);

        _atkMult = isAttacker ? BattleContext.AttackerAttackMult  : BattleContext.DefenderAttackMult;
        _defMult = isAttacker ? BattleContext.AttackerDefenceMult : BattleContext.DefenderDefenceMult;

        BuildShadow();
        BuildSprite();
        BuildHPBar();
    }

    public void SetEnemies(List<BattleUnit> enemies) => _enemies = enemies;

    // ── Visual builders ───────────────────────────────────────────────────────

    void BuildShadow()
    {
        _shadow = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        _shadow.name = "Shadow";
        _shadow.transform.SetParent(transform, false);
        _shadow.transform.localPosition = new Vector3(0f, 0.01f, 0f);
        _shadow.transform.localScale    = new Vector3(0.70f, 0.02f, 0.70f);
        Destroy(_shadow.GetComponent<Collider>());
        _shadow.GetComponent<Renderer>().material = MakeMat(new Color(0f, 0f, 0f, 0.55f));
    }

    void BuildSprite()
    {
        // R4 — melee → Skeleton sprite, ranged → Monster sprite (defenders only).
        string charName = IsAttacker ? "Hero" : (IsRanged ? "Monster" : "Skeleton");

        _spriteGO = new GameObject("Sprite");
        _spriteGO.transform.SetParent(transform, false);

        float scale = IsRanged ? ARCH_SCALE : SWORD_SCALE;
        _spriteGO.transform.localScale = Vector3.one * scale;

        _sr = _spriteGO.AddComponent<SpriteRenderer>();
        _sr.sortingOrder = 50;
        _sr.flipX = !IsAttacker;

        if (IsAttacker && IsRanged)
            _sr.color = new Color(0.75f, 1.00f, 0.75f);

        _idleFrames = LoadSprites($"Sprites/{charName}/idle_right");
        _walkFrames = LoadSprites($"Sprites/{charName}/jump_right");
        if (_idleFrames == null || _idleFrames.Length == 0)
            _idleFrames = LoadSprites($"Sprites/{charName}/idle_down");
        if (_walkFrames == null || _walkFrames.Length == 0)
            _walkFrames = _idleFrames;

        _curFrames = _idleFrames;
        _spriteFPS = 6f;
        if (_curFrames != null && _curFrames.Length > 0)
            _sr.sprite = _curFrames[0];
    }

    void BuildHPBar()
    {
        _hpBarRoot = new GameObject("HPBar");
        _hpBarRoot.transform.SetParent(transform, false);
        _hpBarRoot.transform.localPosition = new Vector3(0f, 2.6f, 0f);

        var bg = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bg.name = "BG";
        bg.transform.SetParent(_hpBarRoot.transform, false);
        bg.transform.localScale = new Vector3(HP_BAR_W, HP_BAR_H, 0.02f);
        Destroy(bg.GetComponent<Collider>());
        bg.GetComponent<Renderer>().material = MakeMat(new Color(0.10f, 0.10f, 0.10f));

        _hpBarFill = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _hpBarFill.name = "Fill";
        _hpBarFill.transform.SetParent(_hpBarRoot.transform, false);
        _hpBarFill.transform.localScale    = new Vector3(HP_BAR_W, HP_BAR_H, 0.025f);
        _hpBarFill.transform.localPosition = Vector3.zero;
        Destroy(_hpBarFill.GetComponent<Collider>());
        _fillMat = MakeMat(new Color(0.15f, 0.85f, 0.20f));
        _hpBarFill.GetComponent<Renderer>().material = _fillMat;

        // Tiny men-count label just below the bar (e.g. "x123"). Child of the bar
        // root so it billboards with it. ⟨calibrate⟩ y=-0.13 below bar, z=0.03 toward cam.
        _hpBarLabel = new GameObject("MenLabel").AddComponent<TextMesh>();
        _hpBarLabel.transform.SetParent(_hpBarRoot.transform, false);
        _hpBarLabel.transform.localPosition = new Vector3(0f, -0.13f, 0.03f);
        _hpBarLabel.fontSize      = 48;
        _hpBarLabel.characterSize = 0.035f;
        _hpBarLabel.fontStyle     = FontStyle.Bold;
        _hpBarLabel.anchor        = TextAnchor.MiddleCenter;
        _hpBarLabel.color         = new Color(0.95f, 0.97f, 1f);

        RefreshHPBar();   // set initial fill width, colour and men count
    }

    // ── Unity callbacks ───────────────────────────────────────────────────────

    void Update()
    {
        if (IsDead) return;

        UpdateSprite();

        if (BattleManager.Instance == null || !BattleManager.Instance.BattleStarted) return;

        if (_aiState == AiState.Moving)
        {
            TickMove();
            return;
        }

        // Idle: unit is at hex centre — decide to attack or advance
        _isMoving = false;
        _target   = FindNearestEnemy();

        if (_target == null || _target.IsDead || CurrentHexKey < 0) return;

        int enemyHex = _target.CurrentHexKey;
        if (enemyHex < 0) return;

        int dist = BattleManager.HexDistance(CurrentHexKey, enemyHex);

        _attackTimer -= Time.deltaTime;

        if (dist <= AttackHexRange)
        {
            if (_attackTimer <= 0f)
            {
                _attackTimer = Data.AttackCooldown;
                DoAttack(_target);
            }
        }
        else
        {
            TryMoveTowardEnemy(enemyHex);
        }
    }

    void LateUpdate()
    {
        if (BattleManager.BattleCam == null) return;

        if (_spriteGO != null)
            _spriteGO.transform.rotation = Quaternion.LookRotation(
                BattleManager.BattleCam.transform.forward,
                BattleManager.BattleCam.transform.up);

        if (_hpBarRoot != null)
            _hpBarRoot.transform.rotation = Quaternion.LookRotation(
                -BattleManager.BattleCam.transform.forward,
                 BattleManager.BattleCam.transform.up);
    }

    // ── Hex movement ──────────────────────────────────────────────────────────

    void TickMove()
    {
        _moveT += Time.deltaTime * Data.MoveSpeed;
        _isMoving = true;

        if (_moveT >= 1f)
        {
            transform.position = _moveTo;
            CurrentHexKey      = _nextHexKey;
            _nextHexKey        = -1;
            _moveT             = 0f;
            _aiState           = AiState.Idle;
            _isMoving          = false;
        }
        else
        {
            transform.position = Vector3.Lerp(_moveFrom, _moveTo, _moveT);
        }
    }

    void TryMoveTowardEnemy(int enemyHex)
    {
        var neighbors = BattleManager.GetNeighborKeys(CurrentHexKey);
        int bestKey  = -1;
        int bestDist = BattleManager.HexDistance(CurrentHexKey, enemyHex);

        foreach (int n in neighbors)
        {
            if (BattleManager.GetHexOccupant(n) != null) continue; // occupied
            int d = BattleManager.HexDistance(n, enemyHex);
            if (d < bestDist) { bestDist = d; bestKey = n; }
        }

        if (bestKey < 0) return; // blocked — wait for a hex to free up

        BattleManager.ReleaseHex(CurrentHexKey);
        BattleManager.OccupyHex(bestKey, this);

        _moveFrom   = transform.position;
        _moveTo     = BattleManager.GetHexPos(bestKey) + new Vector3(0f, 0.1f, 0f);
        _moveT      = 0f;
        _nextHexKey = bestKey;
        _aiState    = AiState.Moving;
    }

    // ── Attack ────────────────────────────────────────────────────────────────

    void DoAttack(BattleUnit target)
    {
        if (target == null || target.IsDead) return;
        if (IsRanged)
            StartCoroutine(FireArrow(target));
        else
            // R5 — regiment melee damage = liveMen × per-man dmg × atkMult × RPS counter.
            target.TakeDamage(LiveMen * Data.Attack * _atkMult * UnitData.CounterMult(Data.Type, target.Data.Type));
    }

    IEnumerator FireArrow(BattleUnit target)
    {
        // R5 — the volley's strength = men alive when the shot is loosed (snapshot at fire time).
        int volleyMen = LiveMen;
        var proj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(proj.GetComponent<Collider>());
        proj.transform.position   = transform.position + Vector3.up * 0.8f;
        proj.transform.localScale = Vector3.one * 0.12f;
        Color arrowCol = IsAttacker ? new Color(0.4f, 0.75f, 1f) : new Color(1f, 0.45f, 0.1f);
        proj.GetComponent<Renderer>().material = MakeMat(arrowCol);

        var trail = new Queue<GameObject>();

        float speed = 12f, life = 0f;
        while (proj != null && life < 3.5f)
        {
            if (target == null || target.IsDead) break;
            Vector3 dest = target.transform.position + Vector3.up * 0.6f;
            Vector3 step = (dest - proj.transform.position).normalized * speed * Time.deltaTime;
            proj.transform.position += step;
            life += Time.deltaTime;

            if (Time.frameCount % 2 == 0)
            {
                var t2 = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(t2.GetComponent<Collider>());
                t2.transform.position   = proj.transform.position;
                t2.transform.localScale = Vector3.one * 0.07f;
                t2.GetComponent<Renderer>().material = MakeMat(Color.Lerp(arrowCol, Color.white, 0.5f));
                trail.Enqueue(t2);
                if (trail.Count > 5) Destroy(trail.Dequeue());
                StartCoroutine(FadeOut(t2, 0.12f));
            }

            if (Vector3.Distance(proj.transform.position, dest) < 0.25f)
            {
                // R5 — ranged volley damage = volleyMen × per-man dmg × atkMult × RPS counter.
                if (!target.IsDead)
                    target.TakeDamage(volleyMen * Data.Attack * _atkMult * UnitData.CounterMult(Data.Type, target.Data.Type));
                break;
            }
            yield return null;
        }
        while (trail.Count > 0) Destroy(trail.Dequeue());
        if (proj != null) Destroy(proj);
    }

    IEnumerator FadeOut(GameObject go, float dur)
    {
        float t = 0;
        var rend = go?.GetComponent<Renderer>();
        if (rend == null) yield break;
        Color col = rend.material.color;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            rend.material.color = new Color(col.r, col.g, col.b, 1 - t / dur);
            yield return null;
        }
        if (go != null) Destroy(go);
    }

    // ── Damage & Death ────────────────────────────────────────────────────────

    public void TakeDamage(float dmg)
    {
        if (IsDead) return;
        if (_defMult > 0f) dmg /= _defMult;   // building/territory defence (mult ≥ 1) → less damage taken
        // R5 — per-man Defence mitigation, folded in alongside the territory _defMult. ⟨calibrate⟩
        dmg *= 100f / (100f + Data.Defence);
        Data.CurrentHP = Mathf.Max(0f, Data.CurrentHP - dmg);
        RefreshHPBar();
        BattleManager.SpawnDamageNumber(transform.position + Vector3.up * 1.8f, dmg);
        BattleManager.Shake(0.12f, 0.10f);
        StartCoroutine(HitFlash());
        if (Data.CurrentHP <= 0f) StartCoroutine(DieRoutine());
    }

    IEnumerator HitFlash()
    {
        if (_sr != null) { _sr.color = Color.red; }
        yield return new WaitForSeconds(0.07f);
        if (_sr != null && !IsDead)
        {
            _sr.color = IsAttacker && IsRanged
                ? new Color(0.80f, 1.00f, 0.80f)
                : Color.white;
        }
    }

    IEnumerator DieRoutine()
    {
        IsDead = true;

        // Free the hex so other units can move into it
        if (CurrentHexKey >= 0)
        {
            BattleManager.ReleaseHex(CurrentHexKey);
            CurrentHexKey = -1;
        }

        BattleManager.Shake(0.28f, 0.22f);
        SpawnDeathBurst();

        float dur = 0.5f, t = 0;
        while (t < dur)
        {
            t += Time.deltaTime;
            float a = 1f - t / dur;
            if (_sr != null)        _sr.color = new Color(_sr.color.r, _sr.color.g, _sr.color.b, a);
            if (_shadow != null)    _shadow.transform.localScale = Vector3.Lerp(new Vector3(0.70f, 0.02f, 0.70f), Vector3.zero, t / dur);
            if (_hpBarRoot != null) _hpBarRoot.SetActive(false);
            yield return null;
        }
        Destroy(gameObject);
    }

    void SpawnDeathBurst()
    {
        Color col = IsAttacker ? new Color(0.25f, 0.55f, 1f) : new Color(0.90f, 0.15f, 0.10f);
        int count = 10 + Random.Range(0, 5);
        for (int i = 0; i < count; i++)
        {
            var p = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(p.GetComponent<Collider>());
            p.transform.position   = transform.position + Vector3.up * 0.6f;
            p.transform.localScale = Vector3.one * Random.Range(0.07f, 0.18f);
            p.GetComponent<Renderer>().material = MakeMat(Color.Lerp(col, Color.white, Random.Range(0f, 0.4f)));
            StartCoroutine(ParticleArc(p));
        }
    }

    IEnumerator ParticleArc(GameObject p)
    {
        Vector3 vel = new Vector3(Random.Range(-4f, 4f), Random.Range(3f, 7f), Random.Range(-1.5f, 1.5f));
        float life = 0, dur = Random.Range(0.35f, 0.65f);
        Vector3 startScale = p.transform.localScale;
        while (life < dur && p != null)
        {
            life      += Time.deltaTime;
            vel.y     -= 12f * Time.deltaTime;
            p.transform.position   += vel * Time.deltaTime;
            p.transform.localScale  = Vector3.Lerp(startScale, Vector3.zero, life / dur);
            yield return null;
        }
        if (p != null) Destroy(p);
    }

    // ── Sprite animation ──────────────────────────────────────────────────────

    void UpdateSprite()
    {
        if (_sr == null) return;

        Sprite[] want = _isMoving ? _walkFrames : _idleFrames;
        float    fps  = _isMoving ? 10f : 6f;
        if (want != _curFrames) { _curFrames = want; _spriteElapsed = 0f; }
        _spriteFPS = fps;

        if (_curFrames == null || _curFrames.Length == 0) return;
        _spriteElapsed += Time.deltaTime * _spriteFPS;
        _sr.sprite = _curFrames[(int)_spriteElapsed % _curFrames.Length];
    }

    // ── HP bar ────────────────────────────────────────────────────────────────

    void RefreshHPBar()
    {
        if (_hpBarFill == null) return;
        float frac = Data.CurrentHP / Data.MaxHP;
        _hpBarFill.transform.localScale    = new Vector3(HP_BAR_W * frac, HP_BAR_H, 0.025f);
        _hpBarFill.transform.localPosition = new Vector3((frac - 1f) * HP_BAR_W * 0.5f, 0f, 0f);

        Color col = frac > 0.5f
            ? Color.Lerp(new Color(0.92f, 0.72f, 0.08f), new Color(0.15f, 0.85f, 0.20f), (frac - 0.5f) * 2f)
            : Color.Lerp(new Color(0.90f, 0.10f, 0.10f), new Color(0.92f, 0.72f, 0.08f), frac * 2f);
        if (_fillMat != null) _fillMat.color = col;

        // Men count — only rebuild the string when the headcount actually changes.
        if (_hpBarLabel != null)
        {
            int men = LiveMen;
            if (men != _lastShownMen)
            {
                _lastShownMen     = men;
                _hpBarLabel.text  = "x" + men;
            }
        }
    }

    // ── AI helper ─────────────────────────────────────────────────────────────

    BattleUnit FindNearestEnemy()
    {
        if (_enemies == null) return null;
        BattleUnit best  = null;
        float      bestD = float.MaxValue;
        foreach (var e in _enemies)
        {
            if (e == null || e.IsDead) continue;
            float d = Vector3.Distance(transform.position, e.transform.position);
            if (d < bestD) { bestD = d; best = e; }
        }
        return best;
    }

    // ── Asset loading ─────────────────────────────────────────────────────────

    Sprite[] LoadSprites(string path)
    {
        var textures = Resources.LoadAll<Texture2D>(path);
        if (textures == null || textures.Length == 0) return null;

        System.Array.Sort(textures, (a, b) =>
        {
            int.TryParse(a.name, out int ia);
            int.TryParse(b.name, out int ib);
            return ia.CompareTo(ib);
        });

        var sprites = new Sprite[textures.Length];
        for (int i = 0; i < textures.Length; i++)
        {
            var tex = textures[i];
            sprites[i] = Sprite.Create(tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.25f),
                SPRITE_PPU);
        }
        return sprites;
    }

    static Material MakeMat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c;
        return m;
    }
}
