using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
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
        /// <summary>Minimum gain over stopping for the bot to commit another card this turn.</summary>
        private const double ContinueMargin = 0.2;

        private readonly Planning.PositionPlanner _positions = new();
        private IdleCmdResponse? PositionAction(IdleCmdData state, View view, BotStateHeader header, bool finishing) =>
            _positions.Choose(header, state, view.MyMonsters, view.OppMonsters, view.MyLp, view.OppLp,
                (a, target) => TradeScore(a, target, view), (card, board) =>
                (IsDmNamed(card.ID) && view.MyExtra.Contains(EbonIllusionMagician) &&
                    board.Count(m => m.IsFaceup() && IsDmNamed(m.ID)) >= 2 ||
                    card.IsCode(DarkMagicianGirl) && view.MyExtra.Contains(MagiMagiGal) &&
                    board.Count(m => m.IsFaceup() && m.IsCode(DarkMagicianGirl)) >= 2),
                reason => Log(header, "POSITION", reason), finishing, c => c.IsCode(Magikuriboh, KuribohMultiply) || (!IsBossMonster(c.ID) && c.Defense > c.Attack && view.OppMonsters.Any(m => m.IsFaceup() && m.Attack > c.Attack)));

        public override async Task<IdleCmdResponse> OnIdleCmdAsync(DecisionContext<IdleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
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
            _intent = null;
            _respondingWith = 0;
            CheckExpectedPick(view, header);

            if (_idleActions < MaxIdleActionsPerTurn && PositionAction(state, view, header, false) is { } setup)
                return setup;
            if (++_idleActions > MaxIdleActionsPerTurn)
            {
                Log(header, "SAFETY", "Idle action cap reached, leaving the Main Phase.");
                return LeaveMainPhase(state, view, header);
            }
            if (_idleActions == 1 || (DuelPhase)header.CurrentPhase == DuelPhase.Main2 && _idleActions <= 1)
                Log(header, "TURN", $"Own turn {(_wentFirst == true ? "(went first)" : "(went second)")} | LP {view.MyLp} vs {view.OppLp} | hand: {string.Join("; ", view.Hand.Select(c => CardName(c.ID)))} | " +
                    $"opp field {view.OppField.Count()} card(s): {string.Join(", ", view.OppField.Select(Describe))} | opp hand {view.OppHandCount} | matchup {_matchup} | likely: {_opponentModel.Explain()}");

            var planned = PlanAndMap(state, view, header);
            if (planned.HasValue)
                return planned.Value;

            var housekeeping = Housekeeping(state, view, header);
            if (housekeeping.HasValue)
                return housekeeping.Value;
            return LeaveMainPhase(state, view, header);
        }

        /// <summary>Plans from the public state, chooses the first step robustly and maps it to a legal Omega action.</summary>
        private IdleCmdResponse? PlanAndMap(IdleCmdData state, View view, BotStateHeader header)
        {
            var root = BuildSim(view, header);
            var ctx = Context(header, state);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var plan = DmgPlanner.Plan(root, ctx);

            // Candidate lines, one per first step: robust value against what they likely hold.
            var chances = _variant.RobustPlanning && _opponentModel.ChanceAny() >= 0.05 ? _opponentModel.Chances() : new Dictionary<InterruptionKind, double>();
            var adapter = new DmgRobustAdapter(ctx, replanBudget: 500);
            var lines = plan.Candidates.Select(DmgRobustAdapter.Line)
                .Where(l => l.Steps.Count > 0 && _attempts.GetValueOrDefault(StepKey(l.Steps[0])) < 2 &&
                    MapStep(l.Steps[0], state, view, preview: true) != null).Take(6).ToList();
            var ranked = chances.Count > 0 && lines.Count > 1
                ? RobustLineSelector.Rank(adapter, lines, chances).Select(a => (a.Line, Value: a.RobustValue, Text: a.Describe(s => s.Describe()))).ToList()
                : lines.Select(l => (Line: l, Value: l.Value, Text: "")).ToList();
            if (chances.Count > 0 && ranked.Count > 1)
                Log(header, "ROBUST", $"{_opponentModel.Explain()} ({sw.ElapsedMilliseconds} ms, {adapter.Replans} replans): " + string.Join(" | ", ranked.Take(4).Select(r => r.Text)));

            foreach (var (line, value, _) in ranked)
            {
                var first = line.Steps[0];
                if (value - plan.StopScore <= ContinueMargin * (1 - _tracker.Recovery / 3.0))
                    break;
                string key = StepKey(first);
                if (_attempts.GetValueOrDefault(key) >= 2)
                {
                    Log(header, "SKIP", $"'{first.Describe()}' was already tried twice this turn (negated or cancelled).");
                    continue;
                }

                if (header.CurrentTurn > 1 && first.Kind == StepKind.NormalSummon && line.Steps.Count == 1)
                {
                    var normal = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(first.Card));
                    var safe = Planning.DefensiveSimulator.SaferSet(state.MonsterSetableCards, normal, view.OppMonsters, view.MyMonsters, view.MyLp);
                    if (safe.ID > 0)
                    {
                        _normalSummonUsed = true;
                        Log(header, "DEFENSE", $"Set {Name(safe.ID)} instead of exposing lethal damage in attack position.");
                        return safe.SetMonster();
                    }
                }
                var action = MapStep(first, state, view);
                if (action == null)
                {
                    Log(header, "SKIP", $"Planned step '{first.Describe()}' has no matching legal action; trying the next line.");
                    continue;
                }

                _attempts[key] = _attempts.GetValueOrDefault(key) + 1;
                _intent = first;
                if (_attempts[key] == 1) _opponentModel.NotePlay(header.CurrentTurn, first.Tags);
                _lastStepLabel = first.Describe();
                MarkStepUsed(first, state);
                if ((first.Tags & StepTags.DeckSearch) != 0 && !_searchLocked)
                    _tracker.ExpectSearch(first.Describe(), view.Hand.Select(c => c.ID).ToList());
                int removals = ExpectedSetRemovals(first, view);
                if (removals > 0)
                    _tracker.ExpectOpponentRemoval(removals);
                // Dark Magical Curtain: "each player can Special Summon 1 DARK Spellcaster" — their pick is not an interruption.
                if (first.Kind == StepKind.Curtain)
                    _tracker.ExpectOpponentSummon();
                if (first.Kind == StepKind.Magicalized && root.ExoTriggerLive)
                    Log(header, "EXOSISTER", $"A face-up Exosister can Xyz when Magicalized Fusion banishes from our GY; the line is still worth {value:0.0} after the {ctx.ExoPenalty:0.0} penalty (stop {plan.StopScore:0.0}).");
                if (root.KarmaelReady > 0)
                    Log(header, "KARMAEL", $"Karmael is ready on their field: the planner sequenced '{first.Describe()}' first " +
                        (root.Hand.Contains(DarkMagicExpanded) || root.Spells.Any(x => x.Id == DarkMagicExpanded) ? "(Dark Magic Expanded can shut its response to our Spells)." : "(bait before the payoff)."));
                Log(header, "PLAN", $"stop {plan.StopScore:0.0} vs line {line.Value:0.0} (robust {value:0.0}, {plan.Nodes} nodes): {string.Join(" -> ", line.Steps.Select(s => s.Describe()))}");
                Log(header, "PLAY", first.Describe());
                return action.Value;
            }

            if (plan.First == null)
                Log(header, "STOP", $"No line improves the board (stop value {plan.StopScore:0.0}). Keeping: {string.Join(", ", view.Hand.Select(c => CardName(c.ID)))}.");
            else if (ranked.Count > 0)
                Log(header, "STOP", $"Best continuation '{string.Join(" -> ", ranked[0].Line.Steps.Select(s => s.Describe()))}' reaches {ranked[0].Value:0.0} vs {plan.StopScore:0.0} for stopping: not worth the cards.");
            return null;
        }

        private static string StepKey(PlanStep step) => $"{step.Kind}:{step.Card}:{step.X}";

        private int ExpectedSetRemovals(PlanStep step, View view)
        {
            int sets = view.OppSpells.Count(c => c.IsFacedown());
            return step.Kind switch
            {
                StepKind.PharaohWipe => sets,
                StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization when step.X == QuintetMagician => sets + view.OppMonsters.Count(c => c.IsFacedown()),
                _ => 0
            };
        }

        /// <summary>Marks the once-per-turn keys of the step (BuildSim reads them back into the planner).</summary>
        private void MarkStepUsed(PlanStep step, IdleCmdData state)
        {
            switch (step.Kind)
            {
                case StepKind.NormalSummon or StepKind.SetMonster: _normalSummonUsed = true; break;
                case StepKind.SoulsHand: _used.Add("SOULS1"); break;
                case StepKind.SoulsDraw: _used.Add("SOULS2"); break;
                case StepKind.PharaohHand or StepKind.PharaohWipe: _used.Add("PS"); break;
                case StepKind.Curtain: _used.Add("CURTAIN"); break;
                case StepKind.Bond: _used.Add("BOND"); break;
                case StepKind.CircleActivate: _used.Add("CIRCLE1"); break;
                case StepKind.Magicalized: _used.Add("MAGIF"); break;
                case StepKind.LemonSearch or StepKind.ChocolateDraw or StepKind.EbonSummon or StepKind.MagiGalSteal:
                {
                    var card = (state.ActivableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(step.Card) && (c.CurrentCoordinates.Location & (byte)CardLocation.MonsterZone) != 0);
                    _used.Add($"EFF{step.Card}@{card.CurrentCoordinates.Sequence}");
                    break;
                }
            }
        }

        #region Step -> legal action

        private IdleCmdResponse? MapStep(PlanStep step, IdleCmdData state, View view, bool preview = false)
        {
            switch (step.Kind)
            {
                case StepKind.NormalSummon:
                    return TryGetSummonable(state, step.Card, out var summon) ? summon.NormalSummon() : null;
                case StepKind.SoulsHand:
                    return Activate(state, MagiciansSouls, CardLocation.Hand, -1);
                case StepKind.SoulsDraw:
                    return Activate(state, MagiciansSouls, CardLocation.MonsterZone, -1);
                case StepKind.PharaohHand:
                    return Activate(state, PharaohsServant, CardLocation.Hand, 0);
                case StepKind.PharaohWipe:
                    return Activate(state, PharaohsServant, CardLocation.MonsterZone, 1);
                case StepKind.LemonSearch:
                    return Activate(state, LemonMagicianGirl, CardLocation.MonsterZone, 0);
                case StepKind.ChocolateDraw:
                    return Activate(state, ChocolateMagicianGirl, CardLocation.MonsterZone, 0);
                case StepKind.Curtain or StepKind.Bond or StepKind.CircleActivate or StepKind.BurningAttack or StepKind.Expanded or
                    StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization:
                    return Activate(state, step.Card, step.Src == StepSource.Hand ? CardLocation.Hand : CardLocation.SpellZone, -1);
                case StepKind.XyzEbon or StepKind.XyzEbonOnGal or StepKind.XyzMagiGal:
                    return TryGetSpecialSummon(state, step.Card, out var xyz) ? xyz.SpecialSummon() : null;
                case StepKind.EbonSummon:
                    return Activate(state, EbonIllusionMagician, CardLocation.MonsterZone, 1);
                case StepKind.MagiGalSteal:
                    return Activate(state, MagiMagiGal, CardLocation.MonsterZone, -1);
                case StepKind.SetMonster:
                    return TryGetMonsterSettable(state, step.Card, out var setMonster) ? setMonster.SetMonster() : null;
                case StepKind.SetTalisman:
                    if (TryGetSpellSettable(state, DarkMagicTalisman, out var talisman))
                    {
                        if (!preview) RememberSet(view);
                        return talisman.SetSpellTrap();
                    }
                    return null;
            }
            return null;
        }

        /// <summary>A legal activation of the card from that location; effect &gt;= 0 requires that description when the engine reports one.</summary>
        private static IdleCmdResponse? Activate(IdleCmdData state, int cardId, CardLocation location, int effect)
        {
            foreach (var card in state.ActivableCards ?? Array.Empty<DynamicCard>())
            {
                if (!card.IsCode(cardId) || (card.CurrentCoordinates.Location & (int)location) == 0)
                    continue;
                var entries = card.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>();
                if (entries.Length == 0)
                    continue;
                if (effect >= 0)
                {
                    int index = card.GetActivationIndexForDescription(Key(cardId, effect));
                    if (index >= 0)
                        return (MainAction.Activate, (ushort)index);
                    // No description reported for that entry: only accept it when nothing else is listed for the card.
                    if (entries.Any(e => e.ActionDescription != 0))
                        continue;
                }
                return card.MainActivateFromIndex();
            }
            return null;
        }

        private void RememberSet(View view)
        {
            // The set card goes to the lowest free zone on Omega's side; remember every free zone as "set this turn".
            for (int z = 0; z < 5; z++)
                if (!view.MySpells.Any(c => c.CurrentCoordinates.Sequence == z))
                    _setThisTurn.Add(z);
        }

        #endregion

        #region Housekeeping

        /// <summary>Keep redundant back row and Navigation without a target available for discard costs.</summary>
        internal static bool SetForOpponent(int id, bool dmInHand, bool alreadySet) => id switch
        {
            MagicianNavigation => dmInHand,
            DarkMagicExpanded or DarkMagicTalisman or DarkMagicalCurtain => !alreadySet,
            _ => true
        };

        private IdleCmdResponse? Housekeeping(IdleCmdData state, View view, BotStateHeader header)
        {
            int freeZones = Math.Max(0, 5 - view.MySpells.Count(c => c.CurrentCoordinates.Sequence < 5));
            var settable = state.SpellSetableCards ?? Array.Empty<DynamicCard>();
            var order = new List<int> { DarkMagicTalisman, MagicianNavigation, DarkMagicalCurtain, DarkMagicExpanded };
            if (view.MyMonsters.Any(c => c.IsFaceup() && c.IsCode(DarkMagicianGirl)))
                order.Add(DarkBurningAttack);
            foreach (int id in order)
            {
                if (freeZones == 0)
                    break;
                var card = settable.FirstOrDefault(c => c.IsCode(id));
                if (card.ID == 0)
                    continue;
                if (!SetForOpponent(id, view.InHand(DarkMagicianId), view.MySpells.Any(c => c.IsFacedown() && c.IsCode(id))))
                    continue;
                Log(header, "SET", $"Set {CardName(id)}: interaction for the opponent's turn.");
                RememberSet(view);
                return card.SetSpellTrap();
            }

            return null;
        }

        private static bool IsBossMonster(int id) => id is QuintetMagician or TheDarkMagicians or EbonIllusionMagician or DarkMagicianId or PharaohsServant;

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
            if ((DuelPhase)header.CurrentPhase == DuelPhase.Main1 && state.CanBattlePhase && header.CurrentTurn > 1 &&
                view.MyMonsters.Any(c => c.IsFaceup() && c.IsAttack() && c.Attack > 0))
            {
                Log(header, "PHASE", "Main Phase 1 done, entering the Battle Phase.");
                return MainAction.ToBattlePhase;
            }
            Log(header, "PHASE", $"Ending the turn. Board: {string.Join("; ", view.MyField.Where(c => c.ID > 0).Select(c => CardName(c.ID) + (c.IsFacedown() ? " (set)" : "")))} | hand {view.Hand.Count}.");
            return MainAction.ToEndPhase;
        }

        #endregion
    }
}
