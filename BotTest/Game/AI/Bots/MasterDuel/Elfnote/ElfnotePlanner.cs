using System.Text;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using static BotTest.Game.AI.Bots.MasterDuel.Elfnote.ElfnoteCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Elfnote
{
    /// <summary>
    /// What one planned step does. Main Phase actions map to an idle command; trigger steps (T*) map to our
    /// activation of that trigger when Omega offers it on the chain.
    /// </summary>
    internal enum StepKind
    {
        SummonProc,        // Lucina / Fortuna from hand to the center zone
        NormalSummon,      // Elfnote Power Patron / Medius / Theorealized Medius (Acropolis: extra Medius)
        LucinaSearch,      // Lucina: add an Elfnote monster
        FortunaPlace,      // Fortuna: place Rhapsodia face-up
        ReginaHand,        // Regina in hand: send another Elfnote card, Special Summon itself
        Synchro,           // Synchro Summon from the Extra Deck (Strelitzia, Pluto, Archethys, PEP, Diabell, Arcanite)
        PatronSynchro,     // Elfnote Power Patron: center +3, Synchro Summon June Pride with it
        StrelitziaRevive,  // Strelitzia: Special Summon a Lv6- Elfnote from hand / GY (only Synchro from the ED afterwards)
        JunePride,         // June Pride: return to the ED, Special Summon an Elfnote each from hand, Deck and GY
        Rhapsodia,         // Rhapsodia: send a monster, revive an Elfnote of another Attribute (negate with a Synchro)
        Link,              // Purification / Mediclius / S:P Little Knight / Dharc
        Xyz,               // Evolzar Lars (2 Lv6) / Number 90 (2 Lv8)
        TheoSummon,        // Theorealized Medius from hand (PP card on field), then add Past Lull
        MediusGrave,       // Medius in GY: shuffle a monster into the Deck, Special Summon itself
        PastLull,          // Special Summon Medius the Pure from hand / Deck
        Terminus,          // send a Power Patron monster from the Deck, add a DARK Fairy
        Acropolis,         // activate the Field Spell (extra Medius Normal Summon, Artmage card)
        CitrinitasActivate,
        CitrinitasSearch,  // add a Medius / Ars Magna monster
        ArsBanish,         // Ars Magna banish from hand (Finite / Corruption search, Division revive)
        Pluto,             // banish a monster from our GY (cost), flip a monster face-down
        JunoldoScale,      // Junoldo into the Pendulum Zone (draw on the next Elfnote / PP Special Summon)
        Typhoon,
        // ---- triggers ----
        TMedius,           // Medius summoned: add / Special Summon a Power Patron monster
        TReginaCenter,     // Regina summoned to the center: Special Summon an Elfnote from the Deck
        TPatronMaterial,   // Elfnote Power Patron used as Synchro Material: search an Elfnote card
        TReginaMaterial,   // Regina used as Synchro Material: add itself
        TPurification,     // Purification Link Summoned: search a Theorealize card
        TTheoBanish,       // a monster was banished face-up: add an Ars Magna card / Diactorus
        TArsReturn,        // banished Ars Magna returns on an Extra Deck summon
        TLittleKnight,     // Little Knight Link Summoned with a F/S/X/L: banish 1 card
        TArchethys,        // Archethys Synchro Summoned: draw
        TJunoldo           // Junoldo scale: draw 2 discard 1, then add an Elfnote / PP card from the GY
    }

    internal static class StepKinds
    {
        public static bool IsTrigger(StepKind kind) => kind >= StepKind.TMedius;
    }

    internal sealed class PlanStep
    {
        public StepKind Kind;
        public int Card;
        /// <summary>Card searched / summoned / placed by the step (0 = none).</summary>
        public int Choice;
        /// <summary>Extra cards summoned (June Pride: hand, Deck, GY).</summary>
        public List<int> Summons = new();
        /// <summary>Cost / shuffled / sent card.</summary>
        public int Cost;
        public List<int> Materials = new();
        /// <summary>TMedius: Special Summon instead of add. TTheoBanish: Diactorus. Rhapsodia: negate.</summary>
        public bool Option;
        public StepTags Tags;

        public PlanStep Clone() => new()
        {
            Kind = Kind, Card = Card, Choice = Choice, Cost = Cost, Option = Option, Tags = Tags,
            Summons = new List<int>(Summons), Materials = new List<int>(Materials)
        };

        public string Describe()
        {
            var sb = new StringBuilder(Kind.ToString());
            if (Card != 0) sb.Append(' ').Append(Short(Card));
            if (Materials.Count > 0) sb.Append(" mats ").Append(string.Join("+", Materials.Select(Short)));
            if (Cost != 0) sb.Append(Kind == StepKind.MediusGrave ? " shuffle " : " cost ").Append(Short(Cost));
            if (Choice != 0)
                sb.Append(Kind switch
                {
                    StepKind.TMedius => Option ? " SS " : " add ",
                    StepKind.TTheoBanish => Option ? " SS " : " add ",
                    StepKind.PatronSynchro => " Synchro ",
                    StepKind.ReginaHand or StepKind.TReginaCenter or StepKind.StrelitziaRevive or StepKind.Rhapsodia or StepKind.PastLull or StepKind.TArsReturn => " SS ",
                    StepKind.FortunaPlace => " place ",
                    StepKind.TLittleKnight or StepKind.Pluto => " target ",
                    StepKind.ArsBanish when Card == ArsDivision => " SS ",
                    _ => " add "
                }).Append(Short(Choice));
            if (Summons.Any(x => x != 0)) sb.Append(" SS ").Append(string.Join("/", Summons.Where(x => x != 0).Select(Short)));
            if (Kind == StepKind.Rhapsodia && Option) sb.Append(" +negate");
            return sb.ToString();
        }

        public static string Short(int id) => id == -1 ? "opp card" : TryGetName(id, out var name) ? name.Replace("Elfnote ", "").Replace("Ars Magna ", "Ars ") : $"#{id}";
    }

    internal sealed class SimMon
    {
        public int Id;
        public int Markers;
        public int Seq = -1;          // 0-4 Main Monster Zones (2 = center), 5/6 Extra Monster Zones
        public bool Negated;
        public bool FaceDown;         // flipped by Pluto
        public bool BanishOnLeave;    // Medius revived by its own GY effect
        public bool Summoned;         // Special Summoned this turn (Strelitzia / Lucina proc etc.)

        public SimMon Clone() => new() { Id = Id, Markers = Markers, Seq = Seq, Negated = Negated, FaceDown = FaceDown, BanishOnLeave = BanishOnLeave, Summoned = Summoned };
        public bool Active => !Negated && !FaceDown;
    }

    internal sealed class OppTarget
    {
        public double Value;
        public bool Monster;
        public bool FaceUp = true;
        public bool Effect = true;
        public int Atk;
        public int Seq = -1, Markers;
        public OppTarget Clone() => (OppTarget)MemberwiseClone();
    }

    internal readonly record struct Trig(StepKind Kind, int Card, int Data = 0);

    internal sealed class PlanContext
    {
        public Matchup Matchup;
        public bool GoingFirst = true;
        public bool CanAttackAfter;
        public int OppLp = 8000;
        public bool SearchLocked;
        public int NodeBudget = 40000;
        public long Deadline;
        public bool Expired => Deadline != 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= Deadline;
        public PlanContext With(int nodeBudget, bool searchLocked) => new()
        {
            Matchup = Matchup, GoingFirst = GoingFirst, CanAttackAfter = CanAttackAfter, OppLp = OppLp,
            SearchLocked = SearchLocked || searchLocked, Deadline = Deadline, NodeBudget = nodeBudget
        };
    }

    internal sealed class Sim
    {
        public List<int> Hand = new();
        public Dictionary<int, int> Deck = new();
        public Dictionary<int, int> Extra = new();
        public List<int> Grave = new();
        public List<int> Banished = new();
        public List<SimMon> Mons = new();
        public bool Rhap;               // Rhapsodia face-up on the field
        public int CitrinitasUp;        // face-up Citrinitas
        public bool AcropolisUp;
        public bool JunoldoScale;
        public List<int> Sets = new();
        public HashSet<string> Used = new();
        public bool NsUsed;
        public bool AcroNsUsed;
        public bool SynchroOnlyLock;    // Strelitzia's effect was used
        public bool SearchLocked;
        public int Draws;
        public double Bonus;
        public int Summons;
        public List<OppTarget> Opp = new();
        public List<Trig> Pending = new();
        public List<PlanStep> Steps = new();

        public int FreeSt => Math.Max(0, 5 - (Rhap ? 1 : 0) - CitrinitasUp - (JunoldoScale ? 1 : 0) - Sets.Count);
        public int FreeMmz => 5 - Mons.Count(m => m.Seq < 5);
        public bool CenterFree => !Mons.Any(m => m.Seq == 2);
        public SimMon? Center => Mons.FirstOrDefault(m => m.Seq == 2);
        public int Dk(int id) => Deck.GetValueOrDefault(id);
        public int Ex(int id) => Extra.GetValueOrDefault(id);
        public bool InHand(int id) => Hand.Contains(id);
        public bool OnField(int id) => Mons.Any(m => m.Id == id && !m.FaceDown);
        public bool ActiveOnField(int id) => Mons.Any(m => m.Id == id && m.Active);
        public bool PatronLock => Mons.Any(m => m.Id == ElfnotePatron && m.Active);
        public bool ExtraNonSynchroAllowed => !PatronLock && !SynchroOnlyLock;
        public bool PatronCardOnField => Mons.Any(m => !m.FaceDown && IsPatronMonster(m.Id)) || JunoldoScale;
        public bool PatronLinkOnField => Mons.Any(m => !m.FaceDown && m.Id is PurificationPowerPatron or Mediclius);
        public bool ElfnoteCardOnField => Mons.Any(m => !m.FaceDown && IsElfnoteMonster(m.Id)) || Rhap || CitrinitasUp > 0 || JunoldoScale || AcropolisUp;
        public bool PatronMonsterInGrave => Grave.Any(IsPatronMonster);
        public int TakeDeck(int id) { Deck[id] = Dk(id) - 1; return id; }
        public void TakeExtra(int id) => Extra[id] = Ex(id) - 1;

        public int EnemyExtraMask, EnemyLinkedMask;
        public Sim Clone() => new()
        {
            EnemyExtraMask = EnemyExtraMask, EnemyLinkedMask = EnemyLinkedMask,
            Hand = new List<int>(Hand), Deck = new Dictionary<int, int>(Deck), Extra = new Dictionary<int, int>(Extra),
            Grave = new List<int>(Grave), Banished = new List<int>(Banished), Mons = Mons.Select(m => m.Clone()).ToList(),
            Rhap = Rhap, CitrinitasUp = CitrinitasUp, AcropolisUp = AcropolisUp, JunoldoScale = JunoldoScale, Sets = new List<int>(Sets),
            Used = new HashSet<string>(Used), NsUsed = NsUsed, AcroNsUsed = AcroNsUsed, SynchroOnlyLock = SynchroOnlyLock,
            SearchLocked = SearchLocked, Draws = Draws, Bonus = Bonus, Summons = Summons, Opp = Opp.Select(o => o.Clone()).ToList(),
            Pending = new List<Trig>(Pending), Steps = Steps.Select(s => s.Clone()).ToList()
        };

        private static readonly int[] CenterOut = { 2, 1, 3, 0, 4 };

        /// <summary>
        /// Where Omega puts a monster: the bot's zone choice is ignored and it fills Main Monster Zones center-out.
        /// Recompute arrows after removing materials. Negating effects does not erase arrows.
        /// </summary>
        internal int LinkZone()
        {
            int extra = FreeExtra();
            if (extra >= 0) return extra;
            int mask = EnemyLinkedMask;
            foreach (var m in Mons.Where(m => !m.FaceDown && m.Seq >= 0))
            {
                int arrows = m.Markers != 0 ? m.Markers : m.Id switch
                {
                    PurificationPowerPatron => 130, Mediclius => 7, DharcGloomy => 5, SpLittleKnight => 40, _ => 0
                };
                if (m.Seq >= 5) mask |= (arrows & 7) << (m.Seq == 5 ? 0 : 2);
                else
                {
                    if ((arrows & 8) != 0 && m.Seq > 0) mask |= 1 << (m.Seq - 1);
                    if ((arrows & 32) != 0 && m.Seq < 4) mask |= 1 << (m.Seq + 1);
                }
            }
            return CenterOut.FirstOrDefault(z => (mask & (1 << z)) != 0 && Mons.All(m => m.Seq != z), -1);
        }

        private int FreeExtra() => Mons.Any(m => m.Seq >= 5) ? -1 :
            (EnemyExtraMask & 32) == 0 ? 5 : (EnemyExtraMask & 64) == 0 ? 6 : -1;

        public void EnemyZone(int seq, int arrows)
        {
            if (seq is not (5 or 6)) return;
            int ours = 11 - seq, center = ours == 5 ? 1 : 3;
            EnemyExtraMask |= 1 << ours;
            if ((arrows & 64) != 0) EnemyLinkedMask |= 1 << (center + 1);
            if ((arrows & 128) != 0) EnemyLinkedMask |= 1 << center;
            if ((arrows & 256) != 0) EnemyLinkedMask |= 1 << (center - 1);
        }

        public SimMon? Place(int id, bool center = false)
        {
            int seq;
            if (center)
                seq = CenterFree ? 2 : -1;
            else if (IsLink(id))
                seq = LinkZone();
            else
                seq = CenterOut.FirstOrDefault(z => Mons.All(m => m.Seq != z), -1);
            if (seq < 0 && IsExtraMonster(id) && !IsLink(id) && !Mons.Any(m => m.Seq >= 5))
                seq = FreeExtra();
            if (seq < 0)
                return null;
            var mon = new SimMon { Id = id, Seq = seq, Summoned = true };
            Mons.Add(mon);
            Summons++;
            return mon;
        }

        /// <summary>A monster leaves the field (material, cost): Extra Deck monsters go to the GY too (Synchro / Link), Medius revived is banished.</summary>
        public void LeaveField(SimMon mon, bool toDeck = false)
        {
            Mons.Remove(mon);
            if (toDeck)
            {
                if (IsExtraMonster(mon.Id)) Extra[mon.Id] = Ex(mon.Id) + 1;
                else Deck[mon.Id] = Dk(mon.Id) + 1;
                return;
            }
            if (mon.BanishOnLeave)
            {
                Banished.Add(mon.Id);
                OnBanishedFaceUpMonster();
                return;
            }
            Grave.Add(mon.Id);
        }

        /// <summary>Theorealized Medius on the field sees every face-up monster banishment.</summary>
        public void OnBanishedFaceUpMonster()
        {
            if (Mons.Any(m => m.Id == TheorealizedMedius && m.Active) && !Used.Contains("THEO1") && !Pending.Any(p => p.Kind == StepKind.TTheoBanish))
                Pending.Add(new Trig(StepKind.TTheoBanish, TheorealizedMedius));
        }

        public string Signature()
        {
            var sb = new StringBuilder();
            void L(IEnumerable<int> ids) { foreach (int id in ids.OrderBy(x => x)) sb.Append(id).Append(','); sb.Append('|'); }
            L(Hand); L(Grave); L(Banished); L(Sets);
            sb.Append(EnemyExtraMask).Append(':').Append(EnemyLinkedMask).Append('|');
            foreach (var m in Mons.OrderBy(m => m.Seq)) sb.Append(m.Id).Append(':').Append(m.Seq).Append(m.Negated ? 'n' : m.FaceDown ? 'd' : 'a').Append(m.BanishOnLeave ? 'b' : ' ').Append(',');
            sb.Append('|').Append(Rhap).Append(CitrinitasUp).Append(AcropolisUp).Append(JunoldoScale).Append(NsUsed).Append(AcroNsUsed).Append(SynchroOnlyLock).Append('|');
            foreach (string u in Used.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(u).Append(',');
            sb.Append('|');
            foreach (var p in Pending) sb.Append((int)p.Kind).Append(':').Append(p.Card).Append(':').Append(p.Data).Append(',');
            sb.Append('|').Append(Draws).Append('|').Append(Math.Round(Bonus, 1)).Append('|').Append(Opp.Count(o => o.Value > 0));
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
        public List<Sim> Path = new();
    }

    /// <summary>
    /// Abstract model of the Ars Magna Elfnote list used to plan whole turns. It knows the texts that matter for
    /// sequencing: the center zone (Lucina / Fortuna procedures, Regina's trigger, June Pride), the Synchro levels
    /// with the Level 1 Tuner, the two Extra Deck locks (Elfnote Power Patron face-up, Strelitzia's effect), the
    /// Power Patron / Elfnote enablers of Theorealized Medius and Past Lull, the face-up banishes that trigger
    /// Theorealized Medius, and the Ars Magna returns. It searches the reachable boards depth-first; every node is
    /// a candidate stopping point, so "keep going or stop and keep the cards" is answered by the same search.
    /// Triggers are their own steps, so a hand trap can stop exactly the trigger it hits.
    /// </summary>
    internal static class ElfnotePlanner
    {
        private const int MaxDepth = 30;

        public static PlanResult Plan(Sim root, PlanContext ctx, Func<PlanStep, bool>? firstStepFilter = null)
        {
            if (ctx.SearchLocked) root.SearchLocked = true;
            var result = new PlanResult { StopScore = Evaluate(root, ctx), Final = root };
            result.BestScore = result.StopScore;
            var seen = new HashSet<string>();
            int nodes = 0;
            int baseSteps = root.Steps.Count;
            var path = new List<Sim>();

            int cap = ctx.NodeBudget;

            void Dfs(Sim node, int depth)
            {
                if (nodes++ >= cap || ctx.Expired)
                    return;
                if (!seen.Add(node.Signature()))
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
                if (depth == 0)
                {
                    // Every first play gets a fair share of the budget (left-over budget flows to the next ones), so the
                    // expansion order does not decide the line: a deep first subtree cannot starve the others.
                    var children = Expand(node, ctx)
                        .Where(next => firstStepFilter == null || next.Steps.Count <= baseSteps || firstStepFilter(next.Steps[baseSteps]))
                        .ToList();
                    for (int i = 0; i < children.Count; i++)
                    {
                        cap = nodes + Math.Max(1, (ctx.NodeBudget - nodes) / (children.Count - i));
                        Dfs(children[i], depth + 1);
                    }
                }
                else if (depth < MaxDepth)
                {
                    foreach (var next in Expand(node, ctx))
                    {
                        if (nodes >= cap || ctx.Expired) break;
                        Dfs(next, depth + 1);
                    }
                }
                path.RemoveAt(path.Count - 1);
            }

            Dfs(root, 0);
            result.Nodes = nodes;
            return result;
        }

        public static PlannedLine<Sim, PlanStep>? LineOf(PlanResult result)
        {
            if (result.Path.Count < 2)
                return null;
            int baseSteps = result.Path[0].Steps.Count;
            var steps = result.Path[^1].Steps.Skip(baseSteps).ToList();
            if (steps.Count != result.Path.Count - 1)
                return null;
            for (int i = 0; i < steps.Count; i++)
                steps[i].Tags = TagsOf(steps[i], result.Path[i], result.Path[i + 1]);
            return new PlannedLine<Sim, PlanStep>(steps, result.Path, result.BestScore);
        }

        /// <summary>The best line of each distinct first play, best first (only the first play is executed).</summary>
        public static List<PlannedLine<Sim, PlanStep>> Candidates(Sim root, PlanContext ctx, PlanResult main, int count, int budgetPerPlay,
            Func<PlanStep, bool>? firstStepFilter = null)
        {
            var lines = new List<PlannedLine<Sim, PlanStep>>();
            var mainLine = LineOf(main);
            if (mainLine != null)
                lines.Add(mainLine);
            var firsts = Expand(root, ctx).Where(n => n.Steps.Count > root.Steps.Count).Select(n => n.Steps[root.Steps.Count])
                .Where(step => firstStepFilter == null || firstStepFilter(step))
                .Select(step => step.Describe()).Distinct()
                .Where(key => mainLine == null || key != mainLine.Steps[0].Describe())
                .ToList();
            var small = ctx.With(budgetPerPlay, searchLocked: false);
            foreach (string key in firsts)
            {
                if (ctx.Expired) break;
                var r = Plan(root.Clone(), small, step => step.Describe() == key && (firstStepFilter == null || firstStepFilter(step)));
                var line = LineOf(r);
                if (line != null)
                    lines.Add(line);
            }
            return lines.OrderByDescending(l => l.Value).Take(count).ToList();
        }

        #region Step tags (robust planning)

        public static StepTags TagsOf(PlanStep step, Sim before, Sim after)
        {
            var tags = StepTags.None;
            var fromDeck = before.Deck.Where(p => after.Dk(p.Key) < p.Value).Select(p => p.Key).ToList();
            if (fromDeck.Any(id => after.Hand.Count(x => x == id) > before.Hand.Count(x => x == id)))
                tags |= StepTags.DeckSearch;
            if (fromDeck.Any(id => after.Grave.Count(x => x == id) > before.Grave.Count(x => x == id)))
                tags |= StepTags.DeckSend;
            if (fromDeck.Any(id => after.Mons.Count(m => m.Id == id) > before.Mons.Count(m => m.Id == id)))
                tags |= StepTags.DeckSummon;
            if (before.Extra.Any(p => after.Ex(p.Key) < p.Value) && after.Summons > before.Summons)
                tags |= StepTags.ExtraSummon;
            if (after.Draws > before.Draws)
                tags |= StepTags.Draw;
            if (step.Kind == StepKind.NormalSummon)
                tags |= StepTags.NormalSummon;
            else if (after.Summons > before.Summons)
                tags |= StepTags.SpecialSummon;

            tags |= step.Kind switch
            {
                StepKind.LucinaSearch or StepKind.FortunaPlace or StepKind.PatronSynchro or StepKind.StrelitziaRevive or StepKind.JunePride or StepKind.Pluto
                    or StepKind.TMedius or StepKind.TReginaCenter or StepKind.TPurification or StepKind.TTheoBanish or StepKind.TLittleKnight or StepKind.TArchethys
                    => StepTags.MonsterEffectOnField | StepTags.FieldEffect,
                StepKind.Rhapsodia or StepKind.CitrinitasSearch or StepKind.TJunoldo => StepTags.FieldEffect,
                StepKind.PastLull or StepKind.Terminus or StepKind.Typhoon or StepKind.Acropolis or StepKind.CitrinitasActivate => StepTags.SpellTrapActivation,
                StepKind.MediusGrave or StepKind.TPatronMaterial or StepKind.TReginaMaterial => StepTags.GyEffect,
                _ => StepTags.None
            };
            if (step.Kind is not (StepKind.SummonProc or StepKind.NormalSummon or StepKind.Synchro or StepKind.Link or StepKind.Xyz or StepKind.Acropolis
                or StepKind.CitrinitasActivate or StepKind.JunoldoScale or StepKind.TArsReturn))
                tags |= StepTags.Engine;
            return tags;
        }

        /// <summary>The state where <paramref name="step"/> was activated but stopped: once-per-turn spent, costs paid, no effect.</summary>
        public static Sim Interrupt(Sim before, Sim after, PlanStep step)
        {
            var n = before.Clone();
            foreach (string key in after.Used.Except(before.Used))
                n.Used.Add(key);
            if (StepKinds.IsTrigger(step.Kind))
            {
                int i = n.Pending.FindIndex(p => p.Kind == step.Kind && p.Card == step.Card);
                if (i >= 0) n.Pending.RemoveAt(i);
            }
            switch (step.Kind)
            {
                case StepKind.PastLull or StepKind.Terminus or StepKind.CitrinitasActivate or StepKind.Typhoon:
                    if (n.Hand.Remove(step.Card)) n.Grave.Add(step.Card);
                    break;
                case StepKind.ArsBanish:
                    if (n.Hand.Remove(step.Card)) { n.Banished.Add(step.Card); n.OnBanishedFaceUpMonster(); }
                    break;
                case StepKind.ReginaHand or StepKind.Rhapsodia:
                    if (step.Cost != 0)
                    {
                        var mon = n.Mons.FirstOrDefault(m => m.Id == step.Cost);
                        if (n.Hand.Remove(step.Cost)) n.Grave.Add(step.Cost);
                        else if (mon != null) n.LeaveField(mon);
                    }
                    break;
                case StepKind.Pluto:
                    if (step.Cost != 0 && n.Grave.Remove(step.Cost)) { n.Banished.Add(step.Cost); n.OnBanishedFaceUpMonster(); }
                    break;
                case StepKind.JunePride:
                {
                    // Negated in the center: June Pride stays (it returns only on resolution).
                    break;
                }
            }
            n.Steps.Add(step.Clone());
            return n;
        }

        #endregion

        #region Successors

        private static IEnumerable<Sim> Expand(Sim s, PlanContext ctx)
        {
            if (s.Pending.Count > 0)
            {
                foreach (var x in ExpandPending(s, ctx, 0)) yield return x;
                yield break;
            }
            foreach (var x in SummonProc(s)) yield return x;
            foreach (var x in LucinaSearch(s)) yield return x;
            foreach (var x in FortunaPlace(s)) yield return x;
            foreach (var x in NormalSummon(s)) yield return x;
            foreach (var x in TheoSummon(s)) yield return x;
            foreach (var x in PastLullAct(s)) yield return x;
            foreach (var x in TerminusAct(s)) yield return x;
            foreach (var x in CitrinitasAct(s)) yield return x;
            foreach (var x in ArsBanish(s)) yield return x;
            foreach (var x in ReginaHand(s)) yield return x;
            foreach (var x in Synchros(s)) yield return x;
            foreach (var x in PatronSynchro(s)) yield return x;
            foreach (var x in Links(s)) yield return x;
            foreach (var x in Xyzs(s)) yield return x;
            foreach (var x in StrelitziaRevive(s)) yield return x;
            foreach (var x in JunePrideAct(s)) yield return x;
            foreach (var x in RhapsodiaAct(s)) yield return x;
            foreach (var x in MediusGrave(s)) yield return x;
            foreach (var x in PlutoAct(s)) yield return x;
            foreach (var x in AcropolisAct(s)) yield return x;
            foreach (var x in JunoldoScaleAct(s)) yield return x;
            foreach (var x in TyphoonAct(s)) yield return x;
        }

        /// <summary>Pending triggers, in order: activate the i-th one (each choice), or decline it and look at the next.</summary>
        private static IEnumerable<Sim> ExpandPending(Sim s, PlanContext ctx, int from)
        {
            if (from >= s.Pending.Count)
            {
                // Every trigger declined: back to the open game state.
                var open = s.Clone();
                open.Pending.Clear();
                foreach (var x in Expand(open, ctx)) yield return x;
                yield break;
            }
            foreach (var x in ResolveTrigger(s, from)) yield return x;
            foreach (var x in ExpandPending(s, ctx, from + 1)) yield return x;
        }

        private static Sim Begin(Sim s, StepKind kind, int card)
        {
            var n = s.Clone();
            n.Steps.Add(new PlanStep { Kind = kind, Card = card });
            return n;
        }

        private static PlanStep Cur(Sim s) => s.Steps[^1];

        /// <summary>Summon bookkeeping: on-summon triggers (Medius, Regina center, Junoldo scale, Ars Magna returns, Link / Synchro effects).</summary>
        private static void Summoned(Sim n, SimMon mon, bool normal = false, bool extraType = false, List<int>? materials = null)
        {
            int id = mon.Id;
            if (id == MediusThePure && !n.Used.Contains("MED0"))
                n.Pending.Add(new Trig(StepKind.TMedius, MediusThePure));
            if (id == Regina && mon.Seq == 2 && !n.Used.Contains("REG1"))
                n.Pending.Add(new Trig(StepKind.TReginaCenter, Regina));
            if (!normal && n.JunoldoScale && !n.Used.Contains("JUN0") && (IsElfnoteMonster(id) || IsPatronMonster(id)) && !n.Pending.Any(p => p.Kind == StepKind.TJunoldo))
                n.Pending.Add(new Trig(StepKind.TJunoldo, Junoldo));
            if (id == PurificationPowerPatron && !n.Used.Contains("PUR0") && n.PatronMonsterInGrave)
                n.Pending.Add(new Trig(StepKind.TPurification, PurificationPowerPatron));
            if (id == SpLittleKnight && !n.Used.Contains("SPL0") && materials != null && materials.Any(m => IsExtraMonster(m)))
                n.Pending.Add(new Trig(StepKind.TLittleKnight, SpLittleKnight));
            if (id == Archethys)
                n.Pending.Add(new Trig(StepKind.TArchethys, Archethys, materials?.Count(m => !IsTuner(m)) ?? 1));
            if (extraType)
            {
                bool link = IsLink(id), synchro = IsSynchro(id), xyz = IsXyz(id), fusion = id == ArtmageDiactorus;
                foreach (int ars in new[] { ArsFinite, ArsDivision, ArsCorruption })
                {
                    bool fits = ars switch { ArsFinite => fusion || link, ArsDivision => synchro || link, _ => xyz || link };
                    if (fits && n.Banished.Contains(ars) && !n.Used.Contains("ARSR" + ars) && !n.Pending.Any(p => p.Kind == StepKind.TArsReturn && p.Card == ars))
                        n.Pending.Add(new Trig(StepKind.TArsReturn, ars));
                }
            }
        }

        private static IEnumerable<Sim> SummonProc(Sim s)
        {
            if (!s.CenterFree)
                yield break;
            foreach (int id in new[] { Lucina, Fortuna })
            {
                if (!s.InHand(id) || s.Used.Contains("PROC" + id))
                    continue;
                var n = Begin(s, StepKind.SummonProc, id);
                n.Used.Add("PROC" + id);
                n.Hand.Remove(id);
                var mon = n.Place(id, center: true)!;
                Summoned(n, mon);
                yield return n;
            }
        }

        private static IEnumerable<Sim> LucinaSearch(Sim s)
        {
            if (s.Used.Contains("LUC0") || s.SearchLocked || !s.ActiveOnField(Lucina))
                yield break;
            foreach (int id in new[] { ElfnotePatron, Fortuna, Regina, Junoldo })
            {
                if (s.Dk(id) <= 0)
                    continue;
                var n = Begin(s, StepKind.LucinaSearch, Lucina);
                n.Used.Add("LUC0");
                n.Hand.Add(n.TakeDeck(id));
                Cur(n).Choice = id;
                yield return n;
            }
        }

        private static IEnumerable<Sim> FortunaPlace(Sim s)
        {
            if (s.Used.Contains("FOR0") || !s.ActiveOnField(Fortuna) || s.Rhap || s.FreeSt <= 0)
                yield break;
            bool inHand = s.InHand(Rhapsodia);
            if (!inHand && s.Dk(Rhapsodia) <= 0)
                yield break;
            var n = Begin(s, StepKind.FortunaPlace, Fortuna);
            n.Used.Add("FOR0");
            if (inHand) n.Hand.Remove(Rhapsodia); else n.TakeDeck(Rhapsodia);
            n.Rhap = true;
            Cur(n).Choice = Rhapsodia;
            yield return n;
        }

        private static IEnumerable<Sim> NormalSummon(Sim s)
        {
            if (s.FreeMmz <= 0)
                yield break;
            foreach (int id in new[] { ElfnotePatron, MediusThePure, TheorealizedMedius }.Where(s.InHand))
            {
                bool acropolis = id == MediusThePure && s.AcropolisUp && !s.AcroNsUsed;
                if (s.NsUsed && !acropolis)
                    continue;
                var n = Begin(s, StepKind.NormalSummon, id);
                if (!s.NsUsed) n.NsUsed = true; else n.AcroNsUsed = true;
                n.Hand.Remove(id);
                var mon = n.Place(id)!;
                Summoned(n, mon, normal: true);
                yield return n;
            }
        }

        private static IEnumerable<Sim> TheoSummon(Sim s)
        {
            if (!s.InHand(TheorealizedMedius) || s.Used.Contains("THEO0") || !s.PatronCardOnField || s.FreeMmz <= 0)
                yield break;
            foreach (bool add in new[] { true, false })
            {
                if (add && (s.SearchLocked || s.Dk(PastLull) <= 0))
                    continue;
                var n = Begin(s, StepKind.TheoSummon, TheorealizedMedius);
                n.Used.Add("THEO0");
                n.Hand.Remove(TheorealizedMedius);
                var mon = n.Place(TheorealizedMedius)!;
                if (add)
                {
                    n.Hand.Add(n.TakeDeck(PastLull));
                    Cur(n).Choice = PastLull;
                }
                Summoned(n, mon);
                yield return n;
            }
        }

        private static IEnumerable<Sim> PastLullAct(Sim s)
        {
            if (!s.InHand(PastLull) || s.Used.Contains("LULL") || !s.ElfnoteCardOnField || s.FreeMmz <= 0)
                yield break;
            bool fromHand = s.InHand(MediusThePure);
            if (!fromHand && s.Dk(MediusThePure) <= 0)
                yield break;
            var n = Begin(s, StepKind.PastLull, PastLull);
            n.Used.Add("LULL");
            n.Hand.Remove(PastLull);
            n.Grave.Add(PastLull);
            if (fromHand) n.Hand.Remove(MediusThePure); else n.TakeDeck(MediusThePure);
            var mon = n.Place(MediusThePure)!;
            Cur(n).Choice = MediusThePure;
            Summoned(n, mon);
            yield return n;
        }

        private static IEnumerable<Sim> TerminusAct(Sim s)
        {
            if (!s.InHand(Terminus) || s.Used.Contains("TERM"))
                yield break;
            foreach (int send in new[] { ElfnotePatron, Vidolium, Junoldo }.Where(id => s.Dk(id) > 0))
            {
                foreach (int add in new[] { MediusThePure, TheorealizedMedius, 0 })
                {
                    if (add != 0 && (s.SearchLocked || s.Dk(add) <= 0))
                        continue;
                    var n = Begin(s, StepKind.Terminus, Terminus);
                    n.Used.Add("TERM");
                    n.Hand.Remove(Terminus);
                    n.Grave.Add(Terminus);
                    n.Grave.Add(n.TakeDeck(send));
                    Cur(n).Cost = send;
                    if (add != 0)
                    {
                        n.Hand.Add(n.TakeDeck(add));
                        Cur(n).Choice = add;
                    }
                    yield return n;
                }
            }
        }

        private static IEnumerable<Sim> CitrinitasAct(Sim s)
        {
            if (s.InHand(Citrinitas) && s.FreeSt > 0 && (s.CitrinitasUp == 0 || s.Used.Contains("CIT")))
            {
                var n = Begin(s, StepKind.CitrinitasActivate, Citrinitas);
                n.Hand.Remove(Citrinitas);
                n.CitrinitasUp++;
                yield return n;
            }
            if (s.CitrinitasUp > 0 && !s.Used.Contains("CIT") && !s.SearchLocked)
            {
                foreach (int add in new[] { MediusThePure, TheorealizedMedius, ArsFinite, ArsDivision, ArsCorruption }.Where(id => s.Dk(id) > 0))
                {
                    var n = Begin(s, StepKind.CitrinitasSearch, Citrinitas);
                    n.Used.Add("CIT");
                    n.Hand.Add(n.TakeDeck(add));
                    Cur(n).Choice = add;
                    yield return n;
                }
            }
        }

        private static IEnumerable<Sim> ArsBanish(Sim s)
        {
            foreach (int ars in new[] { ArsFinite, ArsCorruption, ArsDivision }.Where(s.InHand))
            {
                if (s.Used.Contains("ARS" + ars))
                    continue;
                IEnumerable<int> choices = ars switch
                {
                    ArsFinite => s.SearchLocked ? Array.Empty<int>() : new[] { ArsCorruption, ArsDivision }.Where(id => s.Dk(id) > 0),
                    ArsCorruption => s.SearchLocked ? Array.Empty<int>() : new[] { Citrinitas }.Where(id => s.Dk(id) > 0),
                    _ => new[] { ArsFinite, ArsCorruption }.Where(id => s.Grave.Contains(id) || s.Banished.Contains(id))
                };
                foreach (int choice in choices.Distinct())
                {
                    if (ars == ArsDivision && s.FreeMmz <= 0)
                        continue;
                    var n = Begin(s, StepKind.ArsBanish, ars);
                    n.Used.Add("ARS" + ars);
                    n.Hand.Remove(ars);
                    n.Banished.Add(ars);
                    n.OnBanishedFaceUpMonster();
                    Cur(n).Choice = choice;
                    if (ars == ArsDivision)
                    {
                        if (!n.Grave.Remove(choice)) n.Banished.Remove(choice);
                        var mon = n.Place(choice)!;
                        Summoned(n, mon);
                    }
                    else
                        n.Hand.Add(n.TakeDeck(choice));
                    yield return n;
                }
            }
        }

        /// <summary>Elfnote cards Regina can send (hand or face-up field), cheapest first.</summary>
        private static IEnumerable<(int Id, bool Field)> ReginaCosts(Sim s)
        {
            var list = new List<(int Id, bool Field, double Cost)>();
            foreach (int id in s.Hand.Where(id => id != Regina || s.Hand.Count(x => x == Regina) > 1).Distinct())
                if (IsElfnoteCard(id))
                    list.Add((id, false, HandValue(s, id) - (id == ElfnotePatron ? 0.8 : 0)));
            foreach (var m in s.Mons.Where(m => !m.FaceDown && IsElfnoteMonster(m.Id)).GroupBy(m => m.Id).Select(g => g.First()))
                list.Add((m.Id, true, FieldKeep(s, m)));
            return list.OrderBy(x => x.Cost).Take(3).Select(x => (x.Id, x.Field));
        }

        private static IEnumerable<Sim> ReginaHand(Sim s)
        {
            if (!s.InHand(Regina) || s.Used.Contains("REG0") || s.FreeMmz <= 0 && !s.Mons.Any(m => !m.FaceDown && IsElfnoteMonster(m.Id)))
                yield break;
            foreach (var (cost, field) in ReginaCosts(s))
            {
                var n = Begin(s, StepKind.ReginaHand, Regina);
                n.Used.Add("REG0");
                if (field) n.LeaveField(n.Mons.First(m => m.Id == cost && !m.FaceDown));
                else { n.Hand.Remove(cost); n.Grave.Add(cost); }
                n.Hand.Remove(Regina);
                var mon = n.Place(Regina);
                if (mon == null)
                    continue;
                Cur(n).Cost = cost;
                Summoned(n, mon);
                yield return n;
            }
        }

        private static readonly int[] SynchroTargets = { Strelitzia, Arcanite, Pluto, Archethys, PsychicEndPunisher, Diabell };

        private static IEnumerable<Sim> Synchros(Sim s)
        {
            var tuners = s.Mons.Where(m => !m.FaceDown && IsTuner(m.Id)).GroupBy(m => m.Id).Select(g => g.First()).ToList();
            foreach (var tuner in tuners)
            {
                var others = s.Mons.Where(m => m != tuner && !m.FaceDown && !IsLink(m.Id) && Level(m.Id) > 0).ToList();
                var combos = new List<List<SimMon>>();
                for (int i = 0; i < others.Count; i++)
                {
                    combos.Add(new List<SimMon> { others[i] });
                    for (int j = i + 1; j < others.Count; j++)
                        combos.Add(new List<SimMon> { others[i], others[j] });
                }
                var seenCombo = new HashSet<string>();
                foreach (var combo in combos)
                {
                    if (combo.Any(IsTunerMon))
                        continue;
                    string key = string.Join(",", combo.Select(m => m.Id).OrderBy(x => x));
                    if (!seenCombo.Add(key))
                        continue;
                    int level = Level(tuner.Id) + combo.Sum(m => Level(m.Id));
                    foreach (int target in SynchroTargets)
                    {
                        if (s.Ex(target) <= 0 || Level(target) != level)
                            continue;
                        if (target == Arcanite && !combo.All(m => IsSpellcaster(m.Id)))
                            continue;
                        var n = Begin(s, StepKind.Synchro, target);
                        var mats = new List<SimMon> { n.Mons.First(m => m.Seq == tuner.Seq) };
                        mats.AddRange(combo.Select(c => n.Mons.First(m => m.Seq == c.Seq)));
                        SynchroWith(n, target, mats);
                        yield return n;
                    }
                }
            }
        }

        private static bool IsTunerMon(SimMon m) => IsTuner(m.Id);

        private static void SynchroWith(Sim n, int target, List<SimMon> mats)
        {
            foreach (var mat in mats)
            {
                n.LeaveField(mat);
                Cur(n).Materials.Add(mat.Id);
            }
            n.TakeExtra(target);
            var mon = n.Place(target)!;
            // Material triggers (they activate together with the summon's triggers).
            if (mats.Any(m => m.Id == ElfnotePatron && !m.BanishOnLeave) && !n.Used.Contains("PAT1"))
                n.Pending.Insert(0, new Trig(StepKind.TPatronMaterial, ElfnotePatron));
            if (mats.Any(m => m.Id == Regina) && !n.Used.Contains("REG2"))
                n.Pending.Add(new Trig(StepKind.TReginaMaterial, Regina));
            Summoned(n, mon, extraType: true, materials: mats.Select(m => m.Id).ToList());
        }

        private static IEnumerable<Sim> PatronSynchro(Sim s)
        {
            if (s.Used.Contains("PAT0") || s.Ex(JunePride) <= 0)
                yield break;
            var patron = s.Mons.FirstOrDefault(m => m.Id == ElfnotePatron && m.Active);
            var center = s.Center;
            if (patron == null || center == null || center == patron || center.FaceDown || !(center.Id is Lucina or Regina or Fortuna))
                yield break;
            var n = Begin(s, StepKind.PatronSynchro, ElfnotePatron);
            n.Used.Add("PAT0");
            var mats = new List<SimMon> { n.Mons.First(m => m.Seq == patron.Seq), n.Mons.First(m => m.Seq == 2) };
            Cur(n).Choice = JunePride;
            SynchroWith(n, JunePride, mats);
            yield return n;
        }

        private static IEnumerable<Sim> StrelitziaRevive(Sim s)
        {
            if (s.Used.Contains("STR0") || !s.ActiveOnField(Strelitzia) || s.FreeMmz <= 0)
                yield break;
            var choices = s.Hand.Concat(s.Grave).Where(id => id is Lucina or Regina or Fortuna or ElfnotePatron).Distinct().ToList();
            foreach (int id in choices)
            {
                bool fromHand = s.InHand(id);
                var n = Begin(s, StepKind.StrelitziaRevive, Strelitzia);
                n.Used.Add("STR0");
                n.SynchroOnlyLock = true;
                if (fromHand) n.Hand.Remove(id); else n.Grave.Remove(id);
                var mon = n.Place(id)!;
                Cur(n).Choice = id;
                Summoned(n, mon);
                yield return n;
            }
        }

        private static IEnumerable<Sim> JunePrideAct(Sim s)
        {
            var jp = s.Mons.FirstOrDefault(m => m.Id == JunePride && m.Seq == 2 && m.Active);
            if (jp == null || s.Used.Contains("JP0"))
                yield break;
            int[] elf = { Lucina, Regina, Fortuna, ElfnotePatron };
            var fromHand = elf.Where(s.InHand).Prepend(0).ToList();
            var fromDeck = elf.Where(id => s.Dk(id) > 0).Prepend(0).ToList();
            var fromGrave = elf.Where(s.Grave.Contains).Prepend(0).ToList();
            var seenSet = new HashSet<string>();
            foreach (int h in fromHand)
                foreach (int d in fromDeck)
                    foreach (int g in fromGrave)
                    {
                        var picks = new[] { h, d, g }.Where(x => x != 0).ToList();
                        if (picks.Count == 0)
                            continue;
                        string key = h + "/" + d + "/" + g;
                        if (!seenSet.Add(key))
                            continue;
                        var n = Begin(s, StepKind.JunePride, JunePride);
                        n.Used.Add("JP0");
                        n.Mons.Remove(n.Mons.First(m => m.Seq == jp.Seq));
                        n.Extra[JunePride] = n.Ex(JunePride) + 1;
                        if (n.FreeMmz < picks.Count)
                            continue;
                        if (h != 0) n.Hand.Remove(h);
                        if (d != 0) n.TakeDeck(d);
                        if (g != 0) n.Grave.Remove(g);
                        var placed = new List<SimMon>();
                        // Omega asks hand, then Deck, then GY: the first lands in the freed center.
                        foreach (int id in new[] { h, d, g }.Where(x => x != 0))
                            placed.Add(n.Place(id)!);
                        Cur(n).Summons.AddRange(new[] { h, d, g });
                        foreach (var mon in placed)
                            Summoned(n, mon);
                        yield return n;
                    }
        }

        private static IEnumerable<Sim> RhapsodiaAct(Sim s)
        {
            if (!s.Rhap || s.Used.Contains("RHA0"))
                yield break;
            var costs = new List<(int Id, bool Field)>();
            foreach (int id in s.Hand.Where(id => Attack(id) >= 0 && IsMonsterCard(id)).Distinct())
                costs.Add((id, false));
            foreach (var m in s.Mons.Where(m => !m.FaceDown).GroupBy(m => m.Id).Select(g => g.First()))
                costs.Add((m.Id, true));
            costs = costs.OrderBy(c => c.Field ? FieldKeep(s, s.Mons.First(m => m.Id == c.Id)) : HandValue(s, c.Id)).Take(4).ToList();
            foreach (var (cost, field) in costs)
            {
                int attr = Attribute(cost);
                var targets = s.Grave.Where(id => IsElfnoteMonster(id) && !IsExtraMonster(id) && Attribute(id) != attr).Distinct().ToList();
                foreach (int target in targets)
                {
                    var n = Begin(s, StepKind.Rhapsodia, Rhapsodia);
                    n.Used.Add("RHA0");
                    if (field) n.LeaveField(n.Mons.First(m => m.Id == cost && !m.FaceDown));
                    else { n.Hand.Remove(cost); n.Grave.Add(cost); }
                    if (n.FreeMmz <= 0)
                        continue;
                    n.Grave.Remove(target);
                    var mon = n.Place(target)!;
                    Cur(n).Cost = cost;
                    Cur(n).Choice = target;
                    if (n.Mons.Any(m => IsSynchro(m.Id) && !m.FaceDown) && n.Opp.Any(o => o.FaceUp && o.Value > 0))
                    {
                        Cur(n).Option = true;
                        RemoveBest(n, o => o.FaceUp, 0.8);
                    }
                    Summoned(n, mon);
                    yield return n;
                }
            }
        }

        private static bool IsMonsterCard(int id) => !IsSpellTrap(id) && !IsHandTrap(id) && id is not (Vidolium);

        private static IEnumerable<Sim> MediusGrave(Sim s)
        {
            if (!s.Grave.Contains(MediusThePure) || s.Used.Contains("MED1"))
                yield break;
            var shuffles = new List<(int Id, bool Field, double Keep)>();
            foreach (int id in s.Hand.Where(IsMonsterCard).Distinct())
                shuffles.Add((id, false, HandValue(s, id)));
            foreach (var m in s.Mons.Where(m => !m.FaceDown && m.Id != MediusThePure).GroupBy(m => m.Id).Select(g => g.First()))
                shuffles.Add((m.Id, true, FieldKeep(s, m)));
            foreach (var (id, field, _) in shuffles.OrderBy(x => x.Keep).Take(3))
            {
                var n = Begin(s, StepKind.MediusGrave, MediusThePure);
                n.Used.Add("MED1");
                if (field) n.LeaveField(n.Mons.First(m => m.Id == id && !m.FaceDown), toDeck: true);
                else { n.Hand.Remove(id); n.Deck[id] = n.Dk(id) + 1; }
                if (n.FreeMmz <= 0)
                    continue;
                n.Grave.Remove(MediusThePure);
                var mon = n.Place(MediusThePure)!;
                mon.BanishOnLeave = true;
                Cur(n).Cost = id;
                Summoned(n, mon);
                yield return n;
            }
        }

        private static IEnumerable<Sim> PlutoAct(Sim s)
        {
            var pluto = s.Mons.FirstOrDefault(m => m.Id == Pluto && m.Active);
            if (pluto == null || s.Used.Contains("PLU"))
                yield break;
            var costs = s.Grave.Where(id => IsMonsterCard(id) || IsExtraMonster(id)).Distinct().OrderBy(id => GraveKeep(s, id)).Take(2).ToList();
            foreach (int cost in costs)
            {
                var n = Begin(s, StepKind.Pluto, Pluto);
                n.Used.Add("PLU");
                n.Grave.Remove(cost);
                n.Banished.Add(cost);
                n.OnBanishedFaceUpMonster();
                Cur(n).Cost = cost;
                if (n.Opp.Any(o => o.Monster && o.FaceUp && o.Effect && o.Value > 0))
                {
                    RemoveBest(n, o => o.Monster && o.FaceUp && o.Effect, 0.6);
                    Cur(n).Choice = -1;
                }
                else
                {
                    // Going first the only Effect Monster to flip is our own: Pluto itself.
                    n.Mons.First(m => m.Seq == pluto.Seq).FaceDown = true;
                    Cur(n).Choice = Pluto;
                }
                yield return n;
            }
        }

        private static IEnumerable<Sim> AcropolisAct(Sim s)
        {
            if (!s.InHand(Acropolis) || s.AcropolisUp)
                yield break;
            var n = Begin(s, StepKind.Acropolis, Acropolis);
            n.Hand.Remove(Acropolis);
            n.AcropolisUp = true;
            yield return n;
        }

        private static IEnumerable<Sim> JunoldoScaleAct(Sim s)
        {
            if (!s.InHand(Junoldo) || s.JunoldoScale || s.FreeSt <= 0 || s.Used.Contains("JUN0"))
                yield break;
            var n = Begin(s, StepKind.JunoldoScale, Junoldo);
            n.Hand.Remove(Junoldo);
            n.JunoldoScale = true;
            yield return n;
        }

        private static IEnumerable<Sim> TyphoonAct(Sim s)
        {
            if (!s.InHand(Typhoon) || !s.Opp.Any(o => !o.Monster && o.Value > 0))
                yield break;
            var n = Begin(s, StepKind.Typhoon, Typhoon);
            n.Hand.Remove(Typhoon);
            n.Grave.Add(Typhoon);
            RemoveBest(n, o => !o.Monster, 1.0);
            yield return n;
        }

        private static IEnumerable<Sim> Links(Sim s)
        {
            if (!s.ExtraNonSynchroAllowed)
                yield break;
            var mons = s.Mons.Where(m => !m.FaceDown).ToList();
            for (int i = 0; i < mons.Count; i++)
                for (int j = i + 1; j < mons.Count; j++)
                {
                    var a = mons[i]; var b = mons[j];
                    var pair = new List<SimMon> { a, b };
                    foreach (int target in new[] { PurificationPowerPatron, SpLittleKnight, DharcGloomy, Mediclius })
                    {
                        if (s.Ex(target) <= 0)
                            continue;
                        bool ok = target switch
                        {
                            PurificationPowerPatron => !IsLink(a.Id) && !IsLink(b.Id),
                            SpLittleKnight => true,
                            DharcGloomy => Attribute(a.Id) == Dark || Attribute(b.Id) == Dark,
                            // Link-3 from 2 materials: one of them is a Link-2 (Purification / Little Knight / Dharc).
                            Mediclius => pair.Sum(m => LinkRating(m.Id)) == 3 && pair.Any(m => IsExtraMonster(m.Id)),
                            _ => false
                        };
                        if (!ok)
                            continue;
                        var n = Begin(s, StepKind.Link, target);
                        var mats = pair.Select(p => n.Mons.First(m => m.Seq == p.Seq)).ToList();
                        foreach (var mat in mats) { n.LeaveField(mat); Cur(n).Materials.Add(mat.Id); }
                        n.TakeExtra(target);
                        var mon = n.Place(target);
                        if (mon == null)
                            continue;
                        Summoned(n, mon, extraType: true, materials: mats.Select(m => m.Id).ToList());
                        yield return n;
                    }
                }
            // Mediclius from 3 monsters including an Extra Deck monster.
            if (s.Ex(Mediclius) > 0 && mons.Count >= 3)
            {
                var extra = mons.Where(m => IsExtraMonster(m.Id) && !IsLink(m.Id)).OrderBy(m => FieldKeep(s, m)).FirstOrDefault();
                if (extra != null)
                {
                    var rest = mons.Where(m => m != extra && !IsLink(m.Id)).OrderBy(m => FieldKeep(s, m)).Take(2).ToList();
                    if (rest.Count == 2)
                    {
                        var n = Begin(s, StepKind.Link, Mediclius);
                        foreach (var p in rest.Prepend(extra))
                        {
                            var mat = n.Mons.First(m => m.Seq == p.Seq);
                            n.LeaveField(mat);
                            Cur(n).Materials.Add(mat.Id);
                        }
                        n.TakeExtra(Mediclius);
                        var mon = n.Place(Mediclius);
                        if (mon != null)
                        {
                            Summoned(n, mon, extraType: true, materials: Cur(n).Materials.ToList());
                            yield return n;
                        }
                    }
                }
            }
        }

        private static IEnumerable<Sim> Xyzs(Sim s)
        {
            if (!s.ExtraNonSynchroAllowed)
                yield break;
            foreach (var (target, level) in new[] { (EvolzarLars, 6), (Number90, 8) })
            {
                if (s.Ex(target) <= 0)
                    continue;
                var mats = s.Mons.Where(m => !m.FaceDown && !IsLink(m.Id) && !IsXyz(m.Id) && Level(m.Id) == level).OrderBy(m => FieldKeep(s, m)).Take(2).ToList();
                if (mats.Count < 2)
                    continue;
                var n = Begin(s, StepKind.Xyz, target);
                foreach (var p in mats)
                {
                    var mat = n.Mons.First(m => m.Seq == p.Seq);
                    n.Mons.Remove(mat); // Xyz materials stay attached (not in the GY)
                    if (mat.BanishOnLeave) { n.Banished.Add(mat.Id); }
                    Cur(n).Materials.Add(mat.Id);
                }
                n.TakeExtra(target);
                var mon = n.Place(target);
                if (mon == null)
                    continue;
                Summoned(n, mon, extraType: true, materials: Cur(n).Materials.ToList());
                yield return n;
            }
        }

        #endregion

        #region Triggers

        private static IEnumerable<Sim> ResolveTrigger(Sim s, int index)
        {
            var trig = s.Pending[index];
            Sim Start()
            {
                var n = s.Clone();
                n.Pending.RemoveAt(index);
                n.Steps.Add(new PlanStep { Kind = trig.Kind, Card = trig.Card });
                return n;
            }

            switch (trig.Kind)
            {
                case StepKind.TMedius:
                {
                    if (s.Used.Contains("MED0"))
                        yield break;
                    foreach (int id in new[] { ElfnotePatron, TheorealizedMedius, Junoldo, Vidolium })
                    {
                        if (s.Dk(id) <= 0)
                            continue;
                        foreach (bool summon in new[] { true, false })
                        {
                            if (summon && (id == Vidolium || s.FreeMmz <= 0))
                                continue;
                            if (!summon && s.SearchLocked)
                                continue;
                            var n = Start();
                            n.Used.Add("MED0");
                            n.TakeDeck(id);
                            Cur(n).Choice = id;
                            Cur(n).Option = summon;
                            if (summon)
                            {
                                var mon = n.Place(id)!;
                                Summoned(n, mon);
                            }
                            else
                                n.Hand.Add(id);
                            yield return n;
                        }
                    }
                    break;
                }
                case StepKind.TReginaCenter:
                {
                    if (s.Used.Contains("REG1") || s.FreeMmz <= 0)
                        yield break;
                    foreach (int id in new[] { Lucina, Fortuna, ElfnotePatron, Junoldo }.Where(id => s.Dk(id) > 0))
                    {
                        var n = Start();
                        n.Used.Add("REG1");
                        n.TakeDeck(id);
                        var mon = n.Place(id)!;
                        Cur(n).Choice = id;
                        Summoned(n, mon);
                        yield return n;
                    }
                    break;
                }
                case StepKind.TPatronMaterial:
                {
                    if (s.Used.Contains("PAT1") || s.SearchLocked)
                        yield break;
                    foreach (int id in new[] { Fortuna, Lucina, Regina, ElfnotePatron, Rhapsodia, Citrinitas, Junoldo }.Where(id => s.Dk(id) > 0))
                    {
                        var n = Start();
                        n.Used.Add("PAT1");
                        n.Hand.Add(n.TakeDeck(id));
                        Cur(n).Choice = id;
                        yield return n;
                    }
                    break;
                }
                case StepKind.TReginaMaterial:
                {
                    if (s.Used.Contains("REG2") || !s.Grave.Contains(Regina))
                        yield break;
                    var n = Start();
                    n.Used.Add("REG2");
                    n.Grave.Remove(Regina);
                    n.Hand.Add(Regina);
                    Cur(n).Choice = Regina;
                    yield return n;
                    break;
                }
                case StepKind.TPurification:
                {
                    if (s.Used.Contains("PUR0") || s.SearchLocked)
                        yield break;
                    foreach (int id in new[] { TheorealizedMedius, PastLull }.Where(id => s.Dk(id) > 0))
                    {
                        var n = Start();
                        n.Used.Add("PUR0");
                        n.Hand.Add(n.TakeDeck(id));
                        Cur(n).Choice = id;
                        yield return n;
                    }
                    break;
                }
                case StepKind.TTheoBanish:
                {
                    if (s.Used.Contains("THEO1") || !s.Mons.Any(m => m.Id == TheorealizedMedius && m.Active))
                        yield break;
                    if (!s.SearchLocked)
                        foreach (int id in new[] { ArsFinite, ArsCorruption, ArsDivision, Citrinitas }.Where(id => s.Dk(id) > 0))
                        {
                            var n = Start();
                            n.Used.Add("THEO1");
                            n.Hand.Add(n.TakeDeck(id));
                            Cur(n).Choice = id;
                            yield return n;
                        }
                    if (s.Ex(ArtmageDiactorus) > 0 && s.ExtraNonSynchroAllowed)
                    {
                        var n = Start();
                        n.Used.Add("THEO1");
                        var theo = n.Mons.First(m => m.Id == TheorealizedMedius && m.Active);
                        n.Mons.Remove(theo);
                        n.Banished.Add(TheorealizedMedius);
                        n.TakeExtra(ArtmageDiactorus);
                        var mon = n.Place(ArtmageDiactorus);
                        if (mon != null)
                        {
                            Cur(n).Choice = ArtmageDiactorus;
                            Cur(n).Option = true;
                            Summoned(n, mon, extraType: true);
                            yield return n;
                        }
                    }
                    break;
                }
                case StepKind.TArsReturn:
                {
                    if (!s.Banished.Contains(trig.Card) || s.Used.Contains("ARSR" + trig.Card) || s.FreeMmz <= 0)
                        yield break;
                    var n = Start();
                    n.Used.Add("ARSR" + trig.Card);
                    n.Banished.Remove(trig.Card);
                    var mon = n.Place(trig.Card)!;
                    Cur(n).Choice = trig.Card;
                    Summoned(n, mon);
                    yield return n;
                    break;
                }
                case StepKind.TLittleKnight:
                {
                    if (s.Used.Contains("SPL0"))
                        yield break;
                    if (s.Opp.Any(o => o.Value > 0))
                    {
                        var n = Start();
                        n.Used.Add("SPL0");
                        bool monster = n.Opp.Where(o => o.Value > 0).OrderByDescending(o => o.Value).First().Monster;
                        RemoveBest(n, _ => true, 1.0);
                        if (monster) n.OnBanishedFaceUpMonster();
                        Cur(n).Choice = -1;
                        yield return n;
                    }
                    // Banish a spent monster from a GY: the face-up banish feeds Theorealized Medius.
                    var spent = s.Grave.Where(id => IsMonsterCard(id) || IsExtraMonster(id)).OrderBy(id => GraveKeep(s, id)).FirstOrDefault();
                    if (spent != 0 && s.Mons.Any(m => m.Id == TheorealizedMedius && m.Active) && !s.Used.Contains("THEO1"))
                    {
                        var n = Start();
                        n.Used.Add("SPL0");
                        n.Grave.Remove(spent);
                        n.Banished.Add(spent);
                        n.OnBanishedFaceUpMonster();
                        Cur(n).Choice = spent;
                        yield return n;
                    }
                    break;
                }
                case StepKind.TArchethys:
                {
                    if (s.SearchLocked) yield break;
                    var n = Start();
                    n.Draws += Math.Max(1, trig.Data);
                    yield return n;
                    break;
                }
                case StepKind.TJunoldo:
                {
                    if (s.SearchLocked) yield break;
                    if (s.Used.Contains("JUN0") || !s.JunoldoScale)
                        yield break;
                    var n = Start();
                    n.Used.Add("JUN0");
                    n.JunoldoScale = false;
                    n.Draws += 1; // draw 2, discard 1
                    // Face-up in the Extra Deck: add an Elfnote / Power Patron card from the GY.
                    int back = n.Grave.Where(id => id is ElfnotePatron or Lucina or Regina or Fortuna or Rhapsodia or Citrinitas or TheorealizedMedius)
                        .OrderByDescending(id => HandValue(n, id)).FirstOrDefault();
                    if (back != 0 && !n.SearchLocked)
                    {
                        n.Grave.Remove(back);
                        n.Hand.Add(back);
                        Cur(n).Choice = back;
                    }
                    yield return n;
                    break;
                }
            }
        }

        #endregion

        #region Evaluation

        internal static void RemoveBest(Sim n, Func<OppTarget, bool> allowed, double weight)
        {
            var target = n.Opp.Where(o => o.Value > 0 && allowed(o)).OrderByDescending(o => o.Value).FirstOrDefault();
            if (target == null)
                return;
            n.Bonus += target.Value * weight;
            n.Opp.Remove(target);
            if (target.Monster && target.Seq >= 5)
            {
                n.EnemyExtraMask = n.EnemyLinkedMask = 0;
                foreach (var other in n.Opp.Where(o => o.Monster && o.Seq >= 5))
                    n.EnemyZone(other.Seq, other.Markers);
            }
        }

        /// <summary>Value of a card kept in hand.</summary>
        public static double HandValue(Sim s, int id) => id switch
        {
            AshBlossom or AshBlossomAlt => 2.6,
            InfiniteImpermanence => 2.5,
            GhostOgre => 2.2,
            Nibiru => 2.1,
            DrollAndLockBird => 2.0,
            MulcharmyFuwalos => 1.6,
            Typhoon => 1.3,
            Lucina => s.Used.Contains("PROC" + Lucina) ? 0.7 : 1.2,
            Fortuna => s.Used.Contains("PROC" + Fortuna) ? 0.7 : 1.1,
            Regina => s.Used.Contains("REG0") ? 0.6 : 1.1,
            ElfnotePatron => 0.9,
            MediusThePure => 1.0,
            TheorealizedMedius => 0.9,
            ArsFinite or ArsCorruption or ArsDivision => s.Used.Contains("ARS" + id) ? 0.4 : 0.8,
            Citrinitas or PastLull or Terminus or Acropolis or Rhapsodia => 0.7,
            Junoldo => 0.5,
            Vidolium => 0.2,
            _ => 0.5
        };

        /// <summary>Value of a monster where it stands at the end of the turn (bodies + the quick effects it keeps).</summary>
        public static double FieldKeep(Sim s, SimMon m)
        {
            if (m.FaceDown)
                return 0.6;
            if (m.Negated)
                return 0.4;
            bool synchroOnField = s.Mons.Any(x => IsSynchro(x.Id) && !x.FaceDown);
            double v = m.Id switch
            {
                Lucina => 1.0 + (!s.Used.Contains("LUC1") ? (m.Seq != 2 && s.Center != null ? 2.4 : 1.2) : 0),
                Fortuna => 0.9 + (!s.Used.Contains("FOR1") ? (m.Seq != 2 && s.Center != null ? 1.6 : 0.8) : 0),
                Regina => 0.9,
                ElfnotePatron => 0.5 + (!s.Used.Contains("PAT0") && s.Ex(JunePride) > 0 && s.Center != null && s.Center.Id is Lucina or Regina or Fortuna ? 2.4 : 0.3),
                JunePride => 2.2 + (m.Seq == 2 && !s.Used.Contains("JP0") ? 2.3 : 0),
                Strelitzia => 1.8 + (!s.Used.Contains("STR0") && (s.Hand.Concat(s.Grave).Any(id => id is Lucina or Fortuna)) ? 1.4 : 0.3),
                Pluto => 1.2,
                Archethys => 2.0 + (s.Hand.Count >= 3 ? 1.5 : 0.3),
                PsychicEndPunisher => 2.8,
                Diabell => 2.0 + (s.Sets.Count + s.Hand.Count(IsSpellTrap) > 0 && (s.Ex(Pluto) > 0 || s.Grave.Contains(Pluto) || s.Banished.Contains(Pluto)) ? 1.2 : 0),
                Arcanite => 2.2,
                EvolzarLars => 3.2,
                Number90 => 2.8,
                ArtmageDiactorus => 1.5 + (DistinctTypes(s) >= 3 ? 2.5 : 0.3),
                PurificationPowerPatron => 1.2,
                Mediclius => 3.3,
                SpLittleKnight => 2.0 + 2.4,
                DharcGloomy => 1.0,
                MediusThePure or TheorealizedMedius => 0.8,
                ArsFinite => 0.8 + (s.PatronLinkOnField ? (s.CitrinitasUp > 0 ? 2.6 : 0.6) : 0),
                ArsCorruption => 0.8 + (s.PatronLinkOnField ? (s.CitrinitasUp > 0 ? 2.0 : 0.5) : 0),
                ArsDivision => 0.8 + (s.PatronLinkOnField && s.Grave.Any(IsArsMagna) ? 0.6 : 0),
                Junoldo => 0.4,
                _ => 0.6
            };
            _ = synchroOnField;
            return v;
        }

        private static int DistinctTypes(Sim s) => s.Mons.Where(m => !m.FaceDown).Select(m => TypeOf(m.Id)).Where(t => t != 0).Distinct().Count();

        private static int TypeOf(int id) => id switch
        {
            Lucina or Regina or Fortuna or ArsDivision or JunePride or Arcanite => 2,       // Spellcaster
            MediusThePure or TheorealizedMedius or Pluto or PurificationPowerPatron or Mediclius or ArtmageDiactorus or Vidolium => 4, // Fairy
            ElfnotePatron or Junoldo => 8,          // Fiend
            ArsFinite => 1,                          // Warrior
            ArsCorruption or EvolzarLars => 8192,    // Dragon
            Strelitzia => 1024,                      // Plant
            Archethys => 131072,
            PsychicEndPunisher => 1048576,
            Diabell => 33554432,
            Number90 => 1,
            SpLittleKnight => 1,
            DharcGloomy => 2,
            _ => 0
        };

        private static double GraveKeep(Sim s, int id) => id switch
        {
            MediusThePure when !s.Used.Contains("MED1") => 5,
            Lucina or Regina or Fortuna or ElfnotePatron => 2,
            _ => 0.5
        };

        /// <summary>
        /// Value of stopping in this state: the end board (bodies + quick effects kept for the opponent's turn), the
        /// interaction still in hand, the cards drawn and the opponent cards already removed.
        /// </summary>
        public static double Evaluate(Sim s, PlanContext ctx)
        {
            double v = s.Bonus + s.Draws * 0.9;
            foreach (var m in s.Mons)
                v += FieldKeep(s, m);
            foreach (int id in s.Hand)
                v += HandValue(s, id);
            v += s.Sets.Sum(id => id switch { InfiniteImpermanence => 2.5, Typhoon => 1.4, _ => 0.5 });

            if (s.Rhap)
            {
                v += 0.8;
                if (!s.Used.Contains("RHA0") && s.Grave.Any(id => IsElfnoteMonster(id) && !IsExtraMonster(id)) && (s.Mons.Count > 0 || s.Hand.Any(IsMonsterCard)))
                    v += 1.6 + (s.Mons.Any(m => IsSynchro(m.Id) && !m.FaceDown) ? 1.3 : 0);
            }
            v += s.CitrinitasUp * 0.4 + (s.CitrinitasUp > 0 && !s.Used.Contains("CIT") ? 0.6 : 0);
            if (s.AcropolisUp) v += 0.2;
            if (s.JunoldoScale) v += 0.4;

            // Unused Ars Magna banished: they come back on the next Extra Deck summon (next turn value).
            v += s.Banished.Count(IsArsMagna) * 0.3;

            // Going second: damage that ends the duel.
            if (ctx.CanAttackAfter && s.Opp.All(o => !o.Monster || o.Value <= 0))
            {
                int damage = s.Mons.Where(m => !m.FaceDown).Sum(m => Attack(m.Id));
                if (damage >= ctx.OppLp) v += 12;
                else v += damage / 1000.0 * 0.4;
            }

            // A long line feeds Nibiru: the 5th summon ends it (handled by the robust selector); keep a tiny bias for shorter lines.
            v -= s.Steps.Count * 0.01;
            return v;
        }

        #endregion
    }
}
