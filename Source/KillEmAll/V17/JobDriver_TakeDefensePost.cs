using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

[DefOf]
public static class DefenseJobDefOf
{
    public static JobDef KEA_TakeDefensePost;
    public static JobDef KEA_TakeMeleeCover;
    public static JobDef KEA_DefendHomeMelee;

    static DefenseJobDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(DefenseJobDefOf));
}

public sealed class JobDriver_TakeDefensePost : JobDriver
{
    private AutoDraftMap defense;
    private AutoDraftMap Defense => defense ??= Map.GetComponent<AutoDraftMap>();
    private IntVec3 Post => job.targetA.Cell;
    private Area MovementArea => job.def == DefenseJobDefOf.KEA_DefendHomeMelee
        ? Map.areaManager.Home
        : Defense.DefensePostArea;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (!Post.InBounds(Map) || MovementArea?[Post] != true || !JobGiver_DefendArea.AvailablePost(pawn, Post, Defense))
            return false;
        Map.pawnDestinationReservationManager.Reserve(pawn, job, Post);
        return true;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        AddEndCondition(CheckPost);
        AddFinishAction(condition =>
        {
            pawn.pather.StopDead();
            if (condition == JobCondition.Succeeded && pawn.Position == Post &&
                job.def == DefenseJobDefOf.KEA_TakeDefensePost && pawn.CurrentEffectiveVerb is { IsMeleeAttack: false })
                HoldFiringPost();
        });
        Toil destination = Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);
        yield return Toils_Jump.JumpIf(destination, () => job.targetQueueB.NullOrEmpty());
        Toil nextStep = Toils_JobTransforms.ExtractNextTargetFromQueue(TargetIndex.B, false);
        yield return nextStep;
        yield return Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);
        yield return Toils_Jump.JumpIfHaveTargetInQueue(TargetIndex.B, nextStep);
        yield return destination;
    }

    private void HoldFiringPost()
    {
        var data = Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn);
        if (data?.Order != CombatOrder.Defend)
            return;

        // A failed search at the previous position says nothing about the new firing lane.
        data.NextDefenseSearchTick = 0;
        data.NextCoverUpgradeTick = GenTicks.TicksGame + JobGiver_DefendArea.CoverHoldTicks;
    }

    private JobCondition CheckPost()
    {
        Area area = MovementArea;
        if (!KillMode.IsDefending(pawn) || !Post.InBounds(Map) || area?[Post] != true)
            return JobCondition.Succeeded;
        if ((pawn.IsHashIntervalTick(10) || pawn.Position.DistanceToSquared(Post) <= 2) &&
            !JobGiver_DefendArea.AvailablePost(pawn, Post, Defense))
            return JobCondition.Succeeded;

        bool inside = area[pawn.Position];
        Area approach = null;
        if (!inside && job.def == DefenseJobDefOf.KEA_DefendHomeMelee && !job.targetC.IsValid)
        {
            approach = Defense.DefenseArea;
            if (approach?[pawn.Position] != true)
                return JobCondition.Succeeded;
        }

        // A melee defender can cross the selected line to enter Home. Once inside, every step stays in Home.
        // Pure Deploy moves (no targetQueueB/targetB/targetC) may cross outside area to reach a disconnected component.
        bool AllowsStep(IntVec3 cell) => area[cell] || approach?[cell] == true;
        bool stayInArea = !job.targetQueueB.NullOrEmpty() || job.targetB.IsValid || job.targetC.IsValid;
        if (stayInArea && (inside || approach != null) && pawn.pather.Moving && pawn.pather.nextCell.IsValid && !AllowsStep(pawn.pather.nextCell))
            return JobCondition.Succeeded;
        if (job.targetB.IsValid && ((!inside && approach == null) || !AllowsStep(job.targetB.Cell)))
            return JobCondition.Succeeded;

        if (!job.targetQueueA.NullOrEmpty() && pawn.IsHashIntervalTick(30) &&
            JobGiver_DefendArea.StagingRouteExposed(pawn, Post, job.targetQueueA))
            return JobCondition.Succeeded;

        Thing target = job.targetC.Thing;
        if (target == null)
            return JobCondition.Ongoing;
        if (target.Map != Map || !inside)
            return JobCondition.Succeeded;
        Verb rangedVerb = job.verbToUse;
        if (rangedVerb != null && rangedVerb != pawn.CurrentEffectiveVerb)
            return JobCondition.Succeeded;
        if (rangedVerb == null && !area[target.Position])
            return JobCondition.Succeeded;
        if (!pawn.IsHashIntervalTick(15))
            return JobCondition.Ongoing;
        if (target is not IAttackTarget threat ||
            !JobGiver_DefendArea.CanTarget(pawn, threat, rangedVerb?.IsIncendiary_Ranged() == true))
            return JobCondition.Succeeded;
        if (rangedVerb != null)
        {
            if (!pawn.drafter.FireAtWill || DefenseTactics.MeleeAttacker(pawn) != null)
                return JobCondition.Succeeded;
            if (JobGiver_DefendArea.AvailablePost(pawn, pawn.Position, Defense) && rangedVerb.CanHitTarget(target) &&
                (DefenseTactics.InMeleeWithAlly(pawn, target) ||
                 CoverUtility.CalculateOverallBlockChance(pawn.Position, target.Position, Map) + 0.15f >=
                 CoverUtility.CalculateOverallBlockChance(Post, target.Position, Map)))
            {
                HoldFiringPost();
                return JobCondition.Succeeded;
            }
            if (!rangedVerb.CanHitTargetFrom(Post, target))
                return JobCondition.Succeeded;
        }
        if (rangedVerb == null)
        {
            if (JobGiver_DefendArea.AvailablePost(pawn, pawn.Position, Defense) &&
                ReachabilityImmediate.CanReachImmediate(pawn, target, PathEndMode.Touch))
                return JobCondition.Succeeded;
            if (pawn.IsHashIntervalTick(60) && pawn.Position.StandableBy(Map, pawn) &&
                !ReachabilityImmediate.CanReachImmediate(Post, target, Map, PathEndMode.Touch, pawn))
                return JobCondition.Succeeded;
        }
        return JobCondition.Ongoing;
    }
}
