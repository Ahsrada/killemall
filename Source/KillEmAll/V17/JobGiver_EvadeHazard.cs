using System;
using KillEmAll.Storage;
using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

[DefOf]
public static class HazardJobDefOf
{
    public static JobDef KEA_EvadeHazard;

    static HazardJobDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(HazardJobDefOf));
}

public sealed class JobGiver_EvadeHazard : ThinkNode_JobGiver
{
    private const int MaxEvadeRadius = 12;
    private const int MaxEvadeCells = 350;
    private const int FailedEvadeRetryTicks = 30;

    protected override Job TryGiveJob(Pawn pawn)
    {
        if (!Base.Settings.EvadeHazards)
            return null;

        ExtendedPawnData data = Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn);
        if (data == null || data.Order == CombatOrder.Off || GenTicks.TicksGame < data.NextHazardEvadeTick)
            return null;

        AutoDraftMap hazardMap = pawn.Map.GetComponent<AutoDraftMap>();
        if (hazardMap == null || !hazardMap.IsCellHazardous(pawn, pawn.Position))
            return null;

        IntVec3 escapeCell = IntVec3.Invalid;
        if (data.Order == CombatOrder.Defend && hazardMap.DefensePostArea is { TrueCount: > 0 } defendArea)
            escapeCell = FindSafeEscapeCell(pawn, cell => defendArea[cell], standableOnly: true, avoidFire: true);
        if (!escapeCell.IsValid)
            escapeCell = FindSafeEscapeCell(pawn, _ => true, standableOnly: true, avoidFire: true);
        if (!escapeCell.IsValid)
            escapeCell = FindSafeEscapeCell(pawn, _ => true, standableOnly: false, avoidFire: false);

        if (!escapeCell.IsValid)
        {
            data.NextHazardEvadeTick = GenTicks.TicksGame + FailedEvadeRetryTicks;
            return null;
        }

        Job job = JobMaker.MakeJob(HazardJobDefOf.KEA_EvadeHazard, escapeCell);
        job.locomotionUrgency = LocomotionUrgency.Sprint;
        return job;
    }

    private static IntVec3 FindSafeEscapeCell(Pawn pawn, Predicate<IntVec3> areaFilter, bool standableOnly, bool avoidFire)
    {
        Map map = pawn.Map;
        IntVec3 start = pawn.Position;
        Thing nearestThreat = DefenseTactics.FindNearestThreat(pawn, false);
        IntVec3 bestCell = IntVec3.Invalid;
        float bestScore = float.NegativeInfinity;

        map.floodFiller.FloodFill(start,
            cell => cell == start ||
                (areaFilter(cell) && start.DistanceToSquared(cell) <= MaxEvadeRadius * MaxEvadeRadius &&
                 (!avoidFire || !FireUtility.ContainsStaticFire(cell, map)) &&
                 (standableOnly
                     ? JobGiver_DefendArea.CanTraverseStandable(pawn, map, cell)
                     : JobGiver_DefendArea.CanTraverse(pawn, map, cell))),
            cell =>
            {
                if (cell == start || !JobGiver_DefendArea.AvailablePost(pawn, cell))
                    return;

                float dist = (float)Math.Sqrt(start.DistanceToSquared(cell));
                float cover = nearestThreat != null
                    ? CoverUtility.CalculateOverallBlockChance(cell, nearestThreat.Position, map)
                    : 0f;
                float score = -dist * 5f + cover * 2.5f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestCell = cell;
                }
            }, maxCellsToProcess: MaxEvadeCells);

        return bestCell;
    }
}
