using HarmonyLib;
using RimWorld;
using Verse;

namespace KillEmAll.Harmony;

[HarmonyPatch(typeof(Verb_MeleeAttack), "TryCastShot")]
internal static class DefenderMeleeContact
{
    private static void Postfix(Verb_MeleeAttack __instance)
    {
        if (__instance.CurrentTarget.Thing is not Pawn { Spawned: true, Drafted: true, Dead: false, Downed: false } defender ||
            defender.CurJob is not { playerForced: false, jobGiver: JobGiver_DefendArea } job ||
            job.def != JobDefOf.Wait_Combat || defender.mindState.meleeThreat != __instance.CasterPawn ||
            defender.mindState.lastMeleeThreatHarmTick != GenTicks.TicksGame)
            return;

        // Re-evaluate a combat wait on the swing, including a miss, without interrupting a player order.
        defender.jobs.CheckForJobOverride(0f, ignoreQueue: false);
    }
}
