using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique;

public sealed partial class BlitzcliqueBotBrain
{
    internal const int Karmael = 77675029;
    private int _extraTarget;

    internal static IList<byte>? SynchroMaterials(SelectSumData request, int target)
    {
        var cards = request.SelectableCards ?? Array.Empty<DynamicCard>();
        if (!ExtraBoss(target) || cards.Length > 12 || !request.MustBeExactValue ||
            request.MandatoryCards?.Length > 0) return null;
        List<byte>? best = null;
        double bestCost = double.MaxValue;
        for (int size = Math.Max(1, request.Minimum); size <= Math.Min(request.Maximum, cards.Length); size++)
        foreach (var group in Enumerable.Range(0, cards.Length).GetCombinations(size))
        {
            var picked = group.ToList();
            var sums = new HashSet<int> { 0 };
            double cost = 0;
            foreach (int i in picked)
            {
                var c = cards[i];
                sums = sums.SelectMany(s => c.OpParam2 > 0 ? new[] { s + c.OpParam1, s + c.OpParam2 } : new[] { s + c.OpParam1 }).ToHashSet();
                cost += c.IsDisabled() ? 0.5 : c.IsCode(CoralDragon, PrimaDonna) ? 0.8 :
                    c.IsCode(WhiskerBlitzclique, Dingirsu, Gymir) ? 9 : c.IsCode(SurgeBlitzclique, Kamra) ? 4 : 2;
                if (target == Archethys) cost -= 0.5;
            }
            if (!sums.Contains(request.Sum) || cost >= bestCost) continue;
            bestCost = cost;
            best = picked.Select(i => (byte)i).ToList();
        }
        return best;
    }
    private bool _karmaelSpent;

    internal static bool LiveKarmael(IEnumerable<DynamicCard> monsters, int graveCount, bool spent) =>
        !spent && graveCount > 0 && monsters.Any(c => c.IsCode(Karmael) && c.IsFaceup() && !c.IsDisabled() && c.Overlays?.Length > 0);

    // Lowest reuse value first. Prioritize spent engine pieces over a second Shifter or a live starter.
    internal static double ReturnRisk(int id, int graveCount) => id switch
    {
        91800273 => graveCount == 1 ? 20 : 6,
        37343995 or 77913594 or 43863925 or 77891946 => 10,
        16474916 or 5352328 => 8,
        79858629 => 4,
        _ => OpponentKnowledge.TryGet(id, out var info) ? info.Value : 3
    };

    private double KarmaelAdjustment(string label, View v)
    {
        if (!LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent)) return 0;
        bool shifter = v.OppGrave.Count == 1 && v.OppGrave[0].IsCode(91800273);
        return label switch
        {
            "Surge (hand)" or "Grain (hand)" or "Whisker (hand)" or "Kamra (hand)" or "Prison search"
                or "Overvolt" or "Pair Bear Scare!!" or "Foolish Burial" => shifter ? -85 : -36,
            "Breakaway (bounce + destroy)" => 42,
            _ when label.StartsWith("Normal Summon ") && v.InHand(Breakaway) => 32,
            _ => 0
        };
    }

    internal static double Fodder(int id, bool set, bool canRecruit, bool drawLocked) => id switch
    {
        Prison or Escape when set && canRecruit => 12,
        VortexTrooper when !drawLocked => 7,
        HideoutCoulomb or Steppleader => 1,
        _ => -8
    };

    private bool SpareAlternator(View v) =>
        v.Hand.Concat(v.MySpells).Count(c => c.IsCode(Alternator)) > 1 &&
        v.OppField.Any(c => DestroyScore(c, v, false) >= 1);

    internal double KamraCost(DynamicCard c, View v)
    {
        // Both callers restrict costs to our own field before scoring.
        if (c.IsCode(HideoutCoulomb)) return CoulombCost(v);
        if (c.IsCode(Alternator) && c.IsFacedown() && SpareAlternator(v)) return 8;
        if (c.IsCode(Steppleader) && !Used(c.ID, 1)) return -10;
        return Fodder(c.ID, c.IsFacedown(), !_handOnly && RemainingInDeck(v, Kamra) > 0 && !Used(c.ID, 1), _searchLocked);
    }

    internal static bool ExtraBoss(int id) => id is Shatranga or AngelechyEnlisted or Packbit or Gymir or PrimaDonna
        or Archethys or CoralDragon or Brionac or Dingirsu or Drastrius or SilentArk or AlbaLenatus;

    internal static double ExtraScore(int id, bool monster, bool board, bool discard, bool arkTarget, bool locked) => id switch
    {
        Dingirsu when board => 104,
        Drastrius when monster => 97,
        SilentArk when arkTarget => 96,
        Shatranga when monster => 98,
        Packbit when monster && discard => 84,
        Brionac when board && discard => 83,
        CoralDragon when board && discard => 81,
        Gymir => 77,
        Archethys when !locked => 72,
        PrimaDonna => 42,
        AngelechyEnlisted when monster => 48,
        AlbaLenatus when monster => 70,
        _ => 0
    };

    private IEnumerable<IdleCandidate> HybridActions(IdleCmdData state, View v, BotStateHeader header)
    {
        bool live = LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent);
        bool monster = v.OppMonsters.Count > 0, board = v.OppField.Any();
        bool recruit = RemainingInDeck(v, Kamra) > 0 && !_handOnly;
        bool kamra = v.InHand(Kamra) && !Used(Kamra, 0);
        bool armed = v.MySpells.Any(c => c.IsFacedown() && c.IsCode(Prison, Escape) && !Used(c.ID, 1));
        // A live Karmael can replace monster effects and Normal Spells, but not Breakaway.
        if (live && !_normalSummonUsed && v.InHand(Breakaway) && v.ThundersOnField == 0)
        {
            var starter = (state.SummonableCards ?? Array.Empty<DynamicCard>())
                .Where(c => c.IsCode(BlitzMonsters) && c.Level <= 4).OrderByDescending(c => c.IsCode(EmiBlitzclique)).FirstOrDefault();
            if (starter.ID > 0)
                yield return new(70, $"Normal Summon {Name(starter)}", "enable Breakaway without returning a graveyard card",
                    () => NormalSummon(starter));
        }
        if (live && TryActivable(state, ForbiddenChalice, -1, out var chalice))
            yield return new(125, "Chalice on Karmael", "negate the replacement before exposing the engine",
                () => Activate(chalice, ForbiddenChalice, -1, Pending.Interruption));

        if (!_handOnly && !_normalSummonUsed && v.MyMonsters.Any(c => c.IsFaceup() && c.Level is 3 or 4))
        {
            var tuner = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(GhostOgre));
            bool route = v.MyMonsters.Any(c => c.IsFaceup() && !c.HasType(CardType.Tuner) && (c.Level == 3 && v.Extra.Any(i => i is Brionac or CoralDragon) ||
                c.Level == 4 && v.Extra.Contains(PrimaDonna) && v.MyMonsters.Any(m => m.Level == 3 && !m.IsCode(GhostOgre)) && v.Extra.Contains(Shatranga)));
            if (route && tuner.ID > 0 && board && v.Hand.Count > 1)
                yield return new(56, $"Normal Summon {Name(tuner)}", "use Ogre as a Tuner for a live Synchro removal",
                    () => NormalSummon(tuner));
        }
        if (monster && (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c =>
            c.IsCode(ThunderKing) && (c.CurrentCoordinates.Location & (int)CardLocation.Hand) != 0) is { ID: ThunderKing } kaiju)
        {
            bool answer = v.InHand(SurgeBlitzclique) && !Used(SurgeBlitzclique, 0) || (v.InHand(PairBear) || v.InHand(Overvolt))
                || v.InHand(Breakaway) && v.ThundersOnField > 0;
            if (answer)
                yield return new(live ? 122 : 88, "Thunder King tribute", "remove the boss before spending a monster effect",
                    () => { _pending = Pending.Kaiju; return kaiju.SpecialSummon(); });
        }

        foreach (var set in state.SpellSetableCards ?? Array.Empty<DynamicCard>())
        {
            if (set.IsCode(Alternator) && kamra && v.FreeMonsterZones > 0 && SpareAlternator(v) &&
                !v.MyField.Any(c => KamraCost(c, v) >= 7) &&
                !(recruit && state.SpellSetableCards!.Any(c => c.IsCode(Prison, Escape) && !Used(c.ID, 1))))
                yield return new(100, "Set spare Alternator", "prepare trap removal with Kamra and keep Coulomb", () => set.SetSpellTrap());
            if (!set.IsCode(Prison, Escape)) continue;
            bool setup = !armed && recruit && !Used(set.ID, 1) &&
                (kamra || v.InHand(GrainBlitzclique) && !Used(GrainBlitzclique, 0) && !v.OppSpells.Any());
            if (setup || set.IsCode(Escape) && (v.OnMyField(Kamra) || kamra))
                yield return new(setup ? 99 : 35, set.IsCode(Prison) ? "Set Prison" : "Set Escape",
                    setup ? "prepare Unchained recruitment before the destruction" : "reserve removal for their turn", () => set.SetSpellTrap());
        }
        if (!_searchLocked && !Used(Prison, 0) && (recruit || RemainingInDeck(v, Escape) > 0) &&
            TryActivable(state, Prison, -1, out var prison) && !(armed && kamra && prison.IsFacedown()))
            yield return new(kamra ? 69 : 91, "Prison search", "find the missing Unchained piece",
                () => Activate(prison, Prison, 0, Pending.PrisonSearch));
        if (kamra && v.FreeMonsterZones > 0 && v.MyField.Any(c => KamraCost(c, v) > 0) && TryActivableFrom(state, Kamra, CardLocation.Hand, -1, out var hand))
            yield return new(armed || v.MyField.Any(c => KamraCost(c, v) >= 8) ? 101 : 65, "Kamra (hand)", "destroy spent cards or recruit a second Level 8",
                () => Activate(hand, Kamra, 0, Pending.KamraHand));
        if (v.OnMyField(Kamra) && v.OppMonsters.Count >= 2 && v.MyMonsters.Count <= 1 &&
            TryActivableFrom(state, Escape, CardLocation.SpellZone, -1, out var removal))
            yield return new(97, "Escape removal", "remove a threat and trigger Kamra against the remaining board",
                () => Activate(removal, Escape, 0, Pending.EscapeDestroy));
        if (monster && !Used(PairBear, 0) && TryActivable(state, PairBear, -1, out var pair)
            && v.OppMonsters.Any(c => DestroyScore(c, v, false) > 1))
            yield return new(v.OppMonsters.Any(c => c.IsCode(ThunderKing)) ? 106 : 62, "Pair Bear Scare!!",
                "remove a monster without consuming a Thunder starter", () => Activate(pair, PairBear, 0, Pending.PairRemoval));

        // Omega supplies the legal summons after restrictions, including the Blitzclique hand-only lock.
        foreach (var c in state.SpecialSummonableCards ?? Array.Empty<DynamicCard>())
        {
            if (!ExtraBoss(c.ID) || (c.CurrentCoordinates.Location & (int)CardLocation.Extra) == 0) continue;
            double score = ExtraScore(c.ID, monster, board, v.Hand.Count > 0,
                v.OppMonsters.Any(t => t.IsSpecialSummoned && t.IsAttack() && t.IsFaceup()), _searchLocked);
            if (score <= 0) continue;
            yield return new(score, $"Extra: {Name(c)}", "convert available materials into removal or protection",
                () => { _extraTarget = c.ID; _pending = Pending.ExtraMaterial; return c.SpecialSummon(); });
        }
        foreach (int id in new[] { Shatranga, AngelechyEnlisted, Brionac, CoralDragon, SilentArk })
            if (board && !Used(id, 0) && TryActivableFrom(state, id, CardLocation.MonsterZone, -1, out var effect))
                yield return new(103, $"Effect: {Name(id)}", "clear their strongest legal target",
                    () => Activate(effect, id, 0, Pending.ExtraEffect));
    }
}
