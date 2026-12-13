using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace KillEmAll.Harmony;

[HarmonyPatch]
internal static class HomeAreaChanges
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        // Area.Set calls MarkDirty after a cell changes. Invert writes the whole grid directly.
        yield return AccessTools.DeclaredMethod(typeof(Area), "MarkDirty");
        yield return AccessTools.DeclaredMethod(typeof(Area), nameof(Area.Invert));
    }

    private static void Postfix(Area __instance)
    {
        if (__instance is Area_Home)
            __instance.Map.GetComponent<AutoDraftMap>()?.NotifyHomeAreaChanged();
    }
}
