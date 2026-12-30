using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Brains
{
    /// <summary>Where the evidence of an opponent activation came from.</summary>
    public enum InterruptionSource
    {
        /// <summary>A card left their hand (hand traps, Quick effects discarded as cost).</summary>
        Hand,
        /// <summary>One of their face-down Spell/Trap cards was activated.</summary>
        SetCard,
        /// <summary>A new monster appeared on their field during our turn (they summoned in response).</summary>
        Summon,
        /// <summary>A card reached their GY / banishment from their Deck or Extra Deck: their effect.</summary>
        Effect,
        /// <summary>Reserved: the engine's last-chain-player flag proved unreliable (see Compare), so nothing reports this today.</summary>
        Chain
    }

    /// <summary>One opponent activation seen during our turn.</summary>
    public sealed record InterruptionEvent(int Turn, int CardId, string CardName, InterruptionSource Source, string? AfterStep)
    {
        public string Describe()
        {
            string what = CardId > 0 ? CardName : Source switch
            {
                InterruptionSource.Hand => "a card from their hand",
                InterruptionSource.SetCard => "a set card",
                InterruptionSource.Summon => "a summon",
                InterruptionSource.Chain => "an effect on the field",
                _ => "an effect"
            };
            string how = Source switch
            {
                InterruptionSource.Hand => "from the hand",
                InterruptionSource.SetCard => "face-down card",
                InterruptionSource.Summon => "summoned during our turn",
                InterruptionSource.Chain => "chained, no card moved",
                _ => "effect"
            };
            return $"{what} ({how})";
        }
    }

    /// <summary>What a brain saw of the opponent (and of its own hand) at one decision. Public information only.</summary>
    public sealed class InterruptionObservation
    {
        public int Turn { get; init; }
        public bool MyTurn { get; init; }
        /// <summary>The first decision of a new turn (the baseline was taken in the previous turn).</summary>
        public bool NewTurn { get; init; }
        /// <summary>The decision is a Main Phase prompt (chains and triggers of the previous action have resolved).</summary>
        public bool AtIdle { get; init; }
        public int OppHandCount { get; init; }
        /// <summary>Opponent cards on the field; face-down cards may carry ID 0.</summary>
        public IReadOnlyList<DynamicCard> OppMonsters { get; init; } = Array.Empty<DynamicCard>();
        public IEnumerable<DynamicCard> OurField { get; init; } = Array.Empty<DynamicCard>();
        public IReadOnlyList<DynamicCard> OppSpells { get; init; } = Array.Empty<DynamicCard>();
        public IReadOnlyList<DynamicCard> OppGrave { get; init; } = Array.Empty<DynamicCard>();
        public IReadOnlyList<DynamicCard> OppBanished { get; init; } = Array.Empty<DynamicCard>();
        /// <summary>True when the engine says the opponent is the last player who added to the chain (kept for logs; not used as evidence).</summary>
        public bool OpponentChained { get; init; }
        /// <summary>Card ids in our hand (used to see whether a search added anything).</summary>
        public IReadOnlyList<int> MyHand { get; init; } = Array.Empty<int>();
        /// <summary>Label of our last action (for the log).</summary>
        public string? AfterStep { get; init; }
    }

    /// <summary>
    /// Shared detection of opponent interruptions during our turn, for every deck brain. It does not need to know
    /// the card: any activation shows up as a change in the opponent's public zones (a card leaving their hand,
    /// a set card activated, a monster summoned in response, a card reaching their GY or banishment by their own
    /// effect) or, failing that, as the engine reporting them as the last chain player.
    /// It also detects a Deck-search lock (Droll &amp; Lock Bird and similar) from its effect: a search that resolved
    /// with nothing chained by the opponent and nothing new in our hand.
    /// The brain keeps its own reactions; this class only reports what happened.
    /// </summary>
    public sealed class InterruptionTracker
    {
        private readonly Func<int, string> _nameOf;
        private readonly Func<int, bool> _isOurCard;
        private readonly HashSet<int> _knownSearchLocks;

        private readonly ChainEvidence _chain = new();
        internal readonly ShifterWindow Shifter = new();
        public DynamicCard Activator => _chain.Source;
        internal DynamicCard PossibleMonster => _chain.PossibleMonster;

        internal double SummonThreat(IEnumerable<DynamicCard> offers, ref string why)
        {
            // Restrict inference to prompts consistent with monster activation or deck access.
            var c = PossibleMonster;
            if (Activator.ID > 0 || c.ID <= 0 || !OpponentKnowledge.TryGet(c.ID, out var info) ||
                !offers.Any(o => o.IsCode(59438930, 58916810, 14558127, 14558128))) return 0;
            why += $", possible on-summon effect of {_nameOf(c.ID)}, unconfirmed";
            return Math.Min(7, info.Value - 0.5);
        }

        // Keep identity and coordinates across cost prompts. A later prompt can
        // contain a different copy, an alternate artwork or a reused zone.
        private (int Answer, DynamicCard Source)? _responseTarget;
        internal void Aim(int answer, DynamicCard source)
        {
            _responseTarget = source.ID > 0 && source.IsFaceup() &&
                (source.CurrentCoordinates.Location & (int)(CardLocation.MonsterZone | CardLocation.SpellZone)) != 0
                ? (answer, source) : null;
        }

        internal int TargetIndex(int answer, DynamicCard[] choices, DHint hint, int minimum)
        {
            if (_responseTarget is not { } target || target.Answer != answer || minimum > 1 ||
                hint is not (DHint.FACEUP or DHint.DISABLE or DHint.TARGET or DHint.REMOVE or DHint.DESTROY or DHint.RTOHAND))
                return -1;
            var source = target.Source;
            if (!choices.Any(c => c.CurrentCoordinates.Controller == source.CurrentCoordinates.Controller &&
                (c.CurrentCoordinates.Location & (int)(CardLocation.MonsterZone | CardLocation.SpellZone)) != 0)) return -1;
            _responseTarget = null;
            return Array.FindIndex(choices, c => c.ID > 0 && c.IsFaceup() &&
                c.CurrentCoordinates.Equals(source.CurrentCoordinates) &&
                (c.ID == source.ID || c.ID == source.Alias || c.Alias == source.ID ||
                 c.Alias > 0 && c.Alias == source.Alias) &&
                !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed));
        }
        // Sample only the first open action of each own turn. A rebuild, damage or a
        // functioning board ends the drought. Losing a board creates immediate recovery pressure.
        private int _ownTurn, _previousLp, _previousBodies;
        internal int StalledTurns { get; private set; }
        internal bool Rebuilding { get; private set; }
        internal int Recovery => Math.Min(3, StalledTurns + (Rebuilding ? 1 : 0));
        internal bool ObserveProgress(int turn, int opponentLp, IEnumerable<DynamicCard> monsters)
        {
            int bodies = monsters.Count(c => c.ID > 0 && c.IsFaceup() && (c.Attack > 0 || !c.IsDisabled()));
            if (turn == _ownTurn)
            {
                if (bodies > _previousBodies || opponentLp > 0 && opponentLp < _previousLp)
                {
                    StalledTurns = 0;
                    Rebuilding = false;
                }
                _previousBodies = bodies;
                return false;
            }
            bool previous = _ownTurn > 0 && turn > _ownTurn;
            Rebuilding = previous && _previousBodies > 0 && bodies == 0;
            StalledTurns = previous && bodies == 0 && opponentLp >= _previousLp && _previousLp > 0
                ? Math.Min(3, StalledTurns + 1) : 0;
            _ownTurn = turn;
            _previousLp = opponentLp;
            _previousBodies = bodies;
            return Recovery > 0;
        }

        public int ResponseWindow => _chain.Window;
        private Snapshot? _last;
        private int _turn = -1;
        private int _expectedRemovals;
        private int _expectedSummons;
        private readonly List<int> _grantedSummons = new();
        private PendingSearch? _pendingSearch;
        public string? FrustratedSearch { get; private set; }
        private readonly List<InterruptionEvent> _thisTurn = new();

        /// <param name="nameOf">Card name for the log.</param>
        /// <param name="isOurCard">True for card ids of our own deck: our monsters moved to their field are not their summons (checked on the field only).</param>
        /// <param name="knownSearchLocks">Card ids known to lock Deck searches for the turn (Droll &amp; Lock Bird).</param>
        public InterruptionTracker(Func<int, string> nameOf, Func<int, bool>? isOurCard = null, IEnumerable<int>? knownSearchLocks = null)
        {
            _nameOf = nameOf;
            _isOurCard = isOurCard ?? (_ => false);
            _knownSearchLocks = new HashSet<int>(knownSearchLocks ?? new[] { 94145021 });
        }

        /// <summary>Interruptions seen during our current turn.</summary>
        public IReadOnlyList<InterruptionEvent> ThisTurn => _thisTurn;

        /// <summary>Deck searches are dead for the rest of this turn (known lock card, or a search that added nothing).</summary>
        public bool SearchLocked { get; private set; }

        /// <summary>Why <see cref="SearchLocked"/> was set.</summary>
        public string? SearchLockReason { get; private set; }

        /// <summary>Forget everything (new duel).</summary>
        public void Reset()
        {
            _ownTurn = _previousLp = _previousBodies = StalledTurns = 0;
            Rebuilding = false;
            _responseTarget = null;
            _chain.Clear();
            Shifter.Reset();
            _last = null;
            _turn = -1;
            _expectedRemovals = 0;
            _expectedSummons = 0;
            _pendingSearch = null;
            _thisTurn.Clear();
            SearchLocked = false;
            SearchLockReason = null;
            FrustratedSearch = null;
        }

        /// <summary>
        /// Our next action removes up to <paramref name="count"/> of their face-down Spell/Trap cards (Typhoon, a
        /// wipe): when such a card reaches their GY it is our play, not their activation.
        /// </summary>
        public void ExpectOpponentRemoval(int count = 1)
        {
            if (count > 0)
                _expectedRemovals += count;
        }

        /// <summary>
        /// Our next action lets them Special Summon up to <paramref name="count"/> monsters (Dark Magical Curtain):
        /// a monster of theirs that shows up face-up meanwhile is their pick for our card, not an interruption.
        /// The expectation lasts until it is used or the turn ends.
        /// </summary>
        public void ExpectOpponentSummon(int count = 1)
        {
            if (count > 0)
                _expectedSummons += count;
        }

        /// <summary>Their monsters summoned through our card since the last call (see <see cref="ExpectOpponentSummon"/>); clears the list.</summary>
        public IReadOnlyList<int> TakeGrantedSummons()
        {
            var ids = _grantedSummons.ToList();
            _grantedSummons.Clear();
            return ids;
        }

        /// <summary>
        /// Our action about to be sent should add a card from the Deck to our hand (directly or through the trigger
        /// it starts). Multi-step plans can fail before a search is attempted. Those callers disable lock inference.
        /// </summary>
        public void ExpectSearch(string label, IReadOnlyList<int> handNow, bool inferLock = true)
        {
            if (SearchLocked)
                return;
            _pendingSearch = new PendingSearch(label, new List<int>(handNow), _thisTurn.Count, inferLock);
        }

        /// <summary>We were asked to pick a card to add to the hand: the pending search works.</summary>
        public void NoteAddToHandPrompt() => _pendingSearch = null;

        /// <summary>Feed one decision. Returns the interruptions first seen at this decision (only on our turn).</summary>
        public IReadOnlyList<InterruptionEvent> Observe(InterruptionObservation obs)
        {
            if (obs.Turn != _turn)
            {
                _chain.Clear();
                _responseTarget = null;
                _turn = obs.Turn;
                _thisTurn.Clear();
                _expectedRemovals = 0;
                _expectedSummons = 0;
                _pendingSearch = null;
                SearchLocked = false;
                SearchLockReason = null;
            }

            FrustratedSearch = null;
            if (obs.AtIdle || obs.NewTurn) _responseTarget = null;
            _chain.Observe(obs);
            Shifter.Observe(obs.Turn, obs.OppGrave, obs.OppMonsters);
            var current = Snapshot.From(obs, _isOurCard);
            var found = new List<InterruptionEvent>();
            if (obs.MyTurn && _last != null)
                found.AddRange(Compare(_last, current, obs));
            if (obs.MyTurn && !obs.NewTurn && _chain.Fresh && Activator.ID > 0 && !_isOurCard(Activator.ID)
                && !found.Any(ev => ev.CardId == Activator.ID) && !_thisTurn.Any(ev => ev.CardId == Activator.ID))
                found.Add(Event(obs, Activator.ID, InterruptionSource.Effect));
            if (obs.AtIdle) _chain.EndWindow();
            _last = current;

            foreach (var e in found)
            {
                _thisTurn.Add(e);
                if (e.CardId > 0 && _knownSearchLocks.Contains(e.CardId))
                    LockSearches($"{e.CardName} was activated");
            }

            if (obs.MyTurn && obs.AtIdle && _pendingSearch != null)
                CheckSearch(obs);
            // Back at Idle, the card that let them summon has resolved: a summon from now on is theirs again.
            if (obs.AtIdle)
                _expectedSummons = 0;
            return found;
        }

        private void CheckSearch(InterruptionObservation obs)
        {
            var pending = _pendingSearch!;
            _pendingSearch = null;
            if (SearchLocked)
                return;
            // Something answered between the search and now: the search was negated, not locked.
            if (pending.InferLock && _thisTurn.Count > pending.EventsBefore)
                return;
            var before = pending.Hand.GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
            bool gained = obs.MyHand.GroupBy(id => id).Any(g => g.Count() > before.GetValueOrDefault(g.Key));
            if (!gained && !pending.InferLock)
                FrustratedSearch = pending.Label;
            else if (!gained)
                LockSearches($"\"{pending.Label}\" resolved, nothing was chained and nothing new reached our hand");
        }

        private void LockSearches(string reason)
        {
            if (SearchLocked)
                return;
            SearchLocked = true;
            SearchLockReason = reason;
        }

        private IEnumerable<InterruptionEvent> Compare(Snapshot before, Snapshot now, InterruptionObservation obs)
        {
            var events = new List<InterruptionEvent>();
            int handDrop = Math.Max(0, before.HandCount - now.HandCount);
            int setDrop = Math.Max(0, before.SetSpells - now.SetSpells);
            int setMonsterDrop = Math.Max(0, before.SetMonsters - now.SetMonsters);

            // On the first decision of our turn the baseline is from their turn: their End Phase plays moved cards
            // without asking us. Trust only evidence that cannot come from their own turn.
            bool strict = obs.NewTurn;

            // New face-up monsters of theirs: summoned during our turn. One that came from the hand uses up that
            // hand card (seen live: Lady Labrynth summoned from the hand was logged twice, as itself and as a
            // hidden hand card). Our own cards on their field (Coulomb's Mech Beast Token) never get here:
            // the snapshot leaves out ids the bot marks as ours.
            // A monster summoned from the hand spent a hand card: its own play. One that came from the Deck, Extra
            // Deck or GY is the result of an effect (derived, see below).
            var derived = new List<InterruptionEvent>();
            foreach (int id in Added(before.FaceUpMonsters, now.FaceUpMonsters))
            {
                if (_expectedSummons > 0)
                {
                    // Our card let them summon (Dark Magical Curtain: "each player can Special Summon"): their pick,
                    // not their activation. Seen live: Dimension Shifter summoned through our Curtain logged as an
                    // interruption, which also turned off our GY plans as if its effect were active.
                    _expectedSummons--;
                    _grantedSummons.Add(id);
                    if (handDrop > 0)
                        handDrop--;
                    continue;
                }
                if (strict && handDrop == 0)
                    continue;
                if (handDrop > 0)
                {
                    handDrop--;
                    events.Add(Event(obs, id, InterruptionSource.Summon));
                }
                else
                    derived.Add(Event(obs, id, InterruptionSource.Summon));
            }

            // Face-down Spell/Trap turned face-up in place (Continuous Traps, Quick-Play Spells still resolving).
            int flipped = 0;
            foreach (var (slot, id) in now.FaceUpSpellSlots)
            {
                if (!before.FaceDownSpellSlots.Contains(slot))
                    continue;
                flipped++;
                events.Add(Event(obs, id, InterruptionSource.SetCard));
            }
            setDrop = Math.Max(0, setDrop - flipped);

            // Cards that reached their GY or banishment without coming from their face-up field.
            var fromField = new Dictionary<int, int>(before.FaceUpField);
            foreach (int id in Added(before.Gone, now.Gone))
            {
                if (_chain.ConsumeMaterial(id)) continue;
                if (fromField.TryGetValue(id, out int left) && left > 0)
                {
                    fromField[id] = left - 1; // one of their face-up cards left the field (our removal, or used up)
                    continue;
                }
                if (setMonsterDrop > 0 && now.MonsterIds.Contains(id))
                {
                    setMonsterDrop--; // a face-down monster we removed (a flip would have shown it face-up first)
                    continue;
                }
                if (setDrop > 0 && now.SpellTrapIds.Contains(id))
                {
                    setDrop--;
                    if (_expectedRemovals > 0)
                    {
                        _expectedRemovals--; // we destroyed / banished that set card
                        continue;
                    }
                    events.Add(Event(obs, id, InterruptionSource.SetCard));
                    continue;
                }
                if (handDrop > 0)
                {
                    handDrop--;
                    events.Add(Event(obs, id, InterruptionSource.Hand));
                    continue;
                }
                if (strict)
                    continue;
                // From their Deck or Extra Deck by their own effect (our effects rarely touch their Deck): derived.
                derived.Add(Event(obs, id, InterruptionSource.Effect));
            }

            // Cards that left their hand and are still hidden or on the chain. A card Set from the hand is part of
            // the play that Set it (seen live: Arias the Labrynth Butler Sets a Trap from the hand, logged as Arias
            // plus "a card from their hand").
            int setGain = Math.Max(0, now.SetSpells - before.SetSpells) + Math.Max(0, now.SetMonsters - before.SetMonsters);
            for (int i = 0; i < handDrop - setGain; i++)
                events.Add(Event(obs, 0, InterruptionSource.Hand));

            // Derived moves (a summon from the Deck / Extra Deck / GY, a card sent or banished from the Deck) are the
            // result of an activation, not a new one. Next to another event they are that event's result (seen live:
            // Ashtra's Howl Synchro Summoning Black Rose Moonlight Dragon logged twice). Alone, after an event already
            // seen this turn, they are its resolution (seen live: Trap Trick banishing Big Welcome from the Deck, then
            // Big Welcome summoning Lady Labrynth, each logged as a new interruption). Alone with nothing seen yet,
            // they are the only trace of the activation: report one (the Deck move before the summon it made).
            if (!_chain.Fresh && events.Count == 0 && derived.Count > 0 && _thisTurn.Count == 0)
                events.Add(derived.OrderBy(e => e.Source == InterruptionSource.Summon ? 1 : 0).First());

            // Their hand growing alone is not a new activation: it is usually an effect already seen resolving
            // (Mulcharmy draws, a search after a hand trap). Seen live: Fuwalos' draw was logged as a second event.

            // The engine's "last chain player" is not used: it also points at them when they resolve one of OUR
            // cards they control (seen live: Angelechy Seneschal given to their field), so it gave false events.

            // First decision of our turn: their End Phase (hand-size discard, end-of-turn effects) moved cards
            // without asking us. Keep only known interruptions (seen live: an End Phase discard logged as a hand trap).
            if (strict)
                events.RemoveAll(e => e.CardId <= 0 || OpponentKnowledge.KindOf(e.CardId) == InterruptionKind.None);

            return events;
        }

        private InterruptionEvent Event(InterruptionObservation obs, int id, InterruptionSource source) =>
            new(obs.Turn, id, id > 0 ? _nameOf(id) : "", source, obs.AfterStep);

        private static IEnumerable<int> Added(Dictionary<int, int> before, Dictionary<int, int> now)
        {
            foreach (var (id, count) in now)
                for (int i = before.GetValueOrDefault(id); i < count; i++)
                    yield return id;
        }

        private sealed record PendingSearch(string Label, List<int> Hand, int EventsBefore, bool InferLock);

        private sealed class Snapshot
        {
            public int HandCount;
            public int SetSpells;
            public int SetMonsters;
            public bool OpponentChained;
            public Dictionary<int, int> FaceUpMonsters = new();
            public Dictionary<int, int> FaceUpField = new();
            public Dictionary<int, int> Gone = new();
            public HashSet<int> FaceDownSpellSlots = new();
            public List<(int Slot, int Id)> FaceUpSpellSlots = new();
            public HashSet<int> SpellTrapIds = new();
            public HashSet<int> MonsterIds = new();

            public static Snapshot From(InterruptionObservation obs, Func<int, bool> isOurCard)
            {
                var s = new Snapshot { HandCount = obs.OppHandCount, OpponentChained = obs.OpponentChained };
                foreach (var card in obs.OppMonsters)
                {
                    int id = Code(card);
                    if (card.IsFacedown() || id <= 0)
                    {
                        if (card.CurrentCoordinates.Sequence < 7)
                            s.SetMonsters++;
                        continue;
                    }
                    if (isOurCard(id))
                        continue;
                    Add(s.FaceUpMonsters, id);
                    Add(s.FaceUpField, id);
                }
                foreach (var card in obs.OppSpells)
                {
                    int slot = card.CurrentCoordinates.Sequence;
                    int id = Code(card);
                    if (card.IsFacedown() || id <= 0)
                    {
                        if (slot < 5)
                        {
                            s.SetSpells++;
                            s.FaceDownSpellSlots.Add(slot);
                        }
                        continue;
                    }
                    if (isOurCard(id))
                        continue;
                    Add(s.FaceUpField, id);
                    s.FaceUpSpellSlots.Add((slot, id));
                }
                foreach (var card in obs.OppGrave.Concat(obs.OppBanished))
                {
                    int id = Code(card);
                    if (id <= 0)
                        continue;
                    Add(s.Gone, id);
                    if (card.HasType(CardType.Spell) || card.HasType(CardType.Trap))
                        s.SpellTrapIds.Add(id);
                    else if (card.HasType(CardType.Monster))
                        s.MonsterIds.Add(id);
                }
                return s;
            }

            private static int Code(DynamicCard card) => card.Alias != 0 ? card.Alias : card.ID;

            private static void Add(Dictionary<int, int> map, int id) => map[id] = map.GetValueOrDefault(id) + 1;
        }
    }
}
