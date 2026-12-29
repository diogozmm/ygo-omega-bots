using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique
{
    public sealed partial class BlitzcliqueBotBrain
    {
        private enum OptionKind
        {
            OwnValue,       // our own trigger / recursion / search
            Interruption,   // answers an opponent activation
            FreeValue,      // quick effect worth using at a quiet moment (e.g. opponent's End Phase)
            Ignore
        }

        private sealed record ChainOption(int Index, DynamicCard Card, int Description, OptionKind Kind, double Cost, string Label);

        public override async Task<int> OnSelectChainAsync(DecisionContext<SelectChainData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var cards = context.StateData.SelectableCards ?? Array.Empty<DynamicCard>();
            var descriptions = context.StateData.Descriptions ?? Array.Empty<int>();
            RegisterChainDescriptions(descriptions);

            var options = cards.Select((card, index) => Classify(index, card, descriptions.ElementAtOrDefault(index), view, header)).ToList();
            int choice = await DecideChainAsync(options, view, header, context.StateData.Forced);
            if (choice < 0 && context.StateData.Forced && cards.Length > 0)
                choice = 0;
            foreach (var skipped in options.Where(o => o.Index != choice))
                Log(header, "DECLINED", Planning.ChainResolution.Declined(skipped.Card, skipped.Description, skipped.Index, choice, FindActivator(view)));
            return choice;
        }

        public override async Task<bool> OnSelectEffectYnAsync(DecisionContext<SelectEffectYnData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var option = Classify(0, context.StateData.EffectCard, context.StateData.Description, view, header);
            bool accepted = await DecideChainAsync(new List<ChainOption> { option }, view, header, forced: false) == 0;
            if (!accepted)
                Log(header, "DECLINED", Planning.ChainResolution.Declined(option.Card, option.Description, 0, -1, FindActivator(view)));
            return accepted;
        }

        private void EnsurePlayerIndex(BotStateHeader header)
        {
            if (_botPlayer >= 0)
                return;
            // A decision before our first IdleCmd happens on the opponent's turn (we are going second).
            _botPlayer = header.CurrentPlayer is 0 or 1 ? 1 - header.CurrentPlayer : 1;
        }

        private ChainOption Classify(int index, DynamicCard card, int description, View view, BotStateHeader header)
        {
            var location = (CardLocation)card.CurrentCoordinates.Location;
            bool inHand = (location & CardLocation.Hand) != 0;
            bool onField = (location & (CardLocation.MonsterZone | CardLocation.SpellZone)) != 0;
            bool inGrave = (location & CardLocation.Grave) != 0;
            int id = card.Alias != 0 && OwnCards.Contains(card.Alias) ? card.Alias : card.ID;

            ChainOption Make(OptionKind kind, double cost, string label) => new(index, card, description, kind, cost, label);

            switch (id)
            {
                case Kamra when !inHand:
                case Prison or Escape when !onField:
                case Escape when onField:
                case AngelechyEnlisted or Dingirsu or Drastrius or Archethys or Packbit or CoralDragon or Gymir or PrimaDonna or AlbaLenatus:
                    return Make(OptionKind.OwnValue, 0, Name(id));
                case CrackleBlitzclique when inHand:
                    return Make(OptionKind.Interruption, 0.8, "Crackle (destroy the activating monster + Special Summon)");
                case WhiskerBlitzclique when onField && description == Key(WhiskerBlitzclique, 1):
                    bool emiBounce = view.MyMonsters.Any(monster => monster.IsFaceup() && monster.IsCode(EmiBlitzclique)) && EmiTriggerAvailable;
                    return Make(OptionKind.Interruption, emiBounce ? 0.5 : 1.5, "Whisker negate" + (emiBounce ? " (bouncing Emi re-triggers her)" : ""));
                case WhiskerBlitzclique when inHand:
                    return Make(IsOpponentTurn(header) ? OptionKind.Interruption : OptionKind.OwnValue, 1.0, "Whisker quick Special Summon + destroy");
                // Face-up Continuous Traps: the engine does not always report the effect index, so classify by
                // location (Return Stroke's only field effect is the negate, Alternator's is the quick search).
                case ReturnStroke when onField && card.IsFaceup():
                    return Make(OptionKind.Interruption, 1.5, "Return Stroke negate (Spell)");
                case Breakaway when !inGrave:
                    return Make(IsOpponentTurn(header) || OpponentChained(header) ? OptionKind.Interruption : OptionKind.Ignore, 2.0, "Breakaway (bounce + destroy)");
                case AshBlossom:
                    return Make(OptionKind.Interruption, 2.5, "Ash Blossom");
                case GhostOgre:
                    return Make(OptionKind.Interruption, 2.5, "Ghost Ogre");
                case InfiniteImpermanence:
                    return Make(OptionKind.Interruption, inHand ? 3.0 : 2.5, "Infinite Impermanence");
                case DominusPurge:
                    // From hand it locks DARK/WATER/FIRE monster effects for the rest of the duel (Ash is FIRE).
                    double purgeCost = inHand ? (view.InHand(AshBlossom) || RemainingInDeck(view, AshBlossom) > 0 ? 4.0 : 3.0) : 2.0;
                    return Make(OptionKind.Interruption, purgeCost, "Dominus Purge");
                case DrollAndLockBird:
                    return Make(OptionKind.Interruption, 2.5, "Droll & Lock Bird");
                // ---- Genesys list ----
                case SkullMeister:
                    return Make(OptionKind.Interruption, 2.5, "Skull Meister (negate a GY effect)");
                case ForbiddenChalice:
                    return Make(OptionKind.Interruption, 2.5, "Forbidden Chalice");
                case MysticalSpaceTyphoon or Typhoon:
                    return Make(OptionKind.Interruption, 2.0, Name(id));
                case ToxicBoxfish:
                    return Make(OptionKind.OwnValue, 0, "Toxic Boxfish (banished: negate a face-up opponent card)");
                case VortexTrooper:
                    return Make(OptionKind.OwnValue, 0, "Vortex Trooper (shuffle 2, draw 2)");
                case Alternator or ReturnStroke when onField && card.IsFacedown():
                    return Make(OptionKind.OwnValue, 0, $"flip {Name(id)} face-up");
                case Alternator when onField && card.IsFaceup():
                case Alternator when inGrave:
                case ReturnStroke when inGrave:
                    return Make(OptionKind.FreeValue, 0, Name(id) + " value effect");
            }

            if (IsBlitz(id) || id == HideoutCoulomb || id == EmiBlitzclique)
                return Make(OptionKind.OwnValue, 0, $"{Name(id)} trigger");

            return Make(OptionKind.Ignore, 99, Name(card));
        }

        internal bool SafeEndEffect(View view, DynamicCard card)
        {
            if (!LiveKarmael(view.OppMonsters, view.OppGrave.Count, _karmaelSpent)) return true;
            if (card.IsCode(WhiskerBlitzclique)) return false;
            return Planning.ChainResolution.Evaluate(default, card, view.OppMonsters,
                view.OppGrave.Count, _karmaelSpent).Useful;
        }

        private async Task<int> DecideChainAsync(List<ChainOption> options, View view, BotStateHeader header, bool forced)
        {
            if (options.Count == 0)
                return -1;
            if (_tracker.Shifter.Reconcile(header.CurrentTurn, options.Select(o => o.Card)))
                Log(header, "SHIFTER", "Legal graveyard cost supersedes inferred banishment.");
            view.BanishInstead = _tracker.Shifter.Active(header.CurrentTurn);

            bool opponentTurn = IsOpponentTurn(header);
            var source = FindActivator(view);
            var quick = options.FirstOrDefault(o => o.Card.IsCode(Breakaway) && o.Kind == OptionKind.Interruption);
            var escape = quick != null ? BreakawayEscape(view, source) : default;
            if (quick != null && escape.Cost.ID > 0 && escape.Value >= 4 && !Used(Breakaway, 0))
            {
                _pendingCard = Breakaway;
                MarkInterruptionUsed(quick);
                _bounceCost = escape.Cost;
                // Without a secondary target the original spell itself is still a legal target.
                _tracker.Aim(Breakaway, escape.Destroy.ID > 0 ? escape.Destroy : source);
                _responsesThisTurn++;
                var exposure = Planning.DefensiveSimulator.TargetLoss(view.OppMonsters, view.MyMonsters, escape.Cost, escape.Destroy);
                Log(header, "EVADE", $"Breakaway returns {Name(escape.Cost)}, removal={escape.Destroy.ID}, incoming without body={exposure.Lost}, control ceiling={exposure.Taken}, after removal={exposure.Saved}.");
                return quick.Index;
            }
            bool opponentChained = OpponentChained(header) ||
                options.Any(o => Planning.ChainResolution.Threatened(FindActivator(view), o.Card));

            // 1. Interruptions against an opponent activation.
            var interruptions = options.Where(option => option.Kind == OptionKind.Interruption).ToList();
            if (interruptions.Count > 0 && opponentChained)
            {
                var activator = Planning.ChainResolution.Identify(FindActivator(view), interruptions.Select(o => o.Card),
                    view.OppMonsters, view.OppSpells);
                string activatorName = activator.ID > 0 ? Name(activator) : "an unidentified activation";
                double threat = ActivationThreat(activator, view, header, out string why);
                if (activator.ID == 0) threat = Math.Max(threat, _tracker.SummonThreat(options.Select(o => o.Card), ref why));
                if (IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.BattleStep)
                    threat = Math.Max(threat, Planning.DefensiveSimulator.TargetPressure(activator, view.OppMonsters, view.MyMonsters, view.MyLp, ref why));
                // Omega offers Ash only when the activation adds, summons or sends from the Deck: that is engine
                // access even when we cannot see the card (seen live: both Ash held through Labrynth's turn-1
                // Ashtrashen / Mikumari searches as "activation not visible").
                bool activatorKnown = activator.ID > 0 && OpponentKnowledge.TryGet(activator.Alias != 0 ? activator.Alias : activator.ID, out _);
                if (GenesysRoutes && activator.ID == 0 && interruptions.Any(o => o.Card.IsCode(CrackleBlitzclique)))
                {
                    // Crackle is only offered against a monster effect on their field.
                    // Bound its value without naming a target for Chalice or Breakaway.
                    if (_tracker.PossibleMonster.ID > 0)
                        why += $", possible {Name(_tracker.PossibleMonster)} from field change, not confirmed";
                    var possible = view.OppMonsters.Where(c => c.IsFaceup() && c.HasType(CardType.Effect)).ToArray();
                    if (possible.Length > 0 && possible.All(c => !Planning.ChainResolution.CanSwap(c) &&
                        DestroyScore(c, view, false) >= 4))
                    {
                        threat = Math.Max(threat, Math.Min(7, possible.Min(c => ThreatOf(c, view))));
                        why += ", Crackle confirms a field effect, all possible sources are valuable";
                    }
                }
                bool ashOffered = interruptions.Any(option => option.Card.IsCode(AshBlossom));
                double floored = DeckAccessFloor(threat, activatorKnown, ashOffered);
                if (floored > threat)
                {
                    threat = floored;
                    why += ", Ash is offered so it touches the Deck: engine access";
                }
                bool alreadyAnswering = view.Hand.Concat(view.MyField).Concat(view.MyGrave).Any(card => card.HasStatus(Status.Chaining));
                string activationKey = $"{activator.ID}:{activator.CurrentCoordinates.Location}:{activator.CurrentCoordinates.Sequence}:{header.CurrentTurn}:{_tracker.ResponseWindow}";
                bool alreadyNegated = activator.ID > 0 && activator.Negator.Location != 0;

                if (alreadyNegated || _answeredActivations.Contains(activationKey))
                {
                    Log(header, "PASS", $"{activatorName} is already being answered on this chain; not spending a second interruption on it.");
                }
                else
                {
                    double threshold = ResponseThreshold(view, header, threat, alreadyAnswering, out string thresholdWhy);
                    bool combat = opponentTurn && (DuelPhase)header.CurrentPhase is DuelPhase.Draw or DuelPhase.Standby or DuelPhase.Main1 or DuelPhase.BattleStep;
                    int before = combat ? DamageAfter(view, activator, 0) : 0;
                    var lines = interruptions.Select(option => new
                    {
                        Option = option,
                        Fit = InterruptionFit(option, activator, view, header),
                        Damage = combat ? DamageAfter(view, activator, option.Card.ID, option.Card.IsCode(WhiskerBlitzclique) && option.Description != Key(WhiskerBlitzclique, 1)) : 0,
                        Line = Planning.ChainResolution.Evaluate(activator, option.Card, view.OppMonsters, view.OppGrave.Count, _karmaelSpent)
                    }).ToList();
                    var best = lines.Where(x => x.Fit > 0 && x.Line.Useful)
                        .OrderBy(x => x.Option.Cost - x.Fit - Planning.ChainResolution.ResponsePriority(x.Line, activator, x.Option.Card) - SurvivalBonus(before, x.Damage, view.MyLp))
                        .FirstOrDefault();

                    if (best == null)
                        foreach (var response in lines.Where(x => !x.Line.Useful))
                            Log(header, "HOLD", $"{response.Option.Label} against {activatorName}: {response.Line.Reason}.");
                    if (best != null && combat && before >= view.MyLp && view.MyLp > 0)
                    {
                        Log(header, "DAMAGE", $"Visible pressure {before} → {best.Damage} after {best.Option.Label}, LP {view.MyLp}.");
                        if (best.Damage < view.MyLp) { threshold = Math.Min(threshold, 0); thresholdWhy += ", avoids visible lethal"; }
                    }
                    if (best != null && best.Line.StopsEffect && threat > 0 && Planning.ChainResolution.Threatened(activator, best.Option.Card))
                    {
                        threshold = Math.Min(threshold, threat - best.Option.Cost);
                        thresholdWhy += ", targeted interruption";
                    }
                    if (best != null && threat - best.Option.Cost >= threshold)
                    {
                        _answeredActivations.Add(activationKey);
                        _responsesThisTurn++;
                        _pending = Pending.Interruption;
                        _pendingCard = best.Option.Card.ID;
                        MarkInterruptionUsed(best.Option);
                        Log(header, "RESPOND", $"{best.Option.Label} on {activatorName} ({best.Line.Reason}): threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} >= threshold {threshold:0.0} ({thresholdWhy}).");
                        if (_pendingCard is ForbiddenChalice or InfiniteImpermanence or MysticalSpaceTyphoon or Typhoon or Breakaway)
                            _tracker.Aim(_pendingCard, activator);
                        return best.Option.Index;
                    }

                    if (best != null)
                        Log(header, "PASS", $"Holding {best.Option.Label} against {activatorName}: threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} < threshold {threshold:0.0} ({thresholdWhy}).");
                }
            }

            if (opponentTurn && quick != null && Planning.BattleWindow.Open((DuelPhase)header.CurrentPhase))
            {
                var line = BattleBreakaway(view);
                if (line.First.ID > 0)
                {
                    _pendingCard = Breakaway;
                    MarkInterruptionUsed(quick);
                    _bounceCost = line.Cost;
                    _tracker.Aim(Breakaway, line.First);
                    _responsesThisTurn++;
                    Log(header, "DEFEND", $"Breakaway returns {Name(line.Cost)}, destroys {Name(line.First)}; " +
                        $"incoming {line.Before} -> {line.AfterCost}, projected {line.After} with follow-up {line.Follow.ID}.");
                    return quick.Index;
                }
            }

            var prepare = options.FirstOrDefault(o => o.Kind == OptionKind.FreeValue && o.Card.IsCode(Alternator)
                && (o.Card.CurrentCoordinates.Location & (int)CardLocation.SpellZone) != 0);
            if (opponentTurn && prepare != null &&
                (Planning.ChainResolution.Threatened(source, prepare.Card) ||
                 !opponentChained && (DuelPhase)header.CurrentPhase is DuelPhase.Draw or DuelPhase.Standby or DuelPhase.Main1) &&
                PrepareAlternator(view, Planning.ChainResolution.Threatened(source, prepare.Card)))
            {
                SetPendingForOwn(prepare);
                Log(header, "VALUE", "Alternator: turn a stranded or redundant card into Crackle before removal.");
                return prepare.Index;
            }

            // 2. Our own triggers and recursion.
            bool endWindow = GenesysRoutes && opponentTurn && (DuelPhase)header.CurrentPhase == DuelPhase.End;
            bool SafeToVolunteer(ChainOption option) => !endWindow || SafeEndEffect(view, option.Card);
            var ownBest = options
                .Where(option => option.Kind == OptionKind.OwnValue && SafeToVolunteer(option))
                .Select(option => (Option: option, Value: OwnEffectValue(option, view, header, out string reason), Reason: reason))
                .Where(x => x.Value > 0)
                .OrderByDescending(x => x.Value)
                .FirstOrDefault();
            if (ownBest.Option != null)
            {
                SetPendingForOwn(ownBest.Option);
                // Re-evaluate after the bounce resolves: the planned second target may have moved.
                if (_pending == Pending.EmiTrigger && opponentTurn && Planning.BattleWindow.Open((DuelPhase)header.CurrentPhase))
                {
                    var next = FollowUpTarget(view);
                    if (next.ID > 0) _tracker.Aim(EmiBlitzclique, next);
                }
                Log(header, "TRIGGER", $"{ownBest.Option.Label}: {ownBest.Reason}");
                return ownBest.Option.Index;
            }

            // 3. Free value at a quiet moment (opponent's End Phase, or our Main Phase when nothing is chained).
            var phase = (DuelPhase)header.CurrentPhase;
            bool quiet = !opponentChained && opponentTurn && phase == DuelPhase.End;
            if (quiet)
            {
                foreach (var option in options.Where(option => option.Kind == OptionKind.FreeValue && SafeToVolunteer(option)))
                {
                    double value = FreeValue(option, view, header, out string reason);
                    if (value > 0)
                    {
                        SetPendingForOwn(option);
                        Log(header, "VALUE", $"{option.Label}: {reason}");
                        return option.Index;
                    }
                }

                // Whisker in hand at the opponent's End Phase: only after a Blitzclique destruction this turn.
                var whisker = options.FirstOrDefault(option => option.Card.IsCode(WhiskerBlitzclique) && option.Kind == OptionKind.Interruption &&
                    (option.Card.CurrentCoordinates.Location & (byte)CardLocation.Hand) != 0);
                if (whisker != null && opponentTurn && view.FreeMonsterZones > 0 && !Used(WhiskerBlitzclique, 0) &&
                    (view.OppField.Any(card => DestroyScore(card, view, false) >= 4) ||
                     !view.OnMyField(WhiskerBlitzclique) && (view.ThundersOnField > 0 || view.Hand.Count(IsThunder) > 1)))
                {
                    // Spending the opponent’s once-per-turn answer in End Phase does not clear it for our turn.
                    if (!SafeEndEffect(view, whisker.Card))
                    {
                        Log(header, "HOLD", "Keep Whisker: Karmael can replace it and refresh next turn.");
                        return forced ? 0 : -1;
                    }
                    _pendingCard = WhiskerBlitzclique;
                    _pending = Pending.WhiskerSummon;
                    MarkUsed(WhiskerBlitzclique, 0);
                    Log(header, "VALUE", "Whisker at the opponent's End Phase: Special Summon Thunders and destroy their best cards before our turn.");
                    return whisker.Index;
                }
            }

            await Task.CompletedTask;
            return forced ? 0 : -1;
        }

        /// <summary>The opponent card currently on the chain (public: it has been activated).</summary>
        private DynamicCard FindActivator(View view) => _tracker.Activator;

        /// <summary>How dangerous the current opponent activation is, from public information only.</summary>
        private double ActivationThreat(DynamicCard activator, View view, BotStateHeader header, out string why)
        {
            if (activator.IsCode(Planning.ChainResolution.TwinTwisters))
                return Planning.ChainResolution.TwisterThreat(activator, view.MySpells, view.BanishInstead, out why);
            var reasons = new List<string>();
            double threat;
            ThreatRole role = ThreatRole.Minor;
            int id = activator.Alias != 0 && OpponentKnowledge.TryGet(activator.Alias, out _) ? activator.Alias : activator.ID;

            if (activator.ID > 0 && OpponentKnowledge.TryGet(id, out var info))
            {
                threat = info.Value;
                role = info.Role;
                reasons.Add($"{info.Role}");
            }
            else if (activator.ID > 0)
            {
                threat = activator.HasType(CardType.Monster)
                    ? (activator.IsExtraCard() ? 6 : 4.5)
                    : activator.HasType(CardType.Trap) ? 6 : 5;
                reasons.Add("unknown card, typed estimate");
            }
            else
            {
                threat = 4;
                reasons.Add("activation not visible");
            }

            if (id == Cyclone)
            {
                threat = CycloneThreat(activator, view);
                reasons.Add("Cosmic Cyclone: evaluate the threatened back row");
            }
            switch (_matchup)
            {
                case Matchup.Lunalight:
                    bool fusionOnField = view.OppMonsters.Any(card => card.IsFaceup() && card.HasType(CardType.Fusion));
                    if (role == ThreatRole.Extender && fusionOnField) { threat -= 1; reasons.Add("only extends an established Fusion line"); }
                    if (role is ThreatRole.Enabler or ThreatRole.EngineAccess && !fusionOnField) { threat += 1; reasons.Add("enables their first Fusion"); }
                    break;
                case Matchup.SkyStriker:
                    if (view.SpellsInOppGrave >= 3 && role is ThreatRole.EngineAccess or ThreatRole.Recurring) { threat += 1; reasons.Add($"{view.SpellsInOppGrave} Spells in GY power it up"); }
                    if (role == ThreatRole.Minor) { threat -= 0.5; reasons.Add("saving interaction for a recurring-advantage play"); }
                    break;
                case Matchup.Exosister:
                    if (OpponentKnowledge.ExosisterMainMonsters.Contains(id) && activator.HasType(CardType.Monster)) { threat += 1; reasons.Add("Exosister effect can become a quick Xyz"); }
                    if (OpponentKnowledge.ExosisterXyz.Contains(id)) { threat += 0.5; reasons.Add("Xyz payoff on the field"); }
                    break;
            }

            if (_matchup == Matchup.WhiteForest || OpponentKnowledge.ArchetypeOf(id) == Matchup.WhiteForest)
                threat = WhiteForestRules.AdjustThreat(threat, role, activator, view.OppMonsters, reasons);

            if (IsOpponentTurn(header) && _responsesThisTurn == 0 && view.OppHandCount >= 4 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1)
            {
                threat += 1;
                reasons.Add("early in their turn with a full hand: likely engine access");
            }

            // Imperm and our other answers last one turn: their attackers matter only on their turn (seen live:
            // this bonus fired in our own Draw Phase and spent Imperm on a monster they bounced right after).
            if (LethalBonusApplies(IsOpponentTurn(header), OpponentFieldAttack(view), view.MyLp))
            {
                threat += 2;
                reasons.Add("their board is close to lethal");
            }

            // On our turn an Extra Deck monster that activates was just summoned: its trigger hits our board
            // (seen live: Black Rose Moonlight Dragon bounced Emi while Imperm stayed Set).
            if (!IsOpponentTurn(header) && activator.ID > 0 && activator.IsExtraCard() && (activator.CurrentCoordinates.Location & (byte)CardLocation.MonsterZone) != 0)
            {
                threat += 0.5;
                reasons.Add("Extra Deck monster summoned on our turn, its trigger hits our board");
            }

            why = string.Join(", ", reasons);
            return threat;
        }

        /// <summary>An activation we cannot identify, but that Ash can answer, is at least engine access.</summary>
        internal static double DeckAccessFloor(double threat, bool activatorKnown, bool ashOffered) =>
            BotTest.Game.AI.Brains.ResponseRules.DeckAccessFloor(threat, activatorKnown, ashOffered);

        internal static bool LethalBonusApplies(bool opponentTurn, int opponentAttack, int myLp) => BotTest.Game.AI.Brains.ResponseRules.LethalBonusApplies(opponentTurn, opponentAttack, myLp);

        private double ResponseThreshold(View view, BotStateHeader header, double threat, bool alreadyAnswering, out string why)
        {
            int interruptionsLeft = view.Hand.Count(card => card.IsCode(HandTraps) || card.IsCode(CrackleBlitzclique) || card.IsCode(InfiniteImpermanence))
                + view.MySpells.Count(card => card.IsCode(InfiniteImpermanence) || card.IsCode(DominusPurge) || card.IsCode(Breakaway) ||
                    card.IsCode(ForbiddenChalice) || card.IsCode(SpellTrapRemoval))
                + view.MyMonsters.Count(card => card.IsCode(WhiskerBlitzclique));
            double threshold = ResponseThresholdFor(_responsesThisTurn, alreadyAnswering, interruptionsLeft, threat,
                IsOpponentTurn(header), view.OppHandCount, out why);
            int pressure = Planning.DefensiveSimulator.Visible(view.OppMonsters, view.MyMonsters);
            if (!alreadyAnswering && IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.BattleStep
                && EmergencyThreshold(threshold, pressure, view.MyLp) < threshold)
            {
                why += ", protect against lethal before the next summon";
                return EmergencyThreshold(threshold, pressure, view.MyLp);
            }
            return threshold;
        }

        /// <summary>Net threat (threat - cost) an activation needs before we spend an interruption on it.</summary>
        internal static double EmergencyThreshold(double threshold, int pressure, int lp) =>
            lp > 0 && pressure > 0 && pressure + 2500 >= lp
                ? Math.Min(threshold, pressure >= lp ? 1 : 2.5) : threshold;

        internal static double ResponseThresholdFor(int responsesThisTurn, bool alreadyAnswering, int interruptionsLeft, double threat,
            bool opponentTurn, int opponentHand, out string why)
        {
            var reasons = new List<string>();
            double threshold = 3.0;

            if (responsesThisTurn > 0) { threshold += responsesThisTurn; reasons.Add($"{responsesThisTurn} interruption(s) already used this turn"); }
            if (alreadyAnswering) { threshold += 1.5; reasons.Add("we already have a card on this chain"); }
            if (interruptionsLeft <= 1 && threat < 7) { threshold += 1; reasons.Add("last interruption, saving it for a bigger threat"); }
            if (!opponentTurn) { threshold += 1; reasons.Add("our turn: only protect the combo from real threats"); }
            if (opponentHand <= 1)
            {
                threshold -= 0.5;
                reasons.Add(opponentTurn ? "they are almost out of cards, this is likely their real play" : "they are almost out of cards, this is their last resource");
            }

            why = reasons.Count > 0 ? string.Join(", ", reasons) : "base";
            return threshold;
        }

        /// <summary>How well an interruption fits the activation (0 = does not fit / would be wasted).</summary>
        private double InterruptionFit(ChainOption option, DynamicCard activator, View view, BotStateHeader header)
        {
            bool activatorIsFieldMonster = activator.ID > 0 && activator.HasType(CardType.Monster) && (activator.CurrentCoordinates.Location & (byte)CardLocation.MonsterZone) != 0;

            switch (option.Card.ID)
            {
                case CrackleBlitzclique:
                    return view.FreeMonsterZones > 0 || activatorIsFieldMonster ? 1.0 : 0; // also builds our board
                case WhiskerBlitzclique when option.Description == Key(WhiskerBlitzclique, 1):
                    return 0.9;
                case WhiskerBlitzclique:
                    return view.OppField.Any(card => DestroyScore(card, view, false) >= 3) ? 0.8 : 0;
                case InfiniteImpermanence:
                    return ImpermanenceFit(activatorIsFieldMonster, OpponentKnowledge.Untargetable(activator.ID, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells)), IsOpponentTurn(header),
                        view.OppMonsters.Any(card => card.IsFaceup() && card.HasType(CardType.Effect) && ThreatOf(card, view) >= 6));
                case Breakaway:
                    bool canBounce = view.MyMonsters.Any(card => card.IsFaceup() && card.HasRace(CardRace.Thunder));
                    return canBounce && DestroyScore(activator, view, true) > 0.1 ? 0.5 : 0;
                case DrollAndLockBird:
                    return IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase is DuelPhase.Main1 ? 0.7 : 0;
                case ForbiddenChalice:
                    return activatorIsFieldMonster && activator.IsFaceup() && !activator.IsDisabled() &&
                        !OpponentKnowledge.Untargetable(activator.ID, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells)) ? 0.6 : 0;
                case MysticalSpaceTyphoon:
                case Typhoon:
                    // Destroy the Spell/Trap being activated (a Continuous / Field Spell loses its effect), or a real
                    // face-up S/T threat when the activation is something else.
                    bool activatorIsSpellTrap = activator.ID > 0 && (activator.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0;
                    if (activatorIsSpellTrap && (option.Card.IsCode(MysticalSpaceTyphoon) || activator.IsFaceup()))
                        return activator.HasType(CardType.Continuous) || activator.HasType(CardType.Field) || activator.HasType(CardType.Equip) ? 0.9 : 0.4;
                    return 0;
                default:
                    return 0.5; // Ash / Ghost Ogre / Purge / Return Stroke: Omega only offers them when they apply
            }
        }

        /// <summary>
        /// Imperm against the current activation. When the activation is not a monster on the field, Imperm hits a
        /// different monster, and only on their turn is that worth it (on ours the side target has not acted yet:
        /// seen live, Imperm on Black Rose Moonlight Dragon in our Draw Phase, then Big Welcome bounced the Dragon).
        /// </summary>
        internal static double ImpermanenceFit(bool activatorIsFieldMonster, bool activatorUntargetable, bool opponentTurn, bool strongSideTarget)
        {
            if (activatorIsFieldMonster && !activatorUntargetable)
                return 0.6;
            return opponentTurn && strongSideTarget ? 0.2 : 0;
        }

        private void MarkInterruptionUsed(ChainOption option)
        {
            switch (option.Card.ID)
            {
                case CrackleBlitzclique:
                    MarkUsed(CrackleBlitzclique, 0);
                    _pending = Pending.CrackleReveal;
                    break;
                case WhiskerBlitzclique when option.Description == Key(WhiskerBlitzclique, 1):
                    MarkUsed(WhiskerBlitzclique, 1);
                    _pending = Pending.WhiskerNegate;
                    break;
                case WhiskerBlitzclique:
                    MarkUsed(WhiskerBlitzclique, 0);
                    _pending = Pending.WhiskerSummon;
                    break;
                case ReturnStroke:
                    MarkUsed(ReturnStroke, 1);
                    _pending = Pending.ReturnStrokeNegate;
                    break;
                case Breakaway:
                    MarkUsed(Breakaway, 0);
                    _pending = Pending.BreakawayDestroy;
                    break;
            }
        }

        /// <summary>Value of one of our own optional effects (triggers, GY recursion). 0 = do not use.</summary>
        private double OwnEffectValue(ChainOption option, View view, BotStateHeader header, out string reason)
        {
            int id = option.Card.ID;
            bool exosisterRisk = ExosisterGraveTrigger(view);
            var location = (CardLocation)option.Card.CurrentCoordinates.Location;
            bool inGrave = (location & CardLocation.Grave) != 0;

            if (id is Prison or Escape or Kamra || ExtraBoss(id))
            {
                reason = "hybrid engine: " + Name(id);
                bool field = (location & (CardLocation.MonsterZone | CardLocation.SpellZone)) != 0;
                bool enemy = view.OppMonsters.Any(c => c.IsFaceup());
                return id switch
                {
                    Prison or Escape when !field => RemainingInDeck(view, Kamra) > 0 && view.FreeMonsterZones > 0 ? 10 : 0,
                    Escape => view.OnMyField(Kamra) && view.OppField.Any(c => DestroyScore(c, view, true) >= 3)
                        && (OpponentChained(header) || IsOpponentTurn(header) && view.OppMonsters.Count >= 2) ? 8 : 0,
                    Kamra => view.OppMonsters.Count > 0 && (view.OppMonsters.Count >= view.MyMonsters.Count ||
                        Planning.DefensiveSimulator.Visible(view.OppMonsters, view.MyMonsters) >= view.MyLp) ? 9 : 0,
                    AngelechyEnlisted => view.Extra.Contains(Shatranga) && !_handOnly ? 9 : 0,
                    Dingirsu => view.OppField.Any() || view.OnMyField(Dingirsu) && IsOpponentTurn(header) ? 10 : 0,
                    Drastrius => enemy || OpponentChained(header) ? 9 : 0,
                    Packbit => enemy && view.Hand.Count > 0 ? 8 : 0,
                    Gymir => OpponentChained(header) ? 9 : 0,
                    Archethys when option.Description == Key(Archethys, 1) => IsOpponentTurn(header) && view.Hand.Count >= 2 && enemy ? 6 : 0,
                    Archethys or CoralDragon or AlbaLenatus => _searchLocked ? 0 : 7,
                    PrimaDonna => view.OppBanished.Count > 0 && !_searchLocked ? 4 : 0,
                    _ => 0
                };
            }

            // Effects that move a card out of our GY give a face-up Exosister a free instant Xyz.
            bool movesOutOfGrave = inGrave || (id == Steppleader && option.Description == Key(Steppleader, 0));
            if (movesOutOfGrave && exosisterRisk)
            {
                bool critical = id == ReturnStroke || (id == Steppleader && view.MyGrave.Any(card => card.IsCode(EmiBlitzclique)) && EmiTriggerAvailable);
                if (!critical)
                {
                    reason = "skipped: an Exosister on their field would Xyz in response to a card leaving the GY";
                    Log(header, "HOLD", $"{option.Label} {reason}.");
                    return 0;
                }
            }

            if (id is Alternator or ReturnStroke && option.Card.IsFacedown())
            {
                // A face-down Continuous Trap does nothing; flip it when its effects become live.
                reason = id == ReturnStroke
                    ? "flip Return Stroke: protects Blitzclique monsters and enables the Spell negate"
                    : "flip Alternator: -300 ATK/DEF per Thunder and its quick search";
                return IsOpponentTurn(header) || id == ReturnStroke ? 4 : 2;
            }

            switch (id)
            {
                case EmiBlitzclique when option.Description == Key(EmiBlitzclique, 0) || (location & CardLocation.Hand) != 0:
                    double target = BestDestroyTarget(view, false, false, targeting: true, out var best);
                    reason = $"Emi added to hand: destroy {Describe(best)} and Special Summon";
                    if (target <= 0)
                    {
                        reason = $"skipped: the only targets are our own live cards (best {Describe(best)})";
                        Log(header, "HOLD", $"Emi trigger {reason}.");
                        return 0;
                    }
                    return view.FreeMonsterZones > 0 ? 10 : 0;
                case SurgeBlitzclique:
                    reason = "search a Blitzclique monster";
                    return _searchLocked ? 0 : 6;
                case EmiBlitzclique:
                    reason = "search a Blitzclique Trap";
                    return _searchLocked ? 0 : 6;
                case GrainBlitzclique:
                    reason = "search Coulomb / a Blitzclique Spell";
                    return _searchLocked ? 0 : 5.5;
                case CrackleBlitzclique when view.BanishInstead:
                    reason = "Dimension Shifter prevents graveyard setup";
                    return 0;
                case CrackleBlitzclique:
                    reason = "send a Blitzclique Spell/Trap to the GY (sets up its GY effect)";
                    return 5;
                case Steppleader when option.Description == Key(Steppleader, 0):
                    reason = "add a Thunder from the GY to hand";
                    return view.MyGrave.Any(IsThunder) ? 6 : 0;
                case HideoutCoulomb when inGrave && Used(HideoutCoulomb, 2):
                    reason = "Coulomb recovery already spent";
                    return 0;
                case HideoutCoulomb:
                case Breakaway:
                case Steppleader:
                case Overvolt:
                    reason = "return to hand after a Blitzclique destruction (free card)";
                    return 5;
                case ToxicBoxfish:
                {
                    double negate = BestNegateTarget(view, out var negTarget);
                    reason = negate >= 2 ? $"negate {Describe(negTarget)} (threat {negate:0.0}) until the End Phase" : "no face-up opponent card worth negating";
                    return negate >= 2 ? 6 : 0;
                }
                case VortexTrooper:
                {
                    int dead = view.Hand.Count(card => KeepValue(card, view, header) <= 3);
                    reason = dead >= 2 ? $"shuffle 2 of {dead} low-value hand cards, draw 2" : "fewer than 2 low-value cards in hand, keep the hand";
                    return dead >= 2 ? 5 : 0;
                }
                case WhiskerBlitzclique when (location & CardLocation.MonsterZone) != 0:
                    reason = "optional Whisker destruction";
                    return view.OppField.Any(c => DestroyScore(c, view, false) >= 1) ? 6 : 0;
                case WhiskerBlitzclique:
                    // Some engines only offer this effect as a quick response, including the last End Phase window.
                    bool push = header.CurrentTurn > 1 && (DuelPhase)header.CurrentPhase is DuelPhase.BattleStart or DuelPhase.BattleStep &&
                        !view.OppMonsters.Any() && DirectDamage(view) < view.OppLp;
                    bool expiring = (DuelPhase)header.CurrentPhase == DuelPhase.End && !view.OnMyField(WhiskerBlitzclique);
                    reason = push ? "add direct damage" : "use the expiring destruction window";
                    return (push || expiring) && !Used(WhiskerBlitzclique, 0) && view.FreeMonsterZones > 0 &&
                        SafeEndEffect(view, option.Card) && !HoldBoard(view) ? 6 : 0;
            }

            reason = "own effect";
            return 3;
        }

        private double FreeValue(ChainOption option, View view, BotStateHeader header, out string reason)
        {
            int id = option.Card.ID;
            bool exosisterRisk = ExosisterGraveTrigger(view);
            bool inGrave = (option.Card.CurrentCoordinates.Location & (byte)CardLocation.Grave) != 0;

            if (id == Alternator && !inGrave)
            {
                var fodder = AlternatorFodder(view).OrderBy(card => KeepValue(card, view, header)).FirstOrDefault();
                double want = new[] { EmiBlitzclique, WhiskerBlitzclique, SurgeBlitzclique, GrainBlitzclique, CrackleBlitzclique }
                    .Where(thunder => RemainingInDeck(view, thunder) > 0).Select(thunder => NeedScore(thunder, view, header)).DefaultIfEmpty(0).Max();
                reason = $"shuffle {Name(fodder)} for a Thunder before our turn";
                return fodder.ID > 0 && want - KeepValue(fodder, view, header) >= 1.5 && !_searchLocked ? 4 : 0;
            }

            if (exosisterRisk)
            {
                reason = "Exosister on the field";
                return 0;
            }

            if (id == Alternator && inGrave)
            {
                reason = "banish from GY: search Coulomb / Blitzclique Spell for next turn";
                return IsOpponentTurn(header) && !_searchLocked ? 4 : 0;
            }

            if (id == ReturnStroke && inGrave)
            {
                bool emiBack = view.MyGrave.Concat(view.MyMonsters).Any(card => card.IsCode(EmiBlitzclique));
                reason = "banish from GY: return a Blitzclique monster to hand for next turn";
                return IsOpponentTurn(header) && view.MyGrave.Any(card => card.IsCode(BlitzMonsters)) ? (emiBack ? 5 : 3) : 0;
            }

            reason = "";
            return 0;
        }

        private void SetPendingForOwn(ChainOption option)
        {
            int id = option.Card.ID;
            int effect = option.Description > 0 && option.Description / 16 == id ? option.Description % 16 : 0;
            if (id is Prison or Escape && (option.Card.CurrentCoordinates.Location & (int)CardLocation.SpellZone) == 0)
                effect = 1;
            if (id == HideoutCoulomb && (option.Card.CurrentCoordinates.Location & (int)CardLocation.Grave) != 0)
                effect = 2;
            if (id == Alternator && option.Kind == OptionKind.FreeValue)
                effect = (option.Card.CurrentCoordinates.Location & (int)CardLocation.Grave) != 0 ? 2 : 1;
            if (id == Kamra) effect = 1;
            MarkUsed(id, effect);
            _pendingCard = id;
            _pending = id switch
            {
                Prison or Escape when effect == 1 => Pending.UnchainedRecruit,
                Escape => Pending.EscapeDestroy,
                Kamra => Pending.KamraWipe,
                _ when ExtraBoss(id) => Pending.ExtraEffect,
                EmiBlitzclique when effect == 0 => Pending.EmiTrigger,
                Steppleader when effect == 0 => Pending.SteppleaderAdd,
                ToxicBoxfish => Pending.BoxfishNegate,
                VortexTrooper => Pending.VortexShuffle,
                Alternator when effect == 1 => Pending.AlternatorSearch,
                Alternator => Pending.AlternatorGraveSearch,
                ReturnStroke => Pending.ReturnStrokeRecover,
                WhiskerBlitzclique => Pending.WhiskerSummon,
                _ => Pending.OnFieldSearch
            };
        }
    }
}
