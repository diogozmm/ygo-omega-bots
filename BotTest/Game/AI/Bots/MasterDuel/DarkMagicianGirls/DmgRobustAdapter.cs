using BotTest.Game.AI.Planning;

namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    /// <summary>Connects the Dark Magician Girls simulator to the shared <see cref="RobustLineSelector"/>.</summary>
    internal sealed class DmgRobustAdapter : IRobustPlanningAdapter<Sim, PlanStep>
    {
        private readonly PlanContext _ctx;
        private readonly int _budget;
        private readonly Dictionary<string, Recovery<Sim, PlanStep>> _cache = new();

        public DmgRobustAdapter(PlanContext ctx, int replanBudget)
        {
            _ctx = ctx;
            _budget = replanBudget;
        }

        public int Replans { get; private set; }

        public StepTags Tags(PlanStep step) => step.Tags;

        public string Describe(PlanStep step) => step.Describe();

        public double FollowUp(Sim s) => TurnOutlook.From(s.Spells.Count(x => !x.FaceUp && x.Id is DmgCardId.DarkMagicTalisman or DmgCardId.MagicianNavigation),
            s.Hand.Count(id => id == DmgCardId.MagiciansSouls || id == DmgCardId.ChocolateMagicianGirl),
            s.Grave.Contains(DmgCardId.MagicianNavigation) && s.Mons.Any(x => x.Id == DmgCardId.DarkMagicianId && !x.Stolen) ? 1 : 0,
            s.Mons.Where(x => x.FaceUp && !x.Stolen).Select(x => x.Attack(s)), s.OppLp,
            s.Opp.Any(c => c.Monster && c.Value > 0)).Value();

        public double Evaluate(Sim state) => DmgPlanner.Evaluate(state, _ctx);

        public Sim Interrupt(Sim before, Sim after, PlanStep step) => DmgPlanner.Interrupt(before, after, step);

        public Sim Shifter(Sim before, Sim after, PlanStep step)
        {
            // Souls paid its Deck cost before Shifter resolved. The hand card is
            // banished on resolution and cannot revive the monster it sent.
            var state = Interrupt(before, after, step).Clone();
            state.GyToBanish = true;
            if (step.Kind == StepKind.SoulsHand && state.Hand.Remove(DmgCardId.MagiciansSouls))
                state.Banished.Add(DmgCardId.MagiciansSouls);
            return state;
        }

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
            var result = DmgPlanner.Plan(root, _ctx.With(_budget));
            Replans++;
            return _cache[key] = new(result.BestScore, result.Steps.Count == 0 ? null : Line(result.Candidates[0]));
        }

        /// <summary>Wraps a planner candidate as a line for the selector.</summary>
        public static PlannedLine<Sim, PlanStep> Line((List<PlanStep> Steps, List<Sim> States, double Value) candidate) =>
            new(candidate.Steps, candidate.States, candidate.Value);
    }
}
