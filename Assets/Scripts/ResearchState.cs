using System.Collections.Generic;

/// <summary>
/// R5 research layer — the LIVE progress object (one instance, owned by GameManager). Pure data, no
/// Unity runtime types. No serialization: it lives and dies with the session exactly like _armySlots,
/// so adding it carries zero migration risk (no save system exists).
/// </summary>
public class ResearchState
{
    /// <summary>One in-flight research project (remaining/total seconds for the progress bar).</summary>
    public class Active { public string Id; public float Remaining, Total; }

    /// <summary>Researched node ids.</summary>
    public readonly HashSet<string> Done = new HashSet<string>();

    /// <summary>Active projects (count ≤ ResearchSlots).</summary>
    public readonly List<Active> InProgress = new List<Active>();

    /// <summary>Concurrent research slots (1 base; the Development "Scholars' Wing" node raises to 2).</summary>
    public int ResearchSlots = 1;

    /// <summary>Σ efficiency cuts from researched Efficiency nodes (clamped where consumed).</summary>
    public float EfficiencyPct;

    /// <summary>Highest researched Roads tier (0..5). Drives the realm-wide army move bonus + road
    /// gold income (Stage 2 Development). 0 = no roads → no effect.</summary>
    public int RoadTier;

    public bool IsDone(string id)   => Done.Contains(id);
    public bool IsActive(string id) => InProgress.Exists(a => a.Id == id);
    public Active Find(string id)   => InProgress.Find(a => a.Id == id);
}
