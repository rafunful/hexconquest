using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Procedural art for buildings.
///
/// Two subsystems live here:
///  • SETTLEMENTS (Town / Keep / Capital × 5 tiers) — built through a MeshBuilder
///    accumulator into ONE baked mesh per family material (≤6 draw calls / settlement),
///    with per-vertex baked colour for per-house palette variation + face-direction
///    fake-AO, and grayscale Repeat-tiled detail textures (BuildingTex). Entry point:
///    <see cref="BuildSettlement"/>.
///  • LEGACY DISTRICT buildings (Mine/Farm/Lumberyard/Fort/Tower/MageTower/Village) — kept
///    on the old CreatePrimitive path so the project still compiles until they are deleted.
///
/// The code-drawn ICON registry (RegisterIcon/GetIcon/MakeIconSprite/...) and the
/// HexCorners / Merlons helpers are preserved unchanged.
/// </summary>
public static class BuildingArt
{
    // ── Authoring-space constants (normalised; parent localScale ≈ BigRadius*1.1) ──
    const float HEX_R  = 0.90f;   // hex corner radius
    const float SUB_R  = 0.28f;   // sub-hex radius (one slot)
    const float RING_D = 0.56f;   // ring slot distance

    // Face-direction shade factors → free fake-AO so unlit boxes don't read as flat blocks.
    const float SH_TOP = 1.00f, SH_PX = 0.85f, SH_NX = 0.70f,
                SH_PZ  = 0.82f, SH_NZ = 0.68f, SH_BOT = 0.55f;

    // Roof-specific face shades. Roofs are the PRIMARY warm accent of the settlement,
    // so they keep a much higher shade than walls (sun-side ≈ 1.0) — otherwise the
    // generic fake-AO darkens the warm tint into a muddy near-grey after tex*color.
    const float RSH_LIT = 1.00f, RSH_DIM = 0.90f, RSH_END = 0.95f;

    // Family submesh indices (must match BuildingTex.FAM_*).
    const int F_ROOF = 0, F_STONE = 1, F_WALL = 2, F_GROUND = 3, F_WALLTOP = 4, F_BANNER = 5;
    const int FAM_COUNT = 6;

    static BuildingArt() { BuildDomeTemplate(); }

    // ── Icon registry (swappable) ───────────────────────────────────────────────
    static readonly Dictionary<BuildingType, Sprite> _iconOverride = new Dictionary<BuildingType, Sprite>();
    static readonly Dictionary<BuildingType, Sprite> _iconCache    = new Dictionary<BuildingType, Sprite>();

    /// <summary>Drop in a custom (e.g. SpriteCook) icon. Takes priority over the procedural one.</summary>
    public static void RegisterIcon(BuildingType type, Sprite sprite) => _iconOverride[type] = sprite;

    public static Sprite GetIcon(BuildingType type)
    {
        if (_iconOverride.TryGetValue(type, out var ov) && ov != null) return ov;
        if (_iconCache.TryGetValue(type, out var c) && c != null) return c;
        var s = MakeIconSprite(type);
        _iconCache[type] = s;
        return s;
    }

    // ════════════════════════════════════════════════════════════════════════════
    //  MeshBuilder accumulator
    // ════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Accumulates geometry into one vertex/uv/colour/triangle buffer PER family material.
    /// All quads/tris are emitted DOUBLE-SIDED so procedural roof slabs are never culled
    /// regardless of winding. Vertex colours carry baseColour × face shade × palette jitter.
    /// </summary>
    sealed class MeshBuilder
    {
        sealed class Fam
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<Color32> c = new List<Color32>();
            public readonly List<int>     t = new List<int>();
        }

        readonly Fam[] _fam = new Fam[FAM_COUNT];

        public MeshBuilder() { for (int i = 0; i < FAM_COUNT; i++) _fam[i] = new Fam(); }

        public int TotalVerts { get { int n = 0; foreach (var f in _fam) n += f.v.Count; return n; } }

        int AddVert(int f, Vector3 p, Vector2 uv, Color col)
        {
            var ff = _fam[f];
            int i = ff.v.Count;
            ff.v.Add(p);
            ff.uv.Add(uv);
            ff.c.Add(col);
            return i;
        }

        void QuadIdx(int f, int a, int b, int c, int d)
        {
            var t = _fam[f].t;
            t.Add(a); t.Add(b); t.Add(c);  t.Add(a); t.Add(c); t.Add(d);   // front
            t.Add(a); t.Add(c); t.Add(b);  t.Add(a); t.Add(d); t.Add(c);   // back (double-sided)
        }

        void TriIdx(int f, int a, int b, int c)
        {
            var t = _fam[f].t;
            t.Add(a); t.Add(b); t.Add(c);
            t.Add(a); t.Add(c); t.Add(b);
        }

        public void AddQuad(int f, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, float uMax, float vMax)
        {
            int i0 = AddVert(f, a, new Vector2(0f, 0f), col);
            int i1 = AddVert(f, b, new Vector2(uMax, 0f), col);
            int i2 = AddVert(f, c, new Vector2(uMax, vMax), col);
            int i3 = AddVert(f, d, new Vector2(0f, vMax), col);
            QuadIdx(f, i0, i1, i2, i3);
        }

        public void AddTri(int f, Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            int i0 = AddVert(f, a, new Vector2(0f, 0f), col);
            int i1 = AddVert(f, b, new Vector2(1f, 0f), col);
            int i2 = AddVert(f, c, new Vector2(0.5f, 1f), col);
            TriIdx(f, i0, i1, i2);
        }

        public void AddTriUV(int f, Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Color col)
        {
            int i0 = AddVert(f, a, ua, col);
            int i1 = AddVert(f, b, ub, col);
            int i2 = AddVert(f, c, uc, col);
            TriIdx(f, i0, i1, i2);
        }

        /// <summary>Axis-then-yaw box. 5 faces (no bottom unless asked); per-face shade baked.</summary>
        public void AddBox(int f, Vector3 c, Vector3 s, float yaw, Color bc, float tileWU, bool bottom = false)
        {
            float hx = s.x * 0.5f, hy = s.y * 0.5f, hz = s.z * 0.5f;
            Vector3 P(float sx, float sy, float sz)
                => RotY(new Vector3(c.x + sx * hx, c.y + sy * hy, c.z + sz * hz), c, yaw);

            Vector3 p000 = P(-1, -1, -1), p100 = P(1, -1, -1), p110 = P(1, 1, -1), p010 = P(-1, 1, -1);
            Vector3 p001 = P(-1, -1, 1),  p101 = P(1, -1, 1),  p111 = P(1, 1, 1),  p011 = P(-1, 1, 1);

            float ux = Mathf.Max(0.05f, s.x / tileWU);
            float uy = Mathf.Max(0.05f, s.y / tileWU);
            float uz = Mathf.Max(0.05f, s.z / tileWU);

            AddQuad(f, p010, p110, p111, p011, Shade(bc, SH_TOP), ux, uz);   // +Y
            AddQuad(f, p100, p101, p111, p110, Shade(bc, SH_PX), uz, uy);   // +X
            AddQuad(f, p001, p000, p010, p011, Shade(bc, SH_NX), uz, uy);   // -X
            AddQuad(f, p101, p001, p011, p111, Shade(bc, SH_PZ), ux, uy);   // +Z
            AddQuad(f, p000, p100, p110, p010, Shade(bc, SH_NZ), ux, uy);   // -Z
            if (bottom) AddQuad(f, p000, p001, p101, p100, Shade(bc, SH_BOT), ux, uz);
        }

        /// <summary>Octagonal prism (~17 verts) — replaces Cylinder. Cylindrical shading via angle.</summary>
        public void AddPrism8(int f, Vector3 c, float r, float h, Color col)
        {
            const int seg = 8;
            float y0 = c.y, y1 = c.y + h;
            int baseIdx = _fam[f].v.Count;
            for (int i = 0; i < seg; i++)
            {
                float a = Mathf.PI * 2f * i / seg;
                float cx = Mathf.Cos(a), cz = Mathf.Sin(a);
                float shade = 0.62f + 0.38f * ((cx + 1f) * 0.5f);   // +X lit
                AddVert(f, new Vector3(c.x + cx * r, y0, c.z + cz * r), new Vector2(i, 0f),  Shade(col, shade * 0.88f));
                AddVert(f, new Vector3(c.x + cx * r, y1, c.z + cz * r), new Vector2(i, 1.4f), Shade(col, shade));
            }
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                QuadIdx(f, baseIdx + i * 2, baseIdx + j * 2, baseIdx + j * 2 + 1, baseIdx + i * 2 + 1);
            }
            int center = AddVert(f, new Vector3(c.x, y1, c.z), new Vector2(0.5f, 0.5f), Shade(col, 1f));
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                TriIdx(f, center, baseIdx + i * 2 + 1, baseIdx + j * 2 + 1);
            }
        }

        /// <summary>Hemisphere from a cached 8×4 template (~33 verts) — replaces Sphere.</summary>
        public void AddDome(int f, Vector3 c, float r, float h, Color col)
        {
            int baseIdx = _fam[f].v.Count;
            for (int i = 0; i < _domeV.Length; i++)
            {
                var d = _domeV[i];
                AddVert(f, new Vector3(c.x + d.x * r, c.y + d.y * h, c.z + d.z * r),
                        new Vector2((d.x + 1f) * 0.5f, (d.z + 1f) * 0.5f),
                        Shade(col, _domeShade[i]));
            }
            for (int i = 0; i < _domeT.Length; i += 3)
            {
                int a = baseIdx + _domeT[i], b = baseIdx + _domeT[i + 1], cc = baseIdx + _domeT[i + 2];
                var t = _fam[f].t;
                t.Add(a); t.Add(b); t.Add(cc);
                t.Add(a); t.Add(cc); t.Add(b);   // double-sided
            }
        }

        /// <summary>Emit one child GameObject + Mesh + MeshRenderer per non-empty family.</summary>
        public void Build(GameObject parent)
        {
            for (int i = 0; i < FAM_COUNT; i++)
            {
                var f = _fam[i];
                if (f.v.Count == 0) continue;

                var go = new GameObject("settle_fam" + i);
                go.transform.SetParent(parent.transform, false);

                var mesh = new Mesh { name = "settle_fam" + i };
                mesh.SetVertices(f.v);
                mesh.SetUVs(0, f.uv);
                mesh.SetColors(f.c);
                mesh.SetTriangles(f.t, 0);
                mesh.RecalculateNormals();   // needed so the lit toon shader shades faces by the sun
                mesh.RecalculateBounds();

                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial      = BuildingTex.FamilyMat(i);
                mr.shadowCastingMode   = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows      = false;
            }
        }
    }

    // ── Dome template (unit hemisphere, r=1 h=1) ─────────────────────────────────
    static Vector3[] _domeV;
    static float[]   _domeShade;
    static int[]     _domeT;

    static void BuildDomeTemplate()
    {
        const int seg = 8;
        float[] hs = { 0f, 0.4f, 0.7f, 0.9f };
        var v = new List<Vector3>();
        var sh = new List<float>();
        var t = new List<int>();
        var ringStart = new int[hs.Length];

        for (int r = 0; r < hs.Length; r++)
        {
            ringStart[r] = v.Count;
            float hh  = hs[r];
            float rad = Mathf.Sqrt(Mathf.Max(0f, 1f - hh * hh));
            for (int i = 0; i < seg; i++)
            {
                float a = Mathf.PI * 2f * i / seg;
                v.Add(new Vector3(Mathf.Cos(a) * rad, hh, Mathf.Sin(a) * rad));
                sh.Add(0.70f + 0.30f * hh);
            }
        }
        int apex = v.Count;
        v.Add(new Vector3(0f, 1f, 0f));
        sh.Add(1f);

        for (int r = 0; r < hs.Length - 1; r++)
            for (int i = 0; i < seg; i++)
            {
                int a0 = ringStart[r] + i,         a1 = ringStart[r] + (i + 1) % seg;
                int b0 = ringStart[r + 1] + i,     b1 = ringStart[r + 1] + (i + 1) % seg;
                t.Add(a0); t.Add(a1); t.Add(b1);
                t.Add(a0); t.Add(b1); t.Add(b0);
            }
        int top = ringStart[hs.Length - 1];
        for (int i = 0; i < seg; i++) { t.Add(top + i); t.Add(top + (i + 1) % seg); t.Add(apex); }

        _domeV = v.ToArray();
        _domeShade = sh.ToArray();
        _domeT = t.ToArray();
    }

    static Color Shade(Color c, float f) => new Color(c.r * f, c.g * f, c.b * f, c.a);

    /// <summary>Push a colour away from its own luma (saturate) and scale brightness.
    /// Used to make the roof palette a vivid, dominant warm accent that survives the
    /// grayscale-texture multiply instead of reading as a dark muddy grey.</summary>
    static Color Saturate(Color c, float sat, float val)
    {
        float g = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;   // perceptual luma
        return new Color(
            Mathf.Clamp01((g + (c.r - g) * sat) * val),
            Mathf.Clamp01((g + (c.g - g) * sat) * val),
            Mathf.Clamp01((g + (c.b - g) * sat) * val),
            c.a);
    }

    static Color Vivid(Color c) => Saturate(c, 1.20f, 1.12f);

    static Vector3 RotY(Vector3 p, Vector3 c, float yawDeg)
    {
        if (Mathf.Approximately(yawDeg, 0f)) return p;
        float a = yawDeg * Mathf.Deg2Rad, s = Mathf.Sin(a), co = Mathf.Cos(a);
        float dx = p.x - c.x, dz = p.z - c.z;
        return new Vector3(c.x + dx * co + dz * s, p.y, c.z - dx * s + dz * co);
    }

    static Vector3 SlotCenter(int slot)
    {
        if (slot <= 0) return Vector3.zero;
        float a = Mathf.Deg2Rad * 60f * (slot - 1);
        return new Vector3(Mathf.Cos(a) * RING_D, 0f, Mathf.Sin(a) * RING_D);
    }

    // ════════════════════════════════════════════════════════════════════════════
    //  Palette + composition model
    // ════════════════════════════════════════════════════════════════════════════

    static readonly Color kTerracotta = new Color(0.710f, 0.325f, 0.180f);
    static readonly Color kClay        = new Color(0.769f, 0.420f, 0.227f);
    static readonly Color kWarmBrown   = new Color(0.431f, 0.290f, 0.180f);
    static readonly Color kDarkBrown   = new Color(0.290f, 0.200f, 0.125f);
    static readonly Color kSlate       = new Color(0.290f, 0.310f, 0.341f);
    static readonly Color kBlueGrey    = new Color(0.353f, 0.420f, 0.478f);
    static readonly Color kGreenGrey   = new Color(0.337f, 0.380f, 0.353f);
    static readonly Color kThatchGold  = new Color(0.612f, 0.482f, 0.247f);

    static readonly Color kPlaster   = new Color(0.847f, 0.788f, 0.659f);
    static readonly Color kTimber    = new Color(0.353f, 0.271f, 0.180f);
    static readonly Color kWoodPlank = new Color(0.541f, 0.412f, 0.259f);
    static readonly Color kStoneLight= new Color(0.710f, 0.690f, 0.643f);
    static readonly Color kStoneMid  = new Color(0.620f, 0.596f, 0.557f);
    static readonly Color kStoneDark = new Color(0.463f, 0.447f, 0.416f);

    static readonly Color kGold        = new Color(0.878f, 0.737f, 0.239f);
    static readonly Color kRoyalBanner = new Color(0.880f, 0.140f, 0.140f);   // Capital: bright scarlet
    static readonly Color kTownBanner  = new Color(0.180f, 0.400f, 0.860f);   // Town: civic blue
    static readonly Color kMilBanner   = new Color(0.520f, 0.120f, 0.110f);   // Keep: dark martial crimson

    static readonly Color kDirt   = new Color(0.52f, 0.47f, 0.36f);
    static readonly Color kCobble = new Color(0.50f, 0.49f, 0.46f);
    static readonly Color kPaving = new Color(0.60f, 0.58f, 0.55f);

    enum RoofStyle { Gable, Hip, Flat, Thatch, Pavilion }
    enum WallKind  { None, WoodFence, Palisade, LowStone, FullStone, DoubleStone }

    struct Palette
    {
        public Color[] Roofs;
        public Color WallA, WallB, StoneLight, StoneMid, StoneDark, Wood, Ground, Gold, Banner, Slate;
        public bool   WoodTier;
    }

    struct Comp
    {
        public int      houses, minFloors, maxFloors, towers;
        public WallKind wall;
        public bool     merlons, gate, twinGate;
    }

    static int Band(int tier) => tier <= 1 ? 0 : tier == 2 ? 1 : tier == 3 ? 2 : 3;

    static Palette PaletteFor(SettleKind kind, int tier)
    {
        Color banner = kind == SettleKind.Town ? kTownBanner
                     : kind == SettleKind.Keep ? kMilBanner
                                               : kRoyalBanner;
        Color[] roofs;
        Color ground;
        switch (Band(tier))
        {
            case 0:  roofs = new[] { kThatchGold, kWarmBrown, kDarkBrown };                       ground = kDirt;   break;
            case 1:  roofs = new[] { kTerracotta, kClay, kWarmBrown, kThatchGold };               ground = kCobble; break;
            case 2:  roofs = new[] { kTerracotta, kClay, kSlate, kWarmBrown };                    ground = kCobble; break;
            default: roofs = new[] { kTerracotta, kClay, kSlate, kBlueGrey, kGreenGrey, kWarmBrown }; ground = kPaving; break;
        }
        // Roofs are the dominant warm accent → bake in extra saturation/brightness up
        // front so every roof usage (houses, towers, gatehouse, palace) reads warm.
        for (int i = 0; i < roofs.Length; i++) roofs[i] = Vivid(roofs[i]);
        return new Palette
        {
            Roofs = roofs,
            WallA = kPlaster, WallB = kWoodPlank, Wood = kWoodPlank,
            StoneLight = kStoneLight, StoneMid = kStoneMid, StoneDark = kStoneDark,
            Gold = kGold, Banner = banner, Slate = kSlate,
            Ground = ground, WoodTier = Band(tier) == 0,
        };
    }

    static Comp Mk(int houses, int fmin, int fmax, WallKind w, int towers, bool merl, bool gate, bool twin)
        => new Comp { houses = houses, minFloors = fmin, maxFloors = fmax, wall = w, towers = towers, merlons = merl, gate = gate, twinGate = twin };

    static Comp CompFor(SettleKind kind, int tier)
    {
        if (kind == SettleKind.Town)
            switch (tier)
            {
                case 1:  return Mk(4, 1, 1, WallKind.None,      0, false, false, false);
                case 2:  return Mk(5, 1, 2, WallKind.WoodFence, 0, false, false, false);
                case 3:  return Mk(6, 2, 3, WallKind.LowStone,  2, false, true,  false);
                case 4:  return Mk(7, 2, 4, WallKind.FullStone, 4, true,  true,  false);
                default: return Mk(8, 3, 5, WallKind.FullStone, 6, true,  true,  true);
            }
        if (kind == SettleKind.Keep)
            switch (tier)
            {
                case 1:  return Mk(3, 1, 1, WallKind.Palisade,    0, false, false, false);
                case 2:  return Mk(3, 1, 2, WallKind.FullStone,   2, true,  false, false);
                case 3:  return Mk(3, 1, 2, WallKind.FullStone,   4, true,  true,  false);
                case 4:  return Mk(4, 2, 3, WallKind.FullStone,   6, true,  true,  false);
                default: return Mk(4, 2, 3, WallKind.DoubleStone, 6, true,  true,  true);
            }
        // Capital
        switch (tier)
        {
            case 1:  return Mk(3, 1, 1, WallKind.Palisade,    0, false, false, false);
            case 2:  return Mk(5, 1, 2, WallKind.LowStone,    2, false, false, false);
            case 3:  return Mk(6, 2, 3, WallKind.FullStone,   4, true,  true,  false);
            case 4:  return Mk(7, 2, 3, WallKind.FullStone,   6, true,  true,  false);
            default: return Mk(8, 3, 4, WallKind.DoubleStone, 6, true,  true,  true);
        }
    }

    // ════════════════════════════════════════════════════════════════════════════
    //  Settlement dispatch
    // ════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Builds a whole-hex settlement (Town/Keep/Capital tier 1..5) under <paramref name="parent"/>
    /// as ≤6 family submeshes. Per-hex UNIQUE mesh seeded from <paramref name="seed"/>.
    /// </summary>
    // Back-compat: callers without terrain context (shim/tests) get flat plains ground.
    public static void BuildSettlement(SettleKind kind, int tier, GameObject parent, int seed)
        => BuildSettlement(kind, tier, parent, seed, BiomeType.Plains, 0f);

    /// <summary>
    /// Builds a settlement, integrating it with the hex terrain (user request):
    /// ground plate tinted by biome, hilltop TERRACING by elevation, and on Forest the
    /// unfilled ring slots keep retained trees so the town reads as carved into the woods.
    /// </summary>
    public static void BuildSettlement(SettleKind kind, int tier, GameObject parent, int seed,
                                       BiomeType biome, float elevation)
    {
        if (kind == SettleKind.None) kind = SettleKind.Town;
        tier = Mathf.Clamp(tier, 1, Settlements.MAX_TIER);

        var rng  = new System.Random(seed * 9176 + tier * 31);
        var pal  = PaletteFor(kind, tier);
        var comp = CompFor(kind, tier);
        int footprint = Mathf.Clamp((int)Settlements.Get(kind, tier).Footprint, 1, Settlements.FillOrder.Length);

        var mb = new MeshBuilder();

        // (1) developed ground — tinted by biome so the settlement still belongs to its terrain.
        Color ground = Color.Lerp(pal.Ground, BiomeGround(biome), 0.5f);
        GroundPlate(mb, HEX_R, ground);

        // (1b) hilltop terrace: on elevated ground, ring the settlement with a stone retaining
        // skirt so it reads as built ON the hill rather than floating/buried (Plains stays flat).
        if (elevation > 0.55f)
            TerraceSkirt(mb, HEX_R * 0.98f, Mathf.Lerp(0.04f, 0.16f, Mathf.InverseLerp(0.55f, 1f, elevation)),
                         pal.StoneMid, pal.StoneDark);

        // (2) city walls — for any multi-slot settlement the ring sits at the hex edge so
        // the WHOLE packed town is enclosed (curtain + corner towers + gatehouse below).
        float wallR = footprint <= 1 ? 0.42f : 0.87f;
        BuildWalls(mb, comp, wallR, pal, rng);

        // (3) per-slot dense house BLOCKS. Every filled sub-hex is packed with a jittered
        // GRID of little buildings laid out in rows with narrow street gaps → reads as
        // city blocks, not a few huts. The centre slot keeps a cleared PLAZA radius so the
        // landmark stays the heart, RINGED (not buried) by the surrounding blocks.
        float pitch  = Mathf.Lerp(0.132f, 0.120f, (tier - 1) / 4f);   // block grain (denser ↑tier)
        float clip   = comp.wall == WallKind.None ? HEX_R * 0.93f : wallR - 0.05f;
        float plazaR = LandmarkClear(kind, tier);
        for (int i = 0; i < footprint; i++)
        {
            int slot = Settlements.FillOrder[i];
            Vector3 sc = SlotCenter(slot);
            float avoid = slot == 0 ? plazaR : 0.012f;
            HouseCluster(mb, sc, SUB_R, pitch, pal, rng, comp.minFloors, comp.maxFloors, avoid, clip);
        }

        // (4) centre landmark
        switch (kind)
        {
            case SettleKind.Capital: Palace(mb, tier, pal, rng); break;
            case SettleKind.Keep:    Donjon(mb, Vector3.zero, 0.28f + 0.03f * tier, 0.42f + 0.12f * tier,
                                            pal.StoneLight, pal.StoneMid, true, pal.Banner, rng); break;
            default:                 CivicLandmark(mb, tier, pal, rng); break;
        }

        // (5) gatehouse on one wall edge
        if (comp.gate)
        {
            var c = HexCorners(wallR);
            Vector3 gatePos = (c[0] + c[1]) * 0.5f;
            Vector3 dir = c[1] - c[0];
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            Gatehouse(mb, gatePos, yaw, pal.StoneLight, pal.Roofs[0], comp.twinGate, rng);
        }

        // (6) central PLAZA paving + market stalls / well ringing the landmark on the
        // streets that feed the square, plus a fountain at higher tiers.
        if (tier >= 3) PlazaPlate(mb, plazaR * 1.06f, pal);
        PlazaProps(mb, kind, tier, plazaR, pal, rng);
        if (tier >= 3) Fountain(mb, new Vector3(Mathf.Cos(2.2f) * plazaR * 0.62f, 0f,
                                                Mathf.Sin(2.2f) * plazaR * 0.62f), pal.StoneLight);
        ScatterTrees(mb, tier, wallR, rng, footprint, biome);

        mb.Build(parent);
    }

    /// <summary>Representative ground tint per biome (what the cleared/developed plaza looks like).</summary>
    static Color BiomeGround(BiomeType b) => b switch
    {
        BiomeType.Forest   => new Color(0.34f, 0.27f, 0.17f),  // cleared dirt/loam
        BiomeType.Desert   => new Color(0.80f, 0.70f, 0.46f),  // sandy plaza
        BiomeType.Tundra   => new Color(0.62f, 0.64f, 0.62f),  // frosted gravel
        BiomeType.Hills    => new Color(0.52f, 0.48f, 0.40f),  // rocky terrace
        BiomeType.Mountain => new Color(0.48f, 0.47f, 0.50f),  // bare rock
        BiomeType.Oasis    => new Color(0.40f, 0.42f, 0.28f),  // lush trampled grass
        _                  => new Color(0.46f, 0.42f, 0.30f),  // plains packed earth
    };

    /// <summary>Stone retaining ring around the settlement base — sells a hilltop terrace.</summary>
    static void TerraceSkirt(MeshBuilder mb, float r, float drop, Color stoneLight, Color stoneDark)
    {
        var c = HexCorners(r);
        for (int i = 0; i < 6; i++)
        {
            Vector3 a = c[i], b = c[(i + 1) % 6];
            Vector3 mid = (a + b) * 0.5f;
            Vector3 dir = b - a;
            float len = dir.magnitude;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            // a low retaining wall segment sitting just below the ground plate
            mb.AddBox(F_WALL, new Vector3(mid.x, 0.012f - drop * 0.5f, mid.z),
                      new Vector3(len, drop, 0.05f), yaw,
                      (i % 2 == 0) ? stoneLight : stoneDark, 1f);
        }
    }

    // ── §1 building blocks ───────────────────────────────────────────────────────

    static void GroundPlate(MeshBuilder mb, float r, Color col)
    {
        const float GD = 3f;   // ground texture repeats across the hex
        var c = HexCorners(r);
        Vector3 ctr = new Vector3(0f, 0.012f, 0f);
        Vector2 ctrUv = new Vector2(GD * 0.5f, GD * 0.5f);
        for (int i = 0; i < 6; i++)
        {
            Vector3 a = c[i]; a.y = 0.012f;
            Vector3 b = c[(i + 1) % 6]; b.y = 0.012f;
            mb.AddTriUV(F_GROUND, ctr, a, b,
                        ctrUv,
                        new Vector2((a.x / r + 1f) * 0.5f * GD, (a.z / r + 1f) * 0.5f * GD),
                        new Vector2((b.x / r + 1f) * 0.5f * GD, (b.z / r + 1f) * 0.5f * GD),
                        col);
        }
        // grounding shadow ring (slightly larger, darker, just below the plate)
        var c2 = HexCorners(r * 1.07f);
        Vector3 ctr2 = new Vector3(0f, 0.006f, 0f);
        Color sh = new Color(0.16f, 0.15f, 0.14f);
        for (int i = 0; i < 6; i++)
        {
            Vector3 a = c2[i]; a.y = 0.006f;
            Vector3 b = c2[(i + 1) % 6]; b.y = 0.006f;
            mb.AddTriUV(F_GROUND, ctr2, a, b, Vector2.zero, Vector2.zero, Vector2.zero, sh);
        }
    }

    static void House(MeshBuilder mb, Vector3 pos, float yaw, Vector2 foot, int floors,
                      Color wallCol, Color roofCol, RoofStyle style, System.Random rng)
    {
        float wallH = 0.07f + 0.085f * Mathf.Max(1, floors);
        mb.AddBox(F_WALL, new Vector3(pos.x, pos.y + wallH * 0.5f, pos.z),
                  new Vector3(foot.x, wallH, foot.y), yaw, wallCol, 0.12f);

        float baseY = pos.y + wallH;
        Roof(mb, pos, baseY, foot, yaw, roofCol, style);

        if (floors >= 2 && rng.NextDouble() < 0.35)   // chimney (multi-floor only → cheaper)
        {
            Vector3 ch = RotY(new Vector3(pos.x + foot.x * 0.25f, 0f, pos.z + foot.y * 0.2f), pos, yaw);
            mb.AddBox(F_WALL, new Vector3(ch.x, baseY + 0.05f, ch.z),
                      new Vector3(0.02f, 0.09f, 0.02f), yaw, Shade(wallCol, 0.7f), 0.1f);
        }
    }

    static void Roof(MeshBuilder mb, Vector3 pos, float baseY, Vector2 foot, float yaw, Color col, RoofStyle style)
    {
        float hw = foot.x * 0.62f, hd = foot.y * 0.62f;

        if (style == RoofStyle.Flat)
        {
            mb.AddBox(F_ROOF, new Vector3(pos.x, baseY + 0.012f, pos.z),
                      new Vector3(foot.x * 1.06f, 0.025f, foot.y * 1.06f), yaw, col, 0.10f);
            return;
        }

        if (style == RoofStyle.Hip || style == RoofStyle.Pavilion)
        {
            float rh = hw * 1.05f;
            Vector3 apex = new Vector3(pos.x, baseY + rh, pos.z);
            Vector3 c0 = RotY(new Vector3(pos.x - hw, baseY, pos.z - hd), pos, yaw);
            Vector3 c1 = RotY(new Vector3(pos.x + hw, baseY, pos.z - hd), pos, yaw);
            Vector3 c2 = RotY(new Vector3(pos.x + hw, baseY, pos.z + hd), pos, yaw);
            Vector3 c3 = RotY(new Vector3(pos.x - hw, baseY, pos.z + hd), pos, yaw);
            mb.AddTri(F_ROOF, c0, c1, apex, Shade(col, RSH_DIM));
            mb.AddTri(F_ROOF, c1, c2, apex, Shade(col, RSH_LIT));
            mb.AddTri(F_ROOF, c2, c3, apex, Shade(col, RSH_LIT));
            mb.AddTri(F_ROOF, c3, c0, apex, Shade(col, RSH_DIM));
            return;
        }

        // Gable / Thatch: ridge along Z
        float rh2 = hw * (style == RoofStyle.Thatch ? 0.7f : 0.85f);
        float ridY = baseY + rh2;
        Vector3 e0 = RotY(new Vector3(pos.x - hw, baseY, pos.z - hd), pos, yaw);
        Vector3 e1 = RotY(new Vector3(pos.x - hw, baseY, pos.z + hd), pos, yaw);
        Vector3 e2 = RotY(new Vector3(pos.x + hw, baseY, pos.z + hd), pos, yaw);
        Vector3 e3 = RotY(new Vector3(pos.x + hw, baseY, pos.z - hd), pos, yaw);
        Vector3 r0 = RotY(new Vector3(pos.x, ridY, pos.z - hd), pos, yaw);
        Vector3 r1 = RotY(new Vector3(pos.x, ridY, pos.z + hd), pos, yaw);
        float us = foot.y / 0.10f, vs = hw / 0.10f;
        mb.AddQuad(F_ROOF, e0, e1, r1, r0, Shade(col, RSH_DIM), us, vs);
        mb.AddQuad(F_ROOF, e3, r0, r1, e2, Shade(col, RSH_LIT), us, vs);
        mb.AddTri(F_ROOF, e0, r0, e3, Shade(col, RSH_END));
        mb.AddTri(F_ROOF, e1, e2, r1, Shade(col, RSH_END));
    }

    /// <summary>Cleared radius around the central landmark so houses ring it, leaving a plaza.</summary>
    static float LandmarkClear(SettleKind kind, int tier)
    {
        if (kind == SettleKind.Capital) return 0.20f + 0.022f * tier;   // .222 → .31
        if (kind == SettleKind.Keep)    return 0.18f + 0.016f * tier;   // .196 → .26
        return 0.15f + 0.022f * tier;                                   // Town .172 → .26
    }

    /// <summary>Lighter paving disc under the central square so the plaza reads as paved.</summary>
    static void PlazaPlate(MeshBuilder mb, float r, Palette pal)
    {
        var c = HexCorners(r);
        Color col = Color.Lerp(pal.Ground, kPaving, 0.6f);
        Vector3 ctr = new Vector3(0f, 0.016f, 0f);
        for (int i = 0; i < 6; i++)
        {
            Vector3 a = c[i]; a.y = 0.016f;
            Vector3 b = c[(i + 1) % 6]; b.y = 0.016f;
            mb.AddTriUV(F_GROUND, ctr, a, b, new Vector2(0.5f, 0.5f),
                        new Vector2(0f, 0f), new Vector2(1f, 0f), col);
        }
    }

    /// <summary>Market stalls (+ a well) ringing the plaza on the streets feeding the square.</summary>
    static void PlazaProps(MeshBuilder mb, SettleKind kind, int tier, float ringR, Palette pal, System.Random rng)
    {
        int stalls = kind == SettleKind.Keep ? 0 : Mathf.Clamp(tier + 1, 2, 6);
        float a0 = (float)(rng.NextDouble() * Mathf.PI * 2.0);
        for (int i = 0; i < stalls; i++)
        {
            float a = a0 + Mathf.PI * 2f * i / Mathf.Max(1, stalls) + (float)(rng.NextDouble() * 0.3 - 0.15);
            float r = ringR * (1.04f + (float)rng.NextDouble() * 0.14f);
            Vector3 p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            Color cloth = (i % 2 == 0) ? pal.Banner : Vivid(pal.Roofs[rng.Next(pal.Roofs.Length)]);
            MarketStall(mb, p, cloth);
        }
        if (kind != SettleKind.Keep && tier <= 2)
            Well(mb, new Vector3(Mathf.Cos(a0 + 1.6f) * ringR * 0.75f, 0f,
                                 Mathf.Sin(a0 + 1.6f) * ringR * 0.75f), pal.StoneMid);
    }

    /// <summary>A small church/temple: stone body + tall pointed cone — dotted through the town.</summary>
    static void MiniSpire(MeshBuilder mb, Vector3 pos, float foot, Palette pal, System.Random rng)
    {
        float w     = foot * 0.74f;
        float bodyH = 0.16f + (float)rng.NextDouble() * 0.10f;
        mb.AddBox(F_STONE, new Vector3(pos.x, bodyH * 0.5f, pos.z), new Vector3(w, bodyH, w), 0f, pal.StoneLight, 0.12f);
        mb.AddDome(F_ROOF, new Vector3(pos.x, bodyH, pos.z), w * 0.62f, w * 2.4f, pal.Slate);   // narrow spire
    }

    /// <summary>
    /// THE DENSITY WORKHORSE. Packs a sub-hex with a jittered grid of small buildings:
    /// rows aligned to one block orientation (so the gaps between cells read as streets),
    /// a cleared <paramref name="avoid"/> plaza radius around any landmark, and per-lot
    /// variety in height (1..maxFloors, occasional towers/spires), footprint, roof style
    /// (gable/hip/flat/thatch) and roof colour. <paramref name="clip"/> keeps the town
    /// inside the city wall. All deterministic via <paramref name="rng"/>.
    /// </summary>
    static void HouseCluster(MeshBuilder mb, Vector3 center, float subR, float pitch, Palette pal,
                             System.Random rng, int floorMin, int floorMax, float avoid, float clip)
    {
        float gridYaw   = (float)(rng.NextDouble() * 50.0 - 25.0);   // one street orientation / block
        float houseFrac = 0.70f;                                     // rest of each cell = street gap
        float outer     = subR - 0.015f;
        float jit       = pitch * 0.10f;
        int   half      = Mathf.CeilToInt(outer / pitch) + 1;

        for (int gx = -half; gx <= half; gx++)
        for (int gz = -half; gz <= half; gz++)
        {
            float lx = gx * pitch + (float)(rng.NextDouble() * 2.0 - 1.0) * jit;
            float lz = gz * pitch + (float)(rng.NextDouble() * 2.0 - 1.0) * jit;
            float rr = Mathf.Sqrt(lx * lx + lz * lz);
            if (rr > outer || rr < avoid) continue;

            Vector3 cell = RotY(new Vector3(center.x + lx, 0f, center.z + lz), center, gridYaw);
            if (new Vector2(cell.x, cell.z).magnitude > clip) continue;   // stay inside the walls
            if (rng.NextDouble() < 0.08) continue;                        // courtyard / street-widening gap

            float baseFoot = pitch * houseFrac;
            float yaw      = gridYaw + (float)(rng.NextDouble() * 16.0 - 8.0);
            double roll    = rng.NextDouble();

            if (roll < 0.08)   // slender TOWER lot → skyline variety
            {
                float tf  = baseFoot * 0.64f;
                int   tfl = Mathf.Min(floorMax + 3, floorMax + 1 + rng.Next(2));
                RoofStyle ts = rng.NextDouble() < 0.5 ? RoofStyle.Hip : RoofStyle.Flat;
                Color tw  = rng.NextDouble() < 0.5 ? pal.StoneLight : pal.WallA;
                Color tr  = Vivid(pal.Roofs[rng.Next(pal.Roofs.Length)]);
                House(mb, cell, yaw, new Vector2(tf, tf), tfl, tw, tr, ts, rng);
                continue;
            }
            if (roll < 0.13)   // small church / temple spire
            {
                MiniSpire(mb, cell, baseFoot, pal, rng);
                continue;
            }

            int   floors = rng.Next(floorMin, floorMax + 1);
            Color wall   = rng.NextDouble() < 0.5 ? pal.WallA : pal.WallB;
            Color roof   = Shade(pal.Roofs[rng.Next(pal.Roofs.Length)], 1f + ((float)rng.NextDouble() * 0.08f - 0.04f));
            RoofStyle st = pal.WoodTier ? RoofStyle.Thatch
                         : roll < 0.30  ? RoofStyle.Flat
                         : roll < 0.55  ? RoofStyle.Hip
                                        : RoofStyle.Gable;
            Vector2 foot = new Vector2(baseFoot * (0.82f + (float)rng.NextDouble() * 0.18f),
                                       baseFoot * (0.82f + (float)rng.NextDouble() * 0.18f));
            House(mb, cell, yaw, foot, floors, wall, roof, st, rng);
        }
    }

    static void Tower(MeshBuilder mb, Vector3 baseP, float r, float h, Color stone,
                      Color roofCol, bool crenel, bool conical, System.Random rng)
    {
        Vector3 c = new Vector3(baseP.x, 0f, baseP.z);
        mb.AddPrism8(F_STONE, c, r, h, stone);
        if (crenel)
            mb.AddPrism8(F_WALLTOP, new Vector3(c.x, h - 0.01f, c.z), r * 1.12f, 0.06f, Shade(stone, 1.05f));
        if (conical)
            mb.AddDome(F_ROOF, new Vector3(c.x, h + 0.02f, c.z), r * 1.18f, r * 1.7f, roofCol);
    }

    static void WallSegment(MeshBuilder mb, Vector3 a, Vector3 b, float h, float thick, Color stone, bool merlons)
    {
        Vector3 mid = (a + b) * 0.5f; mid.y = h * 0.5f;
        Vector3 d = b - a;
        float len = new Vector3(d.x, 0f, d.z).magnitude + thick;
        float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        mb.AddBox(F_STONE, mid, new Vector3(thick, h, len), yaw, stone, 0.16f);
        if (merlons)
        {
            Vector3 top = mid; top.y = h + 0.025f;
            mb.AddBox(F_WALLTOP, top, new Vector3(thick * 1.04f, 0.05f, len), yaw, Shade(stone, 1.05f), 0.16f);
        }
    }

    static void CurtainWall(MeshBuilder mb, float radius, float h, float thick, Color stone,
                            bool merlons, int towerCount, Color towerRoof, System.Random rng)
    {
        var c = HexCorners(radius);
        for (int i = 0; i < 6; i++)
            WallSegment(mb, c[i], c[(i + 1) % 6], h, thick, stone, merlons);
        for (int i = 0; i < towerCount && i < 6; i++)
            Tower(mb, c[i], thick * 1.6f, h * 1.25f, stone, towerRoof, merlons, true, rng);
    }

    static void BuildWalls(MeshBuilder mb, Comp comp, float r, Palette pal, System.Random rng)
    {
        switch (comp.wall)
        {
            case WallKind.None:
                return;
            case WallKind.WoodFence:
            {
                var c = HexCorners(r);
                for (int i = 0; i < 6; i++) WallSegment(mb, c[i], c[(i + 1) % 6], 0.10f, 0.03f, pal.Wood, false);
                return;
            }
            case WallKind.Palisade:
            {
                var c = HexCorners(r);
                for (int i = 0; i < 6; i++) WallSegment(mb, c[i], c[(i + 1) % 6], 0.20f, 0.05f, pal.Wood, false);
                return;
            }
            case WallKind.LowStone:
                CurtainWall(mb, r, 0.18f, 0.07f, pal.StoneMid, comp.merlons, comp.towers, pal.Roofs[0], rng);
                return;
            case WallKind.FullStone:
                CurtainWall(mb, r, 0.30f, 0.09f, pal.StoneMid, comp.merlons, comp.towers, pal.Roofs[0], rng);
                return;
            case WallKind.DoubleStone:
                CurtainWall(mb, 0.86f, 0.32f, 0.10f, pal.StoneMid,   true, Mathf.Min(comp.towers, 6), pal.Roofs[0], rng);
                CurtainWall(mb, 0.50f, 0.40f, 0.10f, pal.StoneLight, true, 4,                         pal.Roofs[0], rng);
                return;
        }
    }

    static void Gatehouse(MeshBuilder mb, Vector3 pos, float yaw, Color stone, Color roof, bool twin, System.Random rng)
    {
        float off = 0.10f;
        Vector3 left  = RotY(new Vector3(pos.x - off, 0f, pos.z), pos, yaw);
        Vector3 right = RotY(new Vector3(pos.x + off, 0f, pos.z), pos, yaw);
        float th = twin ? 0.40f : 0.34f;
        Tower(mb, left,  0.07f, th, stone, roof, true, true, rng);
        Tower(mb, right, 0.07f, th, stone, roof, true, true, rng);
        mb.AddBox(F_STONE, new Vector3(pos.x, th * 0.85f, pos.z), new Vector3(0.24f, 0.08f, 0.06f), yaw, stone, 0.16f);
        mb.AddBox(F_STONE, new Vector3(pos.x, 0.11f, pos.z), new Vector3(0.10f, 0.22f, 0.04f), yaw,
                  new Color(0.12f, 0.10f, 0.09f), 0.1f);   // dark gate
    }

    static void Donjon(MeshBuilder mb, Vector3 pos, float w, float h, Color stone, Color dark,
                       bool banner, Color bannerCol, System.Random rng)
    {
        float baseH = h * 0.56f;
        mb.AddBox(F_STONE, new Vector3(pos.x, baseH * 0.5f, pos.z), new Vector3(w, baseH, w), 0f, stone, 0.16f);
        float h2 = h * 0.9f;
        mb.AddBox(F_STONE, new Vector3(pos.x, baseH + h2 * 0.5f, pos.z), new Vector3(w * 0.7f, h2, w * 0.7f), 0f, dark, 0.16f);
        float top = baseH + h2;
        mb.AddBox(F_WALLTOP, new Vector3(pos.x, top + 0.03f, pos.z), new Vector3(w * 0.74f, 0.06f, w * 0.74f), 0f, Shade(stone, 1.05f), 0.12f);
        if (banner) Banner(mb, new Vector3(pos.x, top, pos.z), 0.22f, bannerCol);   // military banner above the tree line
    }

    static void Palace(MeshBuilder mb, int tier, Palette pal, System.Random rng)
    {
        if (tier <= 1)   // wooden great hall
        {
            House(mb, Vector3.zero, 0f, new Vector2(0.30f, 0.40f), 2, pal.Wood, pal.Roofs[0], RoofStyle.Gable, rng);
            Banner(mb, new Vector3(0f, 0.30f, 0f), 0.18f, pal.Banner);
            return;
        }

        mb.AddBox(F_STONE, new Vector3(0f, 0.10f, 0f), new Vector3(0.46f, 0.20f, 0.46f), 0f, pal.StoneLight, 0.16f);

        if (tier == 2)   // stone base + pitched roof + one tower
        {
            mb.AddBox(F_STONE, new Vector3(0f, 0.24f, 0f), new Vector3(0.30f, 0.28f, 0.30f), 0f, pal.StoneMid, 0.16f);
            Roof(mb, Vector3.zero, 0.38f, new Vector2(0.30f, 0.30f), 0f, pal.Roofs[Mathf.Min(1, pal.Roofs.Length - 1)], RoofStyle.Hip);
            Tower(mb, new Vector3(0.20f, 0f, 0.20f), 0.06f, 0.40f, pal.StoneMid, pal.Roofs[0], true, true, rng);
            Banner(mb, new Vector3(0f, 0.30f, 0f), 0.16f, pal.Banner);
            return;
        }

        // tier >= 3: TALL central block + GOLD dome (capital signature) + corner
        // turrets + a tall ROYAL banner that pokes well above houses & the tree line.
        mb.AddBox(F_STONE, new Vector3(0f, 0.40f, 0f), new Vector3(0.28f, 0.62f, 0.28f), 0f, pal.StoneMid, 0.16f);
        float domeBase = 0.71f;
        mb.AddDome(F_ROOF, new Vector3(0f, domeBase, 0f), 0.19f, 0.24f, pal.Gold);             // golden dome
        mb.AddPrism8(F_BANNER, new Vector3(0f, domeBase - 0.01f, 0f), 0.18f, 0.02f, pal.Gold); // gold drum trim

        float t = 0.20f;
        foreach (var cc in new[] { new Vector3(t, 0, t), new Vector3(-t, 0, t), new Vector3(t, 0, -t), new Vector3(-t, 0, -t) })
            Tower(mb, cc, 0.05f, 0.44f, pal.StoneLight, pal.Roofs[0], true, true, rng);
        Banner(mb, new Vector3(0f, domeBase + 0.22f, 0f), 0.28f, pal.Banner);

        if (tier >= 5)
            foreach (var cc in new[] { new Vector3(t * 1.4f, 0, 0), new Vector3(-t * 1.4f, 0, 0),
                                       new Vector3(0, 0, t * 1.4f), new Vector3(0, 0, -t * 1.4f) })
                Tower(mb, cc, 0.045f, 0.52f, pal.StoneLight, pal.Roofs[0], false, true, rng);
    }

    static void CivicLandmark(MeshBuilder mb, int tier, Palette pal, System.Random rng)
    {
        if (tier <= 1)   // modest town centre hall
        {
            House(mb, Vector3.zero, 0f, new Vector2(0.18f, 0.22f), 2, pal.WallA, pal.Roofs[0], RoofStyle.Gable, rng);
            return;
        }

        if (tier == 2)   // town hall, 2 floors
        {
            mb.AddBox(F_WALL, new Vector3(0f, 0.13f, 0f), new Vector3(0.28f, 0.26f, 0.30f), 0f, pal.WallA, 0.12f);
            Roof(mb, Vector3.zero, 0.26f, new Vector2(0.28f, 0.30f), 0f, pal.Roofs[0], RoofStyle.Hip);
            Banner(mb, new Vector3(0f, 0.26f, 0f), 0.14f, pal.Banner);
            return;
        }

        // tier >= 3: civic church/cathedral — nave + a TALL POINTED neutral SPIRE
        // (no gold dome, no royal banner). The narrow grey spire is the Town's
        // readable silhouette, distinct from the Capital dome and the Keep donjon.
        mb.AddBox(F_STONE, new Vector3(0f, 0.14f, 0f), new Vector3(0.30f, 0.28f, 0.34f), 0f, pal.StoneLight, 0.16f);
        Roof(mb, Vector3.zero, 0.28f, new Vector2(0.30f, 0.34f), 0f, pal.Roofs[Mathf.Min(2, pal.Roofs.Length - 1)], RoofStyle.Gable);

        float spH = tier >= 5 ? 0.80f : 0.64f;
        mb.AddBox(F_STONE, new Vector3(0f, spH * 0.5f, 0.16f), new Vector3(0.10f, spH, 0.10f), 0f, pal.StoneLight, 0.12f);
        mb.AddDome(F_ROOF, new Vector3(0f, spH, 0.16f), 0.055f, 0.22f, pal.Slate);   // tall pointed cone

        if (tier >= 4)   // domed civic hall (slate, not gold)
            mb.AddDome(F_ROOF, new Vector3(0f, 0.30f, 0f), 0.13f, 0.14f, pal.Slate);

        Banner(mb, new Vector3(0f, spH + 0.04f, 0.16f), 0.16f, pal.Banner);
    }

    // ── Detail props ───────────────────────────────────────────────────────────

    static void MarketStall(MeshBuilder mb, Vector3 pos, Color cloth)
    {
        mb.AddBox(F_WALL, new Vector3(pos.x, pos.y + 0.03f, pos.z), new Vector3(0.08f, 0.06f, 0.06f), 0f, new Color(0.5f, 0.38f, 0.24f), 0.1f);
        mb.AddBox(F_BANNER, new Vector3(pos.x, pos.y + 0.08f, pos.z), new Vector3(0.10f, 0.012f, 0.08f), 0f, cloth, 1f);
    }

    static void Banner(MeshBuilder mb, Vector3 baseP, float height, Color col)
    {
        mb.AddBox(F_BANNER, new Vector3(baseP.x, baseP.y + height * 0.5f, baseP.z),
                  new Vector3(0.012f, height, 0.012f), 0f, new Color(0.30f, 0.25f, 0.18f), 1f);
        float fy = baseP.y + height * 0.80f;
        Vector3 a = new Vector3(baseP.x, fy, baseP.z);
        Vector3 b = new Vector3(baseP.x + 0.12f, fy, baseP.z);
        Vector3 c = new Vector3(baseP.x + 0.12f, fy - 0.08f, baseP.z);
        Vector3 d = new Vector3(baseP.x, fy - 0.08f, baseP.z);
        mb.AddQuad(F_BANNER, a, b, c, d, col, 1f, 1f);
    }

    static void Well(MeshBuilder mb, Vector3 pos, Color stone)
    {
        mb.AddPrism8(F_STONE, pos, 0.05f, 0.05f, stone);
        mb.AddBox(F_WALL, new Vector3(pos.x, pos.y + 0.11f, pos.z), new Vector3(0.012f, 0.12f, 0.012f), 0f, new Color(0.4f, 0.3f, 0.18f), 1f);
        mb.AddBox(F_ROOF, new Vector3(pos.x, pos.y + 0.17f, pos.z), new Vector3(0.10f, 0.02f, 0.10f), 0f, new Color(0.45f, 0.27f, 0.18f), 0.1f);
    }

    static void Fountain(MeshBuilder mb, Vector3 pos, Color stone)
    {
        mb.AddPrism8(F_STONE, pos, 0.09f, 0.03f, stone);
        mb.AddPrism8(F_STONE, new Vector3(pos.x, pos.y + 0.03f, pos.z), 0.02f, 0.06f, Shade(stone, 0.9f));
        mb.AddDome(F_BANNER, new Vector3(pos.x, pos.y + 0.09f, pos.z), 0.035f, 0.03f, new Color(0.4f, 0.6f, 0.85f));
    }

    /// <summary>
    /// A SMALL handful of trees (2–3, NEVER per sub-hex) on the PERIMETER / street
    /// gaps only — never the centre (slot 0), so the landmark reads as the heart and
    /// canopies do not bury the buildings. Kept short so landmark banners poke above.
    /// </summary>
    static void ScatterTrees(MeshBuilder mb, int tier, float wallR, System.Random rng,
                             int footprint, BiomeType biome)
    {
        // On FOREST, the town is carved into the woods: keep RETAINED trees clustered on the
        // inner slots the settlement did NOT build on (footprint..6 of the fill order), so a
        // Small Town (footprint 1) is a clearing ringed by forest and a Capital V (footprint 7)
        // is fully cleared. Elsewhere, just a few ornamental trees.
        if (biome == BiomeType.Forest)
        {
            for (int i = footprint; i < Settlements.FillOrder.Length; i++)
            {
                Vector3 sc = SlotCenter(Settlements.FillOrder[i]);
                int clump = 2 + rng.Next(2);
                for (int k = 0; k < clump; k++)
                {
                    var p = sc + new Vector3((float)(rng.NextDouble() - 0.5) * SUB_R,
                                             0f, (float)(rng.NextDouble() - 0.5) * SUB_R);
                    TreeProp(mb, p, rng);
                }
            }
            return;
        }

        if (tier < 2) return;                         // tiny settlements stay clear
        int n = Mathf.Min(3, tier / 2 + 1);           // 2..3 ornamental trees
        float ringR = Mathf.Max(0.34f, wallR - 0.05f);
        float a0 = (float)(rng.NextDouble() * Mathf.PI * 2.0);
        for (int i = 0; i < n; i++)
        {
            float a = a0 + Mathf.PI * 2f * i / n + (float)(rng.NextDouble() * 0.5 - 0.25);
            float r = ringR * (0.88f + (float)rng.NextDouble() * 0.10f);
            var p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            if (new Vector2(p.x, p.z).magnitude < 0.30f) continue;   // keep centre clear
            TreeProp(mb, p, rng);
        }
    }

    static void TreeProp(MeshBuilder mb, Vector3 pos, System.Random rng)
    {
        float s      = 0.85f + (float)rng.NextDouble() * 0.4f;     // per-tree size variation
        float trunkH = 0.09f * s;
        mb.AddBox(F_WALL, new Vector3(pos.x, pos.y + trunkH * 0.5f, pos.z),
                  new Vector3(0.018f, trunkH, 0.018f), 0f, new Color(0.34f, 0.25f, 0.16f), 1f);
        // Muted, desaturated olive foliage with per-tree variation so trees never
        // out-saturate the warm roofs (which must stay the dominant accent).
        float g    = 0.34f + (float)rng.NextDouble() * 0.10f;
        var   leaf = new Color(g * 0.74f, g, g * 0.56f);
        mb.AddDome(F_BANNER, new Vector3(pos.x, pos.y + trunkH, pos.z), 0.055f * s, 0.085f * s, leaf);
    }

    // ════════════════════════════════════════════════════════════════════════════
    //  Legacy district art + shim (CreatePrimitive path; deleted later, must compile now)
    // ════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Compatibility shim. Settlement types route to the new BuildSettlement; district
    /// types keep their existing primitive art. DO NOT repoint callers from here — the
    /// HexTile/GameManager engineer owns those.
    /// </summary>
    public static void BuildMesh(BuildingType type, GameObject parent)
    {
        switch (type)
        {
            // Whole-hex settlements → new procedural settlement system.
            case BuildingType.Town:   BuildSettlement(SettleKind.Town,    1, parent, parent.GetInstanceID()); return;
            case BuildingType.City:   BuildSettlement(SettleKind.Town,    3, parent, parent.GetInstanceID()); return;
            // A Castle is a fortress → Keep tree (matches spec §6 "Castle→BuildSettlement(Keep,4)").
            case BuildingType.Castle: BuildSettlement(SettleKind.Keep,    4, parent, parent.GetInstanceID()); return;
        }

        // District buildings: grounding shadow disc + legacy primitive art.
        Prim(parent, PrimitiveType.Cylinder, new Vector3(0f, 0.01f, 0f),
             new Vector3(0.7f, 0.01f, 0.7f), new Color(0f, 0f, 0f, 0.22f));

        switch (type)
        {
            case BuildingType.Mine:       BuildMine(parent);       break;
            case BuildingType.Farm:       BuildFarm(parent);       break;
            case BuildingType.Lumberyard: BuildLumberyard(parent); break;
            case BuildingType.Fort:       BuildFort(parent);       break;
            case BuildingType.Tower:      BuildTower(parent);      break;
            case BuildingType.MageTower:  BuildMageTower(parent);  break;
            case BuildingType.Village:    BuildVillage(parent);    break;
        }
    }

    // HexCorners / Merlons preserved unchanged (still part of the public-ish helper surface).
    static Vector3[] HexCorners(float r)
    {
        var c = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Deg2Rad * (90f - 60f * i);
            c[i] = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
        }
        return c;
    }

    static void Merlons(GameObject p, Vector3 top, float r, float size, Color col)
    {
        foreach (var o in new[] { new Vector3(r,0,r), new Vector3(-r,0,r),
                                  new Vector3(r,0,-r), new Vector3(-r,0,-r) })
            Prim(p, PrimitiveType.Cube, top + o, new Vector3(size, size * 1.4f, size), col);
    }

    static void WallBetween(GameObject parent, Vector3 a, Vector3 b, float h, float thick, Color col)
    {
        Vector3 mid = (a + b) * 0.5f; mid.y = h * 0.5f;
        Vector3 d   = b - a;
        float   len = new Vector3(d.x, 0f, d.z).magnitude + thick;
        float   yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition    = mid;
        go.transform.localEulerAngles = new Vector3(0f, yaw, 0f);
        go.transform.localScale       = new Vector3(thick, h, len);
        Object.Destroy(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = Mat(col);
    }

    static void BuildMine(GameObject p)
    {
        var earth = new Color(0.34f, 0.26f, 0.18f);
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.06f, 0f), new Vector3(0.6f, 0.12f, 0.6f), earth);
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.21f, 0.12f), new Vector3(0.34f, 0.30f, 0.30f),
             new Color(0.30f, 0.18f, 0.18f));
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.18f, 0.27f), new Vector3(0.18f, 0.22f, 0.04f),
             new Color(0.05f, 0.05f, 0.05f));
        Prim(p, PrimitiveType.Cube, new Vector3(-0.14f, 0.20f, 0.27f), new Vector3(0.05f, 0.28f, 0.05f),
             new Color(0.42f, 0.30f, 0.16f));
        Prim(p, PrimitiveType.Cube, new Vector3(0.14f, 0.20f, 0.27f), new Vector3(0.05f, 0.28f, 0.05f),
             new Color(0.42f, 0.30f, 0.16f));
        Prim(p, PrimitiveType.Sphere, new Vector3(-0.22f, 0.10f, -0.18f), new Vector3(0.20f, 0.14f, 0.20f),
             new Color(0.55f, 0.55f, 0.58f));
    }

    static void BuildFarm(GameObject p)
    {
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), new Vector3(0.72f, 0.06f, 0.72f),
             new Color(0.46f, 0.34f, 0.20f));
        for (int i = 0; i < 4; i++)
            Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.10f, -0.24f + i * 0.16f),
                 new Vector3(0.56f, 0.10f, 0.06f), new Color(0.86f, 0.72f, 0.20f));
        Prim(p, PrimitiveType.Cube, new Vector3(0.20f, 0.18f, 0.20f), new Vector3(0.26f, 0.22f, 0.28f),
             new Color(0.62f, 0.22f, 0.18f));
        Prim(p, PrimitiveType.Cube, new Vector3(0.20f, 0.32f, 0.20f), new Vector3(0.30f, 0.08f, 0.32f),
             new Color(0.40f, 0.30f, 0.22f));
    }

    static void BuildLumberyard(GameObject p)
    {
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.05f, 0f), new Vector3(0.62f, 0.08f, 0.62f),
             new Color(0.42f, 0.32f, 0.20f));
        var log = new Color(0.48f, 0.32f, 0.17f);
        PrimRot(p, PrimitiveType.Cylinder, new Vector3(-0.06f, 0.16f, -0.10f),
                new Vector3(0.12f, 0.30f, 0.12f), new Vector3(0f, 0f, 90f), log);
        PrimRot(p, PrimitiveType.Cylinder, new Vector3(-0.06f, 0.16f, 0.10f),
                new Vector3(0.12f, 0.30f, 0.12f), new Vector3(0f, 0f, 90f), log);
        PrimRot(p, PrimitiveType.Cylinder, new Vector3(-0.06f, 0.28f, 0f),
                new Vector3(0.12f, 0.30f, 0.12f), new Vector3(0f, 0f, 90f),
                new Color(0.55f, 0.38f, 0.20f));
        Prim(p, PrimitiveType.Cube, new Vector3(0.22f, 0.38f, 0f), new Vector3(0.30f, 0.04f, 0.40f),
             new Color(0.32f, 0.24f, 0.15f));
        Prim(p, PrimitiveType.Cube, new Vector3(0.30f, 0.20f, -0.16f), new Vector3(0.04f, 0.34f, 0.04f),
             new Color(0.36f, 0.27f, 0.16f));
        Prim(p, PrimitiveType.Cube, new Vector3(0.30f, 0.20f, 0.16f), new Vector3(0.04f, 0.34f, 0.04f),
             new Color(0.36f, 0.27f, 0.16f));
    }

    static void BuildFort(GameObject p)
    {
        var stone = new Color(0.55f, 0.55f, 0.58f);
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.22f, 0f), new Vector3(0.46f, 0.44f, 0.46f), stone);
        float h = 0.20f;
        foreach (var c in new[] { new Vector3(h, 0.48f, h), new Vector3(-h, 0.48f, h),
                                  new Vector3(h, 0.48f, -h), new Vector3(-h, 0.48f, -h) })
            Prim(p, PrimitiveType.Cube, c, new Vector3(0.11f, 0.13f, 0.11f),
                 new Color(0.48f, 0.48f, 0.50f));
        Prim(p, PrimitiveType.Cylinder, new Vector3(0f, 0.62f, 0f), new Vector3(0.03f, 0.18f, 0.03f),
             new Color(0.35f, 0.28f, 0.18f));
        Prim(p, PrimitiveType.Cube, new Vector3(0.08f, 0.74f, 0f), new Vector3(0.14f, 0.10f, 0.02f),
             new Color(0.20f, 0.40f, 0.82f));
    }

    static void BuildTower(GameObject p)
    {
        var stone = new Color(0.58f, 0.56f, 0.50f);
        Prim(p, PrimitiveType.Cylinder, new Vector3(0f, 0.30f, 0f), new Vector3(0.22f, 0.45f, 0.22f), stone);
        Prim(p, PrimitiveType.Cylinder, new Vector3(0f, 0.58f, 0f), new Vector3(0.30f, 0.06f, 0.30f),
             new Color(0.50f, 0.48f, 0.44f));
        Prim(p, PrimitiveType.Sphere, new Vector3(0f, 0.70f, 0f), new Vector3(0.26f, 0.22f, 0.26f),
             new Color(0.55f, 0.20f, 0.18f));
        Prim(p, PrimitiveType.Sphere, new Vector3(0f, 0.84f, 0f), new Vector3(0.07f, 0.07f, 0.07f),
             new Color(0.90f, 0.85f, 0.25f));
    }

    static void BuildMageTower(GameObject p)
    {
        Prim(p, PrimitiveType.Cylinder, new Vector3(0f, 0.32f, 0f), new Vector3(0.18f, 0.50f, 0.18f),
             new Color(0.36f, 0.28f, 0.52f));
        Prim(p, PrimitiveType.Sphere, new Vector3(0f, 0.66f, 0f), new Vector3(0.28f, 0.26f, 0.28f),
             new Color(0.30f, 0.22f, 0.48f));
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.92f, 0f), new Vector3(0.10f, 0.20f, 0.10f),
             new Color(0.72f, 0.56f, 1.0f));
    }

    static void BuildVillage(GameObject p)
    {
        Prim(p, PrimitiveType.Cube, new Vector3(0f, 0.03f, 0f), new Vector3(0.72f, 0.05f, 0.72f),
             new Color(0.50f, 0.46f, 0.36f));
        var wall = new Color(0.78f, 0.66f, 0.48f);
        var roof = new Color(0.55f, 0.30f, 0.20f);
        foreach (var o in new[] { new Vector3(-0.18f, 0f, -0.14f), new Vector3(0.16f, 0f, -0.06f),
                                  new Vector3(-0.02f, 0f, 0.20f) })
        {
            Prim(p, PrimitiveType.Cube, o + new Vector3(0f, 0.13f, 0f), new Vector3(0.20f, 0.18f, 0.20f), wall);
            Prim(p, PrimitiveType.Cube, o + new Vector3(0f, 0.26f, 0f), new Vector3(0.24f, 0.08f, 0.24f), roof);
        }
        Prim(p, PrimitiveType.Cylinder, new Vector3(0.26f, 0.12f, 0.22f), new Vector3(0.05f, 0.12f, 0.05f),
             new Color(0.40f, 0.28f, 0.16f));
        Prim(p, PrimitiveType.Sphere, new Vector3(0.26f, 0.26f, 0.22f), new Vector3(0.18f, 0.18f, 0.18f),
             new Color(0.16f, 0.50f, 0.20f));
    }

    static void Prim(GameObject parent, PrimitiveType t, Vector3 pos, Vector3 scale, Color col)
        => PrimRot(parent, t, pos, scale, Vector3.zero, col);

    static void PrimRot(GameObject parent, PrimitiveType t, Vector3 pos, Vector3 scale, Vector3 euler, Color col)
    {
        var go = GameObject.CreatePrimitive(t);
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition    = pos;
        go.transform.localEulerAngles = euler;
        go.transform.localScale       = scale;
        Object.Destroy(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = Mat(col);
    }

    static Material Mat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c;
        return m;
    }

    // ── Procedural icons (preserved unchanged) ────────────────────────────────────

    static readonly Color BgEconomy    = new Color(0.20f, 0.34f, 0.18f);
    static readonly Color BgMilitary   = new Color(0.30f, 0.20f, 0.18f);
    static readonly Color BgSpecial    = new Color(0.26f, 0.20f, 0.40f);
    static readonly Color BgSettlement = new Color(0.34f, 0.28f, 0.14f);

    static Sprite MakeIconSprite(BuildingType type)
    {
        const int S = 48;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        var def = BuildingDefs.Get(type);
        Color bg = def == null ? Color.gray
                 : def.Category == BuildingCategory.Economy    ? BgEconomy
                 : def.Category == BuildingCategory.Military   ? BgMilitary
                 : def.Category == BuildingCategory.Settlement ? BgSettlement
                                                                : BgSpecial;
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                bool corner = (x < 4 || x >= S - 4) && (y < 4 || y >= S - 4);
                tex.SetPixel(x, y, corner ? new Color(0, 0, 0, 0) : bg);
            }

        switch (type)
        {
            case BuildingType.Mine:       DrawMineIcon(tex, S);       break;
            case BuildingType.Farm:       DrawFarmIcon(tex, S);       break;
            case BuildingType.Lumberyard: DrawLumberIcon(tex, S);     break;
            case BuildingType.Fort:       DrawFortIcon(tex, S);       break;
            case BuildingType.Tower:      DrawTowerIcon(tex, S);      break;
            case BuildingType.MageTower:  DrawMageIcon(tex, S);       break;
            case BuildingType.Village:    DrawVillageIcon(tex, S);    break;
            case BuildingType.Town:       DrawVillageIcon(tex, S);    break;
            case BuildingType.City:       DrawCityIcon(tex, S);       break;
            case BuildingType.Castle:     DrawFortIcon(tex, S);       break;
        }

        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
    }

    static void FillRect(Texture2D t, int x0, int y0, int w, int h, Color c)
    {
        for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
                if (x >= 0 && x < t.width && y >= 0 && y < t.height) t.SetPixel(x, y, c);
    }

    static void Tri(Texture2D t, int cx, int baseY, int halfW, int height, Color c)
    {
        for (int dy = 0; dy < height; dy++)
        {
            int hw = Mathf.RoundToInt(halfW * (1f - (float)dy / height));
            FillRect(t, cx - hw, baseY + dy, hw * 2 + 1, 1, c);
        }
    }

    static void DrawMineIcon(Texture2D t, int s)
    {
        var grey = new Color(0.80f, 0.80f, 0.85f);
        FillRect(t, 12, 30, 24, 4, grey);
        FillRect(t, 22, 10, 4, 24, new Color(0.45f, 0.30f, 0.16f));
        FillRect(t, 8, 12, 8, 6, grey);
    }

    static void DrawFarmIcon(Texture2D t, int s)
    {
        var gold = new Color(0.92f, 0.78f, 0.22f);
        for (int i = 0; i < 4; i++) FillRect(t, 11 + i * 7, 10, 4, 28, gold);
    }

    static void DrawLumberIcon(Texture2D t, int s)
    {
        var wood = new Color(0.56f, 0.38f, 0.20f);
        FillRect(t, 10, 20, 28, 8, wood);
        FillRect(t, 10, 11, 28, 7, new Color(0.46f, 0.30f, 0.16f));
        FillRect(t, 28, 6, 4, 34, new Color(0.80f, 0.80f, 0.85f));
    }

    static void DrawFortIcon(Texture2D t, int s)
    {
        var stone = new Color(0.78f, 0.78f, 0.82f);
        FillRect(t, 12, 10, 24, 22, stone);
        for (int i = 0; i < 3; i++) FillRect(t, 12 + i * 9, 32, 6, 6, stone);
    }

    static void DrawTowerIcon(Texture2D t, int s)
    {
        var stone = new Color(0.78f, 0.78f, 0.82f);
        FillRect(t, 19, 8, 10, 28, stone);
        Tri(t, 24, 36, 9, 8, new Color(0.70f, 0.24f, 0.20f));
    }

    static void DrawMageIcon(Texture2D t, int s)
    {
        var crystal = new Color(0.78f, 0.62f, 1.0f);
        Tri(t, 24, 24, 11, 14, crystal);
        for (int dy = 0; dy < 12; dy++)
        {
            int hw = Mathf.RoundToInt(11 * (1f - (float)dy / 12));
            FillRect(t, 24 - hw, 24 - dy, hw * 2 + 1, 1, crystal);
        }
    }

    static void DrawVillageIcon(Texture2D t, int s)
    {
        var wall = new Color(0.86f, 0.74f, 0.54f);
        var roof = new Color(0.66f, 0.36f, 0.24f);
        int[] xs = { 9, 27 };
        foreach (int x in xs)
        {
            FillRect(t, x, 12, 12, 12, wall);
            Tri(t, x + 6, 24, 9, 9, roof);
        }
    }

    static void DrawCityIcon(Texture2D t, int s)
    {
        var stone = new Color(0.80f, 0.78f, 0.74f);
        FillRect(t, 10, 10, 8, 22, stone);
        FillRect(t, 20, 10, 8, 28, stone);
        FillRect(t, 30, 10, 8, 18, stone);
    }
}
