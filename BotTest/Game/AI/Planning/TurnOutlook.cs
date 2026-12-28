namespace BotTest.Game.AI.Planning;

// A short horizon for comparing nonlethal end boards. No assumed topdeck.
// Compare an unanswered board to one where the opponent forces one interaction
// and, if unopposed, removes the strongest attacker before our next battle.
internal sealed record TurnOutlook(int Answers, int Starters, int Recoveries,
    int Attack, int Strongest, int OppLp, bool Blocked)
{
    internal static TurnOutlook From(int answers, int starters, int recoveries, IEnumerable<int> attackers, int lp, bool blocked = false)
    {
        int attack = 0, strongest = 0;
        foreach (var atk in attackers)
        {
            attack += Math.Max(0, atk);
            strongest = Math.Max(strongest, atk);
        }
        return new(answers, starters, recoveries, attack, strongest, lp, blocked);
    }

    internal int Counterattack => Math.Max(0, Attack - (Answers > 0 ? 0 : Strongest));

    internal double Value()
    {
        double Branch(bool forced)
        {
            int available = Math.Max(0, Answers - (forced ? 1 : 0));
            int damage = forced ? Counterattack : Attack;
            // Never award open-field finishing value into a surviving blocker.
            if (Blocked) damage = Math.Max(0, damage - Strongest);
            double pressure = OppLp > 0 ? Math.Min(1, (double)damage / OppLp) : 0;
            return 0.6 * Math.Min(2, available) + 0.45 * Math.Min(2, Starters) +
                0.35 * Math.Min(2, Recoveries) + pressure + (!Blocked && pressure >= 1 ? 0.7 : 0);
        }
        return (Branch(false) + Branch(true)) / 2;
    }
}
