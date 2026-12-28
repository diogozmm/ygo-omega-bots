using BotTest.Game.AI.Opponent;

namespace BotTest.Game.AI.Planning
{
    /// <summary>A line found by a planner: its steps, the simulated state before each step and after the last one, and its value.</summary>
    public sealed class PlannedLine<TState, TStep>
    {
        public PlannedLine(IReadOnlyList<TStep> steps, IReadOnlyList<TState> states, double value)
        {
            if (states.Count != steps.Count + 1)
                throw new ArgumentException("states must hold the root plus one state after each step");
            Steps = steps;
            States = states;
            Value = value;
        }

        public IReadOnlyList<TStep> Steps { get; }
        /// <summary>States[0] is the root, States[i + 1] the state after Steps[i].</summary>
        public IReadOnlyList<TState> States { get; }
        public double Value { get; }
    }

    /// <summary>What a deck's planner must provide so lines can be judged against interruptions.</summary>
    public interface IRobustPlanningAdapter<TState, TStep>
    {
        StepTags Tags(TStep step);
        string Describe(TStep step);
        double Evaluate(TState state);
        double FollowUp(TState state) => 0;
        bool SummonProtected(TState after) => false;
        int Summoned(TStep step) => StepTagRules.IsSummon(Tags(step)) ? 1 : 0;
        double AfterWipe(TState before, TState after) => Evaluate(before);
        /// <summary>
        /// The state after <paramref name="step"/> was activated but stopped: its costs are paid and its
        /// once-per-turn is spent (compare <paramref name="before"/> and <paramref name="after"/>), its effect
        /// is not applied.
        /// </summary>
        TState Interrupt(TState before, TState after, TStep step);
        TState Shifter(TState before, TState after, TStep step) => Interrupt(before, after, step);
        /// <summary>Value of the best continuation from <paramref name="state"/> (reduced budget).</summary>
        Recovery<TState, TStep> Recover(TState state, bool searchLocked);
    }

    public sealed record Recovery<TState, TStep>(double Value, PlannedLine<TState, TStep>? Line);

    public sealed class RobustOptions
    {
        // Prior, not an observed frequency. 0 always takes the first window, 1 always waits for maximum damage.
        public const double DefaultHold = 0.35;
        public double? HoldChance { get; init; }
        /// <summary>Kinds below this chance are ignored.</summary>
        public double MinChance { get; init; } = 0.05;
        /// <summary>Value lost per summon after a Maxx "C" / Mulcharmy (one card for them each time).</summary>
        public double SummonDrawCost { get; init; } = 0.6;
        /// <summary>The summon that triggers Nibiru-like effects.</summary>
        public int InitialSummons { get; init; }
        public int SummonCountLimit { get; init; } = 5;
    }

    /// <summary>What one interruption kind does to a line.</summary>
    public sealed record KindOutcome(InterruptionKind Kind, double Chance, int StepIndex, string StepLabel, double Value);

    public sealed class LineAssessment<TState, TStep>
    {
        public LineAssessment(PlannedLine<TState, TStep> line, double robustValue, IReadOnlyList<KindOutcome> outcomes)
        {
            Line = line;
            RobustValue = robustValue;
            Outcomes = outcomes;
        }

        public PlannedLine<TState, TStep> Line { get; }
        public double FullValue => Line.Value;
        /// <summary>Expected value when the opponent may stop the line with the interruptions they likely hold.</summary>
        public double RobustValue { get; }
        public IReadOnlyList<KindOutcome> Outcomes { get; }

        public string Describe(Func<TStep, string> describe)
        {
            string first = Line.Steps.Count > 0 ? describe(Line.Steps[0]) : "stop";
            if (Outcomes.Count == 0)
                return $"{first}: full {FullValue:0.0}, nothing they likely hold stops it -> {RobustValue:0.0}";
            var hits = Outcomes.Select(o => $"{o.Kind} on '{o.StepLabel}' {o.Value:0.0} (p {o.Chance:0.00})");
            return $"{first}: full {FullValue:0.0}, {string.Join("; ", hits)} -> {RobustValue:0.0}";
        }
    }

    /// <summary>Compare immediate responses with a patient opponent. Recompute legal steps after every stop.</summary>
    public static class RobustLineSelector
    {
        public static IReadOnlyList<LineAssessment<TState, TStep>> Rank<TState, TStep>(
            IRobustPlanningAdapter<TState, TStep> adapter, IEnumerable<PlannedLine<TState, TStep>> candidates,
            IReadOnlyDictionary<InterruptionKind, double> chances, RobustOptions? options = null) =>
            candidates.Select(line => Assess(adapter, line, chances, options))
                .OrderByDescending(a => a.RobustValue).ThenByDescending(a => a.FullValue).ToList();

        private sealed record Hit(InterruptionKind Kind, int Index, string Label, double Value, int ExtraDraws = 0);

        public static LineAssessment<TState, TStep> Assess<TState, TStep>(
            IRobustPlanningAdapter<TState, TStep> adapter, PlannedLine<TState, TStep> line,
            IReadOnlyDictionary<InterruptionKind, double> chances, RobustOptions? options = null)
        {
            options ??= new();
            double hold = Math.Clamp(options.HoldChance ?? (chances as Forecast)?.HoldChance ?? RobustOptions.DefaultHold, 0, 1);
            var outcomes = new List<KindOutcome>();
            double value = line.Value;
            foreach (var hand in ResponseScenario.Build(chances, options.MinChance))
            {
                var early = Simulate(line, hand.First, hand.Second, false, options.InitialSummons, false);
                if (early == null) continue;
                var patient = hold > 0 ? Simulate(line, hand.First, hand.Second, true, options.InitialSummons, false) : early;
                if (patient == null || patient.Value >= early.Value - 1e-8)
                    Record(early, hand.Probability);
                else
                {
                    Record(early, hand.Probability * (1 - hold));
                    Record(patient with { Label = "held: " + patient.Label }, hand.Probability * hold);
                }
            }
            // Only credit the projected end board on branches where the route survives.
            if (line.Steps.Count > 0 && line.Value < 100 && chances.Any(p => p.Value >= options.MinChance && p.Value > 0))
            {
                double survives = Math.Clamp(1 - outcomes.Sum(o => o.Chance), 0, 1);
                value += survives * (adapter.FollowUp(line.States[^1]) - adapter.FollowUp(line.States[0]));
            }
            return new(line, value, outcomes);

            void Record(Hit hit, double p)
            {
                if (p <= 0) return;
                value -= p * (line.Value - hit.Value);
                outcomes.Add(new(hit.Kind, p, hit.Index, hit.Label, hit.Value));
            }

            static bool Special(StepTags t) => (t & (StepTags.SpecialSummon | StepTags.ExtraSummon | StepTags.DeckSummon)) != 0;

            Hit? Simulate(PlannedLine<TState, TStep> path, InterruptionKind a, InterruptionKind b,
                bool patient, int summons, bool locked)
            {
                var tags = path.Steps.Select(adapter.Tags).ToArray();
                // Draw pressure is continuous, not a negate. Charge special summons only.
                if (a == InterruptionKind.SummonDraw || b == InterruptionKind.SummonDraw)
                {
                    var other = a == InterruptionKind.SummonDraw ? b : a;
                    var hit = other == 0 ? null : Simulate(path, other, 0, patient, summons, locked);
                    int end = hit?.Index ?? tags.Length;
                    int count = tags.Take(end).Count(Special) + (hit?.ExtraDraws ?? 0);
                    if (count == 0) return hit;
                    int start = Array.FindIndex(tags, Special);
                    if (start < 0) start = hit!.Index;
                    return new(InterruptionKind.SummonDraw, start, $"draw x{count}" + (hit == null ? "" : $" + {hit.Kind} on {hit.Label}"),
                        (hit?.Value ?? path.Value) - options.SummonDrawCost * count);
                }

                var windows = new List<(int Index, InterruptionKind Kind)>();
                foreach (var k in new[] { a, b })
                {
                    if (k == 0) continue;
                    if (k == InterruptionKind.SummonCount)
                    {
                        int n = summons;
                        for (int at = 0; at < tags.Length; at++)
                        {
                            int extra = adapter.Summoned(path.Steps[at]);
                            n += extra;
                            if (extra == 0 || n < options.SummonCountLimit || adapter.SummonProtected(path.States[at + 1])) continue;
                            windows.Add((at, k));
                            break;
                        }
                    }
                    else if (k == InterruptionKind.SearchLock)
                    {
                        // Droll resolves after the first addition, including an effect draw.
                        static bool Adds(StepTags t) => (t & (StepTags.DeckSearch | StepTags.Draw)) != 0;
                        int at = Array.FindIndex(tags, Adds);
                        if (at >= 0 && (b != 0 || tags.Skip(at + 1).Any(Adds)))
                            windows.Add((at, k));
                    }
                    else
                    {
                        bool Eligible(StepTags t) => (t & StepTags.Engine) != 0 && StepTagRules.Hits(k, t);
                        int first = Array.FindIndex(tags, Eligible);
                        if (first < 0) continue;
                        windows.Add((first, k));
                        if (patient)
                            for (int j = first + 1; j < tags.Length; j++)
                                if (Eligible(tags[j])) windows.Add((j, k));
                    }
                }
                Hit? worst = null;
                foreach (var (i, k) in windows.OrderBy(w => w.Index).ThenBy(w => w.Kind is InterruptionKind.SearchLock or InterruptionKind.SummonCount))
                {
                    // A lock or a summon threshold cannot be moved to a later window.
                    if (windows.Any(w => w.Index < i && w.Kind is InterruptionKind.SearchLock or InterruptionKind.SummonCount)) break;
                    var step = path.Steps[i];
                    string label = adapter.Describe(step);
                    int extraDraws = 0;
                    double score;
                    if (k == InterruptionKind.SummonCount)
                        score = adapter.AfterWipe(path.States[i], path.States[i + 1]);
                    else
                    {
                        bool droll = k == InterruptionKind.SearchLock;
                        var state = droll ? path.States[i + 1] :
                            k == InterruptionKind.GyEffect && chances is Forecast { OnlyShifter: true }
                                ? adapter.Shifter(path.States[i], path.States[i + 1], step)
                                : adapter.Interrupt(path.States[i], path.States[i + 1], step);
                        var recovery = adapter.Recover(state, locked || droll);
                        score = recovery.Value;
                        extraDraws = (droll && Special(tags[i]) ? 1 : 0) + (recovery.Line?.Steps.Count(s => Special(adapter.Tags(s))) ?? 0);
                        var next = k == a ? b : a;
                        if (next != 0 && recovery.Line is { } continuation)
                        {
                            int done = summons + path.Steps.Take(i + (droll ? 1 : 0)).Sum(adapter.Summoned);
                            var second = Simulate(continuation, next, 0, patient, done, locked || droll);
                            if (second != null)
                            {
                                score = Math.Min(score, second.Value);
                                label += $" -> {second.Kind} on {second.Label}";
                            }
                        }
                    }
                    if (worst == null || score < worst.Value) worst = new(k, i, label, Math.Min(score, path.Value), extraDraws);
                    if (!patient) break;
                }
                return worst;
            }
        }
    }
}
