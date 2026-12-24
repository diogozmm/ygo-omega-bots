using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Planning;

public static class BattleDamage
{
    internal static int MainPhaseLethal(BotStateHeader header, IdleCmdData state,
        IEnumerable<DynamicCard> monsters, IReadOnlyList<DynamicCard> blockers, int lp,
        Func<DynamicCard, DynamicCard, double> trade)
    {
        if (!state.CanBattlePhase || header.CurrentTurn <= 1 || (DuelPhase)header.CurrentPhase != DuelPhase.Main1 ||
            lp <= 0 || blockers.Any(c => !c.IsFaceup() || c.ID <= 0 || Opponent.LunalightRules.BattleIndestructible(c))) return 0;
        const Status unavailable = Status.AttackCanceled | Status.Forbidden | Status.LeaveConfirmed |
            Status.DestroyConfirmed | Status.Summoning | Status.SPSummonStep;
        var attackers = monsters.Where(c => c.ID > 0 && c.IsFaceup() && c.IsAttack() && !c.Attacked &&
            c.Attack > 0 && !c.HasStatus(unavailable)).ToArray();
        int damage = blockers.Count == 0 ? attackers.Sum(c => c.Attack) :
            Lethal(attackers, blockers, lp, trade)?.Damage ?? 0;
        return damage >= lp ? damage : 0;
    }

    // Next-turn pressure, assuming each existing blocker absorbs one attack.
    // Let the opponent spend the weakest attacks first. This is not a guaranteed lethal.
    internal static int DirectPressure(IEnumerable<DynamicCard> opponents, int blockers)
    {
        return DefensiveSimulator.Incoming(opponents.Where(c => c.IsFaceup() && c.IsAttack()).Select(DefensiveSimulator.Enemy),
            Enumerable.Repeat(new DefensiveSimulator.Block(0), Math.Max(0, blockers)));
    }

    internal static DynamicCard EmergencySet(IEnumerable<DynamicCard>? legal, IReadOnlyList<DynamicCard> hand,
        IEnumerable<DynamicCard> opponents, int blockers, int lp)
    {
        int pressure = DirectPressure(opponents, blockers);
        if (lp <= 0 || pressure == 0) return default;
        return (legal ?? Array.Empty<DynamicCard>())
            .Where(card => card.ID > 0 && card.Level is > 0 and <= 4)
            .Select(card => (Card: card, Duplicate: hand.Count(h => h.IsCode(card.ID)) > 1))
            .Where(x => pressure >= lp || (blockers == 0 && x.Duplicate && pressure >= lp / 2.0))
            .OrderByDescending(x => x.Duplicate).ThenByDescending(x => x.Card.Defense)
            .Select(x => x.Card).FirstOrDefault();
    }

    internal static DynamicCard EmergencySet(IEnumerable<DynamicCard>? legal, IReadOnlyList<DynamicCard> hand,
        IEnumerable<DynamicCard> opponents, IEnumerable<DynamicCard> defenders, int lp)
    {
        var attacks = opponents.Where(c => c.IsFaceup() && c.IsAttack()).Select(DefensiveSimulator.Enemy).ToArray();
        var board = defenders.Select(DefensiveSimulator.Ally).ToArray();
        int risk = DefensiveSimulator.Incoming(attacks, board);
        if (lp <= 0 || risk < lp / 2.0) return default;
        return (legal ?? Array.Empty<DynamicCard>()).Where(c => c.ID > 0 && c.Level is > 0 and <= 4)
            .Select(c => (Card: c, Duplicate: hand.Count(h => h.IsCode(c.ID)) > 1,
                Damage: DefensiveSimulator.Incoming(attacks, board.Append(new DefensiveSimulator.Block(c.Defense)))))
            .Where(x => x.Damage < risk && (risk >= lp || board.Length == 0 && x.Duplicate))
            .OrderBy(x => x.Damage >= lp).ThenByDescending(x => x.Duplicate).ThenBy(x => x.Damage)
            .ThenByDescending(x => x.Card.Defense).Select(x => x.Card).FirstOrDefault();
    }

    // Re-evaluate after each attack. Only count visible, favourable trades. A defence
    // position monster absorbs the entire attack, and a surviving blocker prevents direct attacks.
    public static (DynamicCard Attacker, DynamicCard Target, int Damage)? Lethal(
        IReadOnlyList<DynamicCard> attackers, IReadOnlyList<DynamicCard> blockers, int lp,
        Func<DynamicCard, DynamicCard, double> trade)
    {
        if (Opponent.WhiteForestRules.ReflectsBattleDamage(blockers) || lp <= 0 || blockers.Count == 0 || attackers.Count > 7 || blockers.Count > 7) return null;
        var edges = new List<(int A, int B, int Damage, double Score)>();
        for (int a = 0; a < attackers.Count; a++)
        for (int b = 0; b < blockers.Count; b++)
        {
            var target = blockers[b];
            if (!target.IsFaceup() || target.ID <= 0) continue;
            int margin = attackers[a].Attack - (target.IsAttack() ? target.Attack : target.Defense);
            if (margin <= 0) continue;
            double score = trade(attackers[a], target);
            if (score > 0) edges.Add((a, b, target.IsAttack() ? margin : 0, score));
        }
        var memo = new Dictionary<(int, int), int>();
        int Best(int used, int cleared)
        {
            if (memo.TryGetValue((used, cleared), out int cached)) return cached;
            int best = 0;
            if (cleared == (1 << blockers.Count) - 1)
            {
                for (int a = 0; a < attackers.Count; a++)
                    if ((used & (1 << a)) == 0) best += Math.Max(0, attackers[a].Attack);
            }
            else foreach (var e in edges)
                if ((used & (1 << e.A)) == 0 && (cleared & (1 << e.B)) == 0)
                    best = Math.Max(best, e.Damage + Best(used | (1 << e.A), cleared | (1 << e.B)));
            return memo[(used, cleared)] = best;
        }
        foreach (var e in edges.OrderByDescending(e => e.Damage >= lp).ThenByDescending(e => e.Score))
        {
            int damage = e.Damage + Best(1 << e.A, 1 << e.B);
            if (damage >= lp) return (attackers[e.A], blockers[e.B], damage);
        }
        return null;
    }
}
