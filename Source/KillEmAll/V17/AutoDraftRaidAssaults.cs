using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace KillEmAll;

public sealed partial class AutoDraftMap
{
    private readonly HashSet<Lord> assaultingRaids = new();
    private bool raidAssaultCheckPending;

    internal void RefreshRaidAssaults()
    {
        ClearRaidAssaults();
        if (!Base.Settings.RaidAssaultEnabled)
            return;

        foreach (Lord lord in map.lordManager.lords)
            if (IsRaidAssaultToil(lord))
                assaultingRaids.Add(lord);

        raidAssaultCheckPending = assaultingRaids.Count != 0;
    }

    internal void NotifyRaidToilChanged(Lord lord)
    {
        if (!IsRaidAssaultToil(lord))
            assaultingRaids.Remove(lord);
        else if (assaultingRaids.Add(lord))
            raidAssaultCheckPending = true;
    }

    internal void NotifyRaidRemoved(Lord lord) => assaultingRaids.Remove(lord);

    private void ClearRaidAssaults()
    {
        assaultingRaids.Clear();
        raidAssaultCheckPending = false;
    }

    private bool HasAssaultingRaid()
    {
        foreach (Lord lord in assaultingRaids)
        {
            if (lord.CurLordToil == null || lord.faction?.HostileTo(Faction.OfPlayer) == false)
                continue;

            foreach (Pawn pawn in lord.ownedPawns)
                if (pawn.Map == map && pawn.GetLord() == lord &&
                    GenHostility.IsActiveThreatToPlayer(pawn, canBeFogged: true))
                    return true;
        }
        return false;
    }

    private static bool IsRaidAssaultToil(Lord lord) => lord.CurLordToil switch
    {
        // Other groups, including hives, can also enter the generic colony-assault toil.
        LordToil_AssaultColony => lord.LordJob is LordJob_AssaultColony or LordJob_StageThenAttack
            or LordJob_Siege or LordJob_MechanoidsDefend or LordJob_SleepThenMechanoidsDefend
            or LordJob_SleepThenAssaultColony or LordJob_PsychicRitualRepeating,
        LordToil_AssaultColonyBreaching or LordToil_AssaultColonySappers
            or LordToil_AssaultColonyBossgroup or LordToil_ShamblerAssault
            or LordToil_DevourerAssault or LordToil_FleshbeastAssault
            or LordToil_GorehulkAssault or LordToil_SightstealerAssault
            or LordToil_ChimeraAttack => true,
        _ => false
    };
}
