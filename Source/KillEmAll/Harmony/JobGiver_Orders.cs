using HarmonyLib;
using Verse;
using Verse.AI;

namespace KillEmAll.Harmony
{
    [HarmonyPatch(typeof(JobGiver_Orders), "TryGiveJob")]
    static class JobGiver_Orders_TryGiveJob
    {
        static void Postfix(Pawn pawn, Job __result)
        {
            if (__result != null && Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn)?.KEA_enabled == true)
            {
                __result.expiryInterval = 60;
            }
        }
    }
}
