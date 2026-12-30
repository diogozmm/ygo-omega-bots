using BotTest.Game.AI.Planning;
using BotTest.Game.AI.Opponent;
using System.Text;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    /// <summary>
    /// Abstract model of the Angelechy engine used to plan whole turns. It knows the card texts that matter
    /// for sequencing (costs, "placed" triggers once per turn, zones, Opposition / Seneschal, Verdict 5+,
    /// Endgame thresholds, search locks) and searches the reachable boards depth-first. Every node is also a
    /// candidate stopping point, so the planner directly answers "keep going or stop and keep the cards".
    /// The model only uses public information plus our own hand / Extra Deck; the opponent is a list of
    /// threat values. It assumes our next action resolves: interruptions are handled by re-planning after
    /// every chain.
    /// </summary>
    internal enum StepKind
    {
        ActivateField,
        ProblemIgnition,
        StrategyScore,
        Opposition,
        OpeningE4,
        BrilliantMove,
        BrilliantMoveGy,
        VerdictGy,
        DisturbanceGy,
        StrategyScoreGy,
        FoolishBurial,
        Terraforming,
        EndgameSummon,
        Synchro,
        MonsterEffect,
        VerdictActivate,
        DisturbanceActivate,
        SetVerdictForEndgame,
        // Genesys list
        NormalSummon,       // Checkker (empty field) or Planet Pathfinder
        CheckkerTribute,    // tribute Checkker: Special Summon Planet Pathfinder from the Deck
        PathfinderTribute,  // tribute Planet Pathfinder: add a Field Spell (Angelechy Problem)
        CheckkerGy,         // banish Checkker from the GY + discard 1: Iron Rubble Token
        TrapTune,           // Traptantalizing Tune: discard a Normal Trap, draw 2
        TrapTuneGy,         // banish Tune: a banished Normal Trap to the bottom of the Deck
        DoomedDragon,       // send 2 placed pieces: Snake-Eyes Doomed Dragon, place a face-up monster
        Typhoon             // destroy a face-up Spell/Trap
    }

    internal sealed class PlanStep
    {
        public StepKind Kind;
        public int Card;
        public int Discard;
        public int Give;
        public int FieldChoice;
        public int Return;
        public List<int> Summons = new();
        public List<int> Places = new();
        public bool ReplacementDraw;
        public List<int> Searches = new();
        public List<int> Sends = new();
        public List<int> CostSends = new();
        public List<int> Materials = new();
        /// <summary>Deck-independent description of the step (filled for candidate lines, see AngelechyPlanner.TagsOf).</summary>
        public StepTags Tags;

        public PlanStep Clone() => new()
        {
            Kind = Kind, Card = Card, Tags = Tags, ReplacementDraw = ReplacementDraw, Discard = Discard, Give = Give, FieldChoice = FieldChoice, Return = Return,
            Summons = new List<int>(Summons), Places = new List<int>(Places), Searches = new List<int>(Searches),
            Sends = new List<int>(Sends), CostSends = new List<int>(CostSends), Materials = new List<int>(Materials)
        };

        public string Describe()
        {
            var sb = new StringBuilder(Kind.ToString());
            if (Card != 0) sb.Append(' ').Append(Short(Card));
            if (Discard != 0) sb.Append(" discard ").Append(Short(Discard));
            if (Give != 0) sb.Append(" give ").Append(Short(Give));
            if (FieldChoice != 0) sb.Append(" field ").Append(Short(FieldChoice));
            if (Return != 0) sb.Append(" return ").Append(Short(Return));
            if (CostSends.Count > 0) sb.Append(" send ").Append(string.Join("/", CostSends.Select(Short)));
            if (Materials.Count > 0) sb.Append(" mats ").Append(string.Join("+", Materials.Select(Short)));
            if (Summons.Count > 0) sb.Append(" SS ").Append(string.Join("/", Summons.Select(Short)));
            if (Places.Count > 0) sb.Append(" place ").Append(string.Join(">", Places.Select(Short)));
            if (ReplacementDraw) sb.Append(" search -> possible draw");
            if (Searches.Count > 0) sb.Append(" add ").Append(string.Join("/", Searches.Select(Short)));
            if (Sends.Count > 0) sb.Append(" deck->GY ").Append(string.Join("/", Sends.Select(Short)));
            return sb.ToString();
        }

        public static string Short(int id) => TryGetName(id, out var name) ? name.Replace("Angelechy ", "") : $"#{id}";
    }

    internal sealed class SimMonster
    {
        public int Id;
        public bool Negated;
        public bool FaceDown;
        public bool Temp;   // summoned by Seneschal: negated, returns to the Extra Deck when it leaves
        public bool Emz;
        public int BonusAtk;
        public int? Defense, LiveAttack;
        public int Seq = -1;  // zone; Omega places center-out (2,1,3,0,4) whatever the bot asks

        public int Column => Seq switch { 5 => 1, 6 => 3, _ => Seq };
        public bool CanUseEffect => !FaceDown && !Negated;

        public SimMonster Clone() => (SimMonster)MemberwiseClone();
    }

    internal sealed class SimSet
    {
        public int Id;
        public bool Ready;  // can be activated this turn
    }

    internal sealed class OppTarget
    {
        public double Value;
        public int Atk;
        public int Id, Def;
        public bool AttackPosition = true, Disabled, Material;
        public Planning.DefensiveSimulator.Threat Threat => new(Atk, Id, Disabled, Material);
        public bool Monster;
        public bool Emz;
        public bool SetSpellTrap;
        public int Column = -1; // seen from our side (their zone t is our column 4 - t)
        public bool FaceUp = true;
        public bool Exo;        // face-up Exosister main monster: transforms into an Xyz when a card leaves our GY

        public bool Unaffected, ReplacesSearch, AvoidBanish;
        public bool Banishable => !Unaffected && !AvoidBanish && Value > 0;

        public OppTarget Clone() => (OppTarget)MemberwiseClone();
    }

    internal sealed class PlanContext
    {
        public Matchup Matchup;
        public bool OpponentTurn;          // planning quick effects only
        public bool AllowHandE4;           // opponent's first-turn Standby Phase, we go second
        public bool CanAttackAfter;        // our Main Phase 1 with a Battle Phase available
        public int MyLp = 8000;
        public int OppLp = 8000;
        public double ExosisterGyPenalty;  // value lost per card moved out of our GY (instant Exosister Xyz)
        public int OppHandCount = -1;
        public double AddPenalty; // public effect rewarding the opponent for each non-draw addition
        public bool SearchLocked;
        public bool NoDraw;
        public int NodeBudget = 30000;
        public PlanContext With(int nodeBudget, bool searchLocked) => new()
        {
            Matchup = Matchup, OpponentTurn = OpponentTurn, AllowHandE4 = AllowHandE4, CanAttackAfter = CanAttackAfter,
            MyLp = MyLp, OppLp = OppLp, ExosisterGyPenalty = ExosisterGyPenalty, SearchLocked = SearchLocked || searchLocked, NoDraw = NoDraw,
            OppHandCount = OppHandCount, AddPenalty = AddPenalty, NodeBudget = nodeBudget
        };
    }

    internal sealed class Sim
    {
        public List<int> Hand = new();
        public List<int> Grave = new();
        public List<int> GraveSentThisTurn = new();
        public List<int> Banished = new();
        public List<int> Placed = new();
        public List<SimSet> Sets = new();
        public List<SimMonster> Mons = new();
        public Dictionary<int, int> Deck = new();
        public Dictionary<int, int> Extra = new();
        public int Field;
        public HashSet<string> Used = new();
        public bool SearchLocked;
        public bool NoDraw;
        public bool BanishInstead;
        public bool SenOnOpp;
        public int SenColumn = -1;
        public bool SenInEmz;
        public List<int> OppFreeZones = new() { 0, 1, 2, 3, 4 };
        public int OppGifts;
        public List<OppTarget> Opp = new();
        public double Bonus;
        public int GyMoves;
        public int Draws;
        public int NonDrawAdds;

        public bool SearchReplacement => Opp.Any(o => o.ReplacesSearch);

        // Treat an optional opposing replacement as used. Re-read Omega after
        // resolution. An unknown draw cannot pay a specific future cost.
        public void ResolveSearch(int id, bool fromGrave = false)
        {
            if (SearchReplacement)
            {
                Steps[^1].ReplacementDraw = true;
                if (!NoDraw && !SearchLocked) Draws++;
                return;
            }
            if (fromGrave) { Grave.Remove(id); LeaveGrave(); }
            else TakeDeck(id);
            Hand.Add(id);
            Steps[^1].Searches.Add(id);
            NonDrawAdds++;
        }

        public int OppGraveSpellTraps;
        public bool DynamicExo;          // variant flag (see AngelechyVariant.DynamicExosisterModel)
        public double ExoTransformCost;  // what one free Exosister Xyz costs us, after the answers we hold
        public int ExoTransforms;
        public List<PlanStep> Steps = new();

        public int FreeSt => Math.Max(0, 5 - Placed.Count - Sets.Count);
        public int FreeMmz => Math.Max(0, 5 - Mons.Count(m => !m.Emz));
        public bool EmzFree => !Mons.Any(m => m.Emz);
        public int OppSetCount => Opp.Count(target => target.SetSpellTrap);
        public int Ex(int id) => Extra.GetValueOrDefault(id);
        public int Dk(int id) => Deck.GetValueOrDefault(id);
        public bool InHand(int id) => Hand.Contains(id);
        public bool InGrave(int id) => Grave.Contains(id);
        public int AngelechyMonsterCards => Placed.Count + Mons.Count(m => !m.FaceDown && IsPiece(m.Id)) + (SenOnOpp ? 1 : 0) + OppGifts;
        public int FairyInGrave => Grave.Count(IsFairySynchro);

        public Sim Clone()
        {
            var s = new Sim
            {
                Hand = new List<int>(Hand), Grave = new List<int>(Grave), GraveSentThisTurn = new List<int>(GraveSentThisTurn),
                Banished = new List<int>(Banished), Placed = new List<int>(Placed),
                Sets = Sets.Select(x => new SimSet { Id = x.Id, Ready = x.Ready }).ToList(),
                Mons = Mons.Select(m => m.Clone()).ToList(),
                Deck = new Dictionary<int, int>(Deck), Extra = new Dictionary<int, int>(Extra),
                Field = Field, Used = new HashSet<string>(Used), SearchLocked = SearchLocked, NoDraw = NoDraw,
                BanishInstead = BanishInstead, SenOnOpp = SenOnOpp, SenColumn = SenColumn, SenInEmz = SenInEmz,
                OppFreeZones = new List<int>(OppFreeZones), OppGifts = OppGifts, Opp = Opp.Select(o => o.Clone()).ToList(),
                Bonus = Bonus, GyMoves = GyMoves, Draws = Draws, NonDrawAdds = NonDrawAdds, OppGraveSpellTraps = OppGraveSpellTraps,
                DynamicExo = DynamicExo, ExoTransformCost = ExoTransformCost, ExoTransforms = ExoTransforms,
                Steps = Steps.Select(st => st.Clone()).ToList()
            };
            return s;
        }

        private static readonly int[] CenterOut = { 2, 1, 3, 0, 4 };

        /// <summary>Puts a monster on the field where Omega will actually put it (center-out, first free).</summary>
        public void PlaceMonster(SimMonster m)
        {
            if (m.Seq < 0)
            {
                if (m.Emz)
                    m.Seq = Mons.Any(x => x.Seq == 5) ? 6 : 5;
                else
                    m.Seq = CenterOut.FirstOrDefault(seq => !Mons.Any(x => x.Seq == seq), -1);
            }
            Mons.Add(m);
        }

        /// <summary>A monster we send to their field lands in their lowest free Main Monster Zone (observed in Omega).</summary>
        public int TakeOppZone()
        {
            if (OppFreeZones.Count == 0)
                return -1;
            int zone = OppFreeZones.Min();
            OppFreeZones.Remove(zone);
            return 4 - zone;
        }

        public void ReleaseOppZone(int column)
        {
            int zone = 4 - column;
            if (zone is >= 0 and < 5 && !OppFreeZones.Contains(zone))
                OppFreeZones.Add(zone);
        }

        /// <summary>
        /// A card leaves our GY. With the dynamic Exosister model the first face-up Exosister becomes an Xyz here:
        /// the free Xyz costs <see cref="ExoTransformCost"/> and stays on their field as a stronger target, so a line
        /// that banishes the Exosister first, or answers the Xyz afterwards, beats one that just feeds it.
        /// GY moves later in the line cost a little less, so plays that can draw out their other responses go first.
        /// </summary>
        public void LeaveGrave()
        {
            GyMoves++;
            if (!DynamicExo)
                return;
            var exo = Opp.FirstOrDefault(o => o.Exo && o.Value > 0);
            if (exo == null)
                return;
            exo.Exo = false;
            exo.Value = 6.5;   // Exosister Xyz (Mikailis / Kaspitell / Gibrine...)
            exo.Atk = 2500;
            ExoTransforms++;
            Bonus -= ExoTransformCost + 0.15 * Math.Max(0, 1 - Steps.Count / 12.0);
        }

        public void ToGrave(int id)
        {
            Grave.Add(id);
            GraveSentThisTurn.Add(id);
        }

        public void TakeExtra(int id) => Extra[id] = Ex(id) - 1;
        public void ReturnExtra(int id) => Extra[id] = Ex(id) + 1;
        public void TakeDeck(int id) => Deck[id] = Dk(id) - 1;

        public string Signature(bool trackAdds = false)
        {
            var sb = new StringBuilder();
            void L(IEnumerable<int> ids) { foreach (int id in ids.OrderBy(x => x)) sb.Append(id).Append(','); sb.Append('|'); }
            L(Hand); L(Grave); L(Banished); L(Placed);
            foreach (var st in Sets.OrderBy(x => x.Id)) sb.Append(st.Id).Append(st.Ready ? 'r' : 'n').Append(',');
            sb.Append('|');
            foreach (var m in Mons.OrderBy(x => x.Id))
                sb.Append(m.Id).Append(m.Temp ? 't' : m.Negated ? 'n' : 'a').Append(m.Emz ? 'e' : 'm').Append(m.FaceDown ? 'd' : 'u').Append(',');
            sb.Append('|').Append(Field).Append('|');
            foreach (string u in Used.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(u).Append(',');
            sb.Append('|').Append(SenOnOpp).Append(':').Append(SenColumn).Append(':').Append(SenInEmz).Append('|');
            L(OppFreeZones);
            if (trackAdds) sb.Append(NonDrawAdds).Append('|');
            if (SearchReplacement) sb.Append('R').Append(Draws);
            sb.Append(Opp.Count).Append(':').Append(OppSetCount).Append(':').Append(ExoTransforms)
                .Append('|').Append(Math.Round(Bonus, 1));
            return sb.ToString();
        }
    }

    internal sealed class PlanResult
    {
        public double StopScore;
        public double BestScore;
        public List<PlanStep> Steps = new();
        public Sim? Final;
        public int Nodes;
        public PlanStep? First => Steps.Count > 0 ? Steps[0] : null;
        /// <summary>Root, then the state after each step of the best line.</summary>
        public List<Sim> Path = new();
    }

    internal static class AngelechyPlanner
    {
        internal const double ContinueMargin = 0.15;
        private const int MaxDepth = 12;

        public static PlanResult Plan(Sim root, PlanContext ctx, Func<PlanStep, bool>? firstStepFilter = null)
        {
            var result = new PlanResult { StopScore = Evaluate(root, ctx), Final = root };
            result.BestScore = result.StopScore;
            var seen = new HashSet<string>();
            int nodes = 0;
            int baseSteps = root.Steps.Count;
            var path = new List<Sim>();

            void Dfs(Sim node, int depth)
            {
                if (nodes++ > ctx.NodeBudget)
                    return;
                if (!seen.Add(node.Signature(ctx.AddPenalty > 0)))
                    return;

                path.Add(node);
                if (node.Steps.Count > baseSteps)
                {
                    double score = Evaluate(node, ctx);
                    if (score > result.BestScore + 1e-6)
                    {
                        result.BestScore = score;
                        result.Steps = node.Steps;
                        result.Final = node;
                        result.Path = new List<Sim>(path);
                    }
                }

                if (depth < MaxDepth)
                {
                    foreach (var next in Expand(node, ctx, depth == 0 && root.OppSetCount > 0))
                    {
                        if (depth == 0 && firstStepFilter != null && next.Steps.Count > baseSteps && !firstStepFilter(next.Steps[baseSteps]))
                            continue;
                        Dfs(next, depth + 1);
                    }
                }
                path.RemoveAt(path.Count - 1);
            }

            Dfs(root, 0);
            result.Nodes = nodes;
            return result;
        }

        /// <summary>The best line of a result as a <see cref="PlannedLine{TState,TStep}"/> with tagged steps (null when stopping is best).</summary>
        public static PlannedLine<Sim, PlanStep>? LineOf(PlanResult result)
        {
            if (result.Path.Count < 2)
                return null;
            int baseSteps = result.Path[0].Steps.Count;
            var steps = result.Path[^1].Steps.Skip(baseSteps).ToList();
            for (int i = 0; i < steps.Count; i++)
                steps[i].Tags = TagsOf(steps[i], result.Path[i], result.Path[i + 1]);
            return new PlannedLine<Sim, PlanStep>(steps, result.Path, result.BestScore);
        }

        /// <summary>
        /// The best line for each distinct first play (each searched on its own, so a different order of the same
        /// plays is not pruned as an already-seen state), best first. <paramref name="main"/> is the full search's
        /// result: its line stands for its first play. Only the first play is executed, so these are the choices.
        /// </summary>
        public static List<PlannedLine<Sim, PlanStep>> Candidates(Sim root, PlanContext ctx, PlanResult main, int count, int budgetPerPlay,
            Func<PlanStep, bool>? firstStepFilter = null)
        {
            var lines = new List<PlannedLine<Sim, PlanStep>>();
            var mainLine = LineOf(main);
            if (mainLine != null)
                lines.Add(mainLine);
            bool backRow = root.OppSetCount > 0;
            // The response happens before placement. Compare each cost once, with its best resolving line.
            string CandidateKey(PlanStep step) => backRow && step.Kind == StepKind.ProblemIgnition
                ? $"{step.Kind}:{step.Discard}" : step.Describe();
            var firsts = Expand(root, ctx, backRow).Where(n => n.Steps.Count > root.Steps.Count).Select(n => n.Steps[root.Steps.Count])
                .Where(step => firstStepFilter == null || firstStepFilter(step))
                .Select(CandidateKey).Distinct()
                .Where(key => mainLine == null || key != CandidateKey(mainLine.Steps[0]))
                .ToList();
            var small = ctx.With(budgetPerPlay, searchLocked: false);
            foreach (string key in firsts)
            {
                var r = Plan(root, small, step => CandidateKey(step) == key && (firstStepFilter == null || firstStepFilter(step)));
                var line = LineOf(r);
                if (line != null)
                    lines.Add(line);
            }
            var ranked = lines.OrderByDescending(l => l.Value).ToList();
            var shortlist = ranked.Take(count).ToList();
            if (!backRow || !ranked.Any(l => l.Steps[0].Kind == StepKind.ProblemIgnition))
                return shortlist;

            // A clean payoff can favor several discards for Problem over any other play.
            // Still compare the other play before committing to the activation.
            shortlist.AddRange(ranked.Skip(count).Where(l => l.Steps[0].Kind == StepKind.ProblemIgnition));
            if (shortlist.All(l => l.Steps[0].Kind == StepKind.ProblemIgnition) &&
                ranked.FirstOrDefault(l => l.Steps[0].Kind != StepKind.ProblemIgnition) is { } alternative)
                shortlist.Add(alternative);
            return shortlist;
        }

        #region Step tags (robust planning)

        /// <summary>What a step does in deck-independent terms, read from the step and the states around it.</summary>
        public static StepTags TagsOf(PlanStep step, Sim before, Sim after)
        {
            var tags = StepTags.None;
            int deckBefore = before.Deck.Values.Sum(), deckAfter = after.Deck.Values.Sum();
            bool deckLeft = deckAfter < deckBefore;
            var fromDeck = before.Deck.Where(pair => after.Dk(pair.Key) < pair.Value).Select(pair => pair.Key).ToList();
            if (fromDeck.Any(id => after.Hand.Count(x => x == id) > before.Hand.Count(x => x == id)))
                tags |= StepTags.DeckSearch;
            if (fromDeck.Any(id => after.Grave.Count(x => x == id) > before.Grave.Count(x => x == id)) || step.Sends.Count > 0)
                tags |= StepTags.DeckSend;
            if (fromDeck.Any(id => after.Mons.Count(m => m.Id == id) > before.Mons.Count(m => m.Id == id)))
                tags |= StepTags.DeckSummon;
            if (deckLeft && step.Searches.Count > 0 && (tags & (StepTags.DeckSend | StepTags.DeckSummon)) == 0)
                tags |= StepTags.DeckSearch;
            if (before.Extra.Any(pair => after.Ex(pair.Key) < pair.Value) && after.Mons.Count > before.Mons.Count)
                tags |= StepTags.ExtraSummon;
            if (step.ReplacementDraw) tags |= StepTags.DeckSearch;
            if (step.Kind == StepKind.TrapTune)
                tags |= StepTags.Draw;
            if (step.Kind == StepKind.NormalSummon)
                tags |= StepTags.NormalSummon;
            else if (after.Mons.Count > before.Mons.Count || step.Summons.Count > 0)
                tags |= StepTags.SpecialSummon;

            tags |= step.Kind switch
            {
                StepKind.MonsterEffect or StepKind.CheckkerTribute or StepKind.PathfinderTribute => StepTags.MonsterEffectOnField | StepTags.FieldEffect,
                StepKind.ProblemIgnition or StepKind.OpeningE4 or StepKind.EndgameSummon => StepTags.FieldEffect,
                StepKind.StrategyScore or StepKind.Opposition or StepKind.BrilliantMove or StepKind.FoolishBurial or StepKind.Terraforming
                    or StepKind.TrapTune or StepKind.Typhoon or StepKind.VerdictActivate or StepKind.DisturbanceActivate or StepKind.ActivateField
                    => StepTags.SpellTrapActivation,
                StepKind.BrilliantMoveGy or StepKind.VerdictGy or StepKind.DisturbanceGy or StepKind.StrategyScoreGy or StepKind.CheckkerGy
                    or StepKind.TrapTuneGy => StepTags.GyEffect,
                _ => StepTags.None
            };
            // Every play that does something is worth an interruption except opening the field and plain summons / sets.
            if (step.Kind is not (StepKind.ActivateField or StepKind.SetVerdictForEndgame or StepKind.NormalSummon or StepKind.Synchro))
                tags |= StepTags.Engine;
            return tags;
        }

        /// <summary>
        /// The state where <paramref name="step"/> was activated but its effect was stopped: once-per-turn spent
        /// (everything the step marked as used), the activated card and its costs gone from the hand.
        /// </summary>
        public static Sim Interrupt(Sim before, Sim after, PlanStep step)
        {
            var n = before.Clone();
            foreach (string key in after.Used.Except(before.Used))
                n.Used.Add(key);
            if (step.Card != 0 && n.Hand.Contains(step.Card) && !after.Hand.Contains(step.Card) && IsSpellTrap(step.Card))
            {
                n.Hand.Remove(step.Card);
                n.ToGrave(step.Card);
            }
            foreach (int cost in step.CostSends.Append(step.Discard).Where(id => id != 0))
                if (n.Hand.Remove(cost))
                    n.ToGrave(cost);
            // Tribute costs: the monster is gone even when the effect is negated.
            if (step.Kind is StepKind.CheckkerTribute or StepKind.PathfinderTribute)
            {
                var tributed = n.Mons.FirstOrDefault(m => m.Id == step.Card && m.CanUseEffect);
                if (tributed != null)
                {
                    n.Mons.Remove(tributed);
                    n.ToGrave(step.Card);
                }
            }
            n.Steps.Add(step.Clone());
            return n;
        }

        #endregion

        #region Successors

        internal static IEnumerable<Sim> Expand(Sim s, PlanContext ctx, bool allProblemDiscards = false)
        {
            if (!ctx.OpponentTurn)
            {
                foreach (var x in ActivateField(s)) yield return x;
                foreach (var x in ProblemIgnition(s, allProblemDiscards)) yield return x;
                foreach (var x in StrategyScoreAct(s)) yield return x;
                foreach (var x in OppositionAct(s, ctx)) yield return x;
                foreach (var x in BrilliantMoveAct(s)) yield return x;
                foreach (var x in BrilliantMoveGy(s, ctx)) yield return x;
                foreach (var x in StrategyScoreGy(s, ctx)) yield return x;
                foreach (var x in FoolishBurial(s)) yield return x;
                foreach (var x in TerraformingAct(s)) yield return x;
                foreach (var x in EndgameSummon(s)) yield return x;
                foreach (var x in SynchroSummons(s, ctx)) yield return x;
                foreach (var x in MonsterEffects(s, ctx)) yield return x;
                foreach (var x in SetVerdictForEndgame(s)) yield return x;
                foreach (var x in NormalSummonAct(s)) yield return x;
                foreach (var x in CheckkerTributeAct(s)) yield return x;
                foreach (var x in PathfinderTributeAct(s)) yield return x;
                foreach (var x in CheckkerGyAct(s)) yield return x;
                foreach (var x in TrapTuneAct(s)) yield return x;
                foreach (var x in TrapTuneGyAct(s)) yield return x;
                foreach (var x in DoomedDragonAct(s)) yield return x;
                foreach (var x in TyphoonAct(s)) yield return x;
            }

            foreach (var x in OpeningE4(s, ctx)) yield return x;
            foreach (var x in VerdictGy(s, ctx)) yield return x;
            foreach (var x in DisturbanceGy(s, ctx)) yield return x;
            foreach (var x in VerdictActivate(s, ctx)) yield return x;
            foreach (var x in DisturbanceActivate(s, ctx)) yield return x;
        }

        private static Sim Begin(Sim s, StepKind kind, int card)
        {
            var n = s.Clone();
            n.Steps.Add(new PlanStep { Kind = kind, Card = card });
            return n;
        }

        private static PlanStep Cur(Sim s) => s.Steps[^1];

        private static IEnumerable<Sim> ActivateField(Sim s)
        {
            foreach (int f in FieldSpells)
            {
                if (!s.InHand(f) || s.Field == f)
                    continue;
                // Endgame only matters with pieces placed or about to be; Problem only while its ignition is unused.
                if (f == Problem && s.Used.Contains("P_IGN"))
                    continue;
                var n = Begin(s, StepKind.ActivateField, f);
                n.Hand.Remove(f);
                if (n.Field != 0)
                    n.ToGrave(n.Field);
                n.Field = f;
                yield return n;
            }
        }

        private static IEnumerable<Sim> ProblemIgnition(Sim s, bool allDiscards)
        {
            if (s.Field != Problem || s.Used.Contains("P_IGN") || s.Ex(Enlisted) <= 0 || s.FreeMmz <= 0 || s.FreeSt <= 0)
                yield break;

            var discards = DiscardChoices(s);
            foreach (int discard in allDiscards ? discards : discards.Take(2))
            {
                var probe = s.Clone();
                probe.TakeExtra(Enlisted);
                foreach (int place in PlaceChoices(probe, requireNewName: false).Take(3))
                {
                    var n = Begin(s, StepKind.ProblemIgnition, Problem);
                    n.Used.Add("P_IGN");
                    n.Hand.Remove(discard);
                    n.ToGrave(discard);
                    Cur(n).Discard = discard;
                    n.TakeExtra(Enlisted);
                    n.PlaceMonster(new SimMonster { Id = Enlisted });
                    Cur(n).Summons.Add(Enlisted);
                    foreach (var r in ResolvePlace(n, place))
                        yield return r;
                }
            }
        }

        private static IEnumerable<Sim> StrategyScoreAct(Sim s)
        {
            if (!s.InHand(StrategyScore) || s.Used.Contains("SS1") || s.FreeSt <= 0 || s.SearchLocked)
                yield break;

            foreach (int target in SearchSpellTrapChoices(s, except: StrategyScore).Take(s.SearchReplacement ? 1 : int.MaxValue))
            {
                var n = Begin(s, StepKind.StrategyScore, StrategyScore);
                n.Used.Add("SS1");
                n.Used.Add("LDLOCK"); // rest of the turn: only LIGHT/DARK Synchros from the Extra Deck
                n.Hand.Remove(StrategyScore);
                n.ToGrave(StrategyScore);
                n.ResolveSearch(target);
                yield return n;
            }
        }

        private static IEnumerable<Sim> OppositionAct(Sim s, PlanContext ctx)
        {
            // "You cannot Special Summon from the Extra Deck the turn you activate this card, except LIGHT or DARK Synchro Monsters."
            if (!s.InHand(Opposition) || s.Used.Contains("OPP") || s.Used.Contains("NONLD") || s.FreeSt < 2 || s.OppFreeZones.Count == 0)
                yield break;

            var pool = Pieces.Where(id => s.Ex(id) > 0 && !s.Placed.Contains(id)).ToList();
            var gives = new List<int>();
            if (pool.Contains(Seneschal)) gives.Add(Seneschal);
            else foreach (int id in new[] { Enlisted, Destrier, Castellan }) if (pool.Contains(id)) { gives.Add(id); break; }

            foreach (int give in gives)
            {
                var probe = s.Clone();
                probe.TakeExtra(give);
                foreach (int place in PlaceChoices(probe, requireNewName: true).Where(id => id != give || probe.Ex(id) > 0).Take(3))
                {
                    var n = Begin(s, StepKind.Opposition, Opposition);
                    n.Used.Add("OPP");
                    n.Used.Add("LDLOCK");
                    n.Hand.Remove(Opposition);
                    n.ToGrave(Opposition);
                    n.TakeExtra(give);
                    int landed = n.TakeOppZone();
                    Cur(n).Give = give;
                    if (give == Seneschal)
                    {
                        n.SenOnOpp = true;
                        n.SenColumn = landed;
                        n.SenInEmz = false;
                    }
                    else
                    {
                        n.OppGifts++;
                        n.Opp.Add(new OppTarget { Value = 2.0, Atk = AngelechyCardId.Attack(give), Monster = true, Column = landed });
                    }

                    foreach (var placed in ResolvePlace(n, place))
                    {
                        if (give != Seneschal || placed.Used.Contains("SEN_T") || placed.FreeMmz <= 0)
                        {
                            yield return placed;
                            continue;
                        }

                        // Seneschal's summon trigger: we may Special Summon a (negated) Fairy Synchro too.
                        placed.Used.Add("SEN_T");
                        bool any = false;
                        foreach (int gift in SeneschalGiftChoices(placed).Take(2))
                        {
                            any = true;
                            var g = placed.Clone();
                            g.TakeExtra(gift);
                            g.PlaceMonster(new SimMonster { Id = gift, Negated = true, Temp = true });
                            Cur(g).Summons.Add(gift);
                            yield return g;
                        }
                        if (!any)
                            yield return placed;
                    }
                }
            }
        }

        private static IEnumerable<Sim> OpeningE4(Sim s, PlanContext ctx)
        {
            bool fromSet = s.Sets.Any(x => x.Id == OpeningToE4 && x.Ready);
            bool fromHand = !fromSet && ctx.AllowHandE4 && s.InHand(OpeningToE4);
            if (!fromSet && !fromHand)
                yield break;
            if (!s.EmzFree)
                yield break;
            // The placement happens while e4 is still on the field.
            int freeForPlace = fromSet ? s.FreeSt : s.FreeSt - 1;
            if (freeForPlace <= 0)
                yield break;

            foreach (int field in FieldSpells)
            {
                string? source = s.Dk(field) > 0 ? "deck" : s.InGrave(field) ? "grave" : s.InHand(field) ? "hand" : null;
                if (source == null)
                    continue;
                if (field == Problem && s.Field == Problem)
                    continue; // replacing Problem with Problem gains nothing in the model

                foreach (int summon in new[] { Enlisted, Castellan, Destrier }.Where(id => s.Ex(id) > 0))
                {
                    var probe = s.Clone();
                    probe.TakeExtra(summon);
                    foreach (int place in PlaceChoices(probe, requireNewName: false).Take(3))
                    {
                        var n = Begin(s, StepKind.OpeningE4, OpeningToE4);
                        if (fromSet) n.Sets.Remove(n.Sets.First(x => x.Id == OpeningToE4 && x.Ready));
                        else n.Hand.Remove(OpeningToE4);
                        n.ToGrave(OpeningToE4);
                        if (source == "deck") n.TakeDeck(field);
                        else if (source == "grave") { n.Grave.Remove(field); n.LeaveGrave(); }
                        else n.Hand.Remove(field);
                        if (n.Field != 0) n.ToGrave(n.Field);
                        n.Field = field;
                        Cur(n).FieldChoice = field;
                        n.TakeExtra(summon);
                        n.PlaceMonster(new SimMonster { Id = summon, Emz = true });
                        Cur(n).Summons.Add(summon);
                        foreach (var r in ResolvePlace(n, place))
                            yield return r;
                    }
                }
            }
        }

        private static IEnumerable<Sim> BrilliantMoveAct(Sim s)
        {
            if (!s.InHand(BrilliantMove) || s.Used.Contains("BM1") || s.Placed.Count == 0 || s.FreeSt <= 0)
                yield break;

            foreach (int piece in s.Placed.Distinct().OrderByDescending(id => ReturnValue(s, id)).Take(2))
            {
                var n = Begin(s, StepKind.BrilliantMove, BrilliantMove);
                n.Used.Add("BM1");
                n.Hand.Remove(BrilliantMove);
                n.ToGrave(BrilliantMove);
                n.Placed.Remove(piece);
                Cur(n).Return = piece;
                if (n.FreeMmz > 0)
                    n.PlaceMonster(new SimMonster { Id = piece });
                else
                    n.ReturnExtra(piece);
                yield return n;
            }
        }

        private static IEnumerable<Sim> StrategyScoreGy(Sim s, PlanContext ctx)
        {
            // "except the turn it was sent there"
            if (s.Used.Contains("SS2") || s.Placed.Count == 0 || s.FreeMmz <= 0)
                yield break;
            int usable = s.Grave.Count(id => id == StrategyScore) - s.GraveSentThisTurn.Count(id => id == StrategyScore);
            if (usable <= 0)
                yield break;

            foreach (int piece in s.Placed.Distinct().OrderByDescending(id => ReturnValue(s, id)).Take(2))
            {
                var n = Begin(s, StepKind.StrategyScoreGy, StrategyScore);
                n.Used.Add("SS2");
                n.Grave.Remove(StrategyScore);
                n.Banished.Add(StrategyScore);
                n.LeaveGrave();
                n.Placed.Remove(piece);
                Cur(n).Return = piece;
                n.PlaceMonster(new SimMonster { Id = piece });
                yield return n;
            }
        }

        private static IEnumerable<Sim> BrilliantMoveGy(Sim s, PlanContext ctx)
        {
            if (!s.InGrave(BrilliantMove) || s.Used.Contains("BM2"))
                yield break;

            foreach (var cost in CostChoices(s).Take(2))
            {
                var afterCost = s.Clone();
                PayCost(afterCost, cost);
                if (afterCost.FreeMmz <= 0)
                    continue;
                foreach (int summon in BodyChoices(afterCost).Take(3))
                {
                    var n = Begin(s, StepKind.BrilliantMoveGy, BrilliantMove);
                    n.Used.Add("BM2");
                    n.Grave.Remove(BrilliantMove);
                    n.Banished.Add(BrilliantMove);
                    n.LeaveGrave();
                    PayCost(n, cost);
                    Cur(n).CostSends.Add(cost.Id);
                    n.TakeExtra(summon);
                    n.PlaceMonster(new SimMonster { Id = summon });
                    Cur(n).Summons.Add(summon);
                    yield return n;
                }
            }
        }

        private static IEnumerable<Sim> VerdictGy(Sim s, PlanContext ctx)
        {
            if (!s.InGrave(Verdict) || s.Used.Contains("VER2"))
                yield break;

            foreach (var cost in CostChoices(s).Take(3))
            {
                var afterCost = s.Clone();
                PayCost(afterCost, cost);
                if (afterCost.FreeSt <= 0)
                    continue;
                foreach (int place in PlaceChoices(afterCost, requireNewName: true).Take(3))
                {
                    var n = Begin(s, StepKind.VerdictGy, Verdict);
                    n.Used.Add("VER2");
                    n.Grave.Remove(Verdict);
                    n.Banished.Add(Verdict);
                    n.LeaveGrave();
                    PayCost(n, cost);
                    Cur(n).CostSends.Add(cost.Id);
                    foreach (var r in ResolvePlace(n, place))
                        yield return r;
                }
            }
        }

        private static IEnumerable<Sim> DisturbanceGy(Sim s, PlanContext ctx)
        {
            if (!s.InGrave(Disturbance) || s.Used.Contains("DIST2") || s.SearchLocked)
                yield break;

            foreach (int target in SearchSpellTrapChoices(s, except: Disturbance).Take(s.SearchReplacement ? 1 : 3))
            {
                var n = Begin(s, StepKind.DisturbanceGy, Disturbance);
                n.Used.Add("DIST2");
                n.Grave.Remove(Disturbance);
                n.Banished.Add(Disturbance);
                n.LeaveGrave();
                n.ResolveSearch(target);
                yield return n;
            }
        }

        private static IEnumerable<Sim> FoolishBurial(Sim s)
        {
            if (!s.InHand(FoolishBurialGoods) || s.Used.Contains("FBG") || s.FreeSt <= 0)
                yield break;

            var options = new List<int>();
            if (s.Dk(Verdict) > 0 && !s.Used.Contains("VER2")) options.Add(Verdict);
            if (s.Dk(Disturbance) > 0 && !s.Used.Contains("DIST2")) options.Add(Disturbance);
            if (s.Dk(BrilliantMove) > 0 && !s.Used.Contains("BM2")) options.Add(BrilliantMove);
            if (s.Dk(StrategyScore) > 0) options.Add(StrategyScore);

            foreach (int target in options.Take(3))
            {
                var n = Begin(s, StepKind.FoolishBurial, FoolishBurialGoods);
                n.Used.Add("FBG");
                n.Hand.Remove(FoolishBurialGoods);
                n.ToGrave(FoolishBurialGoods);
                n.TakeDeck(target);
                n.ToGrave(target);
                Cur(n).Sends.Add(target);
                yield return n;
            }
        }

        private static IEnumerable<Sim> TerraformingAct(Sim s)
        {
            if (!s.InHand(Terraforming) || s.FreeSt <= 0 || s.SearchLocked)
                yield break;

            foreach (int field in FieldSpells.Where(id => s.Dk(id) > 0).Take(s.SearchReplacement ? 1 : int.MaxValue))
            {
                var n = Begin(s, StepKind.Terraforming, Terraforming);
                n.Hand.Remove(Terraforming);
                n.ToGrave(Terraforming);
                n.ResolveSearch(field);
                yield return n;
            }
        }

        private static IEnumerable<Sim> EndgameSummon(Sim s)
        {
            if (s.Field != EndgameProblem || s.Placed.Count < 5 || s.Used.Contains("EG5") || s.FreeMmz <= 0)
                yield break;

            foreach (int summon in BodyChoices(s).Take(3))
            {
                var n = Begin(s, StepKind.EndgameSummon, EndgameProblem);
                n.Used.Add("EG5");
                n.TakeExtra(summon);
                n.PlaceMonster(new SimMonster { Id = summon });
                Cur(n).Summons.Add(summon);
                yield return n;
            }
        }

        private static IEnumerable<Sim> SynchroSummons(Sim s, PlanContext ctx)
        {
            var tuners = s.Mons.Where(m => m.Id == Enlisted && !m.FaceDown).ToList();
            if (tuners.Count == 0)
                return Array.Empty<Sim>();

            var results = new List<Sim>();
            var tuner = tuners.OrderByDescending(m => m.Temp).First(); // use the temporary one first
            foreach (var other in s.Mons.Where(m => m != tuner && !m.FaceDown).GroupBy(m => (m.Id, m.Temp)).Select(g => g.First()))
            {
                int level = 2 + Level(other.Id);
                foreach (int target in new[] { BlackWingedAssaultDragon, Hyperion, ChaosAngel, CrystronPhoenix, Shatranga, Seneschal, Kusanagi, Legatia })
                {
                    if (s.Ex(target) <= 0 || Level(target) != level)
                        continue;
                    if (target == Hyperion && !IsFairySynchro(other.Id))
                        continue;
                    // Crystron Phoenix: 1 Tuner Synchro + non-Tuner Synchro, and it is WATER (Strategy Score / Opposition lock).
                    if (target == CrystronPhoenix && (!IsSynchroMonster(other.Id) || s.Used.Contains("LDLOCK")))
                        continue;

                    var n = Begin(s, StepKind.Synchro, target);
                    int ti = n.Mons.FindIndex(m => m.Id == tuner.Id && m.Temp == tuner.Temp && !m.FaceDown);
                    var t = n.Mons[ti];
                    n.Mons.RemoveAt(ti);
                    int oi = n.Mons.FindIndex(m => m.Id == other.Id && m.Temp == other.Temp && !m.FaceDown);
                    var o = n.Mons[oi];
                    n.Mons.RemoveAt(oi);
                    foreach (var mat in new[] { t, o })
                    {
                        if (mat.Temp) n.ReturnExtra(mat.Id);
                        else n.ToGrave(mat.Id);
                    }
                    Cur(n).Materials.Add(t.Id);
                    Cur(n).Materials.Add(o.Id);
                    n.TakeExtra(target);
                    var summoned = new SimMonster { Id = target };
                    if (target == Kusanagi)
                        summoned.BonusAtk = AngelechyCardId.Attack(t.Id) + AngelechyCardId.Attack(o.Id);
                    n.PlaceMonster(summoned);

                    // On-summon effects.
                    if (target == CrystronPhoenix)
                    {
                        n.Used.Add("NONLD");
                        if (!n.Used.Contains("EFF_" + CrystronPhoenix))
                        {
                            n.Used.Add("EFF_" + CrystronPhoenix);
                            var spells = n.Opp.Where(x => !x.Monster && x.Value > 0).ToList();
                            n.Bonus += spells.Sum(x => x.Value) + Math.Min(2.0, n.OppGraveSpellTraps * 0.3);
                            foreach (var spell in spells) n.Opp.Remove(spell);
                        }
                    }
                    if (target == ChaosAngel)
                        RemoveBest(n, monstersOnly: false, weight: 1.0);
                    if (target == Legatia)
                    {
                        if (!n.NoDraw && !n.SearchLocked) n.Draws++;
                        RemoveBest(n, monstersOnly: true, weight: 1.0);
                    }
                    if (target == Seneschal && !n.Used.Contains("SEN_T") && n.FreeMmz > 0)
                    {
                        n.Used.Add("SEN_T");
                        bool any = false;
                        foreach (int gift in SeneschalGiftChoices(n).Take(2))
                        {
                            any = true;
                            var g = n.Clone();
                            g.TakeExtra(gift);
                            g.PlaceMonster(new SimMonster { Id = gift, Negated = true, Temp = true });
                            Cur(g).Summons.Add(gift);
                            results.Add(g);
                        }
                        if (any)
                            continue;
                    }
                    results.Add(n);
                }
            }
            return results;
        }

        /// <summary>
        /// On-field banish effects, with their real column conditions: Enlisted (adjacent column monster),
        /// Castellan (adjacent column monster or S/T two columns away), Bastion (its own column),
        /// Destrier (a monster in another column), Shatranga (any monster).
        /// </summary>
        private static IEnumerable<Sim> MonsterEffects(Sim s, PlanContext ctx, SimMonster? only = null)
        {
            bool senTarget = s.SenOnOpp && ctx.Matchup != Matchup.SkyStriker;
            var monsters = s.Mons.Where(m => m.CanUseEffect && (only == null || m == only));
            foreach (var m in monsters.GroupBy(m => m.Id).Select(g => g.First()))
            {
                string key = "EFF_" + m.Id;
                if (s.Used.Contains(key) || m.Seq < 0)
                    continue;
                int col = m.Column;

                Func<OppTarget, bool>? hits = m.Id switch
                {
                    Enlisted => o => o.Monster && Math.Abs(o.Column - col) == 1,
                    Castellan => o => o.Monster ? Math.Abs(o.Column - col) == 1 : Math.Abs(o.Column - col) == 2,
                    Bastion => o => o.Column == col,
                    Destrier => o => o.Monster && o.Column != col,
                    Shatranga => o => o.Monster,
                    _ => null
                };
                if (hits == null)
                    continue;
                bool senHit = senTarget && m.Id switch
                {
                    Enlisted or Castellan => Math.Abs(s.SenColumn - col) == 1,
                    Bastion => s.SenColumn == col,
                    Destrier => s.SenColumn != col,
                    _ => true
                };
                bool any = s.Opp.Any(o => o.Banishable && hits(o)) || senHit;
                if (!any)
                    continue;

                if (m.Id == Enlisted)
                {
                    // Banish, move to their field, come back and Special Summon any Angelechy.
                    foreach (int summon in BodyChoices(s, includeEnlisted: false).Take(3))
                    {
                        var n = Begin(s, StepKind.MonsterEffect, Enlisted);
                        n.Used.Add(key);
                        n.Used.Add("ENL_T");
                        RemoveBest(n, o => o.Banishable && hits(o), senHit, weight: 1.0);
                        n.Mons.Remove(n.Mons.First(x => x.Id == Enlisted && x.Seq == m.Seq));
                        n.ReturnExtra(Enlisted);
                        n.TakeExtra(summon);
                        n.PlaceMonster(new SimMonster { Id = summon });
                        Cur(n).Summons.Add(summon);
                        yield return n;
                    }
                    continue;
                }

                var e = Begin(s, StepKind.MonsterEffect, m.Id);
                e.Used.Add(key);
                RemoveBest(e, o => o.Banishable && hits(o), senHit, weight: m.Id is Castellan or Bastion ? 0.9 : 1.0);
                yield return e;
            }
        }

        public static double FlipEffectGain(Sim root, PlanContext ctx, int zone, int attack)
        {
            var flipped = root.Clone();
            var body = flipped.Mons.FirstOrDefault(monster => monster.Seq == zone && monster.FaceDown);
            if (body == null) return 0;
            body.FaceDown = false;
            body.Defense = null;
            body.LiveAttack = attack;
            double stop = Evaluate(flipped, ctx);
            double gain = MonsterEffects(flipped, ctx, body)
                .Select(state => Evaluate(state, ctx) - stop).DefaultIfEmpty().Max();
            return gain > ContinueMargin ? gain : 0;
        }

        #region Genesys engine: Checkker / Planet Pathfinder, Traptantalizing Tune, Doomed Dragon, Typhoon

        private static IEnumerable<Sim> NormalSummonAct(Sim s)
        {
            if (s.Used.Contains("NS") || s.FreeMmz <= 0)
                yield break;
            // Checkker: "Cannot be Normal Summoned if you control a monster" -> it has to come before Enlisted.
            if (s.InHand(Checkker) && s.Mons.Count == 0 && s.Dk(PlanetPathfinder) > 0)
            {
                var n = Begin(s, StepKind.NormalSummon, Checkker);
                n.Used.Add("NS");
                n.Hand.Remove(Checkker);
                n.PlaceMonster(new SimMonster { Id = Checkker });
                yield return n;
            }
            if (s.InHand(PlanetPathfinder) && !s.SearchLocked && FieldSpells.Any(id => s.Dk(id) > 0))
            {
                var n = Begin(s, StepKind.NormalSummon, PlanetPathfinder);
                n.Used.Add("NS");
                n.Hand.Remove(PlanetPathfinder);
                n.PlaceMonster(new SimMonster { Id = PlanetPathfinder });
                yield return n;
            }
        }

        private static IEnumerable<Sim> CheckkerTributeAct(Sim s)
        {
            var checkker = s.Mons.FirstOrDefault(m => m.Id == Checkker && m.CanUseEffect);
            if (checkker == null || s.Used.Contains("CHK1") || s.Dk(PlanetPathfinder) <= 0)
                yield break;
            var n = Begin(s, StepKind.CheckkerTribute, Checkker);
            n.Used.Add("CHK1");
            n.Mons.Remove(n.Mons.First(m => m.Id == Checkker && m.CanUseEffect));
            n.ToGrave(Checkker);
            n.TakeDeck(PlanetPathfinder);
            n.PlaceMonster(new SimMonster { Id = PlanetPathfinder });
            Cur(n).Summons.Add(PlanetPathfinder);
            yield return n;
        }

        private static IEnumerable<Sim> PathfinderTributeAct(Sim s)
        {
            var pathfinder = s.Mons.FirstOrDefault(m => m.Id == PlanetPathfinder && m.CanUseEffect);
            if (pathfinder == null || s.Used.Contains("PF") || s.SearchLocked)
                yield break;
            foreach (int field in FieldSpells.Where(id => s.Dk(id) > 0).Take(s.SearchReplacement ? 1 : int.MaxValue))
            {
                var n = Begin(s, StepKind.PathfinderTribute, PlanetPathfinder);
                n.Used.Add("PF");
                n.Mons.Remove(n.Mons.First(m => m.Id == PlanetPathfinder && m.CanUseEffect));
                n.ToGrave(PlanetPathfinder);
                n.ResolveSearch(field);
                yield return n;
            }
        }

        private static IEnumerable<Sim> CheckkerGyAct(Sim s)
        {
            if (!s.InGrave(Checkker) || s.Used.Contains("CHK2") || s.FreeMmz <= 0 || s.Hand.Count == 0)
                yield break;
            // The discard is the point: a Verdict / Disturbance / Brilliant Move whose GY effect is still unused.
            foreach (int discard in s.Hand.Distinct().OrderBy(id => GyDiscardCost(s, id)).Take(2))
            {
                var n = Begin(s, StepKind.CheckkerGy, Checkker);
                n.Used.Add("CHK2");
                n.Grave.Remove(Checkker);
                n.Banished.Add(Checkker);
                n.LeaveGrave();
                n.Hand.Remove(discard);
                n.ToGrave(discard);
                Cur(n).Discard = discard;
                n.PlaceMonster(new SimMonster { Id = IronRubbleToken });
                yield return n;
            }
        }

        /// <summary>Cost of discarding a card for its GY value (Checkker's token, any card).</summary>
        internal static double GyDiscardCost(Sim s, int id) => id switch
        {
            Verdict when !s.Used.Contains("VER2") => -1.5,
            Disturbance when !s.Used.Contains("DIST2") && !s.SearchLocked => -1.0,
            BrilliantMove when !s.Used.Contains("BM2") => -0.5,
            PsyFrameDriver => -0.4, // Delta can still summon it from the GY
            _ => HandValue(s, id, new PlanContext())
        };

        private static IEnumerable<Sim> TrapTuneAct(Sim s)
        {
            if (!s.InHand(TraptantalizingTune) || s.Used.Contains("TUNE1") || s.NoDraw || s.SearchLocked || s.FreeSt <= 0)
                yield break;
            foreach (int discard in s.Hand.Where(IsNormalTrap).Distinct().OrderBy(id => DiscardCost(s, id)).Take(2))
            {
                var n = Begin(s, StepKind.TrapTune, TraptantalizingTune);
                n.Used.Add("TUNE1");
                n.Hand.Remove(TraptantalizingTune);
                n.Hand.Remove(discard);
                n.ToGrave(TraptantalizingTune);
                n.ToGrave(discard);
                Cur(n).Discard = discard;
                // With no board and no face-up back row to hit, dig for a starter
                // instead of valuing a speculative Typhoon set above two fresh cards.
                if (discard == Typhoon && s.Mons.Count == 0 && s.Placed.Count == 0 && s.Field == 0 &&
                    s.Opp.Any(o => o.Monster && o.FaceUp) && !s.Opp.Any(o => !o.Monster && o.FaceUp && o.Value > 0))
                    n.Bonus += 1.0;
                n.Draws += 2;
                yield return n;
            }
        }

        private static IEnumerable<Sim> TrapTuneGyAct(Sim s)
        {
            if (!s.InGrave(TraptantalizingTune) || s.Used.Contains("TUNE2"))
                yield break;
            foreach (int trap in s.Banished.Where(IsNormalTrap).Distinct().OrderByDescending(id => id == Verdict ? 2 : id == Disturbance ? 1 : 0).Take(2))
            {
                var n = Begin(s, StepKind.TrapTuneGy, TraptantalizingTune);
                n.Used.Add("TUNE2");
                n.Grave.Remove(TraptantalizingTune);
                n.Banished.Add(TraptantalizingTune);
                n.LeaveGrave();
                n.Banished.Remove(trap);
                n.Bonus += n.Dk(trap) == 0 ? 0.35 : 0.1; // a spent Verdict / Disturbance back for Shatranga / Strategy Score
                n.Deck[trap] = n.Dk(trap) + 1;
                Cur(n).Return = trap;
                yield return n;
            }
        }

        private static IEnumerable<Sim> DoomedDragonAct(Sim s)
        {
            // Contact summon: send 2 face-up Monster Cards from our S/T Zone. FIRE Fusion: blocked by the LIGHT/DARK lock.
            if (s.Ex(DoomedDragon) <= 0 || s.Used.Contains("LDLOCK") || s.Placed.Count < 2 || s.FreeMmz <= 0)
                yield break;

            var order = s.Placed.Select((id, i) => (Id: id, Keep: PlacedKeepValue(s, id, i))).OrderBy(x => x.Keep).Select(x => x.Id).ToList();
            var pair = order.Take(2).ToList();

            var baseNode = Begin(s, StepKind.DoomedDragon, DoomedDragon);
            baseNode.Used.Add("NONLD");
            foreach (int id in pair)
            {
                baseNode.Placed.Remove(id);
                baseNode.ToGrave(id);
                Cur(baseNode).CostSends.Add(id);
            }
            baseNode.TakeExtra(DoomedDragon);
            baseNode.PlaceMonster(new SimMonster { Id = DoomedDragon });

            if (baseNode.Used.Contains("EFF_" + DoomedDragon))
            {
                yield return baseNode;
                yield break;
            }

            // A: their best monster goes to their S/T Zone (no effects there; frees nothing for them).
            if (baseNode.Opp.Any(o => o.Monster && o.FaceUp && !o.Unaffected && o.Value > 0))
            {
                var a = baseNode.Clone();
                a.Used.Add("EFF_" + DoomedDragon);
                RemoveBest(a, o => o.Monster && o.FaceUp, seneschalAllowed: false, weight: 0.9);
                yield return a;
            }

            // B: one of our Angelechy monsters becomes a piece again, with its "placed" trigger.
            foreach (var m in baseNode.Mons.Where(m => IsPiece(m.Id) && !m.Temp && !m.FaceDown).GroupBy(m => m.Id).Select(g => g.First()).ToList())
            {
                if (baseNode.FreeSt <= 0)
                    break;
                var b = baseNode.Clone();
                b.Used.Add("EFF_" + DoomedDragon);
                b.Mons.Remove(b.Mons.First(x => x.Id == m.Id && x.Seq == m.Seq));
                Cur(b).Return = m.Id;
                foreach (var r in ResolvePlace(b, m.Id, fromExtra: false))
                    yield return r;
            }

            yield return baseNode;
        }

        private static double PlacedKeepValue(Sim s, int id, int index)
        {
            bool duplicate = s.Placed.Take(index).Contains(id);
            if (duplicate) return 0;
            return id switch
            {
                Enlisted or Seneschal => 0.5,
                Destrier => 1.0,
                Shatranga => 2.0,
                Castellan => 2.2,
                Bastion => 2.5,
                _ => 1.0
            };
        }

        private static IEnumerable<Sim> TyphoonAct(Sim s)
        {
            var set = s.Sets.FirstOrDefault(x => x.Id == Typhoon && x.Ready);
            bool fromHand = set == null && s.InHand(Typhoon) && s.Placed.Count == 0 && s.Sets.Count == 0 && s.Field == 0 &&
                s.Opp.Count(o => !o.Monster) >= 2;
            if (set == null && !fromHand)
                yield break;
            if (!s.Opp.Any(o => !o.Monster && o.FaceUp && o.Value > 0))
                yield break;
            var n = Begin(s, StepKind.Typhoon, Typhoon);
            if (set != null) n.Sets.Remove(n.Sets.First(x => x.Id == Typhoon && x.Ready));
            else n.Hand.Remove(Typhoon);
            n.ToGrave(Typhoon);
            RemoveBest(n, o => !o.Monster && o.FaceUp, seneschalAllowed: false, weight: 0.85);
            yield return n;
        }

        private static bool IsSynchroMonster(int id) => IsPiece(id) || id is Hyperion or ChaosAngel or Legatia or Kusanagi or BlackWingedAssaultDragon or CrystronPhoenix;

        #endregion

        private static IEnumerable<Sim> SetVerdictForEndgame(Sim s)
        {
            // Endgame Problem 3+: an Angelechy Trap can be activated the turn it is Set.
            if (!s.InHand(Verdict) || s.Field != EndgameProblem || s.Placed.Count < 3 || s.Used.Contains("EG3") || s.FreeSt <= 0)
                yield break;
            var n = Begin(s, StepKind.SetVerdictForEndgame, Verdict);
            n.Hand.Remove(Verdict);
            n.Sets.Add(new SimSet { Id = Verdict, Ready = true });
            n.Used.Add("EG3");
            yield return n;
        }

        private static IEnumerable<Sim> VerdictActivate(Sim s, PlanContext ctx)
        {
            var set = s.Sets.FirstOrDefault(x => x.Id == Verdict && x.Ready);
            if (set == null || s.Used.Contains("VER1"))
                yield break;

            int count = s.AngelechyMonsterCards;
            if (count <= 0)
                yield break;
            bool wipe = count >= 5;
            if (!wipe && !s.Opp.Any(o => !o.Unaffected && o.Value > 0))
                yield break;
            if (wipe && !s.Opp.Any(o => !o.Unaffected) && !s.SenOnOpp)
                yield break;

            var n = Begin(s, StepKind.VerdictActivate, Verdict);
            n.Used.Add("VER1");
            n.Sets.Remove(n.Sets.First(x => x.Id == Verdict && x.Ready));
            n.ToGrave(Verdict);
            if (wipe)
            {
                n.Bonus += n.Opp.Where(o => !o.Unaffected && o.Value > 0).Sum(o => o.Value) * 1.1;
                n.Opp.RemoveAll(o => !o.Unaffected);
                if (n.SenOnOpp) ReturnOppSeneschal(n);
                n.OppGifts = 0;
                n.OppFreeZones = Enumerable.Range(0, 5).Where(i => !n.Opp.Any(o => o.Monster && !o.Emz && o.Column == 4 - i)).ToList();
            }
            else
            {
                var best = n.Opp.Where(o => !o.Unaffected && o.Value > 0).OrderByDescending(o => o.Value).First();
                n.Bonus += best.Value * 0.55;
                best.Value *= 0.3;
            }
            yield return n;
        }

        private static IEnumerable<Sim> DisturbanceActivate(Sim s, PlanContext ctx)
        {
            var set = s.Sets.FirstOrDefault(x => x.Id == Disturbance && x.Ready);
            if (set == null || s.Used.Contains("DIST1"))
                yield break;
            var enlisted = s.Mons.FirstOrDefault(m => m.Id == Enlisted && m.CanUseEffect);
            if (enlisted == null || s.Used.Contains("ENL_T"))
                yield break;

            // Give Enlisted away: its control-change trigger returns it and Special Summons any Angelechy.
            foreach (int summon in BodyChoices(s, includeEnlisted: false).Take(2))
            {
                var n = Begin(s, StepKind.DisturbanceActivate, Disturbance);
                n.Used.Add("DIST1");
                n.Used.Add("ENL_T");
                n.Sets.Remove(n.Sets.First(x => x.Id == Disturbance && x.Ready));
                n.ToGrave(Disturbance);
                n.Mons.Remove(n.Mons.First(m => m.Id == Enlisted && m.CanUseEffect));
                n.ReturnExtra(Enlisted);
                if (n.FreeMmz > 0)
                {
                    n.TakeExtra(summon);
                    n.PlaceMonster(new SimMonster { Id = summon });
                    Cur(n).Summons.Add(summon);
                }
                // Negation of adjacent cards: unknown columns, count it as a partial answer.
                var best = n.Opp.Where(o => !o.Unaffected && o.Value > 0).OrderByDescending(o => o.Value).FirstOrDefault();
                if (best != null) { n.Bonus += best.Value * 0.3; best.Value *= 0.6; }
                yield return n;
            }
        }

        #endregion

        #region Placement and choices

        /// <summary>Places a piece as a Continuous Spell and resolves its "placed" trigger (branching on the trigger's choice).</summary>
        private static IEnumerable<Sim> ResolvePlace(Sim s, int piece, bool fromExtra = true)
        {
            if (s.FreeSt <= 0 || fromExtra && s.Ex(piece) <= 0)
            {
                yield return s;
                yield break;
            }

            if (fromExtra)
                s.TakeExtra(piece);
            s.Placed.Add(piece);
            Cur(s).Places.Add(piece);

            switch (piece)
            {
                case Bastion when !s.Used.Contains("BAST_T") && s.Ex(Shatranga) > 0 && s.FreeSt > 0:
                    s.Used.Add("BAST_T");
                    foreach (var r in ResolvePlace(s, Shatranga))
                        yield return r;
                    yield break;

                case Shatranga when !s.Used.Contains("SHAT_T"):
                {
                    var options = new List<(int Id, bool FromGrave)>();
                    foreach (int trap in new[] { OpeningToE4, Verdict, Disturbance })
                    {
                        if (!s.SearchLocked && s.Dk(trap) > 0) options.Add((trap, false));
                        else if (s.InGrave(trap)) options.Add((trap, true));
                    }
                    if (options.Count == 0)
                        break;
                    foreach (var option in options.Take(s.SearchReplacement ? 1 : 3))
                    {
                        var n = s.Clone();
                        n.Used.Add("SHAT_T");
                        n.ResolveSearch(option.Id, option.FromGrave);
                        yield return n;
                    }
                    yield break;
                }

                case Castellan when !s.Used.Contains("CAST_T"):
                {
                    var options = new List<int>();
                    if (s.Dk(Verdict) > 0 && !s.Used.Contains("VER2")) options.Add(Verdict);
                    if (s.Dk(Disturbance) > 0 && !s.Used.Contains("DIST2")) options.Add(Disturbance);
                    if (s.Dk(BrilliantMove) > 0 && !s.Used.Contains("BM2")) options.Add(BrilliantMove);
                    if (s.Dk(StrategyScore) > 0) options.Add(StrategyScore);
                    if (options.Count == 0)
                        break;
                    foreach (int target in options.Take(2))
                    {
                        var n = s.Clone();
                        n.Used.Add("CAST_T");
                        n.TakeDeck(target);
                        n.ToGrave(target);
                        Cur(n).Sends.Add(target);
                        yield return n;
                    }
                    yield break;
                }

                case Destrier when !s.Used.Contains("DEST_T") && !s.SearchLocked:
                {
                    var options = SearchSpellChoices(s).ToList();
                    if (options.Count == 0)
                        break;
                    foreach (int target in options.Take(s.SearchReplacement ? 1 : 3))
                    {
                        var n = s.Clone();
                        n.Used.Add("DEST_T");
                        n.ResolveSearch(target);
                        yield return n;
                    }
                    yield break;
                }
            }

            yield return s;
        }

        /// <summary>Which piece to place: the ones whose "placed" trigger is still unused first.</summary>
        internal static IEnumerable<int> PlaceChoices(Sim s, bool requireNewName)
        {
            var scored = new List<(int Id, double Score)>();
            foreach (int id in Pieces)
            {
                if (s.Ex(id) <= 0)
                    continue;
                if (requireNewName && s.Placed.Contains(id))
                    continue;
                double score = id switch
                {
                    Bastion => !s.Used.Contains("BAST_T") && s.Ex(Shatranga) > 0 ? 10 : 3,
                    Destrier => !s.Used.Contains("DEST_T") && !s.SearchLocked ? 8 : 2.5,
                    Castellan => !s.Used.Contains("CAST_T") ? 7.5 : 3.5,
                    Shatranga => !s.Used.Contains("SHAT_T") ? 7 : 3,
                    Enlisted => 0.5,
                    Seneschal => 0.4,
                    _ => 0
                };
                scored.Add((id, score));
            }
            return scored.OrderByDescending(x => x.Score).Select(x => x.Id);
        }

        private static IEnumerable<int> DiscardChoices(Sim s)
        {
            // Spells/Traps only. GY value first (Verdict / Disturbance / Brilliant Move work from the GY).
            var candidates = s.Hand.Where(IsSpellTrap).Distinct().ToList();
            return candidates.OrderBy(id => DiscardCost(s, id));
        }

        internal static double DiscardCost(Sim s, int id)
        {
            int copies = s.Hand.Count(x => x == id);
            double cost = id switch
            {
                Verdict => s.Used.Contains("VER2") ? 3 : -1.5,      // its GY effect places a piece
                Disturbance => s.Used.Contains("DIST2") ? 2 : -1.0, // its GY effect searches
                BrilliantMove => s.Used.Contains("BM2") ? 2 : -0.5,
                OpeningToE4 => 1.2,
                FoolishBurialGoods => s.Used.Contains("FBG") ? 0 : 1.0,
                Terraforming => 0.8,
                PotOfProsperity => 0.3,
                EndgameProblem => s.Field == EndgameProblem || s.Dk(EndgameProblem) == 0 && copies <= 1 ? 1.5 : 1.5,
                Problem => s.Field == Problem ? 0.2 : 2.0,
                DominusPurge or DominusImpulse => 1.6,
                TraptantalizingTune => s.Used.Contains("TUNE1") ? 0.3 : 1.4,
                Typhoon => 0.9,
                StrategyScore => s.Used.Contains("SS1") ? 0.4 : 2.2,
                Opposition => s.Used.Contains("OPP") ? 0.4 : 3.0,
                _ => 1
            };
            return cost - (copies > 1 ? 0.6 : 0);
        }

        /// <summary>Angelechy Spell/Trap search targets (Strategy Score, Disturbance GY).</summary>
        private static IEnumerable<int> SearchSpellTrapChoices(Sim s, int except)
        {
            var options = new List<(int Id, double Score)>();
            void Add(int id, double score) { if (id != except && s.Dk(id) > 0) options.Add((id, score)); }
            bool hasField = s.Field == Problem || s.InHand(Problem);
            Add(Problem, !hasField && !s.Used.Contains("P_IGN") ? 9 : 2);
            Add(Opposition, !s.InHand(Opposition) && !s.Used.Contains("OPP") ? 8.5 : 2);
            Add(OpeningToE4, 5);
            Add(Verdict, s.InGrave(Verdict) || s.InHand(Verdict) ? 0 : 6);
            Add(BrilliantMove, 4);
            Add(EndgameProblem, s.Field == EndgameProblem ? 0 : 3.5);
            Add(StrategyScore, 3);
            Add(Disturbance, 3);
            return options.OrderByDescending(x => x.Score).Select(x => x.Id).Take(4);
        }

        private static IEnumerable<int> SearchSpellChoices(Sim s)
        {
            var options = new List<(int Id, double Score)>();
            void Add(int id, double score) { if (s.Dk(id) > 0) options.Add((id, score)); }
            bool hasField = s.Field == Problem || s.InHand(Problem);
            Add(Problem, !hasField && !s.Used.Contains("P_IGN") ? 9 : 2);
            Add(Opposition, !s.InHand(Opposition) && !s.Used.Contains("OPP") ? 8.5 : 2.5);
            Add(StrategyScore, !s.InHand(StrategyScore) ? 5 : 2);
            Add(BrilliantMove, 4);
            Add(EndgameProblem, s.Field == EndgameProblem ? 0 : 4);
            return options.OrderByDescending(x => x.Score).Select(x => x.Id);
        }

        private static IEnumerable<int> SeneschalGiftChoices(Sim s)
        {
            // Negated and back to the Extra Deck when it leaves: best as Synchro material (Bastion Lv8 + Enlisted = Lv10).
            var order = new[] { Bastion, Castellan, Destrier, Shatranga, Enlisted, Hyperion };
            return order.Where(id => s.Ex(id) > 0);
        }

        private static IEnumerable<int> BodyChoices(Sim s, bool includeEnlisted = true)
        {
            var order = new List<int>();
            bool tunerOnField = s.Mons.Any(m => m.Id == Enlisted && !m.FaceDown);
            if (includeEnlisted && !tunerOnField && s.Ex(Enlisted) > 0) order.Add(Enlisted);
            foreach (int id in new[] { Shatranga, Castellan, Bastion, Destrier })
                if (s.Ex(id) > 0) order.Add(id);
            if (includeEnlisted && tunerOnField && s.Ex(Enlisted) > 0) order.Add(Enlisted);
            return order;
        }

        private static double ReturnValue(Sim s, int id) => id switch
        {
            Bastion => 3,      // returning it frees the name; as a monster it is a Lv8 for Enlisted
            Castellan => 2.5,
            Shatranga => 2,
            Destrier => 1.5,
            _ => 0.5
        };

        internal readonly record struct Cost(int Id, string Zone);

        /// <summary>"Send 1 Angelechy card from your hand or face-up field to the GY" (Verdict GY, Brilliant Move GY).</summary>
        private static IEnumerable<Cost> CostChoices(Sim s)
        {
            if (s.BanishInstead) return Array.Empty<Cost>();
            var list = new List<(Cost Cost, double Loss)>();
            if (s.Field == Problem) list.Add((new Cost(Problem, "field"), s.Used.Contains("P_IGN") ? 0.2 : 2.5));
            if (s.Field == EndgameProblem) list.Add((new Cost(EndgameProblem, "field"), 2.5));
            // Seneschal's temporary bodies return to the Extra Deck. They cannot pay
            // Brilliant Move's GY cost or satisfy Verdict's "send ... then place".
            foreach (var m in s.Mons.Where(m => IsPiece(m.Id) && !m.FaceDown && !m.Temp && m.Id != Seneschal).DistinctBy(m => m.Id))
                list.Add((new Cost(m.Id, "monster"), m.Id == Enlisted ? 1.2 : 1.5));
            foreach (int id in s.Hand.Where(IsAngelechySpellTrap).Distinct())
                list.Add((new Cost(id, "hand"), id switch { Problem => s.Field == Problem ? 0.6 : 1.8, Opposition => s.Used.Contains("OPP") ? 0.5 : 2.5, StrategyScore => s.Used.Contains("SS1") ? 0.5 : 2.0, _ => 1.2 }));
            foreach (int id in s.Placed.Distinct())
                list.Add((new Cost(id, "placed"), 2.2));
            return list.OrderBy(x => x.Loss).Select(x => x.Cost);
        }

        private static void PayCost(Sim s, Cost cost)
        {
            switch (cost.Zone)
            {
                case "field":
                    s.Field = 0;
                    s.ToGrave(cost.Id);
                    break;
                case "monster":
                    s.Mons.Remove(s.Mons.First(m => m.Id == cost.Id && !m.Temp && !m.FaceDown));
                    s.ToGrave(cost.Id);
                    break;
                case "hand":
                    s.Hand.Remove(cost.Id);
                    s.ToGrave(cost.Id);
                    break;
                case "placed":
                    s.Placed.Remove(cost.Id);
                    s.ToGrave(cost.Id);
                    break;
            }
        }

        private static void RemoveBest(Sim s, bool monstersOnly, double weight) =>
            RemoveBest(s, o => !monstersOnly || o.Monster, s.SenOnOpp, weight);

        private static void RemoveBest(Sim s, Func<OppTarget, bool> allowed, bool seneschalAllowed, double weight)
        {
            var best = s.Opp.Where(o => !o.Unaffected && o.Value > 0 && allowed(o)).OrderByDescending(o => o.Value).FirstOrDefault();
            if (best != null)
            {
                s.Bonus += best.Value * weight;
                s.Opp.Remove(best);
                if (best.Monster && !best.Emz)
                    s.ReleaseOppZone(best.Column);
                return;
            }
            if (s.SenOnOpp && seneschalAllowed)
            {
                // Removing our own Seneschal from their field: it returns to our Extra Deck.
                ReturnOppSeneschal(s);
                s.Bonus += 1.0;
            }
        }

        private static void ReturnOppSeneschal(Sim s)
        {
            if (!s.SenInEmz)
                s.ReleaseOppZone(s.SenColumn);
            s.SenOnOpp = false;
            s.SenColumn = -1;
            s.SenInEmz = false;
            s.ReturnExtra(Seneschal);
        }

        #endregion

        #region Evaluation

        /// <summary>
        /// Value of stopping in this state: the board for the opponent's turn, the interaction left in hand / GY,
        /// and the cards kept for our next turn. Removal and lethal are counted when we are the turn player.
        /// </summary>
        public static double Evaluate(Sim s, PlanContext ctx)
        {
            double v = s.Bonus;

            // Pieces (Angelechy Monster Cards in our Spell & Trap Zone).
            foreach (int piece in s.Placed)
            {
                v += 1.4 + piece switch
                {
                    Shatranga => ctx.Matchup == Matchup.SkyStriker ? 0.6 : 1.4,
                    Castellan => 1.1,
                    Bastion => s.Placed.Count > 1 ? 1.2 : 0.5,
                    Destrier => 0.5,
                    _ => 0
                };
            }
            // Duplicates of a continuous effect do not stack.
            v -= 0.9 * (s.Placed.Count - s.Placed.Distinct().Count());

            int n = s.Placed.Count;
            if (s.Field == EndgameProblem)
                v += (n >= 1 ? 0.8 : 0.1) + (n >= 2 ? 0.7 : 0) + (n >= 3 ? 0.6 : 0) + (n >= 4 ? 2.5 : 0) + (n >= 5 ? 0.8 : 0);
            else if (s.Field == Problem)
                v += s.Used.Contains("P_IGN") ? 0.4 + 0.15 * n : 0.9;

            // Monsters.
            foreach (var m in s.Mons)
            {
                // Temporary bodies still count for combat, but cannot fuel either GY send.
                if (m.Temp) { v += 0.15; continue; }
                if (m.FaceDown) { v += 0.3; continue; }
                v += m.Id switch
                {
                    BlackWingedAssaultDragon => 3.0,
                    Hyperion => s.FairyInGrave > 0 ? 2.8 : 1.2,
                    ChaosAngel => 2.4,
                    Legatia => 2.0,
                    Kusanagi => 1.6,
                    Shatranga => 1.4,
                    Bastion => 1.2,
                    Castellan => 1.1,
                    Destrier => 1.0,
                    Seneschal => 1.0,
                    CrystronPhoenix => 2.2,
                    DoomedDragon => 1.8,
                    Enlisted => 0.6,
                    Checkker or PlanetPathfinder or IronRubbleToken => 0.2,
                    _ => 0.5
                };
            }

            // Seneschal on their field.
            if (s.SenOnOpp)
                v += ctx.Matchup == Matchup.SkyStriker ? 3.0 : ctx.OpponentTurn ? -0.6 : -1.2;
            v -= 1.5 * s.OppGifts;

            // Sets for the opponent's turn (only possible on our turn).
            double SetValue(int id) => AngelechyPlanner.SetValue(s, id);
            foreach (var set in s.Sets)
                v += SetValue(set.Id);

            var handLeft = new List<int>(s.Hand);
            if (!ctx.OpponentTurn)
            {
                int free = s.FreeSt;
                var settable = s.Hand.Where(id => id is Verdict or OpeningToE4 or Disturbance or DominusPurge or DominusImpulse or Typhoon)
                    .Select(id => (Id: id, Value: SetValue(id))).OrderByDescending(x => x.Value).ToList();
                foreach (var x in settable)
                {
                    if (free <= 0) break;
                    if (x.Value <= HandValue(s, x.Id, ctx)) continue;
                    v += x.Value;
                    handLeft.Remove(x.Id);
                    free--;
                }
            }

            foreach (int id in handLeft)
                v += HandValue(s, id, ctx);

            // GY quick effects still available.
            if (s.InGrave(Verdict) && !s.Used.Contains("VER2")) v += 1.1;
            if (s.InGrave(Disturbance) && !s.Used.Contains("DIST2")) v += 0.9;
            if (s.InGrave(BrilliantMove) && !s.Used.Contains("BM2")) v += 0.6;
            if (s.InGrave(StrategyScore)) v += 0.5;
            if (s.InGrave(Opposition)) v += 0.2;

            if (s.Draws > 0)
            {
                int hits = s.Dk(Problem) + s.Dk(EndgameProblem);
                if (!s.SearchLocked)
                {
                    if (!s.Used.Contains("SS1")) hits += s.Dk(StrategyScore);
                    if (!s.Used.Contains("NS") && s.Mons.Count == 0) hits += s.Dk(Checkker);
                }
                v += s.Draws * (1.0 + Math.Min(1.0, hits / (double)Math.Max(1, s.Deck.Values.Sum())));
            }
            v -= s.NonDrawAdds * ctx.AddPenalty;
            v -= s.GyMoves * ctx.ExosisterGyPenalty;
            v -= 0.03 * s.Steps.Count;

            if (s.Opp.Any(o => o.Monster && o.FaceUp && o.AttackPosition))
            {
                var threats = s.Opp.Where(o => o.Monster && o.FaceUp && o.AttackPosition).ToList();
                var defenders = s.Mons.Select(m => new Planning.DefensiveSimulator.Block(
                    m.Defense ?? ((m.LiveAttack ?? AngelechyCardId.Attack(m.Id)) + m.BonusAtk), m.Defense == null)).ToArray();
                if (ctx.CanAttackAfter && !ctx.OpponentTurn)
                    foreach (var m in defenders.Where(m => m.AttackPosition).OrderBy(m => m.Power))
                    {
                        var kill = threats.Where(o => m.Power > o.Atk && (o.Disabled || !Opponent.LunalightRules.BattleIndestructible(o.Id)))
                            .OrderByDescending(o => o.Value).FirstOrDefault();
                        if (kill != null) threats.Remove(kill);
                    }
                int risk = Planning.DefensiveSimulator.Incoming(threats.Select(o => o.Threat), defenders);
                v -= risk >= ctx.MyLp ? 25 : risk * 0.0006;
                // A plausible extension matters less than a lethal board already in play.
                if (!ctx.OpponentTurn && ctx.OppHandCount >= 0 && risk >= ctx.MyLp / 2.0 && risk < ctx.MyLp)
                {
                    int extra = AngelechyBotBrain.ExtraAttackers(s.OppFreeZones.Count, ctx.OppHandCount + 1, threats.Count);
                    var followUp = Enumerable.Repeat(new Planning.DefensiveSimulator.Threat(AngelechyBotBrain.FollowUpAttack), extra);
                    if (Planning.DefensiveSimulator.Incoming(threats.Select(o => o.Threat).Concat(followUp), defenders) >= ctx.MyLp)
                        v -= 3;
                }
            }

            // Lethal check after the Main Phase (going second / later turns).
            if (ctx.CanAttackAfter && !ctx.OpponentTurn)
            {
                int blockers = s.Opp.Count(o => o.Monster) + (s.SenOnOpp ? 1 : 0);
                int damage = s.Mons.Where(m => !m.FaceDown && m.Defense == null).Sum(m => (m.LiveAttack ?? AngelechyCardId.Attack(m.Id)) + m.BonusAtk);
                if (blockers == 0 && damage >= ctx.OppLp)
                    v += 40;
                else if (blockers == 0)
                    v += Math.Min(damage, ctx.OppLp) / 1000.0 * 0.4;
            }

            return v;
        }

        /// <summary>Value of a face-down card in our Spell &amp; Trap Zone for the opponent's turn.</summary>
        public static double SetValue(Sim s, int id)
        {
            int verdictCount = s.AngelechyMonsterCards;
            return id switch
            {
                Verdict => verdictCount >= 5 ? 5.0 : verdictCount >= 1 ? 2.8 : 1.0,
                OpeningToE4 => s.Ex(Enlisted) + s.Ex(Castellan) + s.Ex(Destrier) > 0 &&
                    (s.Dk(Problem) + s.Dk(EndgameProblem) > 0 || s.InGrave(Problem) || s.InGrave(EndgameProblem) || s.InHand(Problem) || s.InHand(EndgameProblem) || s.Field != 0) ? 2.6 : 0.6,
                Disturbance => s.Mons.Any(m => m.Id == Enlisted && m.CanUseEffect) ? 1.8 : 0.6,
                ForbiddenChalice => 1.7,
                DominusPurge or DominusImpulse => 1.5,
                Typhoon => 1.3,
                _ => 0
            };
        }

        public static double HandValue(Sim s, int id, PlanContext ctx) => id switch
        {
            AshBlossom => 2.2,
            ForbiddenChalice => 1.2,
            EffectVeiler => 2.0,
            GhostOgre => 1.9,
            GhostMourner => 1.7,
            DrollAndLockBird => 1.6,
            Problem => s.Field == Problem ? 0.8 : 1.8,
            Opposition => 2.2,
            StrategyScore => 2.0,
            Terraforming => 1.3,
            FoolishBurialGoods => 0.9,
            BrilliantMove => 1.0,
            EndgameProblem => 0.8,
            PotOfProsperity => 0.6,
            OpeningToE4 => 0.7,
            Verdict => 0.8,
            Disturbance => 0.7,
            DominusPurge or DominusImpulse => 0.9,
            SkullMeister => 1.7,
            // Only live while we control no monsters on their turn: developing the field turns it off.
            PsyFramegearDelta => s.Mons.Count == 0 ? 2.1 : 0.4,
            PsyFrameDriver => 0.1,
            Checkker => s.Used.Contains("NS") ? 0.6 : 1.4,
            PlanetPathfinder => s.Used.Contains("NS") ? 0.5 : 1.2,
            TraptantalizingTune => 1.3,
            Typhoon => 0.9,
            _ => 0.5
        };

        #endregion
    }
}
