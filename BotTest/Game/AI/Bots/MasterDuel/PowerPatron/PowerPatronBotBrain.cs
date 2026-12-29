using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using BotTest.Game.AI.Brains;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    /// <summary>
    /// Power Patron Ars Magna Artmage brain.
    ///
    /// Engine order (see <see cref="PowerPatronPlanner"/>): every engine converges on the first effect of
    /// Medius the Pure (Special Summon Nervedo from the Deck). From there the Power Patron Pendulum chain runs:
    ///   Nervedo -> Non-Finito by procedure (discard a S/T, tribute Nervedo) -> Nervedo face-up in ED summons Jupredo,
    ///   Non-Finito Sets Impasto -> Beyond the Pendulum (Medius + Jupredo) searches a Pendulum, Jupredo searches
    ///   Terminus. With one scale already available, Beyond completes the pair -> Pendulum
    ///   Summon the face-up Nervedo / Jupredo -> Gustav Max -> Gustav Rocket; Vidolium revives Nervedo and searches
    ///   Theorealized Medius, Junoldo draws; Nervedo makes Nerva; Theorealized Medius / the Ars Magna finish.
    /// Ars Magna (Finite -> Corruption -> Citrinitas -> Medius), Terminus, Vandalism, Past Lull and Pendulum Treasure
    /// are ways into that connection point; Artmage Power Patron + an Artmage, and Treasure -> Nervedo -> Artmage
    /// Power Patron -> Artmage Diactorus, are the routes that survive without it.
    ///
    /// At every Main Phase decision the brain scores the legal actions Omega offers (Omega only lists what is
    /// legal, so costs, once-per-turn limits and locks are respected by construction) and adds the route bonus of
    /// the current plan. Interruptions seen on our turn trigger a re-plan from the legal actions that are left.
    ///
    /// Information policy: only the opponent's field, GY, banishment, hand size and activations are read. Face-down
    /// cards are masked, the opponent's hand and both Decks are never read.
    /// </summary>
    public sealed partial class PowerPatronBotBrain : DeckBotBrain
    {
        private const int MaxIdleActionsPerTurn = 60;

        private static readonly int[] HandTraps = { AshBlossom, AshBlossomAlt, GhostOgre, DrollAndLockBird, MulcharmyFuwalos };
        private static readonly HashSet<int> ArtmageCards = new() { Graflare, Finmel, ArtmagePowerPatron, Nervedo, Acropolis, Vandalism, Citrinitas, Impasto, NonFinito, ArtmageDiactorus };
        private static readonly HashSet<int> ArtmageMonsters = new() { Graflare, Finmel, ArtmagePowerPatron, Nervedo, NonFinito, ArtmageDiactorus };
        private static readonly HashSet<int> PatronCards = new() { ArtmagePowerPatron, Vidolium, Nervedo, Jupredo, Junoldo, TheorealizedMedius, Terminus, Nerva, Junora, PurificationPowerPatron, Mediclius };
        private static readonly HashSet<int> PatronPendulums = new() { Vidolium, Nervedo, Jupredo, Junoldo };
        private static readonly HashSet<int> DoomZOrElfnote = new() { Jupredo, Junoldo, Citrinitas, DoomZBreakDiactorus, Graflareio };
        private static readonly HashSet<int> ArsMagnaMonsters = new() { ArsFinite, ArsDivision, ArsCorruption };
        private static readonly HashSet<int> PatronLinks = new() { PurificationPowerPatron, Mediclius };

        private readonly PowerPatronVariant _variant;
        private readonly PowerPatronDecisionLog _log;
        private static readonly HashSet<int> OwnCards = PowerPatronVariant.AllOwnCards;

        // ---- Duel memory (public information only) ----
        private int _botPlayer = -1;
        private int _myController = -1;
        private int _lastTurnSeen = -1;
        private bool? _wentFirst;
        private bool _idleSeen;
        private Matchup _matchup = Matchup.Unknown;
        private readonly Dictionary<Matchup, HashSet<int>> _archetypeEvidence = new();
        private readonly HashSet<int> _opponentCardsSeen = new();
        private HashSet<int> _lastOppPublic = new();
        private List<DynamicCard> _newOppCards = new();
        private Dictionary<string, int> _lastOppFieldSlots = new();

        // ---- Turn memory ----
        private int _turn = -1;
        private int _idleActions;
        private readonly HashSet<int> _usedEffects = new();
        private readonly Dictionary<int, int> _attempts = new();
        private bool _normalSummonUsed;
        private readonly Planning.SummonTracker _summons = new();
        private readonly List<string> _interruptionsThisTurn = new();
        private readonly OpponentModel _opponentModel = new();
        private readonly InterruptionTracker _tracker = new(OpponentKnowledge.NameOf, knownSearchLocks: OpponentKnowledge.SearchLocks);
        private bool _searchLocked;
        private bool _summonPunished;
        private bool _mediusConnectionBroken;
        private bool _beyondLock;              // Beyond the Pendulum searched: no monster effects until we Pendulum Summon
        private bool _pendulumSummoned;
        private bool _patronFusionLock;        // Artmage Power Patron face-up: only Fusion from the Extra Deck
        private bool _acropolisLock;           // Acropolis searched: only Artmage / Medius the Pure / Extra Deck summons
        private int _responsesThisTurn;
        private readonly HashSet<string> _answeredActivations = new();
        private RoutePlan? _plan;
        private string _lastPlanRoute = "";
        private int _summonTarget;             // Extra Deck monster we are summoning (material choice)
        private int _announceWanted;           // Acropolis declaration

        private enum Pending
        {
            None,
            MediusTrigger,
            MediusGrave,
            NervedoTrigger,
            JupredoSearch,
            JunoldoAdd,
            VidoliumEffect,
            VidoliumSearch,
            Treasure,
            Terminus,
            NonFinitoSet,
            NonFinitoFusion,
            BeyondSearch,
            PatronFusion,
            PatronSearch,
            TheoMediusSearch,
            TheoMediusBanish,
            ArsSearch,
            ArsSummon,
            CitrinitasSearch,
            Acropolis,
            GraflareSet,
            Removal,
            Interruption,
            PendulumSummon,
            Material,
            PastLull,
            Vandalism,
            Junoldo,
            Discard
        }

        private Pending _pending;
        /// <summary>Contexts of our triggers on the current chain, in activation order (they resolve last-first).</summary>
        private readonly List<Pending> _chainPendings = new();
        private int _pendingCard;
        private DynamicCard _plannedAttackTarget;
        private bool _hasPlannedAttackTarget;

        public PowerPatronBotBrain(
            ICardEvaluator? cardEvaluator = null,
            IBoardEvaluator? boardEvaluator = null,
            IActionScorer? actionScorer = null,
            PowerPatronVariant? variant = null)
            : base(cardEvaluator, boardEvaluator, actionScorer)
        {
            _variant = variant ?? PowerPatronVariant.Advanced;
            _log = new PowerPatronDecisionLog(_variant.LogPrefix);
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

            public int CountKnown(int id) =>
                Hand.Count(c => c.IsCode(id)) + MyMonsters.Count(c => c.IsCode(id)) + MySpells.Count(c => c.IsCode(id)) +
                MyGrave.Count(c => c.IsCode(id)) + MyBanished.Count(c => c.IsCode(id)) + MyExtra.Count(c => c.IsCode(id) && c.IsFaceup() && c.HasType(CardType.Pendulum)) +
                MyMonsters.Sum(c => (c.Overlays ?? Array.Empty<int>()).Count(o => o == id));

            public bool InHand(int id) => Hand.Any(c => c.IsCode(id));
            public bool OnMyField(int id) => MyField.Any(c => c.IsCode(id) && c.IsFaceup());
            public bool MonsterOnField(int id) => MyMonsters.Any(c => c.IsCode(id) && c.IsFaceup());
            public bool InMyGrave(int id) => MyGrave.Any(c => c.IsCode(id));
            public bool FaceUpInExtra(int id) => MyExtra.Any(c => c.IsCode(id) && c.IsFaceup());
            public bool ExtraAvailable(int id) => MyExtra.Any(c => c.IsCode(id) && c.IsFacedown());
            public int FreeMonsterZones => Math.Max(0, 5 - MyMonsters.Count(c => c.CurrentCoordinates.Sequence < 5));
            public int FreeSpellZones => Math.Max(0, 5 - MySpells.Count(c => c.CurrentCoordinates.Sequence < 5));
            public int DistinctTypes => MyMonsters.Where(c => c.IsFaceup() && c.Race != 0).Select(c => c.Race).Distinct().Count();
            public bool ControlArtmageCard => MyField.Any(c => c.IsFaceup() && c.IsCode(ArtmageCards));
            public bool ControlArtmageMonster => MyMonsters.Any(c => c.IsFaceup() && c.IsCode(ArtmageMonsters));
            public bool ControlPatronCard => MyField.Any(c => c.IsFaceup() && c.IsCode(PatronCards));
            public bool ControlDoomZOrElfnote => MyField.Any(c => c.IsFaceup() && c.IsCode(DoomZOrElfnote));
            public bool ControlPatronLink => MyMonsters.Any(c => c.IsFaceup() && c.IsCode(PatronLinks));
            public bool HasFieldSpell => MySpells.Any(c => c.IsFaceup() && c.HasType(CardType.Field)) || OppSpells.Any(c => c.IsFaceup() && c.HasType(CardType.Field));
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
                view.MyExtra = new List<DynamicCard>();
            }

            await AddFaceDownCardsAsync(view.OppMonsters, info.EnemySide.MonsterZones, CardLocation.MonsterZone);
            await AddFaceDownCardsAsync(view.OppSpells, info.EnemySide.SpellZones, CardLocation.SpellZone);

            if (_myController < 0)
            {
                var own = view.Hand.Concat(view.MyMonsters).Concat(view.MyGrave).FirstOrDefault(card => card.ID > 0);
                if (own.ID > 0)
                    _myController = own.CurrentCoordinates.Controller;
            }

            _patronFusionLock = view.MonsterOnField(ArtmagePowerPatron);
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

            if (header.CurrentTurn != _turn)
            {
                _turn = header.CurrentTurn;
                _idleActions = 0;
                _usedEffects.Clear();
                _attempts.Clear();
                _normalSummonUsed = false;

                _interruptionsThisTurn.Clear();
                _searchLocked = false;
                _summonPunished = false;
                _mediusConnectionBroken = false;
                _beyondLock = false;
                _pendulumSummoned = false;
                _acropolisLock = false;
                _responsesThisTurn = 0;
                _answeredActivations.Clear();
                _pending = Pending.None;
                _plan = null;
                _lastPlanRoute = "";
            }

            var view = await BuildViewAsync();
            _summons.Observe(view.MyMonsters, newTurn);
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
            _lastOppPublic = new HashSet<int>();
            _lastOppFieldSlots = new Dictionary<string, int>();
            _positions.Reset();
            _tracker.Reset();
            _opponentModel.Reset();
            _turn = -1;
            _log.StartDuel($"{reason}; list {_variant.Name}, {_variant.Format}");
        }

        /// <summary>Matchup evidence + interruptions on our turn, from the opponent's public zones only.</summary>
        private void ObserveOpponent(View view, BotStateHeader header, bool newTurn, bool atIdle)
        {
            var current = new HashSet<int>(view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID).Where(id => id > 0));

            foreach (int id in current)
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
                    Log(header, "MATCHUP", $"Identified {_matchup} from public cards: {string.Join(", ", best.Value.Select(OpponentKnowledge.NameOf))}.");
                }
            }

            // Any opponent activation on our turn, known card or not (shared detector, public zones only).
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
                MyHand = view.Hand.Select(card => card.ID).ToList()
            });
            foreach (var e in events)
            {
                bool known = OpponentKnowledge.TryGet(e.CardId, out _);
                _interruptionsThisTurn.Add(e.CardId > 0 ? e.CardName : e.Describe());
                if (OpponentKnowledge.SummonPunishers.Contains(e.CardId))
                    _summonPunished = true;
                Log(header, "INTERRUPTED", $"Opponent used {e.Describe()} during our turn. Re-planning from the legal actions left" +
                    (_tracker.SearchLocked ? " (searches are dead now)." : _summonPunished ? " (each further summon feeds them a draw: shortening the line)." : ".") +
                    (known || e.CardId <= 0 ? "" : " (card not in the bot's knowledge list)"));
                _plan = null;
            }
            _opponentModel.Observe(_matchup, view.OppHandCount,
                view.OppSpells.Count(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5),
                view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID), events);
            if (_tracker.SearchLocked && !_searchLocked)
            {
                _searchLocked = true;
                Log(header, "LOCK", $"Deck searches are dead for this turn: {_tracker.SearchLockReason}.");
                _plan = null;
            }

            _lastOppPublic = current;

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

        private bool IsMyTurn(BotStateHeader header) => _botPlayer >= 0 && header.CurrentPlayer == _botPlayer;
        private bool IsOpponentTurn(BotStateHeader header) => _botPlayer >= 0 && header.CurrentPlayer != _botPlayer;
        private bool OpponentChained(BotStateHeader header) => _botPlayer >= 0 && header.LastChainPlayer is 0 or 1 && header.LastChainPlayer != _botPlayer;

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

        private static string Name(int id) => PowerPatronNames.Of(id);
        private static string Name(DynamicCard card) => card.ID > 0 ? Name(OwnId(card)) : "a face-down card";

        /// <summary>
        /// Our card id. Omega fills Alias with unrelated ids on some cards (seen live: a Medius reported with an
        /// Artmage alias), so the printed ID wins whenever it is one of ours; the alt-art Ash maps to Ash.
        /// </summary>
        private static int OwnId(DynamicCard card)
        {
            if (card.ID == AshBlossomAlt)
                return AshBlossom;
            if (OwnCards.Contains(card.ID))
                return card.ID;
            return card.Alias != 0 && OwnCards.Contains(card.Alias) ? card.Alias : card.ID;
        }
        private string Describe(DynamicCard card) => IsMine(card) ? Name(card) : Name(Mask(card));

        private static int Key(int cardId, int effect) => cardId * 16 + effect;
        private bool Used(int cardId, int effect) => _usedEffects.Contains(Key(cardId, effect));
        private void MarkUsed(int cardId, int effect) => _usedEffects.Add(Key(cardId, effect));

        #endregion

        #region Deck knowledge / planning

        private int RemainingInDeck(View view, int id)
        {
            int copies = _variant.MainDeck.GetValueOrDefault(id);
            if (id == AshBlossom)
                return Math.Max(0, copies - view.CountKnown(AshBlossom) - view.CountKnown(AshBlossomAlt));
            return Math.Max(0, copies - view.CountKnown(id));
        }

        private static bool GustavReady(View v) => v.MyMonsters.Any(c => c.IsCode(GustavRocket) && c.IsFaceup() && !c.IsDisabled() && c.Overlays?.Length > 0);
        private bool ImpastoReady(View v) => !Used(Impasto, 0) && v.MySpells.Any(c => c.IsCode(Impasto) && c.IsFacedown()) &&
            v.MyMonsters.Any(c => c.IsFaceup() && c.IsCode(NonFinito, ArtmageDiactorus, Nerva));
        private bool NibiruCovered(View v) => GustavReady(v) || ImpastoReady(v);

        private PlanInput BuildPlanInput(View view, BotStateHeader header)
        {
            var input = new PlanInput
            {
                Hand = view.Hand.Select(OwnId).ToList(),
                NormalSummonAvailable = !_normalSummonUsed,
                Summons = _summons.Count, ImpastoReady = ImpastoReady(view), GustavReady = GustavReady(view),
                NervedoUp = view.MonsterOnField(Nervedo), JupredoUp = view.MonsterOnField(Jupredo),
                NonFinitoUp = view.MonsterOnField(NonFinito), BeyondUp = view.MonsterOnField(BeyondThePendulum),
                NervedoExtra = view.MyExtra.Any(c => c.IsFaceup() && c.IsCode(Nervedo)),
                JupredoExtra = view.MyExtra.Any(c => c.IsFaceup() && c.IsCode(Jupredo)),
                Low = view.MySpells.Any(c => c.IsFaceup() && c.IsCode(Nervedo, Jupredo, Junoldo)),
                High = view.MySpells.Any(c => c.IsFaceup() && c.IsCode(Vidolium)), PendulumUsed = _pendulumSummoned,
                MediusOnField = view.MonsterOnField(MediusThePure),
                CoreInProgress = Used(MediusThePure, 0) && (view.MonsterOnField(Nervedo) || view.MonsterOnField(NonFinito) || view.MyExtra.Any(c => c.IsFaceup() && c.IsCode(PatronPendulums))),
                ControlArtmageCard = view.ControlArtmageCard,
                ControlDoomZOrElfnote = view.ControlDoomZOrElfnote,
                SearchLocked = _searchLocked,
                SummonPunished = _summonPunished,
                GoingFirst = _wentFirst != false,
                Lp = view.MyLp, OppLp = view.OppLp, OppBlocker = view.OppMonsters.Count > 0,
                NervedoScale = view.MySpells.Any(c => c.IsCode(Nervedo) && c.IsFaceup() && !c.IsDisabled())
            };
            foreach (int id in _variant.MainDeck.Keys)
                input.Deck[id] = RemainingInDeck(view, id);
            foreach (int id in _variant.ExtraDeck.Keys)
                if (view.ExtraAvailable(id))
                    input.ExtraAvailable.Add(id);
            foreach (int key in _usedEffects)
                input.Used.Add($"{key / 16}:{key % 16}");
            if (_mediusConnectionBroken)
                input.Used.Add($"{MediusThePure}:0");
            return input;
        }

        private string _plannedState = "";
        private RoutePlan CurrentPlan(View view, BotStateHeader header)
        {
            var input = BuildPlanInput(view, header);
            string position = input.Signature();
            if (_plan == null || position != _plannedState)
            {
                _plannedState = position;
                // Improvement 3: on our turn, compare the routes against the interruptions they likely hold.
                var chances = _variant.RobustPlanning && IsMyTurn(header) && _opponentModel.ChanceAny() >= 0.05
                    ? _opponentModel.Chances()
                    : null;
                _plan = PowerPatronPlanner.Plan(input, chances);
                if (_plan.RobustLog.Length > 0)
                    Log(header, "ROBUST", $"{_opponentModel.Explain()}. {_plan.RobustLog} => {_plan.Route}");
            }
            string signature = _plan.Route.ToString();
            if (signature != _lastPlanRoute)
            {
                _lastPlanRoute = signature;
                Log(header, "PLAN", _plan.Describe() + " | considered: " +
                    string.Join("; ", _plan.Considered.OrderByDescending(o => o.Value).Take(4).Select(o => $"{o.Route} {o.Value:0.0}")));
            }
            return _plan;
        }

        /// <summary>
        /// Exosister risk: while a main-deck Exosister monster is face-up and not negated, any card moved out of a GY
        /// lets it Xyz Summon at instant speed.
        /// </summary>
        private static bool ExosisterGraveTrigger(View view) =>
            view.OppMonsters.Any(card => card.IsFaceup() && !card.IsDisabled() && OpponentKnowledge.ExosisterMainMonsters.Contains(card.ID));

        #endregion
    }
}
