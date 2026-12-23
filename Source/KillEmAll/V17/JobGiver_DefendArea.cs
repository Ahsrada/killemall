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
    private const int FailedPostRetryTicks = RecheckTicks * 2;
    internal const int CoverHoldTicks = RecheckTicks * 2;
    private const int MaxRepositionTargets = 4;

    protected override Job TryGiveJob(Pawn pawn)
    {
        var data = Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn);
        if (data?.Order != CombatOrder.Defend)
            return null;

        var defense = pawn.Map.GetComponent<AutoDraftMap>();
        Area area = defense.DefensePostArea;
        if (area is not { TrueCount: > 0 })
            return HoldWithoutPost();

        Verb verb = pawn.CurrentEffectiveVerb;
        return verb == null || verb.IsMeleeAttack
            ? DefendMelee(pawn, area, data, defense)
            : DefendRanged(pawn, area, verb, data, defense);
    }

    private static Job DefendRanged(Pawn pawn, Area area, Verb verb, ExtendedPawnData data, AutoDraftMap defense)
    {
        if (!area[pawn.Position])
            return Deploy(pawn, area) ?? HoldWithoutPost();

        Pawn attacker = DefenseTactics.MeleeAttacker(pawn);
        if (attacker != null)
        {
            Job escape = BreakMeleeContact(pawn, area, attacker);
            if (escape != null)
                return escape;
        }

        if (!AvailablePost(pawn, pawn.Position, defense))
        {
            if (pawn.drafter.FireAtWill)
            {
                List<Thing> escapeTargets = RangedTargetsForReposition(pawn, verb, false, null, out _, out _);
                if (escapeTargets != null)
                {
                    Job firingPost = FindBestRangedPost(pawn, area, verb, escapeTargets);
                    if (firingPost != null)
                        return firingPost;
                }
            }
            return Reposition(pawn, area) ?? Deploy(pawn, area) ?? HoldRanged();
        }
        if (attacker != null || !pawn.drafter.FireAtWill || GenTicks.TicksGame < data.NextDefenseSearchTick)
            return HoldRanged();

        Thing volleyTarget = GenTicks.TicksGame >= data.NextCoverUpgradeTick &&
            GenTicks.TicksGame - pawn.mindState.lastAttackTargetTick < CoverHoldTicks
            ? pawn.mindState.lastAttackedTarget.Thing : null;
        List<Thing> targets = RangedTargetsForReposition(pawn, verb, true, volleyTarget,
            out Thing currentHitTarget, out Thing nearestThreat);
        if (currentHitTarget != null)
        {
            // Let combat wait take the first shot. Only improve cover against that same target.
            if (volleyTarget != currentHitTarget || !CanMoveAfterVolley(pawn, verb) ||
                DefenseTactics.InMeleeWithAlly(pawn, currentHitTarget))
                return HoldRanged();

            float currentCover = CoverUtility.CalculateOverallBlockChance(pawn.Position, currentHitTarget.Position, pawn.Map);
            if (currentCover >= DefenseTactics.GoodCoverThreshold)
                return HoldRanged();

            Job upgrade = FindBestRangedPost(pawn, area, verb, [currentHitTarget],
                currentCover + DefenseTactics.MinCoverUpgrade);
            if (upgrade != null)
                return upgrade;

            data.NextCoverUpgradeTick = GenTicks.TicksGame + FailedPostRetryTicks;
            return HoldRanged();
        }

        if (nearestThreat != null)
        {
            var search = new PostSearch(pawn);
            if (targets != null)
            {
                Job firingPost = FindBestRangedPost(pawn, area, verb, targets, search: search);
                if (firingPost != null)
                    return firingPost;
            }

            Job stage = StageRangedTowardThreat(pawn, area, verb, nearestThreat, targets, search);
            if (stage != null)
                return stage;

            data.NextDefenseSearchTick = GenTicks.TicksGame + FailedPostRetryTicks;
        }
        return HoldRanged();
    }

    private static bool CanMoveAfterVolley(Pawn pawn, Verb verb)
    {
        if (verb.Bursting || pawn.stances.stunner.Stunned)
            return false;

        // Wait_Combat can start the next warmup as soon as recovery ends.
        // The pather still waits for the current weapon's cooldown before taking a step.
        return !pawn.stances.FullBodyBusy ||
            (pawn.stances.curStance is Stance_Cooldown cooldown && cooldown.verb == verb);
    }

    private static Job BreakMeleeContact(Pawn pawn, Area area, Pawn attacker)
    {
        Map map = pawn.Map;
        bool InArea(IntVec3 cell) => area[cell] && cell != attacker.Position &&
            pawn.Position.DistanceToSquared(cell) <= RepositionRadius * RepositionRadius;
        var search = new PostSearch(pawn);
        IntVec3 post = search.Find(InArea, cell =>
            !ReachabilityImmediate.CanReachImmediate(cell, attacker, map, PathEndMode.Touch, pawn) &&
            search.Available(cell));
        return post.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, post,
                cell => InArea(cell) && search.CanStep(cell))
            : null;
    }

    private static Job FindBestRangedPost(Pawn pawn, Area area, Verb verb, List<Thing> targets,
        float minCover = 0f, PostSearch search = null)
    {
        search ??= new PostSearch(pawn);
        Job move = SearchFiringCells(pawn, area, verb, targets, minCover, search);
        return move == null && search.RetryOverCover()
            ? SearchFiringCells(pawn, area, verb, targets, minCover, search)
            : move;
    }

    private static Job SearchFiringCells(Pawn pawn, Area area, Verb verb, List<Thing> targets, float minCover, PostSearch search)
    {
        Map map = pawn.Map;
        float? range = null;
        IntVec3 bestPost = IntVec3.Invalid;
        Thing bestTarget = null;
        float bestScore = float.NegativeInfinity;

        map.floodFiller.FloodFill(pawn.Position,
            cell => cell == pawn.Position ||
                (area[cell] && pawn.Position.DistanceToSquared(cell) <= RepositionRadius * RepositionRadius && search.CanStep(cell)),
            cell =>
            {
                if (cell == pawn.Position || !search.TryLocalPost(cell))
                    return;

                foreach (Thing candidate in targets)
                {
                    float? cover = null;
                    if (minCover > 0f)
                    {
                        cover = CoverUtility.CalculateOverallBlockChance(cell, candidate.Position, map);
                        if (cover < minCover)
                            continue;
                    }
                    if (!verb.CanHitTargetFrom(cell, candidate))
                        continue;

                    float score = DefenseTactics.ScoreRangedPost(pawn, verb, cell, candidate.Position,
                        canShootTarget: true, hasFiringLane: true, range: range ??= verb.EffectiveRange, coverChance: cover);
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
                cell => area[cell] && search.CanStep(cell), bestTarget, verb)
            : null;
    }

    private static Job StageRangedTowardThreat(Pawn pawn, Area area, Verb verb, Thing threat, List<Thing> targets, PostSearch search)
    {
        IntVec3 approachPos = DefenseTactics.ResolveApproachPosition(pawn, area, threat);
        search.ResetCover();
        (Job job, float score, bool hasLane) pass1 =
            StageRangedTowardThreat(pawn, area, verb, approachPos, targets, search);
        if ((pass1.job != null && pass1.hasLane) || !search.RetryOverCover())
            return pass1.job;

        (Job job, float score, bool hasLane) pass2 =
            StageRangedTowardThreat(pawn, area, verb, approachPos, targets, search);
        if (pass2.job != null && (pass1.job == null || pass2.score > pass1.score))
            return pass2.job;

        return pass1.job;
    }

    private static (Job job, float score, bool hasLane) StageRangedTowardThreat(
        Pawn pawn, Area area, Verb verb, IntVec3 approachPos, List<Thing> targets, PostSearch search)
    {
        Map map = pawn.Map;
        float range = verb.EffectiveRange;
        bool currentLane = DefenseTactics.HasFiringLaneToward(map, pawn.Position, approachPos, range);
        float currentScore = DefenseTactics.ScoreRangedPost(pawn, verb, pawn.Position, approachPos,
            canShootTarget: false, hasFiringLane: currentLane, range: range);

        float maxRangeSq = (range + 2f) * (range + 2f);
        IntVec3 bestPost = IntVec3.Invalid;
        Thing bestTarget = null;
        float bestScore = currentScore + DefenseTactics.MinRangedStageImprovement;
        bool bestHasLane = false;

        map.floodFiller.FloodFill(pawn.Position,
            cell => cell == pawn.Position || (area[cell] && search.CanStep(cell)),
            cell =>
            {
                if (cell == pawn.Position)
                    return;
                bool? local = search.LocalResult(cell);
                if (!(local ?? search.Available(cell)))
                    return;

                Thing hit = null;
                if (targets != null && !local.HasValue)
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
                bool lane = canShoot || DefenseTactics.HasFiringLaneToward(map, cell, approachPos, range);
                float score = DefenseTactics.ScoreRangedPost(pawn, verb, cell, hit != null ? hit.Position : approachPos,
                    canShootTarget: canShoot, hasFiringLane: lane, range: range);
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
            cell => area[cell] && search.CanStep(cell), bestTarget, bestTarget != null ? verb : null);
        return (job, bestScore, bestHasLane);
    }

    private static Job DefendMelee(Pawn pawn, Area area, ExtendedPawnData data, AutoDraftMap defenseMap)
    {
        Area home = pawn.Map.areaManager.Home;
        bool atPostArea = area[pawn.Position];
        if (!atPostArea && !home[pawn.Position])
            return Deploy(pawn, area) ?? HoldWithoutPost();

        var targets = pawn.Map.attackTargetsCache.GetPotentialTargetsFor(pawn);
        if (atPostArea)
        {
            Job defense = FindMeleeDefense(pawn, area, area, targets, defenseMap, ref data.DefenseMiss);
            if (defense != null)
                return defense;
        }
        if (home != area && home.TrueCount > 0)
        {
            Job defense = FindMeleeDefense(pawn, home, area, targets, defenseMap, ref data.HomeMiss);
            if (defense != null)
                return defense;
        }

        if (!atPostArea)
            return Deploy(pawn, area) ?? HoldWithoutPost();
        if (DefenseTactics.MeleeAttacker(pawn) != null)
            return JobDriver_HoldMeleeDefense.MakeJob(area, RecheckTicks);

        // A doorway can be crossed on the way to cover even though it is not a valid post.
        if (pawn.CurJob?.def == DefenseJobDefOf.KEA_TakeMeleeCover && pawn.Position != pawn.CurJob.targetA.Cell)
            return pawn.CurJob;
        if (!AvailablePost(pawn, pawn.Position, defenseMap))
            return Reposition(pawn, area) ?? Deploy(pawn, area) ?? HoldWithoutPost();

        if (GenTicks.TicksGame >= data.NextDefenseSearchTick)
        {
            var shooters = FindShooters(pawn, targets, out Thing nearestThreat);
            if (nearestThreat != null)
            {
                Job stage = ChooseMeleePost(pawn, area, nearestThreat, shooters);
                if (stage != null)
                    return stage;

                data.NextDefenseSearchTick = GenTicks.TicksGame + FailedPostRetryTicks;
            }
        }
        return JobDriver_HoldMeleeDefense.MakeJob(area, RecheckTicks);
    }

    private readonly struct Shooter
    {
        public readonly Pawn Enemy;
        public IntVec3 Position => Enemy.Position;
        public readonly int DistanceSquared;
        public bool CanHit { get; init; }
        private readonly Verb attack;
        private readonly bool recentlyFired;
        public readonly bool ClearLane;
        private readonly float minRangeSquared;
        private readonly float rangeSquared;
        private readonly bool needsSight;

        public Shooter(Pawn defender, Pawn enemy, Verb attack, int distanceSquared, bool recentlyFired = false)
        {
            Enemy = enemy;
            this.attack = attack;
            this.recentlyFired = recentlyFired;
            DistanceSquared = distanceSquared;
            float range = attack.EffectiveRange;
            float minRange = attack.verbProps.EffectiveMinRange(defender, enemy);
            rangeSquared = range * range;
            minRangeSquared = minRange * minRange;
            needsSight = attack.verbProps.requireLineOfSight;
            ClearLane = InRange && (!needsSight || GenSight.LineOfSight(defender.Position, enemy.Position, defender.Map));
        }

        public bool InRange => DistanceSquared <= rangeSquared && DistanceSquared >= minRangeSquared;

        public Shooter CheckShot(Pawn defender) =>
            this with { CanHit = InRange && attack.CanHitTargetFrom(Position, defender) };

        public bool Exposes(IntVec3 cell, Map map)
        {
            // Do not count stepping just beyond the range of an active shooter as concealment.
            if (!CanHit)
            {
                int distance = Position.DistanceToSquared(cell);
                if (distance > rangeSquared || distance < minRangeSquared)
                    return false;
            }
            // A pawn can be visible around a corner even if the center of its cell is blocked.
            return !needsSight || ShootLeanUtility.CellCanSeeCell(Position, cell, map);
        }

        public bool TakesPriorityOver(Shooter other)
        {
            if (recentlyFired != other.recentlyFired && InRange && other.InRange)
                return recentlyFired;
            if (ClearLane != other.ClearLane)
                return ClearLane;
            return InRange != other.InRange ? InRange : DistanceSquared < other.DistanceSquared;
        }
    }

    private static List<Shooter> FindShooters(Pawn pawn, List<IAttackTarget> targets, out Thing nearest)
    {
        nearest = null;
        int nearestDistance = int.MaxValue;
        List<Shooter> shooters = null;
        foreach (IAttackTarget target in targets)
        {
            if (target.Thing is not { } thing || thing.Map != pawn.Map || !CanTarget(pawn, target, false))
                continue;

            int distance = pawn.Position.DistanceToSquared(thing.Position);
            if (distance < nearestDistance)
            {
                nearest = thing;
                nearestDistance = distance;
            }

            if (thing is not Pawn enemy)
                continue;
            bool recentlyFired = enemy.mindState?.lastAttackedTarget.Thing == pawn &&
                GenTicks.TicksGame - enemy.mindState.lastAttackTargetTick < CoverHoldTicks;
            if (!recentlyFired && shooters is { Count: MaxRepositionTargets } &&
                shooters[^1].ClearLane && distance >= shooters[^1].DistanceSquared)
                continue;
            if (enemy.CurrentEffectiveVerb is not { IsMeleeAttack: false } attack)
                continue;

            var shooter = new Shooter(pawn, enemy, attack, distance, recentlyFired);
            shooters ??= new List<Shooter>(MaxRepositionTargets);
            int index = 0;
            while (index < shooters.Count && !shooter.TakesPriorityOver(shooters[index]))
                index++;
            if (index == MaxRepositionTargets)
                continue;
            if (shooters.Count == MaxRepositionTargets)
                shooters.RemoveAt(MaxRepositionTargets - 1);
            shooters.Insert(index, shooter);
        }
        return shooters;
    }

    private static Job ChooseMeleePost(Pawn pawn, Area area, Thing nearest, List<Shooter> shooters)
    {
        if (shooters != null)
        {
            // Reserve full weapon and lean checks for the four shortlisted shooters.
            bool exposed = false;
            for (int i = 0; i < shooters.Count; i++)
            {
                Shooter checkedShot = shooters[i].CheckShot(pawn);
                shooters[i] = checkedShot;
                exposed |= checkedShot.CanHit;
            }
            if (exposed)
                return TakeMeleeCover(pawn, area, shooters);

            // A defender already screened from a nearby shooter should wait for it to enter.
            if (shooters[0].InRange)
                return JobDriver_HoldMeleeDefense.MakeJob(area, RecheckTicks);
        }

        IntVec3 approachPos = DefenseTactics.ResolveApproachPosition(pawn, area, nearest);
        var search = new PostSearch(pawn);
        var allies = DefenseTactics.FriendlyRangedDefenders(pawn);
        Job move = StageMeleeTowardThreat(pawn, area, approachPos, shooters, allies, search);
        return move == null && search.RetryOverCover()
            ? StageMeleeTowardThreat(pawn, area, approachPos, shooters, allies, search)
            : move;
    }

    private static Job TakeMeleeCover(Pawn pawn, Area area, List<Shooter> shooters)
    {
        Map map = pawn.Map;
        var hazards = map.GetComponent<AutoDraftMap>();
        bool? vulnerable = null;
        IntVec3 start = pawn.Position;
        IntVec3 bestPost = IntVec3.Invalid;
        var current = Exposure(start);
        var best = current;
        bool CanStep(IntVec3 cell) => area[cell] && start.DistanceToSquared(cell) <= RepositionRadius * RepositionRadius &&
            CanTraverse(pawn, map, cell);

        map.floodFiller.FloodFill(start, cell => cell == start || CanStep(cell), cell =>
        {
            if (cell == start || !AvailablePost(pawn, cell, hazards, ref vulnerable))
                return false;

            var candidate = Exposure(cell);
            if (candidate.lines > best.lines || (candidate.lines == best.lines && candidate.cover <= best.cover))
                return false;
            if (candidate.lines == current.lines && current.cover > 0f &&
                candidate.cover < current.cover + DefenseTactics.MinCoverUpgrade)
                return false;

            best = candidate;
            bestPost = cell;
            return candidate.lines == 0;
        }, rememberParents: true);

        if (!bestPost.IsValid)
            return null;
        Job move = MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeMeleeCover, bestPost, CanStep);
        move.expiryInterval = RecheckTicks / 2;
        move.checkOverrideOnExpire = true;
        return move;

        (int lines, float cover) Exposure(IntVec3 cell)
        {
            int lines = 0;
            float cover = 0f;
            foreach (Shooter shooter in shooters)
            {
                if (cell == start ? !shooter.CanHit : !shooter.Exposes(cell, map))
                    continue;
                lines++;
                cover += CoverUtility.CalculateOverallBlockChance(cell, shooter.Position, map);
            }
            return (lines, cover);
        }
    }

    private static Job StageMeleeTowardThreat(Pawn pawn, Area area, IntVec3 approachPos,
        List<Shooter> shooters, List<IntVec3> rangedAllies, PostSearch search)
    {
        Map map = pawn.Map;
        float currentScore = DefenseTactics.ScoreMeleePost(pawn, pawn.Position, approachPos, rangedAllies);

        IntVec3 bestPost = IntVec3.Invalid;
        float bestScore = currentScore + DefenseTactics.MinMeleeStageImprovement;

        bool CanStep(IntVec3 cell)
        {
            if (!area[cell] || !search.CanStep(cell))
                return false;
            if (shooters != null)
                foreach (Shooter shooter in shooters)
                    if (shooter.Exposes(cell, map))
                        return false;
            return true;
        }

        map.floodFiller.FloodFill(pawn.Position, cell => cell == pawn.Position || CanStep(cell),
            cell =>
            {
                if (cell == pawn.Position || !search.Available(cell))
                    return;

                float score = DefenseTactics.ScoreMeleePost(pawn, cell, approachPos, rangedAllies, bestScore);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPost = cell;
                }
            }, maxCellsToProcess: DefenseTactics.MaxStageCells, rememberParents: true);

        if (!bestPost.IsValid)
            return null;

        Job move = MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, bestPost, CanStep);
        if (shooters != null)
        {
            // Keep the watched shooters in A and the route in B. Both survive a save/load.
            var watch = move.GetTargetQueue(TargetIndex.A);
            foreach (Shooter shooter in shooters)
                watch.Add(shooter.Enemy);
        }
        return move;
    }

    internal static bool StagingRouteExposed(Pawn pawn, IntVec3 post, List<LocalTargetInfo> watched)
    {
        Map map = pawn.Map;
        foreach (LocalTargetInfo target in watched)
        {
            if (target.Thing is not Pawn enemy || enemy.Map != map || !CanTarget(pawn, enemy, false) ||
                enemy.CurrentEffectiveVerb is not { IsMeleeAttack: false } attack)
                continue;

            // Use the same range and corner checks as the initial route, without searching for new targets.
            var shooter = new Shooter(pawn, enemy, attack, pawn.Position.DistanceToSquared(enemy.Position));
            IntVec3 next = pawn.pather.nextCell;
            if (shooter.ClearLane || shooter.Exposes(post, map) || shooter.Exposes(pawn.Position, map) ||
                (pawn.pather.Moving && next.IsValid && next != post && shooter.Exposes(next, map)))
                return true;
        }
        return false;
    }

    private static Job FindMeleeDefense(Pawn pawn, Area area, Area primary, List<IAttackTarget> targets,
        AutoDraftMap hazards, ref ExtendedPawnData.MeleeMiss miss)
    {
        Dictionary<IntVec3, Thing> posts = MeleePosts(pawn, area, targets, hazards);
        if (posts == null)
        {
            miss = null;
            return null;
        }
        if (posts.ContainsKey(pawn.Position))
        {
            miss = null;
            return JobDriver_HoldMeleeDefense.MakeJob(area, RecheckTicks);
        }

        // Skip only a previously failed flood. Newly available posts and contact still react immediately.
        if (miss != null && GenTicks.TicksGame < miss.RetryAt && pawn.Position == miss.Origin &&
            primary == miss.Primary && miss.Revision == hazards.RouteRevision &&
            (!miss.BlockedDoorRevision.HasValue || miss.BlockedDoorRevision == hazards.DoorRevision) &&
            posts.Count == miss.Posts.Length &&
            Array.TrueForAll(miss.Posts, posts.ContainsKey))
            return null;

        var search = new PostSearch(pawn);
        Job move;
        if (area[pawn.Position])
            move = ReachMeleePost(pawn, area, primary, posts, search);
        else
        {
            move = EnterHome(pawn, primary, area, posts.Keys, search);
            if (move == null && search.RetryOverCover())
                move = EnterHome(pawn, primary, area, posts.Keys, search);
        }
        miss = move == null
            ? new(GenTicks.TicksGame + FailedPostRetryTicks, pawn.Position, primary, hazards.RouteRevision,
                search.BlockedByDoor ? hazards.DoorRevision : null, [.. posts.Keys])
            : null;
        return move;
    }

    private static Job ReachMeleePost(Pawn pawn, Area area, Area primary, Dictionary<IntVec3, Thing> posts, PostSearch search)
    {
        IntVec3 post = search.Find(cell => area[cell], posts.ContainsKey);
        JobDef moveDef = area == primary ? DefenseJobDefOf.KEA_TakeDefensePost : DefenseJobDefOf.KEA_DefendHomeMelee;
        return post.IsValid
            ? MoveAlongSearchPath(pawn, moveDef, post,
                cell => area[cell] && search.CanStep(cell), posts[post])
            : null;
    }

    private static Dictionary<IntVec3, Thing> MeleePosts(Pawn pawn, Area area, List<IAttackTarget> targets,
        AutoDraftMap hazards)
    {
        Map map = pawn.Map;
        Dictionary<IntVec3, Thing> posts = null;
        bool? vulnerable = null;
        foreach (IAttackTarget candidate in targets)
        {
            if (candidate.Thing is not Pawn enemy || enemy.Map != map || !area[enemy.Position] ||
                !CanTarget(pawn, candidate, false))
                continue;

            foreach (IntVec3 cell in GenAdj.CellsAdjacent8WayAndInside(enemy))
            {
                if (!cell.InBounds(map) || !area[cell] || posts?.ContainsKey(cell) == true ||
                    !AvailablePost(pawn, cell, hazards, ref vulnerable) || (cell != pawn.Position && !CanTraverse(pawn, map, cell)) ||
                    !ReachabilityImmediate.CanReachImmediate(cell, enemy, map, PathEndMode.Touch, pawn))
                    continue;

                posts ??= new Dictionary<IntVec3, Thing>();
                posts.Add(cell, enemy);
                if (cell == pawn.Position)
                    return posts;
            }
        }
        return posts;
    }

    private static Job EnterHome(Pawn pawn, Area primary, Area home, IEnumerable<IntVec3> attackPosts, PostSearch search)
    {
        Map map = pawn.Map;
        var entrances = new HashSet<IntVec3>();
        map.floodFiller.FloodFill(IntVec3.Invalid, cell => home[cell] && search.CanStep(cell), cell =>
        {
            foreach (IntVec3 offset in GenAdj.CardinalDirections)
            {
                IntVec3 neighbor = cell + offset;
                if (!neighbor.InBounds(map) || !primary[neighbor] || home[neighbor] || !search.Available(cell))
                    continue;

                entrances.Add(cell);
                break;
            }
        }, rememberParents: false, extraRoots: attackPosts);
        if (entrances.Count == 0)
            return null;

        // Enter a Home component that has an attack post before committing to a target.
        Predicate<IntVec3> approachArea = cell => (primary[cell] && !home[cell]) || entrances.Contains(cell);
        IntVec3 entry = search.FindOnce(approachArea, entrances.Contains);
        return entry.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_DefendHomeMelee, entry,
                cell => approachArea(cell) && search.CanStep(cell))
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
        var search = new PostSearch(pawn);
        bool IsPost(IntVec3 cell) => cell != pawn.Position && search.Available(cell);
        Predicate<IntVec3> searchArea = cell => area[cell] && pawn.Position.DistanceToSquared(cell) <= RepositionRadius * RepositionRadius;
        IntVec3 post = search.Find(searchArea, IsPost);
        if (!post.IsValid)
        {
            searchArea = cell => area[cell];
            post = search.Find(searchArea, IsPost);
        }
        return post.IsValid
            ? MoveAlongSearchPath(pawn, DefenseJobDefOf.KEA_TakeDefensePost, post,
                cell => searchArea(cell) && search.CanStep(cell))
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
        int last = path.Count - 1;
        if (last > 1 && CanWalkSegment(path[0], path[last], canStep))
        {
            steps.Add(path[last]);
            return job;
        }

        int anchor = 0;
        while (anchor < last)
        {
            int limit = anchor == 0 ? last - 1 : last;
            int next = anchor;
            var direction = new IntVec3(path[anchor + 1].x - path[anchor].x, 0, path[anchor + 1].z - path[anchor].z);
            // Keep a straight run together before testing shortcuts across bends.
            while (next < limit && path[next] + direction == path[next + 1] &&
                   CanWalkSegment(path[next], path[next + 1], canStep))
                next++;

            next = Math.Max(anchor + 1, next);
            int probe = next + Math.Min(next - anchor, limit - next);
            while (probe > next && CanWalkSegment(path[anchor], path[probe], canStep))
            {
                next = probe;
                probe = next + Math.Min(next - anchor, limit - next);
            }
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

    private sealed class PostSearch(Pawn pawn)
    {
        private readonly Map map = pawn.Map;
        private readonly AutoDraftMap hazards = pawn.Map.GetComponent<AutoDraftMap>();
        private bool skippedCover;
        private bool crossCover;
        public bool BlockedByDoor { get; private set; }
        private bool? vulnerable;
        private const int LocalWidth = 2 * RepositionRadius + 1;
        private bool?[] localPosts;

        public bool Available(IntVec3 cell) => AvailablePost(pawn, cell, hazards, ref vulnerable);

        // Only visited cells are known. A detour can reach new cells even inside the local radius.
        private int LocalIndex(IntVec3 cell) =>
            (cell.z - pawn.Position.z + RepositionRadius) * LocalWidth + cell.x - pawn.Position.x + RepositionRadius;

        public bool TryLocalPost(IntVec3 cell)
        {
            localPosts ??= new bool?[LocalWidth * LocalWidth];
            ref bool? result = ref localPosts[LocalIndex(cell)];
            if (result.HasValue)
                return false;
            result = Available(cell);
            return result.Value;
        }

        // Staging follows a failed firing search, so every tested, available cell had no shot.
        public bool? LocalResult(IntVec3 cell) =>
            localPosts != null && cell.DistanceToSquared(pawn.Position) <= RepositionRadius * RepositionRadius
                ? localPosts[LocalIndex(cell)] : null;

        public void ResetCover() => skippedCover = crossCover = false;

        public bool CanStep(IntVec3 cell)
        {
            if (!CanTraverse(pawn, map, cell, out var door))
            {
                BlockedByDoor |= door != null;
                return false;
            }
            if (crossCover || door != null || cell.StandableBy(map, pawn))
                return true;
            skippedCover = true;
            return false;
        }

        // Without a passable obstacle on the frontier, a second flood visits exactly the same cells.
        public bool RetryOverCover()
        {
            if (!skippedCover || crossCover)
                return false;
            crossCover = true;
            return true;
        }

        public IntVec3 Find(Predicate<IntVec3> inSearchArea, Predicate<IntVec3> isPost)
        {
            ResetCover();
            IntVec3 post = FindOnce(inSearchArea, isPost);
            return !post.IsValid && RetryOverCover() ? FindOnce(inSearchArea, isPost) : post;
        }

        public IntVec3 FindOnce(Predicate<IntVec3> inSearchArea, Predicate<IntVec3> isPost)
        {
            IntVec3 start = pawn.Position;
            var post = IntVec3.Invalid;
            map.floodFiller.FloodFill(start, cell => cell == start || (inSearchArea(cell) && CanStep(cell)),
                cell =>
                {
                    if (!isPost(cell))
                        return false;
                    post = cell;
                    return true;
                }, rememberParents: true);
            return post;
        }
    }

    internal static bool CanTraverseStandable(Pawn pawn, Map map, IntVec3 cell) =>
        CanTraverse(pawn, map, cell, out var door) && (door != null || cell.StandableBy(map, pawn));

    internal static bool CanTraverse(Pawn pawn, Map map, IntVec3 cell) =>
        CanTraverse(pawn, map, cell, out _);

    private static bool CanTraverse(Pawn pawn, Map map, IntVec3 cell, out Building_Door door)
    {
        door = null;
        if (!cell.WalkableBy(map, pawn))
            return false;
        door = cell.GetDoor(map);
        return door == null || (door.CanPhysicallyPass(pawn) && !door.IsForbiddenToPass(pawn));
    }

    internal static bool AvailablePost(Pawn pawn, IntVec3 cell) =>
        AvailablePost(pawn, cell, pawn.Map.GetComponent<AutoDraftMap>());

    internal static bool AvailablePost(Pawn pawn, IntVec3 cell, AutoDraftMap hazards)
    {
        bool? vulnerable = null;
        return AvailablePost(pawn, cell, hazards, ref vulnerable);
    }

    internal static bool AvailablePost(Pawn pawn, IntVec3 cell, AutoDraftMap hazards,
        ref bool? vulnerable, bool checkReservation = true)
    {
        Map map = pawn.Map;
        if (!cell.StandableBy(map, pawn) || cell.GetDoor(map) != null)
            return false;
        if (hazards?.IsCellHazardous(pawn, cell, ref vulnerable) == true)
            return false;
        if (checkReservation && !map.pawnDestinationReservationManager.CanReserve(cell, pawn, false))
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
        var hazards = pawn.Map.GetComponent<AutoDraftMap>();
        bool? vulnerable = null;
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
            if ((known && !canReach) || !AvailablePost(pawn, cell, hazards, ref vulnerable))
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
    private static List<Thing> RangedTargetsForReposition(Pawn pawn, Verb verb, bool canHold, Thing volleyTarget,
        out Thing currentHitTarget, out Thing nearestThreat)
    {
        float reach = verb.EffectiveRange + RepositionRadius;
        float maxDistance = reach * reach;
        bool skipBurning = verb.IsIncendiary_Ranged();
        List<Thing> targets = null;
        currentHitTarget = null;
        nearestThreat = null;
        int nearestDist = int.MaxValue;

        foreach (IAttackTarget candidate in pawn.Map.attackTargetsCache.GetPotentialTargetsFor(pawn))
        {
            Thing thing = candidate.Thing;
            if (currentHitTarget != null && thing != volleyTarget)
                continue;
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

            // Any valid shot keeps the current post. Only the last volley determines which cover to seek.
            if (canHold && verb.CanHitTargetFrom(pawn.Position, thing))
            {
                currentHitTarget = thing;
                if (volleyTarget == null || thing == volleyTarget)
                    return null;
                continue;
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
