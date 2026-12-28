using BotTest.Game.AI.Planning;

namespace BotTest.Game.AI.Bots.MasterDuel.Elfnote
{
    /// <summary>Connects the Elfnote simulator to the shared <see cref="RobustLineSelector"/>.</summary>
    internal sealed class ElfnoteRobustAdapter : IRobustPlanningAdapter<Sim, PlanStep>
    {
        private readonly PlanContext _ctx;
        private readonly int _budget;
        private readonly Dictionary<string, Recovery<Sim, PlanStep>> _cache = new();

        public ElfnoteRobustAdapter(PlanContext ctx, int replanBudget)
        {
            _ctx = ctx;
            _budget = replanBudget;
        }

        public int Replans { get; private set; }
        public int Nodes { get; private set; }

        public StepTags Tags(PlanStep step) => step.Tags;

        public string Describe(PlanStep step) => step.Describe();

        public double FollowUp(Sim s) => TurnOutlook.From(s.Sets.Count(id => id is ElfnoteCardId.InfiniteImpermanence or ElfnoteCardId.Typhoon),
            s.Hand.Count(ElfnoteCardId.IsElfnoteMonster),
            (s.Rhap && s.Grave.Any(ElfnoteCardId.IsElfnoteMonster) ? 1 : 0) +
            (s.Grave.Contains(ElfnoteCardId.MediusThePure) && s.Hand.Count > 0 ? 1 : 0),
            s.Mons.Where(x => !x.FaceDown).Select(x => ElfnoteCardId.Attack(x.Id)), _ctx.OppLp,
            s.Opp.Any(c => c.Monster && c.Value > 0)).Value();

        public double Evaluate(Sim state) => ElfnotePlanner.Evaluate(state, _ctx);

        public Sim Interrupt(Sim before, Sim after, PlanStep step) => ElfnotePlanner.Interrupt(before, after, step);

        public Recovery<Sim, PlanStep> Recover(Sim state, bool searchLocked)
        {
            string key = state.Signature() + (searchLocked ? "|L" : "");
            if (_cache.TryGetValue(key, out var cached))
                return cached;
            var root = state.Clone();
            if (searchLocked)
                root.SearchLocked = true;
            var result = ElfnotePlanner.Plan(root, _ctx.With(_budget, searchLocked));
            Replans++;
            Nodes += result.Nodes;
            return _cache[key] = new(result.BestScore, ElfnotePlanner.LineOf(result));
        }
    }
}
