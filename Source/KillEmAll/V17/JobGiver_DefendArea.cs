using System;
using System.Collections.Generic;
using KillEmAll.Storage;
using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

public sealed class JobGiver_DefendArea : ThinkNode_JobGiver
{
    private const int RepositionRadius = 8;
    private const int RecheckTicks = 120;
    private const int FailedRangedPostRetryTicks = RecheckTicks * 2;
    private const int MaxRepositionTargets = 4;

    protected override Job TryGiveJob(Pawn pawn)
    {
        var data = Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn);
        if (data?.Order != CombatOrder.Defend)
            return null;

        Area area = pawn.Map.GetComponent<AutoDraftMap>().DefensePostArea;
        if (area is not { TrueCount: > 0 })
            return HoldWithoutPost();

        Verb verb = pawn.CurrentEffectiveVerb;
        return verb == null || verb.IsMeleeAttack
            ? DefendMelee(pawn, area, data)
            : DefendRanged(pawn, area, verb, data);
    }

    private static Job DefendRanged(Pawn pawn, Area area, Verb verb, ExtendedPawnData data)
    {
        if (!area[pawn.Position])
            return Deploy(pawn, area) ?? HoldWithoutPost();
        if (!AvailablePost(pawn, pawn.Position))
        {
            if (pawn.drafter.FireAtWill)
            {
                List<Thing> escapeTargets = RangedTargetsForReposition(pawn, verb, out _, out _);
                if (escapeTargets != null)
                {
                    Job firingPost = FindBestRangedPost(pawn, area, verb, escapeTargets);
                    if (firingPost != null)
                        return firingPost;
                }
            }
            return Reposition(pawn, area) ?? Deploy(pawn, area) ?? HoldRanged();
        }
        if (!pawn.drafter.FireAtWill || GenTicks.TicksGame < data.NextDefenseSearchTick)
            return HoldRanged();

        List<Thing> targets = RangedTargetsForReposition(pawn, verb, out Thing currentHitTarget, out Thing nearestThreat);
        if (currentHitTarget != null)
        {
            if (GenTicks.TicksGame < data.NextCoverUpgradeTick)
                return HoldRanged();

            float currentCover = CoverUtility.CalculateOverallBlockChance(pawn.Position, currentHitTarget.Position, pawn.Map);
            float currentDistSq = pawn.Position.DistanceToSquared(currentHitTarget.Position);
            float safeMin = DefenseTactics.SafeRangedMinDistance(verb);
            bool tooClose = safeMin > 0f && currentDistSq < safeMin * safeMin;
            if (currentCover >= DefenseTactics.GoodCoverThreshold && !tooClose)
                return HoldRanged();

            Job upgrade = FindCoverUpgradeRangedPost(pawn, area, verb, currentHitTarget, targets, currentCover, tooClose);
            if (upgrade != null)
                return upgrade;

            data.NextCoverUpgradeTick = GenTicks.TicksGame + FailedRangedPostRetryTicks;
            return HoldRanged();
        }

        if (targets != null)
        {
            Job firingPost = FindBestRangedPost(pawn, area, verb, targets);
            if (firingPost != null)
                return firingPost;
        }

        if (nearestThreat != null)
        {
            Job stage = StageRangedTowardThreat(pawn, area, verb, nearestThreat, targets);
            if (stage != null)
                return stage;

            data.NextDefenseSearchTick = GenTicks.TicksGame + FailedRangedPostRetryTicks;
        }
        return HoldRanged();
    }

    private static Job FindCoverUpgradeRangedPost(Pawn pawn, Area area, Verb verb, Thing currentHitTarget,
        List<Thing> targets, float currentCover, bool tooClose) =>
        FindCoverUpgradeRangedPost(pawn, area, verb, currentHitTarget, targets, currentCover, tooClose, standableOnly: true) ??
        FindCoverUpgradeRangedPost(pawn, area, verb, currentHitTarget, targets, currentCover, tooClose, standableOnly: false);

    private static Job FindCoverUpgradeRangedPost(Pawn pawn, Area area, Verb verb, Thing currentHitTarget,
        List<Thing> targets, float currentCover, bool tooClose, bool standableOnly)
    {
        Map map = pawn.Map;
        IntVec3 bestPost = IntVec3.Invalid;
        Thing bestTarget = null;
        float bestScore = float.NegativeInfinity;
        float currentDist = (float)Math.Sqrt(pawn.Position.DistanceToSquared(currentHitTarget.Position));

        map.floodFiller.FloodFill(pawn.Position,
            cell => cell == pawn.Position ||
                (area[cell] && pawn.Position.DistanceToSquared(cell) <= RepositionRadius * RepositionRadius && CanPass(pawn, map, cell, standableOnly)),
            cell =>
            {
                if (cell == pawn.Position || !AvailablePost(pawn, cell))
                    return;

                Thing hit = null;
                if (verb.CanHitTargetFrom(cell, currentHitTarget))
                {
                    hit = currentHitTarget;
                }
                else if (targets != null)
                {
                    foreach (Thing candidate in targets)
                    {
                        if (!verb.CanHitTargetFrom(cell, candidate))
                            continue;
                        hit = candidate;
                        break;
                    }
                }
                if (hit == null)
                    return;

                float candidateCover = CoverUtility.CalculateOverallBlockChance(cell, hit.Position, map);
                float candidateDist = (float)Math.Sqrt(cell.DistanceToSquared(hit.Position));
                bool improvesCover = candidateCover >= currentCover + DefenseTactics.MinCoverUpgrade;
                bool improvesRange = tooClose && candidateDist >= currentDist + 3f && candidateCover >= currentCover;
                if (!improvesCover && !improvesRange)
                    return;

                float score = DefenseTactics.ScoreRangedPost(pawn, verb, cell, hit.Position,
                    canShootTarget: true, hasFiringLane: true);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPost = cell;
                    bestTarget = hit;
                }
            }, rememberParents: true);

        return bestPost.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, bestPost,
                cell => area[cell] && CanPass(pawn, map, cell, standableOnly), bestTarget, verb)
            : null;
    }

    private static Job FindBestRangedPost(Pawn pawn, Area area, Verb verb, List<Thing> targets) =>
        FindBestRangedPost(pawn, area, verb, targets, standableOnly: true) ??
        FindBestRangedPost(pawn, area, verb, targets, standableOnly: false);

    private static Job FindBestRangedPost(Pawn pawn, Area area, Verb verb, List<Thing> targets, bool standableOnly)
    {
        Map map = pawn.Map;
        IntVec3 bestPost = IntVec3.Invalid;
        Thing bestTarget = null;
        float bestScore = float.NegativeInfinity;

        map.floodFiller.FloodFill(pawn.Position,
            cell => cell == pawn.Position ||
                (area[cell] && pawn.Position.DistanceToSquared(cell) <= RepositionRadius * RepositionRadius && CanPass(pawn, map, cell, standableOnly)),
            cell =>
            {
                if (cell == pawn.Position || !AvailablePost(pawn, cell))
                    return;

                foreach (Thing candidate in targets)
                {
                    if (!verb.CanHitTargetFrom(cell, candidate))
                        continue;

                    float score = DefenseTactics.ScoreRangedPost(pawn, verb, cell, candidate.Position,
                        canShootTarget: true, hasFiringLane: true);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPost = cell;
                        bestTarget = candidate;
                    }
                    break;
                }
            }, rememberParents: true);

        return bestPost.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, bestPost,
                cell => area[cell] && CanPass(pawn, map, cell, standableOnly), bestTarget, verb)
            : null;
    }

    private static Job StageRangedTowardThreat(Pawn pawn, Area area, Verb verb, Thing threat, List<Thing> targets)
    {
        IntVec3 approachPos = DefenseTactics.ResolveApproachPosition(pawn, area, threat);
        (Job job, float score, bool hasLane) pass1 =
            StageRangedTowardThreat(pawn, area, verb, approachPos, targets, standableOnly: true);
        if (pass1.job != null && pass1.hasLane)
            return pass1.job;

        (Job job, float score, bool hasLane) pass2 =
            StageRangedTowardThreat(pawn, area, verb, approachPos, targets, standableOnly: false);
        if (pass2.job != null && (pass1.job == null || pass2.score > pass1.score))
            return pass2.job;

        return pass1.job;
    }

    private static (Job job, float score, bool hasLane) StageRangedTowardThreat(
        Pawn pawn, Area area, Verb verb, IntVec3 approachPos, List<Thing> targets, bool standableOnly)
    {
        Map map = pawn.Map;
        bool currentLane = DefenseTactics.HasFiringLaneToward(map, pawn.Position, approachPos, verb.EffectiveRange);
        float currentScore = DefenseTactics.ScoreRangedPost(pawn, verb, pawn.Position, approachPos,
            canShootTarget: false, hasFiringLane: currentLane);

        float maxRangeSq = (verb.EffectiveRange + 2f) * (verb.EffectiveRange + 2f);
        IntVec3 bestPost = IntVec3.Invalid;
        Thing bestTarget = null;
        float bestScore = currentScore + DefenseTactics.MinRangedStageImprovement;
        bool bestHasLane = false;

        map.floodFiller.FloodFill(pawn.Position,
            cell => cell == pawn.Position || (area[cell] && CanPass(pawn, map, cell, standableOnly)),
            cell =>
            {
                if (cell == pawn.Position || !AvailablePost(pawn, cell))
                    return;

                Thing hit = null;
                if (targets != null)
                {
                    foreach (Thing candidate in targets)
                    {
                        if (cell.DistanceToSquared(candidate.Position) <= maxRangeSq &&
                            verb.CanHitTargetFrom(cell, candidate))
                        {
                            hit = candidate;
                            break;
                        }
                    }
                }

                bool canShoot = hit != null;
                bool lane = canShoot || DefenseTactics.HasFiringLaneToward(map, cell, approachPos, verb.EffectiveRange);
                float score = DefenseTactics.ScoreRangedPost(pawn, verb, cell, hit != null ? hit.Position : approachPos,
                    canShootTarget: canShoot, hasFiringLane: lane);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPost = cell;
                    bestTarget = hit;
                    bestHasLane = lane;
                }
            }, maxCellsToProcess: DefenseTactics.MaxStageCells, rememberParents: true);

        if (!bestPost.IsValid)
            return (null, float.NegativeInfinity, false);

        Job job = MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, bestPost,
            cell => area[cell] && CanPass(pawn, map, cell, standableOnly), bestTarget, bestTarget != null ? verb : null);
        return (job, bestScore, bestHasLane);
    }

    private static Job DefendMelee(Pawn pawn, Area area, ExtendedPawnData data)
    {
        Area home = pawn.Map.areaManager.Home;
        bool atPostArea = area[pawn.Position];
        if (!atPostArea && !home[pawn.Position])
            return Deploy(pawn, area) ?? HoldWithoutPost();

        var targets = pawn.Map.attackTargetsCache.GetPotentialTargetsFor(pawn);
        if (atPostArea)
        {
            Job defense = FindMeleeDefense(pawn, area, area, targets);
            if (defense != null)
                return defense;
        }
        if (home != area && home.TrueCount > 0)
        {
            Job defense = FindMeleeDefense(pawn, home, area, targets);
            if (defense != null)
                return defense;
        }

        if (!atPostArea)
            return Deploy(pawn, area) ?? HoldWithoutPost();
        if (!AvailablePost(pawn, pawn.Position))
            return Reposition(pawn, area) ?? Deploy(pawn, area) ?? HoldWithoutPost();

        if (GenTicks.TicksGame >= data.NextDefenseSearchTick)
        {
            Thing nearestThreat = DefenseTactics.FindNearestThreat(pawn, false);
            if (nearestThreat != null)
            {
                Job stage = StageMeleeTowardThreat(pawn, area, nearestThreat);
                if (stage != null)
                    return stage;

                data.NextDefenseSearchTick = GenTicks.TicksGame + FailedRangedPostRetryTicks;
            }
        }
        return JobDriver_HoldMeleeDefense.MakeJob(area, RecheckTicks);
    }

    private static Job StageMeleeTowardThreat(Pawn pawn, Area area, Thing threat)
    {
        IntVec3 approachPos = DefenseTactics.ResolveApproachPosition(pawn, area, threat);
        return StageMeleeTowardThreat(pawn, area, approachPos, standableOnly: true) ??
               StageMeleeTowardThreat(pawn, area, approachPos, standableOnly: false);
    }

    private static Job StageMeleeTowardThreat(Pawn pawn, Area area, IntVec3 approachPos, bool standableOnly)
    {
        Map map = pawn.Map;
        List<IntVec3> rangedAllies = DefenseTactics.FriendlyRangedDefenders(pawn);
        float currentScore = DefenseTactics.ScoreMeleePost(pawn, pawn.Position, approachPos, rangedAllies);

        IntVec3 bestPost = IntVec3.Invalid;
        float bestScore = currentScore + DefenseTactics.MinMeleeStageImprovement;

        map.floodFiller.FloodFill(pawn.Position,
            cell => cell == pawn.Position || (area[cell] && CanPass(pawn, map, cell, standableOnly)),
            cell =>
            {
                if (cell == pawn.Position || !AvailablePost(pawn, cell))
                    return;

                float score = DefenseTactics.ScoreMeleePost(pawn, cell, approachPos, rangedAllies);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPost = cell;
                }
            }, maxCellsToProcess: DefenseTactics.MaxStageCells, rememberParents: true);

        return bestPost.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, bestPost,
                cell => area[cell] && CanPass(pawn, map, cell, standableOnly))
            : null;
    }

    private static Job FindMeleeDefense(Pawn pawn, Area area, Area primary, List<IAttackTarget> targets)
    {
        Dictionary<IntVec3, Thing> posts = MeleePosts(pawn, area, targets);
        if (posts == null)
            return null;
        if (!area[pawn.Position])
            return EnterHome(pawn, primary, area, posts.Keys);
        if (posts.ContainsKey(pawn.Position))
            return JobDriver_HoldMeleeDefense.MakeJob(area, RecheckTicks);

        IntVec3 post = Search(pawn, cell => area[cell], posts.ContainsKey, out bool usedStandableOnly);
        JobDef moveDef = area == primary ? DefenseJobDefOf.KEA_TakeDefensePost : DefenseJobDefOf.KEA_DefendHomeMelee;
        return post.IsValid
            ? MoveAlongSearchPath(pawn, moveDef, post,
                cell => area[cell] && CanPass(pawn, pawn.Map, cell, usedStandableOnly), posts[post])
            : null;
    }

    private static Dictionary<IntVec3, Thing> MeleePosts(Pawn pawn, Area area, List<IAttackTarget> targets)
    {
        Map map = pawn.Map;
        Dictionary<IntVec3, Thing> posts = null;
        foreach (IAttackTarget candidate in targets)
        {
            if (candidate.Thing is not Pawn enemy || enemy.Map != map || !area[enemy.Position] ||
                !CanTarget(pawn, candidate, false))
                continue;

            foreach (IntVec3 cell in GenAdj.CellsAdjacent8WayAndInside(enemy))
            {
                if (!cell.InBounds(map) || !area[cell] || posts?.ContainsKey(cell) == true ||
                    !AvailablePost(pawn, cell) || (cell != pawn.Position && !CanTraverse(pawn, map, cell)) ||
                    !ReachabilityImmediate.CanReachImmediate(cell, enemy, map, PathEndMode.Touch, pawn))
                    continue;

                posts ??= new Dictionary<IntVec3, Thing>();
                posts.Add(cell, enemy);
            }
        }
        return posts;
    }

    private static Job EnterHome(Pawn pawn, Area primary, Area home, IEnumerable<IntVec3> attackPosts) =>
        EnterHome(pawn, primary, home, attackPosts, standableOnly: true) ??
        EnterHome(pawn, primary, home, attackPosts, standableOnly: false);

    private static Job EnterHome(Pawn pawn, Area primary, Area home, IEnumerable<IntVec3> attackPosts, bool standableOnly)
    {
        Map map = pawn.Map;
        var entrances = new HashSet<IntVec3>();
        map.floodFiller.FloodFill(IntVec3.Invalid, cell => home[cell] && CanPass(pawn, map, cell, standableOnly), cell =>
        {
            foreach (IntVec3 offset in GenAdj.CardinalDirections)
            {
                IntVec3 neighbor = cell + offset;
                if (!neighbor.InBounds(map) || !primary[neighbor] || home[neighbor] || !AvailablePost(pawn, cell))
                    continue;

                entrances.Add(cell);
                break;
            }
        }, rememberParents: false, extraRoots: attackPosts);
        if (entrances.Count == 0)
            return null;

        // Enter a Home component that has an attack post before committing to a target.
        Predicate<IntVec3> approachArea = cell => (primary[cell] && !home[cell]) || entrances.Contains(cell);
        IntVec3 entry = Search(pawn, approachArea, entrances.Contains, standableOnly);
        return entry.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_DefendHomeMelee, entry,
                cell => approachArea(cell) && CanPass(pawn, map, cell, standableOnly))
            : null;
    }

    private static Job HoldWithoutPost() => JobDriver_HoldMeleeDefense.MakeJob(null, RecheckTicks * 2);

    private static Job HoldRanged()
    {
        Job job = JobMaker.MakeJob(JobDefOf.Wait_Combat);
        job.canUseRangedWeapon = true;
        job.expiryInterval = RecheckTicks;
        job.checkOverrideOnExpire = true;
        return job;
    }

    private static Job Deploy(Pawn pawn, Area area)
    {
        IntVec3 post = NearestPost(pawn, area);
        return post.IsValid ? Move(DefenseJobDefOf.KEA_TakeDefensePost, post) : null;
    }

    private static Job Reposition(Pawn pawn, Area area)
    {
        Predicate<IntVec3> searchArea = cell => area[cell] && pawn.Position.DistanceToSquared(cell) <= RepositionRadius * RepositionRadius;
        IntVec3 post = Search(pawn, searchArea, cell => cell != pawn.Position && AvailablePost(pawn, cell), out bool usedStandableOnly);
        if (!post.IsValid)
        {
            searchArea = cell => area[cell];
            post = Search(pawn, searchArea, cell => cell != pawn.Position && AvailablePost(pawn, cell), out usedStandableOnly);
        }
        return post.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, post,
                cell => searchArea(cell) && CanPass(pawn, pawn.Map, cell, usedStandableOnly))
            : null;
    }

    private static Job Move(JobDef def, IntVec3 destination)
    {
        Job job = JobMaker.MakeJob(def, destination);
        job.locomotionUrgency = LocomotionUrgency.Jog;
        return job;
    }

    private static Job MoveAlongSearchPath(Pawn pawn, JobDef def, IntVec3 destination,
        Predicate<IntVec3> canStep, Thing target = null, Verb verb = null)
    {
        Job job = Move(def, destination);
        if (target != null)
            job.targetC = target;
        job.verbToUse = verb;
        var path = new List<IntVec3>();
        pawn.Map.floodFiller.ReconstructLastFloodFillPath(destination, path);
        List<LocalTargetInfo> steps = job.GetTargetQueue(TargetIndex.B);
        int anchor = 0;
        while (anchor < path.Count - 1)
        {
            int next = path.Count - 1;
            while (next > anchor + 1 && !CanWalkSegment(path[anchor], path[next], canStep))
                next--;
            steps.Add(path[next]);
            anchor = next;
        }
        return job;
    }

    private static bool CanWalkSegment(IntVec3 from, IntVec3 to, Predicate<IntVec3> canStep)
    {
        int dx = to.x - from.x;
        int dz = to.z - from.z;
        int steps = Math.Max(Math.Abs(dx), Math.Abs(dz));
        IntVec3 prev = from;
        for (int i = 1; i <= steps; i++)
        {
            int x = (int)Math.Round(from.x + dx * (i / (double)steps));
            int z = (int)Math.Round(from.z + dz * (i / (double)steps));
            var cur = new IntVec3(x, 0, z);
            if (!canStep(cur))
                return false;
            if (cur.x != prev.x && cur.z != prev.z &&
                (!canStep(new IntVec3(cur.x, 0, prev.z)) || !canStep(new IntVec3(prev.x, 0, cur.z))))
                return false;
            prev = cur;
        }
        return true;
    }

    private static IntVec3 Search(Pawn pawn, Predicate<IntVec3> inSearchArea, Predicate<IntVec3> isPost, out bool usedStandableOnly)
    {
        IntVec3 post = Search(pawn, inSearchArea, isPost, standableOnly: true);
        if (post.IsValid)
        {
            usedStandableOnly = true;
            return post;
        }
        usedStandableOnly = false;
        return Search(pawn, inSearchArea, isPost, standableOnly: false);
    }

    private static IntVec3 Search(Pawn pawn, Predicate<IntVec3> inSearchArea, Predicate<IntVec3> isPost, bool standableOnly)
    {
        Map map = pawn.Map;
        IntVec3 start = pawn.Position;
        var post = IntVec3.Invalid;
        map.floodFiller.FloodFill(start, cell => cell == start || (inSearchArea(cell) && CanPass(pawn, map, cell, standableOnly)),
            cell =>
            {
                if (!isPost(cell))
                    return false;
                post = cell;
                return true;
            }, rememberParents: true);
        return post;
    }

    private static bool CanPass(Pawn pawn, Map map, IntVec3 cell, bool standableOnly) =>
        standableOnly ? CanTraverseStandable(pawn, map, cell) : CanTraverse(pawn, map, cell);

    internal static bool CanTraverseStandable(Pawn pawn, Map map, IntVec3 cell) =>
        CanTraverse(pawn, map, cell) && (cell.StandableBy(map, pawn) || cell.GetDoor(map) != null);

    internal static bool CanTraverse(Pawn pawn, Map map, IntVec3 cell)
    {
        if (!cell.WalkableBy(map, pawn))
            return false;
        var door = cell.GetDoor(map);
        return door == null || (door.CanPhysicallyPass(pawn) && !door.IsForbiddenToPass(pawn));
    }

    internal static bool AvailablePost(Pawn pawn, IntVec3 cell)
    {
        Map map = pawn.Map;
        if (!cell.StandableBy(map, pawn) || cell.GetDoor(map) != null || !map.pawnDestinationReservationManager.CanReserve(cell, pawn, false))
            return false;
        if (map.GetComponent<AutoDraftMap>()?.IsCellHazardous(pawn, cell) == true)
            return false;
        foreach (Thing thing in cell.GetThingList(map))
            if (thing is Pawn other && other != pawn && !other.Downed && !other.Dead &&
                (other.HostileTo(pawn) ||
                 ((other.pather?.MovingNow != true || other.pather.Destination.Cell == cell) &&
                  (other.Drafted || other.BodySize >= 0.5f))))
                return false;
        return true;
    }

    private static IntVec3 NearestPost(Pawn pawn, Area area)
    {
        var best = IntVec3.Invalid;
        int bestDistance = int.MaxValue;
        // On-cell reachability uses districts for its cache in the game as well.
        var reachable = new Dictionary<District, bool>();
        foreach (IntVec3 cell in area.ActiveCells)
        {
            int distance = pawn.Position.DistanceToSquared(cell);
            if (distance >= bestDistance)
                continue;
            District district = cell.GetDistrict(pawn.Map);
            if (district == null)
                continue;
            bool known = reachable.TryGetValue(district, out bool canReach);
            if ((known && !canReach) || !AvailablePost(pawn, cell))
                continue;
            if (!known)
            {
                canReach = pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly);
                reachable.Add(district, canReach);
            }
            if (!canReach)
                continue;
            best = cell;
            bestDistance = distance;
        }
        return best;
    }

    // Keep a usable current post. Bound the number of targets checked from other cells.
    private static List<Thing> RangedTargetsForReposition(Pawn pawn, Verb verb, out Thing currentHitTarget, out Thing nearestThreat)
    {
        float reach = verb.EffectiveRange + RepositionRadius;
        float maxDistance = reach * reach;
        bool skipBurning = verb.IsIncendiary_Ranged();
        List<Thing> targets = null;
        currentHitTarget = null;
        nearestThreat = null;
        int currentHitDist = int.MaxValue;
        int nearestDist = int.MaxValue;

        foreach (IAttackTarget candidate in pawn.Map.attackTargetsCache.GetPotentialTargetsFor(pawn))
        {
            Thing thing = candidate.Thing;
            if (thing.Map != pawn.Map || !CanTarget(pawn, candidate, skipBurning))
                continue;

            int distance = pawn.Position.DistanceToSquared(thing.Position);
            if (distance < nearestDist)
            {
                nearestDist = distance;
                nearestThreat = thing;
            }
            if (distance > maxDistance)
                continue;

            if (distance < currentHitDist && verb.CanHitTargetFrom(pawn.Position, thing))
            {
                currentHitDist = distance;
                currentHitTarget = thing;
            }

            targets ??= new List<Thing>(MaxRepositionTargets);
            int index = 0;
            while (index < targets.Count && pawn.Position.DistanceToSquared(targets[index].Position) <= distance)
                index++;
            if (index == MaxRepositionTargets)
                continue;
            if (targets.Count == MaxRepositionTargets)
                targets.RemoveAt(MaxRepositionTargets - 1);
            targets.Insert(index, thing);
        }
        return targets;
    }

    internal static bool CanTarget(Pawn pawn, IAttackTarget target, bool skipBurning) =>
        !target.ThreatDisabled(pawn) && AttackTargetFinder.IsAutoTargetable(target) &&
        GenHostility.IsActiveThreatToPlayer(target) && !(skipBurning && target.Thing.IsBurning());
}
