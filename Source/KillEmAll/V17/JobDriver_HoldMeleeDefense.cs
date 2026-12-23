using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

[DefOf]
public static class DefenseMeleeJobDefOf
{
    public static JobDef KEA_HoldMeleeDefense;

    static DefenseMeleeJobDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(DefenseMeleeJobDefOf));
}

public sealed class JobDriver_HoldMeleeDefense : JobDriver
{
    private AutoDraftMap defense;

    internal static Job MakeJob(Area area, int recheckTicks)
    {
        Job hold = JobMaker.MakeJob(DefenseMeleeJobDefOf.KEA_HoldMeleeDefense);
        hold.source = area;
        hold.canUseRangedWeapon = false;
        hold.expiryInterval = recheckTicks;
        hold.checkOverrideOnExpire = true;
        return hold;
    }

    public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

    public override bool IsContinuation(Job nextJob) => job.source == nextJob.source;

    protected override IEnumerable<Toil> MakeNewToils()
    {
        Toil hold = ToilMaker.MakeToil("HoldMeleeDefense");
        hold.defaultCompleteMode = ToilCompleteMode.Never;
        hold.initAction = () =>
        {
            Map.pawnDestinationReservationManager.Reserve(pawn, job, pawn.Position);
            pawn.pather.StopDead();
            TryAttackAdjacent();
        };
        hold.tickIntervalAction = delta =>
        {
            if (GenTicks.IsTickIntervalDelta(pawn.thingIDNumber, 4, delta))
                TryAttackAdjacent();
        };
        yield return hold;
    }

    private void TryAttackAdjacent()
    {
        if (!pawn.Drafted || !KillMode.IsDefending(pawn) ||
            pawn.Downed || pawn.stances.FullBodyBusy || !pawn.kindDef.canMeleeAttack ||
            pawn.WorkTagIsDisabled(WorkTags.Violent) || pawn.IsCarryingPawn())
            return;

        Map map = Map;
        IntVec3 position = pawn.Position;
        Area area = job.source as Area;
        bool inScopedArea = area != null &&
            (area == map.areaManager.Home || area == (defense ??= map.GetComponent<AutoDraftMap>()).DefensePostArea) &&
            area[position];
        Pawn meleeThreat = pawn.mindState?.MeleeThreatStillThreat == true ? pawn.mindState.meleeThreat : null;
        if (!inScopedArea && meleeThreat == null)
            return;

        foreach (IntVec3 offset in GenAdj.AdjacentCellsAndInside)
        {
            IntVec3 cell = position + offset;
            if (!cell.InBounds(map))
                continue;

            bool cellInArea = inScopedArea && area[cell];
            foreach (Thing thing in cell.GetThingList(map))
            {
                if (thing is not Pawn target)
                    continue;
                bool counterattack = target == meleeThreat;
                if (!counterattack && (!cellInArea || !area[target.Position]))
                    continue;
                if (!pawn.HostileTo(target) ||
                    !JobGiver_DefendArea.CanTarget(pawn, target, false) ||
                    !ReachabilityImmediate.CanReachImmediate(pawn, target, PathEndMode.Touch))
                    continue;

                Verb verb = pawn.meleeVerbs.TryGetMeleeVerb(target);
                if (verb?.CanHitTarget(target) == true && pawn.meleeVerbs.TryMeleeAttack(target, verb))
                    return;
            }
        }
    }
}
