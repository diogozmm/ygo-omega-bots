using BotTest.Game.AI.Brains;
using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls.DmgCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    /// <summary>
    /// "Dark Magician Girls Genesys" brain. Midrange Fusion deck: on our turn the planner (<see cref="DmgPlanner"/>)
    /// searches the best reachable board from the public state and the first step is chosen against the
    /// interruptions the opponent likely holds (shared <see cref="BotTest.Game.AI.Planning.RobustLineSelector"/>); the
    /// bot re-plans at every Main Phase prompt, so a negated card or a bad excavation changes the line. On the
    /// opponent's turn the chain logic spends Talisman / Kiwi / Kuriboh - Multiply! / Pharaoh's Servant /
    /// Dark Magic Expanded / Navigation where the threat is worth it.
    ///
    /// Information policy: the brain reads the opponent's field, GY, banishment, hand size and activations only.
    /// Face-down cards are masked; their hand and both Decks are never read (our Deck is counted from the list).
    /// </summary>
    public sealed partial class DmgBotBrain : DeckBotBrain
    {
        private const int MaxIdleActionsPerTurn = 45;

        private readonly DmgVariant _variant;
        private readonly DeckDecisionLog _log;
        private static readonly HashSet<int> OriginalCards = new(DmgVariant.Genesys.MainDeck.Keys.Concat(DmgVariant.Genesys.ExtraDeck.Keys).Concat(DmgVariant.Genesys.SideDeck.Keys));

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
        /// <summary>The user's Genesys lists (Exosister: 3 Dimension Shifter, 3 Forbidden Chalice).</summary>
        private readonly OpponentModel _opponentModel = new(OpponentProfiles.ForGenesys);
        private readonly HashSet<int> OwnCards;
        private readonly InterruptionTracker _tracker;
        // ---- Turn memory ----
        private int _turn = -1;
        private int _idleActions;
        private readonly HashSet<string> _used = new();
        private readonly Dictionary<string, int> _attempts = new();
        private bool _normalSummonUsed;
        private bool _searchLocked;
        private int _responsesThisTurn;
        private readonly HashSet<string> _answeredActivations = new();
        private readonly List<string> _interruptionsThisTurn = new();
        /// <summary>Opponent cards that negated / answered a step of ours this turn.</summary>
        private string? _lastStepLabel;
        private readonly HashSet<int> _setThisTurn = new();
        private int _karmaelUsedTurn = -1;
        private readonly ShifterWindow _shifter = new();

        internal sealed class ShifterWindow
        {
            private int _lastActivation = -10, _inGrave, _onField;
            public bool Active(int turn) => turn >= _lastActivation && turn <= _lastActivation + 1;

            public void Observe(int turn, int grave, int field, bool handActivation)
            {
                // A copy staying in the GY does not renew its effect. Exclude copies
                // moving there from the field (e.g. summoned by our Curtain).
                int fromField = Math.Max(0, _onField - field);
                if (handActivation || grave > _inGrave + fromField && _inGrave == 0)
                    _lastActivation = turn;
                _inGrave = grave;
                _onField = field;
            }

            public void Reset() { _lastActivation = -10; _inGrave = _onField = 0; }
        }

        /// <summary>The step being executed: its prompts are answered from it.</summary>
        private PlanStep? _intent;
        /// <summary>The chain response being executed (Talisman reveal, Kiwi, Multiply ...).</summary>
        private int _respondingWith;
        private DynamicCard _plannedAttackTarget;
        private bool _hasPlannedAttackTarget;

        public DmgBotBrain(
            ICardEvaluator? cardEvaluator = null,
            IBoardEvaluator? boardEvaluator = null,
            IActionScorer? actionScorer = null,
            DmgVariant? variant = null)
            : base(cardEvaluator, boardEvaluator, actionScorer)
        {
            OpponentKnowledge.RegisterNames(Names);
            _variant = variant ?? DmgVariant.Genesys;
            OwnCards = new(_variant.MainDeck.Keys.Concat(_variant.ExtraDeck.Keys).Concat(_variant.SideDeck.Keys));
            _log = new DeckDecisionLog("DarkMagicianGirls", "DMG", _variant.Name, _variant.LogPrefix);
            _tracker = new InterruptionTracker(OpponentKnowledge.NameOf, id => OwnCards.Contains(id), OpponentKnowledge.SearchLocks);
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        }

        #region Public view of the duel

        private sealed class View
        {
            public List<DynamicCard> Hand = new();
            public int[] MyExtra = Array.Empty<int>();
            public List<DynamicCard> MyMonsters = new();
            public List<DynamicCard> MySpells = new();
            public List<DynamicCard> MyGrave = new();
            public List<DynamicCard> MyBanished = new();
            public List<DynamicCard> OppMonsters = new();
            public List<DynamicCard> OppSpells = new();
            public List<DynamicCard> OppGrave = new();
            public List<DynamicCard> OppBanished = new();
            public int OppHandCount;
            public DynamicCard Defender;
            public DynamicCard Attacker;
            public bool UnderAttack;
            public int MyLp;
            public int OppLp;

            public IEnumerable<DynamicCard> OppField => OppMonsters.Concat(OppSpells);
            public IEnumerable<DynamicCard> OppPublic => OppField.Where(card => card.ID > 0).Concat(OppGrave).Concat(OppBanished);
            public IEnumerable<DynamicCard> MyField => MyMonsters.Concat(MySpells);
            public bool InHand(int id) => Hand.Any(card => card.IsCode(id));
            public bool OnMyField(int id) => MyField.Any(card => card.IsCode(id) && card.IsFaceup());
            public int FreeMonsterZones => Math.Max(0, 5 - MyMonsters.Count(card => card.CurrentCoordinates.Sequence < 5));
            public bool DmOnField => MyMonsters.Any(card => card.IsFaceup() && card.IsCode(DarkMagicianId, PharaohsServant));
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
                MyExtra = info.OwnSide.Extra ?? Array.Empty<int>(),
                UnderAttack = info.OwnSide.UnderAttack,
                Defender = info.OwnSide.HasBattlingMonster ? info.OwnSide.BattlingMonster : default,
                Attacker = info.EnemySide.HasBattlingMonster ? Mask(info.EnemySide.BattlingMonster) : default,
                MyLp = info.OwnSide.LifePoints,
                OppLp = info.EnemySide.LifePoints,
            };
            // Face-down opponent cards come as 0 in the summary: probe those zones (identity masked right away).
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
            bool newTurn = header.CurrentTurn != _turn;
            if (newTurn)
            {
                _turn = header.CurrentTurn;
                _idleActions = 0;
                _used.Clear();
                _attempts.Clear();
                _normalSummonUsed = false;
                _searchLocked = false;
                _responsesThisTurn = 0;
                _answeredActivations.Clear();
                _interruptionsThisTurn.Clear();
                _setThisTurn.Clear();
                _respondingWith = 0;
                _curtainLocked.Clear();
                _expectedPick = null;
                _intent = null;
                _lastStepLabel = null;
            }

            var view = await BuildViewAsync();
            ObserveOpponent(view, header, newTurn, typeof(TState) == typeof(IdleCmdData));
            return view;
        }

        private void ResetDuel(string reason)
        {
            _botPlayer = -1;
            _myController = -1;
            _wentFirst = null;
            _idleSeen = false;
            _matchup = Matchup.Unknown;
            _archetypeEvidence.Clear();
            _opponentCardsSeen.Clear();
            _lastOppFieldSlots = new Dictionary<string, int>();
            _positions.Reset();
            _tracker.Reset();
            _opponentModel.Reset();
            _turn = -1;
            _karmaelUsedTurn = -1;
            _shifter.Reset();
            _log.StartDuel($"{reason}; list {_variant.Name}, {_variant.Format}, {_variant.TotalPoints}/{_variant.GenesysCap} points");
        }

        /// <summary>Matchup evidence, interruptions on our turn (shared tracker) and the opponent model. Public cards only.</summary>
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
                    Log(header, "MATCHUP", $"Identified {_matchup} from public cards: {string.Join(", ", best.Value.Select(OpponentKnowledge.NameOf))}.");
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
                _interruptionsThisTurn.Add(e.CardId > 0 ? e.CardName : e.Describe());
                if (e.CardId == OppKarmael)
                    _karmaelUsedTurn = header.CurrentTurn;
                Log(header, "INTERRUPTED", $"Opponent used {e.Describe()} during our turn (after: {_lastStepLabel ?? "nothing yet"}). Re-planning from the new state" +
                    (_tracker.SearchLocked ? "; Deck searches are dead this turn." : "."));
            }
            foreach (int id in _tracker.TakeGrantedSummons())
                Log(header, "OPP-SUMMON", $"They Special Summoned {OpponentKnowledge.NameOf(id)} through our Dark Magical Curtain: their pick, not an interruption" +
                    (id == OppDimensionShifter ? " (summoned, its hand effect is not active: GY plans stay on)." : "."));
            _shifter.Observe(header.CurrentTurn, view.OppGrave.Count(c => c.IsCode(OppDimensionShifter)),
                view.OppMonsters.Count(c => c.IsFaceup() && c.IsCode(OppDimensionShifter)),
                events.Any(e => e.CardId == OppDimensionShifter && e.Source == InterruptionSource.Hand));

            // Dimension Shifter needs THEIR GY empty: once it holds a card, no copy left in their hand can be used.
            int oppGraveCount = view.OppGrave.Count;
            _opponentModel.Unusable = id => id == OppDimensionShifter && oppGraveCount > 0;
            _opponentModel.Observe(_matchup, view.OppHandCount,
                view.OppSpells.Count(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5),
                view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID), events);
            if (_tracker.SearchLocked && !_searchLocked)
            {
                _searchLocked = true;
                Log(header, "LOCK", $"Deck searches are dead for this turn: {_tracker.SearchLockReason}.");
            }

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

        private bool IsMyTurn(BotStateHeader header) => _botPlayer >= 0 && header.CurrentPlayer == _botPlayer;

        private bool IsOpponentTurn(BotStateHeader header) => _botPlayer >= 0 && header.CurrentPlayer != _botPlayer;

        private bool OpponentChained(BotStateHeader header) => _botPlayer >= 0 && header.LastChainPlayer is 0 or 1 && header.LastChainPlayer != _botPlayer;

        private void EnsurePlayerIndex(BotStateHeader header)
        {
            if (_botPlayer >= 0)
                return;
            // A decision before our first IdleCmd happens on the opponent's turn (we are going second).
            _botPlayer = header.CurrentPlayer is 0 or 1 ? 1 - header.CurrentPlayer : 1;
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

        private static string CardName(int id) => OriginalCards.Contains(id) ? Name(id) : OpponentKnowledge.NameOf(id);

        private string Describe(DynamicCard card)
        {
            var shown = IsMine(card) ? card : Mask(card);
            return shown.ID > 0 ? CardName(shown.Alias != 0 && (OwnCards.Contains(shown.Alias) || OpponentKnowledge.TryGet(shown.Alias, out _)) ? shown.Alias : shown.ID) : "a face-down card";
        }

        private static int Key(int cardId, int effect) => cardId * 16 + effect;

        #endregion

        #region Opponent cards the brain reasons about (all public once on the field / chain)

        private const int OppKarmael = 77675029, OppMagnifica = 59242457, OppMikailis = 42741437, OppReturnia = 197042,
            OppDimensionShifter = 91800273, OppGibrine = 5530780, OppKaspitell = 78135071, OppAsophiel = 41524885;

        /// <summary>How much an opponent card on the field matters (0 = ignore, 10 = must answer). Public information only.</summary>
        private double ThreatOf(DynamicCard card)
        {
            if (card.ID == 0)
            {
                bool inSpellZone = (card.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0;
                return inSpellZone ? 4.0 : 3.5;
            }
            if (card.HasType(CardType.Token))
                return 1.0;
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

            if (_matchup == Matchup.Exosister || OpponentKnowledge.ArchetypeOf(id) == Matchup.Exosister)
            {
                if (OpponentKnowledge.ExosisterMainMonsters.Contains(id)) value += 1.5; // it becomes a quick Xyz
                if (id == OppKarmael && card.Overlays?.Length > 0) value += 1.5;
                if (id == OppMagnifica) value += 1.0;
            }
            if (card.IsDisabled())
                value -= 1.5;
            return Math.Max(0.1, value);
        }

        /// <summary>The opponent's public cards as planner targets.</summary>
        private List<OppCard> OppCards(View view, BotStateHeader header)
        {
            var list = new List<OppCard>();
            bool theyHaveASet = OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells);
            foreach (var card in view.OppMonsters.Concat(view.OppSpells))
            {
                if ((card.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0 && card.CurrentCoordinates.Sequence > 5)
                    continue; // Pendulum zones are not used in Genesys
                int id = card.ID;
                bool monster = (card.CurrentCoordinates.Location & (byte)CardLocation.MonsterZone) != 0;
                list.Add(new OppCard
                {
                    Id = id,
                    Name = Describe(card),
                    Value = ThreatOf(card),
                    Monster = monster,
                    FaceUp = card.IsFaceup(),
                    Atk = card.IsFaceup() ? card.Attack : 0,
                    Def = card.IsFaceup() ? card.Defense : 1500,
                    Disabled = card.IsDisabled(), HasMaterial = card.Overlays?.Length > 0,
                    AttackPos = card.IsAttack(),
                    ImmuneDestroyEffect = OpponentKnowledge.IndestructibleByEffects(card, view.OppMonsters, view.OppSpells),
                    Untargetable = OpponentKnowledge.Untargetable(id, theyHaveASet),
                    ReflectsDamage = WhiteForestRules.ReflectsBattleDamage(new[] { card }),
                    BattleImmune = LunalightRules.BattleIndestructible(id) && !card.IsDisabled(), // Lunalight Cat Dancer / Utopic Future
                    ExoTrigger = monster && card.IsFaceup() && !card.IsDisabled() && OpponentKnowledge.ExosisterMainMonsters.Contains(id)
                });
            }
            return list;
        }

        #endregion

        #region Sim from the public state

        private int RemainingInDeck(View view, int id)
        {
            int known = view.Hand.Count(c => c.IsCode(id)) + view.MyMonsters.Count(c => c.ID == id) + view.MySpells.Count(c => c.ID == id) +
                view.MyGrave.Count(c => c.ID == id) + view.MyBanished.Count(c => c.ID == id);
            return Math.Max(0, _variant.MainDeck.GetValueOrDefault(id) - known);
        }

        private Sim BuildSim(View view, BotStateHeader header)
        {
            var s = new Sim
            {
                Hand = view.Hand.Select(c => OwnId(c)).Where(id => id != 0).ToList(),
                Grave = view.MyGrave.Select(OwnId).Where(id => id != 0).ToList(),
                Banished = view.MyBanished.Select(OwnId).Where(id => id != 0).ToList(),
                OppHand = view.OppHandCount,
                MyLp = view.MyLp,
                OppLp = view.OppLp,
                NormalSummonUsed = _normalSummonUsed,
                SearchLocked = _searchLocked,
                OppGraveDarkMagicians = view.OppGrave.Count(c => c.IsCode(DarkMagicianId)),
                Opp = OppCards(view, header),
                GyToBanish = _shifter.Active(header.CurrentTurn),
                Used = new HashSet<string>(_used)
            };
            foreach (var card in view.MyMonsters.Where(c => c.ID > 0))
            {
                int id = OwnId(card);
                bool stolen = !OwnCards.Contains(id);
                s.Mons.Add(new SimMon
                {
                    Id = id,
                    FaceUp = card.IsFaceup(),
                    AttackPos = card.IsAttack(),
                    Mats = card.Overlays?.Length ?? 0,
                    Locked = _curtainLocked.Contains(id),
                    Defense = card.Defense, Disabled = card.IsDisabled(),
                    EffectUsed = _used.Contains($"EFF{id}@{card.CurrentCoordinates.Sequence}"),
                    Attacked = card.Attacked,
                    Stolen = stolen,
                    StolenAtk = card.Attack,
                    StolenValue = stolen ? ThreatOf(card) : 0,
                    AtkBonus = stolen ? 0 : card.Attack - SimBaseAttack(id, view)
                });
            }
            foreach (var card in view.MySpells.Where(c => c.ID > 0 && c.CurrentCoordinates.Sequence < 5))
                s.Spells.Add(new SimSpell { Id = card.ID, FaceUp = card.IsFaceup(), SetThisTurn = _setThisTurn.Contains(card.CurrentCoordinates.Sequence) });
            foreach (var (id, count) in _variant.MainDeck)
                s.Deck[id] = RemainingInDeck(view, id);
            foreach (var (id, count) in _variant.ExtraDeck)
            {
                int used = view.MyMonsters.Count(c => c.ID == id) + view.MyGrave.Count(c => c.ID == id) + view.MyBanished.Count(c => c.ID == id) +
                    view.MyMonsters.Sum(c => (c.Overlays ?? Array.Empty<int>()).Count(o => o == id));
                s.Extra[id] = Math.Max(0, count - used);
            }
            // Karmael: face-up with materials and its negate not seen this turn.
            s.KarmaelReady = view.OppMonsters.Count(c => c.IsFaceup() && c.IsCode(OppKarmael) && (c.Overlays?.Length ?? 0) > 0 && !c.IsDisabled()) > 0 &&
                _karmaelUsedTurn != header.CurrentTurn ? 1 : 0;
            return s;
        }

        private int SimBaseAttack(int id, View view)
        {
            int atk = BaseAttack(id);
            if (id == DarkMagicianGirl)
                atk += 300 * (view.MyGrave.Count(c => c.IsCode(DarkMagicianId, PharaohsServant)) + view.OppGrave.Count(c => c.IsCode(DarkMagicianId)));
            return atk;
        }

        /// <summary>Our card id (the Pharaoh's Servant keeps its own id; stolen opponent monsters keep theirs).</summary>
        private static int OwnId(DynamicCard card) => card.ID;

        /// <summary>Card ids Special Summoned by Dark Magical Curtain this turn: their effects cannot be activated (conservative: every copy).</summary>
        private readonly HashSet<int> _curtainLocked = new();

        private PlanContext Context(BotStateHeader header, IdleCmdData? state = null) => new()
        {
            Matchup = _matchup,
            CanAttack = header.CurrentTurn > 1 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1 && (state?.CanBattlePhase ?? true),
            GoingFirstTurn = _wentFirst == true && header.CurrentTurn <= 1,
            ExoPenalty = 3.5,
            Budget = 9000
        };

        #endregion
    }
}
