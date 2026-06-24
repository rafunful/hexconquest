using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Generates and caches 48×48 pixel-art Texture2Ds for terrain.
///
/// Two families of textures live here:
///  • FULL-COLOUR biome / shore patterns (P2). These bake the real hue into the
///    pixels so the unlit <c>tex2D * _Color</c> shader can be driven with a NEAR-WHITE
///    tint — the tint is then reserved for per-hex elevation banding + ownership dim,
///    NOT for inventing the colour. Each biome has 4 deterministic, edge-tileable
///    variants (variant = HexSeed &amp; 3) so the map never visibly stamps the same tile.
///  • LEGACY GRAYSCALE patterns (Grass/Wheat/Forest/Rock/Lake/Ocean) kept for the water
///    faces, fords and any pre-biome / resource fallback callers that still tint a single
///    hue through the shader.
///
/// Determinism: every pattern is seeded from an integer LCG (no UnityEngine.Random), so a
/// given (biome, variant) is identical across runs and machines.
/// </summary>
public static class HexTileArt
{
    const int SZ       = 48;
    const int VARIANTS = 4;

    // ── Legacy grayscale textures (water + fords + resource fallback) ───────────
    static Texture2D _grass, _wheat, _forest, _rock, _lake, _ocean;
    public static Texture2D Grass()  => _grass  ?? (_grass  = MakeGrassGray());
    public static Texture2D Wheat()  => _wheat  ?? (_wheat  = MakeWheatGray());
    public static Texture2D Forest() => _forest ?? (_forest = MakeForestGray());
    public static Texture2D Rock()   => _rock   ?? (_rock   = MakeRockGray());
    public static Texture2D Lake()   => _lake   ?? (_lake   = MakeLakeGray());
    public static Texture2D Ocean()  => _ocean  ?? (_ocean  = MakeOceanGray());

    public static Texture2D ForResource(ResourceType r)
    {
        switch (r)
        {
            case ResourceType.Wheat: return Wheat();
            case ResourceType.Tree:  return Forest();
            case ResourceType.Rock:  return Rock();
            default:                 return Grass();
        }
    }

    // ── Full-colour biome variant caches ────────────────────────────────────────
    static readonly Texture2D[] _cPlains   = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cForest   = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cHills    = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cMountain = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cDesert   = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cTundra   = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cOasis    = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cSnow     = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cSandy    = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cRocky    = new Texture2D[VARIANTS];
    static readonly Texture2D[] _cBlack    = new Texture2D[VARIANTS];

    // Land↔land transition (Bayer-dithered) textures, keyed (biomeA<<8 | biomeB), LRU cap 64.
    static readonly Dictionary<int, Texture2D> _trans = new Dictionary<int, Texture2D>();

    static int V(int variant) => ((variant % VARIANTS) + VARIANTS) % VARIANTS;

    /// <summary>Full-colour base texture for a biome + variant (lazy-cached).</summary>
    public static Texture2D ForBiome(BiomeType b, int variant)
    {
        int v = V(variant);
        switch (b)
        {
            case BiomeType.Forest:   return _cForest[v]   ?? (_cForest[v]   = MakeForest(v));
            case BiomeType.Hills:    return _cHills[v]     ?? (_cHills[v]    = MakeHills(v));
            case BiomeType.Mountain: return _cMountain[v]  ?? (_cMountain[v] = MakeMountain(v));
            case BiomeType.Desert:   return _cDesert[v]    ?? (_cDesert[v]   = MakeDesert(v));
            case BiomeType.Tundra:   return _cTundra[v]    ?? (_cTundra[v]   = MakeTundra(v));
            case BiomeType.Oasis:    return _cOasis[v]     ?? (_cOasis[v]    = MakeOasis(v));
            case BiomeType.Plains:
            default:                 return _cPlains[v]    ?? (_cPlains[v]   = MakePlains(v));
        }
    }

    /// <summary>Snow-capped mountain variant (swapped in when the Snow flag is set).</summary>
    public static Texture2D Snow(int variant)
    {
        int v = V(variant);
        return _cSnow[v] ?? (_cSnow[v] = MakeSnow(v));
    }

    /// <summary>Full-colour shore texture for a shore type + variant.</summary>
    public static Texture2D ForShore(ShoreType s, int variant)
    {
        int v = V(variant);
        switch (s)
        {
            case ShoreType.Rocky:     return _cRocky[v] ?? (_cRocky[v] = MakeRockyShore(v));
            case ShoreType.BlackSand: return _cBlack[v] ?? (_cBlack[v] = MakeBlackShore(v));
            case ShoreType.Sandy:
            default:                  return _cSandy[v] ?? (_cSandy[v] = MakeSandyShore(v));
        }
    }

    /// <summary>
    /// Representative solid colour for a biome — used to tint cliff side-walls and to
    /// pick the "B" colour dithered into edge transitions. Shared so HexTile cliffs and
    /// transition textures agree.
    /// </summary>
    public static Color BiomeColor(BiomeType b)
    {
        // P2 palette ladder: clear VALUE gap forest(dark) < plains(mid) < hills/desert(light)
        // plus hue separation so the 7 land biomes no longer share one yellow-green wedge.
        switch (b)
        {
            case BiomeType.Forest:   return C(0x22, 0x4C, 0x33);   // dark, COOLER/bluer green
            case BiomeType.Hills:    return C(0xB6, 0xA0, 0x60);   // light khaki/olive-tan (R>G, drier)
            case BiomeType.Mountain: return C(0x6E, 0x6E, 0x78);   // neutral grey
            case BiomeType.Desert:   return C(0xD7, 0xBF, 0x77);   // light tan
            case BiomeType.Tundra:   return C(0x8E, 0x9E, 0xAC);   // grey-blue (off the green axis)
            case BiomeType.Oasis:    return C(0x2F, 0xA8, 0x5A);   // vivid emerald
            case BiomeType.Plains:
            default:                 return C(0x86, 0xB0, 0x52);   // bright warm slightly-desat lawn
        }
    }

    /// <summary>
    /// Transition texture: biome-A base with biome-B Bayer-dithered into the outer ~40%
    /// radial band. Keyed by the biome pair (LRU-capped at 64 entries).
    /// </summary>
    public static Texture2D ForTransition(BiomeType a, BiomeType b)
    {
        int key = ((int)a << 8) | (int)b;
        if (_trans.TryGetValue(key, out var t) && t != null) return t;

        var buf  = ForBiome(a, 0).GetPixels();
        var bCol = BiomeColor(b);
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        {
            float dx  = (x - SZ * 0.5f) / (SZ * 0.5f);
            float dy  = (y - SZ * 0.5f) / (SZ * 0.5f);
            float rad = Mathf.Sqrt(dx * dx + dy * dy);
            float frac = Mathf.InverseLerp(0.45f, 1.0f, rad);   // wide outer ~55% blends to B
            if (frac > 0f && BayerT(x, y) < frac) buf[y * SZ + x] = bCol;
        }

        var tex = Bake(buf);
        if (_trans.Count >= 64) _trans.Clear();   // crude cap; regenerated lazily
        _trans[key] = tex;
        return tex;
    }

    // ── Full-colour biome generators ────────────────────────────────────────────

    static Texture2D MakePlains(int v)
    {
        uint s = Seed(1, v);
        var lo = C(0x6C, 0x92, 0x44); var mid = C(0x86, 0xB0, 0x52);   // brighter warm lawn green
        var hi = C(0x9C, 0xC2, 0x60);
        var buf = new Color[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        {
            float n = Mathf.PerlinNoise((x + v * 11) * 0.17f, (y + v * 11) * 0.17f);
            buf[y * SZ + x] = Color.Lerp(lo, mid, n);
            // wind streaks (sine)
            if (Mathf.Sin(x * 0.42f + y * 0.16f + v) > 0.86f) buf[y * SZ + x] = hi;
        }
        Speckle(buf, ref s, 80, lo, 0.55f);
        Speckle(buf, ref s, 50, hi, 0.50f);
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeForest(int v)
    {
        uint s = Seed(2, v);
        var canopyDark = C(0x16, 0x34, 0x22);   // dark cool canopy (bluer green, deep value)
        var mid = C(0x22, 0x4C, 0x33); var lit = C(0x36, 0x68, 0x42); var hi = C(0x4C, 0x84, 0x50);
        var buf = new Color[SZ * SZ];
        Fill(buf, canopyDark);
        int blobs = 9 + (int)(Rand01(ref s) * 4);   // 9-12 overlapping lit canopies
        for (int i = 0; i < blobs; i++)
        {
            int cx = (int)(Rand01(ref s) * SZ), cy = (int)(Rand01(ref s) * SZ);
            float r = 5f + Rand01(ref s) * 3f;
            Canopy(buf, cx, cy, r, mid, lit, hi);
        }
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeHills(int v)
    {
        uint s = Seed(3, v);
        // khaki/olive-tan "stone country": green dropped, red raised → reads dry & brown
        var grass = C(0xA6, 0x9A, 0x56); var rockL = C(0xB8, 0xA0, 0x6C); var rockD = C(0x80, 0x6C, 0x48);
        var buf = new Color[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
            buf[y * SZ + x] = (((x + y) / 8) % 2 == 1) ? rockL : grass;   // diagonal terrace bands
        for (int i = 0; i < 4; i++)
        {
            int cx = (int)(Rand01(ref s) * SZ), cy = (int)(Rand01(ref s) * SZ);
            float r = 3f + Rand01(ref s) * 2f;
            Blob3(buf, cx, cy, r, rockD, rockL, grass);
        }
        Speckle(buf, ref s, 70, rockD, 0.5f);
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeMountain(int v)
    {
        uint s = Seed(4, v);
        var dk = C(0x54, 0x54, 0x5E); var md = C(0x8A, 0x8A, 0x92); var lt = C(0xB4, 0xB4, 0xC0);
        var buf = new Color[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        {
            float diag = x - y;                       // NW lit / SE shadow facets
            buf[y * SZ + x] = diag < -4 ? lt : diag > 6 ? dk : md;
        }
        for (int y = 0; y < SZ; y++)                  // chiseled seam
        {
            int x = Wrap((int)(y * 0.6f) + (int)(Rand01(ref s) * 3));
            buf[y * SZ + x] = dk;
        }
        Speckle(buf, ref s, 60, dk, 0.5f);
        Speckle(buf, ref s, 40, lt, 0.4f);
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeSnow(int v)
    {
        uint s = Seed(5, v);
        var a = C(0xE6, 0xED, 0xF3); var b = C(0xC4, 0xD0, 0xDC);
        var rock = C(0x6A, 0x6E, 0x76); var spark = C(0xFF, 0xFF, 0xFF);
        var buf = new Color[SZ * SZ];
        Fill(buf, a);
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
            if (((x + y * 2) / 7) % 3 == 0) buf[y * SZ + x] = b;   // drift bands
        for (int i = 0; i < 3; i++)
        {
            int cx = (int)(Rand01(ref s) * SZ), cy = (int)(Rand01(ref s) * SZ);
            Blob3(buf, cx, cy, 2.2f, rock, rock, b);               // rock pokes through snow
        }
        Speckle(buf, ref s, 40, spark, 0.5f);                      // sparkles
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeDesert(int v)
    {
        uint s = Seed(6, v);
        var a = C(0xD7, 0xBF, 0x77); var lite = C(0xE8, 0xD6, 0x9A); var dk = C(0xC2, 0xA4, 0x58);
        var buf = new Color[SZ * SZ];
        Fill(buf, a);
        RippleBand(buf, lite, 7f, v,        0.50f);   // dune ripples
        RippleBand(buf, dk,   7f, v + 1.6f, 0.70f);
        Speckle(buf, ref s, 50, dk, 0.5f);            // pebbles
        for (int i = 0; i < 3; i++)                   // cracks
        {
            int x0 = (int)(Rand01(ref s) * SZ);
            for (int y = 0; y < SZ; y++)
                if (Rand01(ref s) < 0.6f) Px(buf, x0 + (int)(Mathf.Sin(y * 0.5f) * 2f), y, dk);
        }
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeTundra(int v)
    {
        uint s = Seed(7, v);
        var a = C(0x8E, 0x9E, 0xAC); var b = C(0x7A, 0x8A, 0x98);   // grey-blue, away from green
        var frost = C(0xCB, 0xD6, 0xDE); var lichen = C(0x5C, 0x68, 0x72);
        var buf = new Color[SZ * SZ];
        Fill(buf, a);
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
            if (Mathf.PerlinNoise((x + v * 5) * 0.2f, (y + v * 5) * 0.2f) < 0.45f) buf[y * SZ + x] = b;
        for (int i = 0; i < 4; i++)
        {
            int cx = (int)(Rand01(ref s) * SZ), cy = (int)(Rand01(ref s) * SZ);
            Blob3(buf, cx, cy, 3f, frost, frost, a);   // frost blobs
        }
        Speckle(buf, ref s, 60, lichen, 0.5f);
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeOasis(int v)
    {
        uint s = Seed(8, v);
        var lush = C(0x2F, 0xA8, 0x5A); var palm = C(0x1C, 0x5C, 0x2E);
        var water = C(0x2A, 0xA6, 0xC2); var sand = C(0xD8, 0xC0, 0x78);
        var buf = new Color[SZ * SZ];
        Fill(buf, lush);
        int c = SZ / 2;
        Blob3(buf, c, c, SZ * 0.42f, sand,  sand,  lush);   // sand rim
        Blob3(buf, c, c, SZ * 0.26f, water, water, sand);   // central pool
        for (int i = 0; i < 5; i++)                          // palm fans around pool
        {
            float ang = Mathf.PI * 2f * i / 5f + v;
            int px = c + (int)(Mathf.Cos(ang) * SZ * 0.34f);
            int py = c + (int)(Mathf.Sin(ang) * SZ * 0.34f);
            Blob3(buf, px, py, 2.5f, palm, palm, lush);
        }
        return Bake(Brighten(buf, v));
    }

    // ── Shore generators (full hex; water-side = high Y rows) ───────────────────

    static Texture2D MakeSandyShore(int v)
    {
        uint s = Seed(9, v);
        var dry = C(0xE2, 0xCC, 0x86); var wet = C(0xCB, 0xB3, 0x6A); var foam = C(0xEA, 0xF3, 0xF5);
        var buf = new Color[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
            buf[y * SZ + x] = Color.Lerp(dry, wet, (float)y / SZ);
        for (int x = 0; x < SZ; x++)
        {
            buf[(SZ - 1) * SZ + x] = foam;
            if (Rand01(ref s) < 0.5f) buf[(SZ - 2) * SZ + x] = foam;
        }
        Speckle(buf, ref s, 40, wet, 0.5f);
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeRockyShore(int v)
    {
        uint s = Seed(10, v);
        var rL = C(0x7E, 0x84, 0x78); var rD = C(0x5C, 0x62, 0x5A);
        var pool = C(0x2C, 0x6A, 0x6E); var foam = C(0xEA, 0xF3, 0xF5);
        var buf = new Color[SZ * SZ];
        Fill(buf, rL);
        Speckle(buf, ref s, 120, rD, 0.6f);
        Blob3(buf, SZ / 2, SZ / 3, 4f, pool, pool, rL);   // tide pool
        for (int x = 0; x < SZ; x++)
            if (Rand01(ref s) < 0.7f) buf[(SZ - 1) * SZ + x] = foam;
        return Bake(Brighten(buf, v));
    }

    static Texture2D MakeBlackShore(int v)
    {
        uint s = Seed(11, v);
        var a = C(0x34, 0x34, 0x3C); var spark = C(0x7A, 0x7A, 0x86); var foam = C(0xEA, 0xF3, 0xF5);
        var buf = new Color[SZ * SZ];
        Fill(buf, a);
        Speckle(buf, ref s, 110, spark, 0.6f);
        for (int x = 0; x < SZ; x++)
            if (Rand01(ref s) < 0.6f) buf[(SZ - 1) * SZ + x] = foam;
        return Bake(Brighten(buf, v));
    }

    // ── Legacy grayscale generators (R=G=B → tint supplies the hue) ─────────────

    static Texture2D MakeGrassGray()
    {
        uint s = Seed(20, 0);
        var buf = new Color[SZ * SZ];
        for (int i = 0; i < buf.Length; i++) buf[i] = Gray(0.90f);
        for (int i = 0; i < 120; i++)
        { int x = (int)(Rand01(ref s) * SZ), y = (int)(Rand01(ref s) * SZ); Px(buf, x, y, Gray(0.66f)); }
        for (int i = 0; i < 60; i++)
        { int x = (int)(Rand01(ref s) * SZ), y = (int)(Rand01(ref s) * SZ); Px(buf, x, y, Gray(0.48f)); Px(buf, x, y - 1, Gray(0.60f)); }
        return Bake(buf);
    }

    static Texture2D MakeWheatGray()
    {
        var buf = new Color[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        {
            int col = x % 3;
            float v = y <= 6 ? (col == 1 ? 0.42f : 0.90f)
                    : y <= SZ - 7 ? (col == 0 ? 0.95f : col == 1 ? 0.70f : 0.83f)
                    : 0.78f;
            buf[y * SZ + x] = Gray(v);
        }
        return Bake(buf);
    }

    static Texture2D MakeForestGray()
    {
        uint s = Seed(21, 0);
        var buf = new Color[SZ * SZ];
        for (int i = 0; i < buf.Length; i++) buf[i] = Gray(0.88f);
        for (int i = 0; i < 10; i++)
        {
            int cx = (int)(Rand01(ref s) * SZ), cy = (int)(Rand01(ref s) * SZ);
            Blob3(buf, cx, cy, 5f, Gray(0.32f), Gray(0.48f), Gray(0.67f));
        }
        return Bake(buf);
    }

    static Texture2D MakeRockGray()
    {
        uint s = Seed(22, 0);
        var buf = new Color[SZ * SZ];
        for (int i = 0; i < buf.Length; i++) buf[i] = Gray(0.86f);
        for (int i = 0; i < 6; i++)
        {
            int cx = (int)(Rand01(ref s) * SZ), cy = (int)(Rand01(ref s) * SZ);
            Blob3(buf, cx, cy, 3f + Rand01(ref s) * 3f, Gray(0.48f), Gray(0.65f), Gray(0.82f));
        }
        return Bake(buf);
    }

    static Texture2D MakeLakeGray()
    {
        var buf = new Color[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        { int d = (x + y) % 12; buf[y * SZ + x] = Gray(d < 2 ? 0.62f : d < 6 ? 0.82f : 1f); }
        return Bake(buf);
    }

    static Texture2D MakeOceanGray()
    {
        var buf = new Color[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        { int d = (x + y * 2) % 16; buf[y * SZ + x] = Gray(d < 2 ? 0.52f : d < 8 ? 0.80f : 1f); }
        return Bake(buf);
    }

    // ── Pattern helpers ──────────────────────────────────────────────────────────

    /// <summary>Deterministic LCG (no UnityEngine.Random).</summary>
    static uint Lcg(ref uint s) { s = s * 1664525u + 1013904223u; return s; }
    static float Rand01(ref uint s) => (Lcg(ref s) >> 8) * (1f / 16777216f);

    static uint Seed(int kind, int variant)
    {
        uint h = (uint)(kind * 73856093) ^ (uint)((variant + 1) * 19349663);
        h ^= h >> 13; h *= 2654435761u; h ^= h >> 16;
        return h == 0u ? 1u : h;
    }

    static Color C(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f);
    static Color Gray(float v)          => new Color(v, v, v);

    static int Wrap(int v) { v %= SZ; if (v < 0) v += SZ; return v; }

    /// <summary>Edge-tileable pixel write — coordinates wrap so features never clip at the seam.</summary>
    static void Px(Color[] buf, int x, int y, Color c) => buf[Wrap(y) * SZ + Wrap(x)] = c;

    static void Fill(Color[] buf, Color c) { for (int i = 0; i < buf.Length; i++) buf[i] = c; }

    /// <summary>Scattered single-pixel speckle (wrap-safe), deterministic via the LCG.</summary>
    static void Speckle(Color[] buf, ref uint s, int count, Color col, float chance)
    {
        for (int i = 0; i < count; i++)
        {
            int x = (int)(Rand01(ref s) * SZ), y = (int)(Rand01(ref s) * SZ);
            if (Rand01(ref s) <= chance) Px(buf, x, y, col);
        }
    }

    /// <summary>Diagonal sine ripple bands (dunes / waves).</summary>
    static void RippleBand(Color[] buf, Color col, float period, float phase, float thresh)
    {
        float k = 6.2831853f / period;
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
            if (Mathf.Sin((x + y * 0.3f) * k + phase) > thresh) buf[y * SZ + x] = col;
    }

    /// <summary>Filled circle with three brightness/colour zones (core / mid / edge), wrap-safe.</summary>
    static void Blob3(Color[] buf, int cx, int cy, float r, Color core, Color mid, Color edge)
    {
        int ri = Mathf.CeilToInt(r);
        for (int dy = -ri; dy <= ri; dy++)
        for (int dx = -ri; dx <= ri; dx++)
        {
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d > r) continue;
            Px(buf, cx + dx, cy + dy, d <= r * 0.45f ? core : d <= r * 0.78f ? mid : edge);
        }
    }

    /// <summary>Tree canopy blob lit from the NW (matches the iso light direction).</summary>
    static void Canopy(Color[] buf, int cx, int cy, float r, Color mid, Color lit, Color hi)
    {
        int ri = Mathf.CeilToInt(r);
        for (int dy = -ri; dy <= ri; dy++)
        for (int dx = -ri; dx <= ri; dx++)
        {
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d > r) continue;
            float litAmt = -dx - dy;   // larger toward NW (negative dx,dy)
            Color c = litAmt > r * 0.30f ? hi : litAmt > 0f ? lit : mid;
            Px(buf, cx + dx, cy + dy, c);
        }
    }

    // 4×4 ordered Bayer matrix → normalised threshold in [0,1).
    static readonly int[] Bayer4 = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    static float BayerT(int x, int y) => (Bayer4[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f;

    /// <summary>
    /// STEP A — the per-hex whole-hex value jitter is DELETED (now a no-op pass-through).
    /// Under a real directional sun, a baked 0.97–1.03 brightness offset per variant reads as a
    /// patchwork quilt that fights the light. Variety now comes from the 4 PATTERN variants plus
    /// real lighting + geometry, never from baked whole-hex value. Kept as an identity function so
    /// the 11 call sites compile unchanged.
    /// </summary>
    static Color[] Brighten(Color[] buf, int v) => buf;

    // ── Texture creation ─────────────────────────────────────────────────────────

    static Texture2D Bake(Color[] px)
    {
        // mipChain TRUE — pre-averaged mips kill the wide-map aliasing/shimmer (the single
        // biggest beauty win). FilterMode.Point keeps close-up pixel-art crispness; the GPU
        // still drops to a lower-res mip when the tile is minified, so distant terrain reads
        // as a calm solid hue instead of a shimmering speckle field.
        var tex = new Texture2D(SZ, SZ, TextureFormat.RGB24, true);
        tex.filterMode = FilterMode.Point;          // pixel-art sharpness (point base + mips)
        tex.wrapMode   = TextureWrapMode.Repeat;
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }
}
