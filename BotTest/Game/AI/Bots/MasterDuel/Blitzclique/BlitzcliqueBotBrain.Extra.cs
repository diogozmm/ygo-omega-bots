using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueExtraRoutes;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique;

public sealed partial class BlitzcliqueBotBrain
{
    private int[] _plannedMaterials = Array.Empty<int>();
    private int _stepBody;
    private bool GenesysRoutes => _variant.LogPrefix == BlitzcliqueVariant.Genesys.LogPrefix;

    private static DynamicCard[] OfferedExtra(IdleCmdData state) =>
        (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).Where(c =>
            (c.CurrentCoordinates.Location & (int)CardLocation.Extra) != 0).ToArray();

    // No immediate removal target: price a body for the next turn, not a fictitious pop.
    // A stranded Ogre under Shifter costs less than a live interruption.
    internal static double FutureSynchro(int id, bool banish, bool discard, bool ladder, int recovery)
    {
        if (id == CoralDragon)
            return 61 + (banish ? 16 : 0) + (discard ? 4 : 0) + (ladder ? 3 : 0) + 5 * recovery;
        if (id == Brionac && !banish && discard) return 59 + 4 * recovery;
        if (id == PrimaDonna && ladder) return 55 + 5 * recovery;
        return 0;
    }

    private double PlannedValue(int id, View v, bool monster, bool board, bool discard, bool ark)
    {
        if (v.BanishInstead && id == Brionac) return 0;
        double now = ExtraScore(id, monster, board, discard, ark, _searchLocked);
        if (!GenesysRoutes || board) return now;
        bool ladder = v.Extra.Contains(Gymir) && (id == CoralDragon
            ? v.InHand(SurgeBlitzclique) || RemainingInDeck(v, SurgeBlitzclique) > 0
            : v.InHand(CrackleBlitzclique) || RemainingInDeck(v, CrackleBlitzclique) > 0);
        return Math.Max(now, FutureSynchro(id, v.BanishInstead, discard, ladder, RecoveryPressure));
    }

    internal (int Id, double Score, string Line) SearchRoute(View v, IEnumerable<int> offered, bool coulomb,
        DynamicCard payment = default)
    {
        if (!GenesysRoutes || _handOnly || _searchLocked || v.Extra.Length == 0 || v.FreeMonsterZones == 0 ||
            v.OppMonsters.Any(Planning.ChainResolution.CanSwap)) return default;
        var hand = v.Hand.ToList();
        hand.Remove(payment);
        if (coulomb && !v.OnMyField(HideoutCoulomb))
            hand.Remove(hand.FirstOrDefault(c => c.IsCode(HideoutCoulomb)));
        var field = v.MyMonsters.Where(c => c.IsFaceup() && !c.Equals(payment)).Select(c => Body.From(c)).ToArray();
        bool placed = v.MySpells.Any(c => c.IsFaceup() && c.IsCode(Steppleader) && !c.Equals(payment));
        bool step = !Used(Steppleader, 1) && (placed || hand.Any(c => c.IsCode(Steppleader)));
        bool monster = coulomb || v.OppMonsters.Count > 0;
        bool ark = v.OppMonsters.Any(c => c.IsFaceup() && c.IsAttack() && c.IsSpecialSummoned);
        (int Id, double Score, string Line) best = default;
        foreach (int id in offered.Distinct().Where(BlitzMonsters.Contains))
        {
            bool normal = !_normalSummonUsed && Body.Of(id).Level is > 0 and <= 4;
            if (!normal && !step) continue;
            void Evaluate(int partner, bool viaStep)
            {
                int left = hand.Count - (partner == 0 ? 0 : 1) - (viaStep && !placed ? 1 : 0);
                var bodies = field.Append(Body.Of(id));
                if (partner != 0) bodies = bodies.Append(Body.Of(partner));
                var routes = Search(bodies, v.Extra, x => PlannedValue(x, v, monster, monster || v.OppField.Any(), left > 0, ark), budget: 96,
                    required: partner == 0 ? new[] { id } : new[] { id, partner });
                foreach (var r in routes.Values)
                {
                    double score = r.Score - (partner == GhostOgre && !v.BanishInstead ? 8 : 0);
                    if (score >= 78 && score > best.Score) best = (id, score, Names[id] + " → " + r.Line);
                }
            }
            Evaluate(0, !normal);
            if (!step || _normalSummonUsed || v.FreeMonsterZones < 2) continue;
            foreach (var c in hand.DistinctBy(c => c.ID))
                if ((IsThunder(c) || c.IsCode(GhostOgre)) && Body.From(c).Level is > 0 and <= 4 ||
                    normal && IsThunder(c)) Evaluate(c.ID, true);
        }
        return best;
    }

    private IEnumerable<IdleCandidate> ExtraActions(IdleCmdData state, View v)
    {
        var offered = OfferedExtra(state);
        var legal = offered.Select(c => c.ID).ToHashSet();
        // Some clients only expose the currently summonable Extra Deck cards.
        var extra = v.Extra.Concat(legal.Except(v.Extra)).Where(ExtraBoss).ToArray();
        if (extra.Length == 0) yield break;
        var bodies = v.MyMonsters.Where(c => c.IsFaceup()).Select(c => Body.From(c))
            .Concat(v.OppMonsters.Where(c => c.IsFaceup() && (c.IsCode(Albaz) || c.HasRace(CardRace.Dragon)))
                .Select(c => Body.From(c, true))).ToArray();
        bool swap = v.OppMonsters.Any(Planning.ChainResolution.CanSwap);
        bool ark = v.OppMonsters.Any(c => c.IsFaceup() && c.IsAttack() && c.IsSpecialSummoned);
        bool board = v.OppField.Any(), monster = v.OppMonsters.Count != 0;
        bool escape = v.OnMyField(Kamra) && (v.InHand(Escape) || v.MySpells.Any(c => c.IsCode(Escape)));
        double Value(int id, int hand)
        {
            if (id == Brionac && v.BanishInstead) return 0;
            if (id == Dingirsu && swap) return 146;
            if (id == Dingirsu && !board && escape && bodies.Count(c => c.Id == Kamra) <= 2)
                return 0; // Keep a live Escape instead of consuming both of its targets.
            if (id == Gymir && bodies.Any(c => c.Id == PrimaDonna)) return 119;
            if (id == AngelechyEnlisted && !extra.Contains(Shatranga)) return 0;
            if (id == Drastrius && swap) return 143;
            if (swap && id is Shatranga or SilentArk or Brionac or CoralDragon or Packbit) return 36;
            return PlannedValue(id, v, monster, board, hand > 0, ark);
        }

        // The offer itself outranks a stale local restriction after a negated activation.
        var routes = legal.Count == 0 ? new Dictionary<int, BlitzcliqueExtraRoutes.Route>() :
            Search(bodies, extra, id => Value(id, v.Hand.Count), legal);
        foreach (var card in offered.Where(c => ExtraBoss(c.ID)))
        {
            routes.TryGetValue(card.ID, out var route);
            double score = route?.Score ?? Value(card.ID, v.Hand.Count);
            if (score <= 0) continue;
            var plan = route?.Line ?? "legal summon offered by Omega";
            yield return new(score, $"Extra: {Name(card)}", plan, () =>
            {
                _plannedMaterials = route?.Materials ?? Array.Empty<int>();
                _extraTarget = card.ID;
                _pending = Pending.ExtraMaterial;
                return card.SpecialSummon();
            });
        }
        if (!GenesysRoutes || _handOnly || v.FreeMonsterZones == 0) yield break;
        var normals = (state.SummonableCards ?? Array.Empty<DynamicCard>()).Where(c =>
            !_normalSummonUsed && c.Level is > 0 and <= 4).DistinctBy(c => c.ID).ToArray();
        bool useStep = TryActivableFrom(state, Steppleader, CardLocation.SpellZone, 1, out var step);
        bool placeStep = !v.OnMyField(Steppleader) && TryActivableFrom(state, Steppleader, CardLocation.Hand, -1, out _);
        var additions = (useStep || placeStep) && !Used(Steppleader, 1)
            ? v.Hand.Where(IsThunder).DistinctBy(c => c.ID).ToArray() : Array.Empty<DynamicCard>();

        BlitzcliqueExtraRoutes.Route? After(bool viaStep, params DynamicCard[] added)
        {
            int left = v.Hand.Count - added.Length - (viaStep && placeStep ? 1 : 0);
            return Search(bodies.Concat(added.Select(c => Body.From(c))), extra,
                    id => Value(id, left), budget: 128, required: added.Select(c => c.ID).ToArray()).Values
                .MaxBy(r => r.Score);
        }

        foreach (var normal in normals)
        {
            var route = After(false, normal);
            if (route == null || route.Score < 65 || normal.IsCode(GhostOgre) && !v.BanishInstead && route.Score < 78) continue;
            yield return new(route.Score + 6, $"Normal Summon {Name(normal)}", "prepare " + route.Line,
                () => NormalSummon(normal));
        }
        foreach (var thunder in additions)
        {
            var best = After(true, thunder);
            DynamicCard follow = default;
            if (v.FreeMonsterZones >= 2)
                foreach (var normal in normals)
                {
                    if (normal.ID == thunder.ID && v.Hand.Count(c => c.ID == normal.ID) < 2) continue;
                    var route = After(true, thunder, normal);
                    if (normal.IsCode(GhostOgre) && !v.BanishInstead && (route?.Score ?? 0) < 78) continue;
                    if (route != null && route.Score > (best?.Score ?? 0)) { best = route; follow = normal; }
                }
            if (best == null || best.Score < 65) continue;
            string why = $"summon {Name(thunder)}" + (follow.ID > 0 ? $" → Normal Summon {Name(follow)}" : "") + " → " + best.Line;
            if (useStep)
                yield return new(best.Score + 7, "Steppleader effect", why, () =>
                {
                    _stepBody = thunder.ID;
                    return Activate(step, Steppleader, 1, Pending.SteppleaderSummon);
                });
            else if (placeStep && TryActivableFrom(state, Steppleader, CardLocation.Hand, -1, out var spell))
                yield return new(best.Score + 7, "Activate Steppleader", why,
                    () => ActivateNoMark(spell, Steppleader, -1, Pending.None));
        }
    }

    private void LogExtra(IdleCmdData state, View view, BotStateHeader header, IEnumerable<IdleCandidate> candidates,
        string selected, double score)
    {
        if (!GenesysRoutes) return;
        var offers = OfferedExtra(state);
        if (offers.Length == 0 && (_handOnly || _idleActions == 1))
            Log(header, "EXTRA", _handOnly ? "No Extra Deck summon offered after a hand-only effect." : "No Extra Deck summon offered.");
        foreach (var card in offers.DistinctBy(c => c.ID))
        {
            string label = $"Extra: {Name(card)}";
            var candidate = candidates.FirstOrDefault(c => c.Label == label);
            string reason = selected == "visible lethal" ? "battle already wins on visible damage" :
                candidate == null && card.IsCode(Dingirsu) && !view.OppField.Any() && view.OnMyField(Kamra) &&
                    (view.InHand(Escape) || view.MySpells.Any(c => c.IsCode(Escape))) ? "preserve Kamra for Escape" :
                candidate == null ? "no useful target, cost unavailable or preserving interaction" :
                $"{candidate.Reason}, base {candidate.Score:0}";
            Log(header, "EXTRA", $"{Name(card)} offered: {reason}. " +
                (label == selected ? "Selected." : $"Declined for {selected} ({score:0.0})."));
        }
    }
}
