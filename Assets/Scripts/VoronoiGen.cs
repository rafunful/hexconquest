using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Procedural Voronoi map generator.
///
/// Pipeline:
///   1. Place seed points randomly, clamp to interior margin.
///   2. Lloyd relaxation (4 passes) for organic, even distribution.
///   3. Add a ring of frame sites outside the bounds so all real cells are bounded.
///   4. Bowyer-Watson incremental Delaunay triangulation on all sites.
///   5. For each real site: collect circumcenters of incident triangles,
///      sort by angle → Voronoi polygon, clip to bounds.
///   6. Delaunay edges define neighbor relationships.
///
/// All coordinates are in 2-D (XZ world plane).
/// </summary>
public static class VoronoiGen
{
    // ── Public data ───────────────────────────────────────────────────────────────

    public struct Cell
    {
        public Vector2      site;       // seed / center (world XZ)
        public List<Vector2> polygon;   // ordered polygon vertices (world XZ)
        public List<int>    neighbors;  // indices into the cells array
    }

    // ── Entry point ───────────────────────────────────────────────────────────────

    public static Cell[] Generate(int count, float width, float height, int seed = 0)
    {
        var rng = new System.Random(seed);

        // 1. Initial seeds — small margin so boundary cells don't dominate
        float margin = Mathf.Max(width, height) * 0.04f;
        var sites = new Vector2[count];
        for (int i = 0; i < count; i++)
            sites[i] = new Vector2(
                margin + (float)(rng.NextDouble() * (width  - 2 * margin)),
                margin + (float)(rng.NextDouble() * (height - 2 * margin)));

        // 2. Lloyd relaxation — more passes + higher resolution for even spread
        for (int pass = 0; pass < 6; pass++)
            sites = LloydRelax(sites, width, height, margin, 200);

        // 3. Append frame sites that bound every boundary cell
        var allSites = AddFrame(sites, width, height);

        // 4. Delaunay
        var tris = BowyerWatson(allSites);

        // 5. Build Voronoi cells for real sites only
        return BuildCells(allSites, tris, count, width, height);
    }

    // ── Lloyd relaxation ──────────────────────────────────────────────────────────

    static Vector2[] LloydRelax(Vector2[] sites, float w, float h,
                                 float margin, int resolution)
    {
        int N   = sites.Length;
        var sum = new Vector2[N];
        var cnt = new int[N];

        float dx = w / resolution;
        float dy = h / resolution;

        for (int xi = 0; xi < resolution; xi++)
        for (int yi = 0; yi < resolution; yi++)
        {
            var p     = new Vector2((xi + 0.5f) * dx, (yi + 0.5f) * dy);
            int best  = 0;
            float min = float.MaxValue;
            for (int i = 0; i < N; i++)
            {
                float d = (p - sites[i]).sqrMagnitude;
                if (d < min) { min = d; best = i; }
            }
            sum[best] += p;
            cnt[best]++;
        }

        var result = new Vector2[N];
        for (int i = 0; i < N; i++)
        {
            result[i] = cnt[i] > 0 ? sum[i] / cnt[i] : sites[i];
            result[i] = new Vector2(
                Mathf.Clamp(result[i].x, margin, w - margin),
                Mathf.Clamp(result[i].y, margin, h - margin));
        }
        return result;
    }

    // ── Frame sites ───────────────────────────────────────────────────────────────

    static Vector2[] AddFrame(Vector2[] real, float w, float h)
    {
        var list = new List<Vector2>(real);
        // Tighter pad → frame sites closer → boundary cells stay small
        float pad   = Mathf.Max(w, h) * 0.10f;
        int   steps = 14;  // more frame sites → better boundary coverage
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            float x0 = -pad, x1 = w + pad;
            float y0 = -pad, y1 = h + pad;
            list.Add(new Vector2(x0, y0 + t * (y1 - y0)));  // left
            list.Add(new Vector2(x1, y0 + t * (y1 - y0)));  // right
            list.Add(new Vector2(x0 + t * (x1 - x0), y0));  // bottom
            list.Add(new Vector2(x0 + t * (x1 - x0), y1));  // top
        }
        return list.ToArray();
    }

    // ── Delaunay (Bowyer-Watson) ───────────────────────────────────────────────────

    struct Tri
    {
        public int     a, b, c;
        public Vector2 cc;    // circumcenter
        public float   r2;    // circumradius²
    }

    static List<Tri> BowyerWatson(Vector2[] pts)
    {
        int N = pts.Length;

        // Super-triangle: large enough to contain every point
        float maxCoord = 0f;
        foreach (var p in pts) maxCoord = Mathf.Max(maxCoord, Mathf.Max(p.x, p.y));
        float M = maxCoord * 10f + 10f;

        var all = new Vector2[N + 3];
        Array.Copy(pts, all, N);
        all[N]     = new Vector2(-M,       -M);
        all[N + 1] = new Vector2( M * 2f,  -M);
        all[N + 2] = new Vector2( 0f,       M * 2f);

        var tris = new List<Tri> { MakeTri(N, N + 1, N + 2, all) };

        var bad    = new List<Tri>();
        var bndry  = new List<(int u, int v)>();

        for (int i = 0; i < N; i++)
        {
            var pt = all[i];

            // Collect triangles whose circumcircle contains pt
            bad.Clear();
            foreach (var t in tris)
            {
                var d = pt - t.cc;
                if (d.sqrMagnitude < t.r2 + 1e-5f) bad.Add(t);
            }

            // Find boundary: edges not shared by two bad triangles
            bndry.Clear();
            foreach (var bt in bad)
            {
                var edges = new (int, int)[] { (bt.a, bt.b), (bt.b, bt.c), (bt.c, bt.a) };
                foreach (var e in edges)
                {
                    bool shared = false;
                    foreach (var bt2 in bad)
                    {
                        if (bt2.Equals(bt)) continue;
                        if (SharesEdge(bt2, e.Item1, e.Item2)) { shared = true; break; }
                    }
                    if (!shared) bndry.Add(e);
                }
            }

            foreach (var t in bad) tris.Remove(t);
            foreach (var e in bndry) tris.Add(MakeTri(e.Item1, e.Item2, i, all));
        }

        // Remove triangles that share a super-triangle vertex
        tris.RemoveAll(t => t.a >= N || t.b >= N || t.c >= N);
        return tris;
    }

    static bool SharesEdge(Tri t, int u, int v) =>
        (t.a == u && t.b == v) || (t.a == v && t.b == u) ||
        (t.b == u && t.c == v) || (t.b == v && t.c == u) ||
        (t.c == u && t.a == v) || (t.c == v && t.a == u);

    static Tri MakeTri(int a, int b, int c, Vector2[] pts)
    {
        var pa = pts[a]; var pb = pts[b]; var pc = pts[c];
        float ax = pb.x - pa.x, ay = pb.y - pa.y;
        float bx = pc.x - pa.x, by = pc.y - pa.y;
        float D  = 2f * (ax * by - ay * bx);

        Vector2 cc;
        if (Mathf.Abs(D) < 1e-10f)
        {
            cc = (pa + pb + pc) / 3f;
        }
        else
        {
            float ab2 = ax * ax + ay * ay;
            float bc2 = bx * bx + by * by;
            float ux  = (by * ab2 - ay * bc2) / D;
            float uy  = (ax * bc2 - bx * ab2) / D;
            cc = new Vector2(pa.x + ux, pa.y + uy);
        }
        return new Tri { a = a, b = b, c = c, cc = cc, r2 = (cc - pa).sqrMagnitude };
    }

    // ── Voronoi cell assembly ─────────────────────────────────────────────────────

    static Cell[] BuildCells(Vector2[] sites, List<Tri> tris,
                              int count, float w, float h)
    {
        // Map: site index → incident triangles
        var siteTris = new List<int>[count];
        for (int i = 0; i < count; i++) siteTris[i] = new List<int>();
        for (int ti = 0; ti < tris.Count; ti++)
        {
            var t = tris[ti];
            if (t.a < count) siteTris[t.a].Add(ti);
            if (t.b < count) siteTris[t.b].Add(ti);
            if (t.c < count) siteTris[t.c].Add(ti);
        }

        // Neighbor sets (Delaunay edges between real sites)
        var nbSets = new HashSet<int>[count];
        for (int i = 0; i < count; i++) nbSets[i] = new HashSet<int>();
        foreach (var t in tris)
        {
            void Link(int x, int y)
            { if (x < count && y < count) { nbSets[x].Add(y); nbSets[y].Add(x); } }
            Link(t.a, t.b); Link(t.b, t.c); Link(t.c, t.a);
        }

        var cells = new Cell[count];
        for (int i = 0; i < count; i++)
        {
            var site = sites[i];

            // Collect circumcenters, remove duplicates (within tolerance)
            var raw = new List<Vector2>();
            foreach (int ti in siteTris[i])
                raw.Add(tris[ti].cc);

            // Deduplicate
            var dedup = new List<Vector2>();
            foreach (var v in raw)
            {
                bool dup = false;
                foreach (var e in dedup) if ((v - e).sqrMagnitude < 1e-4f) { dup = true; break; }
                if (!dup) dedup.Add(v);
            }

            // Sort CCW by angle around site
            dedup.Sort((p, q) =>
                Mathf.Atan2(p.y - site.y, p.x - site.x)
                    .CompareTo(Mathf.Atan2(q.y - site.y, q.x - site.x)));

            // Clip polygon to map bounds (Sutherland-Hodgman)
            dedup = ClipToRect(dedup, w, h);

            // Fallback: if too few verts, make a small hexagon
            if (dedup.Count < 3)
            {
                dedup.Clear();
                float r = 0.8f;
                for (int k = 0; k < 6; k++)
                {
                    float a = k * Mathf.PI / 3f;
                    dedup.Add(site + new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r));
                }
            }

            cells[i] = new Cell
            {
                site      = site,
                polygon   = dedup,
                neighbors = new List<int>(nbSets[i])
            };
        }
        return cells;
    }

    // ── Sutherland-Hodgman polygon clipping ───────────────────────────────────

    /// <summary>Clips a CCW polygon to the axis-aligned rectangle [0,w]×[0,h].</summary>
    static List<Vector2> ClipToRect(List<Vector2> poly, float w, float h)
    {
        poly = ClipHalfPlane(poly,  new Vector2( 1f,  0f), 0f);  // left:   x >= 0
        poly = ClipHalfPlane(poly,  new Vector2(-1f,  0f), -w);  // right:  x <= w  → -x >= -w
        poly = ClipHalfPlane(poly,  new Vector2( 0f,  1f), 0f);  // bottom: y >= 0
        poly = ClipHalfPlane(poly,  new Vector2( 0f, -1f), -h);  // top:    y <= h  → -y >= -h
        return poly;
    }

    /// <summary>Clip polygon against half-plane where n·v >= d.  Returns inside vertices.</summary>
    static List<Vector2> ClipHalfPlane(List<Vector2> poly, Vector2 n, float d)
    {
        if (poly.Count < 3) return poly;
        var result = new List<Vector2>(poly.Count + 2);
        int N = poly.Count;
        for (int i = 0; i < N; i++)
        {
            var  a  = poly[i];
            var  b  = poly[(i + 1) % N];
            float da = Vector2.Dot(a, n) - d;
            float db = Vector2.Dot(b, n) - d;
            bool aIn = da >= -1e-6f;
            bool bIn = db >= -1e-6f;

            if (aIn) result.Add(a);
            if (aIn != bIn)                                    // edge crosses boundary
            {
                float t = da / (da - db);
                result.Add(Vector2.Lerp(a, b, Mathf.Clamp01(t)));
            }
        }
        return result;
    }
}
