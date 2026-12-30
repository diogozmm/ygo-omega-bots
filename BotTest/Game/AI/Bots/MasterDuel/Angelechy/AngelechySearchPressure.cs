using OmegaBotWrapper;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy;

// The mode isn't exposed by the bot prompt. Compare settled hand counts after
// the discard chain, including cards spent before our first decision.
internal sealed class AngelechySearchPressure
{
    private const int Squeeze = 47605577;
    private const int ReasonCost = 0x80;
    private const double DrawValue = 0.6;
    private int _turn = -1, _copies, _hand;
    internal double AddPenalty { get; private set; }

    internal void Observe(int turn, bool ownIdle, int hand, IReadOnlyList<DynamicCard> gone)
    {
        int copies = gone.Count(c => c.IsCode(Squeeze) && (c.Reason == 0 || (c.Reason & ReasonCost) != 0));
        if (_turn != turn) AddPenalty = 0;
        if (ownIdle && copies > _copies && (_turn >= 0 || turn == 1))
        {
            // 21:31: Fuwalos and Squeeze were both spent before the first idle.
            // A replacement draw from Squeeze's other mode would leave four.
            int before = _turn < 0 ? 5 - (gone.Count - copies) : _hand;
            if (hand < before)
                AddPenalty = DrawValue;
        }
        _turn = turn;
        _copies = copies;
        _hand = hand;
    }
}
