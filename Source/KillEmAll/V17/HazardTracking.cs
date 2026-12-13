using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace KillEmAll;

public sealed partial class AutoDraftMap
{
    private static readonly AccessTools.FieldRef<Projectile, Vector3> ProjectileDestination =
        AccessTools.FieldRefAccess<Projectile, Vector3>("destination");
    private static readonly AccessTools.FieldRef<Projectile, int> ProjectileTicksToImpact =
        AccessTools.FieldRefAccess<Projectile, int>("ticksToImpact");

    private const int ActiveHazardScanInterval = 10;

    private readonly Dictionary<Projectile, IntVec3> activeExplosives = new();
    private readonly HashSet<CompExplosive> activeWicks = new();
    private readonly List<Projectile> staleExplosives = new();
    private readonly List<CompExplosive> staleWicks = new();
    private readonly HashSet<Pawn> pendingHazardInterrupts = new();
    private readonly List<Pawn> pendingHazardBuffer = new();

    internal static bool IsVulnerableToToxGas(Pawn pawn)
    {
        if (pawn?.RaceProps?.IsFlesh != true)
            return false;

        return StatDefOf.ToxicEnvironmentResistance == null ||
            pawn.GetStatValue(StatDefOf.ToxicEnvironmentResistance) < 1f;
    }

    private static bool IsPotentiallyDangerous(DamageDef damDef, GasType? postGas, float chanceToStartFire) =>
        (damDef != null && (damDef.harmsHealth || damDef == DamageDefOf.ToxGas || damDef == DamageDefOf.EMP)) ||
        postGas == GasType.ToxGas || chanceToStartFire > 0f;

    private static bool IsDangerousForPawn(Pawn pawn, DamageDef damDef, GasType? postGas, float chanceToStartFire)
    {
        if ((damDef != null && damDef.harmsHealth) || chanceToStartFire > 0f)
            return true;
        if ((damDef == DamageDefOf.ToxGas || postGas == GasType.ToxGas) && IsVulnerableToToxGas(pawn))
            return true;
        return damDef == DamageDefOf.EMP && pawn.RaceProps?.IsMechanoid == true;
    }

    internal void NotifyExplosiveLaunched(Projectile proj, IntVec3 destination)
    {
        if (proj?.def?.projectile is not { explosionRadius: > 0f } props ||
            !IsPotentiallyDangerous(props.damageDef, props.postExplosionGasType, props.explosionChanceToStartFire))
            return;

        IntVec3 center = destination.InBounds(map) ? destination : proj.usedTarget.Cell;
        activeExplosives[proj] = center;
        if (Base.Settings.EvadeHazards)
            InterruptAffectedPawns(center, props.explosionRadius + 1f, props.damageDef,
                props.postExplosionGasType, props.explosionChanceToStartFire);
    }

    internal void NotifyExplosiveImpacted(Projectile_Explosive proj)
    {
        if (proj == null)
            return;
        if (proj.Destroyed || !proj.Spawned)
        {
            activeExplosives.Remove(proj);
            return;
        }

        if (proj.def?.projectile is not { explosionRadius: > 0f } props ||
            !IsPotentiallyDangerous(props.damageDef, props.postExplosionGasType, props.explosionChanceToStartFire))
            return;

        IntVec3 center = proj.Position;
        activeExplosives[proj] = center;
        if (Base.Settings.EvadeHazards)
            InterruptAffectedPawns(center, props.explosionRadius + 1f, props.damageDef,
                props.postExplosionGasType, props.explosionChanceToStartFire);
    }

    internal void NotifyExplosiveRemoved(Projectile proj)
    {
        if (proj != null)
            activeExplosives.Remove(proj);
    }

    internal void NotifyWickStarted(CompExplosive comp)
    {
        if (comp?.parent == null || !comp.wickStarted)
            return;

        float radius = comp.ExplosiveRadius();
        if (radius <= 0f || comp.props is not CompProperties_Explosive props ||
            !IsPotentiallyDangerous(props.explosiveDamageType, props.postExplosionGasType, props.chanceToStartFire))
            return;

        activeWicks.Add(comp);
        if (Base.Settings.EvadeHazards)
            InterruptAffectedPawns(comp.parent.Position, radius + 1f, props.explosiveDamageType,
                props.postExplosionGasType, props.chanceToStartFire);
    }

    internal void NotifyWickStopped(CompExplosive comp)
    {
        if (comp != null)
            activeWicks.Remove(comp);
    }

    internal void NotifyCellHazard(IntVec3 cell, bool isToxGas)
    {
        if (!Base.Settings.EvadeHazards || !cell.InBounds(map))
            return;

        foreach (Thing thing in cell.GetThingList(map))
        {
            if (thing is Pawn pawn && ShouldInterruptForHazard(pawn) && (!isToxGas || IsVulnerableToToxGas(pawn)))
                pendingHazardInterrupts.Add(pawn);
        }
    }

    internal void NotifyPawnInToxGas(Pawn pawn)
    {
        if (!Base.Settings.EvadeHazards || !ShouldInterruptForHazard(pawn) || !IsVulnerableToToxGas(pawn))
            return;

        if (GasUtility.AnyGas(pawn.Position, map, GasType.ToxGas))
            pendingHazardInterrupts.Add(pawn);
    }

    internal void RebuildActiveHazards()
    {
        activeExplosives.Clear();
        foreach (Thing thing in map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile))
        {
            if (thing is Projectile proj && !proj.Destroyed && proj.Spawned &&
                proj.def?.projectile is { explosionRadius: > 0f } props &&
                IsPotentiallyDangerous(props.damageDef, props.postExplosionGasType, props.explosionChanceToStartFire))
            {
                activeExplosives[proj] = proj is Projectile_Explosive && ProjectileTicksToImpact(proj) <= 0
                    ? proj.Position
                    : IntVec3.FromVector3(ProjectileDestination(proj));
            }
        }
    }

    private void ClearHazards()
    {
        activeExplosives.Clear();
        activeWicks.Clear();
        pendingHazardInterrupts.Clear();
    }

    internal void TickHazards(int tick)
    {
        if (!Base.Settings.EvadeHazards)
        {
            pendingHazardInterrupts.Clear();
            return;
        }

        if ((activeExplosives.Count != 0 || activeWicks.Count != 0) && tick % ActiveHazardScanInterval == 0)
        {
            foreach (Pawn pawn in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (ShouldInterruptForHazard(pawn) && IsCellHazardous(pawn, pawn.Position))
                    pendingHazardInterrupts.Add(pawn);
            }
        }

        if (pendingHazardInterrupts.Count == 0)
            return;

        pendingHazardBuffer.Clear();
        foreach (Pawn pawn in pendingHazardInterrupts)
            pendingHazardBuffer.Add(pawn);
        pendingHazardInterrupts.Clear();

        for (int i = 0; i < pendingHazardBuffer.Count; i++)
        {
            Pawn pawn = pendingHazardBuffer[i];
            if (!ShouldInterruptForHazard(pawn))
                continue;

            bool atRisk = pawn.CurJob?.def == HazardJobDefOf.KEA_EvadeHazard
                ? IsCellHazardous(pawn, pawn.CurJob.targetA.Cell)
                : IsCellHazardous(pawn, pawn.Position);
            if (!atRisk)
                continue;

            if (Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn) is { } data &&
                GenTicks.TicksGame < data.NextHazardEvadeTick)
                continue;

            pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, true);
        }
        pendingHazardBuffer.Clear();
    }

    private bool ShouldInterruptForHazard(Pawn pawn) =>
        pawn != null && pawn.Spawned && pawn.Map == map && pawn.Drafted && !pawn.Dead && !pawn.Downed &&
        KillMode.CurrentOrder(pawn) != CombatOrder.Off;

    private void InterruptAffectedPawns(IntVec3 center, float safeRadius, DamageDef damDef, GasType? postGas,
        float chanceToStartFire)
    {
        float safeRadiusSq = safeRadius * safeRadius;
        foreach (Pawn pawn in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
        {
            if (!ShouldInterruptForHazard(pawn) || !IsDangerousForPawn(pawn, damDef, postGas, chanceToStartFire))
                continue;

            bool atRisk = pawn.Position.DistanceToSquared(center) <= safeRadiusSq ||
                (pawn.CurJob?.def == HazardJobDefOf.KEA_EvadeHazard &&
                 pawn.CurJob.targetA.Cell.DistanceToSquared(center) <= safeRadiusSq);
            if (atRisk)
                pendingHazardInterrupts.Add(pawn);
        }
    }

    internal bool IsCellHazardous(Pawn pawn, IntVec3 cell)
    {
        if (!Base.Settings.EvadeHazards || !cell.InBounds(map))
            return false;

        if (FireUtility.ContainsStaticFire(cell, map))
            return true;

        if (GasUtility.AnyGas(cell, map, GasType.ToxGas) && IsVulnerableToToxGas(pawn))
            return true;

        if (activeExplosives.Count != 0)
        {
            staleExplosives.Clear();
            foreach (var pair in activeExplosives)
            {
                Projectile proj = pair.Key;
                if (proj == null || !proj.Spawned || proj.Destroyed)
                {
                    staleExplosives.Add(proj);
                    continue;
                }

                ProjectileProperties props = proj.def?.projectile;
                if (props == null || !IsDangerousForPawn(pawn, props.damageDef, props.postExplosionGasType,
                        props.explosionChanceToStartFire))
                    continue;

                float safeRadius = props.explosionRadius + 1f;
                if (cell.DistanceToSquared(pair.Value) <= safeRadius * safeRadius)
                {
                    for (int i = 0; i < staleExplosives.Count; i++)
                        activeExplosives.Remove(staleExplosives[i]);
                    return true;
                }
            }
            for (int i = 0; i < staleExplosives.Count; i++)
                activeExplosives.Remove(staleExplosives[i]);
        }

        if (activeWicks.Count != 0)
        {
            staleWicks.Clear();
            foreach (CompExplosive comp in activeWicks)
            {
                if (comp?.parent == null || !comp.parent.Spawned || comp.parent.Destroyed || !comp.wickStarted)
                {
                    staleWicks.Add(comp);
                    continue;
                }

                if (comp.props is not CompProperties_Explosive props ||
                    !IsDangerousForPawn(pawn, props.explosiveDamageType, props.postExplosionGasType,
                        props.chanceToStartFire))
                    continue;

                float safeRadius = comp.ExplosiveRadius() + 1f;
                if (cell.DistanceToSquared(comp.parent.Position) <= safeRadius * safeRadius)
                {
                    for (int i = 0; i < staleWicks.Count; i++)
                        activeWicks.Remove(staleWicks[i]);
                    return true;
                }
            }
            for (int i = 0; i < staleWicks.Count; i++)
                activeWicks.Remove(staleWicks[i]);
        }

        return false;
    }
}
