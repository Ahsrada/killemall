using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll
{
    class JobGiver_GoWithinRangeOfHostile : ThinkNode_JobGiver
	{
        protected override Job TryGiveJob(Pawn pawn)
        {
            var bestDistSq = int.MaxValue;
            var bestTarget = LocalTargetInfo.Invalid;
            var map = pawn.Map;
            var position = pawn.Position;
            var potentialTargetsFor = map.attackTargetsCache.GetPotentialTargetsFor(pawn);

            foreach (var target in potentialTargetsFor)
            {
                var dest = target.Thing;
                if (dest == null || dest.Map != map)
                    continue;

                var squared = dest.Position.DistanceToSquared(position);
                if (squared >= bestDistSq)
                    continue;

                if (target.ThreatDisabled(pawn))
                    continue;
                if (!AttackTargetFinder.IsAutoTargetable(target))
                    continue;
                if (!GenHostility.IsActiveThreatToPlayer(target))
                    continue;

                if (dest is Pawn targetPawn)
                {
                    if (targetPawn.NonHumanlikeOrWildMan() && !targetPawn.IsAttacking())
                        continue;
                    if (!targetPawn.IsCombatant() &&
                        !GenSight.LineOfSightToThing(position, targetPawn, map))
                        continue;
                }

                if (!TryFindApproachTarget(pawn, dest, out var approach))
                    continue;

                bestDistSq = squared;
                bestTarget = approach;
            }

            if (!bestTarget.IsValid || bestTarget.Cell == position)
                return null;

            var job = JobMaker.MakeJob(JobDefOf.Goto, bestTarget);
            job.checkOverrideOnExpire = true;
            job.collideWithPawns = true;
            job.expiryInterval = 30;
            return job;
        }

        private static bool TryFindApproachTarget(Pawn pawn, Thing dest, out LocalTargetInfo approach)
        {
            if (dest.def == null || dest.def.passability != Traversability.Impassable)
            {
                if (pawn.CanReach((LocalTargetInfo)dest, PathEndMode.OnCell, Danger.Deadly))
                {
                    approach = dest;
                    return true;
                }

                approach = LocalTargetInfo.Invalid;
                return false;
            }

            if (!pawn.CanReach((LocalTargetInfo)dest, PathEndMode.Touch, Danger.Deadly))
            {
                approach = LocalTargetInfo.Invalid;
                return false;
            }

            var bestStandableCell = IntVec3.Invalid;
            var bestStandableDistSq = int.MaxValue;
            var bestCell = IntVec3.Invalid;
            var bestDistSq = int.MaxValue;
            var map = pawn.Map;
            var position = pawn.Position;
            foreach (var cell in GenAdj.CellsAdjacent8WayAndInside(dest))
            {
                if (!cell.InBounds(map) || !cell.Walkable(map))
                    continue;

                var distSq = cell.DistanceToSquared(position);
                if (distSq >= bestStandableDistSq && distSq >= bestDistSq)
                    continue;
                if (!pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly))
                    continue;

                if (distSq < bestStandableDistSq && JobGiver_KillModeFightEnemies.IsValidAssaultShootingCell(pawn, cell))
                {
                    bestStandableDistSq = distSq;
                    bestStandableCell = cell;
                }
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestCell = cell;
                }
            }

            if (bestStandableCell.IsValid)
            {
                approach = bestStandableCell;
                return true;
            }
            if (bestCell.IsValid)
            {
                approach = bestCell;
                return true;
            }

            approach = LocalTargetInfo.Invalid;
            return false;
        }
    }
}
