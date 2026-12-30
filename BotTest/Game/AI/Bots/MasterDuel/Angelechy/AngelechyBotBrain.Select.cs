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
        public override async Task<IList<byte>?> OnSelectCardAsync(DecisionContext<SelectCardData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            if ((DHint)state.SelectionHint == DHint.ATOHAND)
            {
                _beforeReplacement = null;
                _tracker.NoteAddToHandPrompt();
            }

            var picked = (DHint)state.SelectionHint is DHint.SPSUMMON or DHint.TOFIELD ? null : OppositionPair(cards, Math.Max(1, state.Minimum), view);
            picked ??= SelectCards(cards, state.Minimum, state.Maximum, (DHint)state.SelectionHint, view, header);
            if (picked != null)
            {
                Log(header, "SELECT", $"{(DHint)state.SelectionHint} [{_intent.Label}]: {string.Join(", ", picked.Select(index => Describe(cards[index])))}");
                return picked;
            }

            Log(header, "SELECT", $"{(DHint)state.SelectionHint}: default selection among {string.Join(", ", cards.Select(Describe))}.");
            return await base.OnSelectCardAsync(context, ct);
        }

        public override async Task<IList<byte>?> OnSelectUnselectCardAsync(DecisionContext<SelectUnselectCardData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            Log(header, "PROMPT", $"SelectUnselect hint {(DHint)state.SelectionHint} min {state.Minimum} max {state.Maximum} cancelable {state.Cancelable} cards: {string.Join(", ", cards.Select(Describe))}");
            if (cards.Length == 0)
                return await base.OnSelectUnselectCardAsync(context, ct);

            // Omega's select/unselect protocol takes ONE card per prompt (it re-prompts until the group is complete);
            // answering with several indexes is an invalid response and the bot is made to surrender.
            var picked = OppositionPair(cards, 1, view) ??
                SelectCards(cards, 1, 1, (DHint)state.SelectionHint, view, header);
            if (picked != null && picked.Count > 1)
                picked = picked.Take(1).ToList();
            if (picked != null)
            {
                Log(header, "SELECT", $"{(DHint)state.SelectionHint} (unselect) [{_intent.Label}]: {string.Join(", ", picked.Select(index => Describe(cards[index])))}");
                return picked;
            }
            return await base.OnSelectUnselectCardAsync(context, ct);
        }

        /// <summary>
        /// Opposition: "choose 2 Angelechy monsters in your Extra Deck" — the one we give (Seneschal) and the one
        /// we place. Omega may send it as one selection or one card at a time.
        /// </summary>
        private IList<byte>? OppositionPair(DynamicCard[] cards, int count, View view)
        {
            if (_intent.Kind != StepKind.Opposition || !cards.All(card => At(card, CardLocation.Extra)) || cards.Length == 0)
                return null;
            var sim = BuildSim(view);
            int give = _intent.Give != 0 ? _intent.Give : Seneschal;
            int place = _intent.Places.Count > 0 ? _intent.Places.Peek() : AngelechyPlanner.PlaceChoices(sim, requireNewName: true).FirstOrDefault(id => id != give);
            var picked = new List<byte>();
            bool giveDone = _intent.PickedInGroup.Contains(give);
            int gi = giveDone ? -1 : Array.FindIndex(cards, card => card.IsCode(give));
            if (gi >= 0) picked.Add((byte)gi);
            int pi = Enumerable.Range(0, cards.Length).FirstOrDefault(i => i != gi && cards[i].IsCode(place), -1);
            if (pi >= 0) picked.Add((byte)pi);
            if (picked.Count == 0)
                return null;
            foreach (byte index in picked.Take(Math.Max(1, count)))
                _intent.PickedInGroup.Add(cards[index].ID);
            return picked.Take(Math.Max(1, count)).ToList();
        }

        private IList<byte>? SelectCards(DynamicCard[] cards, int minimum, int maximum, DHint hint, View view, BotStateHeader header)
        {
            if (cards.Length == 0 || minimum > cards.Length)
                return null;

            if (SantaTribute(cards, minimum, view) is { } tribute) return tribute;
            if (_respondingWith == EffectVeiler && minimum <= 1 && cards.All(c => !IsMine(c) && At(c, CardLocation.MonsterZone)))
            {
                int target = _tracker.TargetIndex(EffectVeiler, cards, DHint.TARGET, minimum);
                bool hasSet = OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells);
                if (target < 0 || !VeilerLegal(cards[target], hasSet))
                    target = Enumerable.Range(0, cards.Length).Where(i => VeilerLegal(cards[i], hasSet) && !_veiled.Contains(VeilerKey(cards[i])))
                        .OrderByDescending(i => ThreatOf(cards[i], view)).FirstOrDefault(-1);
                _respondingWith = 0;
                if (target >= 0)
                {
                    _veiled.Add(VeilerKey(cards[target]));
                    return new byte[] { (byte)target };
                }
            }
            int pinned = _tracker.TargetIndex(_respondingWith, cards, _respondingWith == ForbiddenChalice ? DHint.TARGET : hint, minimum);
            if (pinned >= 0) return new byte[] { (byte)pinned };
            if (_respondingWith == DominusSpark && minimum <= 1 &&
                hint is DHint.TARGET or DHint.REMOVE or DHint.FACEUP or DHint.SELECT &&
                cards.All(card => !IsMine(card) && At(card, CardLocation.MonsterZone)))
            {
                // Omega can replace the original target before prompting. Re-evaluate only the legal targets.
                var battle = new Planning.BattleWindow(view.OppMonsters, view.MyMonsters, view.MyLp, view.Attacker, view.Defender);
                var target = battle.BestRemoval(card => cards.Any(candidate => Planning.BattleWindow.Same(card, candidate)));
                int index = Array.FindIndex(cards, card => Planning.BattleWindow.Same(card, target));
                if (index >= 0) return new byte[] { (byte)index };
                return new byte[] { (byte)Array.IndexOf(cards, cards.MaxBy(card => TargetValue(card, view))) };
            }
            int need = Math.Max(1, minimum);
            bool allMine = cards.All(IsMine);
            bool allOpp = cards.All(card => !IsMine(card));
            bool allExtra = cards.All(card => At(card, CardLocation.Extra));
            bool allDeck = cards.All(card => At(card, CardLocation.Deck));
            bool allOwnSpellZone = allMine && cards.All(OnSpellZone);
            var sim = BuildSim(view);

            // Score each card; higher = picked first. Queued intents win.
            Func<DynamicCard, double>? score = null;
            int take = need;

            switch (hint)
            {
                case DHint.SPSUMMON when allExtra && _intent.Kind == StepKind.Opposition && cards.Length == 2 && _intent.Give != 0:
                    score = card => card.IsCode(_intent.Give) ? 100 : 0;
                    break;
                case DHint.SPSUMMON when allExtra:
                    score = card => QueueScore(_intent.Summons, card) + BodyValue(card.ID, sim, header);
                    break;
                case DHint.TOFIELD when allExtra || cards.All(card => IsPiece(card.ID)):
                    score = card => QueueScore(_intent.Places, card) + PlaceValue(card.ID, sim);
                    break;
                case DHint.TOFIELD when cards.All(card => IsFieldSpellId(card.ID)):
                    score = card => (card.IsCode(_intent.FieldChoice) ? 100 : 0) + FieldValue(card, sim);
                    break;
                case DHint.SELECT when allExtra && need == 2 && (_intent.Kind == StepKind.Opposition || _intent.Card == Opposition):
                {
                    int give = _intent.Give != 0 ? _intent.Give : Seneschal;
                    int place = _intent.Places.Count > 0 ? _intent.Places.Peek() : AngelechyPlanner.PlaceChoices(sim, requireNewName: true).FirstOrDefault(id => id != give);
                    var indices = new List<byte>();
                    int gi = Array.FindIndex(cards, card => card.IsCode(give));
                    int pi = Array.FindIndex(cards, (card) => card.IsCode(place) && Array.IndexOf(cards, card) != gi);
                    if (gi >= 0) indices.Add((byte)gi);
                    if (pi >= 0 && pi != gi) indices.Add((byte)pi);
                    if (indices.Count == 2)
                        return indices;
                    score = card => card.IsCode(Seneschal) ? 10 : PlaceValue(card.ID, sim);
                    break;
                }
                case DHint.ATOHAND:
                    score = card => QueueScore(_intent.Searches, card) + NeedScore(card.ID, view, header);
                    break;
                case DHint.DISCARD when _intent.Kind == StepKind.CheckkerGy:
                    score = card => (card.IsCode(_intent.Discard) ? 100 : 0) - AngelechyPlanner.GyDiscardCost(sim, card.ID);
                    break;
                case DHint.DISCARD:
                    score = card => (card.IsCode(_intent.Discard) ? 100 : 0) - AngelechyPlanner.DiscardCost(sim, card.ID) - (IsSpellTrap(card.ID) ? 0 : 5);
                    break;
                case DHint.TOGRAVE when allDeck:
                    score = card => QueueScore(_intent.Sends, card) + DeckSendValue(card.ID, sim);
                    break;
                case DHint.TOGRAVE:
                    // The same name can be in the S/T zone and on a temporary body.
                    score = card => At(card, CardLocation.MonsterZone) &&
                        (card.IsCode(Seneschal) || sim.Mons.Any(m => m.Temp && m.Seq == card.CurrentCoordinates.Sequence && m.Id == card.ID))
                        ? -1000 : QueueScore(_intent.CostSends, card) - KeepValue(card, view, sim);
                    break;
                case DHint.TODECK when allOwnSpellZone:
                    score = card => (card.IsCode(_intent.Return) ? 100 : 0) + ReturnPreference(card.ID);
                    break;
                case DHint.TODECK:
                    // Opposition (GY): shuffle as many useful Angelechy cards as allowed.
                    score = card => RecycleValue(card.ID);
                    take = Math.Clamp(cards.Count(card => RecycleValue(card.ID) > 0), need, Math.Max(need, maximum));
                    break;
                case DHint.REMOVE when allExtra && allMine:
                    score = card => -ExtraKeepValue(card.ID, view);
                    break;
                case DHint.REMOVE when allMine:
                    // Hyperion's cost: a Fairy from hand / GY.
                    score = card => -(card.IsCode(Enlisted) ? 1 : 3);
                    break;
                case DHint.TARGET or DHint.FACEUP when _intent.Kind == StepKind.DoomedDragon && _intent.Return != 0 && cards.Any(card => IsMine(card) && card.IsCode(_intent.Return)):
                    // Doomed Dragon: our own Angelechy monster goes back to the S/T Zone (placed trigger again).
                    // Omega sends this prompt with the FACEUP hint (seen live on 2026-11-14), not TARGET.
                    score = card => IsMine(card) && card.IsCode(_intent.Return) ? 100 : -10;
                    break;
                case DHint.TARGET when _intent.Kind == StepKind.TrapTuneGy && allMine:
                    score = card => card.IsCode(_intent.Return) ? 100 : card.IsCode(Verdict) ? 3 : card.IsCode(Disturbance) ? 2 : 1;
                    break;
                case DHint.REMOVE or DHint.TARGET or DHint.DESTROY or DHint.DISABLE or DHint.FACEUP or DHint.RTOHAND when !allMine:
                    score = card => IsMine(card) ? -10 : TargetValue(card, view);
                    break;
                case DHint.CONTROL:
                    score = card => card.IsCode(Enlisted) ? 10 : IsPiece(card.ID) ? 2 : 0;
                    break;
                case DHint.SMATERIAL:
                    score = card => QueueScore(_intent.Materials, card) + MaterialValue(card);
                    break;
                case DHint.RELEASE or DHint.TRIBUTE or DHint.XMATERIAL or DHint.LMATERIAL or DHint.FMATERIAL:
                    score = card => MaterialValue(card);
                    break;
                case DHint.ATTACKTARGET:
                    score = card => AttackTargetValue(card, view);
                    break;
                case DHint.TARGET or DHint.DISABLE when allMine:
                    score = card => card.IsCode(_intent.Return) ? 10 : ReturnPreference(card.ID);
                    break;
            }

            if (score == null)
                return null;

            var ordered = cards.Select((card, index) => new { Index = index, Score = score(card) +
                (IsMine(card) ? Planning.ChainResolution.CostRelief(_tracker.Activator, card, hint, minimum) : 0) }).OrderByDescending(x => x.Score).Take(take).ToList();
            if (_intent.Kind == StepKind.MonsterEffect && hint == DHint.REMOVE && ordered.Count == 1 &&
                !IsMine(cards[ordered[0].Index]) && _respondingWith == 0)
                _banishes.Aim(cards[ordered[0].Index]);
            foreach (var x in ordered)
                ConsumeIntent(cards[x.Index], hint);
            return ordered.Select(x => (byte)x.Index).ToList();
        }

        private static double QueueScore(Queue<int> queue, DynamicCard card) =>
            queue.Count > 0 && card.IsCode(queue.Peek()) ? 100 : queue.Contains(card.ID) ? 60 : 0;

        private void ConsumeIntent(DynamicCard card, DHint hint)
        {
            Queue<int>? queue = hint switch
            {
                DHint.SPSUMMON => _intent.Summons,
                DHint.TOFIELD when IsPiece(card.ID) => _intent.Places,
                DHint.ATOHAND => _intent.Searches,
                DHint.TOGRAVE when At(card, CardLocation.Deck) => _intent.Sends,
                DHint.TOGRAVE => _intent.CostSends,
                DHint.SMATERIAL => _intent.Materials,
                _ => null
            };
            if (queue == null || queue.Count == 0)
                return;
            if (queue.Peek() == card.ID)
            {
                queue.Dequeue();
                return;
            }
            // Out of order: drop that id from the queue.
            var rest = queue.ToList();
            if (rest.Remove(card.ID))
            {
                queue.Clear();
                foreach (int id in rest) queue.Enqueue(id);
            }
        }

        #region Card values for selections

        private double BodyValue(int id, Sim sim, BotStateHeader header)
        {
            bool tuner = sim.Mons.Any(m => m.Id == Enlisted);
            bool myTurn = IsMyTurn(header);
            return id switch
            {
                Enlisted => tuner ? 2 : 6,
                Shatranga => myTurn ? 7 : 5,
                Castellan => 5.5,
                Bastion => 5,
                Destrier => 4.5,
                Seneschal => 3,
                Hyperion => 3,
                _ => 1
            };
        }

        private double PlaceValue(int id, Sim sim)
        {
            int rank = AngelechyPlanner.PlaceChoices(sim, requireNewName: false).ToList().IndexOf(id);
            return rank < 0 ? 0 : 10 - rank;
        }

        private double FieldValue(DynamicCard card, Sim sim)
        {
            if (card.IsCode(Problem))
                return sim.Used.Contains("P_IGN") ? 1 : 3 + (sim.Hand.Any(IsSpellTrap) ? 1 : 0);
            if (card.IsCode(EndgameProblem))
                return 2 + sim.Placed.Count * 0.6;
            return 0;
        }

        /// <summary>How much we want this card added to the hand now: planner-based for our Angelechy cards.</summary>
        private double NeedScore(int id, View view, BotStateHeader header)
        {
            var sim = BuildSim(view);
            if (IsAngelechy(id) || id is FoolishBurialGoods or Terraforming)
            {
                sim.Hand.Add(id);
                sim.Deck[id] = Math.Max(0, sim.Deck.GetValueOrDefault(id) - 1);
                var ctx = BuildContext(view, header, opponentTurn: IsOpponentTurn(header));
                ctx.NodeBudget = 6000;
                var plan = AngelechyPlanner.Plan(sim, ctx);
                return plan.BestScore / 10.0;
            }
            return id switch
            {
                AshBlossom => 2.4,
                EffectVeiler => 2.2,
                GhostOgre => 2.1,
                GhostMourner => 1.9,
                DrollAndLockBird => 1.8,
                DominusPurge or DominusImpulse => 1.5,
                _ => 0.5
            };
        }

        private double DeckSendValue(int id, Sim sim) => id switch
        {
            Verdict => sim.Used.Contains("VER2") ? 2 : 9,
            Disturbance => sim.Used.Contains("DIST2") ? 2 : 7,
            BrilliantMove => sim.Used.Contains("BM2") ? 2 : 6,
            StrategyScore => 5,
            Opposition => 3,
            _ => 1
        };

        /// <summary>Lower = more expendable when an effect sends from hand / field to the GY.</summary>
        private double KeepValue(DynamicCard card, View view, Sim sim)
        {
            bool onField = OnSpellZone(card) || At(card, CardLocation.MonsterZone);
            if (card.IsCode(Problem))
                return onField ? (_used.Contains("P_IGN") ? 0.2 : 4) : (view.FieldSpell.IsCode(Problem) ? 0.8 : 3);
            if (card.IsCode(EndgameProblem))
                return onField ? 6 : 1.5;
            if (At(card, CardLocation.MonsterZone))
                return card.IsDisabled() ? 0.4 : IsPiece(card.ID) ? (card.IsCode(Enlisted) ? 1.2 : 2) : 5;
            if (OnSpellZone(card) && IsPiece(card.ID))
                return 4;
            if (card.IsCode(Opposition))
                return _used.Contains("OPP") ? 0.5 : 3;
            if (card.IsCode(StrategyScore))
                return _used.Contains("SS1") ? 0.5 : 2.5;
            return 2;
        }

        private static double ReturnPreference(int id) => id switch
        {
            Bastion => 3,
            Castellan => 2.5,
            Shatranga => 2,
            Destrier => 1.5,
            _ => 0.5
        };

        private static double RecycleValue(int id) => id switch
        {
            Problem => 5,
            Opposition => 0,
            StrategyScore => 4,
            OpeningToE4 => 4,
            Verdict => 3.5,
            Disturbance => 3,
            BrilliantMove => 2.5,
            EndgameProblem => 2,
            _ => IsAngelechy(id) ? 1 : 0
        };

        /// <summary>Extra Deck value: which monsters Pot of Prosperity may banish face-down.</summary>
        private double ExtraKeepValue(int id, View view)
        {
            int copies = view.MyExtra.Count(x => x == id);
            return id switch
            {
                Enlisted => copies >= 2 ? 10 : 9,
                Bastion => copies >= 2 ? 6 : 9,
                Shatranga => copies >= 2 ? 5 : 8.5,
                Castellan => 8,
                Seneschal => 7.5,
                Destrier => copies >= 2 ? 4 : 7,
                Hyperion => 5,
                BlackWingedAssaultDragon => 5,
                ChaosAngel => 4.5,
                Kusanagi => _wentFirst == false ? 4.6 : 3,
                Legatia => 1.5, // Pot of Prosperity already forbids its draw this turn
                _ => 2
            };
        }

        private double TargetValue(DynamicCard card, View view)
        {
            var shown = Mask(card);
            if (AngelechyInteraction.Unaffected(shown) || _intent.Kind == StepKind.MonsterEffect && _banishes.Avoid(shown))
                return -100;
            // Sky Striker: the Seneschal we gave them is a floodgate in their Main Monster Zone.
            if (shown.IsCode(Seneschal))
                return _matchup == Matchup.SkyStriker ? -5 : 1.5;
            double value = RemovalValue(card, view) + Planning.DefensiveSimulator.RemovalGain(shown, view.OppMonsters, view.MyMonsters, view.MyLp);
            if (card.HasStatus(Status.Chaining) || _newOppCards.Any(c => c.ID == card.ID && c.CurrentCoordinates.Sequence == card.CurrentCoordinates.Sequence && c.CurrentCoordinates.Location == card.CurrentCoordinates.Location))
                value += 2; // the card that is activating / was just summoned
            if (card.IsDisabled())
                value -= 4;
            return value;
        }

        private double MaterialValue(DynamicCard card)
        {
            if (card.IsDisabled())
                return 5; // Seneschal's negated gifts go back to the Extra Deck when used
            return card.ID switch
            {
                Enlisted => 4,
                Bastion => 3,
                Destrier => 2.5,
                Castellan => 2,
                Shatranga => 1.5,
                _ => 0
            };
        }

        #endregion

        public override async Task<IList<byte>?> OnSelectSumAsync(DecisionContext<SelectSumData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            int sum = state.Sum;

            List<byte>? best = null;
            double bestScore = double.MinValue;
            int minSize = Math.Max(1, state.Minimum);
            int maxSize = Math.Max(minSize, Math.Min(cards.Length, state.Maximum > 0 ? state.Maximum : cards.Length));
            for (int size = minSize; size <= maxSize; size++)
            {
                foreach (var combo in Enumerable.Range(0, cards.Length).GetCombinations(size))
                {
                    var list = combo.ToList();
                    int s1 = list.Sum(i => cards[i].OpParam1);
                    int s2 = list.Sum(i => cards[i].OpParam2 != 0 ? cards[i].OpParam2 : cards[i].OpParam1);
                    bool ok = s1 == sum || s2 == sum || !state.MustBeExactValue && (s1 >= sum || s2 >= sum);
                    if (!ok)
                        continue;
                    double score = list.Sum(i => QueueScore(_intent.Materials, cards[i]) / 10.0 + MaterialValue(cards[i])) - size * 0.5;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = list.Select(i => (byte)i).ToList();
                    }
                }
            }

            if (best != null)
            {
                Log(header, "SELECT", $"Materials (sum {sum}): {string.Join(", ", best.Select(i => Describe(cards[i])))}");
                return best;
            }
            return await base.OnSelectSumAsync(context, ct);
        }

        public override async Task<bool> OnSelectYesNoAsync(DecisionContext<SelectYesNoData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            EnsurePlayerIndex(header);
            var view = await BeginDecisionAsync(context, ct);
            int description = context.StateData.Description;
            int cardId = description >> 4;

            switch (description)
            {
                case var d when d == Key(Seneschal, 3):
                    bool room = view.FreeMonsterZones > 0 && view.MyExtra.Any(IsFairySynchro);
                    Log(header, "CHOICE", room ? "Seneschal: yes, Special Summon a (negated) Fairy Synchro as Synchro material." : "Seneschal: no room / no Fairy Synchro.");
                    return room;
                case var d when d == Key(Problem, 2) || d == Key(StrategyScore, 2) || d == Key(BrilliantMove, 2):
                    return view.FreeMonsterZones > 0;
                case var d when d == Key(Verdict, 2):
                    return view.FreeSpellZones > 0;
                case var d when d == Key(Legatia, 2):
                    return view.OppMonsters.Any(card => card.IsFaceup());
            }

            if (IsAngelechy(cardId) || cardId is ChaosAngel or Legatia or Hyperion or PotOfProsperity or CrystronPhoenix or DoomedDragon or Checkker or PlanetPathfinder or TraptantalizingTune)
                return true;

            return await base.OnSelectYesNoAsync(context, ct);
        }

        public override async Task<int> OnSelectOptionAsync(DecisionContext<SelectOptionData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var options = context.StateData.Options ?? Array.Empty<int>();

            int banish3 = Array.IndexOf(options, Key(PotOfProsperity, 0));
            if (banish3 >= 0)
            {
                Log(header, "CHOICE", "Pot of Prosperity: banish 3 (the Extra Deck is the engine).");
                return banish3;
            }

            Log(header, "CHOICE", $"Option prompt: {string.Join(", ", options)} -> first.");
            return await base.OnSelectOptionAsync(context, ct);
        }

        public override async Task<CardPosition> OnSelectPositionAsync(DecisionContext<SelectPositionData> context, CancellationToken ct = default)
        {
            var positions = context.StateData.Positions ?? Array.Empty<byte>();
            int id = context.StateData.CardID;
            int atk = AngelechyCardId.Attack(id);
            int def = id switch { Enlisted => 1500, Castellan => 2500, Bastion => 2500, Destrier => 2000, ChaosAngel => 2800, Legatia => 2000, Hyperion => 2600, Kusanagi => 1000, BlackWingedAssaultDragon => 2800, CrystronPhoenix => 2000, DoomedDragon => 2500, PlanetPathfinder => 1000, _ => 0 };
            bool attackThisTurn = _botPlayer >= 0 && context.Header.CurrentPlayer == _botPlayer && context.Header.CurrentTurn > 1 && (DuelPhase)context.Header.CurrentPhase == DuelPhase.Main1;
            CardPosition wanted = attackThisTurn || atk >= def ? CardPosition.FaceUpAttack : CardPosition.FaceUpDefence;
            var view = await BuildViewAsync();
            if (wanted == CardPosition.FaceUpAttack && positions.Contains((byte)CardPosition.FaceUpDefence) &&
                Planning.DefensiveSimulator.PreferDefense(view.OppMonsters, view.MyMonsters, view.MyLp, atk, def))
                return CardPosition.FaceUpDefence;
            if (positions.Contains((byte)wanted))
                return wanted;
            return await base.OnSelectPositionAsync(context, ct);
        }

        #region Zones

        public override async Task<int> OnSelectPlaceAsync(DecisionContext<SelectPlaceData> context, CancellationToken ct = default)
        {
            var data = context.StateData;
            return await SelectZoneAsync(context.Header, data.CardID, data.Player, (byte)data.Location, data.Filter, "SelectPlace")
                ?? await base.OnSelectPlaceAsync(context, ct);
        }

        public override async Task<int> OnSelectDisfieldAsync(DecisionContext<SelectDisfieldData> context, CancellationToken ct = default)
        {
            var data = context.StateData;
            return await SelectZoneAsync(context.Header, data.CardID, data.Player, (byte)data.Location, data.Filter, "SelectDisfield")
                ?? await base.OnSelectDisfieldAsync(context, ct);
        }

        /// <summary>
        /// Column play: Enlisted / Castellan banish adjacent columns and Bastion its own column, so our monsters go
        /// next to their monsters, Seneschal goes to their centre zone (adjacent to both Extra Monster Zone
        /// columns) and, with Endgame Problem 2+, their summons go where our banishers reach — or, against Sky
        /// Striker, into a Main Monster Zone so their Sky Striker Spells stay off.
        /// </summary>
        private async Task<int?> SelectZoneAsync(BotStateHeader header, int cardId, byte player, byte location, int filter, string state)
        {
            var available = Enumerable.Range(0, 7).Where(seq => (filter & (1 << seq)) != 0).ToList();
            if (available.Count == 0)
                return null;

            var view = await BuildViewAsync();
            bool ownZone = _botPlayer < 0 || player == _botPlayer;
            bool monsterZone = (location & (byte)CardLocation.MonsterZone) != 0;

            Func<int, double> score = seq => -seq * 0.01;
            string why = "first free zone";

            if (monsterZone && ownZone)
            {
                var oppColumns = view.OppMonsters.Where(card => card.ID >= 0).Select(card => (Column: Column(false, card.CurrentCoordinates.Sequence), Value: card.IsCode(Seneschal) && _matchup != Matchup.SkyStriker ? 6.0 : _matchup == Matchup.SkyStriker && card.IsCode(Seneschal) ? -1 : ThreatOf(card, view))).ToList();
                if (cardId is Enlisted or Castellan && oppColumns.Count > 0)
                {
                    score = seq => oppColumns.Where(c => Math.Abs(c.Column - Column(true, seq)) == 1).Select(c => c.Value).DefaultIfEmpty(0).Max() - Math.Abs(2 - Column(true, seq)) * 0.1;
                    why = $"{Name(cardId)} next to their monster's column";
                }
                else if (cardId == Bastion && oppColumns.Count > 0)
                {
                    score = seq => oppColumns.Where(c => c.Column == Column(true, seq)).Select(c => c.Value).DefaultIfEmpty(0).Max();
                    why = "Bastion in their monster's column";
                }
                else
                {
                    // Keep the centre columns free for Enlisted later; bodies go to the sides.
                    score = seq => seq < 5 ? Math.Abs(2 - seq) * 0.2 : -1;
                    why = "side zone, centre kept for Enlisted";
                }
            }
            else if (monsterZone && !ownZone)
            {
                if (cardId == Seneschal || IsPiece(cardId))
                {
                    var ourBanishers = view.MyMonsters.Where(card => card.IsFaceup() && card.IsCode(Enlisted) && !card.IsDisabled()).Select(card => Column(true, card.CurrentCoordinates.Sequence)).ToList();
                    score = seq => (seq < 5 ? 1 : -5) + (ourBanishers.Any(c => Math.Abs(c - Column(false, seq)) == 1) ? 3 : 0) + (Column(false, seq) == 2 ? 1 : 0);
                    why = $"{Name(cardId)} to their centre / next to our Enlisted";
                }
                else
                {
                    // Endgame Problem 2+: we choose where their monster lands.
                    var banishers = view.MyMonsters.Where(card => card.IsFaceup() && !card.IsDisabled() && card.IsCode(Enlisted, Castellan)).Select(card => Column(true, card.CurrentCoordinates.Sequence)).ToList();
                    var bastions = view.MyMonsters.Where(card => card.IsFaceup() && !card.IsDisabled() && card.IsCode(Bastion)).Select(card => Column(true, card.CurrentCoordinates.Sequence)).ToList();
                    score = seq =>
                    {
                        int col = Column(false, seq);
                        double s = 0;
                        if (banishers.Any(c => Math.Abs(c - col) == 1)) s += 3;
                        if (bastions.Contains(col)) s += 2;
                        if (_matchup == Matchup.SkyStriker && seq < 5) s += 4; // Main Monster Zone occupied: Sky Striker Spells off
                        if (seq is 0 or 4) s += 0.3; // edge zones point fewer link arrows inward
                        return s;
                    };
                    why = _matchup == Matchup.SkyStriker ? "Endgame Problem: their monster into a Main Monster Zone (turns off Sky Striker Spells)" : "Endgame Problem: their monster where our banishers reach";
                }
            }

            int best = available.OrderByDescending(seq => score(seq)).First();
            Log(header, "ZONE", $"{state} card {Name(cardId)} player {player} (we are {_botPlayer}) loc 0x{location:X2} filter 0x{filter:X} -> seq {best}: {why}.");
            return BotActionUtilities.BuildZoneResponse(player, location, (byte)best);
        }

        /// <summary>Column 0-4 seen from our side of the table.</summary>
        private static int Column(bool mine, int seq)
        {
            int ownColumn = seq switch { 5 => 1, 6 => 3, _ => seq };
            return mine ? ownColumn : 4 - ownColumn;
        }

        #endregion
    }
}
