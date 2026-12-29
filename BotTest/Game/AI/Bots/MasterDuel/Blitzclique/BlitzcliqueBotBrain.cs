using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Brains;
using BotTest.Game.AI.Planning;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique
{
    /// <summary>
    /// Blitzclique brain (TCG list). The deck has no fixed combo tree: every Blitzclique hand effect is
    /// "destroy something, then Special Summon a Thunder from the hand", and every card on the field or in
    /// the GY cashes in when a card is destroyed. The brain therefore works as a state machine that, at
    /// every Main Phase decision, scores the legal actions Omega offers:
    ///   1. put the "on destruction" payoffs (Thunders, Steppleader, Coulomb/Breakaway in GY) in place,
    ///   2. create a destruction with the cheapest target available (opponent card, Mech Beast Token, own spent card),
    ///   3. spend the searches on what the current hand is missing (Emi first while her trigger is unused),
    ///   4. finish with Whisker on the field, a face-up Blitzclique trap, set traps and hand interruptions.
    /// Interruptions taken on our turn are detected from the opponent's public zones and change the plan
    /// (Droll stops searches, Mulcharmy/Maxx C caps summons, a negated opener is not repeated next turn).
    ///
    /// Information policy: the brain only reads the opponent's field, GY, banishment, hand size and
    /// activations. Face-down cards are masked, the opponent's hand and both decks are never read.
    /// </summary>
    public sealed partial class BlitzcliqueBotBrain : DeckBotBrain
    {
        private const int MaxIdleActionsPerTurn = 45;

        private static readonly int[] BlitzMonsters = { SurgeBlitzclique, CrackleBlitzclique, WhiskerBlitzclique, EmiBlitzclique, GrainBlitzclique };
        private static readonly int[] HandTraps = { AshBlossom, GhostOgre, DrollAndLockBird, SkullMeister };
        private static readonly int[] SpellTrapRemoval = { MysticalSpaceTyphoon, Typhoon };
        private static readonly int[] BlitzContinuousTraps = { Alternator, ReturnStroke };

        // Copies in the Main Deck of the selected list, used to know what can still be searched (deck order is never read).
        private readonly BlitzcliqueVariant _variant;
        private readonly IReadOnlyDictionary<int, int> _deck;
        // Own card ids of every list (alias resolution / names / own-effect checks).
        private static readonly HashSet<int> OwnCards = BlitzcliqueVariant.AllOwnCards;

        private readonly BlitzcliqueDecisionLog _log;

        // ---- Duel memory (public information only) ----
        private int _botPlayer = -1;
        private int _myController = -1;
        private int _lastTurnSeen = -1;
        private bool? _wentFirst;
        private bool _idleSeen;
        private Matchup _matchup = Matchup.Unknown;
        private readonly Dictionary<Matchup, HashSet<int>> _archetypeEvidence = new();
        private readonly HashSet<int> _opponentCardsSeen = new();
        private readonly Dictionary<string, double> _openerNegations = new();
        private HashSet<int> _lastOppPublic = new();
        private int _expectedOppDestroyed;
        private List<DynamicCard> _newOppCards = new();
        private Dictionary<string, int> _lastOppFieldSlots = new();

        // ---- Turn memory ----
        private int _turn = -1;
        private int _idleActions;
        private readonly HashSet<int> _usedEffects = new();            // cardId * 16 + effect index, used this turn
        private readonly Dictionary<int, int> _attempts = new();      // same key, activation attempts this turn
        private bool _normalSummonUsed;
        private readonly Planning.SummonTracker _summons = new();
        // A Blitzclique destruction was picked this turn: Whisker's hand effect is live.
        private bool _blitzDestroyPicked;
        // Label of the last play sent this turn and the openers already penalised this turn.
        private string? _lastPlay;
        private int _lastPlayHandCount = -1;
        private readonly HashSet<string> _openersHitThisTurn = new();
        private readonly List<string> _interruptionsThisTurn = new();
        private readonly OpponentModel _opponentModel;
        // Our cards on their field are not their summons: Coulomb's Mech Beast Token was logged live as an
        // opponent interruption on every Coulomb search.
        private readonly InterruptionTracker _tracker = new(OpponentKnowledge.NameOf,
            id => id is MechbeastToken or ThunderKing, OpponentKnowledge.SearchLocks); // only the token: they run our staples too (Ash, Imperm)
        private bool _searchLocked, _handOnly;
        private bool _summonPunished;
        private string? _currentOpener;
        private int _responsesThisTurn;
        private readonly HashSet<string> _answeredActivations = new();

        // ---- Pending selections ----
        private enum Pending
        {
            None,
            KamraHand, KamraWipe, UnchainedRecruit, PrisonSearch, EscapeDestroy, ExtraEffect, ExtraMaterial, PairRemoval, Kaiju,
            CoulombSearch,
            EmiTrigger,
            SurgeReveal,
            GrainReveal,
            CrackleReveal,
            WhiskerSummon,
            WhiskerNegate,
            BreakawayPlace,
            BreakawayDestroy,
            SteppleaderSummon,
            SteppleaderAdd,
            AlternatorSearch,
            AlternatorGraveSearch,
            ReturnStrokeNegate,
            ReturnStrokeRecover,
            OnFieldSearch,
            Interruption,
            Extravagance,
            FoolishBurial,
            // Genesys list
            LinkApple,
            BoxfishNegate,
            Overvolt,
            LavaGolem,
            VortexShuffle,
            Popperup,
            SpellRemoval
        }

        private Pending _pending;
        private int _pendingCard;
        private DynamicCard _plannedAttackTarget;
        private bool _hasPlannedAttackTarget;

        public BlitzcliqueBotBrain(
            ICardEvaluator? cardEvaluator = null,
            IBoardEvaluator? boardEvaluator = null,
            IActionScorer? actionScorer = null,
            BlitzcliqueVariant? variant = null)
            : base(cardEvaluator, boardEvaluator, actionScorer)
        {
            OpponentKnowledge.RegisterNames(BlitzcliqueCardId.Names);
            _variant = variant ?? BlitzcliqueVariant.Advanced;
            // Genesys lists play the user's Genesys opponent lists (Labrynth Genesys: no Ash / Imperm).
            _opponentModel = new(_variant.Format == BlitzcliqueVariant.Genesys.Format ? OpponentProfiles.ForGenesys : OpponentProfiles.For);
            _deck = _variant.MainDeck;
            _log = new BlitzcliqueDecisionLog(_variant.LogPrefix);
            // Decision log numbers use '.' regardless of the machine locale.
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        }

        #region Public view of the duel

        internal sealed class View
        {
            public DynamicCard Attacker;
            public DynamicCard Defender;
            public List<DynamicCard> Hand = new();
            public List<DynamicCard> MyMonsters = new();
            public List<DynamicCard> MySpells = new();
            public List<DynamicCard> MyGrave = new();
            public List<DynamicCard> MyBanished = new();
            public List<DynamicCard> OppMonsters = new();
            public List<DynamicCard> OppSpells = new();
            public List<DynamicCard> OppGrave = new();
            public List<DynamicCard> OppBanished = new();
            public int OppHandCount;
            public bool BanishInstead;
            public int MyLp;
            public int OppLp;
            public int[] Extra = Array.Empty<int>();
            public int MyExtraCount;

            public IEnumerable<DynamicCard> OppField => OppMonsters.Concat(OppSpells);
            public IEnumerable<DynamicCard> OppPublic => OppField.Where(card => card.ID > 0).Concat(OppGrave).Concat(OppBanished);
            public IEnumerable<DynamicCard> MyField => MyMonsters.Concat(MySpells);

            public int CountKnown(int id) =>
                Hand.Count(card => card.IsCode(id)) + MyMonsters.Count(card => card.IsCode(id)) + MySpells.Count(card => card.IsCode(id)) +
                MyGrave.Count(card => card.IsCode(id)) + MyBanished.Count(card => card.IsCode(id));

            public bool InHand(int id) => Hand.Any(card => card.IsCode(id));
            public bool OnMyField(int id) => MyField.Any(card => card.IsCode(id) && card.IsFaceup());
            public bool InMyGrave(int id) => MyGrave.Any(card => card.IsCode(id));
            public int ThundersOnField => MyMonsters.Count(card => card.IsFaceup() && card.HasRace(CardRace.Thunder));
            public int ThundersInHand => Hand.Count(card => card.HasRace(CardRace.Thunder) && card.HasType(CardType.Monster));
            public int FreeMonsterZones => Math.Max(0, 5 - MyMonsters.Count(card => card.CurrentCoordinates.Sequence < 5));
            public int SpellsInOppGrave => OppGrave.Count(card => card.HasType(CardType.Spell));
            public bool OppMainMonsterZoneEmpty => !OppMonsters.Any(card => card.CurrentCoordinates.Sequence < 5);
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
                // Hidden zones: only their size is public.
                OppHandCount = info.EnemySide.Hand?.Length ?? 0,
                Attacker = info.EnemySide.HasBattlingMonster ? Mask(info.EnemySide.BattlingMonster) : default,
                Defender = info.OwnSide.HasBattlingMonster ? info.OwnSide.BattlingMonster : default,
                MyLp = info.OwnSide.LifePoints,
                OppLp = info.EnemySide.LifePoints,
                Extra = info.OwnSide.Extra ?? Array.Empty<int>(),
                MyExtraCount = info.OwnSide.Extra?.Length ?? 0
            };

            // The field summary reports opponent face-down cards as 0, exactly like an empty zone. Probe those
            // zones one by one: a set card answers with Position face-down (its identity is masked right away).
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

            if (header.CurrentTurn != _turn)
            {
                // An opener negated turns ago says less about the cards they hold now: halve each penalty on every
                // turn of ours (seen live: one Ash on Coulomb in turn 1 still weighed on it in turn 9).
                if (IsMyTurn(header))
                    DecayOpenerNegations(_openerNegations);
                _turn = header.CurrentTurn;
                _idleActions = 0;
                _usedEffects.Clear();
                _clearForLethal = false;
                _ogrePayment = false;
                _bounceCost = default;
                _finishBodies = 0;
                _karmaelSpent = _handOnly = false;
                _attempts.Clear();
                _normalSummonUsed = false;

                _blitzDestroyPicked = false;
                _lastPlay = null;
                _followUp = null;
                _lastPlayHandCount = -1;
                _openersHitThisTurn.Clear();
                _interruptionsThisTurn.Clear();
                _searchLocked = false;
                _summonPunished = false;
                _currentOpener = null;
                _responsesThisTurn = 0;
                _expectedOppDestroyed = 0;
                _answeredActivations.Clear();
                _pending = Pending.None;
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
            _openerNegations.Clear();
            _lastOppPublic = new HashSet<int>();
            _positions.Reset();
            _tracker.Reset();
            _opponentModel.Reset();
            _turn = -1;
            _log.StartDuel($"{reason}; list {_variant.Name}, {_variant.Format}");
        }

        /// <summary>Updates matchup evidence and detects interruptions from the opponent's public zones.</summary>
        private void ObserveOpponent(View view, BotStateHeader header, bool newTurn, bool atIdle)
        {
            var publicIds = view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID).Where(id => id > 0).ToList();
            var current = new HashSet<int>(publicIds);

            foreach (int id in current)
            {
                if (_opponentCardsSeen.Add(id))
                {
                    var archetype = OpponentKnowledge.ArchetypeOf(id);
                    if (archetype != Matchup.Unknown)
                    {
                        if (!_archetypeEvidence.TryGetValue(archetype, out var set))
                            _archetypeEvidence[archetype] = set = new HashSet<int>();
                        set.Add(id);
                    }
                }
            }

            // Two different archetype cards before we commit to a matchup.
            if (_matchup == Matchup.Unknown)
            {
                var best = _archetypeEvidence.OrderByDescending(pair => pair.Value.Count).FirstOrDefault();
                if (best.Value != null && best.Value.Count >= 2)
                {
                    _matchup = best.Key;
                    Log(header, "MATCHUP", $"Identified {_matchup} from public cards: {string.Join(", ", best.Value.Select(OpponentKnowledge.NameOf))}.");
                }
            }

            // Interruptions on our own turn: a hand trap / negation that just became public.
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
                AfterStep = _currentOpener
            });
            view.BanishInstead = _tracker.Shifter.Active(header.CurrentTurn);
            if (events.Any()) _followUp = null;
            foreach (var e in events)
            {
                if (e.CardId == Karmael && view.OppMonsters.Any(c => c.IsCode(Karmael) && c.Overlays?.Length == 0))
                    _karmaelSpent = true;
                bool known = OpponentKnowledge.TryGet(e.CardId, out _);
                _interruptionsThisTurn.Add(e.CardId > 0 ? e.CardName : e.Describe());
                if (OpponentKnowledge.SummonPunishers.Contains(e.CardId))
                    _summonPunished = true;
                // Penalise an opener only for a real negation of the play just made, once per turn (seen live: our
                // own token, Arias and an Ashtra Synchro all counted against Coulomb, 76 -> 28 by turn 5).
                string? hit = OpenerHitBy(_lastPlay, e.CardId);
                bool penalised = hit != null && _openersHitThisTurn.Add(hit);
                if (penalised)
                    _openerNegations[hit!] = _openerNegations.GetValueOrDefault(hit!) + 1;
                Log(header, "INTERRUPTED", $"Opponent used {e.Describe()} during our turn (after: {_lastPlay ?? "nothing yet"}{(penalised ? $", penalising {hit}" : "")}). Re-evaluating the line" +
                    (_tracker.SearchLocked ? "; searches are now dead, switching to non-search plays." : _summonPunished ? "; limiting further Special Summons." : ".") +
                    (known || e.CardId <= 0 ? "" : " (card not in the bot's knowledge list)"));
            }
            _opponentModel.Observe(_matchup, view.OppHandCount,
                view.OppSpells.Count(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5),
                view.OppPublic.Select(card => card.Alias != 0 ? card.Alias : card.ID), events);
            if (_tracker.SearchLocked && !_searchLocked)
            {
                _searchLocked = true;
                Log(header, "LOCK", $"Deck searches are dead for this turn: {_tracker.SearchLockReason}.");
            }

            _lastOppPublic = current;

            // Cards that just appeared (or changed) in the opponent's public zones: the likely activator when the
            // engine does not flag the chaining card.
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

        private static string Name(int id) => OpponentKnowledge.NameOf(id);

        private string Describe(DynamicCard card) => IsMine(card) ? Name(card) : Name(Mask(card));

        private static string Name(DynamicCard card) => card.ID > 0 ? Name(card.Alias != 0 && (OpponentKnowledge.TryGet(card.Alias, out _) || OwnCards.Contains(card.Alias)) ? card.Alias : card.ID) : "a face-down card";

        private static int Key(int cardId, int effect) => cardId * 16 + effect;

        private bool Used(int cardId, int effect) => _usedEffects.Contains(Key(cardId, effect));

        private void MarkUsed(int cardId, int effect) => _usedEffects.Add(Key(cardId, effect));

        #endregion

        #region Deck knowledge helpers

        /// <summary>Copies of a card that are not in any known zone (so they are in the Deck or banished face-down by Extravagance - only Extra Deck cards are).</summary>
        private int RemainingInDeck(View view, int id) =>
            Math.Max(0, _deck.GetValueOrDefault(id) - view.CountKnown(id));

        private static bool IsThunder(DynamicCard card) => card.HasType(CardType.Monster) && card.HasRace(CardRace.Thunder);

        private static bool IsBlitz(int id) => BlitzMonsters.Contains(id) || id is Breakaway or Steppleader or Alternator or ReturnStroke or Overvolt;

        private static bool IsToken(DynamicCard card) => card.HasType(CardType.Token) || card.IsCode(MechbeastToken);

        /// <summary>Whether the hand effect of a Blitzclique monster can still be used this turn (once per turn by name).</summary>
        private bool HandEffectAvailable(int id, BotStateHeader header) => id switch
        {
            SurgeBlitzclique => !Used(SurgeBlitzclique, 0),
            GrainBlitzclique => !Used(GrainBlitzclique, 0),
            WhiskerBlitzclique => !Used(WhiskerBlitzclique, 0),
            CrackleBlitzclique => !Used(CrackleBlitzclique, 0),
            _ => false
        };

        private bool EmiTriggerAvailable => !Used(EmiBlitzclique, 0);

        /// <summary>Halves every opener penalty (one of our turns passed); tiny leftovers are dropped.</summary>
        internal static void DecayOpenerNegations(Dictionary<string, double> negations)
        {
            foreach (string key in negations.Keys.ToList())
            {
                negations[key] *= 0.5;
                if (negations[key] < 0.1)
                    negations.Remove(key);
            }
        }

        /// <summary>
        /// " | offered: ..." with the raw ids Omega sent, for prompts with a real choice (seen live: an Alternator
        /// search logged as "Ash Blossom", which Alternator cannot add; the raw ids tell a bad name from a bad id).
        /// </summary>
        private string Offered(IReadOnlyList<DynamicCard> cards)
        {
            if (cards.Count <= 1)
                return "";
            var shown = cards.Take(12).Select(card => $"{Describe(card)} [{card.ID}{(card.Alias != 0 ? "/" + card.Alias : "")}]");
            return $" | offered: {string.Join("; ", shown)}{(cards.Count > 12 ? $", +{cards.Count - 12} more" : "")}";
        }

        /// <summary>Opener whose score key the play <paramref name="lastPlay"/> uses, if that interruption hits it.</summary>
        internal static string? OpenerHitBy(string? lastPlay, int interruptionId)
        {
            string? key = lastPlay switch
            {
                "Coulomb effect" => "Coulomb",
                "Surge (hand)" => "Surge",
                "Grain (hand)" => "Grain",
                "Overvolt" => "Overvolt",
                _ => null
            };
            if (key == null)
                return null;
            var kind = OpponentKnowledge.KindOf(interruptionId);
            return kind != InterruptionKind.None && StepTagRules.Hits(kind, ActionProfile(lastPlay!).Tags) ? key : null;
        }

        /// <summary>Value of adding Whisker to the hand: its Special Summon only works in a turn with a Blitzclique destruction.</summary>
        internal static double WhiskerSearchValue(bool alreadyHeld, bool usableThisTurn) => alreadyHeld ? 4 : usableThisTurn ? 8 : 5;

        /// <summary>We can still make a Blitzclique destruction this turn without the card being searched.</summary>
        private bool BlitzDestroyerReady(View view, BotStateHeader header)
        {
            bool anyMonster = view.MyMonsters.Any() || view.OppMonsters.Any();
            bool anySpell = view.MySpells.Any() || view.OppSpells.Any();
            return _blitzDestroyPicked
                || view.InHand(SurgeBlitzclique) && HandEffectAvailable(SurgeBlitzclique, header) && anyMonster
                || view.InHand(GrainBlitzclique) && HandEffectAvailable(GrainBlitzclique, header) && anySpell
                || view.InHand(CrackleBlitzclique) && HandEffectAvailable(CrackleBlitzclique, header) && IsOpponentTurn(header)
                || view.InHand(Breakaway) || view.InHand(Overvolt)
                || view.MySpells.Any(card => card.IsCode(Steppleader) && card.IsFaceup()) && !Used(Steppleader, 1);
        }

        /// <summary>
        /// Set a card before our Spell/Trap activations: Ashtra's Domain ("your opponent controls no face-down cards")
        /// is then dead. Only when it can be there (they have a Set Spell/Trap and the model still gives it a chance).
        /// </summary>
        internal static bool SetFirstAgainstDomain(bool weControlAFaceDown, bool theyHaveASetSpellTrap, double spellTrapNegateChance, bool spellToActivate) =>
            spellToActivate && !weControlAFaceDown && theyHaveASetSpellTrap && spellTrapNegateChance > 0;

        /// <summary>
        /// Value of targeting one of their Set Spell/Traps. Labrynth's Sets are Normal Traps and Ashtra Traps that are
        /// chained in response, so the target leaves, our effect resolves with nothing and its Special Summon is lost
        /// (seen live: Grain on a Set Ashtra's Howl, chained into a Synchro, no Grain summoned). A spent card of our
        /// own (Coulomb after its search, 1.2) is then the better target: it resolves, and Coulomb comes back.
        /// </summary>
        internal static double SetTargetValue(double threat, Matchup matchup) => matchup == Matchup.Labrynth ? threat * 0.2 : threat;

        private static bool OpponentHasSetSpellTrap(View view) =>
            view.OppSpells.Any(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5);

        private static bool OpponentHasASet(View view) =>
            view.OppSpells.Any(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5) || view.OppMonsters.Any(card => card.IsFacedown());

        /// <summary>
        /// Exosister risk: while a main-deck Exosister monster is face-up, any card we move out of a GY lets it
        /// Xyz Summon at instant speed (Elis, Stella, Irene, Sophia, Martha). A negated one (Toxic Boxfish,
        /// Impermanence) cannot.
        /// </summary>
        private static bool ExosisterGraveTrigger(View view) =>
            view.OppMonsters.Any(card => card.IsFaceup() && !card.IsDisabled() && OpponentKnowledge.ExosisterMainMonsters.Contains(card.ID));

        #endregion
    }
}
