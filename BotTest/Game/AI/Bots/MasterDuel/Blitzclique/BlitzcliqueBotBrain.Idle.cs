using BotTest.Game.AI.Planning;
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
        internal sealed record IdleCandidate(double Score, string Label, string Reason, Func<IdleCmdResponse> Execute);

        private string? _followUp;
        private readonly Planning.PositionPlanner _positions = new();
        private IdleCmdResponse? PositionAction(IdleCmdData state, View view, BotStateHeader header, bool finishing) =>
            _positions.Choose(header, state, view.MyMonsters, view.OppMonsters, view.MyLp, view.OppLp,
                (a, target) => TradeScore(a, target, view), (card, board) =>
                !_handOnly && BlitzcliqueExtraRoutes.Search(board.Where(x => x.IsFaceup()).Select(x => BlitzcliqueExtraRoutes.Body.From(x)),
                    view.Extra, id => PlannedValue(id, view, view.OppMonsters.Count > 0, view.OppField.Any(), view.Hand.Count > 0,
                        view.OppMonsters.Any(m => m.IsFaceup() && m.IsAttack() && m.IsSpecialSummoned)),
                    required: new[] { card.ID }, budget: 64).Values.Any(route => route.Score >= 65),
                reason => Log(header, "POSITION", reason), finishing);

        public override async Task<IdleCmdResponse> OnIdleCmdAsync(DecisionContext<IdleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            // IdleCmd is only sent on our own turn: this is where we learn (or confirm) our player index.
            if (_botPlayer != header.CurrentPlayer)
            {
                _botPlayer = header.CurrentPlayer;
                _lastOppPublic = new HashSet<int>();
            }

            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            _clearForLethal = false;
            _finishBodies = 0;
            if (ObserveRecovery(header.CurrentTurn, view))
                Log(header, "RECOVERY", $"Stalled turns {_tracker.StalledTurns}, board lost {_tracker.Rebuilding}. Reassessing development.");
            int lethalDamage = Planning.BattleDamage.MainPhaseLethal(header, state, view.MyMonsters,
                view.OppMonsters, view.OppLp, (a, t) => TradeScore(a, t, view));
            if (lethalDamage > 0)
            {
                LogExtra(state, view, header, Array.Empty<IdleCandidate>(), "visible lethal", lethalDamage);
                Log(header, "LETHAL", $"Main Phase: {lethalDamage} visible damage vs {view.OppLp} LP, go to battle.");
                return MainAction.ToBattlePhase;
            }
            if (!_idleSeen)
            {
                // First IdleCmd of the duel: turn 1 means we went first, whatever was guessed before.
                _idleSeen = true;
                _wentFirst = header.CurrentTurn <= 1;
            }

            if (_idleActions < MaxIdleActionsPerTurn && PositionAction(state, view, header, false) is { } setup)
                return setup;
            if (++_idleActions > MaxIdleActionsPerTurn)
            {
                Log(header, "SAFETY", "Idle action cap reached, leaving the Main Phase.");
                return LeaveMainPhase(state, view, header);
            }

            if (_idleActions == 1)
            {
                if (view.BanishInstead) Log(header, "SHIFTER", $"Plan without new graveyard resources through turn {_shifterUntil}.");
                Log(header, "TURN", $"Own turn {(_wentFirst == true ? "(went first)" : "(went second)")} | LP {view.MyLp} vs {view.OppLp} | hand: {string.Join("; ", view.Hand.Select(Name))} | " +
                    $"opp field: {view.OppField.Count()} card(s), opp hand {view.OppHandCount} | matchup {_matchup} | likely interruptions: {_opponentModel.Explain()}");
            }

            if (GenesysRoutes && _idleActions == 1)
            {
                var outlook = Combo(view).NextTurn();
                Log(header, "OUTLOOK", $"Opening estimate: {outlook.Answers} answers, {outlook.Starters} starters, {outlook.Recoveries} grave options, {outlook.Counterattack} potential ATK after one response.");
            }
            var (candidates, forecasts, ranked) = RankActions(state, view, header);
            if (candidates.Count == 0) LogExtra(state, view, header, candidates, "leave phase", 0);
            if (candidates.Count > 0)
            {
                var top = ranked[0];
                LogExtra(state, view, header, candidates, top.Adjusted > 0 ? candidates[top.Index].Label : "leave phase", top.Adjusted);
                if (top.Adjusted <= 0) return LeaveMainPhase(state, view, header);
                var chosen = candidates[top.Index];
                if (header.CurrentTurn > 1 && chosen.Label.StartsWith("Normal Summon ") && !chosen.Reason.StartsWith("prepare Extra:") && !chosen.Reason.StartsWith("prepare Kamra"))
                {
                    var normal = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => (chosen.Label == $"Normal Summon {Name(c)}" || c.IsCode(VortexTrooper) && chosen.Label == "Normal Summon Vortex Trooper"));
                    var safe = Planning.DefensiveSimulator.SaferSet(state.MonsterSetableCards, normal, view.OppMonsters, view.MyMonsters, view.MyLp);
                    if (safe.ID > 0)
                    {
                        _normalSummonUsed = true;
                        Log(header, "DEFENSE", $"Set {Name(safe.ID)} instead of exposing lethal damage in attack position.");
                        return safe.SetMonster();
                    }
                }

                if (GenesysRoutes)
                {
                    if (_followUp != null)
                        Log(header, "PLAN", chosen.Label == _followUp ? $"Continue {_followUp}" :
                            $"Replanned {_followUp} -> {chosen.Label} after checking current options");
                    _followUp = forecasts[top.Index].Line.Split(" → ").Skip(1).FirstOrDefault();
                }
                if (forecasts[top.Index].Line.Contains("→"))
                    Log(header, "COMBO", forecasts[top.Index].Line);
                if (ranked.Any(choice => choice.Changed))
                    Log(header, "ROBUST", $"{_opponentModel.Explain()}. " + string.Join(" | ", ranked.Take(4).Select(choice =>
                        $"{choice.Option.Label} {choice.Option.Score:0} -> {choice.Adjusted:0.0}" + (choice.Notes.Count > 0 ? $" ({string.Join("; ", choice.Notes)})" : ""))));

                string alternatives = string.Join("; ", ranked.Skip(1).Take(2).Select(choice => $"{choice.Option.Label} ({choice.Adjusted:0})"));
                // Same play with the same hand: the previous attempt did not resolve and Omega asked again (seen live:
                // the opponent responded to a Set, and the log showed the Set twice).
                bool askedAgain = chosen.Label == _lastPlay && view.Hand.Count == _lastPlayHandCount;
                Log(header, "PLAY", $"{chosen.Label} (score {top.Adjusted:0}): {chosen.Reason}" + (alternatives.Length > 0 ? $" | next options: {alternatives}" : "") +
                    (askedAgain ? " | asked again: the previous attempt did not resolve (the opponent may have responded first)" : ""));
                if (!askedAgain) _opponentModel.NotePlay(header.CurrentTurn, top.Option.Tags);
                _lastPlay = chosen.Label;
                _lastPlayHandCount = view.Hand.Count;
                if ((top.Option.Tags & StepTags.DeckSearch) != 0)
                    _tracker.ExpectSearch(chosen.Label, view.Hand.Select(card => card.ID).ToList());
                return chosen.Execute();
            }

            return LeaveMainPhase(state, view, header);
        }

        internal (List<IdleCandidate> Actions, List<(double Bonus, string Line)> Forecasts, IReadOnlyList<ScoredChoice> Ranking)
            RankActions(IdleCmdData state, View view, BotStateHeader header)
        {
            int finish = MainFinish(view, state, header);
            if (finish > 0 && !_normalSummonUsed && view.OppMonsters.Count == 0 &&
                (state.SummonableCards ?? Array.Empty<DynamicCard>()).Any(c => DirectFinish(view, c))) finish = 0;
            if (finish > 0 && TryActivableFrom(state, WhiskerBlitzclique, CardLocation.Hand, 0, out var finisher))
            {
                var line = new IdleCandidate(200, "Whisker (hand)", $"lethal with {finish} summon(s) before battle", () =>
                {
                    _clearForLethal = true;
                    _finishBodies = finish;
                    return Activate(finisher, WhiskerBlitzclique, 0, Pending.WhiskerSummon);
                });
                return (new() { line }, new() { (0, line.Reason) },
                    RobustScoring.Rank(new[] { new ScoredOption(line.Label, 200, StepTags.SpecialSummon, 0, true) },
                        new Dictionary<InterruptionKind, double>()));
            }
            var candidates = BuildIdleCandidates(state, view, header).Where(candidate => candidate.Score > 0)
                .GroupBy(c => c.Label).Select(g => g.MaxBy(c => c.Score)!).ToList();
            if (candidates.Count == 0) return (candidates, new(), Array.Empty<ScoredChoice>());
            var combo = Combo(view);
            var plan = candidates.Any(c => c.Label is "Activate Coulomb" or "Coulomb effect") &&
                !Used(HideoutCoulomb, 1) && !UnsafeToken(view)
                ? SearchRoute(view, BlitzMonsters.Where(id => RemainingInDeck(view, id) > 0), true) : default;
            combo.PreferredSearch = plan.Id;
            if (plan.Id > 0) Log(header, "EXTRA PLAN", "Coulomb → " + plan.Line);
            bool openingDraw = candidates.Any(c => c.Label is "Pot of Extravagance" or "Link Apple");
            var forecasts = candidates.Select(candidate => combo.Forecast(candidate.Label)).ToList();
            bool extraReady = plan.Id > 0 || GenesysRoutes && candidates.Any(c => c.Score >= 78 &&
                (c.Label.StartsWith("Extra: ") || c.Reason.Contains("Extra: ")));
            // The same last Thunder cannot be both the normal summon and Steppleader's body.
            // Compare only actions offered now. Never replay an index from a forecast.
            var lastThunder = view.Hand.Where(IsThunder).ToArray();
            bool conserveNormal = GenesysRoutes && !_normalSummonUsed && lastThunder.Length == 1 &&
                candidates.Any(c => c.Label == "Steppleader effect" && c.Score >= 45) &&
                candidates.Any(c => c.Label == $"Normal Summon {Name(lastThunder[0])}" && c.Score < 100 &&
                    !c.Reason.StartsWith("prepare Extra:")) &&
                !DirectFinish(view, lastThunder[0]) && !LiveKarmael(view.OppMonsters, view.OppGrave.Count, _karmaelSpent);
            bool established = GenesysRoutes && header.CurrentTurn >= 2 &&
                (DuelPhase)header.CurrentPhase == DuelPhase.Main1 && view.OppMonsters.Any(c => c.IsFaceup()) &&
                view.OppSpells.Any(c => c.IsFacedown()) && view.MyMonsters.Count == 0 &&
                candidates.Any(c => c.Label.StartsWith("Normal Summon ") || c.Label is "Activate Coulomb" or "Activate Steppleader" or "Prison search");
            var options = candidates.Select((candidate, i) =>
            {
                var (tags, loss, locked) = ActionProfile(candidate.Label);
                bool closesExtra = candidate.Label is "Surge (hand)" or "Grain (hand)" or "Whisker (hand)" or "Overvolt";
                double score = candidate.Score + (openingDraw ? 0 : forecasts[i].Bonus) + KarmaelAdjustment(candidate.Label, view);
                if (plan.Id > 0 && candidate.Label is "Activate Coulomb" or "Coulomb effect")
                    score = Math.Max(score, plan.Score + 10);
                if (established && candidate.Label == "Mystical Space Typhoon")
                    score = Math.Max(score, 107); // force a set response before exposing the first body
                if (conserveNormal && candidate.Label == "Steppleader effect")
                    score = Math.Max(score, 98);
                if (GenesysRoutes && candidate.Label == _followUp && !openingDraw && score >= 40 &&
                    !(extraReady && closesExtra)) score += 9;
                if (extraReady && closesExtra) score -= 22;
                return new ScoredOption(candidate.Label, score, tags, loss, locked);
            }).ToList();
            var chances = _variant.RobustPlanning && _opponentModel.ChanceAny() >= 0.05
                ? _opponentModel.Chances()
                : new Dictionary<InterruptionKind, double>();
            if (GenesysRoutes)
            {
                bool live = LiveKarmael(view.OppMonsters, view.OppGrave.Count, _karmaelSpent);
                var probe = Probe(options, chances, _opponentModel.HoldChance, live,
                    view.OppGrave.Select(c => ReturnRisk(c.ID, view.OppGrave.Count)).DefaultIfEmpty(0).Min());
                if (probe.Index >= 0)
                {
                    var play = options[probe.Index];
                    options[probe.Index] = play with { Score = play.Score + probe.Bonus };
                    candidates[probe.Index] = candidates[probe.Index] with
                        { Reason = candidates[probe.Index].Reason + $"; draw out {probe.Answer} before {probe.Follow}" };
                }
            }
            var ranked = RobustScoring.Rank(options, chances);
            return (candidates, forecasts, ranked);
        }

        // A probe must have independent value if the opponent holds, and leave the payoff
        // available if interrupted. Do not trade a search for a likely turn-wide search lock.
        internal static (int Index, double Bonus, string Answer, string Follow) Probe(
            IReadOnlyList<ScoredOption> options, IReadOnlyDictionary<InterruptionKind, double> chances,
            double hold, bool karmael, double returnRisk)
        {
            (int Index, double Bonus, string Answer, string Follow) best = (-1, 0, "", "");
            if (karmael && (returnRisk >= 10 || options.Any(c => c.Label is "Chalice on Karmael" or
                "Breakaway (bounce + destroy)" or "Thunder King tribute"))) return best;
            for (int i = 0; i < options.Count; i++)
            {
                var probe = options[i];
                if (probe.TimingLocked || probe.Score < 20 || probe.LossIfStopped <= 0) continue;
                foreach (var payoff in options.Where(c => c.Score > probe.Score && !c.TimingLocked))
                {
                    if (karmael)
                    {
                        if (probe.Label is not ("Prison search" or "Foolish Burial") ||
                            payoff.Label is not ("Kamra (hand)" or "Surge (hand)" or "Whisker (hand)" or "Grain (hand)")) continue;
                        double bonus = Math.Min(30, 34 - returnRisk * 2);
                        if (bonus > best.Bonus) best = (i, bonus, "Karmael", payoff.Label);
                        continue;
                    }
                    if (payoff.LossIfStopped <= probe.LossIfStopped || payoff.Score - probe.Score > 14 ||
                        chances.GetValueOrDefault(InterruptionKind.SearchLock) >= 0.25 && probe.Tags.HasFlag(StepTags.DeckSearch)) continue;
                    foreach (var (kind, chance) in chances)
                    {
                        if (kind is InterruptionKind.SearchLock or InterruptionKind.SummonDraw or InterruptionKind.SummonCount ||
                            !StepTagRules.Hits(kind, probe.Tags) || !StepTagRules.Hits(kind, payoff.Tags)) continue;
                        double bonus = (payoff.LossIfStopped - probe.LossIfStopped) * chance * (1 - hold);
                        if (bonus > best.Bonus) best = (i, bonus, kind.ToString(), payoff.Label);
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// What each Main Phase action does in deck-independent terms and how much the turn loses if it is stopped
        /// (score units). Draws are Ash-able but not Droll-able; hand effects of the Blitzclique monsters are not
        /// hit by the modeled interruptions (their on-destroy searches are triggers, outside this choice).
        /// </summary>
        internal static (StepTags Tags, double Loss, bool TimingLocked) ActionProfile(string label)
        {
            const StepTags E = StepTags.Engine;
            return label switch
            {
                "Pot of Extravagance" => (StepTags.Draw | StepTags.SpellTrapActivation | E, 20, true),
                "Link Apple" => (StepTags.Draw | E, 6, false),
                "Activate Coulomb" or "Activate Steppleader" => (StepTags.SpellTrapActivation, 0, false),
                "Prison search" => (StepTags.SpellTrapActivation | StepTags.DeckSearch | E, 10, false),
                "Kamra (hand)" => (StepTags.SpecialSummon | E, 8, false),
                "Pair Bear Scare!!" or "Chalice on Karmael" => (StepTags.SpellTrapActivation, 0, false),
                _ when label.StartsWith("Extra: ") => (StepTags.SpecialSummon | StepTags.ExtraSummon, 0, false),
                "Coulomb effect" => (StepTags.DeckSearch | StepTags.FieldEffect | E, 14, false),
                "Steppleader effect" => (StepTags.FieldEffect | StepTags.SpecialSummon | E, 8, false),
                "Normal Summon Vortex Trooper" => (StepTags.NormalSummon | StepTags.Draw | E, 8, false),
                "Foolish Burial" => (StepTags.DeckSend | StepTags.SpellTrapActivation | E, 6, false),
                "Alternator search" => (StepTags.DeckSearch | StepTags.FieldEffect | E, 10, false),
                "Alternator (GY)" => (StepTags.DeckSearch | StepTags.GyEffect | E, 10, false),
                "Return Stroke (GY)" => (StepTags.GyEffect | E, 12, false),
                "Performapal Popperup" => (StepTags.Draw | StepTags.SpellTrapActivation | E, 5, false),
                "Overvolt" or "Mystical Space Typhoon" or "Breakaway (bounce + destroy)" or "Breakaway (place trap)" => (StepTags.SpellTrapActivation, 0, false),
                "Surge (hand)" or "Grain (hand)" or "Whisker (hand)" or "Lava Golem" => (StepTags.SpecialSummon, 0, false),
                _ when label.StartsWith("Normal Summon ") => (StepTags.NormalSummon, 0, false),
                _ => (StepTags.None, 0, false)
            };
        }

        internal static (int Added, bool Lethal, bool Material) TokenRisk(View v, bool trapTuner)
        {
            var hits = Planning.DefensiveSimulator.NextHits(v.OppMonsters).ToArray();
            var blocks = v.MyMonsters.Select(Planning.DefensiveSimulator.Ally).ToArray();
            int before = Planning.DefensiveSimulator.Incoming(hits, blocks);
            int power = 2000 - v.ThundersOnField * 300 * v.MySpells.Count(c => c.IsCode(Alternator) && c.IsFaceup() && !c.IsDisabled());
            int after = Planning.DefensiveSimulator.Incoming(hits.Append(new Planning.DefensiveSimulator.Threat(power)), blocks);
            bool tuner = v.OppMonsters.Any(c => c.IsFaceup() && c.HasType(CardType.Tuner));
            return (Math.Max(0, after - before), v.MyLp > 0 && after >= v.MyLp && after > before, tuner || trapTuner);
        }

        internal bool UnsafeToken(View v)
        {
            bool clear = v.FreeMonsterZones > 0 && !LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent) &&
                (EmiTriggerAvailable && RemainingInDeck(v, EmiBlitzclique) > 0 ||
                 !Used(SurgeBlitzclique, 0) && (v.InHand(SurgeBlitzclique) || RemainingInDeck(v, SurgeBlitzclique) > 0));
            var risk = TokenRisk(v, _matchup == Matchup.Labrynth && OpponentHasASet(v));
            bool exposed = v.MyLp <= 2000 || risk.Lethal || risk.Material;
            return exposed && !clear && !(v.InHand(Breakaway) && !Used(Breakaway, 0) && v.MyMonsters.Any(IsThunder));
        }

        internal bool HoldBoard(View v) =>
            !v.OppField.Any() && v.OppHandCount <= 2 && v.MyMonsters.Count(c => c.IsFaceup() && IsThunder(c)) >= 2 &&
            v.MyMonsters.Any(c => c.IsCode(WhiskerBlitzclique) && c.IsFaceup() && !c.IsDisabled()) &&
            !Used(WhiskerBlitzclique, 1) && v.MySpells.Any(c => c.IsCode(ReturnStroke, InfiniteImpermanence, Alternator));

        private static int DirectDamage(View v) => v.MyMonsters.Where(c => c.IsAttack() && c.IsFaceup() && !c.Attacked &&
            !c.HasStatus(Status.Forbidden | Status.AttackCanceled | Status.DestroyConfirmed | Status.LeaveConfirmed))
            .Sum(c => Math.Max(0, c.Attack));

        private static int HandAttack(View v, DynamicCard card) => card.Attack +
            (IsThunder(card) && v.MySpells.Any(c => c.IsCode(HideoutCoulomb) && c.IsFaceup() && !c.IsDisabled()) ? 500 : 0);

        private static bool DirectFinish(View v, DynamicCard c) => c.Level is > 0 and <= 4 && c.Attack > 0 &&
            c.IsCode(BlitzMonsters) && v.OppLp > 0 && DirectDamage(v) + HandAttack(v, c) >= v.OppLp;

        private IEnumerable<IdleCandidate> BuildIdleCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            var phase = (DuelPhase)header.CurrentPhase;
            bool goingSecondTurn = _wentFirst == false && header.CurrentTurn <= 2;
            if (HoldBoard(view) && !OfferedExtra(state).Any(c => c.IsCode(Drastrius, Gymir)))
            {
                // Preserve follow-up. Still activate the field boost and set defensive cards.
                if (!view.OnMyField(HideoutCoulomb) && TryActivableFrom(state, HideoutCoulomb, CardLocation.Hand, -1, out var boost))
                    yield return new(92, "Activate Coulomb", "boost the established board",
                        () => ActivateNoMark(boost, HideoutCoulomb, -1, Pending.None));
                foreach (var set in SetCandidates(state, view, header)) yield return set;
                yield break;
            }
            foreach (var option in HybridActions(state, view, header)) yield return option;
            // Compare a legal direct attack against holding the last engine piece.
            if (GenesysRoutes && state.CanBattlePhase && phase == DuelPhase.Main1 && !_normalSummonUsed &&
                !view.OppMonsters.Any() && header.CurrentTurn > 1)
            {
                foreach (var c in state.SummonableCards ?? Array.Empty<DynamicCard>())
                {
                    if (c.Level is <= 0 or > 4 || c.Attack <= 0 || !c.IsCode(BlitzMonsters)) continue;
                    int damage = HandAttack(view, c);
                    int ready = DirectDamage(view);
                    bool lethal = DirectFinish(view, c);
                    if (!lethal && (RecoveryPressure == 0 || c.IsCode(CrackleBlitzclique) && RecoveryPressure < 3)) continue;
                    yield return new(lethal ? 185 : 28 + RecoveryPressure * 7 + damage / 500.0,
                        $"Normal Summon {Name(c)}", $"open attack for {damage}, holding leaves {ready}",
                        () => NormalSummon(c));
                }
            }
            int payoffs = DestructionPayoffs(view);
            bool coulombFaceUp = view.OnMyField(HideoutCoulomb);
            double summonPenalty = _summonPunished && _summons.Count - (_normalSummonUsed ? 1 : 0) >= 2 ? 25 : 0;

            // Pot of Extravagance is only legal at the very start of Main Phase 1.
            if (TryActivable(state, PotOfExtravagance, -1, out var pot))
                yield return new IdleCandidate(100, "Pot of Extravagance", "start of Main Phase 1, Extra Deck is mostly unusable under the Blitzclique lock",
                    () => Activate(pot, PotOfExtravagance, -1, Pending.Extravagance));

            // Link Apple in variants that run it.
            if (TryActivableFrom(state, LinkApple, CardLocation.Hand, -1, out var apple))
            {
                double negate = BestNegateTarget(view, out var negTarget);
                yield return new IdleCandidate(95, "Link Apple", "discard + draw 1 (Extra Deck has no Link)" +
                    (negate >= 2 ? $", banished Toxic Boxfish negates {Describe(negTarget)}" : ", no face-up opponent card for the Boxfish negate"),
                    () => ActivateNoMark(apple, LinkApple, -1, Pending.LinkApple));
            }

            // 1c. Lava Golem (Genesys): Tribute 2 of their monsters (a Coulomb token counts). Only legal before our
            //     Normal Summon, so it is weighed ahead of the Normal Summon step; the Golem becomes a Surge target.
            foreach (var golem in LavaGolemCandidates(state, view, header))
                yield return golem;

            // 2. Field Spell first: it boosts every monster summoned from the hand and searches.
            if (!coulombFaceUp && TryActivableFrom(state, HideoutCoulomb, CardLocation.Hand, -1, out var coulombCard))
                yield return new IdleCandidate(92, "Activate Coulomb", "field spell first so later hand summons get +500 and the search is available",
                    () => ActivateNoMark(coulombCard, HideoutCoulomb, -1, Pending.None));

            // 3. Steppleader on the field before any destruction (its "add a Thunder from GY" fires on our destructions).
            if (!view.OnMyField(Steppleader) && TryActivableFrom(state, Steppleader, CardLocation.Hand, -1, out var stepCard))
                yield return new IdleCandidate(86, "Activate Steppleader", "payoff placed before the first destruction",
                    () => ActivateNoMark(stepCard, Steppleader, -1, Pending.None));

            // 4. Normal Summon a Thunder that has no hand effect left, so its on-field trigger is live for the combo.
            if (!_normalSummonUsed)
            {
                var summon = (state.SummonableCards ?? Array.Empty<DynamicCard>())
                    .Where(card => card.HasRace(CardRace.Thunder))
                    .Select(card => new { Card = card, Value = SummonFromHandValue(card, view, header) })
                    .Where(x => x.Value >= 6)
                    .OrderByDescending(x => x.Value)
                    .FirstOrDefault();
                if (summon != null)
                    yield return new IdleCandidate(80 + summon.Value, $"Normal Summon {Name(summon.Card)}", "its hand effect is spent / unusable, its destruction trigger is worth more on the field",
                        () => NormalSummon(summon.Card));
            }

            // 4b. Vortex Trooper (Genesys): Normal Summon to shuffle 2 dead cards for 2, and it is own-field
            //     destruction fodder that draws 1 when our Blitzclique effects destroy it.
            if (!_normalSummonUsed)
            {
                var vortex = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(card => card.IsCode(VortexTrooper));
                if (vortex.ID > 0)
                {
                    int dead = view.Hand.Count(card => !card.IsCode(VortexTrooper) && KeepValue(card, view, header) <= 3);
                    double score = dead >= 2 ? 79 : view.MyMonsters.Count == 0 ? 40 : 30;
                    yield return new IdleCandidate(score, "Normal Summon Vortex Trooper",
                        dead >= 2 ? $"shuffle {dead} low-value card(s) for 2 draws, then it is a destruction target that draws 1" : "a body that draws 1 when our effects destroy it",
                        () => { _pending = Pending.VortexShuffle; return NormalSummon(vortex); });
                }
            }

            // 5. Coulomb: Mech Beast Token to their field + search a Blitzclique monster.
            if (!_searchLocked && !Used(HideoutCoulomb, 1) && !UnsafeToken(view) && TryActivableFrom(state, HideoutCoulomb, CardLocation.SpellZone, 1, out var coulombEffect))
            {
                double score = 76 - 12 * _openerNegations.GetValueOrDefault("Coulomb");
                // Labrynth's Ashtra Traps become a Level 1 Tuner and Synchro at once: our Level 6 token is the other
                // material (seen live: Ashtra's Howl + Mech Beast Token -> Black Rose Moonlight Dragon on our turn).
                bool tokenFeedsSynchro = _matchup == Matchup.Labrynth && OpponentHasASet(view);
                var risk = TokenRisk(view, tokenFeedsSynchro);
                score -= (risk.Material ? 10 : 0) + (risk.Lethal ? 12 : Math.Min(6, risk.Added / 500));
                string reason = _matchup switch
                {
                    Matchup.SkyStriker => "token occupies their Main Monster Zone (turns off Sky Striker Spells) + search",
                    Matchup.Exosister => "token blocks Exosister Martha + search",
                    Matchup.Labrynth when tokenFeedsSynchro => "search a Blitzclique monster (held back: their Set Ashtra Trap can Synchro with the token)",
                    _ => "search a Blitzclique monster and give our hand effects a destruction target"
                };
                yield return new IdleCandidate(score, "Coulomb effect", reason + $", added damage {risk.Added}, lethal risk {risk.Lethal}, Synchro risk {risk.Material}", () =>
                {
                    _currentOpener ??= "Coulomb";
                    return Activate(coulombEffect, HideoutCoulomb, 1, Pending.CoulombSearch);
                });
            }

            // 6. Hand reveals that destroy and Special Summon.
            foreach (var reveal in RevealCandidates(state, view, header, payoffs))
                yield return reveal with { Score = reveal.Score - summonPenalty };

            // 7. Steppleader: Special Summon a Thunder from hand, then destroy itself (a destruction we control).
            if (TryActivableFrom(state, Steppleader, CardLocation.SpellZone, 1, out var stepEffect) && view.FreeMonsterZones > 0)
            {
                double bestBody = view.Hand.Where(IsThunder).Select(card => SummonFromHandValue(card, view, header)).DefaultIfEmpty(0).Max();
                if (bestBody > 0)
                {
                    double score = 50 + payoffs * 6 + bestBody - summonPenalty;
                    yield return new IdleCandidate(score, "Steppleader effect", $"free body + self-destruction triggers {payoffs} payoff(s) and enables Whisker",
                        () => { _stepBody = 0; return Activate(stepEffect, Steppleader, 1, Pending.SteppleaderSummon); });
                }
            }

            // 8. Whisker from hand (quick effect, only offered after a Blitzclique destruction this turn).
            if (TryActivableFrom(state, WhiskerBlitzclique, CardLocation.Hand, 0, out var whisker) && view.FreeMonsterZones > 0)
            {
                var targets = view.OppField.Select(card => DestroyScore(card, view, false)).Where(score => score > 1).OrderByDescending(score => score).ToList();
                int extraBodies = Math.Min(2, view.Hand.Count(card => IsThunder(card) && !card.IsCode(WhiskerBlitzclique) && SummonFromHandValue(card, view, header) >= 5));
                double score;
                string reason;
                if (_wentFirst == true && header.CurrentTurn <= 1)
                {
                    bool canNegateLater = view.ThundersOnField + extraBodies >= 1;
                    score = canNegateLater ? 62 + extraBodies * 3 + targets.Take(1 + extraBodies).Sum() : 20;
                    reason = canNegateLater ? "puts Whisker on the field with another Thunder to bounce for its negate" : "no other Thunder to pay the negate, low value";
                }
                else
                {
                    double removal = targets.Take(1 + extraBodies).Sum();
                    bool push = state.CanBattlePhase && phase == DuelPhase.Main1 && header.CurrentTurn > 1 &&
                        !view.OppMonsters.Any() && DirectDamage(view) < view.OppLp;
                    bool shield = !view.OnMyField(WhiskerBlitzclique) && (view.ThundersOnField + extraBodies > 0 ||
                        Planning.DefensiveSimulator.NextTurn(view.OppMonsters, view.MyMonsters) >= view.MyLp);
                    score = removal > 0 || view.MyMonsters.Count == 0 ? 60 + removal * 4 + extraBodies * 3 :
                        push ? 57 : shield ? 44 : 0;
                    reason = removal > 0 ? $"Summon {1 + extraBodies} Thunder(s) and destroy up to that many opponent cards" :
                        push ? "add direct damage while the destruction window is open" : "establish a blocker or a live negate";
                }

                if (score > 0)
                    yield return new IdleCandidate(score - summonPenalty, "Whisker (hand)", reason, () => Activate(whisker, WhiskerBlitzclique, 0, Pending.WhiskerSummon));
            }

            // 7b. Overvolt (Genesys): destroy a face-up card with a Blitzclique Spell (every on-destroy payoff fires);
            //     it returns from the GY on the next Blitzclique destruction.
            if (TryActivableFrom(state, Overvolt, CardLocation.Hand, -1, out var overvolt))
            {
                double target = BestFaceUpDestroyTarget(view, out var best);
                if (target > 0)
                {
                    double score = 49 + target * 3 + payoffs * 5 - summonPenalty;
                    yield return new IdleCandidate(score, "Overvolt", $"destroy {Describe(best)} (value {target:0.0}), {payoffs} payoff(s) on board", () =>
                    {
                        _currentOpener ??= "Overvolt";
                        return ActivateNoMark(overvolt, Overvolt, -1, Pending.Overvolt);
                    });
                }
            }

            // 7c. Mystical Space Typhoon from hand on our turn: clear a set / face-up Spell/Trap before committing.
            if (TryActivableFrom(state, MysticalSpaceTyphoon, CardLocation.Hand, -1, out var mst))
            {
                double target = view.OppSpells.Select(card => DestroyScore(card, view, true)).DefaultIfEmpty(0).Max();
                if (target >= 4)
                    yield return new IdleCandidate(44 + target * 2, "Mystical Space Typhoon", $"destroy their Spell/Trap (value {target:0.0}) before the combo",
                        () => ActivateNoMark(mst, MysticalSpaceTyphoon, -1, Pending.SpellRemoval));
            }

            // 8b. Foolish Burial: Emi to the GY when something can bring her back to hand this turn (her trigger fires
            //     on any non-draw add), otherwise a Thunder for Steppleader / Return Stroke to recover later.
            if (!view.BanishInstead && TryActivable(state, FoolishBurial, -1, out var foolish))
            {
                bool emiRecoverable = EmiTriggerAvailable && RemainingInDeck(view, EmiBlitzclique) > 0 &&
                    ((view.OnMyField(Steppleader) && !Used(Steppleader, 0)) || (view.InMyGrave(ReturnStroke) && !Used(ReturnStroke, 2)));
                double score = emiRecoverable ? 58 : view.MyGrave.Any(IsThunder) ? 0 : 14;
                if (score > 0)
                    yield return new IdleCandidate(score, "Foolish Burial", emiRecoverable
                        ? "send Emi to the GY: Steppleader / Return Stroke adds her back and her trigger destroys + summons"
                        : "stock a Thunder in the GY for later recovery", () => ActivateNoMark(foolish, FoolishBurial, -1, Pending.FoolishBurial));
            }

            // 8c. Performapal Popperup (Genesys): the discard outlet that replaces Foolish Burial. No Pendulum Zones,
            //     so it costs 1000 LP per card left in hand: Emi to the GY when Steppleader / Return Stroke can add her
            //     back (her trigger), otherwise late in the turn with spent cards and GY-recovering Spells.
            foreach (var popperup in PopperupCandidates(state, view, header))
                yield return popperup;

            // 9. Breakaway on our turn.
            foreach (var breakaway in BreakawayCandidates(state, view, header))
                yield return breakaway;

            // 10. Alternator / Return Stroke value effects.
            foreach (var trap in TrapValueCandidates(state, view, header))
                yield return trap;

            // 11. Sets: interruptions for the opponent's turn. Done after the engine, before leaving the phase.
            foreach (var set in SetCandidates(state, view, header))
                yield return set;

            // Use the remaining Normal Set even behind a single, insufficient blocker.
            if (!_normalSummonUsed && header.CurrentTurn > 1)
            {
                var blocker = BattleDamage.EmergencySet(state.MonsterSetableCards, view.Hand, view.OppMonsters, view.MyMonsters, view.MyLp);
                if (blocker.ID > 0)
                {
                    yield return new IdleCandidate(13, $"Set {Name(blocker)}", "absorb an attack under direct damage pressure", () =>
                    {
                        _normalSummonUsed = true;
                        return blocker.SetMonster();
                    });
                    yield break;
                }
            }

            // 12. Last resort body: no monster on the field at all.
            if (!_normalSummonUsed && view.MyMonsters.Count == 0)
            {
                var body = (state.SummonableCards ?? Array.Empty<DynamicCard>())
                    .Where(card => !card.IsCode(HandTraps) && !(card.IsCode(CrackleBlitzclique) && view.Hand.Count(hand => hand.IsCode(CrackleBlitzclique)) < 2))
                    .OrderByDescending(card => SummonFromHandValue(card, view, header))
                    .ThenByDescending(card => card.Attack)
                    .FirstOrDefault();
                if (body.ID > 0)
                    yield return new IdleCandidate(12, $"Normal Summon {Name(body)}", "no line left and an empty field: keep a body", () => NormalSummon(body));
            }
        }

        private IEnumerable<IdleCandidate> RevealCandidates(IdleCmdData state, View view, BotStateHeader header, int payoffs)
        {
            // Payoff on our turn going second: punish their board; going first: build ours.
            if (TryActivableFrom(state, SurgeBlitzclique, CardLocation.Hand, 0, out var surge))
            {
                double target = BestDestroyTarget(view, monstersOnly: true, spellsOnly: false, targeting: true, out var best);
                if (target > 0)
                {
                    double score = 52 + target * 3 + payoffs * 5 - 12 * _openerNegations.GetValueOrDefault("Surge");
                    yield return new IdleCandidate(score, "Surge (hand)", $"destroy {Describe(best)} (value {target:0.0}) and Special Summon, {payoffs} payoff(s) on board", () =>
                    {
                        _currentOpener ??= "Surge";
                        return Activate(surge, SurgeBlitzclique, 0, Pending.SurgeReveal);
                    });
                }
            }

            if (TryActivableFrom(state, GrainBlitzclique, CardLocation.Hand, 0, out var grain))
            {
                double target = BestDestroyTarget(view, monstersOnly: false, spellsOnly: true, targeting: true, out var best);
                if (target > 0)
                {
                    // Going second, Grain on their set card before the main starter forces / clears a trap first.
                    double probe = _wentFirst == false && best.ID == 0 && !IsMine(best) ? 6 : 0;
                    double score = 50 + target * 3 + payoffs * 5 + probe - 12 * _openerNegations.GetValueOrDefault("Grain");
                    yield return new IdleCandidate(score, "Grain (hand)", $"destroy {Describe(best)} (value {target:0.0}) and Special Summon" + (probe > 0 ? ", probing their set card before committing the starter" : ""), () =>
                    {
                        _currentOpener ??= "Grain";
                        return Activate(grain, GrainBlitzclique, 0, Pending.GrainReveal);
                    });
                }
            }
        }

        internal static bool ExposesLethal(int bodies, bool emiLoop, DynamicCard target, IEnumerable<DynamicCard> opponents, int lp)
        {
            if (bodies != 1 || emiLoop || lp <= 0) return false;
            // Only discount the opponent's actual target. Breakaway can also destroy our own cards.
            var remaining = opponents.Where(card => card.ID != target.ID ||
                card.CurrentCoordinates.Controller != target.CurrentCoordinates.Controller ||
                card.CurrentCoordinates.Location != target.CurrentCoordinates.Location ||
                card.CurrentCoordinates.Sequence != target.CurrentCoordinates.Sequence);
            return DefensiveSimulator.Visible(remaining, Array.Empty<DynamicCard>()) >= lp;
        }

        private IEnumerable<IdleCandidate> BreakawayCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            if (Used(Breakaway, 0))
                yield break;

            var entry = (state.ActivableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(card => card.IsCode(Breakaway) && HasDescription(card, Breakaway, 0, allowAny: true));
            if (entry.ID == 0)
                yield break;

            bool hasThunderToBounce = view.MyMonsters.Any(card => card.IsFaceup() && card.HasRace(CardRace.Thunder));
            double target = BestDestroyTarget(view, false, false, targeting: true, out var best);
            bool emiOnField = view.MyMonsters.Any(card => card.IsFaceup() && card.IsCode(EmiBlitzclique));
            bool emiLoop = emiOnField && EmiTriggerAvailable;
            // Bouncing Emi before her on-field search fires throws that search away.
            bool emiSearchPending = emiOnField && !Used(EmiBlitzclique, 1) && BlitzContinuousTraps.Any(id => RemainingInDeck(view, id) > 0);
            int payoffsAfterBounce = Math.Max(0, DestructionPayoffs(view) - (emiSearchPending ? 1 : 0));

            if (hasThunderToBounce && target > 0 && !ExposesLethal(view.MyMonsters.Count, emiLoop, best, view.OppMonsters, view.MyLp)
                && (emiLoop || target >= 5.5 || (_wentFirst == false && target >= 3.5)))
            {
                double score = 46 + target * 3 + payoffsAfterBounce * 4 + (emiLoop ? (emiSearchPending ? 3 : 14) : 0);
                yield return new IdleCandidate(score, "Breakaway (bounce + destroy)",
                    $"destroy {Describe(best)}" + (emiLoop ? ", bouncing Emi re-triggers her destroy + summon" : "") + (emiSearchPending ? " (Emi's trap search still pending, lower priority)" : ""), () => Activate(entry, Breakaway, 0, Pending.BreakawayDestroy));
            }

            bool trapOnField = view.MySpells.Any(card => card.IsFaceup() && card.IsCode(BlitzContinuousTraps));
            bool trapInDeck = BlitzContinuousTraps.Any(id => RemainingInDeck(view, id) > 0);
            if (!trapOnField && trapInDeck)
            {
                // Late in the combo: keep Breakaway for a destruction if one can still be made.
                double score = 38 + (_wentFirst == true ? 4 : 0);
                yield return new IdleCandidate(score, "Breakaway (place trap)", "put a Blitzclique Continuous Trap face-up, usable this turn and the next",
                    () => Activate(entry, Breakaway, 0, Pending.BreakawayPlace));
            }
        }

        private IEnumerable<IdleCandidate> TrapValueCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            bool exosisterRisk = ExosisterGraveTrigger(view);

            if (TryActivableFrom(state, Alternator, CardLocation.SpellZone, 1, out var alternator))
            {
                var fodder = AlternatorFodder(view).OrderBy(card => KeepValue(card, view, header)).FirstOrDefault();
                double want = new[] { EmiBlitzclique, WhiskerBlitzclique, SurgeBlitzclique, GrainBlitzclique }
                    .Where(id => RemainingInDeck(view, id) > 0)
                    .Select(id => NeedScore(id, view, header))
                    .DefaultIfEmpty(0)
                    .Max();
                var route = fodder.ID > 0 ? SearchRoute(view, BlitzMonsters.Where(id => RemainingInDeck(view, id) > 0), false, fodder) : default;
                if (route.Id > 0)
                    yield return new IdleCandidate(route.Score + 8, "Alternator search", route.Line,
                        () => Activate(alternator, Alternator, 1, Pending.AlternatorSearch));
                else if (fodder.ID > 0 && !_searchLocked && want - KeepValue(fodder, view, header) >= 2)
                    yield return new IdleCandidate(40 + want * 3, "Alternator search", $"shuffle {Name(fodder)} (spent) to search a Thunder",
                        () => Activate(alternator, Alternator, 1, Pending.AlternatorSearch));
            }

            if (TryActivableFrom(state, Alternator, CardLocation.Grave, 2, out var alternatorGy) && !_searchLocked)
            {
                double want = new[] { HideoutCoulomb, Breakaway, Overvolt, Steppleader }
                    .Where(id => RemainingInDeck(view, id) > 0).Select(id => NeedScore(id, view, header)).DefaultIfEmpty(0).Max();
                if (want >= 6)
                    yield return new IdleCandidate(42 + want * 2 - (exosisterRisk ? 40 : 0), "Alternator (GY)", "banish to search Coulomb / a Blitzclique Spell" + (exosisterRisk ? " (Exosister risk)" : ""),
                        () => Activate(alternatorGy, Alternator, 2, Pending.AlternatorGraveSearch));
            }

            if (TryActivableFrom(state, ReturnStroke, CardLocation.Grave, 2, out var strokeGy))
            {
                bool emiBack = view.MyGrave.Concat(view.MyMonsters).Any(card => card.IsCode(EmiBlitzclique)) && EmiTriggerAvailable && (view.MyField.Any() || view.OppField.Any());
                if (emiBack)
                    yield return new IdleCandidate(66 - (exosisterRisk ? 40 : 0), "Return Stroke (GY)", "return Emi to hand: her trigger destroys a card and summons again",
                        () => Activate(strokeGy, ReturnStroke, 2, Pending.ReturnStrokeRecover));
            }
        }

        internal static bool ReserveDuplicate(View v, int id)
        {
            if (id is not (ForbiddenChalice or InfiniteImpermanence or MysticalSpaceTyphoon) ||
                !v.MySpells.Any(c => c.IsCode(id) && c.IsFacedown()) || v.OppHandCount < 2 ||
                v.MyLp <= 4000 || v.OppMonsters.Any(c => c.IsFaceup() && !c.IsDisabled())) return false;
            // A second set converts one Twin Twisters into a two-for-one on our board.
            return v.BanishInstead || v.OppPublic.Any(c => c.IsCode(43898403)) || v.OppHandCount >= 4;
        }

        private IEnumerable<IdleCandidate> SetCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            int freeSpellZones = Math.Max(0, 5 - view.MySpells.Count(card => card.CurrentCoordinates.Sequence < 5));
            if (freeSpellZones == 0)
                yield break;

            var settable = state.SpellSetableCards ?? Array.Empty<DynamicCard>();
            int[] order = { InfiniteImpermanence, DominusPurge, ForbiddenChalice, MysticalSpaceTyphoon, Typhoon, ReturnStroke, Alternator, Breakaway };
            foreach (int id in order)
            {
                var card = settable.FirstOrDefault(candidate => candidate.IsCode(id));
                if (card.ID == 0)
                    continue;

                if (GenesysRoutes && ReserveDuplicate(view, id)) continue;

                // Breakaway stays in hand while it may still be activated this turn (it cannot be activated the turn it is set).
                if (id == Breakaway && !Used(Breakaway, 0) && IsMyTurn(header) && (DuelPhase)header.CurrentPhase == DuelPhase.Main1 && _wentFirst == false)
                    continue;
                // Keep one zone for a Breakaway-placed trap.
                if (freeSpellZones <= 1 && id is not (InfiniteImpermanence or DominusPurge or ForbiddenChalice or MysticalSpaceTyphoon))
                    continue;

                // Ashtra's Domain negates our Spell/Trap effects only while we control no face-down card: Set one
                // before the Spells (seen live: Steppleader negated by Domain with Return Stroke still in hand).
                bool weHaveASet = view.MySpells.Any(spell => spell.IsFacedown() && spell.CurrentCoordinates.Sequence < 5) || view.MyMonsters.Any(monster => monster.IsFacedown());
                // Only when a Spell is left to activate (seen live: the rule fired with no Spell in hand).
                bool spellToActivate = view.Hand.Any(spell => spell.HasType(CardType.Spell))
                    || view.MySpells.Any(spell => spell.IsFaceup() && (spell.IsCode(HideoutCoulomb) && !Used(HideoutCoulomb, 1) || spell.IsCode(Steppleader) && !Used(Steppleader, 1)));
                if (SetFirstAgainstDomain(weHaveASet, OpponentHasSetSpellTrap(view), _opponentModel.Chance(InterruptionKind.SpellTrapNegate), spellToActivate))
                {
                    yield return new IdleCandidate(95, $"Set {Name(id)}", "Set before our Spells: Ashtra's Domain cannot negate while we control a face-down card", () => card.SetSpellTrap());
                    yield break;
                }

                yield return new IdleCandidate(22 - Array.IndexOf(order, id), $"Set {Name(id)}", "interaction for the opponent's turn", () => card.SetSpellTrap());
                yield break;
            }
        }

        private IEnumerable<IdleCandidate> LavaGolemCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            if (_normalSummonUsed)
                yield break;
            var golem = (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(card => card.IsCode(LavaGolem));
            if (golem.ID == 0)
                yield break;

            var tributes = view.OppMonsters
                .Select(card => ThreatOf(card, view)).OrderByDescending(value => value).Take(2).ToList();
            if (tributes.Count < 2)
                yield break;

            double removed = tributes.Sum();
            // Worth a 3000-ATK body on their side (it burns them 1000 each of their Standby Phases, and our Surge /
            // Overvolt can destroy it afterwards) only when the two Tributes are real cards, not just a token pair.
            if (removed < 7.5 && !(_wentFirst == false && header.CurrentTurn <= 2 && removed >= 6))
                yield break;

            double score = 88 + removed * 1.5;
            yield return new IdleCandidate(score, "Lava Golem", $"Tribute their 2 best monsters (threat {removed:0.0}), no targeting / no destruction needed",
                () => { _pending = Pending.LavaGolem; return golem.SpecialSummon(); });
        }

        private IEnumerable<IdleCandidate> PopperupCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            if (view.BanishInstead || !TryActivableFrom(state, PerformapalPopperup, CardLocation.Hand, -1, out var popperup))
                yield break;

            int lpLoss = (view.Hand.Count - 1) * 1000; // hand after resolving = hand before - Popperup (sent and drawn cancel out)
            var sendable = view.Hand.Where(card => !card.IsCode(PerformapalPopperup)).Select(card => PopperupSendValue(card, view, header)).Where(value => value > 0).ToList();
            if (sendable.Count == 0 || view.MyLp - lpLoss < 4000)
                yield break;

            bool emiLine = sendable.Any(value => value >= 10);
            if (emiLine && lpLoss <= 4000)
            {
                yield return new IdleCandidate(58, "Performapal Popperup", $"send Emi (Steppleader / Return Stroke adds her back, her trigger destroys + summons) and draw; costs {lpLoss} LP",
                    () => ActivateNoMark(popperup, PerformapalPopperup, -1, Pending.Popperup));
                yield break;
            }

            if (lpLoss <= 3000)
                yield return new IdleCandidate(17 + sendable.Count, "Performapal Popperup", $"late in the turn: cycle {Math.Min(3, sendable.Count)} spent card(s), costs {lpLoss} LP",
                    () => ActivateNoMark(popperup, PerformapalPopperup, -1, Pending.Popperup));
        }

        private IdleCmdResponse LeaveMainPhase(IdleCmdData state, View view, BotStateHeader header)
        {
            if (_idleActions <= MaxIdleActionsPerTurn && PositionAction(state, view, header, true) is { } move)
                return move;
            if (_idleActions <= MaxIdleActionsPerTurn && !view.MyMonsters.Any() && view.FreeMonsterZones > 0)
            {
                var fallback = Planning.DefensiveSimulator.EmptyField(state, view.OppMonsters, view.MyLp, view.OppLp,
                    header.CurrentTurn > 1 && state.CanBattlePhase && (DuelPhase)header.CurrentPhase == DuelPhase.Main1, out var reason);
                Log(header, "EMPTY", reason);
                if (fallback is { } rescue) return rescue;
            }
            if ((DuelPhase)header.CurrentPhase == DuelPhase.Main1 && state.CanBattlePhase && header.CurrentTurn > 1)
            {
                bool anyAttack = view.MyMonsters.Any(card => card.IsFaceup() && card.IsAttack() && card.Attack > 0);
                if (anyAttack)
                {
                    Log(header, "PHASE", "Main Phase 1 done, entering the Battle Phase.");
                    return MainAction.ToBattlePhase;
                }
            }

            Log(header, "PHASE", $"Ending the turn. Board: {string.Join("; ", view.MyField.Where(card => card.ID > 0).Select(Name))} | hand {view.Hand.Count}.");
            return MainAction.ToEndPhase;
        }

        #region Activation helpers

        private IdleCmdResponse NormalSummon(DynamicCard card)
        {
            _normalSummonUsed = true;
            return card.NormalSummon();
        }

        private IdleCmdResponse Activate(DynamicCard card, int cardId, int effect, Pending pending)
        {
            _pending = pending;
            _pendingCard = cardId;
            if (effect >= 0)
                MarkUsed(cardId, effect);
            _attempts[Key(cardId, effect)] = _attempts.GetValueOrDefault(Key(cardId, effect)) + 1;

            if (effect >= 0)
            {
                int index = card.GetActivationIndexForDescription(Key(cardId, effect));
                if (index >= 0)
                    return (MainAction.Activate, (ushort)index);
            }

            return card.MainActivateFromIndex();
        }

        private IdleCmdResponse ActivateNoMark(DynamicCard card, int cardId, int effect, Pending pending)
        {
            _attempts[Key(cardId, effect)] = _attempts.GetValueOrDefault(Key(cardId, effect)) + 1;
            _pending = pending;
            _pendingCard = cardId;
            return card.MainActivateFromIndex();
        }

        private bool TryActivable(IdleCmdData state, int cardId, int effect, out DynamicCard card) =>
            TryActivableFrom(state, cardId, CardLocation.None, effect, out card);

        /// <summary>
        /// Finds a legal activation for the card (Omega only lists what is legal). effect >= 0 requires that
        /// description; location filters where the card is (hand activation vs field effect). An activation is
        /// given up after two attempts in the same turn so a negated or cancelled effect cannot loop.
        /// </summary>
        private bool TryActivableFrom(IdleCmdData state, int cardId, CardLocation location, int effect, out DynamicCard card)
        {
            card = default;
            if (_attempts.GetValueOrDefault(Key(cardId, effect)) >= 2)
                return false;

            foreach (var candidate in state.ActivableCards ?? Array.Empty<DynamicCard>())
            {
                if (!candidate.IsCode(cardId))
                    continue;
                if (location != CardLocation.None && (candidate.CurrentCoordinates.Location & (int)location) == 0)
                    continue;
                if (effect >= 0 && !HasDescription(candidate, cardId, effect, allowAny: false))
                    continue;

                card = candidate;
                return true;
            }

            return false;
        }

        private static bool HasDescription(DynamicCard card, int cardId, int effect, bool allowAny)
        {
            var entries = card.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>();
            if (allowAny && entries.Length > 0 && entries.All(entry => entry.ActionDescription == 0))
                return true;
            return entries.Any(entry => entry.ActionDescription == Key(cardId, effect));
        }

        #endregion
    }
}
