using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;
using BotTest.Game.AI.Planning;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique;

public sealed partial class BlitzcliqueBotBrain
{
    private const int Shifter = 91800273, Cyclone = 8267140, Gibrine = 5530780;
    private int _shifterUntil, _shifterGraveCount;

    // Shifter discards itself into an empty graveyard. Its lingering effect
    // survives a change of location, but a stationary copy must not refresh it.
    internal void ObserveShifter(View view, int turn, bool opponentChained)
    {
        int count = view.OppGrave.Count(c => c.IsCode(Shifter));
        var card = view.OppGrave.FirstOrDefault(c => c.IsCode(Shifter));
        if (count > _shifterGraveCount && view.OppGrave.Count == 1 &&
            (turn <= 2 || opponentChained || card.HasStatus(Status.Chaining)) && card.Negator.Location == 0)
            _shifterUntil = turn + 1;
        if (card.ID > 0 && card.Negator.Location != 0 && _shifterUntil == turn + 1) _shifterUntil = 0;
        _shifterGraveCount = count;
        view.BanishInstead = turn > 0 && turn <= _shifterUntil;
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
