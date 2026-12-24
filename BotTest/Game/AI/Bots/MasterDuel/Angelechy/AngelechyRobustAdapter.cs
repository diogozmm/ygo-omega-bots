using BotTest.Game.AI.Planning;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    /// <summary>Connects the Angelechy simulator to the shared <see cref="RobustLineSelector"/>.</summary>
    internal sealed class AngelechyRobustAdapter : IRobustPlanningAdapter<Sim, PlanStep>
    {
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

        public double Evaluate(Sim state) => AngelechyPlanner.Evaluate(state, _ctx);

        public Sim Interrupt(Sim before, Sim after, PlanStep step) => AngelechyPlanner.Interrupt(before, after, step);

        public Recovery<Sim, PlanStep> Recover(Sim state, bool searchLocked)
        {
            string key = state.Signature() + (searchLocked ? "|L" : "");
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
