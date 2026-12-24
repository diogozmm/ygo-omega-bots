using OmegaBotWrapper;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Planning;

// Count arrivals, not offered targets. Identical replacements between snapshots are unobservable.
internal sealed class SummonTracker
{
    private Dictionary<int, int> previous = new();
    internal int Count { get; private set; }
    internal void Observe(IEnumerable<DynamicCard> cards, bool newTurn)
    {
        var now = cards.Where(c => c.IsFaceup() && c.ID > 0)
            .ToDictionary(c => (int)c.CurrentCoordinates.Sequence, c => c.ID);
        if (newTurn) Count = 0;
        else
        {
            // An unchanged body moving columns is not another summon.
            var departed = previous.Where(p => now.GetValueOrDefault(p.Key) != p.Value).Select(p => p.Value).ToList();
            foreach (var pair in now)
                if (previous.GetValueOrDefault(pair.Key) != pair.Value && !departed.Remove(pair.Value)) Count++;
        }
        previous = now;
    }

    internal static int Limit(int wanted, int minimum, int count, double risk, bool protectedBoard) =>
        protectedBoard || risk < 0.15 || count >= 5 ? wanted : Math.Max(minimum, Math.Min(wanted, 4 - count));
}
