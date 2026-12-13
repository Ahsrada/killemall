using HarmonyLib;
using RimWorld;
using Verse;

namespace KillEmAll.Harmony;

[HarmonyPatch(typeof(JobGiver_ReactToCloseMeleeThreat), "TryGiveJob")]
internal static class DefenseMeleeReaction
{
    // This vanilla node runs before queued orders and can start a moving melee attack.
    // The defense jobs choose where a defender can engage adjacent threats.
    private static bool Prefix(Pawn pawn)
    {
        if (pawn.mindState.meleeThreat == null || !pawn.Drafted)
            return true;

        CombatOrder order = KillMode.CurrentOrder(pawn);
        if (order == CombatOrder.Off)
            return true;
        if (order == CombatOrder.Defend)
            return false;

        return pawn.Map?.GetComponent<AutoDraftMap>()?.IsCellHazardous(pawn, pawn.Position) != true;
    }
}
