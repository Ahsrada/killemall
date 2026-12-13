using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

public sealed class JobDriver_EvadeHazard : JobDriver
{
    private IntVec3 Destination => job.targetA.Cell;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (!Destination.InBounds(Map) || !JobGiver_DefendArea.AvailablePost(pawn, Destination))
            return false;
        Map.pawnDestinationReservationManager.Reserve(pawn, job, Destination);
        return true;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        AddEndCondition(CheckEscape);
        AddFinishAction(_ => pawn.pather.StopDead());
        yield return Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);
    }

    private JobCondition CheckEscape()
    {
        if (!Base.Settings.EvadeHazards || KillMode.CurrentOrder(pawn) == CombatOrder.Off || !Destination.InBounds(Map))
            return JobCondition.Succeeded;

        if ((pawn.IsHashIntervalTick(10) || pawn.Position.DistanceToSquared(Destination) <= 2) &&
            !JobGiver_DefendArea.AvailablePost(pawn, Destination))
            return JobCondition.Succeeded;
        return JobCondition.Ongoing;
    }
}
