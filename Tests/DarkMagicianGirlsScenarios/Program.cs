using System.Reflection;
using BotTest.Decks;
using BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using BotTest.Web;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls.DmgCardId;

// Offline scenarios for the Dark Magician Girls Genesys brain: registration / Genesys points, the planner's lines
// (openings, negation, Droll, hand traps, Exosister / Karmael, Lunalight, Fusions, Quintet, recovery) and the robust
// first-step choice. They build public states by hand and never talk to Omega.
//   DOTNET_ROLL_FORWARD=Major dotnet run --project Tests/DarkMagicianGirlsScenarios

var v = DmgVariant.Genesys;
int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"   {(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}

const int Elis = 16474916, Martha = 37343995, Karmael = 77675029, LeoDancer = 24550676, GoldLeo = 8379983, Fraktall = 87209160;

OppCard Opp(int id, double value, bool monster = true, int atk = 0, bool faceUp = true, bool exo = false, bool immune = false, bool untargetable = false) =>
    new() { Id = id, Name = OpponentKnowledge.NameOf(id), Value = value, Monster = monster, FaceUp = faceUp, Atk = atk, Def = atk, AttackPos = true, ExoTrigger = exo, ImmuneDestroyEffect = immune, Untargetable = untargetable };

Sim Build(int[] hand, int[]? grave = null, int[]? mons = null, OppCard[]? opp = null, int oppHand = 5, int[]? sets = null, int[]? banished = null)
{
    var s = new Sim
    {
        Hand = hand.ToList(), Grave = (grave ?? Array.Empty<int>()).ToList(), Banished = (banished ?? Array.Empty<int>()).ToList(),
        Opp = (opp ?? Array.Empty<OppCard>()).ToList(), OppHand = oppHand
    };
    foreach (int id in mons ?? Array.Empty<int>()) s.Mons.Add(new SimMon { Id = id });
    foreach (int id in sets ?? Array.Empty<int>()) s.Spells.Add(new SimSpell { Id = id });
    foreach (var (id, n) in v.MainDeck)
        s.Deck[id] = Math.Max(0, n - s.Hand.Count(x => x == id) - s.Grave.Count(x => x == id) - s.Banished.Count(x => x == id) - s.Mons.Count(m => m.Id == id) - s.Spells.Count(x => x.Id == id));
    foreach (var (id, n) in v.ExtraDeck) s.Extra[id] = n - s.Mons.Count(m => m.Id == id);
    return s;
}

PlanResult Plan(Sim s, PlanContext ctx) => DmgPlanner.Plan(s, ctx);
string Line(PlanResult p) => p.Steps.Count == 0 ? "(stop)" : string.Join("\n          -> ", p.Steps.Select(x => x.Describe()));
void Print(string title, PlanResult p)
{
    var f = p.Final!;
    Console.WriteLine($"   {title}: stop {p.StopScore:0.0} -> {p.BestScore:0.0} ({p.Nodes} nodes)\n          -> {Line(p)}");
    Console.WriteLine($"          final: mons [{string.Join(", ", f.Mons.Select(m => Name(m.Id)))}] S/T [{string.Join(", ", f.Spells.Select(x => Name(x.Id) + (x.FaceUp ? "" : " (set)")))}] hand [{string.Join(", ", f.Hand.Select(Name))}] opp cards left {f.Opp.Count}");
}
bool Has(PlanResult p, StepKind kind, Func<PlanStep, bool>? extra = null) => p.Steps.Any(x => x.Kind == kind && (extra == null || extra(x)));
int IndexOf(PlanResult p, StepKind kind) => p.Steps.FindIndex(x => x.Kind == kind);
var first = new PlanContext { GoingFirstTurn = true };
var second = new PlanContext { CanAttack = true };

// ---------------------------------------------------------------- 0
Console.WriteLine("0. Registration, decklist, Genesys points");
{
    Check(DeckCatalog.Definitions.Any(d => d.DeckName == v.Name && d.DeckId == MasterDuelDeck.DarkMagicianGirlsGenesys.ToString()), $"selector lists \"{v.Name}\"");
    var decoded = DeckHash.Decode(DeckManager.GetDeckHash(MasterDuelDeck.DarkMagicianGirlsGenesys));
    var mainExtra = decoded.MainAndExtra;
    var main = mainExtra.Where(id => !IsExtra(id)).ToList();
    var extra = mainExtra.Where(IsExtra).ToList();
    Check(main.Count == 40 && extra.Count == 9 && decoded.Side.Count == 5, $"hash holds 40 Main / 9 Extra / 5 Side (got {main.Count}/{extra.Count}/{decoded.Side.Count})");
    Check(v.MainDeck.All(p => main.Count(id => id == p.Key) == p.Value) && v.MainDeck.Values.Sum() == 40, "every Main Deck count in the variant matches the export");
    Check(v.ExtraDeck.All(p => extra.Count(id => id == p.Key) == p.Value) && v.ExtraDeck.Values.Sum() == 9, "every Extra Deck count matches");
    Check(v.SideDeck.All(p => decoded.Side.Count(id => id == p.Key) == p.Value) && v.SideDeck.Values.Sum() == 5, "every Side Deck count matches");
    var all = main.Concat(extra).Concat(decoded.Side).GroupBy(id => id);
    Check(all.All(g => g.Count() <= 3), "no card above 3 copies (Main + Extra + Side)");
    Check(v.TotalPoints == 100 && v.TotalPoints <= v.GenesysCap, $"Genesys points: {v.TotalPoints} / {v.GenesysCap} (Souls 2x15, Multiply 10, Curtain 2x30)");
    var raw = DeckHash.Inflate(DeckManager.GetDeckHash(MasterDuelDeck.DarkMagicianGirlsGenesys));
    Check(BitConverter.ToInt32(raw, raw.Length - 4) == DarkMagicianGirl, "cover card is Dark Magician Girl");
    Check(Names.Keys.All(id => main.Contains(id) || extra.Contains(id) || decoded.Side.Contains(id)), "every named card is in the export (no card the list does not run)");
}

// ---------------------------------------------------------------- 1
Console.WriteLine("\n1. Openings (going first)");
{
    var p = Plan(Build(new[] { MagiciansSouls, BondTeacherStudent, DarkMagicalCurtain, KiwiMagicianGirl, Polymerization }), first);
    Print("Souls + Bond + Curtain + Kiwi + Poly", p);
    Check(IndexOf(p, StepKind.SoulsHand) >= 0 && IndexOf(p, StepKind.Bond) > IndexOf(p, StepKind.SoulsHand), "Souls puts a DM on the field before Bond (Bond needs a DM)");
    Check(p.Final!.Mons.Count >= 3, "ends with 3+ monsters");

    p = Plan(Build(new[] { PharaohsServant, MagicalizedFusion, DarkMagicalCircle, ChocolateMagicianGirl, DarkMagicianId }), first);
    Print("Pharaoh's Servant + Magicalized + Circle + Choco + DM", p);
    Check(Has(p, StepKind.PharaohHand) && (Has(p, StepKind.Magicalized) || p.Final!.Mons.Any(m => m.Id == TheDarkMagicians)), "Servant line reaches a Fusion");
    Check(IndexOf(p, StepKind.ChocolateDraw) < 0 || p.Steps[IndexOf(p, StepKind.ChocolateDraw)].X == DarkMagicianId, "Chocolate discards Dark Magician (DMG / Magicalized fuel), not a live card");

    p = Plan(Build(new[] { BerryMagicianGirl, ChocolateMagicianGirl, DarkBurningAttack, DarkMagicTalisman, AppleMagicianGirl }), first);
    Print("Only the Girls engine (Berry / Choco / Apple)", p);
    Check(Has(p, StepKind.NormalSummon, x => x.Card == BerryMagicianGirl && x.Y != 0), "Berry is the Normal Summon and searches");
    Check(!Has(p, StepKind.BurningAttack), "Dark Burning Attack is not wasted with no target on turn 1");
}

// ---------------------------------------------------------------- 2
Console.WriteLine("\n2. Re-planning after a negation");
{
    var root = Build(new[] { DarkMagicalCurtain, PharaohsServant, BondTeacherStudent, MagicalizedFusion, LemonMagicianGirl });
    var p = Plan(root, first);
    Print("Curtain + Servant + Bond + Magicalized + Lemon", p);
    var curtain = p.Steps.FirstOrDefault(x => x.Kind == StepKind.Curtain);
    if (curtain != null)
    {
        var before = root.Clone();
        var after = DmgPlanner.Apply(before, curtain, first)!;
        var stopped = DmgPlanner.Interrupt(before, after, curtain);
        Check(stopped.Used.Contains("CURTAIN") && !stopped.Hand.Contains(DarkMagicalCurtain) && stopped.Mons.Count == before.Mons.Count, "a negated Curtain: card and once-per-turn spent, nothing summoned");
        var re = Plan(stopped, first);
        Print("re-plan after Ash on Curtain", re);
        Check(re.BestScore > re.StopScore && re.First != null && re.Steps.All(x => x.Kind != StepKind.Curtain), "the bot keeps playing with the rest (no second Curtain this turn)");
    }
    else Check(false, "the line uses Curtain");
}

// ---------------------------------------------------------------- 3
Console.WriteLine("\n3. Droll & Lock Bird (searches locked)");
{
    var s = Build(new[] { BerryMagicianGirl, MagiciansSouls, BondTeacherStudent, DarkMagicalCurtain, KiwiMagicianGirl });
    s.SearchLocked = true;
    var p = Plan(s, first);
    Print("searches locked", p);
    Check(!p.Steps.Any(x => x.Kind is StepKind.LemonSearch || (x.Kind == StepKind.NormalSummon && x.Y != 0) || (x.Kind == StepKind.Curtain && x.Y != 0)), "no search is planned while Droll is active");
    Check(Has(p, StepKind.SoulsHand) && Has(p, StepKind.Bond), "the non-search core (Souls -> DM, Bond -> DMG) still runs");
}

// ---------------------------------------------------------------- 4
Console.WriteLine("\n4. Likely hand traps change the first step; an empty hand does not");
{
    (PlanStep? Plain, LineAssessment<Sim, PlanStep>? Robust) Choose(int[] hand, Dictionary<InterruptionKind, double> chances)
    {
        var ctx = first;
        var plan = Plan(Build(hand), ctx);
        var lines = plan.Candidates.Take(6).Select(c => new PlannedLine<Sim, PlanStep>(c.Steps, c.States, c.Value)).ToList();
        if (chances.Count == 0 || lines.Count < 2)
            return (plan.First, null);
        return (plan.First, RobustLineSelector.Rank(new DmgRobustAdapter(ctx, 500), lines, chances)[0]);
    }
    var ash = new Dictionary<InterruptionKind, double> { [InterruptionKind.DeckAccess] = 0.55 };

    var girls = new[] { LemonMagicianGirl, BerryMagicianGirl, DarkMagicalCurtain, DarkMagicianId, MagicianNavigation };
    var (plain, robust) = Choose(girls, ash);
    Console.WriteLine($"   plain: {plain?.Describe()} | Ash likely: {robust?.Describe(x => x.Describe())}");
    Check(plain?.Card == LemonMagicianGirl && robust?.Line.Steps[0].Card == BerryMagicianGirl && robust.Line.Steps[0].Y != 0,
        "Ash likely: open with Berry's search (bait) instead of Lemon, so Curtain's Deck summon + search resolves later");

    var talisman = new[] { DarkMagicalCurtain, MagiciansSouls, BondTeacherStudent, DarkMagicTalisman, KiwiMagicianGirl };
    (plain, robust) = Choose(talisman, ash);
    Console.WriteLine($"   plain: {plain?.Describe()} | Ash likely: {robust?.Describe(x => x.Describe())}");
    Check(plain?.Kind != StepKind.SetTalisman && robust?.Line.Steps[0].Kind == StepKind.SetTalisman,
        "Ash likely + Talisman in hand: Set Talisman first (it negates Ash on Curtain by revealing a Spellcaster)");

    var (calm, none) = Choose(girls, new Dictionary<InterruptionKind, double>());
    var empty = new OpponentModel();
    empty.Observe(Matchup.Unknown, 0, 0, Array.Empty<int>());
    Check(empty.ChanceAny() == 0 && none == null && calm?.Card == LemonMagicianGirl, "opponent with no cards in hand: no interruption assumed, the plain opening stands");
}

// ---------------------------------------------------------------- 5
Console.WriteLine("\n5. Exosister: face-up Elis / Martha, Karmael, Dimension Shifter");
{
    var hand = new[] { MagicalizedFusion, ChocolateMagicianGirl, DarkMagicExpanded, BerryMagicianGirl, PharaohsServant };
    var calm = Build(hand, grave: new[] { DarkMagicianId, MagiciansSouls, KiwiMagicianGirl }, opp: new[] { Opp(GoldLeo, 4, atk: 1500) });
    var exo = Build(hand, grave: new[] { DarkMagicianId, MagiciansSouls, KiwiMagicianGirl }, opp: new[] { Opp(Elis, 6.5, atk: 800, exo: true), Opp(Martha, 6.5, atk: 1800, exo: true) });
    var p1 = Plan(calm, second);
    var p2 = Plan(exo, second);
    Print("GY ready, no Exosister", p1);
    Print("GY ready, Elis + Martha face-up", p2);
    Check(p2.Final!.ExoProvoked <= p1.Final!.ExoProvoked + 2 && (p2.Final.ExoProvoked == 0 || p2.BestScore - p2.StopScore > 3.5),
        $"each card moved out of our GY costs the Exosister penalty: only done when it still pays (provoked {p2.Final.ExoProvoked})");

    var karmael = Build(new[] { MagicalizedFusion, DarkMagicExpanded, BondTeacherStudent }, grave: new[] { DarkMagicianId, DarkMagicianGirl, MagiciansSouls },
        mons: new[] { DarkMagicianId }, opp: new[] { Opp(Karmael, 7.5, atk: 1800) });
    karmael.KarmaelReady = 1;
    var p3 = Plan(karmael, second);
    Print("Karmael ready, DME in hand", p3);
    int dme = IndexOf(p3, StepKind.Expanded), fusion = IndexOf(p3, StepKind.Magicalized);
    Check(fusion < 0 || (dme >= 0 && dme < fusion) || p3.Steps.Take(fusion).Any(x => DmgPlanner.Importance(x) >= 3),
        "Magicalized Fusion is never the first thing Karmael sees: Dark Magic Expanded shields it, or a bait goes first");

    var shifted = Build(new[] { MagiciansSouls, MagicalizedFusion, BondTeacherStudent }, grave: new[] { DarkMagicianGirl });
    shifted.GyToBanish = true;
    var p4 = Plan(shifted, first);
    Print("Dimension Shifter resolved (sent cards are banished)", p4);
    Check(!Has(p4, StepKind.SoulsHand, x => x.Y != 0), "Souls never tries the 'to GY + revive' mode under Dimension Shifter");
}

// ---------------------------------------------------------------- 5b
Console.WriteLine("\n5b. The user's Genesys Exosister list (3 Dimension Shifter, 3 Forbidden Chalice)");
{
    var m = new OpponentModel(OpponentProfiles.ForGenesys);
    m.Observe(Matchup.Exosister, 5, 0, Array.Empty<int>());
    double ds = m.Chance(InterruptionKind.GyEffect);
    Console.WriteLine("   " + m.Explain());
    Check(m.Profile == OpponentProfiles.ExosisterGenesys && m.Remaining(91800273) == 3 && ds > 0.3, $"Genesys profile: 3 Dimension Shifter live, GY-effect chance {ds:0.00} with 5 cards in their hand");
    m.Unusable = id => id == 91800273; // their GY now holds a card
    Check(m.Chance(InterruptionKind.GyEffect) == 0, "Dimension Shifter needs their GY empty: with a card there it is not expected");
    m.Unusable = null;
    m.Observe(Matchup.Exosister, 5, 0, new[] { 91800273 });
    Check(m.Remaining(91800273) == 2, "a Dimension Shifter already seen is not counted again");

    var hand = new[] { MagiciansSouls, PharaohsServant, BondTeacherStudent, ChocolateMagicianGirl, DarkMagicalCircle };
    var plan = Plan(Build(hand), first);
    var fresh = new OpponentModel(OpponentProfiles.ForGenesys);
    fresh.Observe(Matchup.Exosister, 5, 0, Array.Empty<int>());
    var lines = plan.Candidates.Take(6).Select(c => new PlannedLine<Sim, PlanStep>(c.Steps, c.States, c.Value)).ToList();
    var rankedShifter = RobustLineSelector.Rank(new DmgRobustAdapter(first, 500), lines, fresh.Chances());
    var robust = rankedShifter[0];
    Console.WriteLine($"   plain: {plan.First?.Describe()} | Shifter likely: {robust.Describe(x => x.Describe())}");
    Check(plan.First?.Kind == StepKind.SoulsHand && plan.First.Y != 0 && (robust.Line.Steps[0].Tags & StepTags.GyEffect) == 0,
        "Dimension Shifter likely: open with a play that does not need the GY (Pharaoh's Servant) before Souls' revive");
}

// ---------------------------------------------------------------- 6
Console.WriteLine("\n6. Magicalized Fusion interrupted / materials banished");
{
    var root = Build(new[] { MagicalizedFusion, Polymerization, DarkMagicianGirl, LemonMagicianGirl }, grave: new[] { DarkMagicianId, MagiciansSouls }, opp: new[] { Opp(0, 4, monster: false, faceUp: false) });
    var p = Plan(root, second);
    Print("Magicalized ready", p);
    var mf = p.Steps.FirstOrDefault(x => x.Kind == StepKind.Magicalized);
    Check(mf != null, "Magicalized Fusion is planned from the GY materials");
    if (mf != null)
    {
        var before = root.Clone();
        foreach (var st in p.Steps.TakeWhile(x => x != mf)) before = DmgPlanner.Apply(before, st, second)!;
        var after = DmgPlanner.Apply(before, mf, second)!;
        var stopped = DmgPlanner.Interrupt(before, after, mf);
        Check(stopped.Used.Contains("MAGIF") && stopped.Grave.Contains(MagicalizedFusion) && stopped.Mons.Count(m => m.Id == TheDarkMagicians) == before.Mons.Count(m => m.Id == TheDarkMagicians) &&
            mf.Materials.Where(m => m > 0).All(m => stopped.Grave.Contains(m)), "negated Magicalized: Spell spent, materials stay in the GY, no new Fusion");
        var re = Plan(stopped, second);
        Print("re-plan after the negation", re);
        Check(re.Steps.All(x => x.Kind != StepKind.Magicalized), "no second Magicalized Fusion that turn");
    }
    var banished = Build(new[] { MagicalizedFusion, BerryMagicianGirl }, grave: new[] { MagiciansSouls }, banished: new[] { DarkMagicianId });
    var pb = Plan(banished, second);
    Print("materials banished (DM gone, only Souls in GY)", pb);
    Check(!Has(pb, StepKind.Magicalized, x => x.Materials.All(m => m > 0)), "no Magicalized Fusion from a GY that lost its DM");
}

// ---------------------------------------------------------------- 7
Console.WriteLine("\n7. Quintet Magician: with and without 5 different names");
{
    var board = new[] { Opp(Karmael, 7, atk: 1800), Opp(0, 4.5, monster: false, faceUp: false), Opp(0, 4.5, monster: false, faceUp: false), Opp(Elis, 5, atk: 800) };
    var five = Build(new[] { MagicalizedFusion }, grave: new[] { DarkMagicianId, DarkMagicianGirl, MagiciansSouls, KiwiMagicianGirl, ChocolateMagicianGirl }, opp: board);
    var p = Plan(five, second);
    Print("5 names in GY, 4 opponent cards", p);
    Check(Has(p, StepKind.Magicalized, x => x.X == QuintetMagician), "Quintet is summoned with 5 different names to destroy their board");
    Check(p.Final!.Opp.Count == 0, "their field is cleared");

    var four = Build(new[] { MagicalizedFusion }, grave: new[] { DarkMagicianId, PharaohsServant, MagiciansSouls, KiwiMagicianGirl, ChocolateMagicianGirl }, opp: board);
    var p2 = Plan(four, second);
    Print("DM + Pharaoh's Servant share a name: only 4 names", p2);
    Check(!Has(p2, StepKind.Magicalized, x => x.X == QuintetMagician), "no Quintet (its destruction would not apply)");
    Check(Has(p2, StepKind.Magicalized, x => x.X == TheDarkMagicians), "The Dark Magicians instead");

    var immune = Build(new[] { MagicalizedFusion }, grave: new[] { DarkMagicianId, DarkMagicianGirl, MagiciansSouls, KiwiMagicianGirl, ChocolateMagicianGirl },
        opp: new[] { Opp(LeoDancer, 9, atk: 3500, immune: true, untargetable: true) });
    var p3 = Plan(immune, second);
    Print("only Lunalight Leo Dancer (cannot be destroyed by effects)", p3);
    Check(p3.Final!.Opp.Any(o => o.Id == LeoDancer), "the planner knows Quintet cannot destroy Leo Dancer");
}

// ---------------------------------------------------------------- 8
Console.WriteLine("\n8. Lunalight and recovery after losing the field");
{
    var luna = Build(new[] { DarkBurningAttack, BondTeacherStudent, MagiciansSouls, DarkMagicalCircle }, opp: new[] { Opp(LeoDancer, 9, atk: 3500, immune: true, untargetable: true), Opp(GoldLeo, 6, atk: 1500), Opp(0, 4, monster: false, faceUp: false) }, oppHand: 2);
    var p = Plan(luna, second);
    Print("Lunalight board: Leo Dancer + Gold Leo + set card", p);
    Check(p.Final!.Opp.All(o => o.Id != GoldLeo), "the destroyable Lunalight is removed (DBA / Circle) while Leo Dancer's protection is respected");

    var empty = Build(new[] { Magikuriboh, MagiciansSouls, MagicalizedFusion }, grave: new[] { DarkMagicianId, DarkMagicianGirl, TheDarkMagicians, KiwiMagicianGirl }, opp: new[] { Opp(LeoDancer, 9, atk: 3500, immune: true, untargetable: true) }, oppHand: 1);
    var pr = Plan(empty, second);
    Print("field lost, GY stocked", pr);
    Check(pr.Final!.Mons.Count >= 2 && pr.BestScore > pr.StopScore + 3, "the GY and Souls rebuild a board");
}

// ---------------------------------------------------------------- 8b
Console.WriteLine("\n8b. Lethal on board (live finding, 2026-11-17): attack, do not extend");
{
    OppCard Atk(int id, int atk, double value) { var o = Opp(id, value, atk: atk, exo: true); o.Def = 800; return o; }
    var s = Build(new[] { MagiciansSouls, DarkMagicianGirl, LemonMagicianGirl, MagicianNavigation }, mons: new[] { DarkMagicianId, DarkMagicianGirl, AppleMagicianGirl },
        opp: new[] { Atk(Martha, 1600, 6.5), Atk(Elis, 500, 6.5) }, oppHand: 3, sets: new[] { DarkBurningAttack, DarkMagicTalisman });
    s.OppLp = 2300;
    var p = Plan(s, second);
    Print("DM + DMG + Apple vs Martha 1600 / Elis 500, 2300 LP", p);
    Check(DmgPlanner.IsLethal(s, second) && p.Steps.Count == 0, "the board already wins in battle: no card is spent first (each activation is a window for them)");

    s.OppLp = 5000;
    var p2 = Plan(s, second);
    Print("same board, 5000 LP", p2);
    Check(p2.Steps.Count > 0 && DmgPlanner.IsLethal(p2.Final!, second), "not lethal yet: the bot builds until the Battle Phase wins");
    Check(p2.Steps.Count == 1 && p2.Steps[0].Kind == StepKind.BurningAttack && p2.Final!.ExoProvoked == 0,
        "shortest safe lethal: Dark Burning Attack clears both Exosisters (no card leaves our GY in front of them)");
}

// ---------------------------------------------------------------- 8c
Console.WriteLine("\n8c. User's duel (2026-11-17 18:44): empty field vs Magnifica, and a hand with no legal play");
{
    var magnifica = Opp(59242457, 9, atk: 2800);
    var s = Build(new[] { DarkMagicTalisman, ChocolateMagicianGirl }, grave: new[] { DarkMagicianGirl, DarkMagicianId },
        opp: new[] { magnifica, Opp(52335937, 6, monster: false), Opp(0, 4, monster: false, faceUp: false) }, oppHand: 0,
        sets: new[] { DarkBurningAttack, DarkMagicTalisman });
    s.Spells.Add(new SimSpell { Id = DarkMagicalCircle, FaceUp = true });
    s.MyLp = 3300;
    var p = Plan(s, second);
    Print("turn 4: 3300 LP, Magnifica (2 attacks of 2800) in front of an empty field", p);
    Check(DmgPlanner.DangerPenalty(s, second) >= 25, "keeping the hand loses to Magnifica's two attacks next turn");
    Check(p.Steps.Count > 0 && DmgPlanner.DangerPenalty(p.Final!, second) < 25, $"the bot puts a blocker on the field and survives ({p.First?.Describe()})");

    var brick = Build(new[] { DarkMagicianId, Polymerization, MagicalizedFusion, DarkBurningAttack, BondTeacherStudent });
    var pb = Plan(brick, first);
    Print("turn 1: DM + Poly + Magicalized + DBA + Bond", pb);
    Check(pb.Steps.Count == 0, "no legal useful play (DM needs 2 Tributes, Bond needs a DM, no Fusion materials): passing is correct");
}

// ---------------------------------------------------------------- 9
Console.WriteLine("\n9. Hidden information");
{
    var mask = typeof(DmgBotBrain).GetMethod("Mask", BindingFlags.NonPublic | BindingFlags.Static)!;
    var faceDown = new DynamicCard { ID = 10045474, Position = (byte)CardPosition.FaceDownDefence, Type = 4 };
    var masked = (DynamicCard)mask.Invoke(null, new object[] { faceDown })!;
    Check(masked.ID == 0 && masked.Type == 0, "a face-down opponent card reaches the planner with no identity");
    var src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../BotTest/Game/AI/Bots/MasterDuel/DarkMagicianGirls/DmgBotBrain.cs"));
    Check(!src.Contains("EnemySide.Hand?.Select") && !src.Contains("EnemySide.Deck") && src.Contains("OppHandCount = info.EnemySide.Hand?.Length"), "the brain only reads the size of their hand, never its cards or their Deck");
}

// ---------------------------------------------------------------- 10
Console.WriteLine("\n10. Stale labels in a Deck prompt (live duels of 2026-11-20)");
{
    DynamicCard InDeck(int id) => new() { ID = id, CurrentCoordinates = new CardCoordinate { Location = 0x01 } };
    DynamicCard[] List(params int[] ids) => ids.Select(InDeck).ToArray();
    DynamicCard[]? Fix(DynamicCard[] offered, params int[] legal) => BotTest.Game.AI.Brains.DeckPromptOrder.Repair(offered, legal, Traps.Contains);

    // 12:03: nine options, the first eight are the Special Summon prompt's. Replay: index 0 added Talisman; index 8 was labelled right.
    var nine = Fix(List(MagiciansSouls, MagiciansSouls, DarkMagicianGirl, PharaohsServant, PharaohsServant, DarkMagicianId, DarkMagicianId, DarkMagicianId, DarkMagicExpanded),
        BondTeacherStudent, BondTeacherStudent, BondTeacherStudent, DarkMagicalCircle, DarkMagicExpanded, DarkMagicExpanded, DarkMagicTalisman, DarkMagicTalisman, MagicianNavigation);
    Check(nine != null && nine[0].ID == DarkMagicTalisman && nine[8].ID == DarkMagicExpanded, "12:03 prompt: index 0 is Talisman (replay), index 8 is Expanded (correct label)");
    Check(nine != null && Array.FindIndex(nine, c => c.ID == BondTeacherStudent) == 3, "the planned Bond is found (index 3)");
    // 14:32: Circle used, one Bond Set. Replay: index 1 added Talisman.
    var seven = Fix(List(DarkMagicalCurtain, MagiciansSouls, DarkMagicianGirl, PharaohsServant, DarkMagicianId, DarkMagicianId, DarkMagicianId),
        BondTeacherStudent, BondTeacherStudent, DarkMagicExpanded, DarkMagicExpanded, DarkMagicTalisman, DarkMagicTalisman, MagicianNavigation);
    Check(seven != null && seven[1].ID == DarkMagicTalisman, "14:32 prompt: index 1 is Talisman (replay)");
    var duplicate = Fix(List(DarkMagicExpanded, DarkMagicExpanded, DarkMagicTalisman), DarkMagicExpanded, DarkMagicTalisman, DarkMagicTalisman);
    Check(duplicate?.Count(c => c.ID == DarkMagicTalisman) == 2, "stale labels with legal IDs but wrong multiplicities are repaired");
    var bond = Fix(List(DarkMagicianGirl), DarkBurningAttack);
    Check(bond != null && bond[0].ID == DarkBurningAttack, "13:42 Bond Set: the only option is Dark Burning Attack (replay)");
    Check(Fix(List(DarkMagicExpanded, DarkMagicTalisman), DarkMagicTalisman, DarkMagicExpanded) == null, "correct labels are left alone");
    Check(Fix(List(MagiciansSouls, MagiciansSouls), DarkMagicTalisman) == null, "option count differs from the legal cards: not repaired");
    Check(Fix(new[] { new DynamicCard { ID = MagiciansSouls, CurrentCoordinates = new CardCoordinate { Location = 0x10 } } }, DarkMagicTalisman) == null, "a prompt that is not the Deck is left alone");
}

// Client replay 26_12_17-23_13_22, turn 2. Karmael is face-up.
{
    var root = Build(new[] { LemonMagicianGirl, DarkMagicTalisman, DarkMagicianGirl, DarkMagicianGirl, BondTeacherStudent, Magikuriboh },
        opp: new[] { Opp(Karmael, 8, atk: 2600) }, oppHand: 3);
    root.KarmaelReady = 1;
    var plan = Plan(root, second);
    Check(Has(plan, StepKind.SetTalisman) && Has(plan, StepKind.NormalSummon, s => s.Card == LemonMagicianGirl),
        "23:13 replay: keep Lemon face-up to redirect into DMG and set Talisman");
    Check(!Has(plan, StepKind.Bond), "no Bond without Dark Magician on the field");
}
Console.WriteLine("11. Losing positions reconstructed from the Omega client replays");
{
    // 26_11_20-15_02_33: Lovely came down during our turn. The set Magikuriboh
    // died to a 2400 attacker, then the direct 2900 hit had no response.
    var s = Build(new[] { Magikuriboh, DarkMagicianId, BondTeacherStudent, BondTeacherStudent, BondTeacherStudent },
        opp: new[] { Opp(29401950, 8, atk: 2900) });
    Check(!Has(Plan(s, first), StepKind.SetMonster), "15:02: retain Magikuriboh for a survivable hit with Bond in hand");
    s.MyLp = 2900;
    Check(Has(Plan(s, first), StepKind.SetMonster), "do block when the first hit would kill before Magikuriboh can respond");
    // 26_12_17-23_13_22, turn four: the lone Magikuriboh was set and banished before battle.
    var t4 = Build(new[] { DarkMagicianGirl, DarkMagicianGirl, BondTeacherStudent, Magikuriboh, GreaterPolymerization },
        opp: new[] { Opp(Karmael, 8, atk: 2600) });
    Check(!Has(Plan(t4, second), StepKind.SetMonster), "23:13 T4: retain the hand effect, not a vulnerable set monster");
    // 26_11_20-14_08_20: Lemon set with DMG available. 26_11_20-14_16_31: Apple set after Domain negated Poly.
    var lemon = Build(new[] { LemonMagicianGirl, DarkMagicianGirl, BondTeacherStudent, BondTeacherStudent },
        opp: new[] { Opp(1, 6, atk: 1600), Opp(2, 8, atk: 2900) });
    Check(Has(Plan(lemon, second), StepKind.NormalSummon, x => x.Card == LemonMagicianGirl), "14:08: Lemon can redirect an attack to DMG");
    var apple = Build(new[] { AppleMagicianGirl, KiwiMagicianGirl, GreaterPolymerization, DarkMagicianGirl },
        opp: new[] { Opp(1, 8, atk: 2900), Opp(2, 7, atk: 2400) });
    Check(Has(Plan(apple, second), StepKind.NormalSummon, x => x.Card == AppleMagicianGirl), "14:16: Apple can summon level-five Kiwi after Polymerization was stopped");
    apple.Hand.Remove(KiwiMagicianGirl);
    Check(Has(Plan(apple, second), StepKind.SetMonster), "Apple cannot redirect into level-six DMG");
    // 26_11_20-14_41_02: the bot declined a draw and left Chocolate without a revival target.
    var choco = Build(new[] { LemonMagicianGirl, Magikuriboh }, mons: new[] { ChocolateMagicianGirl, PharaohsServant });
    choco.NormalSummonUsed = true;
    var draw = Plan(choco, first);
    Check(draw.First?.Kind == StepKind.ChocolateDraw && draw.BestScore > draw.StopScore + 0.2,
        "14:41: cycle Lemon to enable Chocolate's battle trigger above the live continue margin");
    // 26_11_20-14_55_59: Dimension Shifter resolved before the first main phase.
    var shifted = Build(new[] { MagiciansSouls, GreaterPolymerization, LemonMagicianGirl, Magikuriboh, DarkMagicalCurtain });
    shifted.GyToBanish = true;
    Check(!DmgPlanner.Steps(shifted, first).Any(x => x.Kind == StepKind.SoulsHand), "14:55: Souls cannot pay its send-to-GY cost under Shifter");
    shifted.Mons.Add(new SimMon { Id = MagiciansSouls });
    Check(!DmgPlanner.Steps(shifted, first).Any(x => x.Kind == StepKind.SoulsDraw), "Souls cannot send spells to the GY for a draw under Shifter");
}

{
    // 26_11_20-14_59_42: two Magikuriboh, both unusable on the next turn under Shifter.
    var spare = Build(new[] { Magikuriboh, KiwiMagicianGirl, BondTeacherStudent, Magikuriboh, DarkMagicTalisman });
    spare.GyToBanish = true;
    var p = Plan(spare, first);
    Check(Has(p, StepKind.SetMonster, x => x.Card == Magikuriboh) && p.Final!.Hand.Contains(Magikuriboh),
        "14:59: use the spare copy to block under Shifter while retaining one for next turn");
    var window = new BotTest.Game.AI.Brains.ShifterWindow();
    window.Observe(1, 1, 0, true);
    window.Observe(2, 1, 0, false);
    Check(window.Active(2), "Shifter persists through the following turn");
    window.Observe(3, 1, 0, false);
    Check(!window.Active(3), "14:55 T3: the same Shifter in the GY does not renew the lock");
    window.Reset();
    window.Observe(1, 0, 1, false);
    window.Observe(2, 1, 0, false);
    Check(!window.Active(2), "a Shifter summoned by Curtain and sent from the field is not a hand activation");

    // 26_11_20-14_41_02: DMG (2300) was summoned in attack against 3000 then 3300, losing 700 + 1000 LP.
    Check(DmgBotBrain.PreferDefense(DarkMagicianGirl, 2300, 3000, true) &&
          DmgBotBrain.PreferDefense(DarkMagicianGirl, 2300, 3300, true), "14:41: avoid both damage margins on the opponent's turn");
    Check(!DmgBotBrain.PreferDefense(DarkMagicianId, 2500, 2400, true), "a stronger rescue can punish their attack");
    Check(DmgBotBrain.RescueValue(DarkMagicianId, 1, true, false) > DmgBotBrain.RescueValue(DarkMagicianGirl, 1, true, false),
        "prefer Dark Magician when Circle or Bond is live");
    Check(DmgBotBrain.RescueValue(DarkMagicianGirl, 1, false, true) > DmgBotBrain.RescueValue(DarkMagicianId, 1, false, true),
        "prefer DMG when Dark Burning Attack needs her");
    var attackers = new[] { Opp(1, 6, atk: 2400), Opp(2, 7, atk: 2900) };
    var blocked = Build(Array.Empty<int>(), opp: attackers);
    blocked.Mons.Add(new SimMon { Id = Magikuriboh, FaceUp = false, AttackPos = false });
    blocked.MyLp = 2900;
    Check(DmgPlanner.DangerPenalty(blocked, first) == 25, "15:02: smaller attacker clears the set and leaves 2900 direct damage");
    blocked.Mons.Clear();
    blocked.Mons.Add(new SimMon { Id = DarkMagicianId });
    Check(Math.Abs(DmgPlanner.DangerPenalty(blocked, first) - 1.68) < 0.001, "2900 clears 2500 before 2400 goes direct: 2800, not lethal at 2900");
    blocked.MyLp = 2800;
    Check(DmgPlanner.DangerPenalty(blocked, first) == 25, "reordered attacks are lethal at exactly 2800");
}

{
    Check(!DmgBotBrain.SetForOpponent(MagicianNavigation, false, false) &&
        DmgBotBrain.SetForOpponent(MagicianNavigation, true, false), "19:47 / 22:48: Navigation requires a real DM in hand");
    Check(!DmgBotBrain.SetForOpponent(DarkMagicExpanded, false, true), "15:06: keep the second Expanded in hand");
    Check(DmgBotBrain.SavesBattle(2500, 2600, 1000, true, 8000), "Expanded can turn a 100 ATK deficit into a winning battle");
    Check(!DmgBotBrain.SavesBattle(2000, 3300, 1000, true, 8000) && DmgBotBrain.SavesBattle(2000, 3300, 1000, true, 500),
        "save a losing pump unless the reduction prevents lethal damage");
    Check(DmgBotBrain.SavesBattle(1700, 2300, 600, false, 8000) && !DmgBotBrain.SavesBattle(1700, 2300, 600, true, 8000),
        "Kiwi saves a defender on equal DEF but an equal-ATK trade still loses it");
    var whiteForest = Build(new[] { MagicianNavigation, DarkMagicianGirl, AppleMagicianGirl, DarkBurningAttack, DarkMagicTalisman, LemonMagicianGirl },
        opp: new[] { Opp(1, 7, atk: 2500), Opp(2, 7, atk: 2500) });
    Check(Has(Plan(whiteForest, second), StepKind.NormalSummon, x => x.Card == LemonMagicianGirl),
        "22:48: prefer Lemon with a 2000 ATK redirect to Apple with only Lemon as a target");
}


{
    var setup = Build(new[] { DarkMagicianId, MagicianNavigation });
    setup.Spells.Add(new SimSpell { Id = DarkMagicalCircle, FaceUp = true });
    Check(DmgPlanner.Evaluate(setup, first) > DmgPlanner.Evaluate(setup, new PlanContext()) + 1,
        "first turn reserves Circle plus a live Navigation");
    setup.Hand.Remove(DarkMagicianId);
    Check(Math.Abs(DmgPlanner.Evaluate(setup, first) - DmgPlanner.Evaluate(setup, new PlanContext())) < 0.001,
        "Navigation without DM is not a live interruption");
}

Console.WriteLine(failures == 0 ? "\nAll scenario checks passed." : $"\n{failures} scenario check(s) FAILED.");
return failures == 0 ? 0 : 1;
