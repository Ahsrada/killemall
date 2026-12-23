using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace KillEmAll.Harmony;

[HarmonyPatch]
internal static class ExplosiveLaunchPatch
{
    private static MethodBase TargetMethod() =>
        typeof(Projectile).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.Name == nameof(Projectile.Launch))
            .OrderByDescending(m => m.GetParameters().Length)
            .First();

    private static void Postfix(Projectile __instance, Vector3 ___destination)
    {
        if (__instance.def?.projectile is { explosionRadius: > 0f } props)
            __instance.Map?.GetComponent<AutoDraftMap>()?.NotifyExplosiveLaunched(__instance, IntVec3.FromVector3(___destination), props);
    }
}

[HarmonyPatch(typeof(Projectile_Explosive), "Impact")]
internal static class ExplosiveImpactPatch
{
    private static void Prefix(Projectile_Explosive __instance, out Map __state) =>
        __state = __instance.Map;

    private static void Postfix(Projectile_Explosive __instance, Map __state) =>
        (__instance.Map ?? __state)?.GetComponent<AutoDraftMap>()?.NotifyExplosiveImpacted(__instance);
}

[HarmonyPatch(typeof(Projectile_Explosive), "Explode")]
internal static class ExplosiveDetonatePatch
{
    private static void Prefix(Projectile_Explosive __instance, out Map __state) =>
        __state = __instance.Map;

    private static void Postfix(Projectile_Explosive __instance, Map __state) =>
        __state?.GetComponent<AutoDraftMap>()?.NotifyExplosiveRemoved(__instance);
}

[HarmonyPatch(typeof(Fire), nameof(Fire.SpawnSetup))]
internal static class FireSpawnHazardPatch
{
    private static void Postfix(Fire __instance, Map map, bool respawningAfterLoad)
    {
        if (!respawningAfterLoad && __instance.parent == null && Base.Settings.EvadeHazards)
            map?.GetComponent<AutoDraftMap>()?.NotifyCellHazard(__instance.Position, isToxGas: false);
    }
}

[HarmonyPatch(typeof(CompExplosive), nameof(CompExplosive.StartWick))]
internal static class CompExplosiveStartWickPatch
{
    private static void Postfix(CompExplosive __instance) =>
        __instance.parent?.Map?.GetComponent<AutoDraftMap>()?.NotifyWickStarted(__instance);
}

[HarmonyPatch(typeof(CompExplosive), nameof(CompExplosive.PostSpawnSetup))]
internal static class CompExplosiveSpawnPatch
{
    private static void Postfix(CompExplosive __instance, bool respawningAfterLoad)
    {
        if (respawningAfterLoad && __instance.wickStarted)
            __instance.parent?.Map?.GetComponent<AutoDraftMap>()?.NotifyWickStarted(__instance);
    }
}

[HarmonyPatch(typeof(CompExplosive), nameof(CompExplosive.StopWick))]
internal static class CompExplosiveStopWickPatch
{
    private static void Postfix(CompExplosive __instance) =>
        __instance.parent?.Map?.GetComponent<AutoDraftMap>()?.NotifyWickStopped(__instance);
}

[HarmonyPatch(typeof(CompExplosive), "Detonate")]
internal static class CompExplosiveDetonatePatch
{
    private static void Postfix(CompExplosive __instance, Map map) =>
        map?.GetComponent<AutoDraftMap>()?.NotifyWickStopped(__instance);
}

[HarmonyPatch(typeof(CompExplosive), nameof(CompExplosive.PostDeSpawn))]
internal static class CompExplosiveDeSpawnPatch
{
    private static void Postfix(CompExplosive __instance, Map map) =>
        map?.GetComponent<AutoDraftMap>()?.NotifyWickStopped(__instance);
}

[HarmonyPatch(typeof(GasGrid), nameof(GasGrid.AddGas))]
internal static class ToxGasAddPatch
{
    private static void Postfix(Map ___map, IntVec3 cell, GasType gasType, int amount)
    {
        if (gasType == GasType.ToxGas && amount > 0 && Base.Settings.EvadeHazards)
            ___map?.GetComponent<AutoDraftMap>()?.NotifyCellHazard(cell, isToxGas: true);
    }
}

// Vanilla diffusion and dissipation use the integer-index overload.
[HarmonyPatch(typeof(GasGrid), nameof(GasGrid.SetDirect),
    new[] { typeof(IntVec3), typeof(byte), typeof(byte), typeof(byte), typeof(byte) })]
internal static class DirectToxGasPatch
{
    private static void Postfix(GasGrid __instance, Map ___map, IntVec3 c, byte toxic)
    {
        if (toxic > 0 && !__instance.CalculateGasEffects && Base.Settings.EvadeHazards)
            ___map?.GetComponent<AutoDraftMap>()?.NotifyCellHazard(c, isToxGas: true);
    }
}
