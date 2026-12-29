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
                Log(header, "SELECT", $"{hint} ({_pending}): {string.Join(", ", picked.Select(i => Describe(cards[i])))} | offered: {string.Join(", ", cards.Select(c => $"{Describe(c)}[{c.ID}/{c.Alias}]"))}");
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
            var unselectHint = (DHint)state.SelectionHint;

            // "Up to" groups (Pendulum Summon): after the first pick Omega re-prompts with Minimum 0, and an empty
            // answer closes the group. Keep adding worthwhile targets while free zones remain.
            if (cards.Length > 0 && state.Minimum <= 0 && unselectHint == DHint.SPSUMMON && _pending == Pending.PendulumSummon)
            {
                var open = state.SelectableCount > 0 && state.SelectableCount < cards.Length ? cards.Take(state.SelectableCount).ToArray() : cards;
                int alreadyPicked = cards.Length - open.Length;
                var best = open.Select((c, i) => (i, v: PendulumSummonValue(Id(c), view))).OrderByDescending(x => x.v).FirstOrDefault();
                if (open.Length > 0 && best.v > 0 && view.FreeMonsterZones > alreadyPicked)
                {
                    Log(header, "SELECT", $"SPSUMMON (unselect, PendulumSummon, more): {Describe(open[best.i])}");
                    return new List<byte> { (byte)best.i };
                }
                Log(header, "SELECT", "SPSUMMON (unselect, PendulumSummon): group complete.");
                return new List<byte>();
            }

            if (cards.Length == 0 || state.Minimum <= 0)
                return await base.OnSelectUnselectCardAsync(context, ct);

            // Omega takes ONE index per select/unselect prompt; cards past SelectableCount are already picked.
            var choosable = state.SelectableCount > 0 && state.SelectableCount < cards.Length ? cards.Take(state.SelectableCount).ToArray() : cards;
            var picked = SelectCards(choosable, 1, 1, (DHint)state.SelectionHint, view, header);
            if (picked != null)
            {
                picked = picked.Take(1).ToList();
                Log(header, "SELECT", $"{(DHint)state.SelectionHint} (unselect, {_pending}): {Describe(choosable[picked[0]])}");
            }
            return picked ?? await base.OnSelectUnselectCardAsync(context, ct);
        }

        public override async Task<IList<byte>?> OnSelectTributeAsync(DecisionContext<SelectTributeData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var view = await BeginDecisionAsync(context, ct);
            var cards = context.StateData.SelectableCards ?? Array.Empty<DynamicCard>();
            int need = Math.Max(1, context.StateData.Minimum);
            if (cards.Length >= need)
            {
                var picked = cards.Select((c, i) => (i, v: KeepValue(c, view, header))).OrderBy(x => x.v).Take(need).Select(x => (byte)x.i).ToList();
                Log(header, "SELECT", $"tribute: {string.Join(", ", picked.Select(i => Describe(cards[i])))}");
                return picked;
            }
            return await base.OnSelectTributeAsync(context, ct);
        }

        private IList<byte>? SelectCards(DynamicCard[] cards, int minimum, int maximum, DHint hint, View view, BotStateHeader header)
        {
            if (cards.Length == 0 || minimum > cards.Length)
                return null;
            int pinned = _tracker.TargetIndex(_pendingCard, cards, hint, minimum);
            if (pinned >= 0) return new byte[] { (byte)pinned };
            int need = Math.Max(1, minimum);
            ResolveChainPending(hint);
            bool allFromDeck = cards.All(c => (c.CurrentCoordinates.Location & (byte)CardLocation.Deck) != 0);
            bool allMine = cards.All(IsMine);

            Func<DynamicCard, double>? score = _pending == Pending.Treasure && allFromDeck ? c => TreasureValue(Id(c), view) : hint switch
            {
                DHint.ATOHAND => c => SearchValue(Id(c), view, header),
                DHint.SPSUMMON when _pending == Pending.PendulumSummon => c => PendulumSummonValue(Id(c), view),
                DHint.SPSUMMON => c => SummonValue(Id(c), view, header),
                DHint.SET or DHint.TOFIELD => c => SetValue(Id(c), view),
                DHint.TOGRAVE when _pending == Pending.Terminus || allFromDeck || cards.Any(c => (c.CurrentCoordinates.Location & (byte)CardLocation.Extra) != 0) => c => TerminusSendValue(c, view),
                DHint.DISABLE => c => IsMine(c) ? -10 : ThreatOf(Mask(c), view) + (c.HasStatus(Status.Chaining) ? 5 : 0) - (c.IsDisabled() ? 4 : 0),
                DHint.TARGET or DHint.DISABLE when _pending == Pending.Interruption => c => IsMine(c) ? -10 : ThreatOf(Mask(c), view) + (c.HasStatus(Status.Chaining) ? 5 : 0),
                DHint.REMOVE when allMine => c => -KeepValue(c, view, header),
                DHint.TARGET or DHint.DESTROY or DHint.REMOVE or DHint.RTOHAND => c => RemovalScore(c, view) + (IsMine(c) ? -KeepValue(c, view, header) * 0.1 : 0),
                DHint.ATTACKTARGET => c => AttackTargetValue(c, view),
                DHint.DISCARD or DHint.TODECK or DHint.TOGRAVE => c => -KeepValue(c, view, header),
                DHint.FMATERIAL or DHint.SMATERIAL or DHint.LMATERIAL or DHint.XMATERIAL or DHint.RELEASE or DHint.TRIBUTE => c => MaterialValue(c, view, header),
                DHint.FACEUP or DHint.EFFECT or DHint.SELECT or DHint.OPERATECARD when allFromDeck && _pending == Pending.MediusTrigger => c => SummonValue(Id(c), view, header),
                DHint.FACEUP or DHint.EFFECT or DHint.SELECT or DHint.OPERATECARD when allFromDeck => c => SearchValue(Id(c), view, header),
                _ => null
            };
            if (score == null)
                return null;

            var ordered = cards.Select((c, i) => new { Index = i, Score = score(c) +
                (IsMine(c) ? Planning.ChainResolution.CostRelief(_tracker.Activator, c, hint, minimum) : 0) }).OrderByDescending(x => x.Score).ToList();
            int take = need;
            if (hint == DHint.SPSUMMON && _pending == Pending.PendulumSummon)
                take = Math.Clamp(ordered.Count(x => x.Score > 0), need, Math.Max(need, Math.Min(maximum, view.FreeMonsterZones)));
            else if (hint is DHint.TARGET or DHint.REMOVE && maximum > need && _pending == Pending.Removal)
                take = Math.Clamp(ordered.Count(x => x.Score >= 3), need, maximum);

            if (_pending == Pending.MediusTrigger)
                _lastMediusPick = Id(cards[ordered[0].Index]);
            if (hint == DHint.SPSUMMON && _pending == Pending.PendulumSummon)
                take = Planning.SummonTracker.Limit(take, need, _summons.Count,
                    _opponentModel.Chance(Opponent.InterruptionKind.SummonCount), NibiruCovered(view));
            return ordered.Take(take).Select(x => (byte)x.Index).ToList();
        }

        /// <summary>
        /// Several of our triggers can sit on one chain (Nervedo + Non-Finito, Jupredo + Beyond the Pendulum): the
        /// last one activated resolves first. Take the latest trigger context whose prompt matches this hint.
        /// </summary>
        private void ResolveChainPending(DHint hint)
        {
            for (int i = _chainPendings.Count - 1; i >= 0; i--)
            {
                var p = _chainPendings[i];
                bool matches = p switch
                {
                    Pending.NonFinitoSet or Pending.GraflareSet => hint is DHint.SET or DHint.TOFIELD,
                    Pending.NervedoTrigger or Pending.VidoliumEffect => hint == DHint.SPSUMMON,
                    Pending.MediusTrigger => hint is DHint.OPERATECARD or DHint.SPSUMMON or DHint.ATOHAND or DHint.SELECT or DHint.EFFECT,
                    Pending.JupredoSearch or Pending.BeyondSearch or Pending.PatronSearch or Pending.VidoliumSearch or Pending.JunoldoAdd
                        or Pending.TheoMediusSearch or Pending.TheoMediusBanish => hint == DHint.ATOHAND,
                    Pending.Junoldo => hint is DHint.DISCARD or DHint.TOGRAVE,
                    _ => false
                };
                if (!matches)
                    continue;
                _pending = p;
                _chainPendings.RemoveAt(i);
                return;
            }
        }

        private static int Id(DynamicCard card) => OwnId(card);

        /// <summary>What to add to the hand, by the effect that is resolving.</summary>
        private double SearchValue(int id, View view, BotStateHeader header)
        {
            bool mediusNeeded = !Used(MediusThePure, 0) && !view.InHand(MediusThePure) && !view.MonsterOnField(MediusThePure);
            bool highScaleMissing = !view.InHand(Vidolium) && !view.MySpells.Any(c => c.IsCode(Vidolium));
            bool lowScaleMissing = !view.Hand.Any(c => c.IsCode(Nervedo, Jupredo, Junoldo)) && !view.MySpells.Any(c => c.IsCode(Nervedo, Jupredo, Junoldo));

            switch (_pending)
            {
                case Pending.JupredoSearch:
                    return id switch { Terminus => Used(Terminus, 0) || view.InHand(Terminus) ? 2 : 10, Citrinitas => 7, _ => 1 };
                case Pending.BeyondSearch:
                {
                    // Live (2026-11-14): Omega's Terminus never offered Vidolium, so the high scale only comes from Beyond / Treasure.
                    if (lowScaleMissing && !highScaleMissing)
                        return id switch { Junoldo => 10, Nervedo => 7, Jupredo => 6, Vidolium => 3, _ => 1 };
                    return id switch { Vidolium => highScaleMissing ? 10 : 3, Junoldo => 8, Nervedo => 5, Jupredo => 4, _ => 1 };
                }
                case Pending.Terminus:
                    if (mediusNeeded && !_normalSummonUsed) return id == MediusThePure ? 10 : id == TheorealizedMedius ? 5 : 3;
                    return id switch { Vidolium => highScaleMissing ? 10 : 4, TheorealizedMedius => view.InHand(TheorealizedMedius) ? 2 : 8, MediusThePure => 6, _ => 1 };
                case Pending.VidoliumSearch:
                    return id switch { TheorealizedMedius => view.InHand(TheorealizedMedius) ? 2 : 10, Terminus => Used(Terminus, 0) ? 1 : 8, Nervedo => 6, ArtmagePowerPatron => 5, _ => 3 };
                case Pending.JunoldoAdd:
                    return id switch { Vidolium => highScaleMissing ? 10 : 5, Nervedo => 7, Jupredo => 6, Terminus => 6, _ => 3 };
                case Pending.PatronSearch:
                    return id switch
                    {
                        Impasto => view.MySpells.Any(c => c.IsFacedown()) && !view.InHand(Impasto) && RemainingInDeck(view, Impasto) > 0 ? 9 : 9,
                        Vandalism => mediusNeeded ? 10 : 6,
                        Citrinitas => 7,
                        Acropolis => view.HasFieldSpell ? 2 : 6.5,
                        _ => 1
                    };
                case Pending.ArsSearch:
                    return id switch
                    {
                        ArsCorruption => RemainingInDeck(view, Citrinitas) > 0 ? 10 : 6,
                        ArsDivision => 7,
                        Citrinitas => Used(Citrinitas, 1) ? 3 : 10,
                        Philosophorum => 6,
                        _ => 1
                    };
                case Pending.CitrinitasSearch:
                    if (mediusNeeded && !_normalSummonUsed) return id == MediusThePure ? 10 : 2;
                    return id switch { ArsCorruption => 8, ArsFinite => 7, ArsDivision => 6, TheorealizedMedius => 6.5, MediusThePure => 4, _ => 1 };
                case Pending.TheoMediusSearch:
                    bool lullLive = view.ControlArtmageCard || view.ControlDoomZOrElfnote;
                    return id switch { PastLull => lullLive ? 10 : 7, Theorealize => 6, _ => 1 };
                case Pending.TheoMediusBanish:
                    return id switch { ArsCorruption => 9, ArsFinite => 8, Citrinitas => Used(Citrinitas, 1) ? 3 : 8.5, Philosophorum => 7, ArsDivision => 6, _ => 2 };
                case Pending.Acropolis:
                    return id == _announceWanted ? 10 : 1;
                case Pending.Vandalism:
                    return id == MediusThePure ? 10 : 1;
            }

            // Generic: what the hand misses most.
            return id switch
            {
                MediusThePure => mediusNeeded ? 10 : 4,
                Vidolium => highScaleMissing ? 8 : 4,
                TheorealizedMedius => 7,
                Terminus => Used(Terminus, 0) ? 1 : 7,
                Citrinitas => 6,
                Impasto => 6,
                ArsCorruption => 6,
                PastLull => 5,
                _ => 3
            };
        }

        /// <summary>What to Special Summon from the Deck / Extra Deck / GY.</summary>
        private double SummonValue(int id, View view, BotStateHeader header)
        {
            switch (_pending)
            {
                case Pending.MediusTrigger:
                    return id switch { Nervedo => 10, ArtmagePowerPatron => 7, TheorealizedMedius => 6, Jupredo => 4, Junoldo => 3, _ => 1 };
                case Pending.NervedoTrigger:
                {
                    var plan = _plan;
                    if (plan != null && id == plan.NervedoSummon && plan.Route is Route.TreasureArtmageFusion or Route.TreasureNervedoFinmel)
                        return 12;
                    bool mediusOnField = view.MonsterOnField(MediusThePure);
                    bool beyondReady = mediusOnField && view.ExtraAvailable(BeyondThePendulum) && !Used(BeyondThePendulum, 0);
                    return id switch
                    {
                        Jupredo => beyondReady ? 10 : 5,
                        ArtmagePowerPatron => mediusOnField && view.ExtraAvailable(ArtmageDiactorus) ? 9 : 6,
                        TheorealizedMedius => 6.5,
                        Finmel => 6,
                        Graflare => 5.5,
                        Junoldo => 4,
                        _ => 2
                    };
                }
                case Pending.VidoliumEffect:
                    return id switch { Nervedo => Used(Nervedo, 1) ? 5 : 10, TheorealizedMedius => 7, ArtmagePowerPatron => 6, Jupredo => 4, _ => 2 };
                case Pending.ArsSummon:
                    return id switch { ArsCorruption => 9, ArsFinite => 8, _ => 3 };
                case Pending.TheoMediusBanish:
                    return id switch { ArtmageDiactorus => 10, DoomZBreakDiactorus => 6, _ => 2 };
                case Pending.NonFinitoFusion:
                case Pending.PatronFusion:
                    if (_summonTarget != 0 && id == _summonTarget) return 12;
                    return id switch
                    {
                        Nerva => view.MonsterOnField(Nerva) ? 0 : 10,
                        Dragostapelia => _pending == Pending.NonFinitoFusion ? 9.5 : 8,
                        ArtmageDiactorus => view.MonsterOnField(ArtmageDiactorus) ? 3 : 9,
                        NonFinito => 1, // re-making Non-Finito from itself gains nothing
                        _ => 2
                    };
            }
            return id switch
            {
                Nervedo => 8, ArtmagePowerPatron => 7, TheorealizedMedius => 7, MediusThePure => 6, Nerva => 9, ArtmageDiactorus => 8,
                ArsCorruption or ArsFinite => 6, _ => 3
            };
        }

        /// <summary>Pendulum Treasure: the plan's target first; otherwise the trigger worth most right now.</summary>
        private double TreasureValue(int id, View view)
        {
            if (_plan != null && _plan.TreasureTarget == id)
                return 12;
            return id switch
            {
                Nervedo => !Used(Nervedo, 2) && view.FreeMonsterZones > 0 ? 9 : 3,
                Vidolium => !Used(Vidolium, 3) ? 8 : 2,
                Jupredo => !Used(Jupredo, 2) && !Used(Terminus, 0) ? 7 : 2,
                Junoldo => 4,
                _ => 1
            };
        }

        private double PendulumSummonValue(int id, View view) => id switch
        {
            Nervedo => 10,
            Jupredo => 9,
            Junoldo => 8,
            MediusThePure => Used(MediusThePure, 0) ? 4 : 8.5,
            TheorealizedMedius => 7,
            Finmel => 6,
            Graflare => 5,
            AshBlossom or AshBlossomAlt or GhostOgre or DrollAndLockBird or MulcharmyFuwalos => -5, // hand traps stay in hand
            _ => 0
        };

        /// <summary>Non-Finito / Graflare Set: Impasto (hand-trap insurance) first, then the Field Spell for Nerva.</summary>
        private double SetValue(int id, View view) => id switch
        {
            Impasto => 10,
            Acropolis => view.HasFieldSpell ? 2 : (view.MonsterOnField(Nerva) || view.ExtraAvailable(Nerva) ? 8 : 5),
            Citrinitas => Used(Citrinitas, 1) ? 3 : 7,
            Vandalism => Used(MediusThePure, 0) ? 4 : 7.5,
            _ => 1
        };

        /// <summary>Terminus: which Power Patron to send. Nervedo from the Deck (Vidolium revives it) first.</summary>
        private double TerminusSendValue(DynamicCard card, View view)
        {
            int id = Id(card);
            bool fromExtra = (card.CurrentCoordinates.Location & (byte)CardLocation.Extra) != 0;
            return id switch
            {
                Nervedo => fromExtra ? 6 : 10,
                Jupredo => fromExtra ? 5 : 3,
                Junoldo => fromExtra ? 5 : 3,
                Vidolium => fromExtra ? 4 : 2,
                ArtmagePowerPatron => 1,      // only "sent from hand or field" triggers its search
                TheorealizedMedius => 0,
                _ => fromExtra ? 2 : 1
            };
        }

        /// <summary>Material / tribute choice: the most spent card first; keep the interruption pieces.</summary>
        private double MaterialValue(DynamicCard card, View view, BotStateHeader header)
        {
            int id = Id(card);
            double value = -KeepValue(card, view, header);
            if (_summonTarget == BeyondThePendulum && card.HasType(CardType.Pendulum))
                value += 3; // Beyond needs a Pendulum; the Pendulum goes face-up to the Extra Deck (trigger)
            if (_summonTarget == NonFinito && id == Nervedo)
                value += 4; // Nervedo tributed: face-up in the Extra Deck, Special Summons from the Deck
            if (card.HasType(CardType.Pendulum) && (card.CurrentCoordinates.Location & (byte)CardLocation.MonsterZone) != 0)
                value += 1; // a Pendulum used as material comes back face-up to the Extra Deck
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

            if (cardId == Nervedo && index == 0)
            {
                Log(header, "CHOICE", "Nervedo scale: negating the monster effect chained to our Power Patron / Artmage effect.");
                return true;
            }
            if (cardId == Jupredo && index == 3)
                return view.OppField.Any(c => RemovalScore(c, view) >= 2);
            if (cardId == 99311889)
                return false; // alternative GY cost for Nervedo: banish the top 3 instead
            if (OwnCards.Contains(cardId))
                return true;
            return await base.OnSelectYesNoAsync(context, ct);
        }

        public override async Task<int> OnSelectOptionAsync(DecisionContext<SelectOptionData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var options = context.StateData.Options ?? Array.Empty<int>();

            int Pick(int description) => Array.IndexOf(options, description);

            // Medius the Pure: Special Summon the Power Patron (Nervedo) rather than adding it.
            int ss = Pick(SystemStringSpecialSummon), add = Pick(SystemStringAddToHand);
            if (ss >= 0 || add >= 0)
            {
                bool wantAdd = _pending == Pending.MediusTrigger && add >= 0 && _lastMediusPick == TheorealizedMedius;
                int choice = wantAdd ? add : ss >= 0 ? ss : add;
                Log(header, "CHOICE", choice == ss ? "Special Summon the card." : "Add the card to the hand.");
                return choice;
            }

            int vidoliumSummon = Pick(Key(Vidolium, 1)), vidoliumAtk = Pick(Key(Vidolium, 2));
            if (vidoliumSummon >= 0 || vidoliumAtk >= 0)
                return vidoliumSummon >= 0 ? vidoliumSummon : vidoliumAtk;

            int theoAdd = Pick(Key(TheorealizedMedius, 3)), theoDiac = Pick(Key(TheorealizedMedius, 4));
            if (theoAdd >= 0 || theoDiac >= 0)
            {
                var view = await BuildViewAsync();
                bool diactorus = theoDiac >= 0 && view.ExtraAvailable(ArtmageDiactorus) && view.FreeMonsterZones > 0 && (_wentFirst == true || view.OppField.Any());
                _pending = diactorus ? Pending.TheoMediusBanish : Pending.TheoMediusBanish;
                Log(header, "CHOICE", diactorus ? "Theorealized Medius: banish itself, Special Summon Artmage Diactorus (negate body)." : "Theorealized Medius: add an Ars Magna card.");
                return diactorus ? theoDiac : theoAdd >= 0 ? theoAdd : theoDiac;
            }

            int bottom = Pick(Key(Theorealize, 3));
            if (bottom >= 0)
                return bottom; // their top card goes to the bottom

            return await base.OnSelectOptionAsync(context, ct);
        }

        private int _lastMediusPick;

        public override async Task<int> OnAnnounceCardAsync(DecisionContext<AnnounceCardData> context, CancellationToken ct = default)
        {
            if (_announceWanted != 0)
            {
                try
                {
                    var cards = await DuelBotWrapper.GetMatchingCards(context.StateData.AppliableFilters ?? Array.Empty<int>());
                    if (cards.Cards?.Any(c => c.ID == _announceWanted || c.Alias == _announceWanted) == true)
                    {
                        int wanted = _announceWanted;
                        _announceWanted = 0;
                        return wanted;
                    }
                }
                catch
                {
                    // fall back to the default announcement
                }
            }
            return await base.OnAnnounceCardAsync(context, ct);
        }

        public override async Task<CardPosition> OnSelectPositionAsync(DecisionContext<SelectPositionData> context, CancellationToken ct = default)
        {
            var positions = context.StateData.Positions ?? Array.Empty<byte>();
            var view = await BuildViewAsync();
            int cardId = context.StateData.CardID;
            int baseAttack = cardId switch
            {
                Nerva => 3300, GustavRocket => 5000, GustavMax => 3000, ArtmageDiactorus => 2800, NonFinito or Finmel => 2400, Graflare => 2100,
                MediusThePure or TheorealizedMedius => 1800, ArsFinite or ArsDivision or ArsCorruption => 1000, _ => 300
            };
            int strongest = view.OppMonsters.Where(c => c.IsFaceup() && c.IsAttack()).Select(c => c.Attack).DefaultIfEmpty(0).Max();
            CardPosition wanted = baseAttack >= 2000 || baseAttack > strongest ? CardPosition.FaceUpAttack : CardPosition.FaceUpDefence;
            if (wanted == CardPosition.FaceUpAttack && positions.Contains((byte)CardPosition.FaceUpDefence) &&
                Planning.DefensiveSimulator.PreferDefense(view.OppMonsters, view.MyMonsters, view.MyLp, baseAttack, view.Hand.Concat(view.MyGrave).FirstOrDefault(c => c.IsCode(cardId)).Defense))
                return CardPosition.FaceUpDefence;
            if (positions.Contains((byte)wanted))
                return wanted;
            return await base.OnSelectPositionAsync(context, ct);
        }
    }
}
