using BotTest.Game.AI.Planning;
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
        /// <summary>Minimum gain over stopping for the bot to commit another card this turn.</summary>
        private const double ContinueMargin = 0.15;

        private readonly Planning.PositionPlanner _positions = new();
        private IdleCmdResponse? PositionAction(IdleCmdData state, View view, BotStateHeader header, bool finishing) =>
            _positions.Choose(header, state, view.MyMonsters, view.OppMonsters, view.MyLp, view.OppLp,
                (a, target) => TradeScore(a, target, view), (card, board) =>
                Planning.PositionPlanner.Pair(card, board, view.MyExtra),
                reason => Log(header, "POSITION", reason), finishing);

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
            _idleState = state;
            if (!_idleSeen)
            {
                _idleSeen = true;
                _wentFirst = header.CurrentTurn <= 1;
            }
            _intent = new Intent();
            _respondingWith = 0;
            _line.Clear();

            if (_idleActions < MaxIdleActionsPerTurn && PositionAction(state, view, header, false) is { } setup)
                return setup;
            if (++_idleActions > MaxIdleActionsPerTurn)
            {
                Log(header, "SAFETY", "Idle action cap reached, leaving the Main Phase.");
                return LeaveMainPhase(state, view, header);
            }
            if (_idleActions == 1)
                LogTurnStart(view, header);

            // Only the first move must be offered now. Later summons can become legal after a cost or trigger.
            var offered = SummonFilter(state.SummonableCards, state.SpecialSummonableCards);
            var excluded = new HashSet<string>();
            long deadline = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                Func<PlanStep, bool> filter = step => offered(step) && !excluded.Contains(StepKey(step));
                var root = BuildSim(view);
                var ctx = BuildContext(view, header);
                ctx.Deadline = deadline;
                var plan = ElfnotePlanner.Plan(root.Clone(), ctx, filter);
                var first = plan.First;
                double lineValue = plan.BestScore;
                List<PlanStep> lineSteps = plan.Steps;
                var robust = ChooseRobustLine(plan, root, ctx, filter, header);
                if (robust != null)
                {
                    first = robust.Line.Steps[0];
                    lineValue = robust.RobustValue;
                    lineSteps = robust.Line.Steps.ToList();
                }
                if (first == null || lineValue - plan.StopScore <= ContinueMargin * (1 - _tracker.Recovery / 3.0))
                {
                    LogStop(plan, view, header);
                    break;
                }
                if (StepKinds.IsTrigger(first.Kind))
                {
                    // Only reachable when the state still carries a trigger: nothing to do at idle.
                    excluded.Add(StepKey(first));
                    continue;
                }


                if (header.CurrentTurn > 1 && first.Kind == StepKind.NormalSummon && lineSteps.Count == 1)
                {
                    var normal = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => c.IsCode(first.Card));
                    var safe = Planning.DefensiveSimulator.SaferSet(state.MonsterSetableCards, normal, view.OppMonsters, view.MyMonsters, view.MyLp);
                    if (safe.ID > 0)
                    {
                        _nsUsed = true;
                        Log(header, "DEFENSE", $"Set {Name(safe.ID)} instead of exposing lethal damage in attack position.");
                        return safe.SetMonster();
                    }
                }
                var action = MapStep(first, state, view);
                string key = StepKey(first);
                if (action == null)
                {
                    Log(header, "SKIP", $"Planned step '{first.Describe()}' has no matching legal action; re-planning without it.");
                    excluded.Add(key);
                    continue;
                }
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
                _line.AddRange(lineSteps.Skip(1).TakeWhile(step => StepKinds.IsTrigger(step.Kind)));
                MarkStepUsed(first, view);
                if ((first.Tags & StepTags.DeckSearch) != 0 || first.Kind is StepKind.LucinaSearch or StepKind.Terminus or StepKind.CitrinitasSearch
                    || first.Kind == StepKind.ArsBanish && first.Card != ArsDivision || first.Kind == StepKind.TheoSummon && first.Choice != 0)
                    _tracker.ExpectSearch(first.Describe(), view.Hand.Select(card => card.ID).ToList());
                if (first.Kind == StepKind.Typhoon)
                    _tracker.ExpectOpponentRemoval();
                Log(header, "PLAN", $"stop {plan.StopScore:0.0} vs line {plan.BestScore:0.0} ({plan.Nodes} nodes): {Describe(plan.Steps)}");
                if (robust != null && robust.Line.Steps.Count > 0 && robust.Line.Steps[0].Describe() != plan.First?.Describe())
                    Log(header, "PLAN", $"robust line (expected {robust.RobustValue:0.0}): {Describe(robust.Line.Steps)}");
                Log(header, "PLAY", first.Describe() + PlayReason(first));
                return action.Value;
            }

            var housekeeping = Housekeeping(state, view, header);
            if (housekeeping.HasValue)
                return housekeeping.Value;
            if (!_nsUsed && header.CurrentTurn > 1)
            {
                var blocker = Planning.BattleDamage.EmergencySet(state.MonsterSetableCards, view.Hand, view.OppMonsters, view.MyMonsters, view.MyLp);
                if (blocker.ID > 0)
                {
                    _nsUsed = true;
                    Log(header, "SET", $"Defend with {Name(blocker.ID)}.");
                    return blocker.SetMonster();
                }
            }
            return LeaveMainPhase(state, view, header);
        }

        private static string StepKey(PlanStep step) => $"{step.Kind}:{step.Card}:{step.Choice}";

        private static string Describe(IEnumerable<PlanStep> steps)
        {
            var list = steps.ToList();
            return list.Count == 0 ? "(stop)" : string.Join(" -> ", list.Select(s => s.Describe()));
        }

        private static string PlayReason(PlanStep step) => step.Kind switch
        {
            StepKind.SummonProc => " (free summon to the center zone)",
            StepKind.LucinaSearch => " (Lucina's search: cheap bait for a hand trap before the engine pieces)",
            StepKind.NormalSummon when step.Card == ElfnotePatron => " (Level 1 Tuner for the Synchro; it searches when used as material)",
            StepKind.NormalSummon when step.Card == MediusThePure => " (Medius: Power Patron from the Deck)",
            StepKind.Synchro => " (Synchro Summon; material triggers follow)",
            StepKind.Link => " (Link Summon; banished Ars Magna return)",
            StepKind.PastLull => " (Medius from the Deck, the opponent cannot respond to the summon)",
            StepKind.TheoSummon => " (Theorealized Medius waits for a face-up banish)",
            _ => ""
        };

        private void LogTurnStart(View view, BotStateHeader header)
        {
            Log(header, "TURN", $"Own turn {(_wentFirst == true ? "(went first)" : "(went second)")} | LP {view.MyLp} vs {view.OppLp} | hand: {string.Join("; ", view.Hand.Select(Name))} | " +
                $"field: {string.Join(", ", view.MyField.Where(c => c.ID > 0).Select(Name))} | opp field {view.OppField.Count()} card(s), opp hand {view.OppHandCount} | matchup {_matchup} | {_opponentModel.Explain()}");
        }

        private void LogStop(PlanResult plan, View view, BotStateHeader header)
        {
            if (plan.First == null)
            {
                Log(header, "STOP", $"No line improves the board (stop value {plan.StopScore:0.0}). Keeping: {string.Join(", ", view.Hand.Select(Name))}.");
                return;
            }
            Log(header, "STOP", $"Best continuation '{Describe(plan.Steps)}' reaches {plan.BestScore:0.0} vs {plan.StopScore:0.0} for stopping: not worth the cards it spends.");
        }

        /// <summary>Marks the once-per-turn keys of the step about to run (the planner reads them back).</summary>
        private void MarkStepUsed(PlanStep step, View view)
        {
            switch (step.Kind)
            {
                case StepKind.SummonProc: _used.Add("PROC" + step.Card); break;
                case StepKind.NormalSummon:
                    if (_nsUsed && step.Card == MediusThePure) _acroNsUsed = true; else _nsUsed = true;
                    break;
                case StepKind.LucinaSearch: _used.Add("LUC0"); break;
                case StepKind.FortunaPlace: _used.Add("FOR0"); break;
                case StepKind.ReginaHand: _used.Add("REG0"); break;
                case StepKind.PatronSynchro: _used.Add("PAT0"); break;
                case StepKind.StrelitziaRevive: _used.Add("STR0"); _synchroOnlyLock = true; break;
                case StepKind.JunePride: _used.Add("JP0"); break;
                case StepKind.Rhapsodia: _used.Add("RHA0"); break;
                case StepKind.TheoSummon: _used.Add("THEO0"); break;
                case StepKind.MediusGrave: _used.Add("MED1"); break;
                case StepKind.PastLull: _used.Add("LULL"); break;
                case StepKind.Terminus: _used.Add("TERM"); break;
                case StepKind.CitrinitasSearch: _used.Add("CIT"); break;
                case StepKind.ArsBanish: _used.Add("ARS" + step.Card); break;
                case StepKind.Pluto: _used.Add("PLU"); break;
            }
        }

        /// <summary>Once-per-turn keys of a trigger we activate.</summary>
        private void MarkTriggerUsed(StepKind kind, int card)
        {
            switch (kind)
            {
                case StepKind.TMedius: _used.Add("MED0"); break;
                case StepKind.TReginaCenter: _used.Add("REG1"); break;
                case StepKind.TPatronMaterial: _used.Add("PAT1"); break;
                case StepKind.TReginaMaterial: _used.Add("REG2"); break;
                case StepKind.TPurification: _used.Add("PUR0"); break;
                case StepKind.TTheoBanish: _used.Add("THEO1"); break;
                case StepKind.TArsReturn: _used.Add("ARSR" + card); break;
                case StepKind.TLittleKnight: _used.Add("SPL0"); break;
                case StepKind.TJunoldo: _used.Add("JUN0"); break;
            }
        }

        #region Step -> legal action

        internal static Func<PlanStep, bool> SummonFilter(DynamicCard[]? normal, DynamicCard[]? special)
        {
            var ns = (normal ?? Array.Empty<DynamicCard>()).Select(OwnId).ToHashSet();
            var ss = (special ?? Array.Empty<DynamicCard>()).Select(OwnId).ToHashSet();
            return step => step.Kind switch
            {
                StepKind.NormalSummon => ns.Contains(step.Card),
                StepKind.SummonProc or StepKind.Synchro or StepKind.Link or StepKind.Xyz => ss.Contains(step.Card),
                _ => true
            };
        }

        private IdleCmdResponse? MapStep(PlanStep step, IdleCmdData state, View view)
        {
            DynamicCard card;
            switch (step.Kind)
            {
                case StepKind.SummonProc:
                case StepKind.Synchro:
                case StepKind.Link:
                case StepKind.Xyz:
                {
                    var target = (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => OwnId(c) == step.Card);
                    return target.ID > 0 ? target.SpecialSummon() : null;
                }
                case StepKind.NormalSummon:
                {
                    var summon = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => OwnId(c) == step.Card);
                    return summon.ID > 0 ? summon.NormalSummon() : null;
                }
                case StepKind.LucinaSearch:
                    return Find(state, Lucina, CardLocation.MonsterZone, 0, out card) ? Activate(card, Lucina, 0) : null;
                case StepKind.FortunaPlace:
                    return Find(state, Fortuna, CardLocation.MonsterZone, 0, out card) ? Activate(card, Fortuna, 0) : null;
                case StepKind.ReginaHand:
                    return Find(state, Regina, CardLocation.Hand, 0, out card) ? Activate(card, Regina, 0) : null;
                case StepKind.PatronSynchro:
                    return Find(state, ElfnotePatron, CardLocation.MonsterZone, 0, out card) ? Activate(card, ElfnotePatron, 0) : null;
                case StepKind.StrelitziaRevive:
                    return Find(state, Strelitzia, CardLocation.MonsterZone, 0, out card) ? Activate(card, Strelitzia, 0) : null;
                case StepKind.JunePride:
                    return Find(state, JunePride, CardLocation.MonsterZone, 0, out card) ? Activate(card, JunePride, 0) : null;
                case StepKind.Rhapsodia:
                    return Find(state, Rhapsodia, CardLocation.SpellZone, 0, out card) ? Activate(card, Rhapsodia, 0) : null;
                case StepKind.TheoSummon:
                    return Find(state, TheorealizedMedius, CardLocation.Hand, 0, out card) ? Activate(card, TheorealizedMedius, 0) : null;
                case StepKind.MediusGrave:
                    if (Find(state, MediusThePure, CardLocation.Grave, 1, out card))
                        return Activate(card, MediusThePure, 1);
                    return null;
                case StepKind.PastLull:
                    return Find(state, PastLull, CardLocation.Hand, 0, out card) ? Activate(card, PastLull, 0) : null;
                case StepKind.Terminus:
                    return Find(state, Terminus, CardLocation.Hand, 0, out card) ? Activate(card, Terminus, 0) : null;
                case StepKind.Acropolis:
                    return Find(state, Acropolis, CardLocation.Hand, -1, out card) ? Activate(card, Acropolis, -1) : null;
                case StepKind.CitrinitasActivate:
                    return Find(state, Citrinitas, CardLocation.Hand, -1, out card) ? Activate(card, Citrinitas, -1) : null;
                case StepKind.CitrinitasSearch:
                    return Find(state, Citrinitas, CardLocation.SpellZone, 1, out card) ? Activate(card, Citrinitas, 1) : null;
                case StepKind.ArsBanish:
                    return Find(state, step.Card, CardLocation.Hand, 0, out card) ? Activate(card, step.Card, 0) : null;
                case StepKind.Pluto:
                    return Find(state, Pluto, CardLocation.MonsterZone, 0, out card) ? Activate(card, Pluto, 0) : null;
                case StepKind.JunoldoScale:
                    return Find(state, Junoldo, CardLocation.Hand, -1, out card) ? Activate(card, Junoldo, -1) : null;
                case StepKind.Typhoon:
                    return Find(state, Typhoon, CardLocation.Hand | CardLocation.SpellZone, -1, out card) ? Activate(card, Typhoon, -1) : null;
            }
            return null;
        }

        private IdleCmdResponse Activate(DynamicCard card, int cardId, int effect)
        {
            int index = ValidActionIndex(card, cardId, effect);
            if (index >= 0)
                return (MainAction.Activate, (ushort)index);
            return card.MainActivateFromIndex();
        }

        /// <summary>
        /// Omega keeps stale entries in a card's activation list (an entry of another card, or an old one). An entry is
        /// trusted only when its description belongs to this card (or is generic) and matches the global description
        /// list at that action index. 1160 (Pendulum scale) only belongs to a Pendulum card.
        /// </summary>
        private int ValidActionIndex(DynamicCard card, int cardId, int effect)
        {
            var descriptions = _idleState.ActivableDescriptions ?? Array.Empty<int>();
            int found = -1;
            foreach (var entry in card.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>())
            {
                int k = entry.ActionIndex, d = entry.ActionDescription;
                if (d == 1160 && !card.HasType(CardType.Pendulum))
                    continue;
                bool belongs = effect >= 0 ? d == Key(cardId, effect) : d == 0 || d / 16 == cardId || d < 10000;
                bool consistent = descriptions.Length == 0 || (k >= 0 && k < descriptions.Length && descriptions[k] == d);
                if (belongs && consistent)
                    found = k;
            }
            return found;
        }

        private bool Find(IdleCmdData state, int cardId, CardLocation location, int effect, out DynamicCard card)
        {
            card = default;
            foreach (var candidate in state.ActivableCards ?? Array.Empty<DynamicCard>())
            {
                if (OwnId(candidate) != cardId)
                    continue;
                if (location != CardLocation.None && (candidate.CurrentCoordinates.Location & (int)location) == 0)
                    continue;
                if (ValidActionIndex(candidate, cardId, effect) < 0)
                    continue;
                card = candidate;
                return true;
            }
            return false;
        }

        #endregion

        #region Housekeeping and phase changes

        private IdleCmdResponse? Housekeeping(IdleCmdData state, View view, BotStateHeader header)
        {
            if (view.FreeSpellZones > 0)
            {
                var settable = state.SpellSetableCards ?? Array.Empty<DynamicCard>();
                foreach (int id in new[] { InfiniteImpermanence, Typhoon })
                {
                    var card = settable.FirstOrDefault(c => OwnId(c) == id);
                    if (card.ID == 0)
                        continue;
                    // Impermanence in hand works only while we control no cards in the S/T Zone: Set it instead.
                    Log(header, "SET", $"Set {Name(id)} for the opponent's turn.");
                    return card.SetSpellTrap();
                }
            }
            Log(header, "BOARD", $"End board: {string.Join("; ", view.MyField.Where(c => c.ID > 0).Select(c => Name(c) + (c.CurrentCoordinates.Sequence == 2 && (c.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) != 0 ? " (center)" : "")))} | hand: {string.Join("; ", view.Hand.Select(Name))}.");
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
            Log(header, "PHASE", $"Ending the turn. Hand {view.Hand.Count}.");
            return MainAction.ToEndPhase;
        }

        #endregion
    }
}
