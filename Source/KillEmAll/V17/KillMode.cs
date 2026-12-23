using RimWorld;
using Verse;
using Verse.AI;

namespace KillEmAll;

internal enum CombatOrder
{
    Off,
    Assault,
    Defend
}

internal static class KillMode
{
    internal static bool HasToggle(Pawn pawn)
    {
        return pawn.Faction?.IsPlayer == true && pawn.drafter != null && pawn.equipment != null &&
            (pawn.story == null || !pawn.WorkTagIsDisabled(WorkTags.Violent));
    }

    internal static bool CanUse(Pawn pawn) => !pawn.Dead && !pawn.Downed && HasToggle(pawn);

    internal static CombatOrder CurrentOrder(Pawn pawn) =>
        Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn)?.Order ?? CombatOrder.Off;

    internal static bool IsDefending(Pawn pawn) => CurrentOrder(pawn) == CombatOrder.Defend;

    internal static bool IsAssaulting(Pawn pawn) => CurrentOrder(pawn) == CombatOrder.Assault;

    internal static void Toggle(Pawn pawn)
    {
        CombatOrder previous = CurrentOrder(pawn);
        if (previous != CombatOrder.Off)
            pawn.Map?.GetComponent<AutoDraftMap>()?.NotifyRelease(pawn, manual: true);
        SetOrder(pawn, previous == CombatOrder.Assault ? CombatOrder.Off : CombatOrder.Assault);
    }

    internal static void SetOrder(Pawn pawn, CombatOrder order)
    {
        if (order != CombatOrder.Off && (!pawn.Drafted || !CanUse(pawn)))
        {
            return;
        }

        var store = Base.Instance.ExtendedDataStorage;
        var data = order == CombatOrder.Off ? store?.GetExistingDataFor(pawn) : store?.GetExtendedDataFor(pawn);
        if (data == null || data.Order == order)
        {
            return;
        }

        data.Order = order;
        pawn.Map?.GetComponent<AutoDraftMap>()?.SetSpawnedCombatant(pawn, data);
        if (pawn.Spawned && pawn.Drafted && !pawn.Dead)
        {
            pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, true);
        }
    }
}
