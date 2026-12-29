using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;
using BotTest.Game.AI.Planning;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique;

public sealed partial class BlitzcliqueBotBrain
{
    private const int Cyclone = 8267140, Gibrine = 5530780;
    private int _shifterUntil => _tracker.Shifter.Until;

    // A paid bounce survives a negated response. Never confuse the cost with the destruction target.
    private DynamicCard _bounceCost;
    internal (DynamicCard Cost, DynamicCard Destroy, double Value) BreakawayEscape(View v, DynamicCard source)
    {
        var cost = v.MyMonsters.Where(c => c.IsFaceup() && IsThunder(c) &&
            ChainResolution.Threatened(source, c)).OrderByDescending(c => c.Attack).FirstOrDefault();
        if (cost.ID <= 0) return default;
        var best = v.OppField.Where(c => !c.HasStatus(Status.DestroyConfirmed | Status.LeaveConfirmed))
            .Select(c => (Card: c, Value: DestroyScore(c, v, true)))
            .Where(x => x.Value > 0.1 && !ChainResolution.CanSwap(x.Card) &&
                !Opponent.OpponentKnowledge.Untargetable(x.Card.ID, Opponent.OpponentKnowledge.HasASet(v.OppMonsters, v.OppSpells)) &&
                (!x.Card.CurrentCoordinates.Equals(source.CurrentCoordinates) ||
                 x.Card.HasType(CardType.Monster) || ChainResolution.Persistent(x.Card)))
            .Select(x => (x.Card, Score: x.Value + DefensiveSimulator.RemovalGain(x.Card, v.OppMonsters,
                v.MyMonsters.Where(c => !c.CurrentCoordinates.Equals(cost.CurrentCoordinates)), v.MyLp)
                - DefensiveSimulator.RemovalGain(x.Card, v.OppMonsters, v.MyMonsters, v.MyLp)))
            .OrderByDescending(x => x.Score).FirstOrDefault();
        if (best.Card.ID == 0 && (source.CurrentCoordinates.Location & (int)(CardLocation.SpellZone | CardLocation.MonsterZone)) == 0)
            return default;
        var risk = DefensiveSimulator.TargetLoss(v.OppMonsters, v.MyMonsters, cost, best.Card);
        double keep = cost.IsCode(WhiskerBlitzclique) ? 4 : cost.IsCode(EmiBlitzclique) && EmiTriggerAvailable ? 3 : 1;
        return (cost, best.Card, keep + Math.Max(0, cost.Attack) / 1000.0 +
            Math.Max(0, risk.Lost - risk.Saved) / 1000.0 + Math.Min(3, best.Score));
    }

    internal readonly record struct Counterplay(DynamicCard Cost, DynamicCard First, DynamicCard Follow,
        int Before, int AfterCost, int After, double Score);

    private static bool RemovableAttacker(DynamicCard card, View v) =>
        card.ID > 0 && !ChainResolution.CanSwap(card) &&
        !Opponent.OpponentKnowledge.Untargetable(card.ID, OpponentHasASet(v)) &&
        !Opponent.OpponentKnowledge.IndestructibleByEffects(card, v.OppMonsters, v.OppSpells);

    internal static DynamicCard FollowUpTarget(View v)
    {
        var battle = new BattleWindow(v.OppMonsters, v.MyMonsters, v.MyLp, v.Attacker, v.Defender);
        return battle.Attackers.Where(c => RemovableAttacker(c, v))
            .OrderBy(c => battle.After(c, blockers: 1, defense: 300))
            .ThenBy(c => battle.After(c)).ThenByDescending(c => c.Attack).FirstOrDefault();
    }

    internal Counterplay BattleBreakaway(View v)
    {
        var battle = new BattleWindow(v.OppMonsters, v.MyMonsters, v.MyLp, v.Attacker, v.Defender);
        if (battle.Life <= 0 || Used(Breakaway, 0)) return default;
        var costs = battle.Defenders.Where(c => c.IsFaceup() && IsThunder(c) &&
            !c.HasStatus(Status.Chaining) && !c.HasType(CardType.Token)).ToArray();
        var targets = battle.Attackers.Where(c => RemovableAttacker(c, v)).ToArray();
        Counterplay best = default;
        foreach (var cost in costs)
        {
            bool protect = costs.Length == 1 && BattleWindow.Same(cost, battle.Target) &&
                v.Attacker.Attack >= (cost.IsAttack() ? cost.Attack : cost.Defense);
            if (!battle.Lethal && !protect && battle.Damage < Math.Min(2000, v.MyLp / 2)) continue;
            bool emi = cost.IsCode(EmiBlitzclique) && EmiTriggerAvailable &&
                !LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent);
            int restore = 300 * v.MySpells.Count(c => c.IsCode(Alternator) && c.IsFaceup() && !c.IsDisabled());
            foreach (var first in targets)
            {
                int single = battle.After(first, cost: cost, restoreAttack: restore);
                // Emi opens a separate optional chain. Prefer a first removal that also helps if interrupted.
                var follow = emi ? targets.Where(c => !BattleWindow.Same(c, first))
                    .OrderBy(c => battle.After(first, c, cost, 1, cost.Defense))
                    .ThenByDescending(c => c.Attack).FirstOrDefault() : default;
                int after = follow.ID > 0 ? battle.After(first, follow, cost, 1, cost.Defense) : single;
                if (after > battle.Damage || after == battle.Damage && !protect) continue;
                double score = battle.Damage - after + (battle.Lethal && after < battle.Life ? 20000 : 0)
                    + (battle.Lethal && single < battle.Life ? 4000 : 0)
                    + (battle.Damage - single) * 0.25 + first.Attack * 0.05 + (protect ? 800 : 0)
                    + (follow.ID > 0 ? 500 : 0) - (cost.IsCode(WhiskerBlitzclique) ? 300 : 0);
                if (score > best.Score) best = new(cost, first, follow, battle.Damage, single, after, score);
            }
        }
        return best;
    }

    internal static bool EmergencySearch(View v) => v.MyLp > 0 &&
        DefensiveSimulator.NextTurn(v.OppMonsters, v.MyMonsters) >= v.MyLp;

    internal bool PrepareAlternator(View v, bool threatened)
    {
        if (_searchLocked || Used(Alternator, 1) || Used(CrackleBlitzclique, 0) ||
            v.InHand(CrackleBlitzclique) || RemainingInDeck(v, CrackleBlitzclique) <= 0 ||
            v.FreeMonsterZones <= 0 || LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent)) return false;
        return StarterlessSearch(v) || AlternatorFodder(v).Any(c => !c.HasStatus(Status.Chaining) &&
            (c.IsCode(WhiskerBlitzclique) && (c.CurrentCoordinates.Location & (int)CardLocation.Hand) != 0 && !_blitzDestroyPicked ||
             c.IsCode(Steppleader, Overvolt, Alternator) && (threatened || v.MyMonsters.Count == 0 || EmergencySearch(v)) ||
             v.Hand.Count(h => h.IsCode(c.ID)) > 1));
    }

    internal static int WhiskerCount(IReadOnlyList<double> ranked, int cap, int otherThunders,
        int targets, bool attacking, bool punished)
    {
        // Compare the marginal hand value, another destruction, and enabling the field negate.
        double best = double.NegativeInfinity, total = 0;
        int chosen = 0;
        for (int i = 0; i < Math.Min(3, Math.Min(cap, ranked.Count)); i++)
        {
            total += ranked[i] - 5 + (targets > i ? 4 : 0) + (i == 1 && otherThunders == 0 ? 3.5 : 0)
                + (attacking ? 1 : 0) - (punished && i > 0 ? 4 : 0);
            if (total > best) { best = total; chosen = i + 1; }
        }
        return chosen;
    }

    internal static double CycloneThreat(DynamicCard source, View v)
    {
        var targets = (source.ChainOnlyOwnTargets ?? Array.Empty<CardCoordinate>())
            .Concat(source.CurrentChainTargets ?? Array.Empty<CardCoordinate>()).ToHashSet();
        var threatened = v.MySpells.Where(c => targets.Count == 0 || targets.Contains(c.CurrentCoordinates)).ToArray();
        if (threatened.Any(c => c.IsCode(ReturnStroke, HideoutCoulomb))) return targets.Count == 0 ? 8 : 10;
        if (threatened.Any(c => c.IsCode(Alternator, Steppleader))) return 7;
        return targets.Count == 0 ? 6 : 5;
    }

    // Compare the same attack sequence after paying costs and resolving each response.
    internal static int DamageAfter(View v, DynamicCard source, int answer, bool summonWhisker = false)
    {
        bool remove = answer is GhostOgre or CrackleBlitzclique or Breakaway;
        bool disable = answer is ForbiddenChalice or InfiniteImpermanence;
        var defenders = v.MyMonsters.ToList();
        if (!summonWhisker && answer is Breakaway or ReturnStroke or WhiskerBlitzclique)
        {
            var cost = defenders.Where(c => c.IsFaceup() && (answer == ReturnStroke ? IsBlitz(c.ID) : IsThunder(c))
                && !c.IsCode(WhiskerBlitzclique)).OrderBy(c => c.Attack).FirstOrDefault();
            if (cost.ID > 0) defenders.Remove(cost);
        }
        var blocks = defenders.Select(DefensiveSimulator.Ally).ToList();
        if (summonWhisker)
            blocks.AddRange(v.Hand.Where(IsThunder).OrderByDescending(c => c.Defense)
                .Take(Math.Min(3, v.FreeMonsterZones)).Select(c => new DefensiveSimulator.Block(c.Defense)));
        if (answer == CrackleBlitzclique && v.FreeMonsterZones > 0 && v.Hand.Any(IsThunder))
            blocks.Add(new(v.Hand.Where(IsThunder).Max(c => c.Defense)));
        var hits = new List<DefensiveSimulator.Threat>();
        foreach (var c in v.OppMonsters.Where(c => c.IsFaceup() && c.IsAttack() && !c.Attacked))
        {
            bool same = source.ID > 0 && c.ID == source.ID && c.CurrentCoordinates.Equals(source.CurrentCoordinates);
            if (same && remove) continue;
            var hit = DefensiveSimulator.Enemy(c);
            int bonus = same && answer == ForbiddenChalice ? 400 : 0;
            // Gibrine's ATK increase still resolves if it is merely destroyed.
            if (source.IsCode(Gibrine) && !disable && (answer != WhiskerBlitzclique || summonWhisker) && c.HasType(CardType.Xyz)) bonus += 800;
            hits.Add(hit with { Attack = hit.Attack + bonus, Disabled = hit.Disabled || same && disable });
        }
        return DefensiveSimulator.Incoming(hits, blocks);
    }

    internal static double SurvivalBonus(int before, int after, int lp)
    {
        if (lp <= 0 || before < lp) return 0;
        if (after < lp) return 12;
        return Math.Clamp((before - after) / 1200.0, -2, 3);
    }
}
