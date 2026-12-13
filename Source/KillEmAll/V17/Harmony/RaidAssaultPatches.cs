using HarmonyLib;
using Verse;
using Verse.AI.Group;

namespace KillEmAll.Harmony;

[HarmonyPatch(typeof(Lord), nameof(Lord.GotoToil))]
internal static class RaidAssaultTransition
{
    private static void Postfix(Lord __instance)
    {
        if (Base.Settings.RaidAssaultEnabled)
            __instance.Map.GetComponent<AutoDraftMap>()?.NotifyRaidToilChanged(__instance);
    }
}

[HarmonyPatch(typeof(LordManager), nameof(LordManager.RemoveLord))]
internal static class RaidAssaultRemoval
{
    private static void Postfix(Lord oldLord)
    {
        if (Base.Settings.RaidAssaultEnabled)
            oldLord.Map.GetComponent<AutoDraftMap>()?.NotifyRaidRemoved(oldLord);
    }
}

[HarmonyPatch(typeof(Map), nameof(Map.FinalizeLoading))]
internal static class AutoDraftLoad
{
    private static void Postfix(Map __instance)
    {
        var component = __instance.GetComponent<AutoDraftMap>();
        component?.RebuildEnrolledPawns();
        component?.RefreshRaidAssaults();
        component?.RebuildActiveHazards();
    }
}
