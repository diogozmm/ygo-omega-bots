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
        private const int SystemStringSpecialSummon = 1152;
        private const int SystemStringAddToHand = 1190;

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

            var picked = SelectCards(cards, state.Minimum, state.Maximum, hint, view, header);
            if (picked != null)
            {
                Log(header, "SELECT", $"{hint} ({_intent.Label}{(_respondingWith != 0 ? " / responding with " + Name(_respondingWith) : "")}): " +
                    $"{(picked.Count == 0 ? "none" : string.Join(", ", picked.Select(i => Describe(cards[i]))))} | offered: {string.Join(", ", cards.Select(c => $"{Describe(c)}@{LocName(c)}"))}");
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
            var hint = (DHint)state.SelectionHint;

            // Omega takes ONE index per select/unselect prompt; cards past SelectableCount are already picked.
            var choosable = state.SelectableCount > 0 && state.SelectableCount < cards.Length ? cards.Take(state.SelectableCount).ToArray() : cards;
            if (choosable.Length == 0)
                return await base.OnSelectUnselectCardAsync(context, ct);
            if (state.Minimum <= 0)
            {
                // Optional extra pick (Synchro materials already enough, "up to" groups): only a planned material.
                bool wanted = IsMaterialHint(hint) && _intent.Materials.Count > 0 && choosable.Any(c => _intent.Materials.Contains(OwnId(c)));
                if (!wanted)
                {
                    Log(header, "SELECT", $"{hint} (unselect): group complete.");
                    return new List<byte>();
                }
            }
            var picked = SelectCards(choosable, 1, 1, hint, view, header);
            if (picked != null && picked.Count > 0)
            {
                picked = picked.Take(1).ToList();
                Log(header, "SELECT", $"{hint} (unselect, {_intent.Label}): {Describe(choosable[picked[0]])}");
                return picked;
            }
            return await base.OnSelectUnselectCardAsync(context, ct);
        }

        public override async Task<IList<byte>?> OnSelectTributeAsync(DecisionContext<SelectTributeData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var view = await BeginDecisionAsync(context, ct);
            var cards = context.StateData.SelectableCards ?? Array.Empty<DynamicCard>();
            int need = Math.Max(1, context.StateData.Minimum);
            if (cards.Length >= need)
            {
                var picked = cards.Select((c, i) => (i, v: KeepValue(c, view))).OrderBy(x => x.v).Take(need).Select(x => (byte)x.i).ToList();
                Log(header, "SELECT", $"tribute: {string.Join(", ", picked.Select(i => Describe(cards[i])))}");
                return picked;
            }
            return await base.OnSelectTributeAsync(context, ct);
        }

        private static bool IsMaterialHint(DHint hint) => hint is DHint.SMATERIAL or DHint.LMATERIAL or DHint.XMATERIAL or DHint.FMATERIAL;

        private static string LocName(DynamicCard card)
        {
            var loc = (CardLocation)card.CurrentCoordinates.Location;
            if ((loc & CardLocation.Hand) != 0) return "hand";
            if ((loc & CardLocation.Deck) != 0) return "deck";
            if ((loc & CardLocation.Grave) != 0) return "GY";
            if ((loc & CardLocation.Removed) != 0) return "banished";
            if ((loc & CardLocation.Extra) != 0) return "ED";
            if ((loc & CardLocation.MonsterZone) != 0) return $"M{card.CurrentCoordinates.Sequence}";
            if ((loc & CardLocation.SpellZone) != 0) return $"S{card.CurrentCoordinates.Sequence}";
            return loc.ToString();
        }

        private static bool At(DynamicCard card, CardLocation location) => (card.CurrentCoordinates.Location & (int)location) != 0;

        private IList<byte>? SelectCards(DynamicCard[] cards, int minimum, int maximum, DHint hint, View view, BotStateHeader header)
        {
            if (cards.Length == 0 || minimum > cards.Length)
                return null;
            int pinned = _tracker.TargetIndex(_respondingWith, cards, hint, minimum);
            if (pinned >= 0) return new byte[] { (byte)pinned };
            int need = Math.Max(1, minimum);
            var kind = _intent.Kind;

            // June Pride: one prompt per zone (hand, Deck, GY), each "up to 1": take the planned card offered here.
            if (kind == StepKind.JunePride && hint == DHint.SPSUMMON)
            {
                var planned = _intent.Summons.ToList();
                int idx = -1;
                foreach (int id in planned.Where(x => x != 0))
                {
                    idx = Array.FindIndex(cards, c => OwnId(c) == id);
                    if (idx >= 0)
                    {
                        planned.Remove(id);
                        break;
                    }
                }
                _intent.Summons = new Queue<int>(planned);
                if (idx >= 0)
                    return new List<byte> { (byte)idx };
                if (minimum <= 0)
                    return new List<byte>();
            }

            // Materials: the planned ones, in order.
            if (IsMaterialHint(hint) && _intent.Materials.Count > 0)
            {
                var result = new List<byte>();
                var queue = new List<int>(_intent.Materials);
                foreach (int id in queue)
                {
                    int idx = Enumerable.Range(0, cards.Length).FirstOrDefault(i => OwnId(cards[i]) == id && !result.Contains((byte)i), -1);
                    if (idx < 0)
                        continue;
                    result.Add((byte)idx);
                    if (result.Count >= Math.Max(need, Math.Min(maximum, queue.Count)))
                        break;
                }
                if (result.Count >= need)
                {
                    foreach (int i in result)
                    {
                        // Drop the picked ids from the queue (SelectUnselect asks one material at a time).
                        var left = _intent.Materials.ToList();
                        left.Remove(OwnId(cards[i]));
                        _intent.Materials = new Queue<int>(left);
                    }
                    return result;
                }
            }

            Func<DynamicCard, double>? score = hint switch
            {
                DHint.ATOHAND => c => Planned(c) ? 100 : SearchValue(OwnId(c), view),
                DHint.SPSUMMON => c => Planned(c) ? 100 : SummonValue(c, view),
                DHint.TOFIELD or DHint.SET => c => OwnId(c) == Rhapsodia ? 10 : 1,
                DHint.TOGRAVE when kind == StepKind.Terminus && cards.All(c => At(c, CardLocation.Deck) || At(c, CardLocation.Extra)) =>
                    c => OwnId(c) == _intent.Cost ? 100 : OwnId(c) == ElfnotePatron ? 10 : OwnId(c) == Vidolium ? 5 : 1,
                DHint.TOGRAVE or DHint.TODECK or DHint.DISCARD or DHint.RELEASE or DHint.TRIBUTE =>
                    c => IsMine(c) && _intent.Cost != 0 && OwnId(c) == _intent.Cost ? 100 : -KeepValue(c, view),
                DHint.REMOVE when cards.All(IsMine) && (kind == StepKind.Pluto || _intent.Kind == StepKind.TLittleKnight) =>
                    c => OwnId(c) == _intent.Cost || OwnId(c) == _intent.Choice ? 100 : -KeepValue(c, view),
                DHint.TARGET or DHint.FACEUP when kind == StepKind.PatronSynchro => c => IsMine(c) && c.CurrentCoordinates.Sequence == 2 ? 100 : 0,
                DHint.TARGET or DHint.FACEUP or DHint.SPSUMMON when kind == StepKind.Rhapsodia || _respondingWith == Rhapsodia && cards.Any(IsMine) && cards.All(c => At(c, CardLocation.Grave)) =>
                    c => OwnId(c) == _intent.Choice ? 100 : RhapsodiaTargetValue(OwnId(c), view),
                DHint.TARGET or DHint.FACEUP or DHint.POSCHANGE when kind == StepKind.Pluto =>
                    c => IsMine(c) ? (_intent.Choice == Pluto && OwnId(c) == Pluto ? 50 : -5) : RemovalScore(c, view),
                DHint.DISABLE => c => IsMine(c) ? -10 : ThreatOf(c, view) + (c.HasStatus(Status.Chaining) ? 5 : 0) - (c.IsDisabled() ? 4 : 0),
                DHint.TARGET or DHint.REMOVE or DHint.DESTROY or DHint.RTOHAND or DHint.FACEUP or DHint.POSCHANGE =>
                    c => IsMine(c) ? (_intent.Choice != 0 && OwnId(c) == _intent.Choice ? 50 : -KeepValue(c, view) - 5) : RemovalScore(c, view) + (c.HasStatus(Status.Chaining) ? 4 : 0),
                DHint.ATTACKTARGET => c => AttackTargetValue(c, view),
                DHint.FMATERIAL or DHint.SMATERIAL or DHint.LMATERIAL or DHint.XMATERIAL => c => -KeepValue(c, view),
                DHint.OPERATECARD or DHint.SELECT or DHint.EFFECT when cards.All(c => At(c, CardLocation.Deck)) =>
                    c => Planned(c) ? 100 : kind == StepKind.TMedius ? SummonValue(c, view) : SearchValue(OwnId(c), view),
                _ => null
            };
            if (score == null)
                return null;
            var ordered = cards.Select((c, i) => new { Index = i, Score = score(c) +
                (IsMine(c) ? Planning.ChainResolution.CostRelief(_tracker.Activator, c, hint, minimum) : 0) }).OrderByDescending(x => x.Score).ToList();
            if (minimum <= 0 && ordered[0].Score < 0)
                return new List<byte>();
            return ordered.Take(need).Select(x => (byte)x.Index).ToList();
        }

        private bool Planned(DynamicCard card)
        {
            int id = OwnId(card);
            return _intent.Choice != 0 && id == _intent.Choice || _intent.Summons.Contains(id);
        }

        /// <summary>What to add to the hand when the plan did not say (Droll-locked replans, Junoldo, default triggers).</summary>
        private double SearchValue(int id, View view)
        {
            bool centerFree = view.Center.ID == 0;
            return id switch
            {
                Fortuna => !_used.Contains("FOR0") && RemainingInDeck(view, Rhapsodia) > 0 ? (centerFree ? 9 : 7) : 3,
                ElfnotePatron => !_nsUsed ? 8.5 : 4,
                TheorealizedMedius => 8,
                PastLull => 7.5,
                Regina => 7,
                Lucina => centerFree && !_used.Contains("PROC" + Lucina) ? 7 : 4,
                ArsFinite => 6.5,
                ArsCorruption => 6.5,
                Citrinitas => 6,
                MediusThePure => !_nsUsed ? 6.5 : 4,
                Rhapsodia => 5,
                ArsDivision => 5,
                Junoldo => 3,
                _ => 2
            };
        }

        private double SummonValue(DynamicCard card, View view)
        {
            int id = OwnId(card);
            bool fromDeck = At(card, CardLocation.Deck);
            return id switch
            {
                ElfnotePatron => fromDeck ? 9 : 7,
                Fortuna => !_used.Contains("FOR0") ? 8.5 : 5,
                Lucina => !_used.Contains("LUC0") ? 8 : 5.5,
                Regina => 6,
                TheorealizedMedius => 6.5,
                MediusThePure => _used.Contains("MED0") ? 4 : 8,
                ArsFinite or ArsCorruption or ArsDivision => 5,
                ArtmageDiactorus => 6,
                JunePride => 9,
                _ => IsExtraMonster(id) ? 5 : 3
            };
        }

        private double RhapsodiaTargetValue(int id, View view) => id switch
        {
            Lucina => 8,
            Fortuna => 7,
            ElfnotePatron => 6.5,
            Regina => 5,
            _ => 1
        };

        /// <summary>Value of keeping one of our cards where it is (low = good cost / material / discard).</summary>
        private double KeepValue(DynamicCard card, View view)
        {
            int id = OwnId(card);
            if (!IsMine(card))
                return 0;
            if (At(card, CardLocation.Hand))
            {
                return id switch
                {
                    AshBlossom or InfiniteImpermanence => 7,
                    GhostOgre or Nibiru => 6.5,
                    DrollAndLockBird => _wentFirst == true ? 6 : 5,
                    MulcharmyFuwalos => 4.5,
                    Typhoon => 4,
                    MediusThePure => _used.Contains("MED0") ? 3 : 8,
                    TheorealizedMedius => 6,
                    Lucina or Fortuna => 5,
                    Regina => 4.5,
                    ElfnotePatron => 5,
                    ArsFinite or ArsCorruption or ArsDivision => _used.Contains("ARS" + id) ? 2.5 : 5.5,
                    Citrinitas or PastLull or Terminus or Rhapsodia => 5,
                    Acropolis => 2,
                    Junoldo => 2.5,
                    Vidolium => 1,
                    _ => 3
                };
            }
            if (At(card, CardLocation.MonsterZone))
            {
                return id switch
                {
                    Mediclius => 9,
                    SpLittleKnight or EvolzarLars or Number90 => 8,
                    JunePride => 7.5,
                    Strelitzia => _used.Contains("STR0") ? 3 : 5.5,
                    PsychicEndPunisher or Arcanite or Archethys or Diabell => 6.5,
                    ArtmageDiactorus => 6,
                    Lucina => 5,
                    Fortuna => 4.5,
                    Regina => 3,
                    ElfnotePatron => _used.Contains("PAT0") ? 2 : 4,
                    MediusThePure => _used.Contains("MED0") ? 2 : 6,
                    TheorealizedMedius => _used.Contains("THEO1") ? 2 : 5,
                    PurificationPowerPatron => 3,
                    Pluto => 2.5,
                    ArsFinite or ArsCorruption => 4,
                    ArsDivision => 3,
                    _ => 3
                };
            }
            if (At(card, CardLocation.Grave))
                return id switch { MediusThePure => 6, Lucina or Fortuna or ElfnotePatron => 4, Regina => 3, _ => 1 };
            return 2;
        }

        private double RemovalScore(DynamicCard card, View view)
        {
            if (IsMine(card))
                return -10;
            var masked = Mask(card);
            double value = ThreatOf(masked, view) + Planning.DefensiveSimulator.RemovalGain(masked, view.OppMonsters, view.MyMonsters, view.MyLp);
            if (masked.ID > 0 && Opponent.OpponentKnowledge.Untargetable(masked.ID, Opponent.OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells)))
                value -= 6;
            return value;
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
                case ElfnotePatron when index == 2:
                    answer = _intent.Kind == StepKind.PatronSynchro || IsOpponentTurn(header);
                    why = "Synchro Summon June Pride right after the Level change";
                    break;
                case Strelitzia when index == 1:
                    answer = false;
                    why = "keep the Levels (the planner never counts the reduction)";
                    break;
                case Rhapsodia when index == 1:
                    answer = view.OppField.Any(c => c.IsFaceup() && !c.IsDisabled() && ThreatOf(c, view) >= 2);
                    why = "negate a face-up opponent card (we control a Synchro)";
                    break;
                case TheorealizedMedius when index == 2:
                    answer = _intent.Kind != StepKind.TheoSummon || _intent.Choice != 0;
                    why = "add Theorealize Past Lull";
                    break;
                case Terminus when index == 2:
                    answer = _intent.Kind != StepKind.Terminus || _intent.Choice != 0;
                    why = "add a DARK Fairy";
                    break;
                case Lucina or Fortuna when index == 2:
                    answer = true;
                    why = "bounce after the swap";
                    break;
                default:
                    if (AllOwnCards.Contains(cardId))
                    {
                        answer = true;
                        why = "own optional effect";
                        break;
                    }
                    return await base.OnSelectYesNoAsync(context, ct);
            }
            Log(header, "CHOICE", $"{Name(cardId)} ({index}): {(answer ? "yes" : "no")} - {why}.");
            return answer;
        }

        public override async Task<int> OnSelectOptionAsync(DecisionContext<SelectOptionData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var options = context.StateData.Options ?? Array.Empty<int>();
            int Pick(int description) => Array.IndexOf(options, description);

            // Medius the Pure: Special Summon or add the Power Patron monster, as planned.
            int ss = Pick(SystemStringSpecialSummon), add = Pick(SystemStringAddToHand);
            if (ss >= 0 || add >= 0)
            {
                bool wantSummon = _intent.Kind != StepKind.TMedius || _intent.Option;
                int choice = wantSummon ? (ss >= 0 ? ss : add) : (add >= 0 ? add : ss);
                Log(header, "CHOICE", choice == ss ? "Special Summon the card." : "Add the card to the hand.");
                return choice;
            }
            int theoAdd = Pick(Key(TheorealizedMedius, 3)), theoDiac = Pick(Key(TheorealizedMedius, 4));
            if (theoAdd >= 0 || theoDiac >= 0)
            {
                bool diactorus = _intent.Kind == StepKind.TTheoBanish && _intent.Option && theoDiac >= 0;
                Log(header, "CHOICE", diactorus ? "Theorealized Medius: banish itself, Special Summon Artmage Diactorus." : "Theorealized Medius: add an Ars Magna card.");
                return diactorus ? theoDiac : theoAdd >= 0 ? theoAdd : theoDiac;
            }
            return await base.OnSelectOptionAsync(context, ct);
        }

        public override async Task<CardPosition> OnSelectPositionAsync(DecisionContext<SelectPositionData> context, CancellationToken ct = default)
        {
            var positions = context.StateData.Positions ?? Array.Empty<byte>();
            int cardId = context.StateData.CardID == AshBlossomAlt ? AshBlossom : context.StateData.CardID;
            var view = await BuildViewAsync();
            int strongest = view.OppMonsters.Where(c => c.IsFaceup() && c.IsAttack()).Select(c => c.Attack).DefaultIfEmpty(0).Max();
            int atk = Attack(cardId);
            CardPosition wanted = atk >= 2000 || atk > strongest ? CardPosition.FaceUpAttack : CardPosition.FaceUpDefence;
            if (wanted == CardPosition.FaceUpAttack && positions.Contains((byte)CardPosition.FaceUpDefence) &&
                Planning.DefensiveSimulator.PreferDefense(view.OppMonsters, view.MyMonsters, view.MyLp, atk, view.Hand.Concat(view.MyGrave).FirstOrDefault(c => c.IsCode(cardId)).Defense))
                return CardPosition.FaceUpDefence;
            if (positions.Contains((byte)wanted))
                return wanted;
            return await base.OnSelectPositionAsync(context, ct);
        }
    }
}
