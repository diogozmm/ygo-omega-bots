using BotTest.Game.AI.Opponent;

namespace BotTest.Game.AI.Planning;

// Preserve the population behind the marginals. One hidden card cannot provide two answers.
internal sealed class Forecast(int pool, int hidden, Dictionary<InterruptionKind, int> copies)
    : Dictionary<InterruptionKind, double>
{
    public double HoldChance { get; init; }
    public bool OnlyShifter { get; init; }
    public int Pool { get; } = Math.Max(pool, copies.Values.Sum());
    public int Hidden { get; } = hidden;
    public Dictionary<InterruptionKind, int> Copies { get; } = copies;
}

internal readonly record struct ResponseScenario(InterruptionKind First, InterruptionKind Second, double Probability)
{
    // Keep the first two distinct kinds drawn. Once we have seen just A, all copies
    // of every other kind are still in the pool, irrespective of duplicate As.
    public static IEnumerable<ResponseScenario> Build(IReadOnlyDictionary<InterruptionKind, double> chances, double min)
    {
        var kinds = chances.Where(p => p.Value >= min && p.Value > 0 && p.Key != InterruptionKind.None)
            .OrderByDescending(p => p.Value).ThenBy(p => p.Key).Select(p => p.Key).ToArray();
        var states = new Dictionary<(InterruptionKind A, InterruptionKind B), double> { [(0, 0)] = 1 };
        var forecast = chances as Forecast;
        // Synthetic inputs without a population use independent Bernoulli events.
        for (int i = 0; i < (forecast?.Hidden ?? kinds.Length); i++)
        {
            var next = new Dictionary<(InterruptionKind, InterruptionKind), double>();
            void Add((InterruptionKind, InterruptionKind) key, double p)
            {
                if (p > 0) next[key] = next.GetValueOrDefault(key) + p;
            }
            foreach (var (state, mass) in states)
            {
                double stay = 1;
                if (state.B == 0)
                {
                    foreach (var k in forecast == null ? new[] { kinds[i] } : kinds)
                    {
                        if (k == state.A) continue;
                        double p = forecast == null ? Math.Min(1, chances[k]) : (double)forecast.Copies[k] / (forecast.Pool - i);
                        stay -= p;
                        Add(state.A == 0 ? (k, 0) : (int)k < (int)state.A ? (k, state.A) : (state.A, k), mass * p);
                    }
                }
                Add(state, mass * stay);
            }
            states = next;
        }
        foreach (var (state, mass) in states)
            if (state.A != 0 && mass > 1e-10) yield return new(state.A, state.B, mass);
    }
}
