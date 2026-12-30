using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    /// <summary>Connects the Angelechy simulator to the shared <see cref="RobustLineSelector"/>.</summary>
    internal sealed class AngelechyRobustAdapter : IRobustPlanningAdapter<Sim, PlanStep>
    {
        // A prior for unknown face-down responses, independent of the opponent's deck profile.
        private const double RemovalChancePerSet = 0.20;
        private const double FailedStarterPenalty = 0.50;
        private readonly PlanContext _ctx;
        private readonly int _budget;
        private readonly Dictionary<string, Recovery<Sim, PlanStep>> _cache = new();

        public AngelechyRobustAdapter(PlanContext ctx, int replanBudget)
        {
            _ctx = ctx;
            _budget = replanBudget;
        }

        /// <summary>Replans actually searched (cache misses) and nodes spent, for the log.</summary>
        public int Replans { get; private set; }
        public int Nodes { get; private set; }

        public StepTags Tags(PlanStep step) => step.Tags;

        public string Describe(PlanStep step) => step.Describe();

        public double FollowUp(Sim s) => TurnOutlook.From(s.Sets.Count(x => AngelechyCardId.IsTrap(x.Id)),
            s.Hand.Count(AngelechyCardId.IsAngelechySpellTrap),
            s.Grave.Distinct().Count(id => id is AngelechyCardId.StrategyScore or AngelechyCardId.Disturbance or AngelechyCardId.BrilliantMove),
            s.Mons.Where(x => !x.Temp && !x.FaceDown).Select(x => x.LiveAttack ?? AngelechyCardId.Attack(x.Id)), _ctx.OppLp,
            s.Opp.Any(c => c.Monster && c.Value > 0)).Value();

        public double Evaluate(Sim state) => AngelechyPlanner.Evaluate(state, _ctx);

        public Sim Interrupt(Sim before, Sim after, PlanStep step) => AngelechyPlanner.Interrupt(before, after, step);

        public IReadOnlyList<LineAssessment<Sim, PlanStep>> Rank(IEnumerable<PlannedLine<Sim, PlanStep>> candidates,
            IReadOnlyDictionary<InterruptionKind, double> chances) =>
            candidates.Select(line => AssessProblemRemoval(RobustLineSelector.Assess(this, line, chances)))
                .OrderByDescending(result => result.RobustValue).ThenByDescending(result => result.FullValue).ToList();

        private LineAssessment<Sim, PlanStep> AssessProblemRemoval(LineAssessment<Sim, PlanStep> assessment)
        {
            var line = assessment.Line;
            for (int index = 0; index < line.Steps.Count; index++)
            {
                var step = line.Steps[index];
                var before = line.States[index];
                if (step.Kind != StepKind.ProblemIgnition || before.OppSetCount == 0)
                    continue;

                double chance = 1 - Math.Pow(1 - RemovalChancePerSet, before.OppSetCount);
                var interrupted = InterruptProblemRemoval(before, step);
                var replan = Recover(interrupted, interrupted.SearchLocked);
                double recovery = Math.Min(assessment.RobustValue, replan.Value);
                var outcomes = assessment.Outcomes.Select(outcome => outcome with { Chance = outcome.Chance * (1 - chance) }).ToList();
                bool noContinuation = replan.Value - Evaluate(interrupted) <= AngelechyPlanner.ContinueMargin;
                string label = $"set S/T removes Problem: {Describe(step)}" + (noContinuation ? " (no continuation)" : "");
                outcomes.Add(new(InterruptionKind.FieldActivation, chance, index, label, recovery));
                double loss = assessment.RobustValue - recovery;
                double value = assessment.RobustValue - chance * loss;
                // Prefer a playable line over a high ceiling when paying the cost can end the turn.
                if (noContinuation)
                    value -= FailedStarterPenalty * chance * (1 - chance) * loss;
                return new(line, value, outcomes);
            }
            return assessment;
        }

        internal static Sim InterruptProblemRemoval(Sim before, PlanStep step)
        {
            var interrupted = before.Clone();
            interrupted.Hand.Remove(step.Discard);
            interrupted.ToGrave(step.Discard);
            interrupted.Used.Add("P_IGN");
            interrupted.Field = 0;
            interrupted.Steps.Add(step.Clone());
            // The response is spent, so it cannot stop or be removed by the recovery line.
            interrupted.Opp.Remove(interrupted.Opp.First(target => target.SetSpellTrap));
            return interrupted;
        }

        public Recovery<Sim, PlanStep> Recover(Sim state, bool searchLocked)
        {
            string key = state.Signature(_ctx.AddPenalty > 0) + (searchLocked ? "|L" : "");
            if (_cache.TryGetValue(key, out var cached))
                return cached;
            var root = state;
            if (searchLocked)
            {
                root = state.Clone();
                root.SearchLocked = true;
            }
            var result = AngelechyPlanner.Plan(root, _ctx.With(_budget, searchLocked));
            Replans++;
            Nodes += result.Nodes;
            return _cache[key] = new(result.BestScore, AngelechyPlanner.LineOf(result));
        }
    }
}
