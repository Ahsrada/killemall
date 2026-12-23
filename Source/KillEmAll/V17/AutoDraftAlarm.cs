using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace KillEmAll;

public sealed partial class AutoDraftMap
{
    private const int ScanInterval = 60;
    private const int GraceTicks = 600;
    private const int Inactive = -1;
    private const int ThreatPresent = -2;

    private int alarmClearTick = Inactive;
    private HashSet<Pawn> autoDrafted = new();
    private HashSet<int> manuallyReleased = new();

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        map.events.RegionsRoomsChanged += InvalidateDefenseRoutes;
        map.events.DoorOpened += OnDoorOpened;
    }

    private void OnDoorOpened(Building_Door door) => DoorRevision++;

    public override void MapComponentTick()
    {
        int tick = Find.TickManager.TicksGame;
        TickHazards(tick);
        bool scanRange = tick % ScanInterval == map.uniqueID % ScanInterval;
        if (!scanRange && !raidAssaultCheckPending)
            return;
        raidAssaultCheckPending = false;

        var settings = Base.Settings;
        if (!settings.AutoDraftEnabled)
        {
            EndAlarm();
            return;
        }

        bool checkRaids = settings.DraftOnRaidAssault && assaultingRaids.Count != 0;
        if (alarmClearTick == Inactive)
        {
            bool potentialThreat = checkRaids ||
                (scanRange && map.attackTargetsCache.TargetsHostileToColony.Count != 0);
            if (!potentialThreat || !HasEnrolledColonist())
                return;
        }

        if (!map.IsPlayerHome)
        {
            EndAlarm();
            return;
        }

        if ((checkRaids && HasAssaultingRaid()) || (scanRange && HasThreatInRange()))
        {
            alarmClearTick = ThreatPresent;
            DraftResponders();
        }
        else if (scanRange && alarmClearTick == ThreatPresent)
        {
            alarmClearTick = tick + GraceTicks;
        }
        else if (scanRange && alarmClearTick != Inactive && tick >= alarmClearTick)
        {
            EndAlarm();
        }
    }

    public override void MapRemoved()
    {
        map.events.RegionsRoomsChanged -= InvalidateDefenseRoutes;
        map.events.DoorOpened -= OnDoorOpened;
        EndAlarm();
        ClearRaidAssaults();
        ClearHazards();
        ClearEnrolledPawns();
    }

    private bool HasThreatInRange()
    {
        HomeAlarmRange alarmRange = null;
        foreach (var target in map.attackTargetsCache.TargetsHostileToColony)
        {
            Thing thing = target.Thing;
            // Check activity first so dormant hostiles never trigger a range refresh.
            if (thing.Map == map && thing.Position.InBounds(map) &&
                GenHostility.IsActiveThreatToPlayer(target) &&
                (alarmRange ??= CurrentRange()).Contains(thing.Position))
            {
                return true;
            }
        }

        return false;
    }

    private void DraftResponders()
    {
        foreach (Pawn pawn in EnrolledResponders())
        {
            if (pawn.Drafted || manuallyReleased.Contains(pawn.thingIDNumber) ||
                !enrolledSpawned.Contains(pawn) || !IsSpawnedFreeColonist(pawn) ||
                !pawn.IsColonistPlayerControlled || pawn.Deathresting || pawn.Suspended ||
                pawn.carryTracker?.CarriedThing is Pawn ||
                !KillMode.CanUse(pawn) ||
                pawn.GetLord()?.AllowsDrafting(pawn).Accepted == false ||
                !pawn.jobs.IsCurrentJobPlayerInterruptible() ||
                pawn.Map != map)
            {
                continue;
            }

            pawn.drafter.Drafted = true;
            if (pawn.Drafted && pawn.Map == map && !manuallyReleased.Contains(pawn.thingIDNumber))
            {
                autoDrafted.Add(pawn);
                if (enrolledSpawned.Contains(pawn) && alarmClearTick != Inactive)
                    KillMode.SetOrder(pawn, Base.Settings.DefendOnAutoDraft ? CombatOrder.Defend : CombatOrder.Assault);
                else
                    ReleaseAutoDraft(pawn);
            }
        }
    }

    internal void NotifyRelease(Pawn pawn, bool manual)
    {
        autoDrafted.Remove(pawn);
        if (manual && alarmClearTick != Inactive && IsEnrolled(pawn))
            manuallyReleased.Add(pawn.thingIDNumber);
    }

    internal void NotifyPawnDespawned(Pawn pawn)
    {
        if (pawn.Map == map)
            return;

        SetSpawnedCombatant(pawn, null);
        SetSpawnedEnrollment(pawn, false);
        ReleaseAutoDraft(pawn);
    }

    private void EndAlarm()
    {
        if (alarmClearTick == Inactive)
            return;

        alarmClearTick = Inactive;
        manuallyReleased.Clear();
        foreach (Pawn pawn in autoDrafted.ToArray())
            ReleaseAutoDraft(pawn);
    }

    private void ReleaseAutoDraft(Pawn pawn)
    {
        if (!autoDrafted.Remove(pawn) || pawn == null)
            return;

        Map pawnMap = pawn.Map;
        if (pawnMap == map && pawn.Drafted && !pawn.Dead)
            pawn.drafter.Drafted = false;
        else if (pawnMap == null || pawnMap == map)
            KillMode.SetOrder(pawn, CombatOrder.Off);
    }

    private void ExposeAlarm()
    {
        Scribe_Values.Look(ref alarmClearTick, "KEA_autoDraftClearTick", Inactive);
        Scribe_Collections.Look(ref autoDrafted, "KEA_autoDraftedPawns", LookMode.Reference);
        Scribe_Collections.Look(ref manuallyReleased, "KEA_autoDraftManuallyReleased", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            autoDrafted ??= new();
            manuallyReleased ??= new();
            autoDrafted.Remove(null);
        }
    }
}
