using System.Collections.Generic;

/// <summary>
/// BFS shortest-path finder on the hex grid.
/// All tiles are considered walkable — no obstacle support needed.
///
/// Returns the ordered list of tiles to visit AFTER the start tile
/// (i.e. start is excluded; end is included).
/// Returns an empty list if start == end or no path exists.
/// </summary>
public static class HexPathfinder
{
    public static List<HexTile> FindPath(HexTile start, HexTile end, HexGrid grid)
    {
        if (start == end) return new List<HexTile>();

        // ── BFS ───────────────────────────────────────────────────────────────
        var visited  = new HashSet<HexTile> { start };
        var cameFrom = new Dictionary<HexTile, HexTile>();
        var queue    = new Queue<HexTile>();
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (cur == end) break;          // destination reached – stop early

            foreach (var nb in grid.GetNeighbors(cur))
            {
                if (visited.Contains(nb)) continue;
                if (!nb.IsPassable) continue;          // skip ocean / lake tiles
                visited.Add(nb);
                cameFrom[nb] = cur;
                queue.Enqueue(nb);
            }
        }

        // ── Reconstruct path (walk backwards from end to start) ───────────────
        if (!cameFrom.ContainsKey(end))
            return new List<HexTile>(); // unreachable (should never happen: all tiles walkable)

        var path = new List<HexTile>();
        for (var node = end; node != start; node = cameFrom[node])
            path.Add(node);

        path.Reverse(); // now ordered: first step → … → end
        return path;
    }
}
