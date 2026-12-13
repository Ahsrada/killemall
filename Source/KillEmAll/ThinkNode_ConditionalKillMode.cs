using Verse;
using Verse.AI;

namespace KillEmAll
{
    class ThinkNode_ConditionalKillMode : ThinkNode_Conditional
    {
        protected override bool Satisfied(Pawn pawn)
        {
            return pawn.Drafted && Base.Instance.ExtendedDataStorage?.GetExistingDataFor(pawn)?.KEA_enabled == true;
        }
    }
}
