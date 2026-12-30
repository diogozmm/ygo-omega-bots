using OmegaBotWrapper.Heuristics;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy;

public sealed partial class AngelechyBotBrain
{
    // Use public properties only. A tribute bypasses destruction protection but
    // gives away a defender and potentially an End Phase draw.
    internal static int RemovalChoice(IReadOnlyCollection<DynamicCard> enemies, IEnumerable<DynamicCard> spells,
        bool wipe, bool tribute, int life, bool finishing)
    {
        var threats = enemies.Where(c => !c.IsCode(Seneschal) &&
            !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed)).ToArray();
        bool Protected(DynamicCard c) => AngelechyInteraction.Unaffected(c) || c.IsFaceup() && OpponentKnowledge.IndestructibleByEffects(c, enemies, spells);
        bool Serious(DynamicCard c) => c.IsFaceup() && (c.Attack >= 2500 ||
            c.IsAttack() && c.Attack >= life || !c.IsDisabled() && c.IsExtraCard() && c.HasType(CardType.Effect));
        if (tribute && threats.Any(c => Protected(c) && Serious(c))) return SantaClaws;
        var vulnerable = threats.Where(c => !Protected(c)).ToArray();
        if (wipe && (vulnerable.Length >= 2 || vulnerable.Any(c => Serious(c) ||
            c.IsCode(SantaClaws) || finishing && c.IsFaceup() && c.Attack >= 1500)))
            return Raigeki;
        return tribute && threats.Any(c => !c.IsCode(SantaClaws) && Serious(c)) ? SantaClaws : 0;
    }

    private IdleCmdResponse? RemovalAction(IdleCmdData state, View view, BotStateHeader header, bool finishing)
    {
        bool wipe = FindActivable(state, Raigeki, CardLocation.Hand | CardLocation.SpellZone, -1, out var spell);
        var santa = (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>())
            .FirstOrDefault(c => c.IsCode(SantaClaws) && At(c, CardLocation.Hand));
        if (!wipe && santa.ID == 0) return null;
        var choice = RemovalChoice(view.OppMonsters, view.OppSpells, wipe, santa.ID > 0, view.MyLp, finishing);
        if (choice == 0) return null;
        _respondingWith = choice;
        _lastStepLabel = Name(choice);
        Log(header, "PLAY", $"{Name(choice)} against {view.OppMonsters.Count} opposing monster(s).");
        return choice == Raigeki ? Activate(spell, -1) : santa.SpecialSummon();
    }

    internal static int SantaIndex(DynamicCard[] legal, IReadOnlyCollection<DynamicCard> enemies,
        IEnumerable<DynamicCard> spells)
    {
        return Enumerable.Range(0, legal.Length)
            .Where(i => enemies.Any(c => c.CurrentCoordinates.Equals(legal[i].CurrentCoordinates)))
            .OrderByDescending(i => legal[i].IsFaceup() && !legal[i].IsCode(Seneschal))
            .ThenByDescending(i => AngelechyInteraction.Unaffected(legal[i]))
            .ThenByDescending(i => legal[i].IsFaceup() && OpponentKnowledge.IndestructibleByEffects(legal[i], enemies, spells))
            .ThenByDescending(i => legal[i].IsFaceup() ? legal[i].Attack : 0)
            .FirstOrDefault(-1);
    }

    private IList<byte>? SantaTribute(DynamicCard[] cards, int minimum, View view)
    {
        if (_respondingWith != SantaClaws || minimum > 1) return null;
        int index = SantaIndex(cards, view.OppMonsters, view.OppSpells);
        if (index < 0) return null;
        _respondingWith = 0;
        return new byte[] { (byte)index };
    }

    public override async Task<IList<byte>?> OnSelectTributeAsync(DecisionContext<SelectTributeData> context, CancellationToken ct = default)
    {
        if (_respondingWith == SantaClaws)
        {
            var view = await BeginDecisionAsync(context, ct);
            var picked = SantaTribute(context.StateData.SelectableCards ?? Array.Empty<DynamicCard>(), context.StateData.Minimum, view);
            if (picked != null) return picked;
        }
        return await base.OnSelectTributeAsync(context, ct);
    }

    internal static bool ChaliceGivesLethal(DynamicCard source, BattleWindow battle)
    {
        if (battle.Lethal || !battle.Attackers.Any(c => BattleWindow.Same(c, source))) return false;
        var boosted = battle.Attackers.Select(c => BattleWindow.Same(c, source)
            ? DefensiveSimulator.Enemy(c) with { Attack = c.Attack + 400 } : DefensiveSimulator.Enemy(c));
        return DefensiveSimulator.Incoming(boosted, battle.Defenders.Select(DefensiveSimulator.Ally)) >= battle.Life;
    }

    internal static bool ChaliceTarget(DynamicCard source, IEnumerable<DynamicCard> enemies, bool hasSet) =>
        source.ID > 0 && !AngelechyInteraction.Unaffected(source) && source.IsFaceup() && source.HasType(CardType.Effect) &&
        !source.IsDisabled() && !source.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed) &&
        !OpponentKnowledge.Untargetable(source.ID, hasSet) &&
        enemies.Any(c => c.ID == source.ID && c.IsFaceup() && c.CurrentCoordinates.Equals(source.CurrentCoordinates));
}
