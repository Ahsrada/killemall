using Verse;
using Verse.AI;

namespace KillEmAll;

internal sealed class ThinkNode_ConditionalAssault : ThinkNode_Conditional
{
    protected override bool Satisfied(Pawn pawn) => KillMode.IsAssaulting(pawn);
}
