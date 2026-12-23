using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll
{
    class JobGiver_KillModeFightEnemies : JobGiver_AIFightEnemies
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            var settings = pawn.playerSettings;
            var originalResponse = settings != null ? settings.hostilityResponse : HostilityResponseMode.Attack;
            if (settings != null)
                settings.hostilityResponse = HostilityResponseMode.Attack;
            try
            {
                // Keep vanilla expiry: a 30-tick override re-ran the 200-tile target search 15x as often.
                Job job = base.TryGiveJob(pawn);
                if (job != null && job.def == JobDefOf.Wait_Combat && !IsValidAssaultShootingCell(pawn, pawn.Position) &&
                    TryFindShootingPosition(pawn, out IntVec3 dest) && dest.IsValid && dest != pawn.Position)
                {
                    Job moveJob = JobMaker.MakeJob(JobDefOf.Goto, dest);
                    moveJob.expiryInterval = job.expiryInterval;
                    moveJob.checkOverrideOnExpire = true;
                    return moveJob;
                }
                return job;
            }
            finally
            {
                if (settings != null)
                    settings.hostilityResponse = originalResponse;
            }
        }

        internal static bool IsValidAssaultShootingCell(Pawn pawn, IntVec3 cell)
        {
#if NET10_0_OR_GREATER
            return JobGiver_DefendArea.AvailablePost(pawn, cell);
#else
            Map map = pawn.Map;
            if (!cell.StandableBy(map, pawn) || !map.pawnDestinationReservationManager.CanReserve(cell, pawn, false))
                return false;
            var things = cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Pawn other && other != pawn && !other.Downed && !other.Dead &&
                    (other.HostileTo(pawn) ||
                     (other.pather?.MovingNow != true && (other.Drafted || other.BodySize >= 0.5f))))
                    return false;
            }
            return true;
#endif
        }

        protected override bool TryFindShootingPosition(Pawn pawn, out IntVec3 dest, Verb verbToUse = null)
        {
            Thing enemyTarget = pawn.mindState?.enemyTarget;
            if (enemyTarget == null)
            {
                dest = IntVec3.Invalid;
                return false;
            }
            bool allowManualCastWeapons = !pawn.IsColonist && !pawn.IsColonySubhuman;
            Verb verb = verbToUse ?? pawn.TryGetAttackVerb(enemyTarget, allowManualCastWeapons, allowTurrets);
            if (verb == null)
            {
                dest = IntVec3.Invalid;
                return false;
            }

            CastPositionRequest req = default(CastPositionRequest);
            req.caster = pawn;
            req.target = enemyTarget;
            req.verb = verb;
            req.maxRangeFromTarget = verb.EffectiveRange;
            req.wantCoverFromTarget = req.maxRangeFromTarget > 5f;
#if NET10_0_OR_GREATER
            var hazards = pawn.Map.GetComponent<AutoDraftMap>();
            bool? vulnerable = null;
            // CastPositionFinder checks the destination reservation before selecting a cell.
            req.validator = cell => JobGiver_DefendArea.AvailablePost(pawn, cell, hazards, ref vulnerable, checkReservation: false);
#else
            req.validator = cell => IsValidAssaultShootingCell(pawn, cell);
#endif
            return CastPositionFinder.TryFindCastPosition(req, out dest);
        }
        protected override bool ExtraTargetValidator(Pawn pawn, Thing target)
        {
            if (target is Pawn targetPawn)
            {
                if (targetPawn.NonHumanlikeOrWildMan() && !targetPawn.IsAttacking())
                {
                    return false;
                }
            }

            var baseResult = base.ExtraTargetValidator(pawn, target);
            return baseResult;
        }
    }
}
