using BotTest.Game.AI.Planning;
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
        private readonly Planning.PositionPlanner _positions = new();
        private IdleCmdResponse? PositionAction(IdleCmdData state, View view, BotStateHeader header, bool finishing)
        {
            Sim? root = null;
            PlanContext? ctx = null;
            double FlipEffectGain(DynamicCard card)
            {
                if (!IsPiece(card.ID)) return 0;
                if (root == null)
                {
                    root = BuildSim(view);
                    ApplyAttributeLocks(root);
                }
                ctx ??= BuildContext(view, header, opponentTurn: false);
                return AngelechyPlanner.FlipEffectGain(root, ctx, card.CurrentCoordinates.Sequence, card.Attack);
            }

            return _positions.Choose(header, state, view.MyMonsters, view.OppMonsters, view.MyLp, view.OppLp,
                (a, target) => TradeScore(a, target, view), (card, board) =>
                board.Any(other => other.IsFaceup() && !card.CurrentCoordinates.Equals(other.CurrentCoordinates) &&
                    (card.IsCode(Enlisted) || other.IsCode(Enlisted)) && view.MyExtra.Any(id => Level(id) > 2 &&
                        Level(id) == Level(card.ID) + Level(other.ID) && Level(card.ID) > 0 && Level(other.ID) > 0)),
                reason => Log(header, "POSITION", reason), finishing, flipEffectGain: FlipEffectGain);
        }

        public override async Task<IdleCmdResponse> OnIdleCmdAsync(DecisionContext<IdleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            // IdleCmd is only sent on our own turn: this is where the player index is certain.
            if (_botPlayer != header.CurrentPlayer)
                _botPlayer = header.CurrentPlayer;

            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            if (_tracker.ObserveProgress(header.CurrentTurn, view.OppLp, view.MyMonsters))
                Log(header, "RECOVERY", $"Stalled turns {_tracker.StalledTurns}, board lost {_tracker.Rebuilding}. Reassessing development.");
            int lethalDamage = Planning.BattleDamage.MainPhaseLethal(header, state, view.MyMonsters,
                view.OppMonsters, view.OppLp, (a, t) => TradeScore(a, t, view));
            if (lethalDamage > 0)
            {
                Log(header, "LETHAL", $"Main Phase: {lethalDamage} visible damage vs {view.OppLp} LP, go to battle.");
                return MainAction.ToBattlePhase;
            }
            if (!_idleSeen)
            {
                _idleSeen = true;
                _wentFirst = header.CurrentTurn <= 1;
            }

            _intent = new Intent();
            _respondingWith = 0;

            if (_idleActions < MaxIdleActionsPerTurn && PositionAction(state, view, header, false) is { } setup)
                return setup;
            if (++_idleActions > MaxIdleActionsPerTurn)
            {
                Log(header, "SAFETY", "Idle action cap reached, leaving the Main Phase.");
                return LeaveMainPhase(state, view, header);
            }

            if (_idleActions == 1)
                LogTurnStart(view, header);

            if (RemovalAction(state, view, header, false) is { } removal) return removal;

            // 1. Pot of Prosperity first: it excavates before the plan is fixed, and its "no draws" only matters for Legatia.
            var pot = PotOfProsperityAction(state, view, header);
            if (pot.HasValue)
                return pot.Value;

            // 2. The planner: best reachable board vs stopping now.
            var excluded = new HashSet<string>();
            for (int attempt = 0; attempt < 4; attempt++)
            {
                Func<PlanStep, bool> filter = step => !excluded.Contains(StepKey(step));
                var plan = RunPlanner(view, header, opponentTurn: false, filter, out var root, out var planCtx);
                var first = plan.First;
                double lineValue = plan.BestScore;
                var robust = ChooseRobustLine(plan, root, planCtx, filter, header);
                if (robust != null)
                {
                    first = robust.Line.Steps[0];
                    lineValue = robust.RobustValue;
                }
                if (first == null || lineValue - plan.StopScore <= AngelechyPlanner.ContinueMargin * (1 - _tracker.Recovery / 3.0))
                {
                    LogStop(plan, robust, view, header);
                    break;
                }


                if (header.CurrentTurn > 1 && first.Kind == StepKind.NormalSummon && (robust?.Line.Steps.Count ?? plan.Steps.Count) == 1)
                {
                    var normal = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(first.Card));
                    var safe = Planning.DefensiveSimulator.SaferSet(state.MonsterSetableCards, normal, view.OppMonsters, view.MyMonsters, view.MyLp);
                    if (safe.ID > 0)
                    {
                        _used.Add("NS");
                        Log(header, "DEFENSE", $"Set {Name(safe.ID)} instead of exposing lethal damage in attack position.");
                        return safe.SetMonster();
                    }
                }
                var action = MapStep(first, state, view, header);
                if (action == null)
                {
                    Log(header, "SKIP", $"Planned step '{first.Describe()}' has no matching legal action; re-planning without it.");
                    excluded.Add(StepKey(first));
                    continue;
                }

                string key = StepKey(first);
                _attempts[key] = _attempts.GetValueOrDefault(key) + 1;
                if (_attempts[key] > 2)
                {
                    Log(header, "SKIP", $"'{first.Describe()}' was already tried twice this turn (negated or cancelled); re-planning without it.");
                    excluded.Add(key);
                    continue;
                }

                _intent = Intent.From(first);
                if (_attempts[key] == 1) _opponentModel.NotePlay(header.CurrentTurn, first.Tags);
                _lastStepLabel = first.Describe();
                MarkStepUsed(first);
                if (first.ReplacementDraw)
                    _beforeReplacement = view.Hand.Select(c => c.ID).ToArray();
                if (first.Searches.Count > 0)
                    _tracker.ExpectSearch(first.Describe(), view.Hand.Select(card => card.ID).ToList(), inferLock: false);
                if (first.Kind == StepKind.Typhoon || first.Kind == StepKind.Synchro && first.Card == CrystronPhoenix)
                    _tracker.ExpectOpponentRemoval();
                var steps = robust?.Line.Steps ?? plan.Steps;
                Log(header, "PLAN", $"stop {plan.StopScore:0.0} vs chosen line {lineValue:0.0} ({plan.Nodes} nodes): " +
                    string.Join(" -> ", steps.Select(step => step.Describe())));
                if (MovesCardOutOfGrave(first))
                {
                    string exo = ExosisterNote(view, header);
                    if (exo.Length > 0)
                        Log(header, "EXOSISTER", exo);
                }
                Log(header, "PLAY", $"{first.Describe()}");
                return action.Value;
            }

            // 3. Nothing worth committing: sets, value effects, then the Battle Phase / End Phase.
            if (RemovalAction(state, view, header, true) is { } cleanup) return cleanup;
            bool stalled = !HasEngineBoard(view);
            _lastStalledMainPhase = stalled ? header.CurrentTurn : -1;
            if (stalled && view.FreeSpellZones > 0 &&
                SurvivalSet(state.SpellSetableCards ?? Array.Empty<DynamicCard>(), view.MySets) is { ID: > 0 } cover)
            {
                _setThisTurn.Add(cover.ID);
                Log(header, "SET", $"Set {Name(cover.ID)} for battle defense while the engine is stalled.");
                return cover.SetSpellTrap();
            }
            var housekeeping = Housekeeping(state, view, header);
            if (housekeeping.HasValue)
                return housekeeping.Value;

            return LeaveMainPhase(state, view, header);
        }

        private void LogTurnStart(View view, BotStateHeader header)
        {
            string sky = _matchup == Matchup.SkyStriker
                ? $" | Sky Striker Main Monster Zone: {(view.OppHasMainMonsterZoneMonster ? "occupied (their Sky Striker Spells are off)" : "empty")}, Spells in their GY: {view.SpellsInOppGrave}"
                : "";
            Log(header, "TURN", $"Own turn {(_wentFirst == true ? "(went first)" : "(went second)")} | LP {view.MyLp} vs {view.OppLp} | hand: {string.Join("; ", view.Hand.Select(card => Name(card.ID)))} | " +
                $"pieces: {string.Join(", ", view.PlacedPieces.Select(card => Name(card.ID)))} | opp field {view.OppField.Count()} card(s), opp hand {view.OppHandCount} | matchup {_matchup}{sky}");
        }

        private void LogStop(PlanResult plan, LineAssessment<Sim, PlanStep>? robust, View view, BotStateHeader header)
        {
            if (plan.First == null)
            {
                Log(header, "STOP", $"No line improves the board (stop value {plan.StopScore:0.0}). Keeping: {string.Join(", ", view.Hand.Select(card => Name(card.ID)))}.");
                return;
            }

            // A line exists but is not worth the cards it spends: say what is preserved.
            var sim = BuildSim(view);
            var steps = robust?.Line.Steps ?? plan.Steps;
            var final = robust?.Line.States[^1] ?? plan.Final;
            var spent = sim.Hand.Except(final?.Hand ?? new List<int>()).Select(Name).ToList();
            Log(header, "STOP", $"Best continuation '{string.Join(" -> ", steps.Select(step => step.Describe()))}' reaches " +
                $"{robust?.RobustValue ?? plan.BestScore:0.0} vs {plan.StopScore:0.0} for stopping: " +
                $"not worth spending {(spent.Count > 0 ? string.Join(", ", spent) : "the remaining cards")}. Preserving them for the next turn / the opponent's turn.");
        }

        private static string StepKey(PlanStep step) => $"{step.Kind}:{step.Card}";

        private static bool MovesCardOutOfGrave(PlanStep step) =>
            step.Kind is StepKind.VerdictGy or StepKind.DisturbanceGy or StepKind.BrilliantMoveGy or StepKind.StrategyScoreGy or
                StepKind.CheckkerGy or StepKind.TrapTuneGy;

        /// <summary>Why a GY move is (or is not) worth forcing while an Exosister can transform.</summary>
        private string ExosisterNote(View view, BotStateHeader header)
        {
            int live = view.OppMonsters.Count(card => card.IsFaceup() && OpponentKnowledge.ExosisterMainMonsters.Contains(card.ID));
            if (live == 0)
                return "";
            var answers = new List<string>();
            if (view.FieldSpell.ID == EndgameProblem && view.PlacedPieces.Count() >= 4 && !_used.Contains("EG4")) answers.Add("Endgame 4+ banishes the Xyz");
            if (view.InHand(GhostMourner) && !_lockLightEarthWind && !_sparkFromHand && !_used.Contains("MOURNER")) answers.Add("Ghost Mourner negates it");
            if (view.MyMonsters.Any(card => card.IsFaceup() && card.IsCode(Hyperion) && !card.IsDisabled())) answers.Add("Hyperion banishes it");
            if (_variant.DynamicExosisterModel)
            {
                answers = ExosisterAnswers(view);
                double cost = ExosisterTransformCost(view, out string costWhy);
                return answers.Count > 0
                    ? $"{live} face-up Exosister can Xyz when this card leaves our GY. Provoking it: the planner found this line worth more than banishing the Exosister first or holding the GY card; transformation cost {cost:0.0} ({costWhy}); answers kept: {string.Join(", ", answers)}."
                    : $"{live} face-up Exosister can Xyz when this card leaves our GY and no answer is left; the line is still ahead after the {cost:0.0} transformation cost ({costWhy}). Non-GY plays were sequenced first.";
            }
            return answers.Count > 0
                ? $"{live} face-up Exosister can Xyz when this card leaves our GY; forcing it now because we hold the answer ({string.Join(", ", answers)}), penalty {ExosisterGyPenalty(view, header):0.0}."
                : $"{live} face-up Exosister can Xyz when this card leaves our GY and we hold no answer; the line still wins after a {ExosisterGyPenalty(view, header):0.0} penalty per GY move.";
        }

        /// <summary>Marks the once-per-turn keys of the step we are about to execute (the planner reads them back).</summary>
        private void MarkStepUsed(PlanStep step)
        {
            switch (step.Kind)
            {
                case StepKind.ProblemIgnition: _used.Add("P_IGN"); break;
                case StepKind.StrategyScore: _used.Add("SS1"); _used.Add("LDLOCK"); break;
                case StepKind.Opposition: _used.Add("OPP"); _used.Add("LDLOCK"); break;
                case StepKind.BrilliantMove: _used.Add("BM1"); break;
                case StepKind.BrilliantMoveGy: _used.Add("BM2"); break;
                case StepKind.VerdictGy: _used.Add("VER2"); break;
                case StepKind.DisturbanceGy: _used.Add("DIST2"); break;
                case StepKind.StrategyScoreGy: _used.Add("SS2"); break;
                case StepKind.FoolishBurial: _used.Add("FBG"); break;
                case StepKind.EndgameSummon: _used.Add("EG5"); break;
                case StepKind.VerdictActivate: _used.Add("VER1"); break;
                case StepKind.DisturbanceActivate: _used.Add("DIST1"); break;
                case StepKind.SetVerdictForEndgame: _used.Add("EG3"); _setThisTurn.Add(Verdict); break;
                case StepKind.NormalSummon: _used.Add("NS"); break;
                case StepKind.CheckkerTribute: _used.Add("CHK1"); break;
                case StepKind.PathfinderTribute: _used.Add("PF"); break;
                case StepKind.CheckkerGy: _used.Add("CHK2"); break;
                case StepKind.TrapTune: _used.Add("TUNE1"); break;
                case StepKind.TrapTuneGy: _used.Add("TUNE2"); break;
                case StepKind.DoomedDragon: _used.Add("NONLD"); break; // its placement effect is marked when the trigger resolves
                case StepKind.Synchro when step.Card == CrystronPhoenix: _used.Add("NONLD"); break;
                case StepKind.MonsterEffect:
                    _used.Add("EFF_" + step.Card);
                    if (step.Card == Enlisted) _used.Add("ENL_T");
                    break;
            }
        }

        #region Step -> legal action

        private IdleCmdResponse? MapStep(PlanStep step, IdleCmdData state, View view, BotStateHeader header)
        {
            DynamicCard card;
            switch (step.Kind)
            {
                case StepKind.ActivateField:
                case StepKind.StrategyScore:
                case StepKind.Opposition:
                case StepKind.BrilliantMove:
                case StepKind.FoolishBurial:
                case StepKind.Terraforming:
                    return FindActivable(state, step.Card, CardLocation.Hand, -1, out card) ? Activate(card, -1) : null;

                case StepKind.ProblemIgnition:
                    return FindActivable(state, Problem, CardLocation.SpellZone | CardLocation.FieldZone, -1, out card) ? Activate(card, -1) : null;

                case StepKind.OpeningE4:
                    return FindActivable(state, OpeningToE4, CardLocation.SpellZone, -1, out card) ? Activate(card, 0) : null;

                case StepKind.VerdictActivate:
                    return FindActivable(state, Verdict, CardLocation.SpellZone, -1, out card) ? Activate(card, 0) : null;

                case StepKind.DisturbanceActivate:
                    return FindActivable(state, Disturbance, CardLocation.SpellZone, -1, out card) ? Activate(card, 0) : null;

                case StepKind.BrilliantMoveGy:
                    return FindActivable(state, BrilliantMove, CardLocation.Grave, -1, out card) ? Activate(card, 1) : null;
                case StepKind.VerdictGy:
                    return FindActivable(state, Verdict, CardLocation.Grave, -1, out card) ? Activate(card, 1) : null;
                case StepKind.DisturbanceGy:
                    return FindActivable(state, Disturbance, CardLocation.Grave, -1, out card) ? Activate(card, 1) : null;
                case StepKind.StrategyScoreGy:
                    return FindActivable(state, StrategyScore, CardLocation.Grave, -1, out card) ? Activate(card, 1) : null;

                case StepKind.EndgameSummon:
                    if (FindActivable(state, EndgameProblem, CardLocation.SpellZone | CardLocation.FieldZone, 5, out card))
                        return Activate(card, 5);
                    return null;

                case StepKind.MonsterEffect:
                    return FindActivable(state, step.Card, CardLocation.MonsterZone, -1, out card) ? Activate(card, 0) : null;

                case StepKind.Synchro:
                {
                    var target = (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(step.Card));
                    return target.ID > 0 ? target.SpecialSummon() : null;
                }

                case StepKind.SetVerdictForEndgame:
                {
                    var set = (state.SpellSetableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(Verdict));
                    return set.ID > 0 ? set.SetSpellTrap() : null;
                }

                case StepKind.NormalSummon:
                {
                    var summon = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(step.Card));
                    return summon.ID > 0 ? summon.NormalSummon() : null;
                }
                case StepKind.CheckkerTribute:
                    return FindActivable(state, Checkker, CardLocation.MonsterZone, -1, out card) ? Activate(card, 1) : null;
                case StepKind.PathfinderTribute:
                    return FindActivable(state, PlanetPathfinder, CardLocation.MonsterZone, -1, out card) ? Activate(card, 0) : null;
                case StepKind.CheckkerGy:
                    return FindActivable(state, Checkker, CardLocation.Grave, -1, out card) ? Activate(card, 2) : null;
                case StepKind.TrapTune:
                    return FindActivable(state, TraptantalizingTune, CardLocation.Hand, -1, out card) ? Activate(card, 0) : null;
                case StepKind.TrapTuneGy:
                    return FindActivable(state, TraptantalizingTune, CardLocation.Grave, -1, out card) ? Activate(card, 1) : null;
                case StepKind.Typhoon:
                    return FindActivable(state, Typhoon, CardLocation.SpellZone, -1, out card) || FindActivable(state, Typhoon, CardLocation.Hand, -1, out card)
                        ? Activate(card, -1) : null;
                case StepKind.DoomedDragon:
                {
                    var target = (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(DoomedDragon));
                    return target.ID > 0 ? target.SpecialSummon() : null;
                }
            }
            return null;
        }

        /// <summary>Activation by description when the card has several effects, else the first legal entry.</summary>
        private static IdleCmdResponse Activate(DynamicCard card, int effect)
        {
            if (effect >= 0)
            {
                int index = card.GetActivationIndexForDescription(Key(card.ID, effect));
                if (index >= 0)
                    return (MainAction.Activate, (ushort)index);
            }
            return card.MainActivateFromIndex();
        }

        private static bool FindActivable(IdleCmdData state, int cardId, CardLocation location, int effect, out DynamicCard card)
        {
            card = default;
            foreach (var candidate in state.ActivableCards ?? Array.Empty<DynamicCard>())
            {
                if (!candidate.IsCode(cardId))
                    continue;
                if (location != CardLocation.None && (candidate.CurrentCoordinates.Location & (int)location) == 0)
                    continue;
                if (effect >= 0 && !(candidate.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>()).Any(entry => entry.ActionDescription == Key(cardId, effect)))
                    continue;
                card = candidate;
                return true;
            }
            return false;
        }

        #endregion

        #region Pot of Prosperity

        private IdleCmdResponse? PotOfProsperityAction(IdleCmdData state, View view, BotStateHeader header)
        {
            if (_searchLocked || view.OppMonsters.Any(AngelechyInteraction.ReplacesSearch) || _used.Contains("POT") || !FindActivable(state, PotOfProsperity, CardLocation.Hand, -1, out var pot))
                return null;
            // Halved damage this turn: never when an OTK is on the table (open field, we can attack).
            bool otkWindow = header.CurrentTurn > 1 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1 && view.OppMonsters.Count <= 1;
            if (otkWindow)
                return null;
            if (view.MyExtra.Count < 9)
                return null; // the Extra Deck pieces are the engine; keep at least 6 after banishing 3

            _used.Add("POT");
            _potUsed = true;
            _intent = new Intent { Card = PotOfProsperity, Label = "Pot of Prosperity" };
            Log(header, "PLAY", "Pot of Prosperity: banish 3 spare Extra Deck monsters face-down, excavate 3 and add the best fit for the plan.");
            return pot.MainActivateFromIndex();
        }

        #endregion

        #region Housekeeping and phase changes

        private IdleCmdResponse? Housekeeping(IdleCmdData state, View view, BotStateHeader header)
        {
            var sim = BuildSim(view);

            // Sets: Verdict / e4 / Disturbance / Dominus when they are worth more face-down than in hand.
            int free = view.FreeSpellZones;
            if (free > 0)
            {
                var ctx = BuildContext(view, header, opponentTurn: false);
                var candidates = (state.SpellSetableCards ?? Array.Empty<DynamicCard>())
                    .Where(card => card.ID is Verdict or OpeningToE4 or Disturbance or DominusPurge or DominusImpulse or Typhoon or ForbiddenChalice)
                    .Where(card => !card.IsCode(ForbiddenChalice) || !view.MySets.Any(c => c.IsCode(ForbiddenChalice)))
                    .Select(card => new { Card = card, Gain = AngelechyPlanner.SetValue(sim, card.ID) - AngelechyPlanner.HandValue(sim, card.ID, ctx) })
                    .Where(x => x.Gain > 0)
                    .OrderByDescending(x => AngelechyPlanner.SetValue(sim, x.Card.ID))
                    .ToList();
                var best = candidates.FirstOrDefault();
                if (best != null)
                {
                    _setThisTurn.Add(best.Card.ID);
                    Log(header, "SET", $"Set {Name(best.Card.ID)} ({AngelechyPlanner.SetValue(sim, best.Card.ID):0.0} face-down vs {AngelechyPlanner.HandValue(sim, best.Card.ID, ctx):0.0} in hand).");
                    return best.Card.SetSpellTrap();
                }
            }

            // Opposition in the GY: shuffle spent Angelechy cards back once the Deck is running thin of them.
            if (!_used.Contains("OPP2") && FindActivable(state, Opposition, CardLocation.Grave, 1, out var oppGy))
            {
                int recyclable = view.MyGrave.Concat(view.MyBanished).Count(card => IsAngelechySpellTrap(card.ID) && card.ID != Opposition);
                if (recyclable >= 4 && ExosisterGyPenalty(view, header) < 1.0)
                {
                    _used.Add("OPP2");
                    _intent = new Intent { Card = Opposition, Label = "Opposition GY" };
                    Log(header, "PLAY", $"Opposition (GY): shuffle {Math.Min(5, recyclable)} spent Angelechy cards back so the searches keep finding starters.");
                    return Activate(oppGy, 1);
                }
            }

            if (!_used.Contains("NS") && view.FreeMonsterZones > 0)
            {
                var risk = EstimateRisk(view.OppMonsters, view.MyMonsters, view.OppHandCount, true);
                Log(header, "RISK", $"Next turn visible {risk.Visible}, with {risk.ExtraBodies} possible extra attackers {risk.Extended} vs {view.MyLp} LP.");
                var blocker = BattleDamage.EmergencySet(state.MonsterSetableCards, view.Hand, view.OppMonsters, view.MyMonsters, view.MyLp);
                if (blocker.ID == 0 && !view.MySets.Any(c => c.IsCode(BookOfEclipse, DominusSpark)))
                    blocker = RiskBlocker(state.MonsterSetableCards, view.Hand, view.OppMonsters, view.MyMonsters, view.OppHandCount, view.MyLp);
                if (blocker.ID > 0)
                {
                    _used.Add("NS");
                    Log(header, "SET", $"Set {Name(blocker.ID)} to absorb an attack after exhausting the engine.");
                    return blocker.SetMonster();
                }
            }

            if (!_setPhaseLogged)
            {
                _setPhaseLogged = true;
                Log(header, "BOARD", $"Pieces: {string.Join(", ", view.PlacedPieces.Select(card => Name(card.ID)))} | monsters: {string.Join(", ", view.MyMonsters.Where(c => c.ID > 0).Select(c => Name(c.ID)))} | " +
                    $"sets: {view.MySets.Count()} | hand: {string.Join("; ", view.Hand.Select(card => Name(card.ID)))} | Angelechy Monster Cards on field: {view.AngelechyMonsterCardsOnField}.");
            }
            return null;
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
                bool anyAttacker = view.MyMonsters.Any(card => card.IsFaceup() && card.IsAttack() && card.Attack > 0);
                if (anyAttacker)
                {
                    Log(header, "PHASE", "Main Phase 1 done, entering the Battle Phase.");
                    return MainAction.ToBattlePhase;
                }
            }

            Log(header, "PHASE", $"Ending the turn. Pieces {view.PlacedPieces.Count()}, sets {view.MySets.Count()}, hand {view.Hand.Count}.");
            return MainAction.ToEndPhase;
        }

        #endregion
    }
}
