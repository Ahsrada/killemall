using System.Collections.Generic;
using System.Linq;
using KillEmAll.Storage;
using LudeonTK;
using RimWorld;
using Verse;

namespace KillEmAll;

public sealed partial class AutoDraftMap : MapComponent
{
    private HomeAlarmRange range;
    private readonly HashSet<Pawn> enrolledSpawned = new();
    private readonly Dictionary<Pawn, ExtendedPawnData> orderedSpawned = new();
    private Pawn[] enrolledSnapshot;

    public AutoDraftMap(Map map) : base(map) { }

    public static bool IsEnrolled(Pawn pawn) =>
        Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn)?.AutoDraftEnrolled == true;

    public static void SetEnrolled(Pawn pawn, bool enrolled)
    {
        var store = Base.Instance.ExtendedDataStorage;
        var data = enrolled ? store?.GetExtendedDataFor(pawn) : store?.GetExistingDataFor(pawn);
        if (data == null || data.AutoDraftEnrolled == enrolled)
            return;

        data.AutoDraftEnrolled = enrolled;
        var component = pawn.Map?.GetComponent<AutoDraftMap>();
        if (component == null)
            return;

        component.SetSpawnedEnrollment(pawn, enrolled);
        if (!enrolled)
            component.ReleaseAutoDraft(pawn);
    }

    internal static void NotifyPawnSpawned(Pawn pawn)
    {
        var data = Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn);
        if (data == null || (!data.AutoDraftEnrolled && data.Order == CombatOrder.Off))
            return;

        var component = pawn.Map?.GetComponent<AutoDraftMap>();
        if (component == null)
            return;
        if (data.AutoDraftEnrolled)
            component.SetSpawnedEnrollment(pawn, true);
        component.SetSpawnedCombatant(pawn, data);
    }

    internal void RebuildEnrolledPawns()
    {
        ClearEnrolledPawns();
        orderedSpawned.Clear();
        var store = Base.Instance.ExtendedDataStorage;
        if (store == null)
            return;

        // The pawn registry omits inactive pawns, which can recover without respawning.
        foreach (Thing thing in map.listerThings.ThingsInGroup(ThingRequestGroup.Pawn))
        {
            if (thing is not Pawn pawn || store.GetExistingDataFor(pawn) is not { } data)
                continue;

            if (data.AutoDraftEnrolled)
                enrolledSpawned.Add(pawn);
            SetSpawnedCombatant(pawn, data);
        }
    }

    internal IReadOnlyCollection<Pawn> ActiveCombatants => orderedSpawned.Keys;

    // Keep an order through temporary ineligibility so recovery needs no roster scan.
    internal void SetSpawnedCombatant(Pawn pawn, ExtendedPawnData data)
    {
        if (data is { Order: not CombatOrder.Off } && pawn.Spawned && pawn.Map == map)
            orderedSpawned[pawn] = data;
        else
            orderedSpawned.Remove(pawn);
    }

    private void SetSpawnedEnrollment(Pawn pawn, bool enrolled)
    {
        bool changed = enrolled ? enrolledSpawned.Add(pawn) : enrolledSpawned.Remove(pawn);
        if (changed)
            enrolledSnapshot = null;
    }

    private void ClearEnrolledPawns()
    {
        enrolledSpawned.Clear();
        enrolledSnapshot = null;
    }

    private bool HasEnrolledColonist()
    {
        foreach (Pawn pawn in enrolledSpawned)
            if (IsSpawnedFreeColonist(pawn))
                return true;
        return false;
    }

    // Match MapPawns.FreeColonistsSpawned using each responder's current state.
    private bool IsSpawnedFreeColonist(Pawn pawn) =>
        pawn.Map == map && !pawn.Dead && pawn.mindState?.Active == true &&
        pawn.Faction != null && pawn.Faction == Faction.OfPlayer && pawn.HostFaction == null &&
        pawn.RaceProps.Humanlike && (!ModsConfig.AnomalyActive || !pawn.IsSubhuman);

    // Drafting can change enrollment through callbacks, so each pass keeps its own snapshot.
    private Pawn[] EnrolledResponders() =>
        enrolledSnapshot ??= enrolledSpawned.OrderBy(pawn => pawn.playerSettings?.joinTick ?? 0).ToArray();

    internal void NotifyHomeAreaChanged() => range?.Invalidate();

    private HomeAlarmRange CurrentRange()
    {
        range ??= new HomeAlarmRange(map.Size.x, map.Size.z);
        range.Refresh(map.areaManager.Home, Base.Settings.Radius);
        return range;
    }

    // Self-check: compares the sweep-line range against a brute-force disk around every Home cell.
    [DebugAction("Kill'em All", "Check alarm range", allowedGameStates = AllowedGameStates.PlayingOnMap)]
    private static void CheckAlarmRange()
    {
        Map map = Find.CurrentMap;
        AutoDraftMap component = map.GetComponent<AutoDraftMap>();
        HomeAlarmRange range = component.CurrentRange();
        int r = Base.Settings.Radius;
        var expected = new bool[map.cellIndices.NumGridCells];
        foreach (IntVec3 home in map.areaManager.Home.ActiveCells)
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    var cell = new IntVec3(home.x + dx, 0, home.z + dz);
                    if (dx * dx + dz * dz <= r * r && cell.InBounds(map))
                        expected[map.cellIndices.CellToIndex(cell)] = true;
                }

        int mismatches = 0;
        foreach (IntVec3 cell in map.AllCells)
            if (range.Contains(cell) != expected[map.cellIndices.CellToIndex(cell)] && mismatches++ == 0)
                Log.Error($"[Kill'em All] Alarm range mismatch at {cell} (radius {r}).");
        Log.Message($"[Kill'em All] Alarm range check: {mismatches} mismatched cells, radius {r}.");
    }

    public override void ExposeData()
    {
        base.ExposeData();
        ExposeDefenseArea();
        ExposeAlarm();
    }
}
