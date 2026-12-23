using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

internal static class DefenseTactics
{
    internal const int MaxStageCells = 1000;
    internal const float GoodCoverThreshold = 0.45f;
    internal const float MinCoverUpgrade = 0.25f;
    internal const float MinRangedStageImprovement = 6.0f;
    internal const float MinMeleeStageImprovement = 1.5f;
    private const int ApproachLeadSteps = 14;
    private const int ApproachCacheTicks = 180;
    private const int ApproachCacheDistSq = 64;

    internal static IntVec3 ResolveApproachPosition(Pawn pawn, Area area, Thing threat)
    {
        Map map = pawn.Map;
        IntVec3 threatPos = threat.Position;
        if (area[threatPos] || GenSight.LineOfSight(pawn.Position, threatPos, map))
            return threatPos;

        if (threat is Pawn enemy && enemy.pather?.curPath is { Found: true } curPath &&
            curPath.NodesReversed is { Count: >= 2 } curNodes)
        {
            int maxIndex = Math.Min(curNodes.Count - 1, curPath.NodesLeftCount - 1);
            IntVec3 fromCur = ExtractApproachPoint(curNodes, maxIndex, area, map);
            if (fromCur.IsValid)
                return fromCur;
        }

        AutoDraftMap mapComp = map.GetComponent<AutoDraftMap>();
        int ticks = GenTicks.TicksGame;
        if (mapComp?.ApproachesFor(area) is { } cached)
        {
            for (int i = cached.Count - 1; i >= 0; i--)
            {
                AutoDraftMap.CachedApproach entry = cached[i];
                if (ticks < entry.Tick)
                {
                    mapComp.ClearApproachCache();
                    break;
                }
                if (entry.Tick >= 0 && ticks - entry.Tick < ApproachCacheTicks &&
                    threatPos.DistanceToSquared(entry.ThreatCell) <= ApproachCacheDistSq)
                    return entry.Point;
            }
        }

        IntVec3 approach = threatPos;
        if (map.pathFinder != null)
        {
            using PawnPath path = map.pathFinder.FindPathNow(threatPos, pawn.Position,
                TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly));
            if (path is { Found: true } && path.NodesReversed is { Count: >= 2 } nodes)
            {
                IntVec3 extracted = ExtractApproachPoint(nodes, nodes.Count - 1, area, map);
                if (extracted.IsValid)
                    approach = extracted;
            }
        }

        mapComp?.CacheApproach(area, threatPos, approach, ticks);
        return approach;
    }

    private static IntVec3 ExtractApproachPoint(List<IntVec3> nodesReversed, int maxIndex, Area area, Map map)
    {
        if (nodesReversed == null || maxIndex < 1 || !area[nodesReversed[0]])
            return IntVec3.Invalid;

        int exitIdx = -1;
        for (int i = 1; i <= maxIndex; i++)
        {
            if (!area[nodesReversed[i]])
            {
                exitIdx = i;
                break;
            }
        }
        if (exitIdx < 0)
            return IntVec3.Invalid;

        IntVec3 entryOutside = nodesReversed[exitIdx];
        IntVec3 approach = entryOutside;
        int limit = Math.Min(maxIndex, exitIdx + ApproachLeadSteps);
        for (int i = exitIdx + 1; i <= limit; i++)
        {
            if (!GenSight.LineOfSight(entryOutside, nodesReversed[i], map))
                break;
            approach = nodesReversed[i];
        }
        return approach;
    }

    internal static Thing FindNearestThreat(Pawn pawn, bool skipBurning)
    {
        Map map = pawn.Map;
        Thing nearest = null;
        int bestDistSq = int.MaxValue;
        foreach (IAttackTarget candidate in map.attackTargetsCache.GetPotentialTargetsFor(pawn))
        {
            if (candidate.Thing is not { } thing || thing.Map != map ||
                !JobGiver_DefendArea.CanTarget(pawn, candidate, skipBurning))
                continue;

            int distSq = pawn.Position.DistanceToSquared(thing.Position);
            if (distSq >= bestDistSq)
                continue;

            bestDistSq = distSq;
            nearest = thing;
        }
        return nearest;
    }

    private static float IdealRangedDistance(float maxRange, float minRange)
    {
        float fraction = maxRange >= 34f ? 0.82f : maxRange >= 24f ? 0.72f : 0.60f;
        return Math.Min(maxRange, Math.Max(minRange + 2f, maxRange * fraction));
    }

    internal static Pawn MeleeAttacker(Pawn victim)
    {
        Pawn attacker = victim.mindState?.meleeThreat;
        if (attacker == null || attacker.Map != victim.Map || !victim.mindState.MeleeThreatStillThreat ||
            !victim.HostileTo(attacker) || !ReachabilityImmediate.CanReachImmediate(attacker, victim, PathEndMode.Touch))
            return null;

        // The vanilla threat record can outlive a change of melee target.
        Job attack = attacker.CurJob;
        return attack?.def == JobDefOf.AttackMelee && attack.targetA.Thing != victim ? null : attacker;
    }

    internal static bool InMeleeWithAlly(Pawn shooter, Thing target)
    {
        if (target is not Pawn enemy)
            return false;

        Job attack = enemy.CurJob;
        if (attack?.def == JobDefOf.AttackMelee && attack.targetA.Thing is Pawn victim &&
            victim != shooter && victim.Map == shooter.Map && !victim.Dead && !victim.Downed &&
            !shooter.HostileTo(victim) && ReachabilityImmediate.CanReachImmediate(enemy, victim, PathEndMode.Touch))
            return true;

        Pawn attacker = MeleeAttacker(enemy);
        return attacker != null && attacker != shooter && !shooter.HostileTo(attacker);
    }

    internal static bool HasFiringLaneToward(Map map, IntVec3 cell, IntVec3 threatPos, float effectiveRange)
    {
        if (cell == threatPos)
            return true;

        int dx = threatPos.x - cell.x;
        int dz = threatPos.z - cell.z;
        float dist = (float)Math.Sqrt(dx * dx + dz * dz);
        float probeDist = Math.Min(dist, Math.Max(4f, effectiveRange * 0.75f));
        float scale = probeDist / dist;
        int px = Math.Clamp((int)Math.Round(cell.x + dx * scale), 0, map.Size.x - 1);
        int pz = Math.Clamp((int)Math.Round(cell.z + dz * scale), 0, map.Size.z - 1);
        var probe = new IntVec3(px, 0, pz);

        if (GenSight.LineOfSight(cell, probe, map))
            return true;

        bool adjacentFullWall = false;
        foreach (IntVec3 offset in GenAdj.CardinalDirections)
        {
            IntVec3 neighbor = cell + offset;
            if (neighbor.InBounds(map) && neighbor.GetEdifice(map)?.def.Fillage == FillCategory.Full)
            {
                adjacentFullWall = true;
                break;
            }
        }
        if (!adjacentFullWall)
            return false;

        foreach (IntVec3 offset in GenAdj.CardinalDirections)
        {
            IntVec3 lean = cell + offset;
            if (lean.InBounds(map) && lean.GetEdifice(map)?.def.Fillage != FillCategory.Full &&
                GenSight.LineOfSight(lean, probe, map))
                return true;
        }
        return false;
    }

    internal static float ScoreRangedPost(Pawn pawn, Verb verb, IntVec3 cell, IntVec3 threatPos,
        bool canShootTarget, bool hasFiringLane, float? range = null, float? coverChance = null)
    {
        float cover = coverChance ?? CoverUtility.CalculateOverallBlockChance(cell, threatPos, pawn.Map);
        float dist = (float)Math.Sqrt(cell.DistanceToSquared(threatPos));
        float maxRange = Math.Max(range ?? verb.EffectiveRange, 1f);
        float minRange = verb.verbProps?.minRange ?? 0f;
        float idealRange = IdealRangedDistance(maxRange, minRange);
        float travel = (float)Math.Sqrt(cell.DistanceToSquared(pawn.Position));

        float score = cover * (canShootTarget || hasFiringLane ? 40f : 6f);
        if (canShootTarget)
            score += 25f;
        else if (hasFiringLane)
            score += 8f;

        if (dist <= maxRange)
        {
            score += (1f - Math.Abs(dist - idealRange) / maxRange) * 16f;
            if (dist < minRange)
                score -= 30f;
        }
        else
        {
            float urgency = maxRange < 24f ? 0.65f : maxRange < 34f ? 0.40f : 0.20f;
            score -= Math.Min(dist - maxRange, 60f) * urgency;
        }

        score -= travel * 0.25f;
        return score;
    }

    internal static List<IntVec3> FriendlyRangedDefenders(Pawn pawn)
    {
        if (pawn.Faction == null)
            return null;

        Map map = pawn.Map;
        List<IntVec3> allies = null;
        foreach (Pawn other in map.GetComponent<AutoDraftMap>().ActiveCombatants)
        {
            if (other == pawn || other.Faction != pawn.Faction || !other.Spawned || other.Map != map || !other.Drafted ||
                other.Downed || other.Dead || !KillMode.IsDefending(other) ||
                other.CurrentEffectiveVerb is not { IsMeleeAttack: false })
                continue;

            allies ??= new List<IntVec3>();
            allies.Add(other.Position);
        }
        return allies;
    }

    internal static bool HasWallCornerAmbush(Pawn pawn, Map map, IntVec3 cell)
    {
        bool hasWall = false;
        bool hasOpenNeighbor = false;
        foreach (IntVec3 offset in GenAdj.CardinalDirections)
        {
            IntVec3 neighbor = cell + offset;
            if (!neighbor.InBounds(map))
                continue;

            if (neighbor.GetEdifice(map)?.def.Fillage == FillCategory.Full)
                hasWall = true;
            else if (neighbor.WalkableBy(map, pawn))
                hasOpenNeighbor = true;

            if (hasWall && hasOpenNeighbor)
                return true;
        }
        return false;
    }

    internal static bool InFriendlyFiringLane(IntVec3 cell, IntVec3 threatPos, List<IntVec3> rangedAllies)
    {
        if (rangedAllies == null)
            return false;

        foreach (IntVec3 ally in rangedAllies)
        {
            if (ally.DistanceToSquared(cell) <= 25)
                continue;

            float abx = threatPos.x - ally.x;
            float abz = threatPos.z - ally.z;
            float abLenSq = abx * abx + abz * abz;
            if (abLenSq < 1f)
                continue;

            float acx = cell.x - ally.x;
            float acz = cell.z - ally.z;
            float dot = acx * abx + acz * abz;
            if (dot <= 0f || dot >= abLenSq)
                continue;

            float perpSq = acx * acx + acz * acz - (dot * dot) / abLenSq;
            if (perpSq <= 2.25f)
                return true;
        }
        return false;
    }

    internal static float ScoreMeleePost(Pawn pawn, IntVec3 cell, IntVec3 threatPos, List<IntVec3> rangedAllies,
        float best = float.NegativeInfinity)
    {
        Map map = pawn.Map;
        float dist = (float)Math.Sqrt(cell.DistanceToSquared(threatPos));
        float cover = CoverUtility.CalculateOverallBlockChance(cell, threatPos, map);
        float travel = (float)Math.Sqrt(cell.DistanceToSquared(pawn.Position));
        bool hasApproachLane = HasFiringLaneToward(map, cell, threatPos, 10f);

        float score = -dist * 1.2f + cover * (hasApproachLane ? 18f : 3f) - travel * 0.15f;
        if (hasApproachLane)
        {
            score += 6f;
            if (cover > 0f && HasWallCornerAmbush(pawn, map, cell))
                score += 8f;
        }
        // Apply the penalty only when the candidate can improve the current best score.
        if (score > best && InFriendlyFiringLane(cell, threatPos, rangedAllies))
            score -= 14f;
        return score;
    }
}
