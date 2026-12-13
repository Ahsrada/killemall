using HarmonyLib;
using Verse;

namespace KillEmAll.Harmony
{
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.Discard))]
    internal static class Pawn_Discard
    {
        private static void Postfix(Pawn __instance)
        {
            Base.Instance?.ExtendedDataStorage?.DeleteExtendedDataFor(__instance);
        }
    }
}
