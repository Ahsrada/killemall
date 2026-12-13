using HarmonyLib;
using RimWorld;
using KillEmAll.Storage;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using Verse.AI;

namespace KillEmAll.Harmony
{
    [HarmonyPatch(typeof(Pawn_DraftController), "set_Drafted")]
    public static class Pawn_DraftController_set_Drafted
    {
        public static void Postfix(Pawn_DraftController __instance)
        {
            if (!__instance.Drafted)
            {
                ExtendedPawnData pawnData = Base.Instance.ExtendedDataStorage?.GetExistingDataFor(__instance.pawn);
                if (pawnData != null)
                    pawnData.KEA_enabled = false;
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_DraftController), "GetGizmos")]
    public static class Pawn_DraftController_GetGizmos
    {
        public static void Postfix(ref IEnumerable<Gizmo> __result, Pawn_DraftController __instance)
        {
            List<Gizmo> gizmoList = __result.ToList();
            bool isPlayerPawn = __instance.pawn.Faction != null && __instance.pawn.Faction.IsPlayer;

            if (isPlayerPawn && __instance.pawn.equipment != null && __instance.pawn.Drafted && (__instance.pawn.story == null || !__instance.pawn.WorkTagIsDisabled(WorkTags.Violent)))
            {
                bool melee = __instance.pawn.equipment.Primary == null || __instance.pawn.equipment.Primary.def.IsMeleeWeapon;
                gizmoList.Add(CreateGizmo_KillMode(__instance, melee ? "Melee" : "Ranged"));
            }
            __result = gizmoList;
        }

        private static Gizmo CreateGizmo_KillMode(Pawn_DraftController __instance, string kind)
        {
            ExtendedPawnData pawnData = Base.Instance.ExtendedDataStorage.GetExtendedDataFor(__instance.pawn);
            return new Command_Toggle
            {
                defaultLabel = ("KEA_Gizmo_" + kind + "_Label").Translate(),
                defaultDesc = ("KEA_Gizmo_" + kind + "_Description").Translate(),
                hotKey = KeyBindingDefOf.Command_ItemForbid,
                Disabled = __instance.pawn.Downed,
                disabledReason = "KEA_Reason_Downed".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/KillEmAll_Gizmo_" + kind, true),
                isActive = () => pawnData.KEA_enabled,
                toggleAction = () =>
                {
                    pawnData.KEA_enabled = !pawnData.KEA_enabled;
                    __instance.pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, true);
                }
            };
        }
    }
}
