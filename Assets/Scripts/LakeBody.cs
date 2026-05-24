using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// A unified lake body formed by all connected Lake-type hex tiles.
///
/// Visually: seamless blue water surface (no internal hex grout lines).
/// Selection: clicking any member tile selects the whole lake and shows a
///            yellow outline around the full lake perimeter.
/// </summary>
public class LakeBody : MonoBehaviour
{
    // ── Public state ──────────────────────────────────────────────────────────
    public int           Index   { get; private set; }
    public List<HexTile> Members { get; private set; }
    public Vector3[]     Outline { get; private set; }

    // ── Private ───────────────────────────────────────────────────────────────
    private LineRenderer _borderLine;
    private LineRenderer _selLine;

    // ── Initialisation ────────────────────────────────────────────────────────

    public void Init(int index, List<HexTile> members)
    {
        Index   = index;
        Members = members;

        foreach (var m in members)
            m.SetLakeBodyStyle();

        Outline = ComputeOutline(members);
        if (Outline != null && Outline.Length >= 3)
            BuildBorderLine(Outline);
    }

    // ── Selection ─────────────────────────────────────────────────────────────

    public void SetSelected(bool on)
    {
        if (on)
        {
            if (_selLine == null) BuildSelectionLine();
            _selLine?.gameObject.SetActive(true);
            if (_borderLine != null) _borderLine.widthMultiplier = 0.12f;
        }
        else
        {
            _selLine?.gameObject.SetActive(false);
            if (_borderLine != null) _borderLine.widthMultiplier = 0.18f;
        }
    }

    public HexTile GetRepresentativeTile()
    {
        if (Members == null || Members.Count == 0) return null;
        var c = Vector3.zero;
        foreach (var m in Members) c += m.transform.position;
        c /= Members.Count;
        HexTile best = null; float bestD = float.MaxValue;
        foreach (var m in Members)
        {
            float d = (m.transform.position - c).sqrMagnitude;
            if (d < bestD) { bestD = d; best = m; }
        }
        return best;
    }

    // ── Visual builders ───────────────────────────────────────────────────────

    void BuildBorderLine(Vector3[] outline)
    {
        if (_borderLine != null) Destroy(_borderLine.gameObject);
        var go = new GameObject("LakeBorder");
        go.transform.SetParent(transform, false);
        _borderLine = go.AddComponent<LineRenderer>();
        _borderLine.useWorldSpace   = true;
        _borderLine.loop            = true;
        _borderLine.widthMultiplier = 0.18f;
        _borderLine.sortingOrder    = 3;
        _borderLine.sharedMaterial  = MakeMat(new Color(0.06f, 0.18f, 0.48f));

        _borderLine.positionCount = outline.Length;
        for (int i = 0; i < outline.Length; i++)
            _borderLine.SetPosition(i, new Vector3(outline[i].x, 0.10f, outline[i].z));
    }

    void BuildSelectionLine()
    {
        if (Outline == null) return;
        var go = new GameObject("LakeSelLine");
        go.transform.SetParent(transform, false);
        _selLine = go.AddComponent<LineRenderer>();
        _selLine.useWorldSpace   = true;
        _selLine.loop            = true;
        _selLine.widthMultiplier = 0.22f;
        _selLine.sortingOrder    = 6;
        var mat = MakeMat(new Color(1f, 0.88f, 0f));
        mat.renderQueue = 3100;
        _selLine.sharedMaterial = mat;

        _selLine.positionCount = Outline.Length;
        for (int i = 0; i < Outline.Length; i++)
            _selLine.SetPosition(i, new Vector3(Outline[i].x, 0.14f, Outline[i].z));
    }

    // ── Outline computation ───────────────────────────────────────────────────

    /// <summary>
    /// Reuses the same neighbour-membership approach as TerritoryGroup.ComputeOutline.
    /// For each tile edge, if no group-member neighbour has the reverse edge it is outer.
    /// Outer edges are chained into a single closed polygon loop.
    /// </summary>
    public static Vector3[] ComputeOutline(List<HexTile> tiles)
    {
        const float MATCH_SQ = 0.01f;
        var memberSet  = new HashSet<HexTile>(tiles);
        var outerEdges = new List<(Vector3 a, Vector3 b)>();

        foreach (var tile in tiles)
        {
            int N = tile.WorldPoly.Length;
            for (int i = 0; i < N; i++)
            {
                var A = tile.WorldPoly[i];
                var B = tile.WorldPoly[(i + 1) % N];

                bool interior = false;
                foreach (var nb in tile.Neighbors)
                {
                    if (!memberSet.Contains(nb)) continue;
                    int M = nb.WorldPoly.Length;
                    for (int j = 0; j < M; j++)
                    {
                        var nA = nb.WorldPoly[j];
                        var nB = nb.WorldPoly[(j + 1) % M];
                        if ((nA - B).sqrMagnitude < MATCH_SQ &&
                            (nB - A).sqrMagnitude < MATCH_SQ)
                        { interior = true; break; }
                    }
                    if (interior) break;
                }
                if (!interior) outerEdges.Add((A, B));
            }
        }

        return ChainEdges(outerEdges);
    }

    static Vector3[] ChainEdges(List<(Vector3 a, Vector3 b)> edges)
    {
        if (edges.Count < 3) return null;
        const float MATCH_SQ = 0.01f;

        var  used = new bool[edges.Count];
        var  loop = new List<Vector3> { edges[0].a };
        used[0]   = true;
        var  cur  = edges[0].b;

        for (int step = 0; step < edges.Count; step++)
        {
            bool found = false;
            for (int i = 0; i < edges.Count; i++)
            {
                if (used[i]) continue;
                if ((edges[i].a - cur).sqrMagnitude < MATCH_SQ)
                {
                    loop.Add(cur);
                    cur    = edges[i].b;
                    used[i] = true;
                    found  = true;
                    break;
                }
            }
            if (!found) break;
        }

        return loop.Count >= 3 ? loop.ToArray() : null;
    }

    // ── Utility ───────────────────────────────────────────────────────────────

    static Material MakeMat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c; return m;
    }
}
