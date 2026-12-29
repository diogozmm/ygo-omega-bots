using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Planning.DefensiveSimulator;

namespace BotTest.Game.AI.Planning;

// Rebuild from each engine prompt. A declared attack can already have Attacked=true.
internal sealed class BattleWindow
{
    internal readonly DynamicCard[] Attackers, Defenders;
    internal readonly int Damage, Life;
    internal readonly DynamicCard Target, Attacking;
    internal bool Lethal => Life > 0 && Damage >= Life;
    internal static bool Open(DuelPhase phase) =>
        phase is DuelPhase.BattleStart or DuelPhase.BattleStep or DuelPhase.Battle;
    internal static bool Same(DynamicCard a, DynamicCard b) =>
        a.ID > 0 && a.ID == b.ID && a.CurrentCoordinates.Equals(b.CurrentCoordinates);

    internal BattleWindow(IEnumerable<DynamicCard> enemies, IEnumerable<DynamicCard> allies, int lp,
        DynamicCard attacking = default, DynamicCard target = default)
    {
        Life = lp;
        Target = target;
        Attacking = attacking;
        Attackers = enemies.Where(c => c.IsFaceup() && c.IsAttack() && (!c.Attacked || Same(c, attacking))
            && !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed | Status.AttackCanceled)).ToArray();
        Defenders = allies.Where(c => !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed)).ToArray();
        Damage = After();
    }

    internal int After(DynamicCard remove = default, DynamicCard second = default, DynamicCard cost = default,
        int blockers = 0, int defense = 0, int restoreAttack = 0)
    {
        var hits = Attackers.Where(c => !Same(c, remove) && !Same(c, second))
            .Select(c => Enemy(c) with { Attack = c.Attack + restoreAttack });
        var blocks = Defenders.Where(c => !Same(c, cost)).Select(Ally)
            .Concat(Enumerable.Repeat(new Block(defense), blockers));
        return Incoming(hits, blocks);
    }

    internal DynamicCard BestRemoval(Func<DynamicCard, bool> legal) => Attackers.Where(legal)
        .Select(c => (Card: c, Remaining: After(c))).Where(x => x.Remaining < Damage)
        .OrderBy(x => x.Remaining).ThenByDescending(x => Same(x.Card, Attacking))
        .ThenByDescending(x => x.Card.Attack).Select(x => x.Card).FirstOrDefault();
}
