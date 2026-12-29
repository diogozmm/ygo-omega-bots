using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Elfnote.ElfnoteCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Elfnote
{
    public sealed partial class ElfnoteBotBrain
    {
        private enum OptionKind
        {
            Trigger,       // our own trigger of the planned line (or a default-value trigger)
            Interruption,  // answers an opponent activation
            Sweep,         // board-wide answer we time on their turn (Mediclius)
            Ignore
        }

        private sealed record ChainOption(int Index, DynamicCard Card, int Description, OptionKind Kind, double Cost, string Label, StepKind? Trigger);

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

        /// <summary>The trigger step a chain option is, from the card, its zone and its description.</summary>
        private static StepKind? TriggerOf(int id, int effect, DynamicCard card)
        {
            bool grave = At(card, CardLocation.Grave), field = At(card, CardLocation.MonsterZone), banished = At(card, CardLocation.Removed);
            return id switch
            {
                MediusThePure when field && effect is 0 or -1 => StepKind.TMedius,
                Regina when field && effect is 1 or -1 => StepKind.TReginaCenter,
                Regina when grave => StepKind.TReginaMaterial,
                ElfnotePatron when grave => StepKind.TPatronMaterial,
                PurificationPowerPatron when effect is 0 or -1 && field => StepKind.TPurification,
                TheorealizedMedius when field && effect is 1 or -1 => StepKind.TTheoBanish,
                ArsFinite or ArsDivision or ArsCorruption when banished => StepKind.TArsReturn,
                SpLittleKnight when effect is 0 => StepKind.TLittleKnight,
                Archethys when effect is 0 or -1 => StepKind.TArchethys,
                Junoldo when At(card, CardLocation.SpellZone) => StepKind.TJunoldo,
                _ => null
            };
        }

        private ChainOption Classify(int index, DynamicCard card, int description, View view, BotStateHeader header)
        {
            int id = OwnId(card);
            int effect = description > 0 && description / 16 == id ? description % 16 : -1;
            bool inHand = At(card, CardLocation.Hand);
            bool onField = At(card, CardLocation.MonsterZone) || At(card, CardLocation.SpellZone);
            bool oppTurn = IsOpponentTurn(header);
            ChainOption Make(OptionKind kind, double cost, string label, StepKind? trigger = null) => new(index, card, description, kind, cost, label, trigger);

            switch (id)
            {
                case AshBlossom: return Make(OptionKind.Interruption, 2.5, "Ash Blossom");
                case GhostOgre: return Make(OptionKind.Interruption, 2.5, "Ghost Ogre");
                case DrollAndLockBird: return Make(OptionKind.Interruption, 2.5, "Droll & Lock Bird");
                case MulcharmyFuwalos: return Make(OptionKind.Interruption, 2.0, "Mulcharmy Fuwalos");
                case Nibiru: return Make(OptionKind.Interruption, 2.5, "Nibiru");
                case InfiniteImpermanence: return Make(OptionKind.Interruption, inHand ? 3.0 : 2.5, "Infinite Impermanence");
                case Typhoon when !At(card, CardLocation.Grave): return Make(OptionKind.Interruption, 2.0, "Typhoon");
                case Lucina when onField && (effect == 1 || oppTurn): return Make(OptionKind.Interruption, 1.5, "Lucina (swap, bounce a Lv6- monster)");
                case Fortuna when onField && (effect == 1 || oppTurn): return Make(OptionKind.Interruption, 1.5, "Fortuna (swap, bounce a face-up S/T)");
                case Rhapsodia when onField && oppTurn: return Make(OptionKind.Interruption, 1.5, "Rhapsodia (revive + negate)");
                case SpLittleKnight when effect == 1: return Make(OptionKind.Interruption, 2.0, "S:P Little Knight (banish 2 until EP)");
                case EvolzarLars: return Make(OptionKind.Interruption, 1.5, "Evolzar Lars negate");
                case Number90 when effect is 0 or -1 && onField: return Make(OptionKind.Interruption, 1.5, "Number 90 negate");
                case ArtmageDiactorus when onField && (effect == 1 || effect < 0 && OpponentChained(header)): return Make(OptionKind.Interruption, 1.5, "Artmage Diactorus negate");
                case ArsFinite when onField: return Make(OptionKind.Interruption, 1.5, "Ars Magna Finite (banish a monster)");
                case ArsCorruption when onField: return Make(OptionKind.Interruption, 1.5, "Ars Magna Corruption (banish S/T)");
                case Archethys when effect == 1: return Make(OptionKind.Interruption, 3.5, "Archethys (discard 2, destroy 1)");
                case Diabell when effect == 1: return Make(OptionKind.Interruption, 2.5, "Diabell (Tuner Synchro from the ED)");
                case Mediclius when effect == 1 || onField && oppTurn: return Make(OptionKind.Sweep, 1.5, "Mediclius (banish itself + all their cards)");
                case JunePride or Strelitzia or ElfnotePatron when onField && oppTurn: return Make(OptionKind.Ignore, 99, Name(id) + " (extender, kept)");
            }

            var trigger = TriggerOf(id, effect, card);
            if (trigger != null)
                return Make(OptionKind.Trigger, 0, $"{Name(id)} ({trigger})", trigger);
            if (AllOwnCards.Contains(id))
                return Make(OptionKind.Trigger, 0, $"{Name(id)}" + (effect >= 0 ? $" effect {effect}" : ""), null);
            return Make(OptionKind.Ignore, 99, Name(card));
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
                if (defense.Lethal)
                {
                    var wipe = options.FirstOrDefault(o => o.Kind == OptionKind.Sweep && o.Card.IsCode(Mediclius));
                    if (wipe != null && defense.Attackers.Length > 1)
                    {
                        Log(header, "DEFEND", $"Mediclius: clear attackers against {defense.Damage} incoming.");
                        return wipe.Index;
                    }
                    foreach (var response in options.Where(o => o.Kind == OptionKind.Interruption && (OwnId(o.Card) == ArsFinite || OwnId(o.Card) == Lucina && view.Center.ID > 0)))
                    {
                        bool hasSet = Opponent.OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells);
                        var victim = defense.BestRemoval(c => (!response.Card.IsCode(Lucina) || c.Level is > 0 and <= 6) && !Opponent.OpponentKnowledge.Untargetable(c.ID, hasSet));
                        if (victim.ID <= 0) continue;
                        _respondingWith = OwnId(response.Card);
                        _intent = new Intent { Label = response.Label };
                        _tracker.Aim(_respondingWith, victim);
                        _responsesThisTurn++;
                        Log(header, "DEFEND", $"{response.Label}: {defense.Damage} -> {defense.After(victim)} incoming after removing {victim.ID}.");
                        return response.Index;
                    }
                }
            }
            Log(header, "CHAIN", $"offered: {string.Join(", ", options.Select(o => $"{o.Label} [{o.Description}] ({o.Kind})"))}{(opponentChained ? " | opponent chain open" : "")}");

            // Hand traps Omega offers outside a chain: Droll after their search, Fuwalos while we control no cards, Nibiru after 5 summons.
            if (opponentTurn && !opponentChained)
            {
                var phase = (DuelPhase)header.CurrentPhase;
                var droll = options.FirstOrDefault(o => OwnId(o.Card) == DrollAndLockBird);
                if (droll != null && phase == DuelPhase.Main1 && view.OppHandCount >= 2)
                {
                    _responsesThisTurn++;
                    Log(header, "RESPOND", $"Droll & Lock Bird after their search: no more adds from the Deck this turn (they hold {view.OppHandCount}).");
                    return droll.Index;
                }
                var fuwalos = options.FirstOrDefault(o => OwnId(o.Card) == MulcharmyFuwalos);
                if (fuwalos != null && phase is DuelPhase.Standby or DuelPhase.Main1 && view.OppHandCount >= 4)
                {
                    _responsesThisTurn++;
                    Log(header, "RESPOND", "Mulcharmy Fuwalos at the start of their turn: we draw on their Deck / Extra Deck summons.");
                    return fuwalos.Index;
                }
                var nibiru = options.FirstOrDefault(o => OwnId(o.Card) == Nibiru);
                if (nibiru != null && OppFieldThreat(view) >= 8)
                {
                    _responsesThisTurn++;
                    Log(header, "RESPOND", $"Nibiru after their 5th summon: tribute their board (threat {OppFieldThreat(view):0.0}).");
                    return nibiru.Index;
                }
            }

            // 1. Interruptions against an opponent activation.
            var interruptions = options.Where(o => o.Kind is OptionKind.Interruption or OptionKind.Sweep).ToList();
            if (interruptions.Count > 0 && opponentChained)
            {
                var activator = Planning.ChainResolution.Identify(FindActivator(view), interruptions.Select(o => o.Card),
                    view.OppMonsters, view.OppSpells);
                string activatorName = activator.ID > 0 ? Describe(activator) : "an unidentified activation";
                double threat = ActivationThreat(activator, view, header, out string why);
                if (activator.ID == 0) threat = Math.Max(threat, _tracker.SummonThreat(options.Select(o => o.Card), ref why));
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
                string activationKey = $"{activator.ID}:{activator.CurrentCoordinates.Location}:{activator.CurrentCoordinates.Sequence}:{header.CurrentTurn}:{_tracker.ResponseWindow}";
                bool alreadyAnswered = _answeredActivations.Contains(activationKey) || activator.ID > 0 && activator.Negator.Location != 0;
                if (alreadyAnswered)
                    Log(header, "PASS", $"{activatorName} is already being answered on this chain.");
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
                        _respondingWith = OwnId(best.Option.Card);
                        _intent = new Intent { Label = best.Option.Label };
                        Log(header, "RESPOND", $"{best.Option.Label} on {activatorName} ({best.Line.Reason}): threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} >= threshold {threshold:0.0} ({thresholdWhy}).");
                        _tracker.Aim(_respondingWith, activator);
                        return best.Option.Index;
                    }
                    if (best != null)
                        Log(header, "PASS", $"Holding {best.Option.Label} against {activatorName}: threat {threat:0.0} ({why}) - cost {best.Option.Cost:0.0} = {threat - best.Option.Cost:0.0} < threshold {threshold:0.0} ({thresholdWhy}).");
                }
            }

            // 2. Our triggers: the planned ones first, in the line's order.
            var triggers = options.Where(o => o.Kind == OptionKind.Trigger).ToList();
            foreach (var step in _line.ToList())
            {
                var match = triggers.FirstOrDefault(o => o.Trigger == step.Kind && (step.Kind != StepKind.TArsReturn || OwnId(o.Card) == step.Card));
                if (match == null)
                    continue;
                _line.Remove(step);
                _intent = Intent.From(step);
                MarkTriggerUsed(step.Kind, step.Card);
                if (step.Kind is StepKind.TPatronMaterial or StepKind.TPurification || step.Kind == StepKind.TMedius && !step.Option || step.Kind == StepKind.TTheoBanish && !step.Option)
                    _tracker.ExpectSearch(step.Describe(), view.Hand.Select(c => c.ID).ToList());
                _lastStepLabel = step.Describe();
                Log(header, "TRIGGER", $"{step.Describe()} (planned)");
                return match.Index;
            }

            // 3. Triggers the line did not plan (the plan stopped earlier, or the state changed): value defaults.
            var fallback = triggers
                .Select(o => (Option: o, Value: DefaultTriggerValue(o, view, header, out string reason), Reason: reason))
                .Where(x => x.Value > 0)
                .OrderByDescending(x => x.Value)
                .FirstOrDefault();
            if (fallback.Option != null)
            {
                var kind = fallback.Option.Trigger;
                _intent = new Intent { Kind = kind, Card = OwnId(fallback.Option.Card), Label = fallback.Option.Label, Option = kind == StepKind.TMedius };
                if (kind != null)
                    MarkTriggerUsed(kind.Value, OwnId(fallback.Option.Card));
                Log(header, "TRIGGER", $"{fallback.Option.Label}: {fallback.Reason}");
                return fallback.Option.Index;
            }

            // 4. Mediclius: banish their whole board once they have committed it.
            if (opponentTurn && !opponentChained)
            {
                double board = OppFieldThreat(view);
                var phase = (DuelPhase)header.CurrentPhase;
                bool committed = board >= 9 || board >= 6 && view.OppHandCount <= 2 || phase == DuelPhase.End && board >= 5 ||
                    phase is DuelPhase.BattleStart or DuelPhase.Battle && OpponentFieldAttack(view) >= view.MyLp * 0.5;
                var sweep = options.FirstOrDefault(o => o.Kind == OptionKind.Sweep);
                if (sweep != null && committed)
                {
                    Log(header, "SWEEP", $"Mediclius banishes itself and all their cards (board threat {board:0.0}).");
                    return sweep.Index;
                }
            }
            return -1;
        }

        /// <summary>Value of one of our triggers the plan did not include (0 = do not use).</summary>
        private double DefaultTriggerValue(ChainOption option, View view, BotStateHeader header, out string reason)
        {
            int id = OwnId(option.Card);
            switch (option.Trigger)
            {
                case StepKind.TMedius: reason = "Medius: Special Summon a Power Patron from the Deck"; return 9;
                case StepKind.TReginaCenter: reason = "Regina in the center: an Elfnote from the Deck"; return 9;
                case StepKind.TPatronMaterial: reason = "Elfnote Power Patron as material: search an Elfnote card"; return _searchLocked ? 0 : 9;
                case StepKind.TReginaMaterial: reason = "Regina back to the hand"; return 8;
                case StepKind.TPurification: reason = "Purification: search a Theorealize card"; return _searchLocked ? 0 : 8;
                case StepKind.TTheoBanish: reason = "Theorealized Medius: add an Ars Magna card"; return _searchLocked ? 0 : 8;
                case StepKind.TArsReturn: reason = "Ars Magna returns from banishment"; return view.FreeMonsterZones > 0 ? 6 : 0;
                case StepKind.TLittleKnight: reason = "Little Knight: banish their best card"; return view.OppField.Any() ? 7 : 0;
                case StepKind.TArchethys: reason = "Archethys: draw"; return _searchLocked ? 0 : 7;
                case StepKind.TJunoldo: reason = "Junoldo: draw 2, discard 1"; return _searchLocked ? 0 : 7;
            }
            if (id == Junoldo)
            {
                reason = "Junoldo face-up in the Extra Deck: add an Elfnote / Power Patron card";
                return 6;
            }
            if (IsMyTurn(header) && AllOwnCards.Contains(id) && !IsHandTrap(id))
            {
                reason = "own optional effect outside the plan: skipped";
                return 0;
            }
            reason = "skipped";
            return 0;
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
                    bool fusionOnField = view.OppMonsters.Any(c => c.IsFaceup() && c.HasType(CardType.Fusion));
                    if (role is ThreatRole.Enabler or ThreatRole.EngineAccess && !fusionOnField) { threat += 1.5; reasons.Add("Lunalight: answering the access cuts the Fusion"); }
                    if (role == ThreatRole.Extender && fusionOnField) { threat -= 1; reasons.Add("only extends an established Fusion line"); }
                    break;
                }
                case Matchup.SkyStriker:
                {
                    bool laterValue = view.OppHandCount >= 2 || view.OppGrave.Count(c => c.HasType(CardType.Spell)) >= 3;
                    if (role is ThreatRole.Recurring) { threat += 1.5; reasons.Add("recovery: answering it stops every later turn"); }
                    else if (role is ThreatRole.EngineAccess) { threat += 0.5; reasons.Add("search / engine access"); }
                    else if (role is ThreatRole.Minor or ThreatRole.Extender && laterValue) { threat -= 1.5; reasons.Add("small play: keep the answer for Engage or a GY recovery"); }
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
            if (BotTest.Game.AI.Brains.ResponseRules.LethalBonusApplies(IsOpponentTurn(header), OpponentFieldAttack(view), view.MyLp))
            {
                threat += 2;
                reasons.Add("their board is close to lethal");
            }
            if (IsMyTurn(header) && role == ThreatRole.HandTrap)
            {
                threat += 1.5;
                reasons.Add("hand trap against our combo");
            }
            why = string.Join(", ", reasons);
            return threat;
        }

        private double ResponseThreshold(View view, BotStateHeader header, double threat, out string why)
        {
            var reasons = new List<string>();
            double threshold = 3.0;
            if (_responsesThisTurn > 0) { threshold += _responsesThisTurn; reasons.Add($"{_responsesThisTurn} interruption(s) already used this turn"); }
            int left = view.Hand.Count(c => OwnId(c) is AshBlossom or GhostOgre or InfiniteImpermanence or Nibiru) +
                view.MySpells.Count(c => c.IsFacedown()) + view.MyMonsters.Count(c => OwnId(c) is SpLittleKnight or EvolzarLars or Number90 or Mediclius or ArsFinite or Lucina);
            if (left <= 1 && threat < 7) { threshold += 1; reasons.Add("last interruption, saving it for a bigger threat"); }
            if (IsMyTurn(header)) { threshold -= 0.5; reasons.Add("our turn: protect the line"); }
            if (view.OppHandCount <= 1 && IsOpponentTurn(header)) { threshold -= 0.5; reasons.Add("they are almost out of cards"); }
            why = reasons.Count > 0 ? string.Join(", ", reasons) : "base";
            return threshold;
        }

        // Removing Kagari does not negate its recovery and lets Raye return for a direct attack.
        internal static bool OpensFieldForRaye(DynamicCard activator, int bodies, IEnumerable<DynamicCard> grave) =>
            bodies == 1 && activator.IsCode(63288573, 63288574) && grave.Any(card => card.IsCode(26077387));

        private double InterruptionFit(ChainOption option, DynamicCard activator, View view, BotStateHeader header)
        {
            bool monster = activator.ID > 0 && activator.HasType(CardType.Monster);
            bool onField = At(activator, CardLocation.MonsterZone) || At(activator, CardLocation.SpellZone);
            bool spell = activator.ID > 0 && (activator.HasType(CardType.Spell) || activator.HasType(CardType.Trap));
            bool untargetable = activator.ID > 0 && OpponentKnowledge.Untargetable(activator.ID, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells));
            switch (OwnId(option.Card))
            {
                case InfiniteImpermanence: return monster && At(activator, CardLocation.MonsterZone) && !untargetable ? 0.7 : 0;
                case AshBlossom: return 0.6; // Omega offers Ash only when the chain link is a legal target
                case GhostOgre: return onField ? 0.6 : 0;
                case DrollAndLockBird: return IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase == DuelPhase.Main1 ? 0.5 : 0;
                case MulcharmyFuwalos: return IsOpponentTurn(header) ? 0.5 : 0;
                case Nibiru: return OppFieldThreat(view) >= 8 ? 0.6 : 0;
                // A Normal Spell / Trap resolves even when destroyed: Typhoon only answers cards that stay (Continuous, Field, Equip).
                case Typhoon: return spell && At(activator, CardLocation.SpellZone) && (activator.HasType(CardType.Continuous) || activator.HasType(CardType.Field) || activator.HasType(CardType.Equip)) ? 0.7 : 0;
                case Lucina: return monster && At(activator, CardLocation.MonsterZone) && !untargetable && view.Center.ID > 0 ? 0.8 : 0;
                case Fortuna: return spell && At(activator, CardLocation.SpellZone) && activator.IsFaceup() && view.Center.ID > 0 ? 0.7 : 0;
                case Rhapsodia: return onField && activator.IsFaceup() && view.MyMonsters.Any(c => IsSynchro(OwnId(c))) && view.MyGrave.Any(c => IsElfnoteMonster(OwnId(c))) ? 0.75 : 0;
                case SpLittleKnight:
                    if (!monster || !At(activator, CardLocation.MonsterZone) || untargetable) return 0;
                    return OpensFieldForRaye(activator, view.MyMonsters.Count, view.OppGrave) ? 0 : 0.7;
                case EvolzarLars: return onField && activator.IsFaceup() ? 0.8 : 0;
                case Number90: return monster ? 0.8 : 0;
                case ArtmageDiactorus: return onField ? 0.8 : 0;
                case ArsFinite: return monster && At(activator, CardLocation.MonsterZone) && !untargetable ? 0.75 : 0;
                case ArsCorruption: return spell && At(activator, CardLocation.SpellZone) ? 0.7 : 0;
                // Destroying the activating card does not stop its effect (seen live: Archethys discarded 2 to destroy a resolving
                // Impermanence). Archethys only answers a card that stays on their field, on their turn.
                case Archethys: return IsOpponentTurn(header) && onField && view.Hand.Count >= 3 &&
                    (monster || activator.HasType(CardType.Continuous) || activator.HasType(CardType.Field) || activator.HasType(CardType.Equip)) ? 0.4 : 0;
                case Diabell: return view.ExtraAvailable(Pluto) ? 0.3 : 0;
                case Mediclius: return OppFieldThreat(view) >= 8 ? 0.9 : 0;
                default: return 0.4;
            }
        }
    }
}
