using RimWorld;
using Verse;

namespace KillEmAll;

public sealed partial class AutoDraftMap
{
    private Area_Allowed defenseArea;
    internal Area CachedApproachArea;
    internal IntVec3 CachedApproachThreatCell;
    internal IntVec3 CachedApproachPoint;
    internal int CachedApproachTick = -1;

    internal Area_Allowed DefenseArea =>
        defenseArea != null && map.areaManager.AllAreas.Contains(defenseArea) ? defenseArea : null;

    internal Area DefensePostArea =>
        DefenseArea is { TrueCount: > 0 } selected ? selected : map.areaManager.Home;

    internal void ToggleDefenseArea(Area_Allowed area)
    {
        defenseArea = DefenseArea == area ? null : area;
        CachedApproachTick = -1;
    }

    private void ExposeDefenseArea()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
            defenseArea = DefenseArea;
        Scribe_References.Look(ref defenseArea, "KEA_defenseArea");
    }
}
