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

    private static bool IsVulnerableToToxGas(Pawn pawn, ref bool? vulnerable)
    {
        vulnerable ??= pawn?.RaceProps?.IsFlesh == true &&
            (GasUtility.IsAffectedByExposure(pawn) ||
             (pawn.GetStatValue(StatDefOf.ToxicResistance) < 1f &&
              pawn.GetStatValue(StatDefOf.ToxicEnvironmentResistance) < 1f));
        return vulnerable.Value;
    }

    private static bool IsPotentiallyDangerous(DamageDef damDef, GasType? postGas, float chanceToStartFire) =>
        (damDef != null && (damDef.harmsHealth || damDef == DamageDefOf.ToxGas || damDef == DamageDefOf.EMP)) ||
        postGas == GasType.ToxGas || chanceToStartFire > 0f;

    private static bool IsDangerousForPawn(Pawn pawn, DamageDef damDef, GasType? postGas, float chanceToStartFire,
        ref bool? vulnerable)
    {
        if ((damDef != null && damDef.harmsHealth) || chanceToStartFire > 0f)
            return true;
        if ((postGas == GasType.ToxGas || (damDef != null && damDef == DamageDefOf.ToxGas)) &&
            IsVulnerableToToxGas(pawn, ref vulnerable))
            return true;
        return damDef != null && damDef == DamageDefOf.EMP && pawn.RaceProps?.IsMechanoid == true;
    }

    internal void NotifyExplosiveLaunched(Projectile proj, IntVec3 destination, ProjectileProperties props)
    {
        if (!IsPotentiallyDangerous(props.damageDef, props.postExplosionGasType, props.explosionChanceToStartFire))
            return;

        IntVec3 center = destination.InBounds(map) ? destination : proj.usedTarget.Cell;
        activeExplosives[proj] = center;
        if (Base.Settings.EvadeHazards)
            QueuePawnsNearBlast(center, props.explosionRadius + 1f);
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
            QueuePawnsNearBlast(center, props.explosionRadius + 1f);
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
            QueuePawnsNearBlast(comp.parent.Position, radius + 1f);
    }

    internal void NotifyWickStopped(CompExplosive comp)
    {
        if (comp != null)
            activeWicks.Remove(comp);
    }

    internal void NotifyCellHazard(IntVec3 cell, bool isToxGas)
    {
        if (orderedSpawned.Count == 0 || !cell.InBounds(map))
            return;

        foreach (Thing thing in cell.GetThingList(map))
        {
            if (thing is Pawn pawn && orderedSpawned.ContainsKey(pawn) && CanReactToHazard(pawn) &&
                (!isToxGas || pawn.RaceProps?.IsFlesh == true))
                pendingHazardInterrupts.Add(pawn);
        }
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
        orderedSpawned.Clear();
        activeExplosives.Clear();
        activeWicks.Clear();
        pendingHazardInterrupts.Clear();
    }

    internal void TickHazards(int tick)
    {
        bool anyBlasts = activeExplosives.Count != 0 || activeWicks.Count != 0;
        if (!anyBlasts && orderedSpawned.Count == 0 && pendingHazardInterrupts.Count == 0)
            return;

        int scanPhase = tick % ActiveHazardScanInterval;
        bool scanBlasts = scanPhase == 0 && anyBlasts;
        if (scanBlasts)
        {
            PruneStaleHazards();
            scanBlasts = activeExplosives.Count != 0 || activeWicks.Count != 0;
        }

        if (orderedSpawned.Count == 0 || !Base.Settings.EvadeHazards)
        {
            pendingHazardInterrupts.Clear();
            return;
        }

        bool scanGas = scanPhase == map.uniqueID % ActiveHazardScanInterval && map.gasGrid.CalculateGasEffects;
        if (scanBlasts || scanGas)
            QueueExposedCombatants(tick, scanBlasts, scanGas);
        DrainHazardInterrupts(tick);
    }

    private void QueueExposedCombatants(int tick, bool scanBlasts, bool scanGas)
    {
        foreach (var (pawn, data) in orderedSpawned)
        {
            if (tick < data.NextHazardEvadeTick || !CanReactToHazard(pawn) ||
                (pendingHazardInterrupts.Count != 0 && pendingHazardInterrupts.Contains(pawn)))
                continue;

            // Gas can spread onto a pawn, and a pawn can enter gas between callbacks.
            IntVec3 cell = HazardCheckCell(pawn);
            if (!cell.InBounds(map))
                continue;

            bool? vulnerable = null;
            if ((scanGas && GasUtility.AnyGas(cell, map, GasType.ToxGas)) ||
                (scanBlasts && IsBlastHazardous(pawn, cell, ref vulnerable, checkPawnEffect: false)))
                pendingHazardInterrupts.Add(pawn);
        }
    }

    private void DrainHazardInterrupts(int tick)
    {
        if (pendingHazardInterrupts.Count == 0 || pendingHazardBuffer.Count != 0)
            return;

        pendingHazardBuffer.AddRange(pendingHazardInterrupts);
        pendingHazardInterrupts.Clear();

        try
        {
            foreach (Pawn pawn in pendingHazardBuffer)
            {
                if (!orderedSpawned.TryGetValue(pawn, out var data) || tick < data.NextHazardEvadeTick ||
                    !CanReactToHazard(pawn))
                    continue;

                bool evading = pawn.CurJob?.def == HazardJobDefOf.KEA_EvadeHazard;
                if (evading && !IsCellHazardous(pawn, HazardCheckCell(pawn)))
                    continue;

                // Search first: ending the job cancels the aim, which would keep a trapped pawn from ever firing.
                Job escape = JobGiver_EvadeHazard.FindEscapeJob(pawn, data, this);
                if (escape != null)
                {
                    // Start it directly. The think tree would spend a queued order before reaching the evasion node.
                    pawn.stances.CancelBusyStanceSoft();
                    pawn.jobs.StartJob(escape, JobCondition.InterruptForced, cancelBusyStances: false);
                }
                else if (evading)
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, true);
            }
        }
        finally
        {
            pendingHazardBuffer.Clear();
        }
    }

    private bool IsLiveProjectile(Projectile proj) => proj.Spawned && !proj.Destroyed && proj.Map == map;

    private bool IsLiveWick(CompExplosive comp) =>
        comp.wickStarted && comp.parent is { Spawned: true, Destroyed: false } parent && parent.Map == map;

    private void PruneStaleHazards()
    {
        foreach (var pair in activeExplosives)
            if (!IsLiveProjectile(pair.Key))
                staleExplosives.Add(pair.Key);
        foreach (Projectile proj in staleExplosives)
            activeExplosives.Remove(proj);
        staleExplosives.Clear();

        foreach (CompExplosive comp in activeWicks)
            if (!IsLiveWick(comp))
                staleWicks.Add(comp);
        foreach (CompExplosive comp in staleWicks)
            activeWicks.Remove(comp);
        staleWicks.Clear();
    }

    // A direct move order wins, and so does the vanilla reaction to being on fire, which mechanoids lack.
    private bool CanReactToHazard(Pawn pawn) =>
        pawn.Drafted && !pawn.Dead && !pawn.Downed && pawn.Faction?.IsPlayer == true && pawn.Spawned && pawn.Map == map &&
        !(pawn.CurJob is { playerForced: true } order && order.def == JobDefOf.Goto) &&
        (pawn.RaceProps?.IsMechanoid == true || !pawn.IsBurning());

    private static IntVec3 HazardCheckCell(Pawn pawn)
    {
        Job job = pawn.CurJob;
        return job != null && job.def == HazardJobDefOf.KEA_EvadeHazard ? job.targetA.Cell : pawn.Position;
    }

    private void QueuePawnsNearBlast(IntVec3 center, float safeRadius)
    {
        float safeRadiusSq = safeRadius * safeRadius;
        foreach (Pawn pawn in orderedSpawned.Keys)
        {
            if (!CanReactToHazard(pawn))
                continue;
            if (pawn.Position.DistanceToSquared(center) <= safeRadiusSq ||
                (pawn.CurJob is { } job && job.def == HazardJobDefOf.KEA_EvadeHazard &&
                 job.targetA.Cell.DistanceToSquared(center) <= safeRadiusSq))
                pendingHazardInterrupts.Add(pawn);
        }
    }

    internal bool IsCellHazardous(Pawn pawn, IntVec3 cell)
    {
        bool? vulnerable = null;
        return IsCellHazardous(pawn, cell, ref vulnerable);
    }

    internal bool IsCellHazardous(Pawn pawn, IntVec3 cell, ref bool? vulnerable)
    {
        if (!Base.Settings.EvadeHazards || !cell.InBounds(map))
            return false;

        if (FireUtility.ContainsStaticFire(cell, map))
            return true;

        if (GasUtility.AnyGas(cell, map, GasType.ToxGas) && IsVulnerableToToxGas(pawn, ref vulnerable))
            return true;

        return IsBlastHazardous(pawn, cell, ref vulnerable);
    }

    private bool IsBlastHazardous(Pawn pawn, IntVec3 cell, ref bool? vulnerable, bool checkPawnEffect = true)
    {
        if (activeExplosives.Count != 0)
        {
            foreach (var pair in activeExplosives)
            {
                Projectile proj = pair.Key;
                ProjectileProperties props = proj.def?.projectile;
                if (props == null)
                    continue;

                float safeRadius = props.explosionRadius + 1f;
                if (cell.DistanceToSquared(pair.Value) <= safeRadius * safeRadius && IsLiveProjectile(proj) &&
                    (!checkPawnEffect || IsDangerousForPawn(pawn, props.damageDef, props.postExplosionGasType,
                        props.explosionChanceToStartFire, ref vulnerable)))
                    return true;
            }
        }

        if (activeWicks.Count != 0)
        {
            foreach (CompExplosive comp in activeWicks)
            {
                if (!IsLiveWick(comp) || comp.props is not CompProperties_Explosive props)
                    continue;

                float safeRadius = comp.ExplosiveRadius() + 1f;
                if (cell.DistanceToSquared(comp.parent.Position) <= safeRadius * safeRadius &&
                    (!checkPawnEffect || IsDangerousForPawn(pawn, props.explosiveDamageType, props.postExplosionGasType,
                        props.chanceToStartFire, ref vulnerable)))
                    return true;
            }
        }

        return false;
    }
}
