using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls.DmgCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    public sealed partial class DmgBotBrain
    {
        private enum OptionKind
        {
            /// <summary>Our trigger / free value (always worth it when offered).</summary>
            OwnValue,
            /// <summary>Answers an opponent activation; spent only when the threat is worth it.</summary>
            Interruption,
            /// <summary>Quick play worth making at a quiet moment of their turn (End Phase, attack declaration).</summary>
            Tempo,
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
            var location = (CardLocation)card.CurrentCoordinates.Location;
            bool inHand = (location & CardLocation.Hand) != 0;
            bool onField = (location & (CardLocation.MonsterZone | CardLocation.SpellZone)) != 0;
            bool inGrave = (location & CardLocation.Grave) != 0;
            int id = card.ID;
            bool theirTurn = IsOpponentTurn(header);
            ChainOption Make(OptionKind kind, double cost, string label) => new(index, card, description, kind, cost, label);

            switch (id)
            {
                case DarkMagicTalisman when inGrave:
                    return Make(OptionKind.OwnValue, 0, "Talisman (GY): pay 2500 LP, Set it again");
                case DarkMagicTalisman:
                    // Omega only offers it when a monster effect answers one of our DM cards: that is exactly its job.
                    return Make(OptionKind.Interruption, 0.5, "Dark Magic Talisman (negate the monster effect that answered our DM card)");
                case KuribohMultiply when inHand:
                    return Make(OptionKind.Interruption, 0.3, "Kuriboh - Multiply! (Special Summon itself)");
                case KuribohMultiply:
                    return Make(OptionKind.Interruption, 0.2, "Kuriboh - Multiply! (summon / add DM, their monster to 0 ATK)");
                case Magikuriboh when inGrave:
                    return Make(OptionKind.OwnValue, 0, "Magikuriboh returns to hand");
                case Magikuriboh:
                    return Make(OptionKind.Tempo, 0.5, "Magikuriboh (Special Summon DM / DMG)");
                case KiwiMagicianGirl when inHand:
                    return Make(OptionKind.Ignore, 99, "Kiwi (battle boost)");
                case PharaohsServant when onField:
                    return Make(theirTurn ? OptionKind.Tempo : OptionKind.Ignore, 1.5, "Pharaoh's Servant (discard a Spell, destroy their Spells/Traps)");
                case DarkMagicExpanded when onField:
                    return Make(theirTurn ? OptionKind.Interruption : OptionKind.Ignore, 2.0, "Dark Magic Expanded");
                case MagicianNavigation when onField:
                    return Make(theirTurn ? OptionKind.Tempo : OptionKind.Ignore, 1.0, "Magician Navigation (DM from hand + a DARK Spellcaster from Deck)");
                case MagicianNavigation when inGrave:
                    return Make(OptionKind.Tempo, 0.5, "Magician Navigation (GY: negate a face-up Spell/Trap)");
                case DarkMagicalCurtain when onField:
                    return Make(theirTurn ? OptionKind.Tempo : OptionKind.Ignore, 1.0, "Dark Magical Curtain (set)");
                case TheDarkMagicians:
                    return Make(OptionKind.OwnValue, 0, description == Key(TheDarkMagicians, 1) ? "The Dark Magicians draw" : "The Dark Magicians (destroyed: DM + DMG)");
                case DarkMagicalCircle:
                    return Make(OptionKind.OwnValue, 0, "Dark Magical Circle banish");
                case QuintetMagician:
                    return Make(OptionKind.OwnValue, 0, "Quintet Magician: destroy all their cards");
                case EbonIllusionMagician when description == Key(EbonIllusionMagician, 2):
                    return Make(OptionKind.OwnValue, 0, "Ebon Illusion banish (DM attack)");
                case AppleMagicianGirl or BerryMagicianGirl or LemonMagicianGirl or ChocolateMagicianGirl:
                    return Make(OptionKind.OwnValue, 0, $"{Name(id)} trigger");
            }

            if (OwnCards.Contains(id) && !theirTurn && onField && (card.HasType(CardType.Spell) || card.HasType(CardType.Trap)))
                return Make(OptionKind.Ignore, 99, Name(id) + " (our turn: the planner decides)");
            if (OwnCards.Contains(id) && card.HasType(CardType.Monster) && !inHand)
                return Make(OptionKind.OwnValue, 0, Name(id) + " trigger");
            return Make(OptionKind.Ignore, 99, CardName(id));
        }

        private int DecideChain(List<ChainOption> options, View view, BotStateHeader header)
        {
            if (options.Count == 0)
                return -1;
            if (_tracker.Shifter.Reconcile(header.CurrentTurn, options.Select(o => o.Card)))
                Log(header, "SHIFTER", "Legal graveyard cost supersedes inferred banishment.");
            bool theirTurn = IsOpponentTurn(header);
            bool opponentChained = OpponentChained(header) ||
                options.Any(o => Planning.ChainResolution.Threatened(FindActivator(view), o.Card));
            if (theirTurn && Planning.BattleWindow.Open((DuelPhase)header.CurrentPhase))
            {
                var defense = new Planning.BattleWindow(view.OppMonsters, view.MyMonsters, view.MyLp, view.Attacker, view.Defender);
                if (defense.Lethal)
                {
                    var block = options.Where(o => o.Kind == OptionKind.Tempo &&
                        o.Card.IsCode(DarkMagicalCurtain, MagicianNavigation) && InLoc(o.Card, CardLocation.SpellZone))
                        .Select(o => (Option: o, Count: o.Card.IsCode(MagicianNavigation) ? 2 : 1))
                        .Where(x => x.Count <= view.FreeMonsterZones && defense.After(blockers: x.Count) < defense.Damage)
                        .OrderBy(x => defense.After(blockers: x.Count)).ThenBy(x => x.Option.Cost).FirstOrDefault();
                    if (block.Option != null)
                    {
                        _respondingWith = block.Option.Card.ID;
                        Log(header, "DEFEND", $"{block.Option.Label}: {defense.Damage} -> {defense.After(blockers: block.Count)} incoming.");
                        return block.Option.Index;
                    }
                }
            }
            var phase = (DuelPhase)header.CurrentPhase;

            // 1. Answers to an opponent activation.
            if (opponentChained)
            {
                var activator = Planning.ChainResolution.Identify(FindActivator(view), options.Select(o => o.Card),
                    view.OppMonsters, view.OppSpells);
                string activatorName = activator.ID > 0 ? Describe(activator) : "an unidentified activation";
                double threat = ActivationThreat(activator, view, header, out string why);
                if (activator.ID == 0) threat = Math.Max(threat, _tracker.SummonThreat(options.Select(o => o.Card), ref why));
                if (IsOpponentTurn(header) && (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.BattleStep)
                    threat = Math.Max(threat, Planning.DefensiveSimulator.TargetPressure(activator, view.OppMonsters, view.MyMonsters, view.MyLp, ref why));
                string key = $"{activator.ID}:{activator.CurrentCoordinates.Location}:{activator.CurrentCoordinates.Sequence}:{header.CurrentTurn}:{_tracker.ResponseWindow}";
                bool already = _answeredActivations.Contains(key) || (activator.ID > 0 && activator.Negator.Location != 0);

                options = options.Where(o => o.Kind is not (OptionKind.Interruption or OptionKind.Tempo) ||
                    Planning.ChainResolution.Evaluate(activator, o.Card, view.OppMonsters, view.OppGrave.Count).Useful).ToList();
                var talisman = options.FirstOrDefault(o => o.Card.IsCode(DarkMagicTalisman) && o.Kind == OptionKind.Interruption);
                if (talisman != null && !already)
                {
                    _answeredActivations.Add(key);
                    _responsesThisTurn++;
                    _respondingWith = DarkMagicTalisman;
                    Log(header, "RESPOND", $"Dark Magic Talisman negates {activatorName} (it answered our DM card; {why}).");
                    return talisman.Index;
                }

                if (!already)
                {
                    var multiply = options.FirstOrDefault(o => o.Card.IsCode(KuribohMultiply));
                    if (multiply != null && (view.FreeMonsterZones > 0 || !IsInHand(multiply.Card)))
                    {
                        _respondingWith = KuribohMultiply;
                        if (view.OnMyField(DarkMagicalCircle)) _tracker.Aim(DarkMagicalCircle, activator);
                        Log(header, "RESPOND", $"{multiply.Label} on {activatorName}: free body / DM on the field" + (view.OnMyField(DarkMagicalCircle) ? " (Circle banish follows a DM summon)." : "."));
                        return multiply.Index;
                    }

                    // Instant-speed DM summon into Dark Magical Circle: banish the card that matters before their line resolves.
                    var circleLive = view.MySpells.Any(c => c.IsFaceup() && c.IsCode(DarkMagicalCircle)) && !_used.Contains("CIRCLE2");
                    var summoner = options.Where(o => o.Kind == OptionKind.Tempo && o.Card.IsCode(DarkMagicalCurtain, MagicianNavigation) && InLoc(o.Card, CardLocation.SpellZone)).OrderByDescending(o => Planning.ChainResolution.Threatened(activator, o.Card)).ThenBy(o => o.Cost).FirstOrDefault();
                    bool exposed = summoner != null && theirTurn && view.MyLp > 0 &&
                        Planning.DefensiveSimulator.Incoming(view.OppMonsters.Where(c => c.IsFaceup() && c.IsAttack()).Select(Planning.DefensiveSimulator.Enemy),
                            view.MyMonsters.Select(Planning.DefensiveSimulator.Ally)) >= view.MyLp;
                    if (summoner != null && theirTurn && (circleLive && threat >= 6 || exposed || Planning.ChainResolution.Threatened(activator, summoner.Card)) && view.FreeMonsterZones > 0)
                    {
                        _answeredActivations.Add(key);
                        _responsesThisTurn++;
                        _respondingWith = summoner.Card.ID;
                        if (circleLive) _tracker.Aim(DarkMagicalCircle, activator);
                        Log(header, "RESPOND", exposed ? $"{summoner.Label} to block lethal damage." : $"{summoner.Label} in response to {activatorName} (threat {threat:0.0}: {why}): the DM summon triggers Dark Magical Circle to banish their key card.");
                        return summoner.Index;
                    }

                    var expanded = options.FirstOrDefault(o => o.Card.IsCode(DarkMagicExpanded) && o.Kind == OptionKind.Interruption);
                    int count = DmDmgCount(view);
                    bool darkCasters = view.MyMonsters.Any(c => c.IsFaceup() && c.HasRace(CardRace.Spellcaster) && c.HasAttribute(CardAttribute.Dark));
                    if (expanded != null && count >= 3 && darkCasters && threat >= 6.5 && IsRemovalLike(activator))
                    {
                        _answeredActivations.Add(key);
                        _responsesThisTurn++;
                        _respondingWith = DarkMagicExpanded;
                        Log(header, "RESPOND", $"Dark Magic Expanded ({count} DM/DMG: our DARK Spellcasters become unaffected) against {activatorName} (threat {threat:0.0}: {why}).");
                        return expanded.Index;
                    }

                    var wipe = options.FirstOrDefault(o => o.Card.IsCode(PharaohsServant) && o.Kind == OptionKind.Tempo);
                    int oppSt = view.OppSpells.Count(c => c.CurrentCoordinates.Sequence < 5);
                    if (wipe != null && theirTurn && oppSt >= 2 && threat >= 6 && activator.ID > 0 && (activator.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0 &&
                        (activator.HasType(CardType.Continuous) || activator.HasType(CardType.Field) || oppSt >= 3))
                    {
                        _answeredActivations.Add(key);
                        _respondingWith = PharaohsServant;
                        Log(header, "RESPOND", $"Pharaoh's Servant destroys their {oppSt} Spells/Traps in response to {activatorName} (threat {threat:0.0}).");
                        return wipe.Index;
                    }
                    if (options.Any(o => o.Kind is OptionKind.Interruption or OptionKind.Tempo))
                        Log(header, "PASS", $"Holding our quick plays against {activatorName} (threat {threat:0.0}: {why}).");
                }
            }

            // 2. Our triggers and free value.
            var own = options.FirstOrDefault(o => o.Kind == OptionKind.OwnValue && OwnValueWorth(o, view, header));
            if (own != null)
            {
                _respondingWith = own.Card.ID;
                Log(header, "TRIGGER", own.Label);
                return own.Index;
            }

            // An attack declaration is not a chain link. Multiply can still
            // answer it, including the field effect during damage calculation.
            if (theirTurn && (view.UnderAttack || view.Attacker.ID > 0) &&
                phase is DuelPhase.BattleStep or DuelPhase.Damage or DuelPhase.DamageCal or DuelPhase.Battle)
            {
                var multiply = options.FirstOrDefault(o => o.Card.IsCode(KuribohMultiply) &&
                    (!IsInHand(o.Card) || view.FreeMonsterZones > 0));
                if (multiply != null)
                {
                    _respondingWith = KuribohMultiply;
                    Log(header, "RESPOND", "Multiply answers the attack.");
                    return multiply.Index;
                }

                var defender = view.Defender;
                if (defender.IsFaceup() && view.Attacker.IsFaceup() && phase is DuelPhase.Damage or DuelPhase.DamageCal)
                {
                    int power = defender.IsAttack() ? defender.Attack : defender.Defense;
                    int incoming = view.Attacker.Attack;
                    var expanded = options.FirstOrDefault(o => o.Card.IsCode(DarkMagicExpanded) && InLoc(o.Card, CardLocation.SpellZone));
                    if (expanded != null && defender.IsAttack() && defender.HasRace(CardRace.Spellcaster) &&
                        defender.HasAttribute(CardAttribute.Dark) && SavesBattle(power, incoming, 1000, true, view.MyLp))
                    {
                        _respondingWith = DarkMagicExpanded;
                        Log(header, "RESPOND", $"Expanded protects {Describe(defender)} ({power} + 1000 vs {incoming}).");
                        return expanded.Index;
                    }
                    var kiwi = options.FirstOrDefault(o => o.Card.IsCode(KiwiMagicianGirl) && IsInHand(o.Card));
                    if (kiwi != null && MagicianGirls.Contains(defender.ID))
                    {
                        var names = view.MyMonsters.Concat(view.OppMonsters).Where(c => c.IsFaceup())
                            .Concat(view.MyGrave).Concat(view.OppGrave).Select(c => c.ID).Where(MagicianGirls.Contains).ToHashSet();
                        if (!_shifter.Active(header.CurrentTurn)) names.Add(KiwiMagicianGirl);
                        if (SavesBattle(power, incoming, 300 * names.Count, defender.IsAttack(), view.MyLp))
                        {
                            _respondingWith = KiwiMagicianGirl;
                            Log(header, "RESPOND", $"Kiwi protects {Describe(defender)} ({power} + {300 * names.Count} vs {incoming}).");
                            return kiwi.Index;
                        }
                    }
                }
            }

            // The legal hand prompt is evidence that damage was taken. It can
            // arrive during either turn and LastChainPlayer may still name them.
            var rescue = options.FirstOrDefault(o => o.Card.IsCode(Magikuriboh) && IsInHand(o.Card));
            if (rescue != null && view.FreeMonsterZones > 0)
            {
                _respondingWith = Magikuriboh;
                Log(header, "VALUE", "Magikuriboh after damage: summon a blocker or enable Circle / Bond.");
                return rescue.Index;
            }

            // 3. Their turn, quiet windows: End Phase plays or an attack declaration.
            if (theirTurn && !opponentChained)
            {
                foreach (var option in options.Where(o => o.Kind == OptionKind.Tempo).OrderBy(o => o.Cost))
                {
                    if (TempoWorth(option, view, header, phase, out string reason))
                    {
                        _respondingWith = option.Card.ID;
                        Log(header, "VALUE", $"{option.Label}: {reason}");
                        return option.Index;
                    }
                }
            }
            return -1;
        }

        internal static bool SavesBattle(int power, int incoming, int boost, bool attackPosition, int lp)
        {
            if (boost <= 0 || incoming <= 0) return false;
            int gap = incoming - power;
            if (!attackPosition) return gap > 0 && boost >= gap;
            return gap >= 0 && (boost > gap || gap >= lp && gap - boost < lp);
        }

        private static bool IsInHand(DynamicCard card) => (card.CurrentCoordinates.Location & (byte)CardLocation.Hand) != 0;

        private static int DmDmgCount(View view) =>
            view.MyMonsters.Count(c => c.IsFaceup() && c.IsCode(DarkMagicianId, PharaohsServant, DarkMagicianGirl)) +
            view.MyGrave.Count(c => c.IsCode(DarkMagicianId, PharaohsServant, DarkMagicianGirl)) +
            view.OppGrave.Count(c => c.IsCode(DarkMagicianId, DarkMagicianGirl)) +
            view.OppMonsters.Count(c => c.IsFaceup() && c.IsCode(DarkMagicianId, DarkMagicianGirl));

        private bool OwnValueWorth(ChainOption option, View view, BotStateHeader header)
        {
            if (option.Card.IsCode(DarkMagicTalisman))
            {
                bool talismanSet = view.MySpells.Any(c => c.IsFacedown() && c.IsCode(DarkMagicTalisman));
                bool worth = view.MyLp > 4500 && !talismanSet;
                if (!worth)
                    Log(header, "HOLD", $"Talisman stays in the GY (LP {view.MyLp}, a Talisman already set: {talismanSet}).");
                return worth;
            }
            return true;
        }

        private bool TempoWorth(ChainOption option, View view, BotStateHeader header, DuelPhase phase, out string reason)
        {
            reason = "";
            bool endPhase = phase == DuelPhase.End;
            bool battle = phase is DuelPhase.BattleStart or DuelPhase.BattleStep or DuelPhase.Damage or DuelPhase.DamageCal or DuelPhase.Battle;
            int oppSt = view.OppSpells.Count(c => c.CurrentCoordinates.Sequence < 5);
            switch (option.Card.ID)
            {
                case PharaohsServant:
                    reason = $"their End Phase: destroy their {oppSt} Spell(s)/Trap(s) before our turn";
                    return endPhase && oppSt >= 1 && view.Hand.Any(c => c.HasType(CardType.Spell) && !c.IsCode(MagicalizedFusion));
                case DarkMagicalCurtain:
                    reason = endPhase ? "their End Phase: Special Summon DM / DMG and search before our turn" : "a blocker during their attack";
                    return (endPhase || battle && view.MyMonsters.Count == 0) && view.FreeMonsterZones > 0;
                case MagicianNavigation when (option.Card.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0:
                    reason = endPhase ? "their End Phase: two DARK Spellcasters for our turn" : "blockers during their attack";
                    return (endPhase || battle) && view.FreeMonsterZones >= 2;
                case MagicianNavigation:
                {
                    var target = view.OppSpells.Where(c => c.IsFaceup()).OrderByDescending(ThreatOf).FirstOrDefault();
                    reason = $"negate {Describe(target)} until the end of the turn";
                    return target.ID > 0 && ThreatOf(target) >= 5 && view.DmOnField;
                }
            }
            return false;
        }

        private static bool IsRemovalLike(DynamicCard activator)
        {
            if (activator.ID == 0)
                return true;
            if (OpponentKnowledge.TryGet(activator.ID, out var info))
                return info.Role is ThreatRole.BoardThreat or ThreatRole.Protection;
            return activator.HasType(CardType.Spell) || activator.HasType(CardType.Trap) || activator.HasType(CardType.Monster);
        }

        /// <summary>The opponent card currently on the chain (public: it has been activated).</summary>
        private DynamicCard FindActivator(View view) => _tracker.Activator;

        private double ActivationThreat(DynamicCard activator, View view, BotStateHeader header, out string why)
        {
            if (activator.IsCode(Planning.ChainResolution.TwinTwisters))
                return Planning.ChainResolution.TwisterThreat(activator, view.MySpells, _shifter.Active(header.CurrentTurn), out why);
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
                    bool fusionOnField = view.OppMonsters.Any(c => c.IsFaceup() && c.HasType(CardType.Fusion));
                    if (role is ThreatRole.Enabler or ThreatRole.EngineAccess && !fusionOnField) { threat += 1.5; reasons.Add("Lunalight engine before their first Fusion: the point to break the combo"); }
                    if (role == ThreatRole.Extender && fusionOnField) { threat -= 1; reasons.Add("only extends an established board"); }
                    break;
                case Matchup.Exosister:
                    if (OpponentKnowledge.ExosisterXyz.Contains(id)) { threat += 0.5; reasons.Add("Exosister Xyz on the field"); }
                    if (id == 197042) { threat += 1; reasons.Add("Returnia banishes our card"); }
                    break;
            }
            if (_matchup == Matchup.WhiteForest || OpponentKnowledge.ArchetypeOf(id) == Matchup.WhiteForest)
                threat = WhiteForestRules.AdjustThreat(threat, role, activator, view.OppMonsters, reasons);

            if (IsOpponentTurn(header) && _responsesThisTurn == 0 && view.OppHandCount >= 4 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1)
            {
                threat += 0.5;
                reasons.Add("early in their turn with a full hand");
            }
            int theirAttack = Planning.DefensiveSimulator.Visible(view.OppMonsters, view.MyMonsters);
            if (BotTest.Game.AI.Brains.ResponseRules.LethalBonusApplies(IsOpponentTurn(header), theirAttack, view.MyLp))
            {
                threat += 2;
                reasons.Add("their board is close to lethal");
            }
            why = string.Join(", ", reasons);
            return threat;
        }
    }
}
