using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    /// <summary>
    /// One step of a route in deck-independent terms. <see cref="After"/> is the plan input once the step resolved;
    /// <see cref="Stopped"/> the input when it was activated but stopped (null: nothing we model can stop it, or
    /// stopping it changes nothing the route planner reads).
    /// </summary>
    public sealed record RouteStep(string Label, StepTags Tags, Func<PlanInput, PlanInput>? After = null, Func<PlanInput, PlanInput>? Stopped = null, int Bodies = 1);

    /// <summary>
    /// Improvement 3 for the Power Patron route planner: every route is described as structured steps, and the
    /// shared <see cref="RobustLineSelector"/> compares the routes with and without the interruption the opponent
    /// likely holds, including a second answer on the fallback route. The value after an interruption is the planner's own best
    /// fallback route from that state, so a route whose connection point has a backup (Treasure, Artmage Power
    /// Patron) loses less than one that collapses.
    /// </summary>
    public static class PowerPatronRobust
    {
        private const StepTags E = StepTags.Engine;

        public static (RouteOption Best, string Log) Choose(IReadOnlyList<RouteOption> options, PlanInput root, IReadOnlyDictionary<InterruptionKind, double> chances)
        {
            var adapter = new Adapter();
            var lines = options.Select(option => (Option: option, Line: LineOf(option, root))).ToList();
            var ranked = RobustLineSelector.Rank(adapter, lines.Select(x => x.Line), chances, new RobustOptions { SummonDrawCost = 0.3, InitialSummons = root.Summons });
            var best = ranked[0];
            var chosen = lines.First(x => ReferenceEquals(x.Line, best.Line)).Option;
            string log = string.Join(" | ", ranked.Take(4).Select(a =>
            {
                var option = lines.First(x => ReferenceEquals(x.Line, a.Line)).Option;
                string hits = a.Outcomes.Count == 0 ? "nothing they likely hold stops it" :
                    string.Join("; ", a.Outcomes.Select(o => $"{o.Kind} on '{o.StepLabel}' {o.Value:0.0} (p {o.Chance:0.00})"));
                return $"{option.Route}: full {a.FullValue:0.0}, {hits} -> {a.RobustValue:0.0}";
            }));
            return (chosen, log);
        }

        private static PlannedLine<PlanInput, RouteStep> LineOf(RouteOption option, PlanInput root)
        {
            var steps = StepsFor(option.Route, root);
            var states = new List<PlanInput> { root };
            foreach (var step in steps)
                states.Add(step.After?.Invoke(states[^1]) ?? states[^1]);
            return new PlannedLine<PlanInput, RouteStep>(steps, states, option.Value);
        }

        /// <summary>The steps of a route as the brain plays them, with what each one reads and changes.</summary>
        public static List<RouteStep> StepsFor(Route route, PlanInput s)
        {
            var steps = new List<RouteStep>();
            void NsMedius(bool fromHand) => steps.Add(new RouteStep("NS Medius", StepTags.NormalSummon,
                After: x => x.With(c => { c.NormalSummonAvailable = false; if (fromHand) c.Hand.Remove(MediusThePure); c.MediusOnField = true; })));
            void MediusEffect() => steps.Add(new RouteStep("Medius: SS Nervedo", StepTags.DeckSummon | StepTags.SpecialSummon | StepTags.MonsterEffectOnField | E,
                After: x => x.With(c => { c.Used.Add($"{MediusThePure}:0"); c.Take(Nervedo); c.NervedoUp = true; c.CoreInProgress = true; }),
                Stopped: x => x.With(c => c.Used.Add($"{MediusThePure}:0"))));
            void CoreTail()
            {
                var state = steps.Aggregate(s, (x, step) => step.After?.Invoke(x) ?? x);
                void Add(string name, StepTags tags, Action<PlanInput> resolve, Action<PlanInput>? cost = null, int bodies = 1)
                {
                    PlanInput Apply(PlanInput x) => x.With(c => { cost?.Invoke(c); resolve(c); });
                    steps.Add(new RouteStep(name, tags, Apply, cost == null ? null : x => x.With(cost), bodies));
                    state = Apply(state);
                }
                const StepTags extra = StepTags.SpecialSummon | StepTags.ExtraSummon;
                const StepTags field = E | StepTags.MonsterEffectOnField;
                int discard = state.Hand.Where(PlanInput.IsSpellTrap).OrderBy(id => id == Terminus).FirstOrDefault();
                if (state.NervedoUp && discard != 0 && state.ExtraAvailable.Contains(NonFinito))
                    Add("Non-Finito: tribute Nervedo", extra, c => {
                        c.Hand.Remove(discard); c.NervedoUp = false; c.NervedoExtra = true;
                        c.ExtraAvailable.Remove(NonFinito); c.NonFinitoUp = c.ControlArtmageCard = true;
                    });
                else if (state.NervedoUp && state.ExtraAvailable.Contains(Nerva) && !state.IsUsed(Nervedo, 1) && state.Deck.Values.Sum() >= 3)
                    Add("Nervedo: Nerva", field | extra, c => {
                        c.NervedoUp = false; c.NervedoExtra = true; c.ExtraAvailable.Remove(Nerva);
                    }, c => c.Used.Add($"{Nervedo}:1"));
                if (state.NonFinitoUp && !state.ImpastoReady && state.InDeck(Impasto) && !state.IsUsed(NonFinito, 0))
                    Add("Non-Finito: Set Impasto", field, c => { c.Take(Impasto); c.ImpastoReady = true; },
                        c => c.Used.Add($"{NonFinito}:0"));
                if (state.NervedoExtra && state.InDeck(Jupredo) && !state.IsUsed(Nervedo, 2))
                    Add("Nervedo (ED): SS Jupredo", E | StepTags.DeckSummon | StepTags.SpecialSummon,
                        c => { c.Take(Jupredo); c.JupredoUp = true; }, c => c.Used.Add($"{Nervedo}:2"));
                if (state.PendulumUsed) return;
                int[] lows = { Junoldo, Nervedo, Jupredo };
                bool low = state.Low || lows.Any(state.InHand), high = state.High || state.InHand(Vidolium);
                int missing = low == high ? 0 : low ? Vidolium : lows.FirstOrDefault(state.InDeck);
                if (!state.BeyondUp && state.MediusOnField && state.JupredoUp && state.ExtraAvailable.Contains(BeyondThePendulum)
                    && missing != 0 && state.InDeck(missing) && !state.SearchLocked && state.Lp > 1200 && !state.IsUsed(BeyondThePendulum, 0))
                {
                    Add("Link Beyond the Pendulum", extra, c => {
                        c.MediusOnField = c.JupredoUp = false; c.JupredoExtra = c.BeyondUp = true; c.ExtraAvailable.Remove(BeyondThePendulum);
                    });
                    if (!state.IsUsed(Jupredo, 2) && state.InDeck(Terminus))
                        Add("Jupredo: Terminus", E | StepTags.DeckSearch, c => { c.Take(Terminus); c.Hand.Add(Terminus); },
                            c => c.Used.Add($"{Jupredo}:2"));
                    Add("Beyond: missing scale", field | StepTags.DeckSearch, c => { c.Take(missing); c.Hand.Add(missing); },
                        c => { c.Lp -= 1200; c.Used.Add($"{BeyondThePendulum}:0"); });
                }
                if (!(state.Low || lows.Any(state.InHand)) || !(state.High || state.InHand(Vidolium))) return;
                if (!state.Low && lows.Any(state.InHand))
                    Add("Low scale", StepTags.SpellTrapActivation, c => { int scale = lows.First(c.InHand); c.Hand.Remove(scale); c.Low = true; c.NervedoScale = scale == Nervedo; });
                if (!state.High && state.InHand(Vidolium))
                    Add("High scale", StepTags.SpellTrapActivation, c => { c.Hand.Remove(Vidolium); c.High = true; });
                if (state.Low && state.High && (state.NervedoExtra || state.JupredoExtra))
                    Add("Pendulum Summon", extra, c => {
                        c.PendulumUsed = true;
                        if (c.NervedoExtra) { c.NervedoUp = true; c.NervedoExtra = false; }
                        if (c.JupredoExtra && (c.BeyondUp || !c.NervedoUp)) { c.JupredoUp = true; c.JupredoExtra = false; }
                    }, bodies: state.BeyondUp && state.NervedoExtra && state.JupredoExtra ? 2 : 1);
            }
            void AddMedius(PlanInput c) { c.Take(MediusThePure); c.Hand.Add(MediusThePure); }

            switch (route)
            {
                case Route.MediusCore when s.CoreInProgress:
                    CoreTail();
                    break;
                case Route.MediusCore:
                    NsMedius(fromHand: true);
                    MediusEffect();
                    CoreTail();
                    break;
                case Route.PastLullToMedius:
                    // "The opponent cannot respond" to Past Lull: only Medius's own trigger is exposed.
                    steps.Add(new RouteStep("Past Lull: SS Medius", StepTags.DeckSummon | StepTags.SpecialSummon | StepTags.SpellTrapActivation,
                        After: x => x.With(c => { c.Hand.Remove(PastLull); c.Take(MediusThePure); c.MediusOnField = true; })));
                    MediusEffect();
                    CoreTail();
                    break;
                case Route.TerminusToMedius:
                    steps.Add(new RouteStep("Terminus: add Medius", StepTags.DeckSearch | StepTags.DeckSend | StepTags.SpellTrapActivation | E,
                        After: x => x.With(c => { c.Hand.Remove(Terminus); c.Used.Add($"{Terminus}:0"); AddMedius(c); }),
                        Stopped: x => x.With(c => { c.Hand.Remove(Terminus); c.Used.Add($"{Terminus}:0"); })));
                    NsMedius(fromHand: true);
                    MediusEffect();
                    CoreTail();
                    break;
                case Route.VandalismToMedius:
                    steps.Add(new RouteStep("Vandalism: add Medius", StepTags.DeckSearch | StepTags.SpellTrapActivation | E,
                        After: x => x.With(c => { c.Hand.Remove(Vandalism); c.ControlArtmageCard = true; AddMedius(c); }),
                        Stopped: x => x.With(c => c.Hand.Remove(Vandalism))));
                    NsMedius(fromHand: true);
                    MediusEffect();
                    CoreTail();
                    break;
                case Route.TreasureToMedius:
                    steps.Add(new RouteStep("Treasure: Vidolium to ED", StepTags.SpellTrapActivation,
                        After: x => x.With(c => { c.Hand.Remove(PendulumTreasure); c.Used.Add($"{PendulumTreasure}:0"); c.Take(Vidolium); })));
                    steps.Add(new RouteStep("Vidolium: search Terminus", StepTags.DeckSearch | E,
                        After: x => x.With(c => { c.Take(Terminus); c.Hand.Add(Terminus); }),
                        Stopped: x => x));
                    steps.Add(new RouteStep("Terminus: add Medius", StepTags.DeckSearch | StepTags.DeckSend | StepTags.SpellTrapActivation | E,
                        After: x => x.With(c => { c.Hand.Remove(Terminus); c.Used.Add($"{Terminus}:0"); AddMedius(c); }),
                        Stopped: x => x.With(c => { c.Hand.Remove(Terminus); c.Used.Add($"{Terminus}:0"); })));
                    NsMedius(fromHand: true);
                    MediusEffect();
                    CoreTail();
                    break;
                case Route.ArsMagnaToMedius:
                    int starter = s.InHand(ArsCorruption) ? ArsCorruption : ArsFinite;
                    steps.Add(new RouteStep(starter == ArsCorruption ? "Corruption: search Citrinitas" : "Finite -> Corruption: search Citrinitas", StepTags.DeckSearch | E,
                        After: x => x.With(c => { c.Hand.Remove(starter); if (starter == ArsFinite) c.Take(ArsCorruption); c.Take(Citrinitas); c.Hand.Add(Citrinitas); }),
                        Stopped: x => x.With(c => c.Hand.Remove(starter))));
                    steps.Add(new RouteStep("Citrinitas: search Medius", StepTags.DeckSearch | StepTags.SpellTrapActivation | E,
                        After: x => x.With(c => { c.Hand.Remove(Citrinitas); c.ControlArtmageCard = true; c.Used.Add($"{Citrinitas}:1"); AddMedius(c); }),
                        Stopped: x => x.With(c => { c.Hand.Remove(Citrinitas); c.ControlArtmageCard = true; c.Used.Add($"{Citrinitas}:1"); })));
                    NsMedius(fromHand: true);
                    MediusEffect();
                    CoreTail();
                    break;
                case Route.ArtmagePatronHand:
                    steps.Add(new RouteStep("NS Artmage Power Patron", StepTags.NormalSummon,
                        After: x => x.With(c => { c.NormalSummonAvailable = false; c.Hand.Remove(ArtmagePowerPatron); c.ControlArtmageCard = true; })));
                    steps.Add(new RouteStep("Patron: Fusion Non-Finito", StepTags.ExtraSummon | StepTags.SpecialSummon | StepTags.MonsterEffectOnField | E,
                        After: x => x.With(c => c.Used.Add($"{ArtmagePowerPatron}:0")),
                        Stopped: x => x.With(c => c.Used.Add($"{ArtmagePowerPatron}:0"))));
                    break;
                case Route.TreasureArtmageFusion:
                case Route.TreasureNervedoFinmel:
                    int target = route == Route.TreasureArtmageFusion ? ArtmagePowerPatron : Finmel;
                    steps.Add(new RouteStep("Treasure: Nervedo to ED", StepTags.SpellTrapActivation,
                        After: x => x.With(c => { c.Hand.Remove(PendulumTreasure); c.Used.Add($"{PendulumTreasure}:0"); c.Take(Nervedo); })));
                    steps.Add(new RouteStep($"Nervedo (ED): SS {(target == Finmel ? "Finmel" : "Artmage Power Patron")}", StepTags.DeckSummon | StepTags.SpecialSummon | E,
                        After: x => x.With(c => { c.Used.Add($"{Nervedo}:2"); c.Take(target); c.ControlArtmageCard = true; }),
                        Stopped: x => x.With(c => c.Used.Add($"{Nervedo}:2"))));
                    steps.Add(new RouteStep("Fusion / Non-Finito", StepTags.ExtraSummon | StepTags.SpecialSummon));
                    break;
                default:
                    // Running core, Ars Magna searches only, Preserve: nothing left that a single interruption reroutes.
                    break;
            }
            return steps;
        }

        private sealed class Adapter : IRobustPlanningAdapter<PlanInput, RouteStep>
        {
            private readonly Dictionary<string, Recovery<PlanInput, RouteStep>> _cache = new();

            public StepTags Tags(RouteStep step) => step.Stopped == null ? step.Tags & ~StepTags.Engine : step.Tags;
            public string Describe(RouteStep step) => step.Label;
            public int Summoned(RouteStep step) => StepTagRules.IsSummon(step.Tags) ? step.Bodies : 0;
            public bool SummonProtected(PlanInput after) => after.ImpastoReady || after.GustavReady;
            public double AfterWipe(PlanInput before, PlanInput after) => Math.Min(4, 0.8 * after.Hand.Count + (after.Low && after.High ? 1 : 0));
            public double FollowUp(PlanInput s) => TurnOutlook.From(
                (s.NervedoScale ? 1 : 0) + (s.InHand(InfiniteImpermanence) ? 1 : 0),
                s.Hand.Count(id => id is MediusThePure or Citrinitas or Vandalism),
                (s.NervedoExtra ? 1 : 0) + (s.JupredoExtra ? 1 : 0),
                s.MediusOnField ? new[] { 1800 } : Array.Empty<int>(), s.OppLp, s.OppBlocker).Value();
            public double Evaluate(PlanInput state) => Recover(state, false).Value;
            public PlanInput Interrupt(PlanInput before, PlanInput after, RouteStep step) => step.Stopped?.Invoke(before) ?? before;

            public Recovery<PlanInput, RouteStep> Recover(PlanInput state, bool searchLocked)
            {
                var input = searchLocked ? state.With(c => c.SearchLocked = true) : state;
                string key = input.Signature();
                if (!_cache.TryGetValue(key, out var value))
                {
                    var plan = PowerPatronPlanner.Plan(input);
                    var best = plan.Considered.First(o => o.Route == plan.Route && o.Value == plan.Value);
                    var line = LineOf(best, input);
                    double score = plan.Value;
                    if (input.CoreInProgress && best.Route == Route.MediusCore)
                    {
                        var end = line.States[^1];
                        score = Math.Min(score, 3 + (end.NonFinitoUp ? 2 : 0) + (end.ImpastoReady ? 3 : 0)
                            + (end.JupredoUp ? 1 : 0) + (end.PendulumUsed ? 3 : 0));
                    }
                    _cache[key] = value = new(score, new PlannedLine<PlanInput, RouteStep>(line.Steps, line.States, score));
                }
                return value;
            }
        }
    }
}
