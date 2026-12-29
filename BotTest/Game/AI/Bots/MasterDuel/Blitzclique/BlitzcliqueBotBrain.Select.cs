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
        public override async Task<IList<byte>?> OnSelectCardAsync(DecisionContext<SelectCardData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            var hint = (DHint)state.SelectionHint;
            if (hint == DHint.ATOHAND)
            {
                _tracker.NoteAddToHandPrompt();
                if (cards.Length > 0 && cards.All(c => !IsMine(c) && c.CurrentCoordinates.Location == (int)CardLocation.Grave))
                {
                    _karmaelSpent = true;
                    Log(header, "REPLACEMENT", "Opponent graveyard return: minimize reuse, including Dimension Shifter.");
                }
            }

            var picked = SelectCards(cards, state.Minimum, state.Maximum, hint, view, header);
            if (picked != null)
            {
                Log(header, "SELECT", $"{hint} ({_pending}): {string.Join("; ", picked.Select(index => Describe(cards[index])))}{Offered(cards)}");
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
            if (cards.Length == 0 || state.Minimum <= 0)
                return await base.OnSelectUnselectCardAsync(context, ct);

            // Omega's select/unselect protocol takes ONE card per prompt and re-prompts until the group is complete
            // (several indexes is an invalid answer). Cards past SelectableCount are the ones already picked.
            var choosable = state.SelectableCount > 0 && state.SelectableCount < cards.Length ? cards.Take(state.SelectableCount).ToArray() : cards;
            var picked = SelectCards(choosable, 1, 1, (DHint)state.SelectionHint, view, header);
            if (picked != null)
            {
                picked = picked.Take(1).ToList();
                Log(header, "SELECT", $"{(DHint)state.SelectionHint} (unselect, {_pending}): {string.Join("; ", picked.Select(index => Describe(choosable[index])))}{Offered(choosable)}");
            }
            return picked ?? await base.OnSelectUnselectCardAsync(context, ct);
        }

        private IList<byte>? SelectCards(DynamicCard[] cards, int minimum, int maximum, DHint hint, View view, BotStateHeader header)
        {
            if (cards.Length == 0 || minimum > cards.Length)
                return null;

            if (hint == DHint.ATOHAND && minimum <= 1 && !IsOpponentTurn(header) &&
                _pending is Pending.CoulombSearch or Pending.AlternatorSearch)
            {
                var route = SearchRoute(view, cards.Select(c => c.ID), _pending == Pending.CoulombSearch);
                if (route.Id > 0)
                {
                    Log(header, "EXTRA PLAN", route.Line);
                    return new byte[] { (byte)Array.FindIndex(cards, c => c.ID == route.Id) };
                }
            }
            if (_pending == Pending.BreakawayDestroy && _bounceCost.ID > 0 &&
                hint is DHint.RTOHAND or DHint.TARGET && cards.All(IsMine))
            {
                int cost = Array.FindIndex(cards, c => c.ID == _bounceCost.ID &&
                    c.CurrentCoordinates.Equals(_bounceCost.CurrentCoordinates));
                _bounceCost = default;
                if (cost >= 0) return new byte[] { (byte)cost };
            }
            int pinned = _tracker.TargetIndex(_pendingCard, cards, hint, minimum);
            if (pinned >= 0)
            {
                if (_pending == Pending.BreakawayDestroy) _blitzDestroyPicked = true;
                return new byte[] { (byte)pinned };
            }
            if (_pending == Pending.WhiskerSummon && hint is DHint.DESTROY or DHint.TARGET)
            {
                var chosen = WhiskerTargets(cards, minimum, maximum, IsMine, c =>
                {
                    double score = DestroyScore(Mask(c), view, false);
                    return _clearForLethal && score >= 1 && (c.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) != 0
                        ? score + 100 : score;
                });
                if (chosen.Count > 0) _blitzDestroyPicked = true;
                int sets = chosen.Count(i => !IsMine(cards[i]) && cards[i].IsFacedown());
                if (sets > 0) { _expectedOppDestroyed += sets; _tracker.ExpectOpponentRemoval(sets); }
                return chosen;
            }
            int need = Math.Max(1, minimum);
            bool allMineInGrave = cards.All(card => IsMine(card) && (card.CurrentCoordinates.Location & (byte)CardLocation.Grave) != 0);
            bool allInHand = cards.All(card => (card.CurrentCoordinates.Location & (byte)CardLocation.Hand) != 0);

            Func<DynamicCard, double>? score = hint switch
            {
                DHint.ATOHAND when cards.All(c => !IsMine(c) && c.CurrentCoordinates.Location == (int)CardLocation.Grave)
                    => c => -ReturnRisk(c.ID, view.OppGrave.Count),
                DHint.ATOHAND when _pending == Pending.PrisonSearch => c =>
                    c.IsCode(Kamra) ? (view.InHand(Kamra) || view.OnMyField(Kamra) ? 4 : 10) : c.IsCode(Escape) ? 8 : 0,
                DHint.SPSUMMON when _pending == Pending.UnchainedRecruit => c => c.IsCode(Kamra) ? 10 : 0,
                DHint.DESTROY or DHint.TARGET when _pending == Pending.KamraHand && cards.All(IsMine) => c => KamraCost(c, view),
                DHint.DESTROY or DHint.TARGET when _pending == Pending.EscapeDestroy =>
                    c => IsMine(c) ? c.IsCode(Kamra) ? 20 : -20 : DestroyScore(Mask(c), view, true),
                DHint.POSCHANGE or DHint.POSITION when _pending == Pending.KamraHand =>
                    c => IsMine(c) ? -10 : c.Attack - c.Defense,
                DHint.RELEASE or DHint.TRIBUTE when _pending == Pending.Kaiju =>
                    c => IsMine(c) ? -100 : c.IsCode(Karmael) && c.Overlays?.Length > 0 ? 30 : Planning.ChainResolution.CanSwap(c) ? 29 : ThreatOf(Mask(c), view),
                DHint.DESTROY or DHint.TARGET when _pending == Pending.BreakawayDestroy && _tracker.Activator.ID > 0 =>
                    c => IsMine(c) ? -100 : DestroyScore(Mask(c), view, true) +
                        (c.CurrentCoordinates.Equals(_tracker.Activator.CurrentCoordinates) && Planning.ChainResolution.Persistent(c) ? 20 : 0),
                DHint.DESTROY or DHint.TARGET when _pending == Pending.SpellRemoval =>
                    c => IsMine(c) ? -100 : DestroyScore(Mask(c), view, true),
                DHint.DESTROY or DHint.TARGET when _pending == Pending.PairRemoval =>
                    c => IsMine(c) ? -100 : c.IsCode(ThunderKing) ? 20 : DestroyScore(Mask(c), view, false),
                DHint.XMATERIAL or DHint.SMATERIAL or DHint.FMATERIAL when _pending == Pending.ExtraMaterial =>
                    c => !IsMine(c) ? 30 : _plannedMaterials.Contains(c.ID) ? 25 : c.IsCode(CoralDragon, PrimaDonna) ? 8 : c.IsCode(Kamra) && view.MySpells.Any(x => x.IsCode(Escape)) ? -9 : -KeepValue(c, view, header),
                DHint.TARGET or DHint.EQUIP or DHint.REMOVE or DHint.TOGRAVE or DHint.RTOHAND or DHint.TOFIELD or DHint.DESTROY
                    when _pending == Pending.ExtraEffect && cards.Any(c => !IsMine(c)) =>
                    c => IsMine(c) ? -20 : ThreatOf(Mask(c), view) + Planning.DefensiveSimulator.RemovalGain(c, view.OppMonsters, view.MyMonsters, view.MyLp, _karmaelSpent || view.OppGrave.Count == 0) + (c.IsCode(Karmael, ThunderKing) ? 5 : 0)
                        + (Planning.ChainResolution.CanSwap(c) && _pendingCard is Dingirsu or Drastrius ? 15 : 0),
                DHint.ATOHAND when _pending == Pending.AlternatorSearch && IsOpponentTurn(header) &&
                    !view.InHand(CrackleBlitzclique) && !Used(CrackleBlitzclique, 0) =>
                    c => c.IsCode(CrackleBlitzclique) ? 12 : NeedScore(c.ID, view, header),
                DHint.ATOHAND => card => NeedScore(card.ID, view, header),
                DHint.SPSUMMON when _pending == Pending.ExtraEffect && cards.Any(c => c.IsCode(Shatranga)) =>
                    c => c.IsCode(Shatranga) ? 20 : 0,
                DHint.SPSUMMON when allInHand && _pending == Pending.SteppleaderSummon && _stepBody > 0 =>
                    card => card.ID == _stepBody ? 100 : SummonFromHandValue(card, view, header),
                DHint.SPSUMMON when allInHand => card => SummonFromHandValue(card, view, header),
                DHint.TARGET when allMineInGrave || _pending is Pending.SteppleaderAdd or Pending.ReturnStrokeRecover => card => NeedScore(card.ID, view, header),
                DHint.TARGET or DHint.DISABLE or DHint.FACEUP when _pending == Pending.Interruption => card => ImpermanenceTarget(card, view),
                DHint.DISABLE or DHint.TARGET when _pending == Pending.BoxfishNegate => card => ImpermanenceTarget(card, view),
                DHint.DISABLE => card => ImpermanenceTarget(card, view),
                DHint.RELEASE when cards.All(card => !IsMine(card)) => card => ThreatOf(Mask(card), view), // Lava Golem: their best 2
                DHint.TOGRAVE when _pending == Pending.Popperup => card => PopperupSendValue(card, view, header),
                DHint.TARGET or DHint.DESTROY => card => DestroyScore(IsMine(card) ? card : Mask(card), view, targeting: hint == DHint.TARGET),
                DHint.RTOHAND => card => BounceValue(card, view, header),
                DHint.TODECK when _pending == Pending.AlternatorSearch && IsOpponentTurn(header) =>
                    c => EmergencySearch(view) && c.IsCode(Steppleader, Overvolt) ? 15 :
                        c.IsCode(WhiskerBlitzclique) && !_blitzDestroyPicked &&
                        (c.CurrentCoordinates.Location & (int)CardLocation.Hand) != 0 ? 10 : -KeepValue(c, view, header),
                DHint.TODECK or DHint.DISCARD => card => -KeepValue(card, view, header),
                DHint.TOGRAVE when _pending == Pending.FoolishBurial => card => card.IsCode(EmiBlitzclique) ? 10 : card.IsCode(WhiskerBlitzclique) ? 6 : IsThunder(card) ? 4 : 0,
                DHint.TOGRAVE when _pending == Pending.OnFieldSearch || cards.All(card => (card.CurrentCoordinates.Location & (byte)CardLocation.Deck) != 0) => card => CrackleSendValue(card, view),
                DHint.TOGRAVE => card => -KeepValue(card, view, header),
                DHint.TOFIELD or DHint.SET => card => PlaceTrapValue(card, view),
                DHint.ATTACKTARGET => card => AttackTargetValue(card, view),
                DHint.SMATERIAL or DHint.FMATERIAL or DHint.LMATERIAL or DHint.XMATERIAL or DHint.RELEASE or DHint.TRIBUTE => card => -KeepValue(card, view, header),
                _ => null
            };

            if (score == null)
                return null;

            var ordered = cards.Select((card, index) => new { Index = index, Score = score(card) +
                (IsMine(card) ? Planning.ChainResolution.CostRelief(_tracker.Activator, card, hint, minimum) : 0) }).OrderByDescending(x => x.Score).ToList();

            if (hint is DHint.DESTROY or DHint.TARGET && _pending == Pending.Overvolt)
                _handOnly = true;
            if (hint == DHint.SPSUMMON && allInHand && _pending is Pending.SurgeReveal or Pending.GrainReveal or Pending.WhiskerSummon or Pending.EmiTrigger or Pending.CrackleReveal)
                _handOnly = true;
            int take = need;
            if (_pending == Pending.EscapeDestroy && need == 2 && cards.Any(IsMine) && cards.Any(c => !IsMine(c)))
                return new byte[] { (byte)ordered.First(x => IsMine(cards[x.Index])).Index, (byte)ordered.First(x => !IsMine(cards[x.Index])).Index };
            if (hint == DHint.SPSUMMON && _pending == Pending.WhiskerSummon)
            {
                if (_finishBodies > 0)
                {
                    int count = Math.Clamp(_finishBodies, need, Math.Max(need, maximum));
                    _finishBodies = 0;
                    return cards.Select((c, i) => (c.Attack, i)).OrderByDescending(x => x.Attack)
                        .Take(count).Select(x => (byte)x.i).ToArray();
                }
                int targets = view.OppField.Count(c => DestroyScore(c, view, false) >= 1);
                bool attack = !IsOpponentTurn(header) && header.CurrentTurn > 1 &&
                    (DuelPhase)header.CurrentPhase is DuelPhase.Main1 or DuelPhase.BattleStart or DuelPhase.BattleStep;
                int worth = WhiskerCount(ordered.Select(x => x.Score).ToArray(), Math.Min(maximum, view.FreeMonsterZones),
                    view.ThundersOnField, targets, attack, _summonPunished);
                take = Math.Clamp(worth, need, Math.Max(need, maximum));
            }
            else if (hint == DHint.TOGRAVE && _pending == Pending.Popperup)
            {
                // Up to 3: every card worth sending; Popperup's LP cost depends on the hand left, not on this count.
                int worth = ordered.Count(x => x.Score > 0);
                take = Math.Clamp(worth, need, Math.Max(need, maximum));
            }

            if (hint == DHint.SPSUMMON && _pending == Pending.WhiskerSummon)
                take = Planning.SummonTracker.Limit(take, need, _summons.Count,
                    _opponentModel.Chance(Opponent.InterruptionKind.SummonCount), false);
            if (hint is DHint.DESTROY or DHint.TARGET && _pending is Pending.EmiTrigger or Pending.SurgeReveal or Pending.GrainReveal
                    or Pending.CrackleReveal or Pending.WhiskerSummon or Pending.BreakawayDestroy or Pending.Overvolt)
                _blitzDestroyPicked = true;
            if (hint is DHint.DESTROY or DHint.TARGET)
            {
                int removed = ordered.Take(take).Count(x => !IsMine(cards[x.Index]) && cards[x.Index].IsFacedown());
                _expectedOppDestroyed += removed;
                _tracker.ExpectOpponentRemoval(removed);
            }
            return ordered.Take(take).Select(x => (byte)x.Index).ToList();
        }

        internal static IList<byte> WhiskerTargets(DynamicCard[] cards, int minimum, int maximum,
            Func<DynamicCard, bool> mine, Func<DynamicCard, double> value)
        {
            var ranked = cards.Select((c, i) => (Index: (byte)i, Score: !mine(c) ? value(c) :
                c.IsCode(WhiskerBlitzclique) ? -100 : c.IsCode(HideoutCoulomb) ? -90 :
                c.IsCode(ReturnStroke) ? -80 : -10 - Math.Max(0, c.Attack) / 1000.0))
                .OrderByDescending(x => x.Score).ToArray();
            int count = Math.Clamp(ranked.Count(x => x.Score >= 1), minimum, Math.Max(minimum, maximum));
            return ranked.Take(count).Select(x => x.Index).ToArray();
        }

        private double ImpermanenceTarget(DynamicCard card, View view)
        {
            if (IsMine(card))
                return -10;
            if (card.IsCode(Karmael) && LiveKarmael(new[] { card }, view.OppGrave.Count, _karmaelSpent)) return 25;
            double score = ThreatOf(Mask(card), view);
            if (card.HasStatus(Status.Chaining))
                score += 5; // the monster that is activating right now
            if (card.IsDisabled())
                score -= 4;
            return score;
        }

        /// <summary>Bounce cost for Whisker / Breakaway / Return Stroke: Emi is the best (she re-triggers).</summary>
        private double BounceValue(DynamicCard card, View view, BotStateHeader header)
        {
            if (!IsMine(card))
                return DestroyScore(Mask(card), view, false); // bouncing an opponent card (unused in this list)
            if (card.IsCode(EmiBlitzclique))
                return EmiTriggerAvailable ? 10 : 4;
            if (card.IsCode(WhiskerBlitzclique))
                return -5;
            // A Thunder whose hand effect is still unused this turn can be revealed again from hand.
            if (card.IsCode(SurgeBlitzclique) || card.IsCode(GrainBlitzclique))
                return HandEffectAvailable(card.ID, header) ? 6 : 2;
            if (card.IsCode(CrackleBlitzclique))
                return IsOpponentTurn(header) && HandEffectAvailable(CrackleBlitzclique, header) ? 5 : 3;
            return 1;
        }

        /// <summary>Crackle: which Blitzclique Spell/Trap to send from the Deck to the GY.</summary>
        private double CrackleSendValue(DynamicCard card, View view)
        {
            if (card.IsCode(Breakaway))
                return view.InMyGrave(Breakaway) ? 3 : 8;       // comes back to hand on the next destruction
            if (card.IsCode(Steppleader))
                return view.OnMyField(Steppleader) || view.InHand(Steppleader) ? 1 : 7;
            if (card.IsCode(Alternator))
                return 5;                                         // banish from GY: search Coulomb / Spell
            if (card.IsCode(ReturnStroke))
                return 4.5;                                       // banish from GY: return a Blitzclique monster
            return 0;
        }

        /// <summary>Breakaway: which Continuous Trap to place face-up.</summary>
        private double PlaceTrapValue(DynamicCard card, View view)
        {
            bool blitzMonsterOnField = view.MyMonsters.Any(monster => monster.IsFaceup() && monster.IsCode(BlitzMonsters));
            if (card.IsCode(ReturnStroke))
            {
                double value = 6 + (blitzMonsterOnField ? 1 : -2);
                if (_matchup is Matchup.SkyStriker or Matchup.Lunalight)
                    value += 2; // their engines are Spells (Engage, Polymerization / Lunalight Fusion)
                return value;
            }

            if (card.IsCode(Alternator))
                return 6.5 + (_matchup == Matchup.Exosister ? 1 : 0);
            return 1;
        }

        public override async Task<bool> OnSelectYesNoAsync(DecisionContext<SelectYesNoData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            int description = context.StateData.Description;
            int cardId = description >> 4;

            if (description == Key(WhiskerBlitzclique, 2) ||
                _pending == Pending.WhiskerSummon && (cardId == WhiskerBlitzclique || description is 0 or -1))
            {
                bool worth = view.OppField.Any(card => DestroyScore(card, view, false) >= 1.0);
                Log(header, "CHOICE", worth ? "Whisker: destroying opponent cards." : "Whisker: nothing worth destroying, skipping the destruction.");
                return worth;
            }

            if (cardId == Kamra && _pending == Pending.KamraHand)
                return view.OppField.Any() || !_searchLocked;
            if (cardId == Dingirsu && view.OnMyField(Dingirsu)) return true;
            if (cardId == ThunderDragonColossus)
                return true;

            if (OwnCards.Contains(cardId))
                return true;

            return await base.OnSelectYesNoAsync(context, ct);
        }

        public override async Task<int> OnSelectOptionAsync(DecisionContext<SelectOptionData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var options = context.StateData.Options ?? Array.Empty<int>();

            int banish6 = Array.IndexOf(options, Key(PotOfExtravagance, 1));
            int banish3 = Array.IndexOf(options, Key(PotOfExtravagance, 0));
            if (banish6 >= 0 || banish3 >= 0)
            {
                Log(header, "CHOICE", banish6 >= 0 ? "Extravagance: banish 6, draw 2." : "Extravagance: banish 3, draw 1.");
                return banish6 >= 0 ? banish6 : banish3;
            }

            int place = Array.IndexOf(options, Key(Breakaway, 2));
            int destroy = Array.IndexOf(options, Key(Breakaway, 3));
            if (place >= 0 || destroy >= 0)
            {
                bool wantDestroy = _pending == Pending.BreakawayDestroy || IsOpponentTurn(header);
                int pick = wantDestroy && destroy >= 0 ? destroy : place >= 0 ? place : destroy;
                Log(header, "CHOICE", pick == destroy ? "Breakaway mode: bounce a Thunder and destroy a card." : "Breakaway mode: place a Continuous Trap.");
                return pick;
            }

            return await base.OnSelectOptionAsync(context, ct);
        }

        public override async Task<CardPosition> OnSelectPositionAsync(DecisionContext<SelectPositionData> context, CancellationToken ct = default)
        {
            var positions = context.StateData.Positions ?? Array.Empty<byte>();
            var view = await BuildViewAsync();
            int cardId = context.StateData.CardID;

            if (_clearForLethal && _pending == Pending.WhiskerSummon && positions.Contains((byte)CardPosition.FaceUpAttack))
                return CardPosition.FaceUpAttack;
            int baseAttack = cardId switch
            {
                ThunderKing => 3300, Kamra => 2000, Shatranga or Gymir => 3000,
                Drastrius => 2700, SilentArk => 2100, AlbaLenatus => 2500, PrimaDonna or AngelechyEnlisted => 1500,
                Archethys => 1000 + 500 * view.Hand.Count,
                Dingirsu => 2600, CoralDragon => 2400, Brionac => 2300, Packbit => 2900,
                WhiskerBlitzclique => 3000,
                SurgeBlitzclique => 1800,
                CrackleBlitzclique => 1500,
                GrainBlitzclique => 1200,
                EmiBlitzclique => 900,
                _ => 2000
            } + (!ExtraBoss(cardId) && view.OnMyField(HideoutCoulomb) ? 500 : 0);

            if (_pending == Pending.EmiTrigger && IsOpponentTurn(context.Header) &&
                Planning.BattleWindow.Open((DuelPhase)context.Header.CurrentPhase) && positions.Contains((byte)CardPosition.FaceUpDefence))
                return CardPosition.FaceUpDefence;
            int strongest = view.OppMonsters.Where(card => card.IsFaceup() && card.IsAttack()).Select(card => card.Attack).DefaultIfEmpty(0).Max();
            CardPosition wanted = baseAttack >= 2000 || baseAttack > strongest ? CardPosition.FaceUpAttack : CardPosition.FaceUpDefence;
            if (cardId == Kamra && _ogrePayment && strongest > baseAttack &&
                positions.Contains((byte)CardPosition.FaceUpDefence)) return CardPosition.FaceUpDefence;
            if (wanted == CardPosition.FaceUpAttack && positions.Contains((byte)CardPosition.FaceUpDefence) &&
                Planning.DefensiveSimulator.PreferDefense(view.OppMonsters, view.MyMonsters, view.MyLp, baseAttack, view.Hand.Concat(view.MyGrave).FirstOrDefault(c => c.IsCode(cardId)).Defense))
                return CardPosition.FaceUpDefence;
            if (positions.Contains((byte)wanted))
                return wanted;
            return await base.OnSelectPositionAsync(context, ct);
        }

        public override Task<IList<byte>?> OnSelectSumAsync(DecisionContext<SelectSumData> context, CancellationToken ct = default)
        {
            var choice = _pending == Pending.ExtraMaterial ? SynchroMaterials(context.StateData, _extraTarget, _plannedMaterials) : null;
            return choice != null ? Task.FromResult<IList<byte>?>(choice) : base.OnSelectSumAsync(context, ct);
        }
    }
}
