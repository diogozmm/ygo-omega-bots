using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Brains;

internal sealed class ShifterWindow
{
    private const int Id = 91800273;
    private int grave, field, lastTurn;
    internal int Until { get; private set; }
    internal bool Active(int turn) => turn > 0 && turn <= Until;
    internal void Reset() => Until = grave = field = lastTurn = 0;

    internal void Observe(int turn, IReadOnlyList<DynamicCard> gy, IEnumerable<DynamicCard> monsters)
    {
        var copy = gy.FirstOrDefault(c => c.IsCode(Id));
        bool fresh = copy.ID > 0 && copy.HasStatus(Status.Chaining);
        Observe(turn, gy.Count(c => c.IsCode(Id)), monsters.Count(c => c.IsFaceup() && c.IsCode(Id)),
            fresh, gy.Count == 1, copy.Negator.Location != 0);
    }

    internal void Observe(int turn, int count, int bodies, bool handActivation, bool alone = true, bool negated = false)
    {
        // First observation may be our draw phase after an entire unseen turn.
        bool entered = count > grave + Math.Max(0, field - bodies);
        if (negated && Until == turn + 1) Until = 0;
        if (!negated && entered && (handActivation || alone && grave == 0))
            Until = handActivation || lastTurn == turn || turn == 1 ? turn + 1 : turn;
        grave = count;
        field = bodies;
        lastTurn = turn;
    }

    internal bool Reconcile(int turn, IEnumerable<DynamicCard> offers)
    {
        // Sending to the GY as cost is legal before Shifter resolves, too.
        if (!Active(turn) || Until > turn || !offers.Any(c => c.IsCode(59438930, 94145021, 24508238, 67750322) &&
            (c.CurrentCoordinates.Location & (int)CardLocation.Hand) != 0)) return false;
        Until = 0;
        return true;
    }
}
