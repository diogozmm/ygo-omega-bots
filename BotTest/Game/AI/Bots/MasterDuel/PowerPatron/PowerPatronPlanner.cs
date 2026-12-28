using BotTest.Game.AI.Opponent;
using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    /// <summary>
    /// Engine routes of the list. The connection point of every engine is the first effect of Medius the Pure
    /// (NS/SS: Special Summon Nervedo from the Deck): Ars Magna, Theorealize, Terminus, Vandalism and Pendulum
    /// Treasure are all ways to reach it, and the Power Patron Pendulum chain (Nervedo -> Non-Finito + Impasto ->
    /// Jupredo -> Beyond the Pendulum if one scale is missing -> Pendulum Summon -> Gustav / Nerva) grows out of it.
    /// When that effect is gone (negated, or already used) the brain falls back to the routes that never touch it:
    /// Pendulum Treasure -> Nervedo in the Extra Deck -> Artmage Power Patron -> Artmage Fusion, the Artmage
    /// Power Patron + Artmage hand, or the Ars Magna banish chain.
    /// </summary>
    public enum Route
    {
        MediusCore,               // Medius the Pure summon with its effect still unused
        TerminusToMedius,         // Terminus adds Medius, then Normal Summon
        VandalismToMedius,        // Vandalism adds Medius, then Normal Summon
        TreasureToMedius,         // Treasure: Vidolium face-up in ED -> search Terminus -> Medius
        ArsMagnaToMedius,         // Finite -> Corruption -> Citrinitas -> search Medius
        PastLullToMedius,         // Citrinitas / Acropolis / a DoomZ-Elfnote-Artmage scale -> Past Lull -> Medius from Deck
        ArtmagePatronHand,        // Artmage Power Patron + Artmage monster in hand: Non-Finito Fusion, Nervedo in ED
        TreasureArtmageFusion,    // Medius effect gone: Treasure Nervedo -> Artmage Power Patron -> Artmage Diactorus
        TreasureNervedoFinmel,    // Treasure Nervedo -> Finmel from Deck -> Non-Finito by procedure (discard S/T)
        ArsMagnaOnly,             // only the Ars Magna chain: searches, Citrinitas on the field
        Preserve                  // nothing reaches a board: keep hand traps, Set interaction, keep the body
    }

    public sealed class PlanInput
    {
        public List<int> Hand = new();
        /// <summary>Copies still in the Deck (counted from the list minus every known zone).</summary>
        public Dictionary<int, int> Deck = new();
        /// <summary>Extra Deck monsters still available (face-down Extra cards).</summary>
        public HashSet<int> ExtraAvailable = new();
        public bool NormalSummonAvailable = true;
        /// <summary>Effects already spent this turn, as "CardId:effect" (see PowerPatronCardId comments).</summary>
        public HashSet<string> Used = new();
        public bool MediusOnField;
        /// <summary>The Power Patron chain already started this turn (Nervedo / Non-Finito on the field, a Patron Pendulum face-up in ED).</summary>
        public bool CoreInProgress;
        public bool NervedoUp, NonFinitoUp, JupredoUp, ImpastoReady, GustavReady, PendulumUsed;
        public bool Low, High, NervedoExtra, JupredoExtra, BeyondUp;
        public int Summons;
        public bool ControlArtmageCard;
        public bool ControlDoomZOrElfnote;
        public bool SearchLocked;
        public bool SummonPunished;
        public bool GoingFirst = true;
        public int Lp = 8000, OppLp = 8000;
        public bool OppBlocker, NervedoScale;

        public bool InHand(int id) => Hand.Contains(id);
        public bool InDeck(int id) => Deck.GetValueOrDefault(id) > 0;
        public bool IsUsed(int id, int effect) => Used.Contains($"{id}:{effect}");
        public int SpellTrapsInHand(params int[] except) => Hand.Count(id => IsSpellTrap(id) && !except.Contains(id));

        /// <summary>A copy with <paramref name="change"/> applied (robust planning simulates routes on copies).</summary>
        public PlanInput With(Action<PlanInput> change)
        {
            var copy = new PlanInput
            {
                Hand = new List<int>(Hand), Deck = new Dictionary<int, int>(Deck), ExtraAvailable = new HashSet<int>(ExtraAvailable),
                NormalSummonAvailable = NormalSummonAvailable, Used = new HashSet<string>(Used), MediusOnField = MediusOnField,
                NervedoUp = NervedoUp, NonFinitoUp = NonFinitoUp, JupredoUp = JupredoUp, ImpastoReady = ImpastoReady,
                GustavReady = GustavReady, PendulumUsed = PendulumUsed, Low = Low, High = High, Summons = Summons,
                NervedoExtra = NervedoExtra, JupredoExtra = JupredoExtra, BeyondUp = BeyondUp,
                CoreInProgress = CoreInProgress, ControlArtmageCard = ControlArtmageCard, ControlDoomZOrElfnote = ControlDoomZOrElfnote,
                SearchLocked = SearchLocked, SummonPunished = SummonPunished, GoingFirst = GoingFirst, Lp = Lp,
                OppLp = OppLp, OppBlocker = OppBlocker, NervedoScale = NervedoScale
            };
            change(copy);
            return copy;
        }

        /// <summary>One copy leaves the Deck.</summary>
        public void Take(int id) => Deck[id] = Math.Max(0, Deck.GetValueOrDefault(id) - 1);

        public string Signature() =>
            $"{Lp}|{Summons}|{NervedoUp}{NonFinitoUp}{JupredoUp}{ImpastoReady}{GustavReady}{PendulumUsed}{Low}{High}{NervedoExtra}{JupredoExtra}{BeyondUp}|" +
            string.Join(",", Hand.OrderBy(x => x)) + "|" + string.Join(",", Deck.Where(p => p.Value > 0).OrderBy(p => p.Key).Select(p => $"{p.Key}x{p.Value}")) + "|" +
            string.Join(",", Used.OrderBy(x => x, StringComparer.Ordinal)) + "|" + NormalSummonAvailable + MediusOnField + CoreInProgress + ControlArtmageCard +
            ControlDoomZOrElfnote + SearchLocked + SummonPunished + "|" + string.Join(",", ExtraAvailable.OrderBy(x => x));

        public static bool IsSpellTrap(int id) => id is Acropolis or Vandalism or Citrinitas or PastLull or Theorealize or Terminus or PendulumTreasure
            or InfiniteImpermanence or Philosophorum or Impasto;
    }

    public sealed record RouteOption(Route Route, double Value, string Reason, IReadOnlyList<string> Steps);

    public sealed class RoutePlan
    {
        public Route Route;
        public double Value;
        public string Reason = "";
        public List<string> Steps = new();
        public List<RouteOption> Considered = new();
        /// <summary>Pendulum Treasure target (0 = do not activate Treasure in this route).</summary>
        public int TreasureTarget;
        /// <summary>Terminus: the DARK Fairy to add.</summary>
        public int TerminusAdd;
        /// <summary>Nervedo's Extra Deck trigger: the monster to Special Summon from the Deck.</summary>
        public int NervedoSummon;
        /// <summary>Hand traps / Set traps the route keeps for the opponent's turn.</summary>
        public List<int> KeepForOpponent = new();

        /// <summary>Robust comparison of the routes (empty when the opponent likely holds nothing that matters).</summary>
        public string RobustLog = "";

        public string Describe() => $"{Route} (value {Value:0.0}): {Reason}" + (Steps.Count > 0 ? " | " + string.Join(" -> ", Steps) : "");
    }

    public static class PowerPatronPlanner
    {
        private static readonly int[] HandTrapIds = { AshBlossom, AshBlossomAlt, GhostOgre, DrollAndLockBird, MulcharmyFuwalos, InfiniteImpermanence };

        /// <param name="chances">Interruptions the opponent likely holds (OpponentModel); null or empty = plain best route.</param>
        public static RoutePlan Plan(PlanInput s, IReadOnlyDictionary<InterruptionKind, double>? chances = null)
        {
            var options = new List<RouteOption>();
            bool mediusEffectLive = !s.IsUsed(MediusThePure, 0);
            bool canNs = s.NormalSummonAvailable;
            bool nervedoInDeck = s.InDeck(Nervedo);
            int stDiscards = s.SpellTrapsInHand(PendulumTreasure, Terminus, Vandalism, PastLull, Citrinitas) + Math.Max(0, s.Hand.Count(id => id == PendulumTreasure) - 1);
            // Non-Finito (procedure) + Impasto is the hand-trap insurance of the core line: it needs a Spell/Trap to discard.
            double insurance = stDiscards > 0 && s.ExtraAvailable.Contains(NonFinito) && (s.InDeck(Impasto) || s.InHand(Impasto)) ? 2.5 : 0;
            double coreBase = nervedoInDeck ? 10 + insurance + (s.InDeck(Jupredo) ? 1 : 0) : 4;
            if (s.SummonPunished) coreBase -= 2;

            // ---- 1. Medius the Pure summon with its effect live (the connection point) ----
            if (mediusEffectLive)
            {
                if (s.InHand(MediusThePure) && canNs)
                    options.Add(new RouteOption(Route.MediusCore, coreBase, "Medius in hand + Normal Summon: Nervedo from the Deck starts the Power Patron chain",
                        new[] { "NS Medius", "Medius: SS Nervedo", stDiscards > 0 ? "Non-Finito (discard S/T, tribute Nervedo): Set Impasto + Nervedo -> Jupredo" : "Nervedo: banish 3 -> Nerva", "Beyond the Pendulum if one scale is missing -> Pendulum Summon" }));

                bool lullEnabler = s.ControlArtmageCard || s.ControlDoomZOrElfnote || s.InHand(Citrinitas) || s.InHand(Acropolis) ||
                    s.Hand.Any(id => id is Nervedo or Jupredo or Junoldo);
                if (s.InHand(PastLull) && lullEnabler && s.InDeck(MediusThePure))
                    options.Add(new RouteOption(Route.PastLullToMedius, coreBase - 0.5 + (canNs ? 0.5 : 0), "Past Lull Special Summons Medius from the Deck (no response allowed), the Normal Summon stays free",
                        new[] { "enabler (Citrinitas / Acropolis / DoomZ-Elfnote-Artmage scale)", "Past Lull: SS Medius", "Medius: SS Nervedo" }));

                if (canNs && !s.SearchLocked && s.InDeck(MediusThePure))
                {
                    if (s.InHand(Terminus) && !s.IsUsed(Terminus, 0))
                        options.Add(new RouteOption(Route.TerminusToMedius, coreBase - 1, "Terminus sends a Power Patron and adds Medius",
                            new[] { "Terminus: send PP, add Medius", "NS Medius", "Medius: SS Nervedo" }));
                    if (s.InHand(Vandalism))
                        options.Add(new RouteOption(Route.VandalismToMedius, coreBase - 0.8, "Vandalism adds Medius on activation and stays as the Artmage card for Graflare / Finmel",
                            new[] { "Vandalism: add Medius", "NS Medius", "Medius: SS Nervedo" }));
                    if (s.InHand(PendulumTreasure) && !s.IsUsed(PendulumTreasure, 0) && s.InDeck(Vidolium) && s.InDeck(Terminus) && !s.InHand(Terminus))
                        options.Add(new RouteOption(Route.TreasureToMedius, coreBase - 1.5, "Treasure puts Vidolium face-up in the Extra Deck: it searches Terminus, Terminus adds Medius",
                            new[] { "Treasure: Vidolium to ED", "Vidolium: search Terminus", "Terminus: add Medius", "NS Medius" }));
                    bool corruptionRoute = (s.InHand(ArsCorruption) || (s.InHand(ArsFinite) && s.InDeck(ArsCorruption))) && s.InDeck(Citrinitas) && !s.IsUsed(Citrinitas, 1);
                    if (corruptionRoute)
                        options.Add(new RouteOption(Route.ArsMagnaToMedius, coreBase - 1.2, "Ars Magna chain: Corruption searches Citrinitas, Citrinitas searches Medius; the banished Ars Magna come back on our Link Summons",
                            new[] { s.InHand(ArsCorruption) ? "Corruption: search Citrinitas" : "Finite: search Corruption -> Corruption: search Citrinitas", "Citrinitas: search Medius", "NS Medius" }));
                }
            }

            if (s.CoreInProgress)
                options.Add(new RouteOption(Route.MediusCore, coreBase, "the Power Patron chain is running: continue it from the legal actions",
                    new[] { "Non-Finito / Jupredo / Beyond the Pendulum / Terminus / scales / Pendulum Summon" }));

            // ---- 2. Routes that never use the Medius effect ----
            bool artmageInHand = s.Hand.Any(id => id is Nervedo or Graflare or Finmel);
            if (s.InHand(ArtmagePowerPatron) && canNs && artmageInHand && s.ExtraAvailable.Contains(NonFinito))
                options.Add(new RouteOption(Route.ArtmagePatronHand, 7 + (s.InHand(Nervedo) && nervedoInDeck ? 1.5 : 0) + (s.InDeck(Impasto) ? 1 : 0),
                    "Artmage Power Patron's quick Fusion: Non-Finito from Patron + an Artmage in hand (Set Impasto); Patron searches an Artmage S/T",
                    new[] { "NS Artmage Power Patron", "Patron: Fusion Non-Finito", "Non-Finito: Set Impasto", "Patron (GY): search Artmage S/T", s.InHand(Nervedo) ? "Nervedo in ED: SS from Deck" : "" }.Where(x => x.Length > 0).ToList()));

            bool treasureLive = s.InHand(PendulumTreasure) && !s.IsUsed(PendulumTreasure, 0) && nervedoInDeck && !s.IsUsed(Nervedo, 2);
            if (treasureLive && s.MediusOnField && s.InDeck(ArtmagePowerPatron) && s.ExtraAvailable.Contains(ArtmageDiactorus))
                options.Add(new RouteOption(Route.TreasureArtmageFusion, mediusEffectLive ? 5 : 7.5,
                    "Treasure: Nervedo face-up in ED Special Summons Artmage Power Patron; its quick Fusion makes Artmage Diactorus with the Medius already on the field",
                    new[] { "Treasure: Nervedo to ED", "Nervedo: SS Artmage Power Patron", "Patron: Fusion Diactorus (Medius + Patron)", "Patron (GY): search Artmage S/T", "Medius (GY): shuffle a monster, SS itself" }));

            if (treasureLive && s.InDeck(Finmel) && s.ExtraAvailable.Contains(NonFinito) && stDiscards > 0)
                options.Add(new RouteOption(Route.TreasureNervedoFinmel, 5.5,
                    "Treasure: Nervedo face-up in ED Special Summons Finmel; Non-Finito by procedure (discard a S/T, tribute Finmel) Sets Impasto",
                    new[] { "Treasure: Nervedo to ED", "Nervedo: SS Finmel", "Non-Finito (discard S/T, tribute Finmel)", "Non-Finito: Set Impasto" }));

            if (!s.SearchLocked && (s.InHand(ArsFinite) || s.InHand(ArsCorruption)))
                options.Add(new RouteOption(Route.ArsMagnaOnly, 3, "Ars Magna searches only: Citrinitas face-up keeps the next turn live",
                    new[] { "Finite / Corruption banish searches", "Citrinitas" }));

            // ---- 3. Preserve ----
            var keep = s.Hand.Where(id => HandTrapIds.Contains(id) || id == Impasto || id == Philosophorum).ToList();
            options.Add(new RouteOption(Route.Preserve, 1.5 + 0.4 * keep.Count,
                keep.Count > 0 ? $"no route reaches a board: keep {keep.Count} interaction card(s) for the opponent's turn" : "no route reaches a board: keep the hand",
                new[] { "Set Infinite Impermanence / traps", "keep hand traps", "keep the summoned body" }));

            var best = options.OrderByDescending(o => o.Value).First();
            string robustLog = "";
            if (chances != null && chances.Count > 0)
                (best, robustLog) = PowerPatronRobust.Choose(options, s, chances);
            var plan = new RoutePlan { Route = best.Route, Value = best.Value, Reason = best.Reason, Steps = best.Steps.ToList(), Considered = options, RobustLog = robustLog };
            plan.KeepForOpponent = keep;

            plan.TreasureTarget = best.Route switch
            {
                Route.TreasureToMedius => Vidolium,
                Route.TreasureArtmageFusion or Route.TreasureNervedoFinmel => Nervedo,
                _ => 0
            };
            plan.TerminusAdd = best.Route is Route.TerminusToMedius or Route.TreasureToMedius ? MediusThePure
                : s.InDeck(TheorealizedMedius) && !s.InHand(TheorealizedMedius) ? TheorealizedMedius : MediusThePure;
            plan.NervedoSummon = best.Route switch
            {
                Route.TreasureArtmageFusion => ArtmagePowerPatron,
                Route.TreasureNervedoFinmel => Finmel,
                _ => s.InDeck(Jupredo) ? Jupredo : s.InDeck(ArtmagePowerPatron) ? ArtmagePowerPatron : TheorealizedMedius
            };
            return plan;
        }
    }
}
