using Verse;

namespace KillEmAll.Storage
{
    public class ExtendedPawnData : IExposable
    {
        public bool KEA_enabled = false;
#if NET10_0_OR_GREATER
        public bool AutoDraftEnrolled;
        internal int NextDefenseSearchTick;
        internal int NextCoverUpgradeTick;
        internal int NextHazardEvadeTick;
        internal MeleeMiss DefenseMiss, HomeMiss;

        internal sealed record MeleeMiss(int RetryAt, IntVec3 Origin, Area Primary, int Revision,
            int? BlockedDoorRevision, IntVec3[] Posts);

        private bool defending;

        internal CombatOrder Order
        {
            get => !KEA_enabled ? CombatOrder.Off : defending ? CombatOrder.Defend : CombatOrder.Assault;
            set
            {
                KEA_enabled = value != CombatOrder.Off;
                defending = value == CombatOrder.Defend;
                NextDefenseSearchTick = 0;
                NextCoverUpgradeTick = 0;
                NextHazardEvadeTick = 0;
                DefenseMiss = HomeMiss = null;
            }
        }
#endif
        public void ExposeData()
        {
            Scribe_Values.Look(ref KEA_enabled, "KEA_enabled", false);
#if NET10_0_OR_GREATER
            Scribe_Values.Look(ref AutoDraftEnrolled, "KEA_autoDraftEnrolled", false);
            Scribe_Values.Look(ref defending, "KEA_defending", false);
#endif
        }
    }
}
