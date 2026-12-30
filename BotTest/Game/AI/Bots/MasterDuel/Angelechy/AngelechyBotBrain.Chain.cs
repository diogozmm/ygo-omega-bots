using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    public sealed partial class AngelechyBotBrain
    {
        private enum OptionKind
        {
            OwnTrigger,     // our own trigger (placement, revive, draw...)
            Interruption,   // answers an opponent activation
            Defense,        // proactive response to the Battle Phase
            Engine,         // our quick engine plays (e4, Verdict GY, Disturbance GY)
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
            int choice = DecideChain(options, view, header);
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
            bool accepted = DecideChain(new List<ChainOption> { option }, view, header) == 0;
            if (!accepted)
                Log(header, "DECLINED", Planning.ChainResolution.Declined(option.Card, option.Description, 0, -1, FindActivator(view)));
            return accepted;
        }

        private ChainOption Classify(int index, DynamicCard card, int description, View view, BotStateHeader header)
        {
            bool inHand = At(card, CardLocation.Hand);
            bool inGrave = At(card, CardLocation.Grave);
            bool onSpellZone = OnSpellZone(card);
            bool onMonsterZone = At(card, CardLocation.MonsterZone);
            int id = card.ID;
            int effect = description > 0 && description / 16 == id ? description % 16 : -1;
            ChainOption Make(OptionKind kind, double cost, string label) => new(index, card, description, kind, cost, label);

            switch (id)
            {
                // ---- Own triggers ----
                case Shatranga or Castellan or Bastion or Destrier when onSpellZone:
                    return Make(OptionKind.OwnTrigger, 0, $"{Name(id)} placed trigger");
                case Problem when onSpellZone:
                    return Make(OptionKind.OwnTrigger, 0, "Problem: return a destroyed piece's partner and Special Summon it");
                case EndgameProblem when onSpellZone && effect == 1:
                    return Make(OptionKind.OwnTrigger, 0, "Endgame Problem draw");
                case EndgameProblem when onSpellZone && effect == 4:
                    return Make(OptionKind.Interruption, 0.2, "Endgame Problem: banish their Special Summoned monster");
                case EndgameProblem when onSpellZone:
                    return Make(OptionKind.OwnTrigger, 0, "Endgame Problem");
                case Enlisted or Seneschal when onMonsterZone || effect >= 0 && !inHand:
                    return Make(OptionKind.OwnTrigger, 0, $"{Name(id)} trigger");
                case ChaosAngel or Legatia when onMonsterZone && effect != 1:
                    return Make(OptionKind.OwnTrigger, 0, $"{Name(id)} on-summon effect");
                case Legatia:
                    return Make(OptionKind.Ignore, 0, "Legatia End Phase (no Centur-Ion to place)");
                case CrystronPhoenix when effect == 1 || inGrave:
                    return Make(OptionKind.OwnTrigger, 0, "Crystron Phoenix: destroyed, Special Summon a monster from our GY");
                case CrystronPhoenix:
                    return Make(OptionKind.OwnTrigger, 0, "Crystron Phoenix: banish their Spells/Traps on the field and in the GY");
                case DoomedDragon:
                    return Make(OptionKind.OwnTrigger, 0, "Snake-Eyes Doomed Dragon: place a face-up monster in its owner's S/T Zone");

                // ---- Quick engine plays ----
                case OpeningToE4:
                    return Make(OptionKind.Engine, 0, inHand ? "Opening to e4 from hand (opponent's first Standby Phase)" : "Opening to e4");
                case Verdict when inGrave:
                    return Make(OptionKind.Engine, 0, "Verdict (GY): send an Angelechy card, place a piece");
                case Disturbance when inGrave:
                    return Make(OptionKind.Engine, 0, "Disturbance (GY): search an Angelechy Spell/Trap");
                case Verdict when onSpellZone:
                    return Make(OptionKind.Interruption, view.AngelechyMonsterCardsOnField >= 5 ? 2.5 : 1.8, view.AngelechyMonsterCardsOnField >= 5 ? "Verdict (banish all their cards)" : "Verdict (negate 1 face-up card)");
                case Disturbance when onSpellZone:
                    return Make(OptionKind.Interruption, 2.2, "Disturbance (give Enlisted away, negate adjacent cards)");

                // ---- Interruptions ----
                case AshBlossom:
                    return Make(OptionKind.Interruption, 2.5, "Ash Blossom");
                case GhostOgre:
                    return Make(OptionKind.Interruption, 2.4, "Ghost Ogre");
                case GhostMourner:
                    return Make(OptionKind.Interruption, 2.2, "Ghost Mourner");
                case DrollAndLockBird:
                    return Make(OptionKind.Interruption, 2.5, "Droll & Lock Bird");
                case ForbiddenChalice when inHand || onSpellZone:
                    return Make(OptionKind.Interruption, 1.5, Name(id));
                case EffectVeiler when inHand && !_lockLightEarthWind && IsOpponentTurn(header) &&
                    (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.Main2:
                    return Make(OptionKind.Interruption, 2.3, "Effect Veiler");
                case DominusPurge:
                    // From hand: no DARK/WATER/FIRE monster effects for the Duel (Ash Blossom, Seneschal, BWAD, Kusanagi, Chaos Angel).
                    // Genesys: Skull Meister (DARK), Crystron Phoenix (WATER), Doomed Dragon (FIRE) are the effects at stake.
                    return Make(OptionKind.Interruption, inHand ? (DarkWaterFireLeft(view) ? 3.8 : 3.0) : 1.8, inHand ? "Dominus Purge from hand" : "Dominus Purge");
                case DominusImpulse:
                    // From hand: no LIGHT/EARTH/WIND monster effects for the Duel: every Angelechy monster effect, Ogre, Veiler, Mourner, Droll, Hyperion.
                    return Make(OptionKind.Interruption, inHand ? 4.8 : 1.8, inHand ? "Dominus Impulse from hand" : "Dominus Impulse");
                case SkullMeister:
                    return Make(OptionKind.Interruption, 2.0, "Skull Meister (negate their GY effect)");
                case PsyFramegearDelta:
                    return Make(OptionKind.Interruption, 2.1, "PSY-Framegear Delta (negate + destroy their Spell)");
                case Typhoon:
                    return Make(OptionKind.Interruption, 1.6, inHand ? "Typhoon from hand" : "Typhoon");
                case DominusSpark when inHand || onSpellZone:
                case BookOfEclipse when onSpellZone:
                    return Make(OptionKind.Defense, 0, Name(id));
                case Hyperion when onMonsterZone:
                    return Make(OptionKind.Interruption, 1.2, "Masterflare Hyperion (banish a Fairy, banish 1 card)");
                case BlackWingedAssaultDragon when onMonsterZone:
                    return Make(OptionKind.Interruption, 1.0, "Black-Winged Assault Dragon (destroy all)");
            }

            if (IsAngelechy(id))
                return Make(OptionKind.OwnTrigger, 0, $"{Name(id)} effect");
            return Make(OptionKind.Ignore, 99, Name(id));
        }

        private int DecideChain(List<ChainOption> options, View view, BotStateHeader header)
        {
            if (options.Count == 0)
                return -1;
            if (_tracker.Shifter.Reconcile(header.CurrentTurn, options.Select(o => o.Card)))
                Log(header, "SHIFTER", "Legal graveyard cost supersedes inferred banishment.");

            bool opponentTurn = IsOpponentTurn(header);
            bool opponentChained = OpponentChained(header) ||
                options.Any(o => Planning.ChainResolution.Threatened(FindActivator(view), o.Card));
            if (opponentTurn && Planning.BattleWindow.Open((DuelPhase)header.CurrentPhase))
            {
                var defense = new Planning.BattleWindow(view.OppMonsters, view.MyMonsters, view.MyLp, view.Attacker, view.Defender);
                var wipe = options.FirstOrDefault(o => o.Kind == OptionKind.Interruption && o.Card.IsCode(Verdict));
                if (defense.Lethal && wipe != null && view.AngelechyMonsterCardsOnField >= 5 && !_used.Contains("VER1") &&
                    defense.Attackers.Any(c => !AngelechyInteraction.Unaffected(c)))
                {
                    _respondingWith = Verdict;
                    _used.Add("VER1");
                    _responsesThisTurn++;
                    Log(header, "DEFEND", $"Verdict: banish affected attackers against {defense.Damage} incoming.");
                    return wipe.Index;
                }
                int survival = DefendWithSparkOrEclipse(options, defense, view, header);
                if (survival >= 0)
                    return survival;
            }
            var phase = (DuelPhase)header.CurrentPhase;

            // 1. Answer the opponent's activation.
            var interruptions = options.Where(option => option.Kind == OptionKind.Interruption).ToList();
            if (interruptions.Count > 0 && opponentChained)
            {
                int pick = DecideInterruption(interruptions, view, header);
                if (pick >= 0)
                    return pick;
            }

            var veiler = interruptions.FirstOrDefault(o => o.Card.IsCode(EffectVeiler));
            if (veiler != null && !options.Any(o => o.Card.IsCode(EndgameProblem) && o.Description == Key(EndgameProblem, 4)))
            {
                int pick = VeilerResponse(veiler, view, header, phase);
                if (pick >= 0) return pick;
            }

            // Endgame 4+ banish and other "when they Special Summon" triggers come without an opponent chain.
            bool OnlyImmuneSummons()
            {
                var fresh = _newOppCards.Where(c => At(c, CardLocation.MonsterZone) && c.IsFaceup()).ToList();
                return fresh.Count > 0 && fresh.All(AngelechyInteraction.Unaffected);
            }
            var endgameBanish = options.FirstOrDefault(option => option.Card.IsCode(EndgameProblem) && option.Description == Key(EndgameProblem, 4));
            if (endgameBanish != null && !OnlyImmuneSummons())
            {
                _used.Add("EG4");
                Log(header, "RESPOND", "Endgame Problem 4+: banishing the monster they just Special Summoned.");
                return endgameBanish.Index;
            }
            var mourner = options.FirstOrDefault(option => option.Card.IsCode(GhostMourner));
            if (mourner != null && !_used.Contains("MOURNER"))
            {
                // Also on our own turn: it is the answer we counted on when forcing an Exosister transformation.
                var summoned = _newOppCards.Where(card => At(card, CardLocation.MonsterZone) && card.IsFaceup() && !AngelechyInteraction.Unaffected(card)).OrderByDescending(card => ThreatOf(card, view)).FirstOrDefault();
                double threat = summoned.ID > 0 ? ThreatOf(summoned, view) + MatchupSummonBonus(summoned, view) : 0;
                if (threat >= (opponentTurn ? 6.0 : 6.5))
                {
                    _used.Add("MOURNER");
                    _respondingWith = GhostMourner;
                    _tracker.Aim(GhostMourner, summoned);
                    _responsesThisTurn++;
                    Log(header, "RESPOND", $"Ghost Mourner on {Describe(summoned)} (threat {threat:0.0}): negate it, and they take its ATK if it leaves the field.");
                    return mourner.Index;
                }
            }

            // Droll & Lock Bird is offered right after they add a card from the Deck, often with no chain open.
            var droll = options.FirstOrDefault(option => option.Card.IsCode(DrollAndLockBird));
            if (droll != null && opponentTurn && !opponentChained)
            {
                var added = _newOppCards.FirstOrDefault(card => card.ID > 0);
                bool mainPhase = phase is DuelPhase.Main1 or DuelPhase.Main2;
                bool engineStillToCome = view.OppHandCount >= 3 && phase == DuelPhase.Main1;
                bool comboDeck = _matchup is Matchup.Lunalight or Matchup.SkyStriker or Matchup.Exosister or Matchup.WhiteForest or Matchup.Unknown;
                if (mainPhase && engineStillToCome && comboDeck)
                {
                    _responsesThisTurn++;
                    _searchLocked = true; // Droll applies to both players.
                    Log(header, "RESPOND", $"Droll & Lock Bird after their first search: {view.OppHandCount} cards in hand in Main Phase 1, every further search this turn is shut off.");
                    return droll.Index;
                }
                Log(header, "PASS", $"Holding Droll & Lock Bird: {(mainPhase ? $"only {view.OppHandCount} card(s) in their hand, the line is mostly committed" : "not in their Main Phase")}.");
            }

            // 2. Our own triggers.
            var own = options.Where(option => option.Kind == OptionKind.OwnTrigger)
                .Select(option => (Option: option, Value: OwnTriggerValue(option, view, header, out string reason), Reason: reason))
                .Where(x => x.Value > 0)
                .OrderByDescending(x => x.Value)
                .FirstOrDefault();
            if (own.Option != null)
            {
                MarkTriggerUsed(own.Option);
                Log(header, "TRIGGER", $"{own.Option.Label}: {own.Reason}");
                return own.Option.Index;
            }

            // 3. Quick engine plays on the opponent's turn.
            if (opponentTurn)
            {
                int engine = DecideOpponentTurnEngine(options, view, header, phase);
                if (engine >= 0)
                    return engine;
            }

            return -1;
        }

        #region Interruptions

        private string ActivationKey(DynamicCard source, BotStateHeader header) =>
            $"{source.ID}:{source.CurrentCoordinates.Location}:{source.CurrentCoordinates.Sequence}:{header.CurrentTurn}:{_tracker.ResponseWindow}";

        private int DecideInterruption(List<ChainOption> interruptions, View view, BotStateHeader header)
        {
            var activator = Planning.ChainResolution.Identify(FindActivator(view), interruptions.Select(o => o.Card),
                view.OppMonsters, view.OppSpells);
            string activatorName = activator.ID > 0 ? Describe(activator) : "an unidentified activation";
            string activationKey = ActivationKey(activator, header);
            if (_answeredActivations.Contains(activationKey) || activator.ID > 0 && activator.Negator.Location != 0)
            {
                Log(header, "PASS", $"{activatorName} is already being answered on this chain.");
                return -1;
            }

            double threat = ActivationThreat(activator, view, header, out string why);
            if (activator.ID == 0) threat = Math.Max(threat, _tracker.SummonThreat(interruptions.Select(o => o.Card), ref why));
            if (IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.BattleStep)
                threat = Math.Max(threat, Planning.DefensiveSimulator.TargetPressure(activator, view.OppMonsters, view.MyMonsters, view.MyLp, ref why));
            // An unseen / unknown activation that Ash can answer touches the Deck: engine access (shared rule).
            bool activatorKnown = activator.ID > 0 && OpponentKnowledge.TryGet(activator.Alias != 0 ? activator.Alias : activator.ID, out _);
            double floored = BotTest.Game.AI.Brains.ResponseRules.DeckAccessFloor(threat, activatorKnown, interruptions.Any(o => o.Card.IsCode(AshBlossom)));
            if (floored > threat)
            {
                threat = floored;
                why += ", Ash is offered so it touches the Deck: engine access";
            }
            double threshold = ResponseThreshold(view, header, threat, out string thresholdWhy);
            var best = interruptions
                .Select(option => new { Option = option, Fit = InterruptionFit(option, activator, view, header),
                    Line = Planning.ChainResolution.Evaluate(activator, option.Card, view.OppMonsters, view.OppGrave.Count,
                            mode: option.Card.IsCode(Verdict) && view.AngelechyMonsterCardsOnField < 5
                                ? Planning.ChainResolution.Effect.Negate : null) })
                .Where(x => x.Fit > 0 && x.Line.Useful)
                .OrderBy(x => x.Option.Cost - x.Fit - Planning.ChainResolution.ResponsePriority(x.Line, activator, x.Option.Card))
                .FirstOrDefault();

            if (best == null)
                return -1;

            if (best.Line.StopsEffect && threat > 0 && Planning.ChainResolution.Threatened(activator, best.Option.Card))
            {
                threshold = Math.Min(threshold, threat - best.Option.Cost);
                thresholdWhy += ", targeted interruption";
            }
            // A confirmed monster effect is a useful trade when we have no engine.
            if (best.Option.Card.IsCode(ForbiddenChalice) && !HasEngineBoard(view) && threat >= 4.5)
                threshold = Math.Min(threshold, 3);
            if (threat - best.Option.Cost >= threshold)
            {
                _answeredActivations.Add(activationKey);
                _responsesThisTurn++;
                _respondingWith = best.Option.Card.ID;
                if (_respondingWith == EffectVeiler) _veiled.Add(VeilerKey(activator));
                if (best.Option.Card.IsCode(DrollAndLockBird)) _searchLocked = true;
                if (best.Option.Card.IsCode(GhostMourner))
                {
                    var summoned = _newOppCards.Where(card => At(card, CardLocation.MonsterZone) && card.IsFaceup() && !AngelechyInteraction.Unaffected(card)).OrderByDescending(card => ThreatOf(card, view)).FirstOrDefault();
                    if (summoned.ID > 0)
                    {
                        activatorName = $"{Describe(summoned)} (Special Summoned by {activatorName})";
                        activator = summoned;
                    }
                    _used.Add("MOURNER");
                }
                if (best.Option.Card.IsCode(DominusImpulse) && At(best.Option.Card, CardLocation.Hand)) _lockLightEarthWind = true;
                if (best.Option.Card.IsCode(DominusPurge) && At(best.Option.Card, CardLocation.Hand)) _lockDarkWaterFire = true;
                if (best.Option.Card.IsCode(Verdict)) _used.Add("VER1");
                if (best.Option.Card.IsCode(Disturbance)) { _used.Add("DIST1"); _used.Add("ENL_T"); }
                Log(header, "RESPOND", $"{best.Option.Label} on {activatorName} ({best.Line.Reason}): threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} >= threshold {threshold:0.0} ({thresholdWhy}).");
                _tracker.Aim(_respondingWith, activator);
                return best.Option.Index;
            }

            Log(header, "PASS", $"Holding {best.Option.Label} against {activatorName}: threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} < threshold {threshold:0.0} ({thresholdWhy}).");
            return -1;
        }

        /// <summary>The opponent card currently activating: flagged by the engine, else the card that just became public.</summary>
        private DynamicCard FindActivator(View view) => _tracker.Activator;

        private double ActivationThreat(DynamicCard activator, View view, BotStateHeader header, out string why)
        {
            if (activator.IsCode(Planning.ChainResolution.TwinTwisters))
                return Planning.ChainResolution.TwisterThreat(activator, view.MySpells, _tracker.Shifter.Active(header.CurrentTurn), out why);
            var reasons = new List<string>();
            double threat;
            ThreatRole role = ThreatRole.Minor;
            int id = activator.Alias != 0 && OpponentKnowledge.TryGet(activator.Alias, out _) ? activator.Alias : activator.ID;

            if (activator.ID > 0 && OpponentKnowledge.TryGet(id, out var info))
            {
                threat = info.Value;
                role = info.Role;
                reasons.Add(info.Role.ToString());
            }
            else if (activator.ID > 0)
            {
                threat = activator.HasType(CardType.Monster) ? (activator.IsExtraCard() ? 6 : 4.5) : activator.HasType(CardType.Trap) ? 6 : 5;
                reasons.Add("unknown card, typed estimate");
            }
            else
            {
                threat = 4;
                reasons.Add("activation not visible");
            }

            switch (_matchup)
            {
                case Matchup.Lunalight:
                {
                    bool fusionOnField = view.OppMonsters.Any(card => card.IsFaceup() && card.HasType(CardType.Fusion));
                    if (role is ThreatRole.Enabler or ThreatRole.EngineAccess && !fusionOnField) { threat += 1.5; reasons.Add("enables their first Fusion"); }
                    if (role == ThreatRole.Extender && fusionOnField) { threat -= 1.5; reasons.Add("only extends a line that already has its Fusion"); }
                    else if (role == ThreatRole.Extender) { threat -= 0.5; reasons.Add("extender, not the Fusion itself"); }
                    break;
                }
                case Matchup.SkyStriker:
                    if (view.OppHasMainMonsterZoneMonster && activator.HasType(CardType.Spell) && OpponentKnowledge.ArchetypeOf(id) == Matchup.SkyStriker)
                    { threat -= 1; reasons.Add("their Main Monster Zone is occupied"); }
                    if (view.SpellsInOppGrave >= 3 && role is ThreatRole.EngineAccess or ThreatRole.Recurring) { threat += 1; reasons.Add($"{view.SpellsInOppGrave} Spells in their GY to recycle"); }
                    if (role == ThreatRole.Minor) { threat -= 0.5; reasons.Add("saving interaction for an engine / recycling play"); }
                    break;
                case Matchup.Exosister:
                    if (OpponentKnowledge.ExosisterMainMonsters.Contains(id)) { threat += 1; reasons.Add("Exosister effect feeds a quick Xyz"); }
                    if (OpponentKnowledge.ExosisterXyz.Contains(id)) { threat += 0.5; reasons.Add("Xyz payoff"); }
                    break;
            }

            if (_matchup == Matchup.WhiteForest || OpponentKnowledge.ArchetypeOf(id) == Matchup.WhiteForest)
                threat = WhiteForestRules.AdjustThreat(threat, role, activator, view.OppMonsters, reasons);

            if (IsOpponentTurn(header) && _responsesThisTurn == 0 && view.OppHandCount >= 4 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1)
            {
                threat += 1;
                reasons.Add("early in their turn with a full hand: likely engine access");
            }

            int theirAttack = Planning.DefensiveSimulator.Visible(view.OppMonsters, view.MyMonsters);
            if (theirAttack + 2500 >= view.MyLp && IsOpponentTurn(header))
            {
                threat += 2;
                reasons.Add("their board is close to lethal");
            }

            why = string.Join(", ", reasons);
            return threat;
        }

        private double MatchupSummonBonus(DynamicCard summoned, View view)
        {
            if (_matchup == Matchup.Lunalight && summoned.HasType(CardType.Fusion))
                return 1.0;
            // Alias check: the user's list runs alternate-art Asophiel / Kaspitell (41524905 / 78135091).
            if (_matchup == Matchup.Exosister && (OpponentKnowledge.ExosisterXyz.Contains(summoned.ID) || OpponentKnowledge.ExosisterXyz.Contains(summoned.Alias)))
                return 1.0;
            if (_matchup == Matchup.WhiteForest && (summoned.HasType(CardType.Synchro) || summoned.HasType(CardType.Fusion)))
                return 0.5;
            if (_matchup == Matchup.SkyStriker && summoned.HasType(CardType.Link))
                return 0.5;
            return 0;
        }

        private double ResponseThreshold(View view, BotStateHeader header, double threat, out string why)
        {
            var reasons = new List<string>();
            double threshold = 3.0;

            if (_responsesThisTurn > 0) { threshold += _responsesThisTurn; reasons.Add($"{_responsesThisTurn} interruption(s) already used this turn"); }
            int left = view.Hand.Count(card => card.IsCode(AngelechyCardId.HandTraps) || card.IsCode(DominusPurge) || card.IsCode(DominusImpulse)) +
                view.MySets.Count(card => card.IsCode(Verdict) || card.IsCode(DominusPurge) || card.IsCode(DominusImpulse) || card.IsCode(Typhoon));
            if (left <= 1 && threat < 7) { threshold += 1; reasons.Add("last interruption, saving it"); }
            if (!IsOpponentTurn(header)) { threshold += 1; reasons.Add("our turn: only protect the line from real threats"); }
            if (view.OppHandCount <= 1 && IsOpponentTurn(header)) { threshold -= 0.5; reasons.Add("they are almost out of cards"); }

            why = reasons.Count > 0 ? string.Join(", ", reasons) : "base";
            return threshold;
        }

        private double InterruptionFit(ChainOption option, DynamicCard activator, View view, BotStateHeader header)
        {
            bool activatorOnFieldFaceUp = activator.ID > 0 && activator.IsFaceup() && (At(activator, CardLocation.MonsterZone) || OnSpellZone(activator));
            bool activatorIsFieldMonster = activatorOnFieldFaceUp && At(activator, CardLocation.MonsterZone);

            if (AngelechyInteraction.Unaffected(activator) && option.Card.ID is
                EffectVeiler or ForbiddenChalice or GhostOgre or GhostMourner or Hyperion or Verdict or EndgameProblem or Disturbance)
                return 0;
            if (option.Card.ID is GhostMourner or EndgameProblem &&
                !_newOppCards.Any(c => At(c, CardLocation.MonsterZone) && c.IsFaceup() && !AngelechyInteraction.Unaffected(c)))
                return 0;
            switch (option.Card.ID)
            {
                case DrollAndLockBird:
                    return IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase == DuelPhase.Main1 && view.OppHandCount >= 2 ? 0.7 : 0;
                case ForbiddenChalice:
                    if (!ChaliceTarget(activator, view.OppMonsters, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells)))
                        return 0;
                    if (IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.BattleStart or DuelPhase.BattleStep or DuelPhase.Battle &&
                        ChaliceGivesLethal(activator, new Planning.BattleWindow(view.OppMonsters, view.MyMonsters, view.MyLp, view.Attacker, view.Defender)))
                        return 0;
                    return 0.8;
                case EffectVeiler:
                    return activatorIsFieldMonster && !_veiled.Contains(VeilerKey(activator)) &&
                        view.OppMonsters.Any(c => Planning.BattleWindow.Same(c, activator) &&
                            VeilerLegal(c, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells))) ? 0.7 : 0;
                case Verdict:
                    if (view.AngelechyMonsterCardsOnField >= 5)
                        return view.OppField.Sum(card => RemovalValue(card, view)) >= 8 ? 1.5 : 0.4;
                    return activatorOnFieldFaceUp ? 0.6 : 0;
                case Disturbance:
                    return view.MyMonsters.Any(card => card.IsFaceup() && card.IsCode(Enlisted)) ? 0.3 : 0;
                case PsyFramegearDelta:
                    return activator.ID > 0 && activator.HasType(CardType.Spell) ? 0.8 : 0;
                case Typhoon:
                    // Destroying a Normal / Quick-Play Spell in the chain does not stop it: only lingering cards.
                    return activatorOnFieldFaceUp && OnSpellZone(activator) &&
                        (activator.HasType(CardType.Continuous) || activator.HasType(CardType.Field) || activator.HasType(CardType.Equip)) ? 0.7 : 0;
                case Hyperion:
                    return view.MyGrave.Any(card => IsFairySynchro(card.ID)) || view.Hand.Any(card => card.HasRace(CardRace.Fairy)) ? 0.8 : 0;
                case BlackWingedAssaultDragon:
                {
                    double theirs = view.OppField.Sum(card => RemovalValue(card, view));
                    double ours = view.MyField.Count(card => card.ID > 0) * 1.5;
                    return theirs > ours + 3 ? 1.0 : 0;
                }
                default:
                    return 0.5; // Ash / Ogre / Mourner / Dominus: Omega only offers them when they apply
            }
        }

        #endregion

        #region Own triggers

        private double OwnTriggerValue(ChainOption option, View view, BotStateHeader header, out string reason)
        {
            int id = option.Card.ID;
            switch (id)
            {
                case Shatranga:
                    reason = view.OppMonsters.Any(AngelechyInteraction.ReplacesSearch)
                        ? "Trap search may become a draw" : "add an Angelechy Trap (Deck or GY)";
                    return 6;
                case Castellan:
                    reason = "send an Angelechy card from the Deck to the GY";
                    return 6;
                case Destrier:
                    reason = _searchLocked ? "Droll: the Spell search would add nothing" :
                        view.OppMonsters.Any(AngelechyInteraction.ReplacesSearch) ? "Spell search may become a draw" : "add an Angelechy Spell";
                    return _searchLocked ? 0 : 6;
                case Bastion:
                    reason = "place Shatranga from the Extra Deck";
                    return view.FreeSpellZones > 0 ? 6 : 0;
                case Problem:
                    reason = "an Angelechy Monster Card was destroyed: return a piece to the Extra Deck and Special Summon it";
                    return 7;
                case EndgameProblem:
                    reason = "draw / Endgame effect";
                    return 5;
                case Legatia:
                    reason = _potUsed ? "no draws this turn (Pot of Prosperity), only the destruction" : "draw 1, then destroy their highest ATK monster";
                    return 4;
                case ChaosAngel:
                    reason = "banish 1 card on the field";
                    return view.OppField.Any(c => !AngelechyInteraction.Unaffected(c)) ? 5 : 0;
                case Seneschal or Enlisted:
                    reason = "mandatory trigger";
                    return 5;
                case CrystronPhoenix when At(option.Card, CardLocation.Grave) || option.Description == Key(CrystronPhoenix, 1):
                    reason = "Special Summon a monster from our GY";
                    return view.FreeMonsterZones > 0 ? 5 : 0;
                case CrystronPhoenix:
                    int spellTraps = view.OppSpells.Count + view.OppGrave.Count(card => card.HasType(CardType.Spell) || card.HasType(CardType.Trap));
                    reason = $"banish {spellTraps} Spell/Trap card(s) on their field and in their GY";
                    return spellTraps > 0 ? 6 : 1;
                case DoomedDragon:
                    reason = _intent.Kind == StepKind.DoomedDragon && _intent.Return != 0
                        ? $"place our {Name(_intent.Return)} back as a piece (its placed trigger)"
                        : "move their best face-up monster into their Spell & Trap Zone";
                    return view.OppMonsters.Any(card => card.IsFaceup() && !AngelechyInteraction.Unaffected(card)) || view.MyMonsters.Any(card => card.IsFaceup() && IsPiece(card.ID)) ? 6 : 0;
            }
            reason = "own effect";
            return 3;
        }

        private void MarkTriggerUsed(ChainOption option)
        {
            _respondingWith = 0;
            switch (option.Card.ID)
            {
                case Shatranga when OnSpellZone(option.Card): _used.Add("SHAT_T"); break;
                case Castellan when OnSpellZone(option.Card): _used.Add("CAST_T"); break;
                case Destrier when OnSpellZone(option.Card): _used.Add("DEST_T"); break;
                case Bastion when OnSpellZone(option.Card): _used.Add("BAST_T"); break;
                case Seneschal: _used.Add("SEN_T"); break;
                case EndgameProblem when option.Description == Key(EndgameProblem, 1): _used.Add("EG_DRAW"); break;
                case DoomedDragon: _used.Add("EFF_" + DoomedDragon); break;
                case CrystronPhoenix when At(option.Card, CardLocation.MonsterZone): _used.Add("EFF_" + CrystronPhoenix); break;
            }
            _respondingWith = option.Card.ID;
        }

        #endregion

        #region Opponent-turn engine (e4, Verdict GY, Disturbance GY)

        private int DecideOpponentTurnEngine(List<ChainOption> options, View view, BotStateHeader header, DuelPhase phase)
        {
            bool opponentChained = OpponentChained(header);

            // Opening to e4: interaction now (pieces during their turn) vs keeping it for our turn.
            var e4 = options.FirstOrDefault(option => option.Card.IsCode(OpeningToE4));
            if (e4 != null)
            {
                bool fromHand = At(e4.Card, CardLocation.Hand);
                var now = RunPlanner(view, header, opponentTurn: true, step => step.Kind == StepKind.OpeningE4);
                double hold = now.StopScore + (fromHand ? 0 : 1.5); // a set e4 also works on our turn, with Enlisted's ignition and Synchros after it
                bool standby = phase == DuelPhase.Standby;
                bool lastChance = fromHand;
                bool worth = now.First != null && now.BestScore - hold >= (standby || fromHand ? 0.5 : 1.5);
                if (worth && (standby || fromHand || opponentChained))
                {
                    _intent = Intent.From(now.First!);
                    _respondingWith = OpeningToE4;
                    Log(header, "ENGINE", $"Opening to e4 now ({(fromHand ? "from hand, their first Standby Phase" : "set")}): {now.BestScore:0.0} with the pieces live during their turn vs {hold:0.0} holding it. Plan: {DescribePlan(now)}");
                    return e4.Index;
                }
                if (now.First != null && (standby || lastChance))
                    Log(header, "HOLD", $"Opening to e4 kept: {now.BestScore:0.0} now vs {hold:0.0} keeping it for our turn (Enlisted ignition + Synchros) — preserving it.");
            }

            // Verdict GY: an extra piece when it reaches a threshold (Endgame 4 = banish their summons, 5 cards = Verdict wipe).
            var verdictGy = options.FirstOrDefault(option => option.Card.IsCode(Verdict) && At(option.Card, CardLocation.Grave));
            if (verdictGy != null && !_used.Contains("VER2"))
            {
                var plan = RunPlanner(view, header, opponentTurn: true, step => step.Kind == StepKind.VerdictGy);
                int pieces = view.PlacedPieces.Count();
                bool threshold = view.FieldSpell.ID == EndgameProblem && pieces == 3 || view.AngelechyMonsterCardsOnField == 4 && view.MySets.Any(card => card.IsCode(Verdict));
                bool endPhase = phase == DuelPhase.End;
                if (plan.First != null && plan.BestScore - plan.StopScore > 0.3 && (threshold && phase is DuelPhase.Standby or DuelPhase.Main1 || endPhase))
                {
                    _used.Add("VER2");
                    _intent = Intent.From(plan.First);
                    _respondingWith = Verdict;
                    Log(header, "ENGINE", $"Verdict (GY) on their turn: {plan.First.Describe()} ({(threshold ? "reaches a threshold" : "free piece before our turn")}).");
                    return verdictGy.Index;
                }
            }

            // Disturbance GY: free search at their End Phase.
            var disturbanceGy = options.FirstOrDefault(option => option.Card.IsCode(Disturbance) && At(option.Card, CardLocation.Grave));
            if (disturbanceGy != null && !_used.Contains("DIST2") && phase == DuelPhase.End && !_searchLocked)
            {
                double penalty = ExosisterGyPenalty(view, header);
                if (penalty < 1.0)
                {
                    var plan = RunPlanner(view, header, opponentTurn: true, step => step.Kind == StepKind.DisturbanceGy);
                    if (plan.First != null)
                    {
                        _used.Add("DIST2");
                        _intent = Intent.From(plan.First);
                        _respondingWith = Disturbance;
                        Log(header, "ENGINE", $"Disturbance (GY) at their End Phase: {plan.First.Describe()}.");
                        return disturbanceGy.Index;
                    }
                }
                else
                    Log(header, "HOLD", "Disturbance (GY) held: a face-up Exosister would Xyz when it leaves our GY and we hold no answer.");
            }

            // Disturbance (set) at their End Phase: Enlisted's control change comes back as any Angelechy for our turn.
            var disturbance = options.FirstOrDefault(option => option.Card.IsCode(Disturbance) && OnSpellZone(option.Card));
            if (disturbance != null && phase == DuelPhase.End && !_used.Contains("DIST1") && view.MyMonsters.Any(card => card.IsFaceup() && card.IsCode(Enlisted) && !card.IsDisabled()))
            {
                _used.Add("DIST1");
                _used.Add("ENL_T");
                _respondingWith = Disturbance;
                _intent = new Intent { Kind = StepKind.DisturbanceActivate, Card = Disturbance };
                _intent.Summons.Enqueue(Shatranga);
                Log(header, "ENGINE", "Disturbance at their End Phase: give Enlisted away, it returns and Special Summons Shatranga for our turn.");
                return disturbance.Index;
            }

            return -1;
        }

        #endregion

        private int RemainingInDeck(View view, int id) =>
            Math.Max(0, _variant.Copies(id) - view.Hand.Count(card => card.IsCode(id)) - view.MySpells.Count(card => card.IsCode(id)) -
                view.MyGrave.Count(card => card.IsCode(id)) - view.MyBanished.Count(card => card.IsCode(id)));

        /// <summary>Would Dominus Purge from hand (no DARK/WATER/FIRE monster effects) cost us live effects?</summary>
        private bool DarkWaterFireLeft(View view) =>
            view.InHand(AshBlossom) || RemainingInDeck(view, AshBlossom) > 0 ||
            view.InHand(SkullMeister) || RemainingInDeck(view, SkullMeister) > 0 ||
            view.MyExtra.Contains(CrystronPhoenix) || view.MyExtra.Contains(DoomedDragon);
    }
}
