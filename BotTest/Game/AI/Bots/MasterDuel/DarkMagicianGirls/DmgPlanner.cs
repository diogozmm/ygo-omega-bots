using System.Diagnostics;
using BotTest.Game.AI.Planning;
using static BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls.DmgCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    /// <summary>
    /// Planner of our Main Phase: a depth-first search over <see cref="Sim"/> where every node is also a possible
    /// stopping point (its value is <see cref="Evaluate"/>). The deck is midrange: most plays are independent, so the
    /// search mostly decides ORDER (Souls before Bond, Talisman before the DM cards, Dark Magic Expanded before the
    /// Fusion against Karmael, the cheap bait before the payoff) and whether a card is worth more spent or kept.
    /// Card effects follow the Omega scripts (see <see cref="DmgCardId"/>); random outcomes (draws, Circle's
    /// excavation) are valued by expectation and the bot re-plans at every prompt with the real result.
    /// Public information only: the opponent's hand is a count, their face-down cards have no identity.
    /// </summary>
    public static class DmgPlanner
    {
        // ------------------------------------------------------------------ tags / profile

        public static StepTags TagsOf(PlanStep s)
        {
            const StepTags E = StepTags.Engine, SS = StepTags.SpecialSummon, ST = StepTags.SpellTrapActivation, M = StepTags.MonsterEffectOnField;
            return s.Kind switch
            {
                StepKind.NormalSummon when s.Card == BerryMagicianGirl && s.Y != 0 => StepTags.NormalSummon | StepTags.DeckSearch | M | E,
                StepKind.NormalSummon => StepTags.NormalSummon,
                // Souls' Deck send is a COST (Ash cannot answer it); the revive moves a card out of the GY.
                StepKind.SoulsHand => SS | (s.Y != 0 ? StepTags.GyEffect : 0) | E,
                StepKind.SoulsDraw => StepTags.Draw | M | E,
                // The Set from the Deck is not an add / summon / send: Ash does not apply.
                StepKind.PharaohHand => SS | E,
                StepKind.PharaohWipe => M | E,
                StepKind.LemonSearch => StepTags.DeckSearch | M | E,
                StepKind.ChocolateDraw => StepTags.Draw | M,
                StepKind.Curtain => ST | SS | (s.XFrom == 0 ? StepTags.DeckSummon : 0) | (s.Y != 0 ? StepTags.DeckSearch : 0) | E,
                StepKind.Bond => ST | SS | (s.XFrom == 0 ? StepTags.DeckSummon : 0) | (s.XFrom == 2 ? StepTags.GyEffect : 0) | E,
                StepKind.CircleActivate => ST | StepTags.DeckSearch | E,
                StepKind.BurningAttack => ST | E,
                StepKind.Expanded => ST,
                // Quintet's destruction is a monster trigger on the field: Veiler / Impermanence answer it.
                StepKind.Magicalized => ST | StepTags.ExtraSummon | SS | StepTags.GyEffect | (s.X == QuintetMagician ? M : 0) | E,
                StepKind.Polymerization or StepKind.GreaterPolymerization => ST | StepTags.ExtraSummon | SS | (s.X == QuintetMagician ? M : 0) | E,
                StepKind.XyzEbon or StepKind.XyzMagiGal or StepKind.XyzEbonOnGal => StepTags.ExtraSummon | SS,
                StepKind.EbonSummon => M | SS | (s.XFrom == 0 ? StepTags.DeckSummon : 0) | E,
                StepKind.MagiGalSteal => M | E,
                _ => StepTags.None
            };
        }

        /// <summary>How much the opponent wants to stop this step with a visible on-board negate (Karmael). They use it from 3 up.</summary>
        public static double Importance(PlanStep s) => s.Kind switch
        {
            StepKind.SoulsHand => 3,
            StepKind.SoulsDraw => 2,
            StepKind.PharaohHand => 2.5,
            StepKind.PharaohWipe => 3,
            StepKind.LemonSearch => 2.5,
            StepKind.NormalSummon when s.Card == BerryMagicianGirl => 2,
            StepKind.ChocolateDraw => 1,
            StepKind.Bond => 3,
            StepKind.BurningAttack => 4,
            StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization => s.X == QuintetMagician ? 6 : 5,
            StepKind.EbonSummon => 3,
            StepKind.MagiGalSteal => 3.5,
            _ => 0
        };

        private static bool IsSpellTrapStep(PlanStep s) => s.Kind is StepKind.Curtain or StepKind.Bond or StepKind.CircleActivate or StepKind.BurningAttack or
            StepKind.Expanded or StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization;

        /// <summary>Karmael's negate applies to monster effects and Normal Spell/Trap Cards (not Quick-Play / Continuous).</summary>
        private static bool KarmaelCanHit(PlanStep s) => s.Kind switch
        {
            StepKind.SoulsHand or StepKind.SoulsDraw or StepKind.PharaohHand or StepKind.PharaohWipe or StepKind.LemonSearch or
                StepKind.ChocolateDraw or StepKind.EbonSummon or StepKind.MagiGalSteal => true,
            StepKind.NormalSummon => s.Card == BerryMagicianGirl && s.Y != 0,
            StepKind.Bond or StepKind.BurningAttack or StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization => true,
            _ => false
        };

        /// <summary>The activated card mentions DM: a ready Talisman negates the monster effect that answers it.</summary>
        public static bool TalismanCovers(PlanStep s) => s.Kind switch
        {
            StepKind.SoulsHand or StepKind.SoulsDraw or StepKind.Curtain or StepKind.Bond or StepKind.CircleActivate or StepKind.Expanded => true,
            _ => false
        };

        // ------------------------------------------------------------------ search

        /// <summary>Each activation is a window for the opponent: between equal boards the shorter line wins.</summary>
        private const double StepCost = 0.05;

        public static PlanResult Plan(Sim root, PlanContext ctx)
        {
            var search = new Search(ctx);
            var result = new PlanResult { StopScore = Evaluate(root, ctx) };
            var candidates = new List<(List<PlanStep>, List<Sim>, double)>();
            if (IsLethal(root, ctx))
            {
                result.BestScore = result.StopScore;
                result.Final = root;
                return result;
            }
            var roots = Steps(root, ctx).Select(step => (Step: step, Child: Apply(root, step, ctx))).Where(r => r.Child != null).ToList();
            // Every first step gets its share of the budget, so the robust choice compares real alternatives.
            int share = Math.Max(120, ctx.Budget / Math.Max(1, roots.Count));
            long timeShare = Math.Max(15, 1000 / Math.Max(1, roots.Count));
            foreach (var (step, child) in roots)
            {
                search.Limit(share, timeShare);
                var (value, steps, states) = search.Best(child!, 1);
                value -= StepCost;
                var line = new List<PlanStep> { step };
                line.AddRange(steps);
                var lineStates = new List<Sim> { root, child! };
                lineStates.AddRange(states);
                candidates.Add((line, lineStates, value));
            }

            result.Nodes = search.Nodes;
            var best = candidates.OrderByDescending(c => c.Item3).FirstOrDefault();
            if (best.Item1 != null && best.Item3 > result.StopScore)
            {
                result.Steps = best.Item1;
                result.BestScore = best.Item3;
                result.Final = best.Item2[^1];
            }
            else
            {
                result.BestScore = result.StopScore;
                result.Final = root;
            }
            result.Candidates = candidates.OrderByDescending(c => c.Item3).ToList();
            return result;
        }

        private sealed class Search
        {
            private readonly PlanContext _ctx;
            private readonly Dictionary<string, (double, List<PlanStep>, List<Sim>)> _memo = new();
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private int _nodeLimit;
            private long _timeLimit;
            public int Nodes;
            public bool Exhausted => Nodes >= _nodeLimit || _clock.ElapsedMilliseconds > _timeLimit;

            public Search(PlanContext ctx)
            {
                _ctx = ctx;
                _nodeLimit = ctx.Budget;
                _timeLimit = 1200;
            }

            /// <summary>Gives the next subtree this many more nodes / milliseconds.</summary>
            public void Limit(int nodes, long ms)
            {
                _nodeLimit = Nodes + nodes;
                _timeLimit = _clock.ElapsedMilliseconds + ms;
            }

            public (double Value, List<PlanStep> Steps, List<Sim> States) Best(Sim s, int depth)
            {
                Nodes++;
                double stop = Evaluate(s, _ctx);
                // Lethal on board: every further activation only gives them a window (seen live: the bot kept extending at 80+).
                if (depth >= _ctx.MaxDepth || Exhausted || IsLethal(s, _ctx))
                    return (stop, new List<PlanStep>(), new List<Sim>());
                string key = s.Signature();
                if (_memo.TryGetValue(key, out var hit))
                    return hit;

                var best = (stop, new List<PlanStep>(), new List<Sim>());
                foreach (var step in Steps(s, _ctx))
                {
                    var child = Apply(s, step, _ctx);
                    if (child == null)
                        continue;
                    var (value, steps, states) = Best(child, depth + 1);
                    value -= StepCost;
                    if (value > best.Item1 + 1e-6)
                    {
                        var line = new List<PlanStep> { step };
                        line.AddRange(steps);
                        var lineStates = new List<Sim> { child };
                        lineStates.AddRange(states);
                        best = (value, line, lineStates);
                    }
                    if (Exhausted)
                        break;
                }
                _memo[key] = best;
                return best;
            }
        }

        // ------------------------------------------------------------------ step generation

        public static IEnumerable<PlanStep> Steps(Sim s, PlanContext ctx)
        {
            var steps = new List<PlanStep>();
            var handSet = s.Hand.Where(id => id != UnknownCard).Distinct().ToList();
            bool any(int id) => s.Hand.Contains(id);

            // Normal Summon (Lv4 or lower; Berry searches a Magician Girl).
            if (!s.NormalSummonUsed && s.FreeZones > 0)
            {
                foreach (int id in handSet.Where(id => id is BerryMagicianGirl or LemonMagicianGirl or ChocolateMagicianGirl or AppleMagicianGirl or MagiciansSouls))
                {
                    if (id == BerryMagicianGirl && !s.SearchLocked)
                    {
                        foreach (int girl in MagicianGirls.Where(g => s.InDeck(g) > 0))
                            steps.Add(new PlanStep(StepKind.NormalSummon, id, Y: girl));
                    }
                    else
                        steps.Add(new PlanStep(StepKind.NormalSummon, id));
                }
            }
            // Tribute Summon (1 Tribute): Kiwi on the field shields every Spellcaster; DMG enables Bond-free Dark Burning Attack.
            if (!s.NormalSummonUsed)
            {
                var fodder = s.Mons.Where(m => m.FaceUp && !m.Stolen && !IsExtra(m.Id)).OrderBy(m => MonValue(m, s)).FirstOrDefault();
                if (fodder != null)
                    foreach (int id in handSet.Where(id => id is KiwiMagicianGirl or DarkMagicianGirl))
                        steps.Add(new PlanStep(StepKind.NormalSummon, id, Mats: new[] { -fodder.Id }));
            }

            // Magicians' Souls from the hand.
            if (!s.GyToBanish && any(MagiciansSouls) && !s.Used.Contains("SOULS1"))
            {
                foreach (int send in new[] { DarkMagicianId, DarkMagicianGirl, PharaohsServant }.Where(id => s.InDeck(id) > 0))
                {
                    if (s.FreeZones > 0)
                        steps.Add(new PlanStep(StepKind.SoulsHand, MagiciansSouls, X: send));
                    if (s.FreeZones > 0 && !s.GyToBanish)
                    {
                        var revivable = s.Grave.Append(send).Where(id => IsDmNamed(id) || id == DarkMagicianGirl).Distinct();
                        foreach (int revive in revivable)
                            steps.Add(new PlanStep(StepKind.SoulsHand, MagiciansSouls, X: send, Y: revive));
                    }
                }
            }

            // Magicians' Souls on the field: send up to 2 S/T, draw that many.
            if (!s.SearchLocked && !s.GyToBanish && s.Mons.Any(m => m.Id == MagiciansSouls && m.FaceUp && !m.Locked && !m.Stolen) && !s.Used.Contains("SOULS2"))
            {
                var fodder = s.Hand.Where(IsSpellTrap).Select(id => (Id: id, Keep: HandValue(id, s)))
                    .Concat(s.Spells.Select(sp => (Id: -sp.Id, Keep: SpellValue(sp, s))))
                    .OrderBy(x => x.Keep).ToList();
                if (fodder.Count >= 1)
                    steps.Add(new PlanStep(StepKind.SoulsDraw, MagiciansSouls, Mats: new[] { fodder[0].Id }));
                if (fodder.Count >= 2)
                    steps.Add(new PlanStep(StepKind.SoulsDraw, MagiciansSouls, Mats: new[] { fodder[0].Id, fodder[1].Id }));
            }

            // Pharaoh's Servant: hand summon (+ Set a DM card) or quick wipe of their Spells/Traps.
            if (!s.Used.Contains("PS"))
            {
                int spell = s.Hand.Where(IsSpell).OrderBy(id => HandValue(id, s)).FirstOrDefault();
                if (any(PharaohsServant) && spell != 0 && s.FreeZones > 0)
                {
                    steps.Add(new PlanStep(StepKind.PharaohHand, PharaohsServant, X: spell));
                    if (s.FreeSpellZones > 0)
                        foreach (int set in DmSpellTraps.Where(id => s.InDeck(id) > 0))
                            steps.Add(new PlanStep(StepKind.PharaohHand, PharaohsServant, X: spell, Y: set));
                }
                if (spell != 0 && s.Mons.Any(m => m.Id == PharaohsServant && m.FaceUp && !m.Locked && !m.Stolen) && s.Opp.Any(o => !o.Monster))
                    steps.Add(new PlanStep(StepKind.PharaohWipe, PharaohsServant, X: spell, Src: StepSource.Field));
            }

            // Lemon: Tribute another Magician Girl, add any Spellcaster.
            if (!s.SearchLocked && s.Mons.Any(m => m.Id == LemonMagicianGirl && m.FaceUp && !m.Locked && !m.EffectUsed))
            {
                var tributes = s.Mons.Where(m => m.FaceUp && !m.Stolen && MagicianGirls.Contains(m.Id) && m.Id != LemonMagicianGirl).Select(m => m.Id).Distinct();
                foreach (int tribute in tributes)
                    foreach (int add in Spellcasters.Where(id => !IsExtra(id) && s.InDeck(id) > 0))
                        steps.Add(new PlanStep(StepKind.LemonSearch, LemonMagicianGirl, X: tribute, Y: add, Src: StepSource.Field));
            }

            // Chocolate: discard a Spellcaster, draw 1.
            if (!s.SearchLocked && s.Mons.Any(m => m.Id == ChocolateMagicianGirl && m.FaceUp && !m.Locked && !m.EffectUsed && !m.Disabled))
            {
                int discard = s.Hand.Where(id => Spellcasters.Contains(id)).OrderBy(id => DiscardKeep(id, s)).FirstOrDefault();
                if (discard != 0)
                    steps.Add(new PlanStep(StepKind.ChocolateDraw, ChocolateMagicianGirl, X: discard, Src: StepSource.Field));
            }

            // Dark Magical Curtain.
            if (!s.Used.Contains("CURTAIN") && s.FreeZones > 0)
            {
                StepSource? src = any(DarkMagicalCurtain) && s.FreeSpellZones > 0 ? StepSource.Hand
                    : s.Spells.Any(x => x.Id == DarkMagicalCurtain && !x.FaceUp && !x.SetThisTurn) ? StepSource.SetCard : null;
                if (src != null)
                {
                    var bodies = DarkSpellcasters.Where(id => s.InDeck(id) > 0).Select(id => (Id: id, From: 0))
                        .Concat(DarkSpellcasters.Where(any).Select(id => (Id: id, From: 1)));
                    foreach (var (id, from) in bodies)
                    {
                        bool search = (id is DarkMagicianId or DarkMagicianGirl) && !s.SearchLocked;
                        if (!search)
                            steps.Add(new PlanStep(StepKind.Curtain, DarkMagicalCurtain, X: id, XFrom: from, Src: src.Value));
                        else
                            foreach (int add in DmSpellTraps.Where(t => t != DarkMagicalCurtain && s.InDeck(t) > 0).DefaultIfEmpty(0))
                                steps.Add(new PlanStep(StepKind.Curtain, DarkMagicalCurtain, X: id, Y: add, XFrom: from, Src: src.Value));
                    }
                }
            }

            // Bond Between Teacher and Student.
            if (!s.Used.Contains("BOND") && s.DmOnField && s.FreeZones > 0)
            {
                StepSource? src = any(BondTeacherStudent) && s.FreeSpellZones > 0 ? StepSource.Hand
                    : s.Spells.Any(x => x.Id == BondTeacherStudent && !x.FaceUp) ? StepSource.SetCard : null;
                if (src != null)
                {
                    int setRoom = s.FreeSpellZones - (src == StepSource.Hand ? 1 : 0);
                    int set = setRoom > 0 && s.InDeck(DarkBurningAttack) > 0 ? DarkBurningAttack : 0;
                    if (s.InDeck(DarkMagicianGirl) > 0) steps.Add(new PlanStep(StepKind.Bond, BondTeacherStudent, X: DarkMagicianGirl, Y: set, XFrom: 0, Src: src.Value));
                    if (any(DarkMagicianGirl)) steps.Add(new PlanStep(StepKind.Bond, BondTeacherStudent, X: DarkMagicianGirl, Y: set, XFrom: 1, Src: src.Value));
                    if (s.Grave.Contains(DarkMagicianGirl) && !s.GyToBanish) steps.Add(new PlanStep(StepKind.Bond, BondTeacherStudent, X: DarkMagicianGirl, Y: set, XFrom: 2, Src: src.Value));
                }
            }

            // Dark Magical Circle (activation excavates 3).
            if (!s.Used.Contains("CIRCLE1") && !s.Spells.Any(x => x.Id == DarkMagicalCircle && x.FaceUp))
            {
                if (any(DarkMagicalCircle) && s.FreeSpellZones > 0)
                    steps.Add(new PlanStep(StepKind.CircleActivate, DarkMagicalCircle));
                else if (s.Spells.Any(x => x.Id == DarkMagicalCircle && !x.FaceUp))
                    steps.Add(new PlanStep(StepKind.CircleActivate, DarkMagicalCircle, Src: StepSource.SetCard));
            }

            // Dark Burning Attack: a face-up DMG, at least one face-up opponent monster it can destroy.
            if (s.DmgOnField && s.Opp.Any(o => o.Monster && o.FaceUp && !o.ImmuneDestroyEffect))
            {
                if (any(DarkBurningAttack) && s.FreeSpellZones > 0)
                    steps.Add(new PlanStep(StepKind.BurningAttack, DarkBurningAttack));
                else if (s.Spells.Any(x => x.Id == DarkBurningAttack && !x.FaceUp))
                    steps.Add(new PlanStep(StepKind.BurningAttack, DarkBurningAttack, Src: StepSource.SetCard));
            }

            // Dark Magic Expanded on our turn: shield the next S/T (Karmael / Spell negation), or +1000 for damage.
            if (!s.ExpandedShield && s.DmDmgCount >= 1)
            {
                StepSource? src = any(DarkMagicExpanded) && s.FreeSpellZones > 0 ? StepSource.Hand
                    : s.Spells.Any(x => x.Id == DarkMagicExpanded && !x.FaceUp && !x.SetThisTurn) ? StepSource.SetCard : null;
                bool shieldUseful = s.DmDmgCount >= 2 && (s.KarmaelReady > 0 || s.ExoTriggerLive);
                if (src != null && (shieldUseful || ctx.CanAttack))
                {
                    var pump = s.Mons.Where(m => m.FaceUp && !m.Stolen && (DarkSpellcasters.Contains(m.Id) || IsExtra(m.Id)))
                        .OrderByDescending(m => m.Attack(s)).FirstOrDefault();
                    steps.Add(new PlanStep(StepKind.Expanded, DarkMagicExpanded, X: pump?.Id ?? 0, Src: src.Value));
                }
            }

            // Fusion Summons.
            if (!s.Used.Contains("MAGIF"))
            {
                StepSource? src = any(MagicalizedFusion) && s.FreeSpellZones > 0 ? StepSource.Hand
                    : s.Spells.Any(x => x.Id == MagicalizedFusion && !x.FaceUp) ? StepSource.SetCard : null;
                if (src != null)
                    foreach (var (fusion, mats) in FusionOptions(s, fromGrave: true))
                        steps.Add(new PlanStep(StepKind.Magicalized, MagicalizedFusion, X: fusion, Src: src.Value, Mats: mats));
            }
            foreach (int poly in new[] { Polymerization, GreaterPolymerization })
            {
                StepSource? src = any(poly) && s.FreeSpellZones > 0 ? StepSource.Hand
                    : s.Spells.Any(x => x.Id == poly && !x.FaceUp) ? StepSource.SetCard : null;
                if (src == null)
                    continue;
                foreach (var (fusion, mats) in FusionOptions(s, fromGrave: false))
                {
                    if (poly == GreaterPolymerization && fusion != QuintetMagician)
                        continue;
                    steps.Add(new PlanStep(poly == Polymerization ? StepKind.Polymerization : StepKind.GreaterPolymerization, poly, X: fusion, Src: src.Value, Mats: mats));
                }
            }

            // Xyz Summons (Genesys: Main Monster Zones only, no Link).
            var lv7 = s.Mons.Where(m => m.FaceUp && !m.Stolen && IsDmNamed(m.Id)).ToList();
            if (lv7.Count >= 2 && s.Extra.GetValueOrDefault(EbonIllusionMagician) > 0)
                steps.Add(new PlanStep(StepKind.XyzEbon, EbonIllusionMagician, Mats: lv7.OrderBy(m => MonValue(m, s)).Take(2).Select(m => -m.Id).ToArray()));
            var lv6 = s.Mons.Where(m => m.FaceUp && !m.Stolen && m.Id == DarkMagicianGirl).ToList();
            if (lv6.Count >= 2 && s.Extra.GetValueOrDefault(MagiMagiGal) > 0)
                steps.Add(new PlanStep(StepKind.XyzMagiGal, MagiMagiGal, Mats: lv6.Take(2).Select(m => -m.Id).ToArray()));
            if (s.Mons.Any(m => m.Id == MagiMagiGal && m.FaceUp) && s.Extra.GetValueOrDefault(EbonIllusionMagician) > 0)
                steps.Add(new PlanStep(StepKind.XyzEbonOnGal, EbonIllusionMagician, Mats: new[] { -MagiMagiGal }));

            // Ebon Illusion: detach, Special Summon Dark Magician.
            var ebon = s.Mons.FirstOrDefault(m => m.Id == EbonIllusionMagician && m.FaceUp && !m.EffectUsed && m.Mats > 0);
            if (ebon != null && s.FreeZones > 0)
            {
                if (any(DarkMagicianId)) steps.Add(new PlanStep(StepKind.EbonSummon, EbonIllusionMagician, X: DarkMagicianId, XFrom: 1, Src: StepSource.Field));
                if (s.InDeck(DarkMagicianId) > 0) steps.Add(new PlanStep(StepKind.EbonSummon, EbonIllusionMagician, X: DarkMagicianId, XFrom: 0, Src: StepSource.Field));
            }

            // Magi Magi Gal: banish a hand card, take their best monster until the End Phase.
            var gal = s.Mons.FirstOrDefault(m => m.Id == MagiMagiGal && m.FaceUp && !m.EffectUsed && m.Mats > 0);
            if (gal != null && s.FreeZones > 0 && s.Hand.Count > 0)
            {
                int target = BestTargetIndex(s, monstersOnly: true);
                if (target >= 0)
                {
                    int banish = s.Hand.OrderBy(id => id == UnknownCard ? 1.6 : HandValue(id, s)).First();
                    steps.Add(new PlanStep(StepKind.MagiGalSteal, MagiMagiGal, X: banish, Y: target, Src: StepSource.Field));
                }
            }

            // Set Talisman first when DM cards are about to be activated (it can be flipped this turn by revealing a Spellcaster).
            if (any(DarkMagicTalisman) && s.FreeSpellZones > 0 && !s.TalismanReady && s.Hand.Any(id => Spellcasters.Contains(id)) &&
                s.Hand.Any(id => id is MagiciansSouls or DarkMagicalCurtain or BondTeacherStudent or DarkMagicalCircle))
                steps.Add(new PlanStep(StepKind.SetTalisman, DarkMagicTalisman));

            // Set a small monster face-down when their attackers threaten us (a Defense blocker takes no damage).
            bool spareKuriboh = s.Hand.Count(id => id == Magikuriboh) > 1 && s.GyToBanish;
            if (!s.NormalSummonUsed && s.FreeZones > 0 && (s.Opp.Any(o => o.Monster) || spareKuriboh))
                foreach (int id in handSet.Where(id => IsMonster(id) && Level(id) <= 4 && (id == Magikuriboh || s.Opp.Any(o => o.Monster))))
                    steps.Add(new PlanStep(StepKind.SetMonster, id));

            return steps;
        }

        /// <summary>Fusion options with the cheapest legal materials. Magicalized: field + GY (GY first). Polymerization: hand + field (hand first).</summary>
        private static IEnumerable<(int Fusion, int[] Mats)> FusionOptions(Sim s, bool fromGrave)
        {
            if (s.FreeZones == 0 && !s.Mons.Any())
                yield break;

            // Candidate materials: (encoded id, name, keep value). Negative id = on our field.
            var pool = new List<(int Code, int Name, double Keep)>();
            foreach (var m in s.Mons.Where(m => m.FaceUp && !m.Stolen && Spellcasters.Contains(m.Id) && m.Id != QuintetMagician))
                pool.Add((-m.Id, NameCode(m.Id), MonValue(m, s) + 0.6));
            if (fromGrave)
            {
                if (!s.GyToBanish || s.Grave.Count > 0)
                    foreach (int id in s.Grave.Where(id => Spellcasters.Contains(id) && !IsExtra(id)))
                        pool.Add((id, NameCode(id), 0.25 + (IsDmNamed(id) ? 0.4 : 0)));
            }
            else
            {
                foreach (int id in s.Hand.Where(id => id != UnknownCard && Spellcasters.Contains(id)))
                    pool.Add((id, NameCode(id), HandValue(id, s)));
            }

            // The Dark Magicians: DM / DMG + 1 Spellcaster.
            if (s.Extra.GetValueOrDefault(TheDarkMagicians) > 0)
            {
                var order = Enumerable.Range(0, pool.Count).OrderBy(i => pool[i].Keep).ToList();
                var seen = new HashSet<string>();
                foreach (int k in order.Where(i => pool[i].Name is DarkMagicianId or DarkMagicianGirl).Take(2))
                {
                    int second = order.FirstOrDefault(i => i != k, -1);
                    if (second < 0)
                        continue;
                    var mats = new[] { pool[k].Code, pool[second].Code };
                    if (seen.Add(string.Join(",", mats.OrderBy(x => x))) && FreesZoneOrRoom(s, mats))
                        yield return (TheDarkMagicians, mats);
                }
            }

            // Quintet Magician: 5 Spellcasters with different names (its destruction needs that).
            if (s.Extra.GetValueOrDefault(QuintetMagician) > 0)
            {
                var byName = pool.GroupBy(p => p.Name).Select(g => g.OrderBy(p => p.Keep).First()).OrderBy(p => p.Keep).ToList();
                if (byName.Count >= 5)
                {
                    var mats = byName.Take(5).Select(p => p.Code).ToArray();
                    if (FreesZoneOrRoom(s, mats))
                        yield return (QuintetMagician, mats);
                }
            }
        }

        private static bool FreesZoneOrRoom(Sim s, int[] mats) => s.FreeZones > 0 || mats.Any(m => m < 0);

        // ------------------------------------------------------------------ apply

        /// <summary>The state after the step resolves, or null when it is not legal in the simulation.</summary>
        public static Sim? Apply(Sim before, PlanStep step, PlanContext ctx)
        {
            var s = before.Clone();
            if (!PayCost(s, step))
                return null;

            // A visible Exosister Karmael hijacks the first important monster effect / Normal Spell / Normal Trap.
            if (s.KarmaelReady > 0 && KarmaelCanHit(step) && Importance(step) >= 3 && !(IsSpellTrapStep(step) && s.ExpandedShield))
            {
                if (TalismanCovers(step) && s.TalismanReady)
                {
                    ConsumeTalisman(s);
                    s.KarmaelReady--;
                }
                else
                {
                    s.KarmaelReady--;
                    // "Add 1 card from your opponent's GY to their hand": we get our best GY card back.
                    int back = s.Grave.Where(id => id != UnknownCard).OrderByDescending(id => HandValue(id, s)).FirstOrDefault();
                    if (back != 0)
                    {
                        s.Grave.Remove(back);
                        s.Hand.Add(back);
                    }
                    return s;
                }
            }

            Resolve(s, step, nukeNegated: false);
            return s;
        }

        /// <summary>For the robust selector: the step was activated and stopped (costs paid, effect not applied).</summary>
        public static Sim Interrupt(Sim before, Sim after, PlanStep step)
        {
            // Dark Magic Expanded 2+: they cannot respond to our Spell/Trap activations.
            if (before.ExpandedShield && IsSpellTrapStep(step))
                return after;
            // A ready Talisman negates the monster effect that answers a card mentioning DM.
            if (TalismanCovers(step) && before.TalismanReady)
            {
                var kept = after.Clone();
                ConsumeTalisman(kept);
                return kept;
            }
            var s = before.Clone();
            if (!PayCost(s, step))
                return before;
            // Quintet: the Fusion resolves, only its destruction trigger is negated (Veiler / Impermanence).
            if (step.X == QuintetMagician && step.Kind is StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization)
                Resolve(s, step, nukeNegated: true);
            return s;
        }

        private static void ConsumeTalisman(Sim s)
        {
            var t = s.Spells.FirstOrDefault(x => x.Id == DarkMagicTalisman && !x.FaceUp);
            if (t == null)
                return;
            s.Spells.Remove(t);
            s.ToGrave(DarkMagicTalisman);
            s.TalismanUses++;
        }

        private static bool PayCost(Sim s, PlanStep step)
        {
            switch (step.Kind)
            {
                case StepKind.NormalSummon:
                    foreach (int m in step.Materials)
                    {
                        var tribute = s.Mons.FirstOrDefault(x => x.Id == -m && x.FaceUp && !x.Stolen);
                        if (tribute == null) return false;
                        s.Mons.Remove(tribute);
                        s.ToGrave(tribute.Id);
                    }
                    if (!s.Hand.Remove(step.Card) || s.FreeZones == 0) return false;
                    s.NormalSummonUsed = true;
                    s.Mons.Add(new SimMon { Id = step.Card });
                    return true;
                case StepKind.SoulsHand:
                    if (s.GyToBanish || !s.Hand.Contains(MagiciansSouls) || s.InDeck(step.X) == 0) return false;
                    s.Used.Add("SOULS1");
                    s.TakeFromDeck(step.X);
                    s.ToGrave(step.X);
                    return true;
                case StepKind.SoulsDraw:
                {
                    var souls = s.Mons.FirstOrDefault(m => m.Id == MagiciansSouls && m.FaceUp && !m.Locked);
                    if (s.GyToBanish || souls == null) return false;
                    s.Used.Add("SOULS2");
                    foreach (int m in step.Materials)
                    {
                        if (m > 0 ? !s.Hand.Remove(m) : !RemoveSpell(s, -m)) return false;
                        s.ToGrave(Math.Abs(m));
                    }
                    return true;
                }
                case StepKind.PharaohHand:
                    if (!s.Hand.Contains(PharaohsServant) || !s.Hand.Contains(step.X) || s.FreeZones == 0) return false;
                    s.Used.Add("PS");
                    return true;
                case StepKind.PharaohWipe:
                    if (!s.Hand.Remove(step.X)) return false;
                    s.ToGrave(step.X);
                    s.Used.Add("PS");
                    return true;
                case StepKind.LemonSearch:
                {
                    var lemon = s.Mons.FirstOrDefault(m => m.Id == LemonMagicianGirl && m.FaceUp && !m.EffectUsed && !m.Locked);
                    var tribute = s.Mons.FirstOrDefault(m => m.Id == step.X && m.FaceUp && !m.Stolen && m != lemon);
                    if (lemon == null || tribute == null) return false;
                    lemon.EffectUsed = true;
                    s.Mons.Remove(tribute);
                    s.ToGrave(tribute.Id);
                    return true;
                }
                case StepKind.ChocolateDraw:
                {
                    var choco = s.Mons.FirstOrDefault(m => m.Id == ChocolateMagicianGirl && m.FaceUp && !m.EffectUsed && !m.Locked);
                    if (choco == null || !s.Hand.Remove(step.X)) return false;
                    choco.EffectUsed = true;
                    s.ToGrave(step.X);
                    return true;
                }
                case StepKind.Curtain or StepKind.Bond or StepKind.CircleActivate or StepKind.BurningAttack or StepKind.Expanded or
                    StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization:
                {
                    if (step.Src == StepSource.Hand ? !s.Hand.Remove(step.Card) : !RemoveSpell(s, step.Card)) return false;
                    if (step.Kind == StepKind.Curtain) s.Used.Add("CURTAIN");
                    if (step.Kind == StepKind.Bond) s.Used.Add("BOND");
                    if (step.Kind == StepKind.CircleActivate) s.Used.Add("CIRCLE1");
                    if (step.Kind == StepKind.Magicalized) s.Used.Add("MAGIF");
                    // The activated card stays on the field while it resolves; Circle stays there, the others go to the GY.
                    if (step.Kind == StepKind.CircleActivate)
                        s.Spells.Add(new SimSpell { Id = DarkMagicalCircle, FaceUp = true });
                    else
                        s.ToGrave(step.Card);
                    return true;
                }
                case StepKind.XyzEbon or StepKind.XyzMagiGal or StepKind.XyzEbonOnGal:
                {
                    int mats = 0;
                    foreach (int m in step.Materials)
                    {
                        var mon = s.Mons.FirstOrDefault(x => x.Id == -m && x.FaceUp && !x.Stolen);
                        if (mon == null) return false;
                        s.Mons.Remove(mon);
                        mats += step.Kind == StepKind.XyzEbonOnGal ? mon.Mats + 1 : 1;
                    }
                    if (s.Extra.GetValueOrDefault(step.Card) == 0) return false;
                    s.Extra[step.Card]--;
                    s.Mons.Add(new SimMon { Id = step.Card, Mats = mats });
                    s.SpecialSummons++;
                    return true;
                }
                case StepKind.EbonSummon:
                {
                    var ebon = s.Mons.FirstOrDefault(m => m.Id == EbonIllusionMagician && m.FaceUp && !m.EffectUsed && m.Mats > 0);
                    if (ebon == null) return false;
                    ebon.EffectUsed = true;
                    ebon.Mats--;
                    return true;
                }
                case StepKind.MagiGalSteal:
                {
                    var gal = s.Mons.FirstOrDefault(m => m.Id == MagiMagiGal && m.FaceUp && !m.EffectUsed && m.Mats > 0);
                    if (gal == null || !s.Hand.Remove(step.X)) return false;
                    gal.EffectUsed = true;
                    gal.Mats--;
                    if (step.X != UnknownCard) s.Banished.Add(step.X);
                    return true;
                }
                case StepKind.SetMonster:
                    if (!s.Hand.Remove(step.Card) || s.FreeZones == 0) return false;
                    s.NormalSummonUsed = true;
                    s.Mons.Add(new SimMon { Id = step.Card, FaceUp = false, AttackPos = false });
                    return true;
                case StepKind.SetTalisman:
                    if (!s.Hand.Remove(DarkMagicTalisman) || s.FreeSpellZones == 0) return false;
                    s.Spells.Add(new SimSpell { Id = DarkMagicTalisman, SetThisTurn = true });
                    return true;
            }
            return false;
        }

        private static bool RemoveSpell(Sim s, int id)
        {
            var spell = s.Spells.FirstOrDefault(x => x.Id == id && !x.FaceUp) ?? s.Spells.FirstOrDefault(x => x.Id == id);
            if (spell == null)
                return false;
            s.Spells.Remove(spell);
            return true;
        }

        private static void Resolve(Sim s, PlanStep step, bool nukeNegated)
        {
            switch (step.Kind)
            {
                case StepKind.NormalSummon:
                    if (step.Card == BerryMagicianGirl && step.Y != 0 && !s.SearchLocked && s.InDeck(step.Y) > 0)
                    {
                        s.TakeFromDeck(step.Y);
                        s.Hand.Add(step.Y);
                    }
                    break;
                case StepKind.SoulsHand:
                    if (step.Y == 0)
                    {
                        s.Hand.Remove(MagiciansSouls);
                        Summon(s, MagiciansSouls);
                    }
                    else
                    {
                        s.Hand.Remove(MagiciansSouls);
                        s.ToGrave(MagiciansSouls);
                        if (!s.GyToBanish && s.Grave.Remove(step.Y))
                        {
                            LeaveGrave(s);
                            Summon(s, step.Y);
                        }
                    }
                    break;
                case StepKind.SoulsDraw:
                    for (int i = 0; i < step.Materials.Length; i++)
                        s.Hand.Add(UnknownCard);
                    break;
                case StepKind.PharaohHand:
                    s.Hand.Remove(PharaohsServant);
                    Summon(s, PharaohsServant);
                    if (step.Y != 0 && s.InDeck(step.Y) > 0 && s.FreeSpellZones > 0)
                    {
                        s.TakeFromDeck(step.Y);
                        s.Spells.Add(new SimSpell { Id = step.Y, SetThisTurn = true });
                    }
                    break;
                case StepKind.PharaohWipe:
                    foreach (var o in s.Opp.Where(o => !o.Monster && !o.ImmuneDestroyEffect).ToList())
                        RemoveOpp(s, o);
                    break;
                case StepKind.LemonSearch:
                    if (!s.SearchLocked && s.InDeck(step.Y) > 0)
                    {
                        s.TakeFromDeck(step.Y);
                        s.Hand.Add(step.Y);
                    }
                    break;
                case StepKind.ChocolateDraw:
                    s.Hand.Add(UnknownCard);
                    break;
                case StepKind.Curtain:
                {
                    bool fromHand = step.XFrom == 1;
                    if (fromHand ? !s.Hand.Remove(step.X) : s.InDeck(step.X) == 0)
                        break;
                    if (!fromHand)
                        s.TakeFromDeck(step.X);
                    Summon(s, step.X, locked: true);
                    if (step.Y != 0 && !s.SearchLocked && s.InDeck(step.Y) > 0)
                    {
                        s.TakeFromDeck(step.Y);
                        s.Hand.Add(step.Y);
                    }
                    break;
                }
                case StepKind.Bond:
                {
                    bool ok = step.XFrom switch
                    {
                        1 => s.Hand.Remove(DarkMagicianGirl),
                        2 => s.Grave.Remove(DarkMagicianGirl),
                        _ => s.InDeck(DarkMagicianGirl) > 0
                    };
                    if (!ok) break;
                    if (step.XFrom == 0) s.TakeFromDeck(DarkMagicianGirl);
                    if (step.XFrom == 2) LeaveGrave(s);
                    Summon(s, DarkMagicianGirl);
                    if (step.Y != 0 && s.InDeck(step.Y) > 0 && s.FreeSpellZones > 0)
                    {
                        s.TakeFromDeck(step.Y);
                        s.Spells.Add(new SimSpell { Id = step.Y, SetThisTurn = true });
                    }
                    break;
                }
                case StepKind.CircleActivate:
                    if (!s.SearchLocked)
                    {
                        int total = s.Deck.Values.Sum();
                        int hits = s.InDeck(DarkMagicianId) + DmSpellTraps.Sum(id => s.InDeck(id));
                        s.Bonus += HitChance(total, hits, 3) * 2.0;
                    }
                    break;
                case StepKind.BurningAttack:
                    if (!s.DmgOnField) break;
                    foreach (var o in s.Opp.Where(o => o.Monster && o.FaceUp && !o.ImmuneDestroyEffect).ToList())
                        RemoveOpp(s, o);
                    break;
                case StepKind.Expanded:
                {
                    int count = s.DmDmgCount;
                    var target = s.Mons.FirstOrDefault(m => m.Id == step.X && m.FaceUp);
                    if (count >= 1 && target != null) target.AtkBonus += 1000;
                    if (count >= 2) s.ExpandedShield = true;
                    if (count >= 3) s.ExpandedImmune = true;
                    break;
                }
                case StepKind.Magicalized or StepKind.Polymerization or StepKind.GreaterPolymerization:
                {
                    if (s.Extra.GetValueOrDefault(step.X) == 0) break;
                    bool fromGy = false;
                    foreach (int m in step.Materials)
                    {
                        if (m < 0)
                        {
                            var mon = s.Mons.FirstOrDefault(x => x.Id == -m && x.FaceUp && !x.Stolen);
                            if (mon == null) return;
                            s.Mons.Remove(mon);
                            if (step.Kind == StepKind.Magicalized) s.Banished.Add(mon.Id); else s.ToGrave(mon.Id);
                        }
                        else if (step.Kind == StepKind.Magicalized)
                        {
                            if (!s.Grave.Remove(m)) return;
                            s.Banished.Add(m);
                            fromGy = true;
                        }
                        else
                        {
                            if (!s.Hand.Remove(m)) return;
                            s.ToGrave(m);
                        }
                    }
                    if (fromGy) LeaveGrave(s);
                    s.Extra[step.X]--;
                    Summon(s, step.X);
                    bool distinct = step.Materials.Select(m => NameCode(Math.Abs(m))).Distinct().Count() == 5;
                    if (step.X == QuintetMagician && distinct && !nukeNegated)
                        foreach (var o in s.Opp.Where(o => !o.ImmuneDestroyEffect).ToList())
                            RemoveOpp(s, o);
                    break;
                }
                case StepKind.EbonSummon:
                {
                    bool fromHand = step.XFrom == 1;
                    if (fromHand ? !s.Hand.Remove(DarkMagicianId) : s.InDeck(DarkMagicianId) == 0) break;
                    if (!fromHand) s.TakeFromDeck(DarkMagicianId);
                    Summon(s, DarkMagicianId);
                    break;
                }
                case StepKind.MagiGalSteal:
                {
                    if (step.Y < 0 || step.Y >= s.Opp.Count) break;
                    var o = s.Opp[step.Y];
                    s.Opp.RemoveAt(step.Y);
                    s.Mons.Add(new SimMon { Id = o.Id, Stolen = true, StolenAtk = o.Atk, StolenValue = o.Value });
                    break;
                }
            }
        }

        private static void Summon(Sim s, int id, bool locked = false)
        {
            if (s.FreeZones == 0)
                return;
            s.Mons.Add(new SimMon { Id = id, Locked = locked });
            s.SpecialSummons++;
            if (IsDmNamed(id) && s.SpellFaceUp(DarkMagicalCircle) && !s.Used.Contains("CIRCLE2"))
            {
                int target = BestTargetIndex(s, monstersOnly: false);
                if (target >= 0)
                {
                    s.Used.Add("CIRCLE2");
                    RemoveOpp(s, s.Opp[target], banish: true);
                }
            }
        }

        /// <summary>A card left our GY: a face-up Exosister may Xyz Summon in response (Elis / Martha / Stella ...).</summary>
        private static void LeaveGrave(Sim s)
        {
            var exo = s.Opp.FirstOrDefault(o => o.ExoTrigger);
            if (exo == null)
                return;
            exo.ExoTrigger = false;
            exo.Value += 2; // it becomes an Xyz (Mikailis banishes, Gibrine negates)
            s.ExoProvoked++;
        }

        private static void RemoveOpp(Sim s, OppCard o, bool banish = false)
        {
            s.Opp.Remove(o);
            s.OppRemoved += o.Value;
        }

        /// <summary>Best opponent card for a targeted removal (Circle banish, Magi Magi Gal): untargetable cards excluded.</summary>
        public static int BestTargetIndex(Sim s, bool monstersOnly)
        {
            int best = -1;
            double value = 0.5;
            for (int i = 0; i < s.Opp.Count; i++)
            {
                var o = s.Opp[i];
                if (o.Untargetable || (monstersOnly && !o.Monster))
                    continue;
                if (o.Value > value)
                {
                    value = o.Value;
                    best = i;
                }
            }
            return best;
        }

        private static double HitChance(int deck, int hits, int look)
        {
            if (deck <= 0 || hits <= 0)
                return 0;
            double none = 1;
            for (int i = 0; i < Math.Min(look, deck); i++)
                none *= Math.Max(0, (double)(deck - hits - i) / (deck - i));
            return 1 - none;
        }

        // ------------------------------------------------------------------ evaluation

        public static double Evaluate(Sim s, PlanContext ctx)
        {
            // The duel ends in this Battle Phase: the board does not matter any more, only keeping cards back in case.
            if (IsLethal(s, ctx))
                return 100 + 0.1 * s.Hand.Count + s.Spells.Count(x => !x.FaceUp) * 0.1 - s.ExoProvoked * ctx.ExoPenalty * 2; // a quick Xyz in response can break the lethal
            double v = 0;
            foreach (var m in s.Mons)
                v += m.Stolen ? -m.StolenValue : MonValue(m, s); // a stolen monster goes back at the End Phase
            foreach (var sp in s.Spells)
                v += SpellValue(sp, s);
            foreach (int id in s.Hand)
                v += id == UnknownCard ? 1.6 : HandValue(id, s);
            if (s.GyToBanish && s.Hand.Count(id => id == Magikuriboh) > 1) v -= 1.0;
            v += GraveValue(s);
            v += DefensiveOptions(s, ctx.GoingFirstTurn);
            v -= s.Opp.Sum(o => o.Value);
            v -= s.ExoProvoked * ctx.ExoPenalty;
            v += s.Bonus;
            v += s.TalismanUses * 0.5;
            if (ctx.CanAttack)
                v += BattleValue(s);
            v -= DangerPenalty(s, ctx);
            return v;
        }

        // Count each defensive resource once. A possible trigger improves the position,
        // but never replaces a guaranteed blocker in the lethal calculation.
        private static double DefensiveOptions(Sim s, bool first)
        {
            if (s.FreeZones == 0) return 0;
            double value = 0;
            if (!s.GyToBanish && s.Hand.Contains(Magikuriboh) &&
                (s.InDeck(DarkMagicianId) > 0 || s.InDeck(DarkMagicianGirl) > 0 ||
                 s.Grave.Any(id => IsDmNamed(id) || id == DarkMagicianGirl)))
            {
                // After a survivable hit the hand effect puts a body on the field,
                // enables Bond and can trigger Circle. A second copy cannot do this twice.
                value += 1.4;
                if (s.SpellFaceUp(DarkMagicalCircle) || s.Hand.Contains(BondTeacherStudent)) value += 0.6;
            }

            bool live(int id) => s.Mons.Any(m => m.Id == id && m.FaceUp && !m.Stolen && !m.Disabled);
            if (live(ChocolateMagicianGirl) && s.Grave.Any(id => id != ChocolateMagicianGirl && Spellcasters.Contains(id)))
                value += 0.9; // discarding a spare Spellcaster enables the redirect even after the draw effect
            if (first && s.SpellFaceUp(DarkMagicalCircle))
            {
                bool ready(int id) => s.Spells.Any(x => !x.FaceUp && x.Id == id) || s.FreeSpellZones > 0 && s.Hand.Contains(id);
                if (ready(DarkMagicalCurtain) && (s.InDeck(DarkMagicianId) > 0 || s.Hand.Contains(DarkMagicianId)) ||
                    ready(MagicianNavigation) && s.Hand.Contains(DarkMagicianId) && s.FreeZones >= 2)
                    value += 2.0;
            }
            if (!first && !s.Opp.Any(o => o.Monster && o.FaceUp && o.Atk > 0)) return value;

            // Lemon and Apple only redirect when face-up at attack declaration.
            // Value a credible target, without claiming the opponent must attack.
            bool lemon = live(LemonMagicianGirl), apple = live(AppleMagicianGirl);
            if (lemon || apple)
            {
                int best = s.Hand.Where(id => Spellcasters.Contains(id) && (lemon || Level(id) <= 5))
                    .Select(BaseAttack).DefaultIfEmpty().Max();
                if (best >= 1500) value += 1.65;
                else if (best == 0 && s.Opp.Any(o => o.FaceUp && o.Monster && o.Atk > 1200))
                    value -= 0.45; // no redirect: do not expose a weak body just for its board score
            }
            return value;
        }

        private const int ExosistersMagnifica = 59242457;

        /// <summary>
        /// Their next Battle Phase against the board we leave (seen live: the bot kept Chocolate in hand at 3300 LP with an
        /// empty field in front of a Magnifica that attacks twice). Their monsters that survive our own attacks swing;
        /// the shared simulator tests attack order against surviving bodies. Reserve Kuriboh - Multiply! only with space.
        /// </summary>
        public static double DangerPenalty(Sim s, PlanContext ctx)
        {
            if (s.Opp.Count == 0) return 0;
            var beaten = ctx.CanAttack ? BeatenInBattle(s) : new HashSet<OppCard>();
            var threats = s.Opp.Where(o => o.Monster && !beaten.Contains(o))
                .Select(o => new Planning.DefensiveSimulator.Threat(o.FaceUp ? o.Atk : 1500, o.Id, o.Disabled, o.HasMaterial));
            var board = s.Mons.Where(m => !m.Stolen).Select(m => new Planning.DefensiveSimulator.Block(
                m.FaceUp && m.AttackPos ? m.Attack(s) : m.Defense ?? (m.Id switch
                {
                    ChocolateMagicianGirl => 1000, LemonMagicianGirl => 600, AppleMagicianGirl => 800,
                    DarkMagicianGirl => 1700, DarkMagicianId => 2100, _ => 0
                }), m.FaceUp && m.AttackPos));
            int incoming = Planning.DefensiveSimulator.Incoming(threats, board, s.Hand.Contains(KuribohMultiply) && s.FreeZones > 0);
            if (incoming >= s.MyLp)
                return 25;
            return incoming / 1000.0 * 0.6;
        }

        /// <summary>Opponent monsters our attackers destroy in the Battle Phase that follows (same greedy as <see cref="BattleValue"/>).</summary>
        private static HashSet<OppCard> BeatenInBattle(Sim s)
        {
            var beaten = new HashSet<OppCard>();
            var free = s.Mons.Where(m => m.FaceUp && m.AttackPos && !m.Attacked && m.Attack(s) > 0).Select(m => m.Attack(s)).OrderBy(a => a).ToList();
            foreach (var b in s.Opp.Where(o => o.Monster).OrderByDescending(o => o.Value))
            {
                int power = !b.FaceUp ? 1500 : b.AttackPos ? b.Atk : b.Def;
                int hit = free.FindIndex(a => a > power);
                if (hit < 0 || b.BattleImmune) continue;
                free.RemoveAt(hit);
                beaten.Add(b);
            }
            return beaten;
        }

        public static double MonValue(SimMon m, Sim s)
        {
            int others = s.Mons.Count(x => x != m && x.FaceUp && !x.Stolen && Spellcasters.Contains(x.Id));
            if (!m.FaceUp)
                return 1.0; // a face-down blocker: its value is the damage it prevents (DangerPenalty)
            return m.Id switch
            {
                QuintetMagician => 12,
                TheDarkMagicians => 8.5,
                EbonIllusionMagician => 4.5 + 0.8 * Math.Min(2, m.Mats),
                MagiMagiGal => 4 + 1.0 * Math.Min(2, m.Mats),
                DarkMagicianId => 4,
                PharaohsServant => 4.3,
                DarkMagicianGirl => 3.6 + 0.3 * Math.Min(3, s.Grave.Count(IsDmNamed) + s.OppGraveDarkMagicians),
                KiwiMagicianGirl => 3.5 + 0.7 * Math.Min(3, others),
                MagiciansSouls => 1.8,
                BerryMagicianGirl => 2.0,
                AppleMagicianGirl => 1.8,
                ChocolateMagicianGirl => 1.8,
                LemonMagicianGirl => 1.5,
                KuribohMultiply => 1.3,
                Magikuriboh => 0.8,
                _ => 1.5
            };
        }

        public static double SpellValue(SimSpell sp, Sim s)
        {
            if (sp.FaceUp)
                return sp.Id == DarkMagicalCircle ? 2.8 : 0.5;
            return sp.Id switch
            {
                DarkMagicTalisman => 3.0,
                MagicianNavigation => s.Hand.Contains(DarkMagicianId) ? 3.2 : 1.0,
                DarkMagicExpanded => 2.6,
                DarkMagicalCurtain => 2.6,
                BondTeacherStudent => 1.2,
                DarkBurningAttack => s.DmgOnField ? 1.6 : 0.8,
                MagicalizedFusion => 1.8,
                Polymerization => 0.6,
                GreaterPolymerization => 0.5,
                DarkMagicalCircle => 1.8,
                _ => 0.5
            };
        }

        public static double HandValue(int id, Sim s) => id switch
        {
            MagiciansSouls => 2.3,
            DarkMagicianId => 1.4,
            DarkMagicianGirl => 1.4,
            PharaohsServant => 2.2,
            Magikuriboh => 1.6,
            KuribohMultiply => 2.6,
            KiwiMagicianGirl => 2.8,
            LemonMagicianGirl => 1.6,
            ChocolateMagicianGirl => 1.6,
            AppleMagicianGirl => 1.3,
            BerryMagicianGirl => 1.9,
            DarkBurningAttack => 1.0,
            DarkMagicalCurtain => 2.4,
            BondTeacherStudent => 1.6,
            DarkMagicExpanded => 2.4,
            DarkMagicalCircle => 2.0,
            MagicalizedFusion => 2.0,
            Polymerization => 1.0,
            GreaterPolymerization => 0.8,
            DarkMagicTalisman => 2.6,
            MagicianNavigation => s.Hand.Contains(DarkMagicianId) ? 2.4 : 1.2,
            UnknownCard => 1.6,
            _ => 1.0
        };

        /// <summary>Keep value of a Spellcaster we could discard (Chocolate): DM / DMG in the GY power DMG and Magicalized Fusion.</summary>
        public static double DiscardKeep(int id, Sim s) => HandValue(id, s) - (IsDmNamed(id) ? 0.9 : id == DarkMagicianGirl ? 0.6 : 0);

        public static double GraveValue(Sim s)
        {
            double v = 0;
            v += 0.5 * Math.Min(3, s.Grave.Count(IsDmNamed));
            v += 0.35 * Math.Min(2, s.Grave.Count(id => id == DarkMagicianGirl));
            if (s.Grave.Contains(Magikuriboh)) v += 0.5;
            if (s.Grave.Contains(DarkMagicTalisman)) v += 0.4;
            if (s.Grave.Contains(MagicianNavigation)) v += 0.4;
            bool magicalizedLeft = s.Hand.Contains(MagicalizedFusion) || s.InDeck(MagicalizedFusion) > 0 || s.Spells.Any(x => x.Id == MagicalizedFusion);
            if (magicalizedLeft && !s.Used.Contains("MAGIF"))
            {
                int names = s.Grave.Where(id => Spellcasters.Contains(id)).Select(NameCode).Distinct().Count();
                v += 0.15 * Math.Min(5, names);
            }
            return v;
        }

        /// <summary>The Battle Phase that follows wins the duel with the current board.</summary>
        public static bool IsLethal(Sim s, PlanContext ctx) => ctx.CanAttack && BattleValue(s) >= 60;

        /// <summary>Damage and battle removal this turn (Main Phase 1 lines that go into the Battle Phase).</summary>
        public static double BattleValue(Sim s)
        {
            var attackers = s.Mons.Where(m => m.FaceUp && m.AttackPos && !m.Attacked && m.Attack(s) > 0).Select(m => (Mon: m, Atk: m.Attack(s))).OrderBy(x => x.Atk).ToList();
            if (attackers.Count == 0)
                return 0;
            var blockers = s.Opp.Where(o => o.Monster).OrderByDescending(o => o.Value).ToList();
            double gain = 0;
            // Ebon Illusion: a Dark Magician attack banishes 1 opponent card first.
            if (s.Mons.Any(m => m.Id == EbonIllusionMagician && m.FaceUp) && s.Mons.Any(m => m.Id == DarkMagicianId && m.FaceUp && m.AttackPos) && !s.Used.Contains("EBON2"))
            {
                var best = s.Opp.Where(o => !o.Untargetable).OrderByDescending(o => o.Value).FirstOrDefault();
                if (best != null)
                {
                    gain += best.Value;
                    blockers.Remove(best);
                }
            }
            int damage = 0;
            bool reflects = blockers.Any(b => b.ReflectsDamage); // Saint Azamina: no battle damage to them
            var free = attackers.ToList();
            foreach (var b in blockers.ToList())
            {
                int power = !b.FaceUp ? 1500 : b.AttackPos ? b.Atk : b.Def;
                var hit = free.FirstOrDefault(a => a.Atk > power);
                if (hit.Mon == null || b.BattleImmune)
                    continue;
                free.Remove(hit);
                blockers.Remove(b);
                gain += b.Value * 0.8;
                if (b.AttackPos && b.FaceUp && !reflects)
                    damage += hit.Atk - power;
            }
            if (blockers.Count == 0)
                damage += free.Sum(a => a.Atk);
            if (damage >= s.OppLp)
                return gain + (s.OppHand == 0 ? 80 : 60);
            return gain + Math.Min(4.0, damage / 1000.0 * 1.0);
        }
    }
}
