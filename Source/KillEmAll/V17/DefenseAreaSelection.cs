using System.Collections.Generic;
using RimWorld;
using Verse;

namespace KillEmAll;

public sealed partial class AutoDraftMap
{
    private const int MaxCachedApproaches = 4;
    private Area_Allowed defenseArea;
    private readonly List<CachedApproach> cachedApproaches = new();
    private Area cachedApproachArea;
    private int cachedApproachAreaCellCount;
    internal int RouteRevision { get; private set; }
    internal int DoorRevision { get; private set; }

    internal readonly record struct CachedApproach(IntVec3 ThreatCell, IntVec3 Point, int Tick);

    internal Area_Allowed DefenseArea =>
        defenseArea != null && map.areaManager.AllAreas.Contains(defenseArea) ? defenseArea : null;

    internal Area DefensePostArea =>
        DefenseArea is { TrueCount: > 0 } selected ? selected : map.areaManager.Home;

    internal void ToggleDefenseArea(Area_Allowed area)
    {
        defenseArea = DefenseArea == area ? null : area;
        InvalidateDefenseRoutes();
    }

    internal void InvalidateDefenseRoutes()
    {
        RouteRevision++;
        if (cachedApproaches.Count != 0)
            ClearApproachCache();
    }

    internal IReadOnlyList<CachedApproach> ApproachesFor(Area area) =>
        area == cachedApproachArea && area.TrueCount == cachedApproachAreaCellCount ? cachedApproaches : null;

    internal void CacheApproach(Area area, IntVec3 threatCell, IntVec3 point, int tick)
    {
        int cellCount = area.TrueCount;
        if (area != cachedApproachArea || cellCount != cachedApproachAreaCellCount)
        {
            cachedApproaches.Clear();
            cachedApproachArea = area;
            cachedApproachAreaCellCount = cellCount;
        }
        if (cachedApproaches.Count == MaxCachedApproaches)
            cachedApproaches.RemoveAt(0);
        cachedApproaches.Add(new CachedApproach(threatCell, point, tick));
    }

    internal void ClearApproachCache()
    {
        cachedApproachArea = null;
        cachedApproaches.Clear();
    }

    private void ExposeDefenseArea()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
            defenseArea = DefenseArea;
        Scribe_References.Look(ref defenseArea, "KEA_defenseArea");
    }
}
