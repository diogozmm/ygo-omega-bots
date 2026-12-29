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
        public override async Task<IList<byte>?> OnSelectCardAsync(DecisionContext<SelectCardData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            var hint = (DHint)state.SelectionHint;
            if (hint == DHint.ATOHAND)
                _tracker.NoteAddToHandPrompt();

            // Curtain's search and Bond's Set come right after a Special Summon prompt: Omega repeats that prompt's labels.
            if (hint == DHint.ATOHAND && _intent?.Kind == StepKind.Curtain)
                cards = RepairDeckPrompt(cards, DmSpellTraps.Where(id => id != DarkMagicalCurtain), view, header);
            else if (hint == DHint.SET && _intent?.Kind == StepKind.Bond)
                cards = RepairDeckPrompt(cards, new[] { DarkMagicAttack, DarkBurningAttack }, view, header);

            var picked = SelectCards(cards, state.Minimum, state.Maximum, hint, view, header);
            if (picked != null)
            {
                Log(header, "SELECT", $"{hint} ({_intent?.Kind.ToString() ?? CardName(_respondingWith)}): {string.Join(", ", picked.Select(i => Describe(cards[i]) + Where(cards[i])))}");
                return picked;
            }
            return await base.OnSelectCardAsync(context, ct);
        }

        public override async Task<IList<byte>?> OnSelectUnselectCardAsync(DecisionContext<SelectUnselectCardData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            if (cards.Length == 0)
                return await base.OnSelectUnselectCardAsync(context, ct);

            // Omega takes ONE index per select/unselect prompt; cards past SelectableCount are already picked.
            var choosable = state.SelectableCount > 0 && state.SelectableCount < cards.Length ? cards.Take(state.SelectableCount).ToArray() : cards;
            var chosen = cards.Skip(choosable.Length).ToList();
            var hint = (DHint)state.SelectionHint;

            // Materials of a planned Fusion: the next material of the plan that is not chosen yet; finish once all are in.
            if (hint is DHint.FMATERIAL or DHint.XMATERIAL && _intent?.Mats != null)
            {
                var wanted = WantedMaterials(_intent, chosen);
                if (wanted.Count == 0 && state.Minimum <= chosen.Count && state.Cancelable)
                    return Array.Empty<byte>();
                for (int i = 0; i < choosable.Length; i++)
                    if (wanted.Any(w => MatchesMaterial(choosable[i], w)))
                    {
                        Log(header, "SELECT", $"{hint} (unselect, plan {_intent.Describe()}): {Describe(choosable[i])}{Where(choosable[i])}");
                        return new List<byte> { (byte)i };
                    }
            }
            if (chosen.Count >= state.Minimum && state.Minimum > 0 && state.Cancelable && hint is DHint.FMATERIAL or DHint.XMATERIAL)
                return Array.Empty<byte>();

            var picked = SelectCards(choosable, 1, 1, hint, view, header);
            if (picked != null)
            {
                picked = picked.Take(1).ToList();
                Log(header, "SELECT", $"{hint} (unselect): {string.Join(", ", picked.Select(i => Describe(choosable[i]) + Where(choosable[i])))}");
                return picked;
            }
            return await base.OnSelectUnselectCardAsync(context, ct);
        }

        public override async Task<IList<byte>?> OnSelectTributeAsync(DecisionContext<SelectTributeData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            var step = _intent;
            if (step?.Kind == StepKind.NormalSummon && step.Materials.Length > 0)
            {
                var pick = PickWhere(cards, c => c.IsCode(Math.Abs(step.Materials[0])) && IsMine(c));
                if (pick != null && state.Minimum <= 1)
                {
                    Log(header, "SELECT", $"Tribute for {Name(step.Card)}: {Describe(cards[pick[0]])}");
                    return pick;
                }
            }
            var ordered = cards.Select((c, i) => (i, v: KeepValue(c, view))).OrderBy(x => x.v).Take(Math.Max(1, state.Minimum)).Select(x => (byte)x.i).ToList();
            if (ordered.Count >= state.Minimum)
                return ordered;
            return await base.OnSelectTributeAsync(context, ct);
        }

        private static string Where(DynamicCard card) => ((CardLocation)card.CurrentCoordinates.Location) switch
        {
            CardLocation.Hand => " (hand)",
            CardLocation.Deck => " (Deck)",
            CardLocation.Grave => " (GY)",
            CardLocation.Extra => " (Extra)",
            CardLocation.MonsterZone => " (field)",
            CardLocation.SpellZone => " (S/T zone)",
            CardLocation.Removed => " (banished)",
            _ => ""
        };

        private static bool InLoc(DynamicCard card, CardLocation location) => (card.CurrentCoordinates.Location & (int)location) != 0;

        /// <summary>Plan materials not yet matched by the chosen cards (negative id = on the field).</summary>
        private static List<int> WantedMaterials(PlanStep step, List<DynamicCard> chosen)
        {
            var wanted = step.Materials.ToList();
            foreach (var c in chosen)
            {
                int match = wanted.FindIndex(w => MatchesMaterial(c, w));
                if (match >= 0)
                    wanted.RemoveAt(match);
            }
            return wanted;
        }

        private static bool MatchesMaterial(DynamicCard card, int wanted)
        {
            int id = Math.Abs(wanted);
            if (!card.IsCode(id))
                return false;
            return wanted < 0 ? InLoc(card, CardLocation.MonsterZone) : !InLoc(card, CardLocation.MonsterZone);
        }

        private IList<byte>? SelectCards(DynamicCard[] cards, int minimum, int maximum, DHint hint, View view, BotStateHeader header)
        {
            if (cards.Length == 0 || minimum > cards.Length)
                return null;
            int pinned = _tracker.TargetIndex(_respondingWith, cards, hint, minimum);
            if (pinned >= 0) return new byte[] { (byte)pinned };
            int need = Math.Max(1, minimum);
            var step = _intent;

            if (hint is DHint.FACEUP or DHint.TARGET && _respondingWith == DarkMagicExpanded && view.Defender.ID > 0)
            {
                var target = PickWhere(cards, c => IsMine(c) && InLoc(c, CardLocation.MonsterZone) &&
                    c.CurrentCoordinates.Sequence == view.Defender.CurrentCoordinates.Sequence && c.IsCode(view.Defender.ID));
                if (target != null) return target;
            }

            // Exact picks from the planned step first.
            int? exact = null;
            switch (hint)
            {
                case DHint.TOGRAVE when step?.Kind == StepKind.SoulsHand && cards.Any(c => InLoc(c, CardLocation.Deck)):
                    exact = step.X;
                    break;
                case DHint.SPSUMMON when step?.Kind == StepKind.SoulsHand:
                    exact = step.Y;
                    break;
                case DHint.SPSUMMON when step?.Kind == StepKind.Curtain && cards.Any(c => IsMine(c)):
                    _curtainLocked.Add(step.X);
                    return PickWhere(cards, c => IsMine(c) && c.IsCode(step.X) && (step.XFrom == 1 ? InLoc(c, CardLocation.Hand) : InLoc(c, CardLocation.Deck)))
                        ?? PickWhere(cards, c => IsMine(c) && c.IsCode(step.X));
                case DHint.SPSUMMON when step?.Kind == StepKind.Bond:
                    return PickWhere(cards, c => c.IsCode(DarkMagicianGirl) && InLoc(c, step.XFrom switch { 1 => CardLocation.Hand, 2 => CardLocation.Grave, _ => CardLocation.Deck }))
                        ?? PickWhere(cards, c => c.IsCode(DarkMagicianGirl));
                case DHint.SPSUMMON when step?.Kind is StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization && cards.Any(c => InLoc(c, CardLocation.Extra)):
                    exact = step.X;
                    break;
                case DHint.SPSUMMON when step?.Kind == StepKind.EbonSummon:
                    return PickWhere(cards, c => c.IsCode(DarkMagicianId) && (step.XFrom == 1 ? InLoc(c, CardLocation.Hand) : InLoc(c, CardLocation.Deck)))
                        ?? PickWhere(cards, c => c.IsCode(DarkMagicianId));
                case DHint.SET when step?.Kind is StepKind.PharaohHand or StepKind.Bond && step.Y != 0:
                    exact = step.Y;
                    break;
                case DHint.ATOHAND when step?.Kind is StepKind.LemonSearch or StepKind.Curtain or StepKind.NormalSummon && step.Y != 0:
                    exact = step.Y;
                    break;
                case DHint.CONFIRM when step?.Kind == StepKind.PharaohHand:
                    exact = step.X;
                    break;
                case DHint.DISCARD when step?.Kind is StepKind.PharaohWipe or StepKind.ChocolateDraw:
                    exact = step.X;
                    break;
                case DHint.RELEASE when step?.Kind == StepKind.LemonSearch:
                    exact = step.X;
                    break;
                case DHint.FACEUP when step?.Kind == StepKind.Expanded && step.X != 0:
                    exact = step.X;
                    break;
                case DHint.REMOVE when step?.Kind == StepKind.MagiGalSteal && cards.All(c => InLoc(c, CardLocation.Hand)):
                    exact = step.X;
                    break;
                case DHint.FMATERIAL or DHint.XMATERIAL when step?.Mats != null:
                {
                    var wanted = step.Materials.ToList();
                    var picks = new List<byte>();
                    for (int i = 0; i < cards.Length && picks.Count < Math.Max(need, wanted.Count) && wanted.Count > 0; i++)
                    {
                        int match = wanted.FindIndex(w => MatchesMaterial(cards[i], w));
                        if (match < 0)
                            continue;
                        wanted.RemoveAt(match);
                        picks.Add((byte)i);
                    }
                    if (picks.Count >= need && picks.Count <= Math.Max(need, maximum))
                        return picks;
                    break;
                }
            }
            if (exact.HasValue && exact.Value != 0)
            {
                var pick = PickWhere(cards, c => c.IsCode(exact.Value));
                if (pick != null)
                    return pick;
                // Seen live: Curtain's add planned Dark Magical Circle, the prompt listed "Magicians' Souls" (a monster
                // Curtain cannot add) and the card that reached the hand was Dark Magic Talisman. Keep the raw list.
                Log(header, "MISMATCH", $"{hint} ({step!.Kind}): planned {CardName(exact.Value)} is not offered; offered: " +
                    string.Join("; ", cards.Select((c, i) => $"#{i} {Describe(c)} id {c.ID} alias {c.Alias} type 0x{c.Type:X}{Where(c)}")));
            }

            // Heuristic choices (opponent's turn, triggers, or a prompt the plan did not foresee).
            Func<DynamicCard, double>? score = hint switch
            {
                DHint.ATOHAND => c => AddValue(c, view),
                DHint.SPSUMMON => c => SummonValue(c, view),
                DHint.SET => c => SetValue(c, view),
                DHint.TOGRAVE when cards.Any(c => InLoc(c, CardLocation.Deck)) => c => c.IsCode(DarkMagicianId) ? 3 : c.IsCode(DarkMagicianGirl) ? 2 : 1,
                DHint.TOGRAVE or DHint.DISCARD or DHint.RELEASE or DHint.TRIBUTE => c => -KeepValue(c, view),
                DHint.CONFIRM => c => -KeepValue(c, view),
                DHint.REMOVE or DHint.DESTROY or DHint.TARGET or DHint.CONTROL or DHint.DISABLE or DHint.FACEDOWN => c => IsMine(c) ? -10 - KeepValue(c, view) : ThreatOf(Mask(c)) + (c.HasStatus(Status.Chaining) ? 3 : 0) + Planning.DefensiveSimulator.RemovalGain(c, view.OppMonsters, view.MyMonsters, view.MyLp),
                DHint.FACEUP => c => IsMine(c) ? c.Attack / 1000.0 : ThreatOf(c),
                DHint.ATTACKTARGET => c => AttackTargetValue(c),
                DHint.OPERATECARD => c => c.IsCode(DarkMagicianId) ? 5 : c.IsCode(Magikuriboh) ? 3 : 1,
                DHint.FMATERIAL or DHint.XMATERIAL or DHint.SMATERIAL or DHint.LMATERIAL => c => -KeepValue(c, view) + (InLoc(c, CardLocation.Grave) ? 2 : 0),
                DHint.REMOVEXYZ or DHint.DEATTACHFROM => c => 0,
                _ => null
            };
            if (score == null)
                return null;
            var ordered = cards.Select((c, i) => new { Index = i, Score = score(c) +
                (IsMine(c) ? Planning.ChainResolution.CostRelief(_tracker.Activator, c, hint, minimum) : 0) }).OrderByDescending(x => x.Score).ToList();
            int take = need;
            if (hint is DHint.DESTROY or DHint.REMOVE or DHint.TARGET)
            {
                int removed = ordered.Take(take).Count(x => !IsMine(cards[x.Index]) && cards[x.Index].IsFacedown() && InLoc(cards[x.Index], CardLocation.SpellZone));
                if (removed > 0)
                    _tracker.ExpectOpponentRemoval(removed);
            }
            return ordered.Take(take).Select(x => (byte)x.Index).ToList();
        }

        private DynamicCard[] RepairDeckPrompt(DynamicCard[] cards, IEnumerable<int> legalIds, View view, BotStateHeader header)
        {
            var legal = legalIds.SelectMany(id => Enumerable.Repeat(id, RemainingInDeck(view, id))).ToList();
            var repaired = BotTest.Game.AI.Brains.DeckPromptOrder.Repair(cards, legal, Traps.Contains);
            if (repaired == null)
                return cards;
            Log(header, "REPAIR", $"Stale labels in the Deck prompt ({string.Join("; ", cards.Select(Describe))}); by Omega's order: {string.Join("; ", repaired.Select(Describe))}.");
            int wanted = _intent?.Y ?? 0;
            if (wanted != 0 && repaired.Any(c => c.ID == wanted))
                _expectedPick = (wanted, OwnCopies(view, wanted));
            return repaired;
        }

        /// <summary>A card picked from a repaired prompt: checked at the next Idle decision (validates the order).</summary>
        private (int Id, int Before)? _expectedPick;

        private static int OwnCopies(View view, int id) => view.Hand.Count(c => c.IsCode(id)) + view.MySpells.Count(c => c.IsCode(id));

        private void CheckExpectedPick(View view, BotStateHeader header)
        {
            if (_expectedPick is not { } expected)
                return;
            _expectedPick = null;
            bool arrived = OwnCopies(view, expected.Id) > expected.Before;
            Log(header, arrived ? "REPAIR" : "MISMATCH", arrived ? $"Confirmed: {CardName(expected.Id)} was the card picked."
                : $"{CardName(expected.Id)} did not arrive: the repaired order was wrong or the pick was stopped. Hand: {string.Join("; ", view.Hand.Select(Describe))}.");
        }

        private static IList<byte>? PickWhere(DynamicCard[] cards, Func<DynamicCard, bool> match)
        {
            for (int i = 0; i < cards.Length; i++)
                if (match(cards[i]))
                    return new List<byte> { (byte)i };
            return null;
        }

        /// <summary>How much we want this card in hand (searches outside a plan: Circle's excavation, Magikuriboh, Multiply).</summary>
        private double AddValue(DynamicCard card, View view)
        {
            int id = card.ID;
            bool dmOnField = view.DmOnField;
            return id switch
            {
                BondTeacherStudent => dmOnField && !_used.Contains("BOND") ? 7 : 4,
                DarkMagicalCircle => 6,
                DarkMagicTalisman => 5.5,
                DarkMagicExpanded => 5,
                MagicianNavigation => view.InHand(DarkMagicianId) ? 5.5 : 3,
                DarkMagicalCurtain => 5,
                DarkMagicianId => view.InHand(MagicianNavigation) || view.MySpells.Any(c => c.IsCode(MagicianNavigation)) ? 5 : 3.5,
                MagiciansSouls => 6.5,
                KiwiMagicianGirl => 5,
                PharaohsServant => 5.5,
                DarkMagicianGirl => 3.5,
                Magikuriboh => 3,
                _ => MagicianGirls.Contains(id) ? 3.5 : 2
            };
        }

        internal static double RescueValue(int id, int dmInGraves, bool needDm, bool needGirl)
        {
            if (id == DarkMagicianGirl) return (2000 + 300 * dmInGraves) / 1000.0 + (needGirl ? 2 : 0);
            return 2.5 + (needDm ? 3 : 0);
        }

        private double SummonValue(DynamicCard card, View view)
        {
            if (!IsMine(card) && !InLoc(card, CardLocation.Grave))
                return ThreatOf(card);
            int id = card.ID;
            bool circle = view.MySpells.Any(c => c.IsFaceup() && c.IsCode(DarkMagicalCircle)) && !_used.Contains("CIRCLE2") && view.OppField.Any();
            double v = id switch
            {
                DarkMagicianId => 5 + (circle ? 3 : 0),
                PharaohsServant => 5 + (circle ? 3 : 0),
                DarkMagicianGirl => 5,
                KiwiMagicianGirl => 4.5,
                TheDarkMagicians => 8,
                QuintetMagician => 9,
                _ => 2 + card.Attack / 1000.0
            };
            if (_respondingWith == Magikuriboh && id is DarkMagicianId or DarkMagicianGirl or PharaohsServant)
            {
                int names = view.MyGrave.Concat(view.OppGrave).Count(c => c.IsCode(DarkMagicianId, PharaohsServant));
                v = RescueValue(id, names, circle || (view.InHand(BondTeacherStudent) && !view.DmOnField),
                    view.InHand(DarkBurningAttack) || view.MySpells.Any(c => c.IsCode(DarkBurningAttack)));
            }
            // Prefer the copy from the Deck (thins it, keeps hand / GY resources).
            if (InLoc(card, CardLocation.Deck)) v += 0.3;
            if (InLoc(card, CardLocation.Hand)) v -= 0.3;
            return v;
        }

        private double SetValue(DynamicCard card, View view) => card.ID switch
        {
            DarkMagicalCircle => view.OnMyField(DarkMagicalCircle) ? 1 : 6,
            DarkMagicTalisman => 5.5,
            BondTeacherStudent => view.DmOnField && !_used.Contains("BOND") ? 6.5 : 3,
            DarkBurningAttack => 4,
            DarkMagicExpanded => 4.5,
            MagicianNavigation => view.InHand(DarkMagicianId) ? 5 : 2,
            _ => 2
        };

        /// <summary>What a card is worth kept (higher = keep). Used for discards, costs and fallback materials.</summary>
        private double KeepValue(DynamicCard card, View view)
        {
            if (!IsMine(card))
                return -ThreatOf(Mask(card));
            int id = card.ID;
            if (InLoc(card, CardLocation.MonsterZone))
                return id switch { QuintetMagician => 20, TheDarkMagicians => 12, EbonIllusionMagician => 9, MagiMagiGal => 7, DarkMagicianId or PharaohsServant => 6, DarkMagicianGirl => 5.5, KiwiMagicianGirl => 5, _ => 2 };
            return id switch
            {
                MagiciansSouls => 6,
                KiwiMagicianGirl => 5,
                KuribohMultiply => 5,
                DarkMagicTalisman => 5,
                DarkMagicExpanded => 4.5,
                DarkMagicalCurtain => 4.5,
                MagicalizedFusion => 4,
                PharaohsServant => 4,
                DarkMagicalCircle => 4,
                BondTeacherStudent => view.DmOnField ? 4 : 3,
                MagicianNavigation => view.InHand(DarkMagicianId) ? 4 : 2,
                BerryMagicianGirl => 3.5,
                Magikuriboh => 3,
                LemonMagicianGirl or ChocolateMagicianGirl => 3,
                AppleMagicianGirl => 2.5,
                DarkMagicianGirl => 2.5,
                DarkMagicianId => 2.0, // DM in the GY powers DMG and Magicalized Fusion
                DarkBurningAttack => view.MyMonsters.Any(c => c.IsFaceup() && c.IsCode(DarkMagicianGirl)) ? 3 : 1.5,
                Polymerization => 1.5,
                GreaterPolymerization => 1.2,
                _ => 2
            };
        }

        public override async Task<bool> OnSelectYesNoAsync(DecisionContext<SelectYesNoData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            int description = context.StateData.Description;
            int cardId = description >> 4;
            int index = description & 0xF;
            bool answer;
            string why;
            switch (cardId)
            {
                case MagiciansSouls when index == 2:
                    answer = _intent?.Kind != StepKind.SoulsHand || _intent.Y != 0;
                    why = answer ? "revive DM / DMG from the GY" : "plan keeps the GY";
                    break;
                case PharaohsServant when index == 2:
                    answer = _intent?.Kind != StepKind.PharaohHand || _intent.Y != 0;
                    why = "Set a DM Spell/Trap from the Deck";
                    break;
                case DarkMagicalCurtain when index == 1:
                    // Asked to each player: our own Special Summon.
                    answer = true;
                    why = "Special Summon our DARK Spellcaster";
                    break;
                case DarkMagicalCurtain when index == 2:
                    answer = !_searchLocked;
                    why = "search a Spell/Trap that mentions DM";
                    break;
                case BondTeacherStudent:
                    answer = true;
                    why = "Set Dark Burning Attack";
                    break;
                case DarkMagicalCircle:
                    answer = true;
                    why = "add the excavated DM card";
                    break;
                case TheDarkMagicians:
                    answer = true;
                    why = "Set the drawn Spell/Trap";
                    break;
                case KuribohMultiply:
                    answer = true;
                    why = "their monster's ATK becomes 0";
                    break;
                case EbonIllusionMagician when index == 0:
                    answer = _intent?.Kind == StepKind.XyzEbonOnGal;
                    why = answer ? "Xyz on Magi Magi Gal" : "Xyz with 2 Level 7";
                    break;
                default:
                    if (OwnCards.Contains(cardId))
                    {
                        answer = true;
                        why = "own optional effect";
                        break;
                    }
                    return await base.OnSelectYesNoAsync(context, ct);
            }
            Log(header, "CHOICE", $"{CardName(cardId)} [{index}]: {(answer ? "yes" : "no")} ({why}).");
            return answer;
        }

        public override async Task<int> OnSelectOptionAsync(DecisionContext<SelectOptionData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var options = context.StateData.Options ?? Array.Empty<int>();

            int soulsSummon = Array.IndexOf(options, Key(MagiciansSouls, 0));
            int soulsGrave = Array.IndexOf(options, Key(MagiciansSouls, 1));
            if (soulsSummon >= 0 || soulsGrave >= 0)
            {
                bool wantGrave = _intent?.Kind == StepKind.SoulsHand ? _intent.Y != 0 : false;
                int pick = wantGrave && soulsGrave >= 0 ? soulsGrave : soulsSummon >= 0 ? soulsSummon : soulsGrave;
                Log(header, "CHOICE", pick == soulsGrave ? "Magicians' Souls: send itself to the GY and revive." : "Magicians' Souls: Special Summon itself.");
                return pick;
            }

            int control = Array.IndexOf(options, Key(MagiMagiGal, 1));
            int revive = Array.IndexOf(options, Key(MagiMagiGal, 2));
            if (control >= 0 || revive >= 0)
                return control >= 0 && _intent?.Kind == StepKind.MagiGalSteal ? control : control >= 0 ? control : revive;

            // Kuriboh - Multiply!: 1190 = add to hand, 1152 = Special Summon.
            int add = Array.IndexOf(options, 1190);
            int summon = Array.IndexOf(options, 1152);
            if (add >= 0 && summon >= 0)
            {
                var view = await BuildViewAsync();
                bool circle = view.MySpells.Any(c => c.IsFaceup() && c.IsCode(DarkMagicalCircle));
                int pick = view.FreeMonsterZones > 0 ? summon : add;
                Log(header, "CHOICE", pick == summon ? "Multiply: Special Summon (a body now" + (circle ? ", Circle banish" : "") + ")." : "Multiply: add to hand (no zone).");
                return pick;
            }
            return await base.OnSelectOptionAsync(context, ct);
        }

        internal static bool PreferDefense(int cardId, int atk, int strongest, bool theirTurn) =>
            cardId is MagiciansSouls or Magikuriboh or KuribohMultiply ||
            (atk < strongest && (theirTurn || atk < 2000 && !IsBossMonster(cardId)));

        public override async Task<CardPosition> OnSelectPositionAsync(DecisionContext<SelectPositionData> context, CancellationToken ct = default)
        {
            var positions = context.StateData.Positions ?? Array.Empty<byte>();
            int cardId = context.StateData.CardID;
            var view = await BuildViewAsync();
            int atk = BaseAttack(cardId);
            int strongest = view.OppMonsters.Where(c => c.IsFaceup() && c.IsAttack()).Select(c => c.Attack).DefaultIfEmpty(0).Max();
            if (cardId == DarkMagicianGirl)
                atk += 300 * view.MyGrave.Concat(view.OppGrave).Count(c => c.IsCode(DarkMagicianId, PharaohsServant));
            bool defense = PreferDefense(cardId, atk, strongest, IsOpponentTurn(context.Header));
            var wanted = defense ? CardPosition.FaceUpDefence : CardPosition.FaceUpAttack;
            if (wanted == CardPosition.FaceUpAttack && positions.Contains((byte)CardPosition.FaceUpDefence) &&
                Planning.DefensiveSimulator.PreferDefense(view.OppMonsters, view.MyMonsters, view.MyLp, atk, view.Hand.Concat(view.MyGrave).FirstOrDefault(c => c.IsCode(cardId)).Defense))
                return CardPosition.FaceUpDefence;
            if (positions.Contains((byte)wanted))
                return wanted;
            return await base.OnSelectPositionAsync(context, ct);
        }
    }
}
