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

    internal static IList<byte>? SynchroMaterials(SelectSumData request, int target, int[]? planned = null)
    {
        var cards = request.SelectableCards ?? Array.Empty<DynamicCard>();
        if (!ExtraBoss(target) || cards.Length > 12 || !request.MustBeExactValue) return null;
        var required = request.MandatoryCards ?? Array.Empty<DynamicCard>();
        if (required.Any(m => !cards.Any(c => c.ID == m.ID && c.CurrentCoordinates.Equals(m.CurrentCoordinates)))) return null;
        List<byte>? best = null;
        double bestCost = double.MaxValue;
        for (int size = Math.Max(1, request.Minimum); size <= Math.Min(request.Maximum, cards.Length); size++)
        foreach (var group in Enumerable.Range(0, cards.Length).GetCombinations(size))
        {
            var picked = group.ToList();
            var groupCards = picked.Select(i => cards[i]).ToArray();
            if (required.Any(m => !groupCards.Any(c => c.ID == m.ID && c.CurrentCoordinates.Equals(m.CurrentCoordinates)))) continue;
            var bodies = groupCards.Select(c => BlitzcliqueExtraRoutes.Body.From(c)).ToArray();
            if (target == AngelechyEnlisted && bodies.Length != 2 || bodies.Count(c => c.Tuner) != 1 || target == Gymir && !bodies.Any(c => c.Water && c.Tuner)) continue;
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
            if (planned?.Length > 0 && groupCards.Select(c => c.ID).Order().SequenceEqual(planned.Order())) cost -= 50;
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

    private bool _ogrePayment;
    internal int RecoveryPressure => _tracker.Recovery;
    internal bool ObserveRecovery(int turn, View view) =>
        _tracker.ObserveProgress(turn, view.OppLp, view.MyMonsters);

    private bool CanRecoverAlternator(View v) =>
        !v.BanishInstead && !_searchLocked && !Used(Alternator, 2) && !ExosisterGraveTrigger(v) &&
        new[] { HideoutCoulomb, Breakaway, Steppleader, Overvolt }.Any(id =>
            RemainingInDeck(v, id) > 0 && !v.InHand(id) && !v.OnMyField(id));

    // A duplicate or already spent Normal Spell can turn a stranded Kamra into a blocker.
    // Compare projected damage before committing the spare card, without assuming a draw.
    internal bool RebuildWithPair(View v, bool onField)
    {
        if (!GenesysRoutes || v.MyMonsters.Count != 0 || v.FreeMonsterZones <= 0 || !v.InHand(Kamra) ||
            Used(Kamra, 0) || !v.InHand(PairBear) && !Used(PairBear, 0)) return false;
        if (!onField && !Used(PairBear, 0) && v.Hand.Count(c => c.IsCode(PairBear)) < 2) return false;
        var hits = Planning.DefensiveSimulator.NextHits(v.OppMonsters).ToArray();
        int before = Planning.DefensiveSimulator.NextTurn(v.OppMonsters, v.MyMonsters);
        int after = Planning.DefensiveSimulator.Incoming(hits, new[] { new Planning.DefensiveSimulator.Block(2000, true) });
        return before > after || RecoveryPressure > 0 && before == 0;
    }

    internal bool OgreRecovery(View v)
    {
        if (!GenesysRoutes || _normalSummonUsed || v.FreeMonsterZones < 2 || !v.InHand(Kamra) || Used(Kamra, 0) ||
            !v.InHand(GhostOgre) || v.MyMonsters.Count != 0 || _searchLocked ||
            LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent) ||
            v.MyField.Any(c => KamraCost(c, v) > 0)) return false;
        if (v.OppMonsters.Count == 0) return RecoveryPressure >= 2 && !v.InHand(Breakaway)
            && !v.InHand(Steppleader) && !v.OnMyField(Steppleader);
        // Compare keeping Ogre with a known blocker plus a draw. Do not assume the draw solves the board.
        var hits = Planning.DefensiveSimulator.NextHits(v.OppMonsters).ToArray();
        int open = Planning.DefensiveSimulator.Incoming(hits, Array.Empty<Planning.DefensiveSimulator.Block>());
        int guarded = Planning.DefensiveSimulator.Incoming(hits, new[] { new Planning.DefensiveSimulator.Block(v.Hand.First(c => c.IsCode(Kamra)).Defense) });
        return open > guarded && (RecoveryPressure > 0 || open >= v.MyLp || v.Hand.Count <= 3);
    }

    internal double KamraCost(DynamicCard c, View v)
    {
        // Both callers restrict costs to our own field before scoring.
        if (c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed | Status.Chaining)) return -10;
        if (v.BanishInstead && c.IsCode(Alternator) && !v.OppField.Any()) return -8;
        if (GenesysRoutes && c.IsCode(Prison) && c.IsFacedown() && !Used(Prison, 1) && !_handOnly && RemainingInDeck(v, Kamra) > 0)
            return 14;
        if (GenesysRoutes && c.IsCode(Alternator) && c.IsFaceup() && !v.BanishInstead &&
            v.MyMonsters.Count == 0 && CanRecoverAlternator(v))
        {
            // The trap payment removes a card immediately and can search again from the grave.
            double removal = v.OppField.Select(t => DestroyScore(t, v, false)).DefaultIfEmpty(0).Max();
            bool liveSearch = !Used(Alternator, 1) && AlternatorFodder(v).Any(x => !x.IsCode(WhiskerBlitzclique));
            if ((removal >= 1 || RecoveryPressure >= 2) && (!liveSearch || RecoveryPressure >= 2))
                return Math.Min(11, 4 + RecoveryPressure + removal * 0.6);
        }
        if (GenesysRoutes && c.IsCode(GhostOgre) && !_searchLocked && v.MyMonsters.Count == 1 &&
            (_ogrePayment || RecoveryPressure >= 2 && !v.OppMonsters.Any()) &&
            !LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent)) return 7;
        if (c.IsCode(HideoutCoulomb))
        {
            double cost = CoulombCost(v);
            if (GenesysRoutes && cost < 0 && RecoveryPressure >= 2 && v.MyMonsters.Count == 0 &&
                !v.BanishInstead && Used(HideoutCoulomb, 1) && !Used(HideoutCoulomb, 2) &&
                !ExosisterGraveTrigger(v) && v.InHand(Overvolt) && !Used(Overvolt, 0) &&
                v.OppField.Any(t => t.IsFaceup() && DestroyScore(t, v, true) >= 1)) return 2;
            return cost;
        }
        if (c.IsCode(Alternator) && c.IsFacedown() && SpareAlternator(v)) return 8;
        if (c.IsCode(PairBear) && c.IsFacedown() && RebuildWithPair(v, true)) return 6;
        if (GenesysRoutes && c.IsCode(Steppleader))
        {
            bool deploy = !c.IsDisabled() && !Used(Steppleader, 1) && v.FreeMonsterZones > 0 &&
                v.Hand.Any(h => IsThunder(h) || h.IsCode(BlitzMonsters) || h.IsCode(ThunderKing));
            bool recycle = !c.IsDisabled() && !Used(Steppleader, 0) && !ExosisterGraveTrigger(v) &&
                v.MyGrave.Any(IsThunder) && !v.BanishInstead;
            if (deploy || recycle) return -10;
            bool available(int id) => !_searchLocked && !Used(id, 1) &&
                v.MyMonsters.Any(x => x.IsFaceup() && !x.IsDisabled() && x.IsCode(id));
            int searches = 0;
            if (available(EmiBlitzclique) && RemainingInDeck(v, Alternator) + RemainingInDeck(v, ReturnStroke) > 0) searches++;
            if (available(GrainBlitzclique) && new[] { HideoutCoulomb, Breakaway, Overvolt, Steppleader }
                .Any(id => RemainingInDeck(v, id) > 0)) searches++;
            return 3 + 5 * searches;
        }
        if (c.IsCode(Steppleader) && !Used(c.ID, 1)) return -10;
        return Fodder(c.ID, c.IsFacedown(), !_handOnly && RemainingInDeck(v, Kamra) > 0 && !Used(c.ID, 1), _searchLocked);
    }

    internal static bool ExtraBoss(int id) => id is Shatranga or AngelechyEnlisted or Packbit or Gymir or PrimaDonna
        or Archethys or CoralDragon or Brionac or Dingirsu or Drastrius or SilentArk or AlbaLenatus;

    internal static double ExtraScore(int id, bool monster, bool board, bool discard, bool arkTarget, bool locked) => id switch
    {
        Dingirsu => board ? 114 : 87,
        Drastrius => 132,
        SilentArk when arkTarget => 96,
        Shatranga when monster => 98,
        Packbit when monster && discard => 84,
        Brionac when board && discard => 83,
        CoralDragon when board && discard => 81,
        Gymir => 116,
        Archethys when !locked => 91,
        PrimaDonna => 42,
        AngelechyEnlisted when monster => 48,
        AlbaLenatus when monster => 70,
        _ => 0
    };

    internal static bool CanClearGift(IEnumerable<int> hand, bool thunder, int free, int spellZones,
        Func<int, int, bool> ready) =>
        free > 0 && hand.Contains(SurgeBlitzclique) && ready(SurgeBlitzclique, 0) ||
        spellZones > 0 && (hand.Contains(PairBear) && ready(PairBear, 0) ||
            hand.Contains(Overvolt) && ready(Overvolt, 0) ||
            thunder && hand.Contains(Breakaway) && ready(Breakaway, 0));

    private IEnumerable<IdleCandidate> HybridActions(IdleCmdData state, View v, BotStateHeader header)
    {
        bool live = LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent);
        bool swap = v.OppMonsters.Any(Planning.ChainResolution.CanSwap);
        bool monster = v.OppMonsters.Count > 0, board = v.OppField.Any();
        bool recruit = RemainingInDeck(v, Kamra) > 0 && !_handOnly;
        bool kamra = v.InHand(Kamra) && !Used(Kamra, 0);
        if (OgreRecovery(v))
        {
            var tuner = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(GhostOgre));
            if (tuner.ID > 0 && !Used(Kamra, 0))
                yield return new(43, $"Normal Summon {Name(tuner)}", "prepare Kamra using Ogre, recheck before drawing",
                    () => { _ogrePayment = true; return NormalSummon(tuner); });
        }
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
        // Breakaway itself bypasses Karmael. Save Chalice if there is no vulnerable play to protect.
        bool followUp = (state.ActivableCards ?? Array.Empty<DynamicCard>()).Any(c =>
            c.IsCode(SurgeBlitzclique, GrainBlitzclique, WhiskerBlitzclique) && v.FreeMonsterZones > 0 ||
            c.IsCode(Kamra) && v.FreeMonsterZones > 0 && v.MyField.Any(t => KamraCost(t, v) > 0) ||
            c.IsCode(Overvolt, PairBear) || c.IsCode(Prison) && !_searchLocked && recruit) ||
            OfferedExtra(state).Any(c => c.IsCode(Dingirsu, Shatranga, Brionac, CoralDragon, Packbit, SilentArk));
        if (live && followUp && TryActivable(state, ForbiddenChalice, -1, out var chalice))
            yield return new(swap ? 151 : 125, "Chalice on Karmael", "negate the replacement before exposing the engine",
                () => Activate(chalice, ForbiddenChalice, -1, Pending.Interruption));

        foreach (var route in ExtraActions(state, v)) yield return route;
        if (monster && (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c =>
            c.IsCode(ThunderKing) && (c.CurrentCoordinates.Location & (int)CardLocation.Hand) != 0) is { ID: ThunderKing } kaiju)
        {
            bool answer = CanClearGift(v.Hand.Select(c => c.ID), v.ThundersOnField > 0, v.FreeMonsterZones,
                5 - v.MySpells.Count(c => c.CurrentCoordinates.Sequence < 5), (id, effect) => !Used(id, effect));
            if (answer)
                yield return new(live || swap ? 132 : 88, "Thunder King tribute", "remove the boss before spending a monster effect",
                    () => { _pending = Pending.Kaiju; return kaiju.SpecialSummon(); });
        }

        foreach (var set in state.SpellSetableCards ?? Array.Empty<DynamicCard>())
        {
            if (set.IsCode(Alternator) && kamra && v.FreeMonsterZones > 0 && SpareAlternator(v) &&
                !v.MyField.Any(c => KamraCost(c, v) >= 7) &&
                !(recruit && state.SpellSetableCards!.Any(c => c.IsCode(Prison, Escape) && !Used(c.ID, 1))))
                yield return new(100, "Set spare Alternator", "prepare trap removal with Kamra and keep Coulomb", () => set.SetSpellTrap());
            if (set.IsCode(PairBear) && !armed && RebuildWithPair(v, false) &&
                !v.MyField.Any(c => KamraCost(c, v) > 0) && !v.MySpells.Any(c => c.IsCode(PairBear)))
                yield return new(58, "Set spare Pair Bear", "rebuild with Kamra using a redundant spell",
                    () => set.SetSpellTrap());
            if (!set.IsCode(Prison, Escape)) continue;
            bool preserveEscape = GenesysRoutes && kamra && recruit && !Used(Prison, 1) &&
                (state.SpellSetableCards ?? Array.Empty<DynamicCard>()).Any(c => c.IsCode(Prison)) && v.InHand(Escape);
            if (preserveEscape && set.IsCode(Escape) && !armed) continue;
            bool setup = !armed && recruit && !Used(set.ID, 1) &&
                (kamra || v.InHand(GrainBlitzclique) && !Used(GrainBlitzclique, 0) && !v.OppSpells.Any());
            if (setup || set.IsCode(Escape) && (v.OnMyField(Kamra) || kamra))
                yield return new(setup ? (preserveEscape ? 115 : 99) : 35, set.IsCode(Prison) ? "Set Prison" : "Set Escape",
                    setup ? "prepare Unchained recruitment before the destruction" : "reserve removal for their turn", () => set.SetSpellTrap());
        }
        if (!_searchLocked && !Used(Prison, 0) && (recruit || RemainingInDeck(v, Escape) > 0) &&
            TryActivable(state, Prison, -1, out var prison) && !(armed && kamra && prison.IsFacedown()))
            yield return new(kamra ? 69 : 91, "Prison search", "find the missing Unchained piece",
                () => Activate(prison, Prison, 0, Pending.PrisonSearch));
        if (kamra && v.FreeMonsterZones > 0 && v.MyField.Any(c => KamraCost(c, v) > 0) && TryActivableFrom(state, Kamra, CardLocation.Hand, -1, out var hand))
            yield return new(armed || v.MyField.Any(c => KamraCost(c, v) >= 8) ? 101 : 65, "Kamra (hand)", v.MySpells.Any(c => c.IsCode(Alternator) && c.IsFaceup() && KamraCost(c, v) > 0)
                    ? "convert Alternator into removal and a graveyard search" : "destroy spent cards or recruit a second Level 8",
                () => Activate(hand, Kamra, 0, Pending.KamraHand));
        if (v.OnMyField(Kamra) && v.OppMonsters.Count >= 2 && v.MyMonsters.Count <= 1 &&
            TryActivableFrom(state, Escape, CardLocation.SpellZone, -1, out var removal))
            yield return new(97, "Escape removal", "remove a threat and trigger Kamra against the remaining board",
                () => Activate(removal, Escape, 0, Pending.EscapeDestroy));
        if (monster && !Used(PairBear, 0) && TryActivable(state, PairBear, -1, out var pair)
            && v.OppMonsters.Any(c => DestroyScore(c, v, false) > 1))
            yield return new(v.OppMonsters.Any(c => c.IsCode(ThunderKing)) ? 106 : swap ? 112 : 62, "Pair Bear Scare!!",
                "remove a monster without consuming a Thunder starter", () => Activate(pair, PairBear, 0, Pending.PairRemoval));

        foreach (int id in new[] { Shatranga, AngelechyEnlisted, Brionac, CoralDragon, SilentArk })
            if (board && !Used(id, 0) && TryActivableFrom(state, id, CardLocation.MonsterZone, -1, out var effect))
                yield return new(103, $"Effect: {Name(id)}", "clear their strongest legal target",
                    () => Activate(effect, id, 0, Pending.ExtraEffect));
    }
}
