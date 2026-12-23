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
    private const float CoverWeight = 2.5f;

    protected override Job TryGiveJob(Pawn pawn)
    {
        if (!Base.Settings.EvadeHazards)
            return null;

        return FindEscapeJob(pawn, Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn),
            pawn.Map?.GetComponent<AutoDraftMap>());
    }

    internal static Job FindEscapeJob(Pawn pawn, ExtendedPawnData data, AutoDraftMap hazardMap)
    {
        CombatOrder order = data?.Order ?? CombatOrder.Off;
        int tick = GenTicks.TicksGame;
        if (order == CombatOrder.Off || tick < data.NextHazardEvadeTick)
            return null;

        bool? vulnerable = null;
        if (hazardMap == null || !hazardMap.IsCellHazardous(pawn, pawn.Position, ref vulnerable))
            return null;

        IntVec3 escapeCell = FindEscape(pawn, hazardMap, order, vulnerable);
        if (!escapeCell.IsValid)
        {
            data.NextHazardEvadeTick = tick + FailedEvadeRetryTicks;
            return null;
        }

        Job job = JobMaker.MakeJob(HazardJobDefOf.KEA_EvadeHazard, escapeCell);
        job.locomotionUrgency = LocomotionUrgency.Sprint;
        return job;
    }

    private static IntVec3 FindEscape(Pawn pawn, AutoDraftMap hazardMap, CombatOrder order, bool? vulnerable)
    {
        Map map = pawn.Map;
        IntVec3 start = pawn.Position;
        Thing nearestThreat = null;
        bool checkedThreats = false;
        IntVec3 escapeCell = IntVec3.Invalid;
        if (order == CombatOrder.Defend && hazardMap.DefensePostArea is { TrueCount: > 0 } defendArea)
            escapeCell = FindSafeEscapeCell(defendArea, standableOnly: true, avoidFire: true);
        if (!escapeCell.IsValid)
            escapeCell = FindSafeEscapeCell(null, standableOnly: true, avoidFire: true);
        if (!escapeCell.IsValid)
            escapeCell = FindSafeEscapeCell(null, standableOnly: false, avoidFire: false);

        return escapeCell;

        IntVec3 FindSafeEscapeCell(Area area, bool standableOnly, bool avoidFire)
        {
            IntVec3 bestCell = IntVec3.Invalid;
            float bestScore = float.NegativeInfinity;

            map.floodFiller.FloodFill(start,
                cell => cell == start ||
                    ((area == null || area[cell]) && start.DistanceToSquared(cell) <= MaxEvadeRadius * MaxEvadeRadius &&
                     (!avoidFire || !FireUtility.ContainsStaticFire(cell, map)) &&
                     (standableOnly
                         ? JobGiver_DefendArea.CanTraverseStandable(pawn, map, cell)
                         : JobGiver_DefendArea.CanTraverse(pawn, map, cell))),
                cell =>
                {
                    if (cell == start)
                        return;

                    float distanceScore = -(float)Math.Sqrt(start.DistanceToSquared(cell)) * 5f;
                    float maxScore = distanceScore + (nearestThreat == null ? 0f : CoverWeight);
                    if (maxScore <= bestScore || !JobGiver_DefendArea.AvailablePost(pawn, cell, hazardMap, ref vulnerable))
                        return;

                    if (!checkedThreats)
                    {
                        nearestThreat = DefenseTactics.FindNearestThreat(pawn, false);
                        checkedThreats = true;
                    }

                    float cover = nearestThreat != null
                        ? CoverUtility.CalculateOverallBlockChance(cell, nearestThreat.Position, map)
                        : 0f;
                    float score = distanceScore + cover * CoverWeight;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCell = cell;
                    }
                }, maxCellsToProcess: MaxEvadeCells);

            return bestCell;
        }
    }
}
