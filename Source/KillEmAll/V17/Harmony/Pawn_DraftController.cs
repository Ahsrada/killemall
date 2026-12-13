using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace KillEmAll.Harmony;

[HarmonyPatch]
internal static class DraftCommandInput
{
    [ThreadStatic] internal static bool Active;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(Command_Toggle), nameof(Command_Toggle.ProcessInput));
        yield return AccessTools.DeclaredMethod(typeof(Command_Toggle), nameof(Command_Toggle.InheritInteractionsFrom));
    }

    private static void Prefix(Command_Toggle __instance, out bool __state)
    {
        __state = Active;
        Active |= __instance.hotKey == KeyBindingDefOf.Command_ColonistDraft;
    }

    private static void Finalizer(bool __state) => Active = __state;
}

[DefOf]
public static class KillEmAllKeyBindingDefOf
{
    public static KeyBindingDef KEA_ToggleKillMode;

    static KillEmAllKeyBindingDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(KillEmAllKeyBindingDefOf));
}

[HarmonyPatch(typeof(Pawn_DraftController), nameof(Pawn_DraftController.Drafted), MethodType.Setter)]
internal static class Pawn_DraftController_set_Drafted
{
    private static void Prefix(Pawn_DraftController __instance, out bool __state) => __state = __instance.Drafted;

    private static void Postfix(Pawn_DraftController __instance, bool __state)
    {
        if (__instance.Drafted)
            return;

        Pawn pawn = __instance.pawn;
        if (__state)
            pawn.Map?.GetComponent<AutoDraftMap>()?.NotifyRelease(pawn, DraftCommandInput.Active);
        KillMode.SetOrder(pawn, CombatOrder.Off);
    }
}

[HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup))]
internal static class Pawn_SpawnSetup
{
    private static void Postfix(Pawn __instance) => AutoDraftMap.NotifyPawnSpawned(__instance);
}

[HarmonyPatch(typeof(Pawn), nameof(Pawn.DeSpawn))]
internal static class Pawn_DeSpawn
{
    private static void Prefix(Pawn __instance, out AutoDraftMap __state) =>
        __state = __instance.Map?.GetComponent<AutoDraftMap>();

    private static void Postfix(Pawn __instance, AutoDraftMap __state)
    {
        __state?.NotifyPawnDespawned(__instance);
        if (!__instance.Spawned)
            KillMode.SetOrder(__instance, CombatOrder.Off);
    }
}

[HarmonyPatch(typeof(Pawn_DraftController), "GetGizmos")]
internal static class Pawn_DraftController_GetGizmos
{
    private static readonly CachedTexture AutoDraftIcon = new("UI/KillEmAll_Gizmo_AutoDraft");
    private static readonly CachedTexture CombatIcon = new("UI/KillEmAll_Gizmo_Ranged");

    private static void Postfix(Pawn_DraftController __instance, ref IEnumerable<Gizmo> __result)
    {
        Pawn pawn = __instance.pawn;
        if (!KillMode.HasToggle(pawn))
        {
            return;
        }

        if (Base.Settings.AutoDraftEnabled && pawn.IsColonist)
        {
            __result = __result.Append(new Command_Toggle
            {
                defaultLabel = "KEA_AutoDraft_Label".Translate(),
                defaultDesc = "KEA_AutoDraft_Description".Translate(),
                icon = AutoDraftIcon.Texture,
                isActive = () => AutoDraftMap.IsEnrolled(pawn),
                toggleAction = () => AutoDraftMap.SetEnrolled(pawn, !AutoDraftMap.IsEnrolled(pawn))
            });
        }

        if (!pawn.Drafted)
        {
            return;
        }

        bool defending = KillMode.IsDefending(pawn);
        __result = __result.Append(new CombatCommand(defending)
        {
            defaultLabel = "KEA_Gizmo_Toggle_Label".Translate(),
            defaultDesc = defending ? "KEA_Gizmo_Defending_Description".Translate() : "KEA_Gizmo_Toggle_Description".Translate(),
            icon = CombatIcon.Texture,
            hotKey = KillEmAllKeyBindingDefOf.KEA_ToggleKillMode,
            // The gizmo grid gives the first command using a key priority.
            Order = 1f,
            isActive = () => KillMode.IsAssaulting(pawn),
            toggleAction = () => KillMode.Toggle(pawn),
            activateIfAmbiguous = true,
            Disabled = pawn.Downed,
            disabledReason = pawn.Downed ? "KEA_Reason_Downed".Translate() : null
        });
    }

    private sealed class CombatCommand(bool defending) : Command_Toggle
    {
        public override string TopRightLabel => defending ? "KEA_Settings_Defend".Translate().ToString() : base.TopRightLabel;
    }
}
