using BotTest.Game.AI.Planning;
using BotTest.Game.AI.Brains;

namespace BotTest.Game.AI.Opponent
{
    /// <summary>
    /// Estimates, from public information only, which interruptions the opponent may still hold and how likely
    /// each kind is. Inputs: the matchup's list profile (<see cref="OpponentProfiles"/>), every copy the opponent
    /// has already shown (GY, banishment, face-up field, interruption events), and the number of hidden cards
    /// they hold now (hand + face-down Spell/Trap). The chance of a kind is the hypergeometric chance that at
    /// least one remaining copy is among the hidden cards.
    /// One instance per duel; the brain feeds it at every decision and reads it when it plans on its own turn.
    /// </summary>
    public sealed class OpponentModel
    {
        private readonly Dictionary<int, int> _seen = new();
        private Matchup _matchup = Matchup.Unknown;
        private int _hidden;
        private int _publicCount;
        private readonly Func<Matchup, OpponentProfile> _profileFor;

        /// <param name="profileFor">Which list each matchup plays (default <see cref="OpponentProfiles.For"/>; Genesys brains pass <see cref="OpponentProfiles.ForGenesys"/>).</param>
        public OpponentModel(Func<Matchup, OpponentProfile>? profileFor = null) => _profileFor = profileFor ?? OpponentProfiles.For;

        public OpponentProfile Profile => _profileFor(_matchup);

        /// <summary>
        /// Interruptions whose activation condition is publicly false right now (e.g. Dimension Shifter once their GY
        /// holds a card): they are counted as unusable until the predicate says otherwise.
        /// </summary>
        public Func<int, bool>? Unusable { get; set; }

        /// <summary>Opponent cards that can hold an interruption right now (hand + face-down Spell/Trap).</summary>
        public int HiddenCards => _hidden;

        private readonly Dictionary<InterruptionKind, int> _windows = new();
        private int _windowTurn = -1, _early, _held;
        private StepTags _lastPlay;

        // Four prior observations keep one response from dominating the rest of the duel.
        public double HoldChance => (4 * RobustOptions.DefaultHold + _held) / (4 + _early + _held);

        public void NotePlay(int turn, StepTags tags)
        {
            if (turn != _windowTurn) _windows.Clear();
            _windowTurn = turn;
            _lastPlay = tags;
            if (!tags.HasFlag(StepTags.Engine)) return;
            foreach (var kind in Enum.GetValues<InterruptionKind>())
                if (StepTagRules.Hits(kind, tags))
                    _windows[kind] = _windows.GetValueOrDefault(kind) + 1;
        }

        public void Reset()
        {
            _windows.Clear();
            _lastPlay = StepTags.None;
            _windowTurn = -1;
            _early = _held = 0;
            _seen.Clear();
            _matchup = Matchup.Unknown;
            _hidden = 0;
            _publicCount = 0;
        }

        /// <param name="matchup">Matchup identified so far.</param>
        /// <param name="handCount">Cards in their hand.</param>
        /// <param name="setSpellTraps">Their face-down Spell/Trap cards.</param>
        /// <param name="publicIds">Every opponent card id visible now (GY, banishment, face-up field).</param>
        /// <param name="events">Interruptions the tracker reported at this decision (their cards count as seen).</param>
        public void Observe(Matchup matchup, int handCount, int setSpellTraps, IEnumerable<int> publicIds, IEnumerable<InterruptionEvent>? events = null)
        {
            _matchup = matchup;
            _hidden = Math.Max(0, handCount) + Math.Max(0, setSpellTraps);

            var now = new Dictionary<int, int>();
            foreach (int id in publicIds.Where(id => id > 0))
                now[id] = now.GetValueOrDefault(id) + 1;
            foreach (var e in events ?? Array.Empty<InterruptionEvent>())
            {
                if (e.CardId > 0 && !now.ContainsKey(e.CardId))
                    now[e.CardId] = 1;
                var kind = OpponentKnowledge.KindOf(e.CardId);
                if (e.Turn != _windowTurn || e.Source is not (InterruptionSource.Hand or InterruptionSource.SetCard) ||
                    kind is InterruptionKind.SearchLock or InterruptionKind.SummonDraw or InterruptionKind.SummonCount ||
                    !_lastPlay.HasFlag(StepTags.Engine) || !StepTagRules.Hits(kind, _lastPlay) ||
                    !_windows.Remove(kind, out int opportunities)) continue;
                if (opportunities > 1) _held++;
                else _early++;
            }
            // A copy seen once stays spent even after it leaves the public zones (shuffled back is rare).
            foreach (var (id, count) in now)
                _seen[id] = Math.Max(_seen.GetValueOrDefault(id), count);
            _publicCount = Math.Max(_publicCount, now.Values.Sum());
        }

        /// <summary>Copies of this card still unaccounted for (in their Deck or hidden cards).</summary>
        public int Remaining(int cardId) =>
            Unusable?.Invoke(cardId) == true ? 0 : Math.Max(0, Profile.Interruptions.GetValueOrDefault(cardId) - _seen.GetValueOrDefault(cardId));

        /// <summary>Chance that at least one hidden card is an interruption of this kind (any flag in <paramref name="kind"/>).</summary>
        public double Chance(InterruptionKind kind)
        {
            int copies = Profile.Interruptions.Where(pair => (OpponentKnowledge.KindOf(pair.Key) & kind) != 0).Sum(pair => Remaining(pair.Key));
            return AtLeastOne(copies);
        }

        /// <summary>Chance that at least one hidden card is any interruption.</summary>
        public double ChanceAny() => AtLeastOne(Profile.Interruptions.Sum(pair => Remaining(pair.Key)));

        /// <summary>Chance per single kind (only kinds this matchup plays).</summary>
        public IReadOnlyDictionary<InterruptionKind, double> Chances()
        {
            var copies = Profile.Interruptions.Keys.GroupBy(OpponentKnowledge.KindOf)
                .ToDictionary(g => g.Key, g => g.Sum(Remaining));
            var result = new Planning.Forecast(Math.Max(_hidden, Profile.DeckSize - _publicCount), _hidden, copies)
            {
                HoldChance = HoldChance,
                OnlyShifter = Remaining(91800273) > 0 && Remaining(91800273) == copies.GetValueOrDefault(InterruptionKind.GyEffect)
            };
            foreach (var kind in Enum.GetValues<InterruptionKind>().Where(k => k != InterruptionKind.None))
            {
                double p = Chance(kind);
                if (p > 0)
                    result[kind] = p;
            }
            return result;
        }

        /// <summary>Short text for the decision log.</summary>
        public string Explain()
        {
            var parts = Chances().OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key} {pair.Value:0.00}");
            return $"{Profile.Name}, {_hidden} hidden card(s), hold {HoldChance:0.00}: any {ChanceAny():0.00}" + (Chances().Count > 0 ? " (" + string.Join(", ", parts) + ")" : "");
        }

        private double AtLeastOne(int copies)
        {
            if (copies <= 0 || _hidden <= 0)
                return 0;
            int pool = Math.Max(_hidden, Profile.DeckSize - _publicCount);
            if (copies >= pool)
                return 1;
            // 1 - C(pool - copies, hidden) / C(pool, hidden)
            double none = 1;
            for (int i = 0; i < _hidden; i++)
                none *= (double)(pool - copies - i) / (pool - i);
            return Math.Clamp(1 - Math.Max(0, none), 0, 1);
        }
    }
}
