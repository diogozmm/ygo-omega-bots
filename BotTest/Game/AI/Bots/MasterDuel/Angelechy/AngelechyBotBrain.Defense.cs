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
    private static bool HasEngineBoard(View view) => view.PlacedPieces.Any() ||
        view.MyMonsters.Any(card => card.IsFaceup() && IsPiece(card.ID));

    internal static DynamicCard SurvivalSet(IEnumerable<DynamicCard> legal, IEnumerable<DynamicCard> alreadySet)
    {
        var setIds = alreadySet.Select(card => card.ID).ToHashSet();
        return legal.Where(card => card.ID is BookOfEclipse or DominusSpark && !setIds.Contains(card.ID))
            .OrderByDescending(card => card.IsCode(BookOfEclipse)).FirstOrDefault();
    }

    internal readonly record struct SurvivalResponse(int Index, int RemainingDamage, DynamicCard Target = default);

    internal static SurvivalResponse? ChooseSurvivalResponse(BattleWindow battle, IReadOnlyList<DynamicCard> offered,
        bool stalled, bool sparkCanReplace, Func<DynamicCard, bool> sparkTargetable)
    {
        if (battle.Damage <= 0 || !battle.Lethal && (!stalled || battle.Damage < (battle.Life + 1) / 2))
            return null;

        int minimumSaved = battle.Lethal ? 1 : 1500;
        SurvivalResponse? book = null;
        SurvivalResponse? spark = null;
        var victim = offered.Any(card => card.IsCode(DominusSpark))
            ? battle.BestRemoval(c => !AngelechyInteraction.Unaffected(c) && sparkTargetable(c)) : default;

        for (int i = 0; i < offered.Count; i++)
        {
            var card = offered[i];
            if (card.IsCode(BookOfEclipse) && OnSpellZone(card) && book == null)
            {
                int remaining = DamageAfterEclipse(battle);
                if (battle.Damage - remaining >= minimumSaved)
                    book = new(i, remaining);
            }
            else if (card.IsCode(DominusSpark) && victim.ID > 0 &&
                (OnSpellZone(card) || At(card, CardLocation.Hand)) &&
                (spark == null || OnSpellZone(card) && At(offered[spark.Value.Index], CardLocation.Hand)))
            {
                int remaining = battle.After(victim);
                if (battle.Damage - remaining >= minimumSaved)
                    spark = new(i, remaining, victim);
            }
        }

        if (book == null || spark == null)
            return book ?? spark;
        // When either card covers the same damage, a set Spark can remove the threat permanently.
        return spark.Value.RemainingDamage < book.Value.RemainingDamage ||
            spark.Value.RemainingDamage == book.Value.RemainingDamage && !sparkCanReplace && OnSpellZone(offered[spark.Value.Index])
            ? spark : book;
    }

    private static int DamageAfterEclipse(BattleWindow battle)
    {
        // Links and Tokens cannot be flipped. Liger Dancer is unaffected by this spell.
        static bool StaysFaceUp(DynamicCard card) => card.HasType(CardType.Link | CardType.Token) ||
            AngelechyInteraction.Unaffected(card);
        return DefensiveSimulator.Incoming(battle.Attackers.Where(StaysFaceUp).Select(DefensiveSimulator.Enemy),
            battle.Defenders.Select(card => card.IsFaceup() && !StaysFaceUp(card)
                ? new DefensiveSimulator.Block(card.Defense) : DefensiveSimulator.Ally(card)));
    }

    private int DefendWithSparkOrEclipse(List<ChainOption> options, BattleWindow battle, View view, BotStateHeader header)
    {
        var legal = options.Where(option => option.Kind == OptionKind.Defense &&
            !_used.Contains("DEF_" + option.Card.ID)).ToArray();
        if (legal.Length == 0 || view.MySpells.Any(card => card.IsCode(DominusSpark, BookOfEclipse) &&
            card.HasStatus(Status.Chaining)))
            return -1;

        bool stalled = _lastStalledMainPhase == header.CurrentTurn - 1 && !HasEngineBoard(view);
        bool canReplace = view.OppHandCount > 0 && !view.MyGrave.Any(card => card.HasType(CardType.Trap) || IsTrap(card.ID));
        bool theyHaveSet = OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells);
        var response = ChooseSurvivalResponse(battle, legal.Select(option => option.Card).ToArray(), stalled,
            canReplace, card => !OpponentKnowledge.Untargetable(card.ID, theyHaveSet));
        if (response is not { } choice)
            return -1;

        var option = legal[choice.Index];
        _respondingWith = option.Card.ID;
        _used.Add("DEF_" + _respondingWith);
        _responsesThisTurn++;
        _tracker.Aim(_respondingWith, choice.Target);
        if (_respondingWith == DominusSpark && At(option.Card, CardLocation.Hand))
            _sparkFromHand = true;

        string target = choice.Target.ID > 0 ? $" on {Describe(choice.Target)}" : "";
        string replacement = _respondingWith == DominusSpark && canReplace ? " before any replacement summon" : "";
        Log(header, "DEFEND", $"{option.Label}{target}: visible damage {battle.Damage} -> {choice.RemainingDamage} against {battle.Life} LP{replacement}.");
        return option.Index;
    }
}
