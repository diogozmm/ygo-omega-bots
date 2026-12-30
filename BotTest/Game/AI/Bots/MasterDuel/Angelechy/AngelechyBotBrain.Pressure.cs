using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;
using OmegaBotWrapper.States;
using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy;

public sealed partial class AngelechyBotBrain
{
    // Stress scenario, never counted as actual attackers by battle or lethal checks.
    internal readonly record struct DamageRisk(int Visible, int Extended, int ExtraBodies, int WithBlocker);
    internal static int ExtraAttackers(int free, int resources, int established) =>
        Math.Min(Math.Max(0, free), resources >= 4 && established >= 2 ? 2 : resources > 0 ? 1 : 0);

    internal const int FollowUpAttack = 1800;
    internal static DamageRisk EstimateRisk(IReadOnlyList<DynamicCard> enemies, IReadOnlyList<DynamicCard> allies,
        int hand, bool nextTurn, int defense = 0)
    {
        var hits = (nextTurn ? DefensiveSimulator.NextHits(enemies) :
            enemies.Where(c => c.IsFaceup() && c.IsAttack() &&
                !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed)).Select(DefensiveSimulator.Enemy)).ToList();
        var blocks = allies.Where(c => !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed))
            .Select(DefensiveSimulator.Ally).ToArray();
        int visible = DefensiveSimulator.Incoming(hits, blocks);
        int free = Math.Max(0, 5 - enemies.Count(c => c.CurrentCoordinates.Sequence < 5));
        // Allow one ordinary follow-up, or two with several cards and an established board.
        int resources = hand + (nextTurn ? 1 : 0);
        int count = ExtraAttackers(free, resources, hits.Count);
        for (int i = 0; i < count; i++)
            hits.Add(new DefensiveSimulator.Threat(FollowUpAttack));
        int extended = DefensiveSimulator.Incoming(hits, blocks);
        int covered = DefensiveSimulator.Incoming(hits, blocks.Append(new DefensiveSimulator.Block(defense)));
        return new(visible, extended, count, covered);
    }

    internal static DynamicCard RiskBlocker(IEnumerable<DynamicCard>? legal, IReadOnlyList<DynamicCard> hand,
        IReadOnlyList<DynamicCard> enemies, IReadOnlyList<DynamicCard> allies, int opponentHand, int life)
    {
        var risk = EstimateRisk(enemies, allies, opponentHand, true);
        if (life <= 0 || risk.Visible < life / 2.0 || risk.Visible >= life || risk.Extended < life)
            return default;
        return (legal ?? Array.Empty<DynamicCard>()).Where(c => c.ID > 0 && c.Level is > 0 and <= 4 &&
                At(c, CardLocation.Hand))
            .Where(c => EstimateRisk(enemies, allies, opponentHand, true, c.Defense).WithBlocker < life)
            .OrderByDescending(c => hand.Count(h => h.IsCode(c.ID)) > 1)
            .ThenBy(c => c.IsCode(EffectVeiler)).ThenByDescending(c => c.Defense).FirstOrDefault();
    }

    private readonly HashSet<(int Id, byte Zone)> _veiled = new();
    private static (int, byte) VeilerKey(DynamicCard c) => (c.ID, c.CurrentCoordinates.Sequence);

    internal static bool VeilerLegal(DynamicCard c, bool hasSet) =>
        c.ID > 0 && At(c, CardLocation.MonsterZone) && c.IsFaceup() && c.HasType(CardType.Effect) &&
        !c.IsDisabled() && c.Negator.Location == 0 && !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed) &&
        !AngelechyInteraction.Unaffected(c) && !OpponentKnowledge.Untargetable(c.ID, hasSet);

    internal static DynamicCard ChooseVeiler(IReadOnlyList<DynamicCard> enemies, IEnumerable<DynamicCard> fresh,
        DynamicCard source, bool hasSet, DamageRisk risk, int life, bool exposed, bool mainOne,
        IReadOnlySet<(int, byte)> spent)
    {
        var live = enemies.Where(c => VeilerLegal(c, hasSet) && !spent.Contains(VeilerKey(c))).ToList();
        bool danger = mainOne && life > 0 && (risk.Extended >= life || risk.Visible >= life / 2.0);
        bool Important(DynamicCard c) => OpponentKnowledge.TryGet(c.ID, out var info) &&
            info.Role is ThreatRole.EngineAccess or ThreatRole.Enabler or ThreatRole.BoardThreat or ThreatRole.Recurring;
        if (source.ID > 0)
        {
            var active = live.FirstOrDefault(c => BattleWindow.Same(c, source));
            return active.ID > 0 && (Important(active) || danger || exposed || active.IsExtraCard()) ? active : default;
        }
        // Veiler can proactively disable a monster even when the engine does not reveal
        // a chain source. Do not claim it activated, or pick a stale body by ATK alone.
        if (!mainOne) return default;
        var candidates = live.Where(c => fresh.Any(n => BattleWindow.Same(n, c)))
            .Where(c => Important(c) || (danger || exposed) &&
                (c.IsExtraCard() || c.Level >= 5 || c.Attack >= 1500))
            .OrderByDescending(Important).ThenByDescending(c => c.IsExtraCard()).ThenByDescending(c => c.Attack);
        return candidates.FirstOrDefault();
    }

    private int VeilerResponse(ChainOption offer, View view, BotStateHeader header, DuelPhase phase)
    {
        var source = FindActivator(view);
        string key = ActivationKey(source, header);
        if ((source.ID > 0 || OpponentChained(header)) && _answeredActivations.Contains(key))
            return -1;
        var risk = EstimateRisk(view.OppMonsters, view.MyMonsters, view.OppHandCount, false);
        bool hasSet = OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells);
        var target = ChooseVeiler(view.OppMonsters, _newOppCards, source, hasSet, risk, view.MyLp,
            view.MyMonsters.Count == 0 && !view.MySets.Any(), phase == DuelPhase.Main1, _veiled);
        if (target.ID == 0 || !ChainResolution.Evaluate(target, offer.Card, view.OppMonsters, view.OppGrave.Count).Useful)
            return -1;
        if (source.ID > 0) _answeredActivations.Add(key);
        _respondingWith = EffectVeiler;
        _tracker.Aim(EffectVeiler, target);
        _veiled.Add(VeilerKey(target));
        _responsesThisTurn++;
        string mode = source.ID > 0 ? "confirmed field effect" : "proactive on newly summoned monster";
        Log(header, "RESPOND", $"Effect Veiler on {Describe(target)} ({mode}), visible {risk.Visible}, extended {risk.Extended} vs {view.MyLp} LP.");
        return offer.Index;
    }
}
