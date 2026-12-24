using BotTest.Game.AI.Opponent;

namespace BotTest.Game.AI.Planning
{
    /// <summary>One action a scoring brain can take now.</summary>
    /// <param name="Label">For the log.</param>
    /// <param name="Score">The brain's own score (higher = play first).</param>
    /// <param name="Tags">What the action does (see <see cref="StepTags"/>); <see cref="StepTags.Engine"/> marks plays worth an interruption.</param>
    /// <param name="LossIfStopped">Score the line loses if this action is stopped (same units as <paramref name="Score"/>).</param>
    /// <param name="TimingLocked">Only legal now (e.g. Pot of Extravagance at the start of Main Phase 1): never pushed back.</param>
    public sealed record ScoredOption(string Label, double Score, StepTags Tags, double LossIfStopped, bool TimingLocked = false);

    /// <param name="Index">Position of the option in the list given to Rank.</param>
    public sealed record ScoredChoice(ScoredOption Option, double Adjusted, IReadOnlyList<string> Notes, int Index)
    {
        public bool Changed => Math.Abs(Adjusted - Option.Score) > 1e-6;
    }

    // Compare each opening followed by the remaining independent actions in score order.
    // Dynamic programming spends each response at most once, never twice on the same action.
    public static class RobustScoring
    {
        public static IReadOnlyList<ScoredChoice> Rank(IEnumerable<ScoredOption> options,
            IReadOnlyDictionary<InterruptionKind, double> chances, double minChance = 0.05, double? holdChance = null)
        {
            var list = options.ToList();
            var adjusted = list.Select(o => o.Score).ToArray();
            var notes = list.Select(_ => new List<string>()).ToArray();
            var all = Enumerable.Range(0, list.Count).ToList();
            double hold = Math.Clamp(holdChance ?? (chances as Forecast)?.HoldChance ?? RobustOptions.DefaultHold, 0, 1);
            foreach (var hand in ResponseScenario.Build(chances, minChance))
            {
                var kinds = hand.First | hand.Second;
                kinds &= ~(InterruptionKind.SummonCount | InterruptionKind.SummonDraw);
                var exposed = all.Where(i => list[i].Score > 0 && list[i].Tags.HasFlag(StepTags.Engine) &&
                    Enum.GetValues<InterruptionKind>().Any(k => (kinds & k) != 0 && StepTagRules.Hits(k, list[i].Tags)))
                    .OrderByDescending(i => list[i].Score).ToList();
                if (exposed.Count < 2) continue;
                var losses = new Dictionary<int, double>();
                foreach (int first in exposed)
                {
                    var order = exposed.OrderByDescending(i => i == first).ToArray();
                    var cache = new Dictionary<(int, InterruptionKind, bool, bool), double>();
                    double Loss(int index, InterruptionKind left, bool locked, bool patient)
                    {
                        if (index == order.Length || (left == 0 && !locked)) return 0;
                        var key = (index, left, locked, patient);
                        if (cache.TryGetValue(key, out double cached)) return cached;
                        var play = list[order[index]];
                        bool search = play.Tags.HasFlag(StepTags.DeckSearch);
                        if (locked && search) return cache[key] = play.LossIfStopped + Loss(index + 1, left, true, patient);
                        bool droll = search && left.HasFlag(InterruptionKind.SearchLock);
                        double loss = Loss(index + 1, droll ? left & ~InterruptionKind.SearchLock : left, locked || droll, patient);
                        foreach (var k in new[] { hand.First, hand.Second })
                        {
                            if ((left & k) == 0 || k == InterruptionKind.SearchLock || !StepTagRules.Hits(k, play.Tags)) continue;
                            double stopped = play.LossIfStopped + Loss(index + 1, left & ~k, locked, patient);
                            if (!patient) return cache[key] = stopped;
                            loss = Math.Max(loss, stopped);
                        }
                        return cache[key] = loss;
                    }
                    losses[first] = (1 - hold) * Loss(0, kinds, false, false) + hold * Loss(0, kinds, false, true);
                }
                double best = losses.Values.Min();
                foreach (var (i, loss) in losses)
                {
                    if (list[i].TimingLocked || loss <= best + 1e-8) continue;
                    double delta = hand.Probability * (loss - best);
                    adjusted[i] -= delta;
                    notes[i].Add($"{kinds} p {hand.Probability:0.00}, hold {hold:0.00} (-{delta:0.00})");
                }
            }
            return all.Select(i => new ScoredChoice(list[i], adjusted[i], notes[i], i))
                .OrderByDescending(c => c.Adjusted).ToList();
        }
    }
}
