using BotTest.Game.AI.Planning;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Brains;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    /// <summary>
    /// Angelechy brain (TCG list, banlist TCG 19.10.2026).
    ///
    /// The engine is a toolbox rather than a fixed combo: three starters (Problem, Opposition, Opening to e4)
    /// and their accesses (Strategy Score, Terraforming, Destrier, Foolish Burial Goods -> Verdict / Disturbance)
    /// put Angelechy Synchros in the Spell &amp; Trap Zone, and every "placed" trigger (Bastion -> Shatranga ->
    /// Trap, Castellan -> send, Destrier -> Spell) extends the line. Instead of scripting openings, every Main
    /// Phase decision runs <see cref="AngelechyPlanner"/> on the current public state: it searches the reachable
    /// boards, compares them with stopping right now (cards kept for next turn, hand traps, sets) and executes
    /// the first step of the best line. The plan is rebuilt after every chain, so a negated starter, Droll, a
    /// removed piece or a lost Seneschal changes the line instead of breaking it.
    ///
    /// Information policy: only the opponent's public zones (field, GY, banishment), their hand size and their
    /// activations are read. Face-down opponent cards are masked; their hand and both Decks are never read.
    /// </summary>
    public sealed partial class AngelechyBotBrain : DeckBotBrain
    {
        private const int MaxIdleActionsPerTurn = 60;

        /// <summary>Which list this brain pilots (Advanced or Genesys): card counts and the Exosister model.</summary>
        private readonly AngelechyVariant _variant;

        private readonly AngelechyDecisionLog _log;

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
        private bool _lockLightEarthWind;   // Dominus Impulse activated from hand
        private bool _lockDarkWaterFire;    // Dominus Purge activated from hand
        private bool _sparkFromHand;
        private readonly Dictionary<string, int> _negatedStarters = new();

        /// <summary>
        /// Our monsters hit this turn by an opponent "negate its effects" card (Impermanence, Veiler, Chalice):
        /// slot -> card id. Omega did not mark Enlisted as disabled after Infinite Impermanence in the live test of
        /// 2026-11-14, so the planner kept planning its effect; the targets are read from the activating card.
        /// </summary>
        private readonly Dictionary<string, int> _negatedOwnMonsters = new();
        private static readonly HashSet<int> MonsterNegators = new() { 10045474, 97268402, 25789292 };

        // ---- Turn memory ----
        private int _turn = -1;
        private int _idleActions;
        private readonly HashSet<string> _used = new();
        private readonly Dictionary<string, int> _attempts = new();
        private readonly List<int> _graveAtTurnStart = new();
        private readonly List<int> _setThisTurn = new();
        private bool _searchLocked;
        private readonly BanishAttempts _banishes = new();
        private int[]? _beforeReplacement;
        private AngelechySearchPressure _pressure = new();
        private bool _potUsed;
        private int _responsesThisTurn;
        private readonly HashSet<string> _answeredActivations = new();
        private readonly List<string> _interruptionsThisTurn = new();
        private readonly OpponentModel _opponentModel;
        private readonly InterruptionTracker _tracker = new(OppName, id => IsAngelechy(id), OpponentKnowledge.SearchLocks);
        private string? _lastStepLabel;
        private bool _setPhaseLogged;
        private int _lastStalledMainPhase = -1;

        // ---- Current intent: the choices of the step being resolved ----
        private sealed class Intent
        {
            public StepKind? Kind;
            public int Card;
            public int Discard;
            public int Give;
            public int FieldChoice;
            public int Return;
            public Queue<int> Summons = new();
            public Queue<int> Places = new();
            public Queue<int> Searches = new();
            public Queue<int> Sends = new();
            public Queue<int> CostSends = new();
            public Queue<int> Materials = new();
            public List<int> PickedInGroup = new();
            public string Label = "";

            public static Intent From(PlanStep step) => new()
            {
                Kind = step.Kind, Card = step.Card, Discard = step.Discard, Give = step.Give, FieldChoice = step.FieldChoice,
                Return = step.Return, Summons = new Queue<int>(step.Summons), Places = new Queue<int>(step.Places),
                Searches = new Queue<int>(step.Searches), Sends = new Queue<int>(step.Sends), CostSends = new Queue<int>(step.CostSends),
                Materials = new Queue<int>(step.Materials), Label = step.Describe()
            };
        }

        private Intent _intent = new();

        /// <summary>What the bot is resolving outside a plan step (a chain response), for target prompts.</summary>
        private int _respondingWith;

        /// <summary>Slot of the opponent card our current response answers (kept until its target prompt).</summary>

        private static string Slot(DynamicCard card) => $"{card.CurrentCoordinates.Location}:{card.CurrentCoordinates.Sequence}";

        public AngelechyBotBrain(
            ICardEvaluator? cardEvaluator = null,
            IBoardEvaluator? boardEvaluator = null,
            IActionScorer? actionScorer = null,
            AngelechyVariant? variant = null)
            : base(cardEvaluator, boardEvaluator, actionScorer)
        {
            _variant = variant ?? AngelechyVariant.Advanced;
            // Genesys lists play the user's Genesys opponent lists (Labrynth Genesys: no Ash / Imperm).
            _opponentModel = new(_variant.Format == AngelechyVariant.Genesys.Format ? OpponentProfiles.ForGenesys : OpponentProfiles.For);
            _log = new AngelechyDecisionLog(_variant.Format == AngelechyVariant.Advanced.Format ? "" : "genesys-");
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
            public List<int> MyExtra = new();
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

            public DynamicCard FieldSpell => MySpells.FirstOrDefault(card => card.CurrentCoordinates.Sequence == 5 || card.HasType(CardType.Field) && card.IsFaceup() && IsFieldSpellId(card.ID));
            public IEnumerable<DynamicCard> PlacedPieces => MySpells.Where(card => card.IsFaceup() && card.CurrentCoordinates.Sequence < 5 && IsPiece(card.ID));
            public IEnumerable<DynamicCard> MySets => MySpells.Where(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5);
            public int FreeSpellZones => Math.Max(0, 5 - MySpells.Count(card => card.CurrentCoordinates.Sequence < 5));
            public int FreeMonsterZones => Math.Max(0, 5 - MyMonsters.Count(card => card.CurrentCoordinates.Sequence < 5));
            public bool InHand(int id) => Hand.Any(card => card.IsCode(id));
            public bool InMyGrave(int id) => MyGrave.Any(card => card.IsCode(id));
            public int SpellsInOppGrave => OppGrave.Count(card => card.HasType(CardType.Spell));
            public bool OppHasMainMonsterZoneMonster => OppMonsters.Any(card => card.CurrentCoordinates.Sequence < 5);
            public int AngelechyMonsterCardsOnField =>
                PlacedPieces.Count() + MyMonsters.Count(card => card.IsFaceup() && IsPiece(card.ID)) + OppMonsters.Count(card => card.IsFaceup() && IsPiece(card.ID));
        }

        private static bool IsFieldSpellId(int id) => id is Problem or EndgameProblem;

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
                MyExtra = (info.OwnSide.Extra ?? Array.Empty<int>()).Where(id => id > 0).ToList(),
                OppMonsters = (await field.GetCardsInLocation(CardLocation.MonsterZone, 1)).Select(Mask).ToList(),
                OppSpells = (await field.GetCardsInLocation(CardLocation.SpellZone, 1)).Select(Mask).ToList(),
                OppGrave = await field.GetCardsInLocation(CardLocation.Grave, 1),
                OppBanished = (await field.GetCardsInLocation(CardLocation.Removed, 1)).Select(Mask).ToList(),
                // Hidden zones: only their size is public.
                OppHandCount = info.EnemySide.Hand?.Length ?? 0,
                Attacker = info.EnemySide.HasBattlingMonster ? Mask(info.EnemySide.BattlingMonster) : default,
                Defender = info.OwnSide.HasBattlingMonster ? info.OwnSide.BattlingMonster : default,
                MyLp = info.OwnSide.LifePoints,
                OppLp = info.EnemySide.LifePoints
            };

            // The field summary reports opponent face-down cards as 0, like an empty zone: probe those zones.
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
                    // Empty zone: the API answers 404.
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

            var view = await BuildViewAsync();
            bool newTurn = header.CurrentTurn != _turn;

            if (header.CurrentTurn != _turn)
            {
                _turn = header.CurrentTurn;
                _idleActions = 0;
                _used.Clear();
                _veiled.Clear();
                _attempts.Clear();
                _setThisTurn.Clear();
                _searchLocked = false;
                _potUsed = false;
                _responsesThisTurn = 0;
                _answeredActivations.Clear();
                _interruptionsThisTurn.Clear();
                _intent = new Intent();
                _respondingWith = 0;
                _lastStepLabel = null;
                _setPhaseLogged = false;
                _graveAtTurnStart.Clear();
                _graveAtTurnStart.AddRange(view.MyGrave.Select(card => card.ID));
                _negatedOwnMonsters.Clear();
            }

            _veiled.RemoveWhere(key => !view.OppMonsters.Any(c => c.IsFaceup() && VeilerKey(c) == key));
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
            _lastOppPublic = new HashSet<int>();
            _lastOppFieldSlots = new Dictionary<string, int>();
            _lockLightEarthWind = false;
            _lockDarkWaterFire = false;
            _sparkFromHand = false;
            _lastStalledMainPhase = -1;
            _negatedStarters.Clear();
            _negatedOwnMonsters.Clear();
            _positions.Reset();
            _tracker.Reset();
            _pressure = new();
            _opponentModel.Reset();
            _turn = -1;
            _log.StartDuel($"{reason}; list {_variant.Name}, {_variant.Format}");
        }

        /// <summary>Matchup evidence, interruptions on our turn and the likely activator, from public zones only.</summary>
        private void ObserveOpponent(View view, BotStateHeader header, bool newTurn, bool atIdle)
        {
            var current = new HashSet<int>(view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID).Where(id => id > 0 && !IsAngelechy(id)));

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
                    Log(header, "MATCHUP", $"Identified {_matchup} from public cards: {string.Join(", ", best.Value.Select(OppName))}. " + _matchup switch
                    {
                        Matchup.SkyStriker => "Plan: keep a monster in their Main Monster Zone (Sky Striker Spells need it empty), watch Spells in their GY.",
                        Matchup.Lunalight => "Plan: stop the first Fusion; let pure extenders resolve; keep monsters in the Spell & Trap Zone.",
                        Matchup.WhiteForest => "Plan: stop Elzette / Astellar before the first Synchro; expect Skull Meister, D.D. Crow and Forbidden Chalice, no Ash.",
                        Matchup.Exosister => "Plan: every card leaving our GY lets a face-up Exosister Xyz; only do it when it is worth forcing.",
                        _ => ""
                    });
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
                MyHand = view.Hand.Select(card => card.ID).ToList(),
                AfterStep = _lastStepLabel
            });
            int resisted = _banishes.Observe(view.OppField, atIdle, events.Count > 0, newTurn);
            if (resisted > 0)
                Log(header, "REMOVAL", $"{OppName(resisted)} remained after banishment attempt. Avoid repeating against this target.");
            if (newTurn) _beforeReplacement = null;
            if (atIdle && _beforeReplacement != null)
            {
                bool gained = view.Hand.GroupBy(c => c.ID).Any(g => g.Count() > _beforeReplacement.Count(id => id == g.Key));
                Log(header, "SEARCH", gained ? "Likely replacement draw without a search selection. Replanning with actual hand." :
                    "No identifiable gain from possible replacement. Replanning without inferring a lock.");
                _beforeReplacement = null;
            }
            foreach (var e in events)
            {
                bool known = e.CardId > 0 && OpponentKnowledge.TryGet(e.CardId, out _);
                _interruptionsThisTurn.Add(e.CardId > 0 ? e.CardName : e.Describe());
                if (_lastStepLabel != null)
                {
                    string starter = _lastStepLabel.Split(' ')[0];
                    _negatedStarters[starter] = _negatedStarters.GetValueOrDefault(starter) + 1;
                }
                Log(header, "INTERRUPTED", $"Opponent used {e.Describe()} during our turn (last step: {_lastStepLabel ?? "none"}). Re-planning from the new state" +
                    (known || e.CardId <= 0 ? "." : " (card not in the bot's knowledge list)."));
            }
            _opponentModel.Observe(_matchup, view.OppHandCount,
                view.OppSpells.Count(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5),
                view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID), events);
            if (atIdle || IsOpponentTurn(header) && header.CurrentTurn > 1)
            {
                double previous = _pressure.AddPenalty;
                _pressure.Observe(header.CurrentTurn, atIdle, view.OppHandCount, view.OppGrave.Concat(view.OppBanished).ToArray());
                if (_pressure.AddPenalty > previous)
                    Log(header, "SEARCH", "Squeeze likely rewards non-draw adds. Searches remain legal, pricing one opposing draw per add.");
            }
            if (_tracker.FrustratedSearch is { } missed)
                Log(header, "SEARCH", $"No addition observed after {missed}. Replanning with searches available.");
            if (_tracker.SearchLocked && !_searchLocked)
            {
                _searchLocked = true;
                Log(header, "LOCK", $"Deck searches are dead for this turn: {_tracker.SearchLockReason}. Only placements, GY adds and summons remain.");
            }

            _lastOppPublic = current;

            var slots = new Dictionary<string, int>();
            _newOppCards = new List<DynamicCard>();
            foreach (var card in view.OppField.Where(card => card.ID > 0).Concat(view.OppGrave).Concat(view.OppBanished))
            {
                string slot = $"{card.CurrentCoordinates.Location}:{card.CurrentCoordinates.Sequence}";
                slots[slot] = card.ID;
                if (!_lastOppFieldSlots.TryGetValue(slot, out int previous) || previous != card.ID)
                    _newOppCards.Add(card);
            }
            _lastOppFieldSlots = slots;
        }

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
                    var mine = view.MyMonsters.FirstOrDefault(card => card.CurrentCoordinates.Location == target.Location && card.CurrentCoordinates.Sequence == target.Sequence &&
                        card.CurrentCoordinates.Controller == target.Controller);
                    if (mine.ID <= 0)
                        continue;
                    string slot = Slot(mine);
                    if (_negatedOwnMonsters.TryGetValue(slot, out int known) && known == mine.ID)
                        continue;
                    _negatedOwnMonsters[slot] = mine.ID;
                    Log(header, "NEGATED", $"{OppName(negator.ID)} targets our {Name(mine.ID)}: its effects are treated as negated for the rest of the turn.");
                }
            }
        }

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

        private static string Name(int id) => id <= 0 ? "a face-down card" : TryGetName(id, out var name) ? name : OppName(id);

        private static string OppName(int id) => OpponentKnowledge.NameOf(id);

        private string Describe(DynamicCard card)
        {
            var shown = IsMine(card) ? card : Mask(card);
            return shown.ID > 0 ? Name(shown.Alias != 0 && !IsAngelechy(shown.ID) && OpponentKnowledge.TryGet(shown.Alias, out _) ? shown.Alias : shown.ID) : "a face-down card";
        }

        private static int Key(int cardId, int effect) => cardId * 16 + effect;

        private static bool At(DynamicCard card, CardLocation location) => (card.CurrentCoordinates.Location & (int)location) != 0;

        private static bool OnSpellZone(DynamicCard card) => (card.CurrentCoordinates.Location & ((int)CardLocation.SpellZone | (int)CardLocation.FieldZone)) != 0;

        #endregion

        #region Planner bridge

        /// <summary>Builds the planner state from the public view plus our own hand, Extra Deck and turn memory.</summary>
        private Sim BuildSim(View view)
        {
            var sim = new Sim
            {
                Hand = view.Hand.Select(card => card.ID).ToList(),
                Grave = view.MyGrave.Select(card => card.ID).ToList(),
                Banished = view.MyBanished.Select(card => card.ID).ToList(),
                Placed = view.PlacedPieces.Select(card => card.ID).ToList(),
                Field = view.FieldSpell.ID is Problem or EndgameProblem && view.FieldSpell.IsFaceup() ? view.FieldSpell.ID : 0,
                Used = new HashSet<string>(_used),
                SearchLocked = _searchLocked,
                BanishInstead = _tracker.Shifter.Active(_turn),
                NoDraw = _potUsed
            };

            var startGrave = new List<int>(_graveAtTurnStart);
            foreach (int id in sim.Grave)
            {
                if (!startGrave.Remove(id))
                    sim.GraveSentThisTurn.Add(id);
            }

            var setsThisTurn = new List<int>(_setThisTurn);
            foreach (var set in view.MySets)
            {
                bool setNow = setsThisTurn.Remove(set.ID);
                sim.Sets.Add(new SimSet { Id = set.ID, Ready = !setNow });
            }

            foreach (var monster in view.MyMonsters.Where(card => card.ID > 0))
            {
                bool negated = IsNegated(monster);
                sim.Mons.Add(new SimMonster
                {
                    Id = monster.ID, Defense = monster.IsAttack() ? null : monster.Defense, LiveAttack = monster.Attack,
                    Negated = negated, FaceDown = monster.IsFacedown(),
                    // Seneschal's gifts are the negated Fairy Synchros; a monster negated by Impermanence is not one.
                    Temp = monster.IsDisabled() && IsFairySynchro(monster.ID) && !_negatedOwnMonsters.ContainsKey(Slot(monster)),
                    Emz = monster.CurrentCoordinates.Sequence >= 5,
                    Seq = monster.CurrentCoordinates.Sequence
                });
            }

            foreach (var pair in _variant.MainDeck)
            {
                int known = view.Hand.Count(card => card.IsCode(pair.Key)) + view.MySpells.Count(card => card.IsCode(pair.Key)) +
                    view.MyGrave.Count(card => card.IsCode(pair.Key)) + view.MyBanished.Count(card => card.IsCode(pair.Key)) +
                    view.MyMonsters.Count(card => card.IsCode(pair.Key));
                sim.Deck[pair.Key] = Math.Max(0, pair.Value - known);
            }

            foreach (int id in view.MyExtra)
                sim.Extra[id] = sim.Extra.GetValueOrDefault(id) + 1;

            var seneschal = view.OppMonsters.FirstOrDefault(card => card.IsFaceup() && card.IsCode(Seneschal));
            sim.SenOnOpp = seneschal.ID > 0;
            sim.SenColumn = sim.SenOnOpp ? Column(false, seneschal.CurrentCoordinates.Sequence) : -1;
            sim.SenInEmz = sim.SenOnOpp && seneschal.CurrentCoordinates.Sequence >= 5;
            sim.OppFreeZones = Enumerable.Range(0, 5).Where(seq => !view.OppMonsters.Any(card => card.CurrentCoordinates.Sequence == seq)).ToList();
            foreach (var card in view.OppField)
            {
                if (card.IsCode(Seneschal) && card.IsFaceup())
                    continue;
                bool monster = At(card, CardLocation.MonsterZone);
                if (!monster && card.CurrentCoordinates.Sequence == 5 && card.ID == 0)
                    continue;
                sim.Opp.Add(new OppTarget
                {
                    Value = card.IsDisabled() ? RemovalValue(card, view) * 0.5 : RemovalValue(card, view),
                    Id = card.ID, Def = card.Defense, AttackPosition = card.IsAttack(),
                    Disabled = card.IsDisabled(), Material = card.Overlays?.Length > 0,
                    Atk = monster && card.IsFaceup() ? card.Attack : 0,
                    Unaffected = AngelechyInteraction.Unaffected(card),
                    ReplacesSearch = AngelechyInteraction.ReplacesSearch(card),
                    AvoidBanish = _banishes.Avoid(card),
                    Monster = monster,
                    Emz = monster && card.CurrentCoordinates.Sequence >= 5,
                    SetSpellTrap = !monster && card.IsFacedown() && card.CurrentCoordinates.Sequence < 5,
                    Column = monster || card.CurrentCoordinates.Sequence < 5 ? Column(false, card.CurrentCoordinates.Sequence) : -1,
                    FaceUp = card.IsFaceup(),
                    Exo = monster && card.IsFaceup() && !card.IsDisabled() && OpponentKnowledge.ExosisterMainMonsters.Contains(card.ID)
                });
            }

            sim.OppGraveSpellTraps = view.OppGrave.Count(card => card.HasType(CardType.Spell) || card.HasType(CardType.Trap));
            if (_variant.DynamicExosisterModel)
            {
                sim.DynamicExo = true;
                sim.ExoTransformCost = ExosisterTransformCost(view, out _);
            }

            return sim;
        }

        private PlanContext BuildContext(View view, BotStateHeader header, bool opponentTurn)
        {
            var phase = (DuelPhase)header.CurrentPhase;
            return new PlanContext
            {
                Matchup = _matchup,
                OpponentTurn = opponentTurn,
                AllowHandE4 = opponentTurn && header.CurrentTurn == 1 && phase == DuelPhase.Standby && _wentFirst != true,
                CanAttackAfter = !opponentTurn && header.CurrentTurn > 1 && phase == DuelPhase.Main1,
                MyLp = view.MyLp, OppLp = view.OppLp,
                // Genesys: the transformation is simulated inside the planner (Sim.LeaveGrave) instead of a flat penalty.
                OppHandCount = view.OppHandCount,
                AddPenalty = opponentTurn ? 0 : _pressure.AddPenalty,
                ExosisterGyPenalty = _variant.DynamicExosisterModel ? 0 : ExosisterGyPenalty(view, header),
                SearchLocked = _searchLocked,
                NoDraw = _potUsed
            };
        }

        /// <summary>
        /// Exosister: a face-up Exosister main monster Xyz Summons at instant speed when a card leaves our GY.
        /// Forcing it is acceptable when we hold the answer to the Xyz (Endgame 4+ banish, Mourner, Hyperion).
        /// </summary>
        private double ExosisterGyPenalty(View view, BotStateHeader header)
        {
            int live = view.OppMonsters.Count(card => card.IsFaceup() && OpponentKnowledge.ExosisterMainMonsters.Contains(card.ID));
            if (live == 0)
                return 0;
            bool endgameBanish = view.FieldSpell.ID == EndgameProblem && view.PlacedPieces.Count() >= 4 && !_used.Contains("EG4");
            bool mourner = view.InHand(GhostMourner) && !_lockLightEarthWind && !_sparkFromHand;
            bool hyperion = view.MyMonsters.Any(card => card.IsFaceup() && card.IsCode(Hyperion) && !card.IsDisabled()) && view.MyGrave.Any(card => IsFairySynchro(card.ID));
            bool canAnswer = endgameBanish || mourner || hyperion;
            if (_variant.DynamicExosisterModel)
                canAnswer |= ExosisterAnswers(view).Count > 0;
            return canAnswer ? 0.5 : 1.8 * live;
        }

        /// <summary>
        /// Genesys answers to a fresh Exosister Xyz, from our own cards only: Ghost Ogre (destroys it when its
        /// on-summon effect activates), a ready set Verdict (negate), Snake-Eyes Doomed Dragon (2 pieces placed,
        /// no LIGHT/DARK lock: puts it in their S/T Zone), an unused Shatranga / Destrier banish on our field.
        /// </summary>
        private List<string> ExosisterAnswers(View view)
        {
            var answers = new List<string>();
            if (view.InHand(GhostOgre) && !_lockLightEarthWind) answers.Add("Ghost Ogre destroys it when its effect activates");
            if (view.MySets.Any(card => card.IsCode(Verdict) && !_setThisTurn.Contains(Verdict)) && !_used.Contains("VER1")) answers.Add("the set Verdict negates it");
            if (view.MyExtra.Contains(DoomedDragon) && view.PlacedPieces.Count() >= 2 && !_used.Contains("LDLOCK") &&
                !_lockDarkWaterFire && !_sparkFromHand) answers.Add("Doomed Dragon places it in their S/T Zone");
            foreach (var monster in view.MyMonsters.Where(card => card.IsFaceup() && !card.IsDisabled() && card.IsCode(Shatranga, Destrier)))
                if (!_used.Contains("EFF_" + monster.ID) && !_lockLightEarthWind) answers.Add($"{Name(monster.ID)} banishes it");
            if (view.MyMonsters.Any(card => card.IsFaceup() && card.IsCode(Hyperion) && !card.IsDisabled()) && view.MyGrave.Any(card => IsFairySynchro(card.ID))) answers.Add("Hyperion banishes it");
            return answers;
        }

        /// <summary>
        /// Genesys: value lost when one face-up Exosister becomes an Xyz (free body + its summon effect, e.g.
        /// Mikailis banishing from our GY). Answers we hold in hand / set lower it; removal done later in the
        /// line is counted by the planner itself (the Xyz stays a target worth banishing).
        /// </summary>
        private double ExosisterTransformCost(View view, out string why)
        {
            double cost = 2.5;
            var reasons = new List<string>();
            if (view.InHand(GhostOgre) && !_lockLightEarthWind) { cost -= 0.8; reasons.Add("Ghost Ogre in hand"); }
            if (view.MySets.Any(card => card.IsCode(Verdict)) && !_used.Contains("VER1")) { cost -= 0.5; reasons.Add("Verdict set"); }
            if (view.OppHandCount <= 1) { cost -= 0.3; reasons.Add("they have almost no cards to follow up"); }
            why = reasons.Count > 0 ? string.Join(", ", reasons) : "no answer in hand";
            return Math.Max(0.8, cost);
        }

        private PlanResult RunPlanner(View view, BotStateHeader header, bool opponentTurn, Func<PlanStep, bool>? filter = null) =>
            RunPlanner(view, header, opponentTurn, filter, out _, out _);

        private PlanResult RunPlanner(View view, BotStateHeader header, bool opponentTurn, Func<PlanStep, bool>? filter, out Sim sim, out PlanContext ctx)
        {
            sim = BuildSim(view);
            ctx = BuildContext(view, header, opponentTurn);
            if (_lockLightEarthWind || _lockDarkWaterFire || _sparkFromHand)
                ApplyAttributeLocks(sim);
            return AngelechyPlanner.Plan(sim, ctx, filter);
        }

        private const int RobustCandidates = 3;
        private const int RobustBudgetPerPlay = 3000;
        private const int RobustReplanBudget = 3000;

        /// <summary>
        /// Improvement 3: compare the best line of each first play with and without the interruption the opponent
        /// likely holds (OpponentModel), and pick the best expected value. Null when robust planning is off or the
        /// opponent likely holds nothing that matters (then the plain best line stands).
        /// </summary>
        private LineAssessment<Sim, PlanStep>? ChooseRobustLine(PlanResult plan, Sim root, PlanContext ctx, Func<PlanStep, bool>? filter, BotStateHeader header)
        {
            if (!_variant.RobustPlanning || ctx.OpponentTurn || plan.First == null)
                return null;
            var chances = _opponentModel.Chances();
            if (root.OppSetCount == 0 && (_opponentModel.ChanceAny() < 0.05 || chances.Count == 0))
                return null;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var candidates = AngelechyPlanner.Candidates(root, ctx, plan, RobustCandidates, RobustBudgetPerPlay, filter);
            if (candidates.Count == 0)
                return null;
            var adapter = new AngelechyRobustAdapter(ctx, RobustReplanBudget);
            var ranked = adapter.Rank(candidates, chances);
            watch.Stop();

            var best = ranked[0];
            Log(header, "ROBUST", $"{_opponentModel.Explain()}. " +
                string.Join(" | ", ranked.Select(a => a.Describe(step => step.Describe()))) +
                $" => {best.Line.Steps[0].Describe()} ({adapter.Replans} replans, {adapter.Nodes} nodes, {watch.ElapsedMilliseconds} ms)");
            return best;
        }

        /// <summary>Dominus from hand locks monster effects for the Duel: mark them as used in the model.</summary>
        private void ApplyAttributeLocks(Sim sim)
        {
            if (_lockLightEarthWind)
            {
                foreach (int id in new[] { Enlisted, Shatranga, Castellan, Bastion, Destrier, Hyperion, Legatia })
                    sim.Used.Add("EFF_" + id);
                sim.Used.Add("ENL_T");
            }
            if (_lockLightEarthWind || _sparkFromHand)
            {
                // Checkker / Planet Pathfinder are EARTH.
                sim.Used.Add("CHK1");
                sim.Used.Add("CHK2");
                sim.Used.Add("PF");
            }
            if (_lockDarkWaterFire)
            {
                sim.Used.Add("SEN_T");
                sim.Used.Add("EFF_" + Seneschal);
            }
            if (_lockDarkWaterFire || _sparkFromHand)
            {
                sim.Used.Add("EFF_" + CrystronPhoenix); // WATER
                sim.Used.Add("EFF_" + DoomedDragon);    // FIRE
            }
        }

        private string DescribePlan(PlanResult plan) =>
            plan.Steps.Count == 0 ? "(stop)" : string.Join(" -> ", plan.Steps.Select(step => step.Describe()));

        #endregion

        #region Opponent threat

        /// <summary>How much an opponent card matters (0 = ignore, 10 = must answer).</summary>
        private double ThreatOf(DynamicCard card, View view)
        {
            if (card.ID == 0)
            {
                bool inSpellZone = At(card, CardLocation.SpellZone);
                return inSpellZone ? 4.5 : 3.5;
            }

            if (IsPiece(card.ID))
                return 1.0; // one of ours given away (Opposition)

            int id = card.Alias != 0 && OpponentKnowledge.TryGet(card.Alias, out _) ? card.Alias : card.ID;
            double value;
            if (OpponentKnowledge.TryGet(id, out var info))
                value = info.Role == ThreatRole.HandTrap ? 3 : info.Value;
            else if (card.HasType(CardType.Monster))
                value = (card.IsExtraCard() ? 5.5 : 3.0) + Math.Min(3.0, card.Attack / 1000.0);
            else if (card.HasType(CardType.Field) || card.HasType(CardType.Continuous) || card.HasType(CardType.Equip))
                value = 5.0;
            else
                value = 3.5;

            switch (_matchup)
            {
                case Matchup.Exosister when OpponentKnowledge.ExosisterMainMonsters.Contains(id):
                    value += 1.5;
                    break;
                case Matchup.SkyStriker:
                    // Recycling pieces grow with every Spell in their GY.
                    if (id is 24010609 or 50005218 or 63288573)
                        value += Math.Min(2.0, view.SpellsInOppGrave * 0.4);
                    if (card.HasType(CardType.Link) && view.SpellsInOppGrave >= 3)
                        value += 1.0;
                    break;
            }

            if (card.IsDisabled())
                value -= 1.5;
            return Math.Max(0.1, value);
        }

        /// <summary>Value of banishing / removing this opponent card.</summary>
        private double RemovalValue(DynamicCard card, View view)
        {
            var shown = Mask(card);
            if (AngelechyInteraction.Unaffected(shown)) return 0;
            if (shown.ID > 0 && OpponentKnowledge.Untargetable(shown.ID, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells)))
                return 0.2; // Lady Labrynth while they control a Set card: cannot be targeted or destroyed
            double value = ThreatOf(shown, view);
            if (shown.IsFaceup() && shown.IsAttack() && At(shown, CardLocation.MonsterZone))
            {
                var attacks = view.OppMonsters.Where(c => c.IsFaceup() && c.IsAttack()).ToArray();
                var board = view.MyMonsters.Select(Planning.DefensiveSimulator.Ally).ToArray();
                int pressure = Planning.DefensiveSimulator.Incoming(attacks.Select(Planning.DefensiveSimulator.Enemy), board);
                int rest = Planning.DefensiveSimulator.Incoming(attacks.Where(c => Slot(c) != Slot(shown)).Select(Planning.DefensiveSimulator.Enemy), board);
                value += pressure >= view.MyLp && rest < view.MyLp ? 6 : (pressure - rest) / 2500.0;
            }
            return value;
        }

        #endregion
    }
}
