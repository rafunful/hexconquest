using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Generates and caches 16×16 pixel-art grayscale Texture2Ds for each terrain type.
/// The textures are designed to be used as _MainTex on a Standard shader material
/// whose _Color is the region tint — the shader multiplies them together so the
/// pattern appears as darker/lighter variations of the region colour.
/// </summary>
public static class HexTileArt
{
    const int SZ = 16;

    static Texture2D _grass, _wheat, _forest, _rock, _lake, _ocean;

    public static Texture2D Grass()  => _grass  ?? (_grass  = MakeGrass());
    public static Texture2D Wheat()  => _wheat  ?? (_wheat  = MakeWheat());
    public static Texture2D Forest() => _forest ?? (_forest = MakeForest());
    public static Texture2D Rock()   => _rock   ?? (_rock   = MakeRock());
    public static Texture2D Lake()   => _lake   ?? (_lake   = MakeLake());
    public static Texture2D Ocean()  => _ocean  ?? (_ocean  = MakeOcean());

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

    // ── Terrain patterns ───────────────────────────────────────────────────────

    static Texture2D MakeGrass()
    {
        var p = Fill(SZ, 0.90f);

        // Fixed-pattern scattered darker pixels (random-looking but deterministic)
        int[] darks  = { 2,5, 7,1, 11,4, 4,9, 14,7, 1,13, 9,12, 6,15, 13,3, 0,8, 15,11, 3,6 };
        int[] blades = { 5,3, 10,7, 2,11, 13,14, 7,6, 8,2, 14,10 };

        for (int i = 0; i < darks.Length; i += 2)
            Set(p, darks[i], darks[i+1], 0.62f);

        for (int i = 0; i < blades.Length; i += 2)
        {
            Set(p, blades[i], blades[i+1], 0.40f);           // blade bottom (darker)
            Set(p, blades[i], blades[i+1] + 1, 0.54f);       // blade top
        }
        return Bake(p);
    }

    static Texture2D MakeWheat()
    {
        var p = new float[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        {
            int col = x % 3;
            if (y <= 2)       // grain heads at top
                p[y*SZ+x] = col == 1 ? 0.42f : 0.90f;
            else if (y <= SZ - 3) // stalks
                p[y*SZ+x] = col == 0 ? 0.95f : col == 1 ? 0.70f : 0.83f;
            else              // ground base
                p[y*SZ+x] = 0.78f;
        }
        return Bake(p);
    }

    static Texture2D MakeForest()
    {
        var p = Fill(SZ, 0.88f);

        // Four tree canopy blobs arranged in a 2×2 pattern within the 16×16 grid
        int[] cx = { 4, 11,  4, 11 };
        int[] cy = { 4,  4, 11, 11 };
        for (int t = 0; t < 4; t++)
            Circle(p, cx[t], cy[t], 3.2f, 0.32f, 0.48f, 0.67f);

        return Bake(p);
    }

    static Texture2D MakeRock()
    {
        var p = Fill(SZ, 0.86f);
        Boulder(p, 4, 8, 3.0f);
        Boulder(p, 11, 6, 2.2f);
        Boulder(p, 8, 12, 2.0f);
        return Bake(p);
    }

    static Texture2D MakeLake()
    {
        var p = new float[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        {
            int d = (x + y) % 6;
            p[y*SZ+x] = d < 1 ? 0.62f : d < 3 ? 0.82f : 1.00f;
        }
        return Bake(p);
    }

    static Texture2D MakeOcean()
    {
        var p = new float[SZ * SZ];
        for (int y = 0; y < SZ; y++)
        for (int x = 0; x < SZ; x++)
        {
            int d = (x + y * 2) % 8;
            p[y*SZ+x] = d < 1 ? 0.52f : d < 4 ? 0.80f : 1.00f;
        }
        return Bake(p);
    }

    // ── Pattern helpers ────────────────────────────────────────────────────────

    static float[] Fill(int sz, float v)
    {
        var p = new float[sz * sz];
        for (int i = 0; i < p.Length; i++) p[i] = v;
        return p;
    }

    static void Set(float[] p, int x, int y, float v)
    {
        if (x >= 0 && x < SZ && y >= 0 && y < SZ) p[y * SZ + x] = v;
    }

    /// <summary>Filled circle with three brightness zones: core / mid / edge.</summary>
    static void Circle(float[] p, int cx, int cy, float r, float core, float mid, float edge)
    {
        int ri = Mathf.CeilToInt(r);
        for (int y = cy - ri; y <= cy + ri; y++)
        for (int x = cx - ri; x <= cx + ri; x++)
        {
            if (x < 0 || x >= SZ || y < 0 || y >= SZ) continue;
            float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
            if      (d <= r * 0.45f) p[y * SZ + x] = core;
            else if (d <= r * 0.75f) p[y * SZ + x] = mid;
            else if (d <= r)         p[y * SZ + x] = edge;
        }
    }

    static void Boulder(float[] p, int cx, int cy, float r)
        => Circle(p, cx, cy, r, 0.48f, 0.65f, 0.82f);

    // ── Texture creation ───────────────────────────────────────────────────────

    static Texture2D Bake(float[] grey)
    {
        var tex = new Texture2D(SZ, SZ, TextureFormat.RGB24, false);
        tex.filterMode = FilterMode.Point;   // pixel-art sharpness
        tex.wrapMode   = TextureWrapMode.Repeat;
        var px = new Color[SZ * SZ];
        for (int i = 0; i < px.Length; i++) { float v = grey[i]; px[i] = new Color(v, v, v); }
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }
}
