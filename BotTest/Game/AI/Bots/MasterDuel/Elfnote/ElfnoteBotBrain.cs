using BotTest.Game.AI.Brains;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Elfnote.ElfnoteCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Elfnote
{
    /// <summary>
    /// Ars Magna Elfnote brain (TCG Advanced).
    ///
    /// A long combo where the order changes the result: Lucina / Fortuna need the empty center zone, Regina's
    /// Deck summon needs to land in the center, Elfnote Power Patron's face-up lock and Strelitzia's effect stop
    /// every Link / Xyz, Theorealized Medius and Past Lull need a Power Patron / Elfnote card face-up first, and the
    /// Ars Magna searches only start when a monster is banished face-up while Theorealized Medius is on the field.
    /// Every Main Phase decision runs <see cref="ElfnotePlanner"/> (DFS over a simulator; each node is a stopping
    /// point), picks the first play against the interruptions the opponent likely holds
    /// (<see cref="RobustLineSelector"/> + <see cref="OpponentModel"/>), and executes it. Triggers of that play are
    /// answered from the same line; after the chain the plan is rebuilt from the real state, so a negated step,
    /// Droll or a removed card changes the line instead of breaking it.
    ///
    /// Information policy: only the opponent's public zones (field, GY, banishment), their hand size and their
    /// activations are read. Face-down opponent cards are masked; their hand and both Decks are never read.
    /// </summary>
    public sealed partial class ElfnoteBotBrain : DeckBotBrain
    {
        private const int MaxIdleActionsPerTurn = 70;

        private static readonly int[] HandTraps = { AshBlossom, AshBlossomAlt, GhostOgre, DrollAndLockBird, MulcharmyFuwalos, Nibiru };
        private static readonly HashSet<int> MonsterNegators = new() { 10045474, 97268402, 25789292 };

        private readonly ElfnoteVariant _variant;
        private readonly ElfnoteDecisionLog _log;

        // ---- Duel memory (public information only) ----
        private int _botPlayer = -1;
        private int _myController = -1;
        private int _lastTurnSeen = -1;
        private bool? _wentFirst;
        private bool _idleSeen;
        private Matchup _matchup = Matchup.Unknown;
        private readonly Dictionary<Matchup, HashSet<int>> _archetypeEvidence = new();
        private readonly HashSet<int> _opponentCardsSeen = new();
        private List<DynamicCard> _newOppCards = new();
        private Dictionary<string, int> _lastOppFieldSlots = new();

        // ---- Turn memory ----
        private int _turn = -1;
        private int _idleActions;
        private readonly HashSet<string> _used = new();
        private readonly Dictionary<string, int> _attempts = new();
        private bool _nsUsed;
        private bool _acroNsUsed;
        private bool _synchroOnlyLock;
        private bool _searchLocked;
        private int _responsesThisTurn;
        private readonly HashSet<string> _answeredActivations = new();
        private readonly Dictionary<string, int> _negatedOwnMonsters = new();
        private readonly OpponentModel _opponentModel = new();
        private readonly InterruptionTracker _tracker = new(NameOf, id => AllOwnCards.Contains(id), OpponentKnowledge.SearchLocks);
        private string? _lastStepLabel;
        private IdleCmdData _idleState = new();

        // ---- Current intent: the choices of the step being resolved ----
        private sealed class Intent
        {
            public StepKind? Kind;
            public int Card;
            public int Choice;
            public int Cost;
            public bool Option;
            public Queue<int> Summons = new();
            public Queue<int> Materials = new();
            public string Label = "";

            public static Intent From(PlanStep step) => new()
            {
                Kind = step.Kind, Card = step.Card, Choice = step.Choice, Cost = step.Cost, Option = step.Option,
                Summons = new Queue<int>(step.Summons), Materials = new Queue<int>(step.Materials), Label = step.Describe()
            };
        }

        private Intent _intent = new();

        /// <summary>Rest of the chosen line after the step being executed: its trigger steps answer the chain prompts.</summary>
        private readonly List<PlanStep> _line = new();

        /// <summary>Quick effect used on the opponent's turn (its prompts use these choices).</summary>
        private int _respondingWith;

        public ElfnoteBotBrain(
            ICardEvaluator? cardEvaluator = null,
            IBoardEvaluator? boardEvaluator = null,
            IActionScorer? actionScorer = null,
            ElfnoteVariant? variant = null)
            : base(cardEvaluator, boardEvaluator, actionScorer)
        {
            _variant = variant ?? ElfnoteVariant.Advanced;
            _log = new ElfnoteDecisionLog();
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        }

        #region Public view of the duel

        private sealed class View
        {
            public DynamicCard Attacker;
            public DynamicCard Defender;
            public List<DynamicCard> Hand = new();
            public List<DynamicCard> MyMonsters = new();
            public List<DynamicCard> MySpells = new();
            public List<DynamicCard> MyGrave = new();
            public List<DynamicCard> MyBanished = new();
            public List<DynamicCard> MyExtra = new();
            public List<DynamicCard> OppMonsters = new();
            public List<DynamicCard> OppSpells = new();
            public List<DynamicCard> OppGrave = new();
            public List<DynamicCard> OppBanished = new();
            public int OppHandCount;
            public int MyLp;
            public int OppLp;

            public IEnumerable<DynamicCard> OppField => OppMonsters.Concat(OppSpells);
            public IEnumerable<DynamicCard> OppPublic => OppField.Where(card => card.ID > 0).Concat(OppGrave).Concat(OppBanished);
            public IEnumerable<DynamicCard> MyField => MyMonsters.Concat(MySpells);
            public bool InHand(int id) => Hand.Any(c => OwnId(c) == id);
            public bool MonsterOnField(int id) => MyMonsters.Any(c => c.IsFaceup() && OwnId(c) == id);
            public bool ExtraAvailable(int id) => MyExtra.Any(c => OwnId(c) == id && c.IsFacedown());
            public int FreeMonsterZones => Math.Max(0, 5 - MyMonsters.Count(c => c.CurrentCoordinates.Sequence < 5));
            public int FreeSpellZones => Math.Max(0, 5 - MySpells.Count(c => c.CurrentCoordinates.Sequence < 5));
            public DynamicCard Center => MyMonsters.FirstOrDefault(c => c.CurrentCoordinates.Sequence == 2);
        }

        private async Task<View> BuildViewAsync()
        {
            var field = CurrentField;
            var info = await field.GetBotField();
            var view = new View
            {
                Hand = await field.GetCardsInLocation(CardLocation.Hand, 0),
                MyMonsters = await field.GetCardsInLocation(CardLocation.MonsterZone, 0),
                MySpells = await field.GetCardsInLocation(CardLocation.SpellZone, 0),
                MyGrave = await field.GetCardsInLocation(CardLocation.Grave, 0),
                MyBanished = await field.GetCardsInLocation(CardLocation.Removed, 0),
                OppMonsters = (await field.GetCardsInLocation(CardLocation.MonsterZone, 1)).Select(Mask).ToList(),
                OppSpells = (await field.GetCardsInLocation(CardLocation.SpellZone, 1)).Select(Mask).ToList(),
                OppGrave = await field.GetCardsInLocation(CardLocation.Grave, 1),
                OppBanished = (await field.GetCardsInLocation(CardLocation.Removed, 1)).Select(Mask).ToList(),
                OppHandCount = info.EnemySide.Hand?.Length ?? 0,
                Attacker = info.EnemySide.HasBattlingMonster ? Mask(info.EnemySide.BattlingMonster) : default,
                Defender = info.OwnSide.HasBattlingMonster ? info.OwnSide.BattlingMonster : default,
                MyLp = info.OwnSide.LifePoints,
                OppLp = info.EnemySide.LifePoints
            };
            try
            {
                view.MyExtra = await field.GetCardsInLocation(CardLocation.Extra, 0);
            }
            catch
            {
                view.MyExtra = (info.OwnSide.Extra ?? Array.Empty<int>()).Where(id => id > 0)
                    .Select(id => new DynamicCard { ID = id, Position = (int)CardPosition.FaceDown }).ToList();
            }

            await AddFaceDownCardsAsync(view.OppMonsters, info.EnemySide.MonsterZones, CardLocation.MonsterZone);
            await AddFaceDownCardsAsync(view.OppSpells, info.EnemySide.SpellZones, CardLocation.SpellZone);

            if (_myController < 0)
            {
                var own = view.Hand.Concat(view.MyMonsters).Concat(view.MyGrave).FirstOrDefault(card => card.ID > 0);
                if (own.ID > 0)
                    _myController = own.CurrentCoordinates.Controller;
            }
            return view;
        }

        private async Task AddFaceDownCardsAsync(List<DynamicCard> known, CardArray[]? zones, CardLocation location)
        {
            if (zones == null)
                return;
            for (int sequence = 0; sequence < zones.Length; sequence++)
            {
                if (zones[sequence].Cards?.Any(id => id > 0) == true || known.Any(card => card.CurrentCoordinates.Sequence == sequence))
                    continue;
                try
                {
                    var card = await CurrentField.GetBotFieldCard(1, (int)location, sequence);
                    if (card.Position != 0 && card.IsFacedown())
                        known.Add(Mask(card));
                }
                catch
                {
                    // empty zone: the API answers 404
                }
            }
        }

        /// <summary>Hides everything a player could not see on a face-down card.</summary>
        private static DynamicCard Mask(DynamicCard card)
        {
            if (!card.IsFacedown())
                return card;
            return new DynamicCard
            {
                ID = 0,
                Position = card.Position,
                CurrentCoordinates = card.CurrentCoordinates,
                Owner = card.Owner,
                Type = 0,
                ActionIndex = card.ActionIndex,
                ActionActivateIndex = card.ActionActivateIndex,
                Overlays = Array.Empty<int>()
            };
        }

        private bool IsMine(DynamicCard card)
        {
            if (_myController >= 0)
                return card.CurrentCoordinates.Controller == _myController;
            return _botPlayer >= 0 && card.CurrentCoordinates.Controller == _botPlayer;
        }

        /// <summary>Our card id: the printed id wins when it is ours (Omega fills Alias with unrelated ids); alt-art Ash maps to Ash.</summary>
        private static int OwnId(DynamicCard card)
        {
            if (card.ID == AshBlossomAlt)
                return AshBlossom;
            if (AllOwnCards.Contains(card.ID))
                return card.ID;
            return card.Alias != 0 && AllOwnCards.Contains(card.Alias) ? card.Alias : card.ID;
        }

        #endregion

        #region Turn bookkeeping

        private async Task<View> BeginDecisionAsync<TState>(DecisionContext<TState> context, CancellationToken ct)
        {
            await PrepareContextAsync(context, ct);
            var header = context.Header;
            if (header.CurrentTurn < _lastTurnSeen)
                ResetDuel("rematch / new duel");
            _lastTurnSeen = header.CurrentTurn;
            bool newTurn = header.CurrentTurn != _turn;
            if (newTurn)
            {
                _turn = header.CurrentTurn;
                _idleActions = 0;
                _used.Clear();
                _attempts.Clear();
                _nsUsed = false;
                _acroNsUsed = false;
                _synchroOnlyLock = false;
                _searchLocked = false;
                _responsesThisTurn = 0;
                _answeredActivations.Clear();
                _negatedOwnMonsters.Clear();
                _intent = new Intent();
                _line.Clear();
                _respondingWith = 0;
                _lastStepLabel = null;
            }

            var view = await BuildViewAsync();
            TrackNegatedMonsters(view, header);
            ObserveOpponent(view, header, newTurn, typeof(TState) == typeof(IdleCmdData));
            return view;
        }

        private void ResetDuel(string reason)
        {
            _botPlayer = -1;
            _wentFirst = null;
            _idleSeen = false;
            _matchup = Matchup.Unknown;
            _archetypeEvidence.Clear();
            _opponentCardsSeen.Clear();
            _lastOppFieldSlots = new Dictionary<string, int>();
            _negatedOwnMonsters.Clear();
            _positions.Reset();
            _tracker.Reset();
            _opponentModel.Reset();
            _turn = -1;
            _log.StartDuel($"{reason}; list {_variant.Name}, {_variant.Format}");
        }

        /// <summary>Matchup evidence, interruptions on our turn (shared tracker) and the opponent model, from public zones only.</summary>
        private void ObserveOpponent(View view, BotStateHeader header, bool newTurn, bool atIdle)
        {
            foreach (int id in view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID).Where(id => id > 0))
            {
                if (!_opponentCardsSeen.Add(id))
                    continue;
                var archetype = OpponentKnowledge.ArchetypeOf(id);
                if (archetype == Matchup.Unknown)
                    continue;
                if (!_archetypeEvidence.TryGetValue(archetype, out var set))
                    _archetypeEvidence[archetype] = set = new HashSet<int>();
                set.Add(id);
            }
            if (_matchup == Matchup.Unknown)
            {
                var best = _archetypeEvidence.OrderByDescending(pair => pair.Value.Count).FirstOrDefault();
                if (best.Value != null && best.Value.Count >= 2)
                {
                    _matchup = best.Key;
                    Log(header, "MATCHUP", $"Identified {_matchup} from public cards: {string.Join(", ", best.Value.Select(OpponentKnowledge.NameOf))}. " + _matchup switch
                    {
                        Matchup.SkyStriker => "Plan: their Ash / Nibiru / Droll / Impermanence: bait with the cheap searches, keep a monster in their way, hold Lucina's bounce for Engage targets.",
                        Matchup.Lunalight => "Plan: Fuwalos / Purulia / Ash on our turn (shorter lines when they hit), save Rhapsodia / Lucina for the first Fusion.",
                        Matchup.WhiteForest => "Plan: stop Elzette / Astellar before the first Synchro; expect Skull Meister, D.D. Crow and Forbidden Chalice, no Ash.",
                        _ => ""
                    });
                }
            }

            var events = _tracker.Observe(new InterruptionObservation
            {
                Turn = header.CurrentTurn,
                MyTurn = IsMyTurn(header),
                NewTurn = newTurn,
                AtIdle = atIdle,
                OppHandCount = view.OppHandCount,
                OppMonsters = view.OppMonsters,
                OppSpells = view.OppSpells,
                OurField = view.MyMonsters.Concat(view.MySpells),
                OppGrave = view.OppGrave,
                OppBanished = view.OppBanished,
                OpponentChained = OpponentChained(header),
                MyHand = view.Hand.Select(card => card.ID).ToList(),
                AfterStep = _lastStepLabel
            });
            foreach (var e in events)
            {
                bool known = e.CardId > 0 && OpponentKnowledge.TryGet(e.CardId, out _);
                Log(header, "INTERRUPTED", $"Opponent used {e.Describe()} during our turn (last step: {_lastStepLabel ?? "none"}). Re-planning from the new state" +
                    (known || e.CardId <= 0 ? "." : " (card not in the bot's knowledge list)."));
                _line.Clear();
            }
            _opponentModel.Observe(_matchup, view.OppHandCount,
                view.OppSpells.Count(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5),
                view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID), events);
            if (_tracker.SearchLocked && !_searchLocked)
            {
                _searchLocked = true;
                Log(header, "LOCK", $"Deck searches are dead for this turn: {_tracker.SearchLockReason}. Only summons from the Deck / GY and placements remain.");
            }

            var slots = new Dictionary<string, int>();
            _newOppCards = new List<DynamicCard>();
            foreach (var card in view.OppField.Where(card => card.ID > 0).Concat(view.OppGrave).Concat(view.OppBanished))
            {
                string slot = $"{card.CurrentCoordinates.Location}:{card.CurrentCoordinates.Sequence}:{card.ID}";
                slots[slot] = card.ID;
                if (!_lastOppFieldSlots.ContainsKey(slot))
                    _newOppCards.Add(card);
            }
            _lastOppFieldSlots = slots;
        }

        /// <summary>Monsters of ours hit by Impermanence / Veiler / Chalice: Omega does not always mark them as disabled.</summary>
        private void TrackNegatedMonsters(View view, BotStateHeader header)
        {
            foreach (var negator in view.OppField.Concat(view.OppGrave).Where(card => card.ID > 0 && MonsterNegators.Contains(card.ID)))
            {
                var targets = (negator.TargetCards ?? Array.Empty<CardCoordinate>())
                    .Concat(negator.CurrentChainTargets ?? Array.Empty<CardCoordinate>())
                    .Concat(negator.OwnTargets ?? Array.Empty<CardCoordinate>());
                foreach (var target in targets)
                {
                    if ((target.Location & (int)CardLocation.MonsterZone) == 0)
                        continue;
                    var mine = view.MyMonsters.FirstOrDefault(card => card.CurrentCoordinates.Location == target.Location &&
                        card.CurrentCoordinates.Sequence == target.Sequence && card.CurrentCoordinates.Controller == target.Controller);
                    if (mine.ID <= 0)
                        continue;
                    string slot = Slot(mine);
                    if (_negatedOwnMonsters.TryGetValue(slot, out int known) && known == mine.ID)
                        continue;
                    _negatedOwnMonsters[slot] = mine.ID;
                    Log(header, "NEGATED", $"{OpponentKnowledge.NameOf(negator.ID)} targets our {Name(mine)}: treated as negated for the rest of the turn.");
                }
            }
        }

        private static string Slot(DynamicCard card) => $"{card.CurrentCoordinates.Location}:{card.CurrentCoordinates.Sequence}";

        private bool IsNegated(DynamicCard monster) =>
            monster.IsDisabled() || _negatedOwnMonsters.TryGetValue(Slot(monster), out int id) && id == monster.ID;

        private bool IsMyTurn(BotStateHeader header) => _botPlayer >= 0 && header.CurrentPlayer == _botPlayer;
        private bool IsOpponentTurn(BotStateHeader header) => _botPlayer >= 0 && header.CurrentPlayer != _botPlayer;
        private bool OpponentChained(BotStateHeader header) => _botPlayer >= 0 && header.LastChainPlayer is 0 or 1 && header.LastChainPlayer != _botPlayer;

        private void EnsurePlayerIndex(BotStateHeader header)
        {
            if (_botPlayer >= 0)
                return;
            // A decision before our first IdleCmd happens on the opponent's turn: we are going second.
            _botPlayer = header.CurrentPlayer is 0 or 1 ? 1 - header.CurrentPlayer : 1;
            _wentFirst ??= false;
        }

        private void Log(BotStateHeader header, string category, string message) =>
            _log.Write(header.CurrentTurn, PhaseName(header.CurrentPhase), category, message);

        private static string PhaseName(int phase) => (DuelPhase)phase switch
        {
            DuelPhase.Draw => "Draw",
            DuelPhase.Standby => "Standby",
            DuelPhase.Main1 => "Main1",
            DuelPhase.Main2 => "Main2",
            DuelPhase.End => "End",
            _ => "Battle"
        };

        private static string Name(int id) => NameOf(id);
        private static string Name(DynamicCard card) => card.ID > 0 ? Name(OwnId(card)) : "a face-down card";
        private string Describe(DynamicCard card) => IsMine(card) ? Name(card) : Name(Mask(card));
        private static int Key(int cardId, int effect) => cardId * 16 + effect;

        #endregion

        #region Planner bridge

        private int RemainingInDeck(View view, int id)
        {
            int copies = _variant.MainDeck.GetValueOrDefault(id);
            int known = view.Hand.Concat(view.MyMonsters).Concat(view.MySpells).Concat(view.MyGrave).Concat(view.MyBanished)
                .Count(c => OwnId(c) == id) + view.MyExtra.Count(c => OwnId(c) == id && c.IsFaceup())
                + view.MyMonsters.Sum(c => (c.Overlays ?? Array.Empty<int>()).Count(o => o == id || (id == AshBlossom && o == AshBlossomAlt)));
            return Math.Max(0, copies - known);
        }

        /// <summary>The planner state from the public view plus our own hand, Extra Deck and turn memory.</summary>
        private Sim BuildSim(View view)
        {
            var sim = new Sim
            {
                Hand = view.Hand.Select(OwnId).ToList(),
                Grave = view.MyGrave.Select(OwnId).ToList(),
                Banished = view.MyBanished.Where(c => c.IsFaceup() || c.ID > 0).Select(OwnId).ToList(),
                Used = new HashSet<string>(_used),
                NsUsed = _nsUsed,
                AcroNsUsed = _acroNsUsed,
                SynchroOnlyLock = _synchroOnlyLock,
                SearchLocked = _searchLocked
            };
            foreach (var card in view.MySpells)
            {
                int id = OwnId(card);
                if (card.IsFacedown())
                {
                    sim.Sets.Add(id);
                    continue;
                }
                switch (id)
                {
                    case Rhapsodia: sim.Rhap = true; break;
                    case Citrinitas: sim.CitrinitasUp++; break;
                    case Acropolis: sim.AcropolisUp = true; break;
                    case Junoldo: sim.JunoldoScale = true; break;
                    default: sim.Sets.Add(id); break;
                }
            }
            foreach (var enemy in view.OppMonsters)
                sim.EnemyZone(enemy.CurrentCoordinates.Sequence, enemy.IsFaceup() ? enemy.LinkMarker : 0);
            foreach (var monster in view.MyMonsters.Where(c => c.ID > 0))
            {
                sim.Mons.Add(new SimMon
                {
                    Id = OwnId(monster),
                    Seq = monster.CurrentCoordinates.Sequence, Markers = monster.LinkMarker,
                    Negated = IsNegated(monster),
                    FaceDown = monster.IsFacedown(),
                    BanishOnLeave = OwnId(monster) == MediusThePure && _used.Contains("MED1") && view.MyMonsters.Count(c => OwnId(c) == MediusThePure) == 1
                });
            }
            foreach (int id in _variant.MainDeck.Keys)
                sim.Deck[id] = RemainingInDeck(view, id);
            foreach (var card in view.MyExtra.Where(c => c.IsFacedown() || !c.HasType(CardType.Pendulum)))
            {
                int id = OwnId(card);
                if (IsExtraMonster(id))
                    sim.Extra[id] = sim.Extra.GetValueOrDefault(id) + 1;
            }
            foreach (var card in view.OppField)
            {
                bool monster = (card.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) != 0;
                if (!monster && card.CurrentCoordinates.Sequence == 5 && card.ID == 0)
                    continue;
                double value = ThreatOf(card, view);
                if (card.IsDisabled()) value *= 0.5;
                sim.Opp.Add(new OppTarget
                {
                    Value = value,
                    Monster = monster, Seq = card.CurrentCoordinates.Sequence,
                    Markers = card.IsFaceup() ? card.LinkMarker : 0,
                    FaceUp = card.IsFaceup(),
                    Effect = card.ID == 0 || card.HasType(CardType.Effect) || !card.HasType(CardType.Monster),
                    Atk = monster && card.IsFaceup() ? card.Attack : 0
                });
            }
            return sim;
        }

        private PlanContext BuildContext(View view, BotStateHeader header) => new()
        {
            Matchup = _matchup,
            GoingFirst = _wentFirst != false,
            CanAttackAfter = header.CurrentTurn > 1 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1,
            OppLp = view.OppLp,
            SearchLocked = _searchLocked
        };

        private const int RobustCandidates = 4;
        private const int RobustBudgetPerPlay = 2500;
        private const int RobustReplanBudget = 2000;

        /// <summary>
        /// Compares the best line of each first play with and without the interruption the opponent likely holds,
        /// and ranks immediate and delayed responses, including interruptions on the recovery line. Null when robust planning is off or nothing they likely hold matters.
        /// </summary>
        private LineAssessment<Sim, PlanStep>? ChooseRobustLine(PlanResult plan, Sim root, PlanContext ctx, Func<PlanStep, bool>? filter, BotStateHeader header)
        {
            if (ctx.Expired || !_variant.RobustPlanning || plan.First == null)
                return null;
            var chances = _opponentModel.Chances();
            if (_opponentModel.ChanceAny() < 0.05 || chances.Count == 0)
                return null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var candidates = ElfnotePlanner.Candidates(root, ctx, plan, RobustCandidates, RobustBudgetPerPlay, filter);
            if (ctx.Expired || candidates.Count == 0)
                return null;
            var adapter = new ElfnoteRobustAdapter(ctx, RobustReplanBudget);
            var ranked = RobustLineSelector.Rank(adapter, candidates, chances);
            watch.Stop();
            if (ctx.Expired) return null;
            var best = ranked[0];
            Log(header, "ROBUST", $"{_opponentModel.Explain()}. " +
                string.Join(" | ", ranked.Select(a => a.Describe(step => step.Describe()))) +
                $" => {best.Line.Steps[0].Describe()} ({adapter.Replans} replans, {adapter.Nodes} nodes, {watch.ElapsedMilliseconds} ms)");
            return best;
        }

        #endregion

        #region Opponent threat

        /// <summary>How much an opponent card matters (0 = ignore, 10 = must answer).</summary>
        private double ThreatOf(DynamicCard card, View view)
        {
            var shown = Mask(card);
            if (shown.ID == 0)
                return (card.CurrentCoordinates.Location & (int)CardLocation.SpellZone) != 0 ? 4.0 : 3.5;
            int id = shown.Alias != 0 && OpponentKnowledge.TryGet(shown.Alias, out _) ? shown.Alias : shown.ID;
            double value;
            if (OpponentKnowledge.TryGet(id, out var info))
                value = info.Role == ThreatRole.HandTrap ? 3 : info.Value;
            else if (shown.HasType(CardType.Monster))
                value = (shown.IsExtraCard() ? 5.5 : 3.0) + Math.Min(2.0, shown.Attack / 1500.0);
            else if (shown.HasType(CardType.Field) || shown.HasType(CardType.Continuous) || shown.HasType(CardType.Equip))
                value = 4.5;
            else
                value = 3.0;
            if (_matchup == Matchup.SkyStriker && shown.HasType(CardType.Link) && view.OppGrave.Count(c => c.HasType(CardType.Spell)) >= 3)
                value += 1.0;
            if (shown.IsDisabled())
                value -= 1.5;
            return Math.Max(0.1, value);
        }

        private double OppFieldThreat(View view) => view.OppField.Sum(card => ThreatOf(card, view));

        private double OpponentFieldAttack(View view) =>
            Planning.DefensiveSimulator.Visible(view.OppMonsters, view.MyMonsters);

        #endregion
    }
}
