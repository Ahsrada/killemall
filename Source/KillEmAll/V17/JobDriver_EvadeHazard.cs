using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

public sealed class JobDriver_EvadeHazard : JobDriver
{
    private AutoDraftMap hazards;
    private AutoDraftMap Hazards => hazards ??= Map.GetComponent<AutoDraftMap>();
    private IntVec3 Destination => job.targetA.Cell;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (!Destination.InBounds(Map) || !JobGiver_DefendArea.AvailablePost(pawn, Destination, Hazards))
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
            !JobGiver_DefendArea.AvailablePost(pawn, Destination, Hazards))
            return JobCondition.Succeeded;
        return JobCondition.Ongoing;
    }
}
