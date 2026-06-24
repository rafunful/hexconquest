using UnityEngine;

/// <summary>
/// Generates and caches 64×64 GRAYSCALE pixel-art detail textures for settlement art
/// (mirrors HexTileArt, but higher-res for the closer building geometry). Each texture
/// is Point-filtered, Repeat-wrapped, RGB24, no mip. All values are clamped to 0.5–1.0
/// (never pure black) so the multiply against a vertex/tint colour never crushes to black
/// and the baked per-tile shadows survive.
///
/// Noise is a deterministic CPU hash baked once at creation (quantised to a few steps for
/// a crisp pixel look) — zero per-frame cost, no System.Random churn.
///
/// Also owns the ~6 FAMILY MATERIALS (roof / stone / wood-plaster wall / ground /
/// wall-top crenellation / banner-trim) built on HexConquest/UnlitTexVertexColor. The
/// settlement mesh is split into one submesh + one MeshRenderer per family, so a whole
/// settlement draws in ≤6 calls while per-house colour variation rides in mesh.colors.
/// </summary>
public static class BuildingTex
{
    const int N = 64;

    // ── Family-material index contract (must match BuildingArt's F_* constants) ──
    public const int FAM_ROOF    = 0;
    public const int FAM_STONE   = 1;
    public const int FAM_WALL    = 2;
    public const int FAM_GROUND  = 3;
    public const int FAM_WALLTOP = 4;
    public const int FAM_BANNER  = 5;
    public const int FAM_COUNT   = 6;

    // ── Cached textures ──────────────────────────────────────────────────────────
    static Texture2D _tileRoof, _thatch, _plaster, _timber, _woodPlank,
                     _ashlar, _rubble, _windows, _wallTop,
                     _cobble, _dirt, _paving, _white;

    public static Texture2D TileRoof()     => _tileRoof  ?? (_tileRoof  = Bake(PTileRoof()));
    public static Texture2D Thatch()       => _thatch    ?? (_thatch    = Bake(PThatch()));
    public static Texture2D Plaster()      => _plaster   ?? (_plaster   = Bake(PPlaster()));
    public static Texture2D Timberframe()  => _timber    ?? (_timber    = Bake(PTimber()));
    public static Texture2D WoodPlank()    => _woodPlank ?? (_woodPlank = Bake(PWoodPlank()));
    public static Texture2D StoneAshlar()  => _ashlar    ?? (_ashlar    = Bake(PAshlar()));
    public static Texture2D StoneRubble()  => _rubble    ?? (_rubble    = Bake(PRubble()));
    public static Texture2D WindowsRow()   => _windows   ?? (_windows   = Bake(PWindows()));
    public static Texture2D WallTop()      => _wallTop   ?? (_wallTop   = Bake(PWallTop()));
    public static Texture2D GroundCobble() => _cobble    ?? (_cobble    = Bake(PCobble()));
    public static Texture2D GroundDirt()   => _dirt      ?? (_dirt      = Bake(PDirt()));
    public static Texture2D GroundPaving() => _paving    ?? (_paving    = Bake(PPaving()));
    public static Texture2D White()        => _white     ?? (_white     = Bake(PWhite()));

    // ── Cached family materials ──────────────────────────────────────────────────
    static Material _mRoof, _mStone, _mWall, _mGround, _mWallTop, _mBanner;

    public static Material Roof()    => _mRoof    ?? (_mRoof    = Mk(TileRoof()));
    public static Material Stone()   => _mStone   ?? (_mStone   = Mk(StoneAshlar()));
    public static Material Wall()    => _mWall    ?? (_mWall    = Mk(Timberframe()));
    public static Material Ground()  => _mGround  ?? (_mGround  = Mk(GroundCobble()));
    public static Material WallTopM()=> _mWallTop ?? (_mWallTop = Mk(WallTop()));
    public static Material Banner()  => _mBanner  ?? (_mBanner  = Mk(White()));

    /// <summary>Family material by index (matches BuildingArt's submesh order).</summary>
    public static Material FamilyMat(int i)
    {
        switch (i)
        {
            case FAM_ROOF:    return Roof();
            case FAM_STONE:   return Stone();
            case FAM_WALL:    return Wall();
            case FAM_GROUND:  return Ground();
            case FAM_WALLTOP: return WallTopM();
            default:          return Banner();
        }
    }

    static Material Mk(Texture2D tex)
    {
        var sh = Shader.Find("HexConquest/UnlitTexVertexColor")
              ?? Shader.Find("HexConquest/UnlitTintedTexture")
              ?? Shader.Find("Standard");
        var m = new Material(sh)
        {
            color            = Color.white,
            mainTexture      = tex,
            mainTextureScale = Vector2.one,
        };
        return m;
    }

    // ── Deterministic hash → [0,1) ───────────────────────────────────────────────
    static float H(int x, int y, int s)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + s * unchecked((int)0x9E3779B1));
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777215f;
        }
    }

    static float Q(float v, int steps)   // quantise for crisp pixel banding
        => Mathf.Round(v * steps) / steps;

    // ── Patterns (each returns a 64×64 grayscale float buffer, 0.5–1.0) ──────────

    static float[] PTileRoof()
    {
        // NOTE: roofs are the dominant WARM accent. Keep this grayscale BRIGHT
        // (high mean) so the per-house roof tint survives the tex*color multiply
        // and does not collapse into a dark muddy brown. Only the course/gap lines
        // dip for crisp tile definition.
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            int course = y / 8;
            int off    = (course % 2) * 4;
            int tx     = (x + off) / 8;
            float b = 0.94f + (H(tx, course, 1) - 0.5f) * 0.12f;
            if (y % 8 == 0)        b -= 0.14f;   // shadow course line
            if ((x + off) % 8 == 0) b -= 0.08f;   // per-tile gap
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PThatch()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            int strand = x / 3;
            float b = 0.70f + H(strand, 0, 2) * 0.22f;
            b += (H(strand, y / 8, 3) - 0.5f) * 0.10f;   // vertical streaks
            if (x % 3 == 2) b -= 0.08f;
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PPlaster()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float b = 0.92f;
            float n = H(x, y, 4);
            if      (n > 0.93f) b = 0.80f;
            else if (n > 0.85f) b = 0.87f;
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PTimber()
    {
        var p = new float[N * N];
        const int cell = 21;
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float b = 0.90f + (H(x / 4, y / 4, 6) - 0.5f) * 0.06f;   // plaster
            int lx = x % cell, ly = y % cell;
            bool vbeam = lx < 4;
            bool hbeam = y < 3 || (y >= 30 && y < 34) || y >= 61;
            bool brace = Mathf.Abs(lx - ly) < 2;
            if (vbeam || hbeam) b = 0.56f;       // dark beams
            else if (brace)     b = 0.60f;       // diagonal brace
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PWoodPlank()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            int plank = x / 10;
            float b = 0.78f + (H(plank, 0, 7) - 0.5f) * 0.12f;
            if (x % 10 == 0) b -= 0.16f;                       // groove
            b += (H(plank, y / 2, 8) - 0.5f) * 0.06f;          // grain
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PAshlar()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            int course = y / 10;
            int off    = (course % 2) * 8;
            int block  = (x + off) / 16;
            float b = 0.84f + (H(block, course, 9) - 0.5f) * 0.14f;
            if (y % 10 == 0)         b -= 0.18f;   // horizontal mortar
            if ((x + off) % 16 == 0) b -= 0.16f;   // vertical mortar
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PRubble()
    {
        var p = new float[N * N];
        // 14 deterministic Voronoi seeds; darken near cell boundaries (mortar).
        var sx = new float[14];
        var sy = new float[14];
        for (int s = 0; s < 14; s++) { sx[s] = H(s, 0, 10) * N; sy[s] = H(s, 1, 11) * N; }
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float d1 = 1e9f, d2 = 1e9f; int b1 = 0;
            for (int s = 0; s < 14; s++)
            {
                float dx = x - sx[s], dy = y - sy[s];
                float d = dx * dx + dy * dy;
                if (d < d1) { d2 = d1; d1 = d; b1 = s; }
                else if (d < d2) d2 = d;
            }
            float b = 0.80f + (H(b1, 0, 12) - 0.5f) * 0.18f;
            if (Mathf.Sqrt(d2) - Mathf.Sqrt(d1) < 1.6f) b -= 0.18f;   // mortar seam
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PWindows()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float b = 0.90f + (H(x / 4, y / 4, 13) - 0.5f) * 0.05f;
            int wx = x % 12, wy = y % 16;
            if (y > 10 && wx < 6)
            {
                if      (wy >= 2 && wy < 10)  b = 0.52f;   // dark window
                else if (wy >= 10 && wy < 12) b = 0.97f;   // warm sill
            }
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PWallTop()
    {
        // Crenellation as a full-height notched-column strip (merlon bright / crenel dark)
        // baked into a texture instead of cube geometry — reads as battlements at any UV row.
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            int lx = x % 16;
            float b = lx < 9 ? 0.86f : 0.56f;
            b += (H(x / 16, y / 8, 14) - 0.5f) * 0.06f;
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PCobble()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float jx = (x / 8) * 8 + 4 + (H(x / 8, y / 8, 15) - 0.5f) * 4f;
            float jy = (y / 8) * 8 + 4 + (H(x / 8, y / 8, 16) - 0.5f) * 4f;
            float d  = Mathf.Sqrt((x - jx) * (x - jx) + (y - jy) * (y - jy));
            float b  = d < 3f ? 0.82f : d < 4.2f ? 0.70f : 0.60f;
            b += (H(x / 8, y / 8, 17) - 0.5f) * 0.08f;
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PDirt()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
            p[y * N + x] = 0.70f + (Q(H(x / 2, y / 2, 18), 5) - 0.5f) * 0.18f;
        return p;
    }

    static float[] PPaving()
    {
        var p = new float[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float b = 0.75f + (H(x / 16, y / 16, 19) - 0.5f) * 0.10f;
            if (x % 16 == 0 || y % 16 == 0) b -= 0.14f;
            p[y * N + x] = b;
        }
        return p;
    }

    static float[] PWhite()
    {
        var p = new float[N * N];
        for (int i = 0; i < p.Length; i++) p[i] = 1.0f;
        return p;
    }

    // ── Bake ─────────────────────────────────────────────────────────────────────
    static Texture2D Bake(float[] grey)
    {
        var tex = new Texture2D(N, N, TextureFormat.RGB24, false)
        {
            filterMode = FilterMode.Point,
            wrapMode   = TextureWrapMode.Repeat,
        };
        var px = new Color32[N * N];
        for (int i = 0; i < px.Length; i++)
        {
            byte b = (byte)(Mathf.Clamp(grey[i], 0.5f, 1f) * 255f);
            px[i] = new Color32(b, b, b, 255);
        }
        tex.SetPixels32(px);
        tex.Apply(false);
        return tex;
    }
}
