using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Brains;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    public sealed partial class PowerPatronBotBrain
    {
        private enum OptionKind
        {
            OwnValue,      // our trigger / search / summon
            Interruption,  // answers an opponent activation
            Sweep,         // board-wide answer we time ourselves on their turn (Non-Finito -> Nerva, Mediclius, Finmel)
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
            int choice = DecideChain(options, view, header, context.StateData.Forced);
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
            bool accepted = DecideChain(new List<ChainOption> { option }, view, header, forced: false) == 0;
            if (!accepted)
                Log(header, "DECLINED", Planning.ChainResolution.Declined(option.Card, option.Description, 0, -1, FindActivator(view)));
            return accepted;
        }

        private void EnsurePlayerIndex(BotStateHeader header)
        {
            if (_botPlayer >= 0)
                return;
            _botPlayer = header.CurrentPlayer is 0 or 1 ? 1 - header.CurrentPlayer : 1;
        }

        private ChainOption Classify(int index, DynamicCard card, int description, View view, BotStateHeader header)
        {
            var location = (CardLocation)card.CurrentCoordinates.Location;
            bool inHand = (location & CardLocation.Hand) != 0;
            bool onField = (location & (CardLocation.MonsterZone | CardLocation.SpellZone)) != 0;
            int id = OwnId(card);
            int effect = description > 0 && description / 16 == id ? description % 16 : -1;
            bool oppTurn = IsOpponentTurn(header);

            ChainOption Make(OptionKind kind, double cost, string label) => new(index, card, description, kind, cost, label);

            switch (id)
            {
                case AshBlossom or AshBlossomAlt: return Make(OptionKind.Interruption, 2.5, "Ash Blossom");
                case GhostOgre: return Make(OptionKind.Interruption, 2.5, "Ghost Ogre");
                case DrollAndLockBird: return Make(OptionKind.Interruption, 2.5, "Droll & Lock Bird");
                case MulcharmyFuwalos: return Make(OptionKind.Interruption, 2.0, "Mulcharmy Fuwalos");
                case InfiniteImpermanence: return Make(OptionKind.Interruption, inHand ? 3.0 : 2.5, "Infinite Impermanence");
                case Impasto: return Make(OptionKind.Interruption, 2.0, "Artmage Impasto");
                case GustavRocket: return Make(OptionKind.Interruption, 1.5, "Gustav Rocket negate");
                case ArtmageDiactorus when effect == 1 || (onField && effect < 0 && OpponentChained(header)): return Make(OptionKind.Interruption, 1.5, "Artmage Diactorus negate");
                case TitanicGalaxy: return Make(OptionKind.Interruption, 1.5, "Titanic Galaxy (Spell negate)");
                case SpLittleKnight when effect == 1: return Make(OptionKind.Interruption, 2.0, "S:P Little Knight (banish 2 until EP)");
                case Dragostapelia: return Make(OptionKind.Interruption, 1.5, "Dragostapelia (Predator Counter)");
                case Philosophorum when onField: return Make(OptionKind.Interruption, 2.0, "Ars Magna Philosophorum (negate)");
                case Nerva: return Make(OptionKind.OwnValue, 0, "Nerva (our Artmage effect becomes destroy all their cards)");
                case NonFinito when effect == 1 || (onField && oppTurn): return Make(OptionKind.Sweep, 1.0, "Non-Finito quick Fusion");
                case Mediclius when effect == 1 || (onField && oppTurn): return Make(OptionKind.Sweep, 1.5, "Mediclius (banish itself + all their cards)");
                case Finmel when onField && (effect == 1 || effect < 0): return Make(oppTurn ? OptionKind.Sweep : OptionKind.Ignore, 1.0, "Finmel negate (quick)");
                case Graflare when onField && (effect == 1 || effect < 0): return Make(OptionKind.Interruption, 1.0, "Graflare destroy S/T (quick)");
                case ArsFinite when onField && (effect < 0 || oppTurn && Planning.BattleWindow.Open((DuelPhase)header.CurrentPhase)): return Make(OptionKind.Interruption, 1.5, "Ars Magna Finite banish (quick)");
                case ArsCorruption when onField && effect < 0: return Make(OptionKind.Interruption, 1.5, "Ars Magna Corruption banish S/T (quick)");
                case Junora when onField: return Make(OptionKind.Ignore, 99, "Junora column lock");
                case Terminus when (location & CardLocation.Grave) != 0: return Make(OptionKind.OwnValue, 0, "Terminus (banish the monster our Power Patron battles)");
            }

            if (OwnCards.Contains(id))
                return Make(OptionKind.OwnValue, 0, $"{Name(id)}" + (effect >= 0 ? $" effect {effect}" : ""));
            return Make(OptionKind.Ignore, 99, Name(card));
        }

        private int DecideChain(List<ChainOption> options, View view, BotStateHeader header, bool forced)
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
                if (defense.Lethal)
                {
                    var wipe = options.FirstOrDefault(o => o.Kind == OptionKind.Sweep && o.Card.IsCode(Mediclius));
                    if (wipe != null && defense.Attackers.Length > 1)
                    {
                        Log(header, "DEFEND", $"Mediclius: clear attackers against {defense.Damage} incoming.");
                        return wipe.Index;
                    }
                    foreach (var response in options.Where(o => o.Kind == OptionKind.Interruption && o.Card.IsCode(ArsFinite)))
                    {
                        bool hasSet = Opponent.OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells);
                        var victim = defense.BestRemoval(c => !Opponent.OpponentKnowledge.Untargetable(c.ID, hasSet));
                        if (victim.ID <= 0) continue;
                        _pendingCard = response.Card.ID;
                        _pending = Pending.Interruption;
                        _tracker.Aim(_pendingCard, victim);
                        _responsesThisTurn++;
                        Log(header, "DEFEND", $"{response.Label}: {defense.Damage} -> {defense.After(victim)} incoming after removing {victim.ID}.");
                        return response.Index;
                    }
                }
            }

            if (opponentTurn)
                Log(header, "CHAIN", $"offered: {string.Join(", ", options.Select(o => $"{o.Label} ({o.Kind})"))}{(opponentChained ? " | opponent chain open" : "")}");

            // Hand traps Omega offers outside a chain: Droll right after their search resolved, Fuwalos while we
            // control no cards. They are only offered when legal, so the question is only "now or keep it".
            if (opponentTurn && !opponentChained)
            {
                var phase = (DuelPhase)header.CurrentPhase;
                var droll = options.FirstOrDefault(o => o.Card.IsCode(DrollAndLockBird));
                if (droll != null && phase == DuelPhase.Main1 && view.OppHandCount >= 2 && _responsesThisTurn < 2)
                {
                    _responsesThisTurn++;
                    Log(header, "RESPOND", $"Droll & Lock Bird after their search: no more adds from the Deck this turn (they hold {view.OppHandCount} cards in Main Phase 1).");
                    return droll.Index;
                }
                var fuwalos = options.FirstOrDefault(o => o.Card.IsCode(MulcharmyFuwalos));
                if (fuwalos != null && phase is DuelPhase.Standby or DuelPhase.Main1 && view.OppHandCount >= 4)
                {
                    _responsesThisTurn++;
                    Log(header, "RESPOND", "Mulcharmy Fuwalos at the start of their turn: we draw on each of their Deck / Extra Deck summons.");
                    return fuwalos.Index;
                }
            }

            // 1. Interruptions against an opponent activation.
            var interruptions = options.Where(o => o.Kind is OptionKind.Interruption or OptionKind.Sweep).ToList();
            if (interruptions.Count > 0 && opponentChained)
            {
                var activator = Planning.ChainResolution.Identify(FindActivator(view), interruptions.Select(o => o.Card),
                    view.OppMonsters, view.OppSpells);
                string activatorName = activator.ID > 0 ? Name(activator) : "an unidentified activation";
                double threat = ActivationThreat(activator, view, header, out string why);
                if (activator.ID == 0) threat = Math.Max(threat, _tracker.SummonThreat(options.Select(o => o.Card), ref why));
                if (IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.BattleStep)
                    threat = Math.Max(threat, Planning.DefensiveSimulator.TargetPressure(activator, view.OppMonsters, view.MyMonsters, view.MyLp, ref why));
                // An unseen / unknown activation that Ash can answer touches the Deck: engine access (shared rule).
                bool activatorKnown = activator.ID > 0 && OpponentKnowledge.TryGet(activator.Alias != 0 ? activator.Alias : activator.ID, out _);
                bool ashOffered = interruptions.Any(o => o.Card.IsCode(AshBlossom, AshBlossomAlt));
                double floored = ResponseRules.DeckAccessFloor(threat, activatorKnown, ashOffered);
                if (floored > threat)
                {
                    threat = floored;
                    why += ", Ash is offered so it touches the Deck: engine access";
                }
                string activationKey = $"{activator.ID}:{activator.CurrentCoordinates.Location}:{activator.CurrentCoordinates.Sequence}:{header.CurrentTurn}:{_tracker.ResponseWindow}";
                bool alreadyAnswered = _answeredActivations.Contains(activationKey) || (activator.ID > 0 && activator.Negator.Location != 0);

                if (alreadyAnswered)
                {
                    Log(header, "PASS", $"{activatorName} is already being answered on this chain.");
                }
                else
                {
                    double threshold = ResponseThreshold(view, header, threat, out string thresholdWhy);
                    var best = interruptions
                        .Select(o => new { Option = o, Fit = InterruptionFit(o, activator, view, header),
                        Line = Planning.ChainResolution.Evaluate(activator, o.Card, view.OppMonsters, view.OppGrave.Count) })
                        .Where(x => x.Fit > 0 && x.Line.Useful)
                        .OrderByDescending(x => x.Fit + Planning.ChainResolution.ResponsePriority(x.Line, activator, x.Option.Card))
                        .ThenBy(x => x.Option.Cost)
                        .FirstOrDefault();

                    if (best != null && best.Line.StopsEffect && threat > 0 && Planning.ChainResolution.Threatened(activator, best.Option.Card))
                    {
                        threshold = Math.Min(threshold, threat - best.Option.Cost);
                        thresholdWhy += ", targeted interruption";
                    }
                    if (best != null && threat - best.Option.Cost >= threshold)
                    {
                        _answeredActivations.Add(activationKey);
                        _responsesThisTurn++;
                        _pending = best.Option.Kind == OptionKind.Sweep ? Pending.NonFinitoFusion : Pending.Interruption;
                        _pendingCard = best.Option.Card.ID;
                        Log(header, "RESPOND", $"{best.Option.Label} on {activatorName} ({best.Line.Reason}): threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} >= threshold {threshold:0.0} ({thresholdWhy}).");
                        _tracker.Aim(_pendingCard, activator);
                        return best.Option.Index;
                    }
                    if (best != null)
                        Log(header, "PASS", $"Holding {best.Option.Label} against {activatorName}: threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} < threshold {threshold:0.0} ({thresholdWhy}).");
                }
            }

            // 2. Our own triggers, searches and Nerva.
            var ownBest = options
                .Where(o => o.Kind == OptionKind.OwnValue)
                .Select(o => (Option: o, Value: OwnEffectValue(o, view, header, out string reason), Reason: reason))
                .Where(x => x.Value > 0)
                .OrderByDescending(x => x.Value)
                .FirstOrDefault();
            if (ownBest.Option != null)
            {
                SetPendingForOwn(ownBest.Option, view, header);
                Log(header, "TRIGGER", $"{ownBest.Option.Label}: {ownBest.Reason}");
                return ownBest.Option.Index;
            }

            // 3. Sweeps timed on the opponent's turn: once they have committed their board.
            if (opponentTurn && !opponentChained)
            {
                var phase = (DuelPhase)header.CurrentPhase;
                double board = OppFieldThreat(view);
                bool committed = board >= 9 || (board >= 6 && view.OppHandCount <= 2) || phase == DuelPhase.End && board >= 5 || phase is DuelPhase.BattleStart or DuelPhase.Battle && OpponentFieldAttack(view) >= view.MyLp * 0.5;
                foreach (var option in options.Where(o => o.Kind == OptionKind.Sweep).OrderBy(o => o.Cost))
                {
                    bool nervaReady = view.MonsterOnField(Nerva) && !view.MyMonsters.First(c => c.IsCode(Nerva)).IsDisabled();
                    // Nerva's wipe is once per turn: spend it on a real board (an Extra Deck monster or 9+ threat), or
                    // in the End Phase / Battle Phase, never on a lone starter (seen live: it wiped a single Kaleido Chick
                    // and then had nothing for the Lunalight Fusion that followed).
                    bool extraOnTheirField = view.OppMonsters.Any(c => c.IsFaceup() && c.IsExtraCard());
                    bool wipeWorthIt = nervaReady && (board >= 9 || extraOnTheirField || phase is DuelPhase.End or DuelPhase.Battle or DuelPhase.BattleStart);
                    if (option.Card.IsCode(NonFinito) && (committed || wipeWorthIt))
                    {
                        _pending = Pending.NonFinitoFusion;
                        Log(header, "SWEEP", $"Non-Finito quick Fusion on their turn (board threat {board:0.0})" + (nervaReady ? ": Nerva turns it into destroy all their cards." : "."));
                        return option.Index;
                    }
                    if (option.Card.IsCode(Mediclius) && committed)
                    {
                        Log(header, "SWEEP", $"Mediclius banishes itself and all their cards (board threat {board:0.0}).");
                        return option.Index;
                    }
                    if (option.Card.IsCode(Finmel) && committed && view.OppMonsters.Any(c => c.IsFaceup() && !c.IsDisabled()))
                    {
                        Log(header, "SWEEP", "Finmel negates their face-up monsters before they use them.");
                        return option.Index;
                    }
                }
            }

            return forced ? 0 : -1;
        }

        private DynamicCard FindActivator(View view) => _tracker.Activator;

        /// <summary>How dangerous an opponent activation is, from public information only, with the matchup rules.</summary>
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
                    // Does answering now cut their access to the Fusion, or is another route still visible?
                    bool fusionOnField = view.OppMonsters.Any(c => c.IsFaceup() && c.HasType(CardType.Fusion));
                    var otherRoutes = LunalightVisibleFusionRoutes(view, activator);
                    if (role is ThreatRole.Enabler or ThreatRole.EngineAccess && !fusionOnField)
                    {
                        if (otherRoutes.Count == 0)
                        {
                            threat += 2;
                            reasons.Add("answering now cuts their only visible route to the Fusion");
                        }
                        else
                        {
                            threat -= 1;
                            reasons.Add($"another Fusion route is still visible ({string.Join(", ", otherRoutes)}): save it for the Fusion itself");
                        }
                    }
                    if (role == ThreatRole.Extender && fusionOnField) { threat -= 1; reasons.Add("only extends an established Fusion line"); }
                    break;
                }
                case Matchup.SkyStriker:
                {
                    // Interrupt the current play, or keep the answer for a later search / recovery?
                    bool laterValue = view.OppHandCount >= 2 || view.OppGrave.Count(c => c.HasType(CardType.Spell)) >= 3;
                    if (role is ThreatRole.Recurring) { threat += 1.5; reasons.Add("recovery / recurring advantage: answering it stops every later turn"); }
                    else if (role is ThreatRole.EngineAccess) { threat += 0.5; reasons.Add("search / engine access"); }
                    else if (role is ThreatRole.Minor or ThreatRole.Extender && laterValue) { threat -= 1.5; reasons.Add("small play while they still hold cards: keep the answer for the Engage search or a GY recovery"); }
                    if (view.OppGrave.Count(c => c.HasType(CardType.Spell)) >= 3 && role == ThreatRole.BoardThreat) { threat += 0.5; reasons.Add("3+ Spells in GY power their Links"); }
                    break;
                }
                case Matchup.Exosister:
                {
                    if (OpponentKnowledge.ExosisterMainMonsters.Contains(id) && activator.HasType(CardType.Monster)) { threat += 1; reasons.Add("Exosister effect can become a quick Xyz"); }
                    if (OpponentKnowledge.ExosisterXyz.Contains(id)) { threat += 0.5; reasons.Add("Xyz payoff on the field"); }
                    break;
                }
            }

            if (_matchup == Matchup.WhiteForest || OpponentKnowledge.ArchetypeOf(id) == Matchup.WhiteForest)
                threat = WhiteForestRules.AdjustThreat(threat, role, activator, view.OppMonsters, reasons);

            if (IsOpponentTurn(header) && _responsesThisTurn == 0 && view.OppHandCount >= 4 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1)
            {
                threat += 1;
                reasons.Add("early in their turn with a full hand: likely their starter");
            }
            if (ResponseRules.LethalBonusApplies(IsOpponentTurn(header), OpponentFieldAttack(view), view.MyLp))
            {
                threat += 2;
                reasons.Add("their board is close to lethal");
            }

            // Hand traps on our turn: protect the connection point.
            if (IsMyTurn(header) && role == ThreatRole.HandTrap)
            {
                threat += 2;
                reasons.Add("hand trap against our combo");
            }

            if (IsMyTurn(header) && id == 27204311)
            {
                threat = Math.Max(threat, 15);
                reasons.Add("Nibiru would tribute the board");
            }
            why = string.Join(", ", reasons);
            return threat;
        }

        /// <summary>Lunalight routes to a Fusion Summon that are visible on their public zones, other than the activating card.</summary>
        private static List<string> LunalightVisibleFusionRoutes(View view, DynamicCard activator)
        {
            var routes = new List<string>();
            bool Other(DynamicCard c) => !(c.ID == activator.ID && c.CurrentCoordinates.Location == activator.CurrentCoordinates.Location && c.CurrentCoordinates.Sequence == activator.CurrentCoordinates.Sequence);
            if (view.OppSpells.Any(c => c.IsFaceup() && c.IsCode(47705572) && Other(c))) routes.Add("Lunalight Wolf scale");
            if (view.OppSpells.Any(c => c.IsFaceup() && c.IsCode(24094653, 87931906) && Other(c))) routes.Add("a Fusion Spell on the field");
            if (view.OppGrave.Any(c => c.IsCode(35618217) && Other(c)) && view.OppGrave.Any(c => c.IsCode(24094653))) routes.Add("Kaleido Chick + Polymerization in GY");
            if (view.OppGrave.Any(c => c.IsCode(11317977) && Other(c))) routes.Add("Black Sheep in GY");
            return routes;
        }

        private double ResponseThreshold(View view, BotStateHeader header, double threat, out string why)
        {
            var reasons = new List<string>();
            double threshold = 3.0;
            if (_responsesThisTurn > 0) { threshold += _responsesThisTurn; reasons.Add($"{_responsesThisTurn} interruption(s) already used this turn"); }
            int left = view.Hand.Count(c => c.IsCode(HandTraps) || c.IsCode(InfiniteImpermanence)) +
                view.MySpells.Count(c => c.IsCode(InfiniteImpermanence, Impasto, Philosophorum)) +
                view.MyMonsters.Count(c => c.IsCode(GustavRocket, ArtmageDiactorus, TitanicGalaxy, SpLittleKnight, Dragostapelia));
            if (left <= 1 && threat < 7) { threshold += 1; reasons.Add("last interruption, saving it for a bigger threat"); }
            if (IsMyTurn(header)) { threshold -= 0.5; reasons.Add("our turn: protect the line"); }
            if (view.OppHandCount <= 1 && IsOpponentTurn(header)) { threshold -= 0.5; reasons.Add("they are almost out of cards"); }
            why = reasons.Count > 0 ? string.Join(", ", reasons) : "base";
            return threshold;
        }

        private double InterruptionFit(ChainOption option, DynamicCard activator, View view, BotStateHeader header)
        {
            bool activatorIsMonster = activator.ID > 0 && activator.HasType(CardType.Monster);
            bool activatorOnField = (activator.CurrentCoordinates.Location & (byte)(CardLocation.MonsterZone | CardLocation.SpellZone)) != 0;
            bool activatorIsSpell = activator.ID > 0 && activator.HasType(CardType.Spell);
            int id = OwnId(option.Card);

            if (IsMyTurn(header) && activator.IsCode(27204311) && id is Impasto or GustavRocket)
                return 2;
            switch (id)
            {
                case InfiniteImpermanence:
                    if (activatorIsMonster && activatorOnField && !OpponentKnowledge.Untargetable(activator.ID, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells))) return 0.6;
                    return 0;
                case Impasto:
                case GustavRocket:
                    return activatorIsMonster || activator.ID == 0 ? 0.9 : 0;
                case ArtmageDiactorus:
                    return activatorOnField ? 0.8 : 0;
                case TitanicGalaxy:
                    return activatorIsSpell ? 0.8 : 0;
                case SpLittleKnight:
                    return activatorIsMonster && activatorOnField ? 0.6 : 0;
                case Dragostapelia:
                    return activatorIsMonster && activatorOnField ? 0.7 : 0;
                case DrollAndLockBird:
                    return IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase == DuelPhase.Main1 ? 0.7 : 0;
                case MulcharmyFuwalos:
                    return IsOpponentTurn(header) ? 0.6 : 0;
                case Graflare:
                    return view.OppSpells.Any(c => RemovalScore(c, view) >= 4) ? 0.6 : 0;
                case NonFinito:
                    // Non-Finito's Fusion does not stop the activation by itself: it answers only when Nerva turns it into
                    // "destroy all their cards", or when it makes Dragostapelia (Predator Counter negate) on a field monster.
                    if (view.MonsterOnField(Nerva) && OppFieldThreat(view) >= 6) return 1.0;
                    return activatorIsMonster && activatorOnField && view.ExtraAvailable(Dragostapelia) ? 0.4 : 0;
                case Mediclius:
                    return OppFieldThreat(view) >= 8 ? 0.8 : 0;
                case Finmel:
                    return activatorIsMonster && activatorOnField ? 0.7 : 0;
                default:
                    return 0.5;
            }
        }

        /// <summary>Value of one of our own optional effects. 0 = do not use.</summary>
        private double OwnEffectValue(ChainOption option, View view, BotStateHeader header, out string reason)
        {
            int id = OwnId(option.Card);
            int effect = option.Description > 0 && option.Description / 16 == id ? option.Description % 16 : -1;
            var location = (CardLocation)option.Card.CurrentCoordinates.Location;
            bool inGrave = (location & CardLocation.Grave) != 0;
            bool exoRisk = ExosisterGraveTrigger(view);

            // Moving cards out of the GY hands a face-up Exosister a free quick Xyz.
            bool movesGrave = inGrave || (id == Vidolium && effect == 0 && view.MyGrave.Any(c => c.IsCode(PatronCards)));
            if (movesGrave && exoRisk && id is not (Terminus or Philosophorum))
            {
                reason = "skipped: a face-up Exosister would transform in response to a card leaving the GY";
                Log(header, "HOLD", $"{option.Label} {reason}.");
                return 0;
            }

            switch (id)
            {
                case Nerva:
                {
                    double board = OppFieldThreat(view);
                    bool combo = IsMyTurn(header) && _pending is Pending.NonFinitoSet or Pending.PatronSearch or Pending.GraflareSet;
                    reason = board >= 6 && !combo ? $"their board (threat {board:0.0}) is worth more than our effect: destroy all their cards" : $"keep our effect (their board threat {board:0.0})";
                    return board >= 6 && !combo ? 12 : 0;
                }
                case MediusThePure when effect == 0 || !inGrave:
                    reason = "Medius: Special Summon Nervedo from the Deck (Power Patron chain)";
                    return 10;
                case Nervedo when effect == 0:
                    reason = "Nervedo scale: negate the monster effect chained to our Power Patron / Artmage effect";
                    return 10;
                case Nervedo:
                    reason = "Nervedo face-up in the Extra Deck: Special Summon from the Deck";
                    return view.FreeMonsterZones > 0 ? 9 : 0;
                case Jupredo:
                    reason = "Jupredo face-up in the Extra Deck: search a Power Patron / DoomZ S/T";
                    return _searchLocked ? 0 : 9;
                case Junoldo when effect == 0:
                    reason = "Junoldo scale: a Power Patron was Special Summoned, draw 2 discard 1 (it goes face-up to the Extra Deck)";
                    return 8;
                case Junoldo:
                    reason = "Junoldo face-up in the Extra Deck: add a Power Patron card from the face-up Extra Deck / GY";
                    return _searchLocked ? 0 : 8;
                case Vidolium when effect == 3:
                    reason = "Vidolium face-up in the Extra Deck: search a Power Patron card";
                    return _searchLocked ? 0 : 9;
                case Vidolium when inGrave || (location & CardLocation.Extra) != 0:
                    reason = "Vidolium face-up in the Extra Deck: search a Power Patron card";
                    return _searchLocked ? 0 : 9;
                case Vidolium:
                    reason = "Vidolium scale: destroy itself, Special Summon a Power Patron";
                    return 5;
                case NonFinito:
                    reason = "Non-Finito: Set an Artmage S/T (Impasto) from the Deck";
                    return 9;
                case ArtmagePowerPatron when effect == 0 || !inGrave:
                    reason = "Artmage Power Patron's quick Fusion is timed by the Main Phase logic";
                    return 0;
                case ArtmagePowerPatron:
                    reason = "Artmage Power Patron in the GY: search an Artmage S/T";
                    return _searchLocked ? 0 : 9;
                case BeyondThePendulum:
                {
                    bool ok = CanSearchBeyond(view) && (PendulumHandTargets(view) > 0 ||
                        view.MyExtra.Any(card => card.IsFaceup() && LowScale(OwnId(card))));
                    reason = ok ? "pay 1200: search the missing Pendulum scale (we Pendulum Summon right after)" : "skipped: we could not Pendulum Summon after it (monster effects would stay locked)";
                    return ok ? 8 : 0;
                }
                case PurificationPowerPatron when effect == 1:
                    reason = "Purification's quick Link is decided by the Main Phase logic";
                    return 0;
                case PurificationPowerPatron:
                    reason = "Purification: search a Theorealize card";
                    return _searchLocked ? 0 : 7;
                case TheorealizedMedius:
                    reason = effect == 1 ? "a monster was banished face-up: Theorealized Medius trigger" : "Theorealized Medius";
                    return 7;
                case Graflare or Finmel:
                    reason = "Artmage hand summon follow-up";
                    return 6;
                case ArsFinite or ArsDivision or ArsCorruption:
                    reason = "Ars Magna returns from banishment on our Extra Deck summon";
                    return view.FreeMonsterZones > 0 ? 6 : 0;
                case ArtmageDiactorus:
                    reason = "Diactorus destroyed: Special Summon Medius";
                    return 6;
                case DoomZBreakDiactorus or Graflareio:
                    reason = "DoomZ follow-up";
                    return 5;
                case Terminus:
                    reason = "banish (face-down) the monster our Power Patron is battling";
                    return 7;
                case Philosophorum:
                    reason = "Philosophorum (GY): return a Power Patron Link and revive it";
                    return 5;
                case Citrinitas or Acropolis or Vandalism or PastLull or Theorealize:
                    reason = $"{Name(id)} effect";
                    return 4;
            }

            reason = "own effect";
            return OwnCards.Contains(id) ? 3 : 0;
        }

        private void SetPendingForOwn(ChainOption option, View view, BotStateHeader header)
        {
            int id = OwnId(option.Card);
            int effect = option.Description > 0 && option.Description / 16 == id ? option.Description % 16 : 0;
            MarkUsed(id, effect);
            if (id == BeyondThePendulum && effect == 0) _beyondLock = true;
            _pendingCard = id;
            _pending = id switch
            {
                MediusThePure => Pending.MediusTrigger,
                Nervedo => Pending.NervedoTrigger,
                Jupredo => Pending.JupredoSearch,
                Junoldo when effect == 0 => Pending.Junoldo,
                Junoldo => Pending.JunoldoAdd,
                Vidolium => Pending.VidoliumSearch,
                NonFinito => Pending.NonFinitoSet,
                ArtmagePowerPatron => Pending.PatronSearch,
                BeyondThePendulum => Pending.BeyondSearch,
                TheorealizedMedius when effect == 1 => Pending.TheoMediusBanish,
                TheorealizedMedius => Pending.TheoMediusSearch,
                PurificationPowerPatron => Pending.TheoMediusSearch,
                Graflare => Pending.GraflareSet,
                _ => Pending.None
            };
            if (_pending != Pending.None)
                _chainPendings.Add(_pending);
        }
    }
}
