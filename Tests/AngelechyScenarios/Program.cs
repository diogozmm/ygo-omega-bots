using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using System.IO.Compression;
using BotTest.Decks;
using BotTest.Game.AI.Bots.MasterDuel.Angelechy;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using BotTest.Web;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

// Offline scenarios for the Angelechy planner (Advanced + Genesys). They build public states by hand and
// check the line the planner picks. They do not talk to Omega: the live checks are in the README steps.
//   DOTNET_ROLL_FORWARD=Major dotnet run --project Tests/AngelechyScenarios

const int Martha = 37343995, Elis = 16474916, Mikailis = 42741437;
int failures = 0;

void Check(bool ok, string what)
{
    Console.WriteLine($"   {(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}

Sim Build(AngelechyVariant v, int[] hand, int[]? grave = null, int[]? placed = null, int field = 0, SimMonster[]? mons = null,
    OppTarget[]? opp = null, string[]? used = null, int[]? banished = null, SimSet[]? sets = null, int oppGraveSt = 0)
{
    var sim = new Sim
    {
        Hand = hand.ToList(), Grave = (grave ?? Array.Empty<int>()).ToList(), Placed = (placed ?? Array.Empty<int>()).ToList(),
        Banished = (banished ?? Array.Empty<int>()).ToList(), Field = field, Mons = (mons ?? Array.Empty<SimMonster>()).ToList(),
        Opp = (opp ?? Array.Empty<OppTarget>()).ToList(), Used = new HashSet<string>(used ?? Array.Empty<string>()),
        Sets = (sets ?? Array.Empty<SimSet>()).ToList(), OppGraveSpellTraps = oppGraveSt
    };
    foreach (var pair in v.MainDeck)
    {
        int known = sim.Hand.Count(x => x == pair.Key) + sim.Grave.Count(x => x == pair.Key) + sim.Banished.Count(x => x == pair.Key) +
            (sim.Field == pair.Key ? 1 : 0) + sim.Sets.Count(x => x.Id == pair.Key) + sim.Mons.Count(m => m.Id == pair.Key);
        sim.Deck[pair.Key] = Math.Max(0, pair.Value - known);
    }
    foreach (var pair in v.ExtraDeck)
        sim.Extra[pair.Key] = Math.Max(0, pair.Value - sim.Placed.Count(x => x == pair.Key) - sim.Mons.Count(m => m.Id == pair.Key) - sim.Grave.Count(x => x == pair.Key));
    var taken = sim.Opp.Where(o => o.Monster && !o.Emz).Select(o => 4 - o.Column).ToHashSet();
    sim.OppFreeZones = Enumerable.Range(0, 5).Where(z => !taken.Contains(z)).ToList();
    if (v.DynamicExosisterModel)
    {
        sim.DynamicExo = true;
        sim.ExoTransformCost = 2.5 - (sim.Hand.Contains(GhostOgre) ? 0.8 : 0) - (sim.Sets.Any(x => x.Id == Verdict && x.Ready) ? 0.5 : 0);
    }
    foreach (var m in sim.Mons.Where(m => m.Seq < 0).ToList())
    {
        sim.Mons.Remove(m);
        sim.PlaceMonster(m);
    }
    return sim;
}

PlanResult Plan(Sim sim, Matchup matchup = Matchup.Unknown, bool canAttack = false, double advancedExoPenalty = 0, bool opponentTurn = false) =>
    AngelechyPlanner.Plan(sim, new PlanContext { Matchup = matchup, CanAttackAfter = canAttack, OpponentTurn = opponentTurn, ExosisterGyPenalty = advancedExoPenalty });

string Show(PlanResult plan) => plan.Steps.Count == 0 ? "(stop)" : string.Join("\n        -> ", plan.Steps.Select(s => s.Describe()));

void Print(string title, PlanResult plan)
{
    Console.WriteLine($"  {title}: stop {plan.StopScore:0.0} vs line {plan.BestScore:0.0} ({plan.Nodes} nodes)\n        -> {Show(plan)}");
    if (plan.Final != null)
        Console.WriteLine($"        final: pieces [{string.Join(", ", plan.Final.Placed.Select(PlanStep.Short))}], monsters [{string.Join(", ", plan.Final.Mons.Select(m => PlanStep.Short(m.Id)))}], " +
            $"hand [{string.Join(", ", plan.Final.Hand.Select(PlanStep.Short))}], opp targets left {plan.Final.Opp.Count(o => o.Value > 0)}, Exosister Xyz provoked {plan.Final.ExoTransforms}");
}

int Index(PlanResult plan, Func<PlanStep, bool> match) => plan.Steps.FindIndex(s => match(s));

var adv = AngelechyVariant.Advanced;
var gen = AngelechyVariant.Genesys;

// ---------------------------------------------------------------- 0. Registration and decklist
Console.WriteLine("0. Registration / decklist");
{
    var defs = DeckCatalog.Definitions.Where(d => d.DeckName.StartsWith("Angelechy")).Select(d => d.DeckName).ToList();
    Check(defs.Contains("Angelechy") && defs.Contains("Angelechy Genesys"), $"selector lists both: {string.Join(" | ", defs)}");

    var raw = BotTest.Decks.DeckHash.Inflate(DeckManager.GetDeckHash(MasterDuelDeck.AngelechyGenesys));
    int meCount = raw[0], sideCount = raw[1];
    var ids = Enumerable.Range(0, meCount + sideCount + 1).Select(i => BitConverter.ToInt32(raw, 2 + i * 4)).ToList();
    var mainExtra = ids.Take(meCount).ToList();
    int main = mainExtra.Count(id => gen.MainDeck.ContainsKey(id)), extra = mainExtra.Count(id => gen.ExtraDeck.ContainsKey(id));
    Check(main == 41 && extra == 15 && sideCount == 15, $"Genesys hash decodes to {main} Main / {extra} Extra / {sideCount} Side");
    bool countsMatch = gen.MainDeck.All(p => mainExtra.Count(id => id == p.Key) == p.Value) && gen.ExtraDeck.All(p => mainExtra.Count(id => id == p.Key) == p.Value);
    Check(countsMatch, "every copy count in AngelechyVariant.Genesys matches the registered hash");
    var advRaw = BotTest.Decks.DeckHash.Inflate(DeckManager.GetDeckHash(MasterDuelDeck.Angelechy));
    Check(advRaw[0] == 55 && advRaw[1] == 15, "Advanced hash untouched (55 Main+Extra / 15 Side)");
}

// ---------------------------------------------------------------- 1. Shared opening
Console.WriteLine("\n1. Shared opening (going first): Problem, Strategy Score, Opposition, Ghost Ogre, Verdict");
{
    int[] hand = { Problem, StrategyScore, Opposition, GhostOgre, Verdict };
    var a = Plan(Build(adv, hand));
    var g = Plan(Build(gen, hand));
    Print("Advanced", a);
    Print("Genesys ", g);
    Check(a.Steps.Count > 0 && a.Final!.Placed.Count >= 3, "Advanced still builds its opening (3+ pieces)");
    Check(g.Steps.Count > 0 && g.Final!.Placed.Count >= 3, "Genesys builds the same kind of board (3+ pieces)");
    Check(!a.Steps.Any(s => s.Kind is StepKind.NormalSummon or StepKind.TrapTune or StepKind.DoomedDragon or StepKind.Typhoon) &&
          !a.Steps.Any(s => s.Card is CrystronPhoenix or DoomedDragon), "Advanced line uses no Genesys-only card");
    Check(g.Final!.Hand.Contains(GhostOgre), "Genesys keeps Ghost Ogre for the opponent's turn");

    var e4 = Plan(Build(adv, new[] { Problem, OpeningToE4, AshBlossom, EffectVeiler, FoolishBurialGoods }));
    Print("Advanced, e4 hand", e4);
    Check(e4.Steps.Count > 0 && e4.Final!.Placed.Count >= 2, "Advanced e4 / Problem / Foolish opening still resolves");
}

// ---------------------------------------------------------------- 2. Genesys difference: second engine
Console.WriteLine("\n2. Genesys-only hand (no Angelechy card): Checkker, Traptantalizing Tune, Ghost Ogre, Skull Meister, Typhoon");
{
    var g = Plan(Build(gen, new[] { Checkker, TraptantalizingTune, GhostOgre, SkullMeister, Typhoon }));
    Print("Genesys", g);
    int ns = Index(g, s => s.Kind == StepKind.NormalSummon && s.Card == Checkker);
    int ign = Index(g, s => s.Kind == StepKind.ProblemIgnition);
    Check(ns >= 0 && Index(g, s => s.Kind == StepKind.PathfinderTribute) > ns, "Checkker -> Planet Pathfinder -> Problem reaches the engine");
    Check(ign > ns, "Checkker is Normal Summoned before Problem puts Enlisted on the field");
    Check(g.Final!.Placed.Count >= 2, "ends with 2+ pieces from a hand with no Angelechy card");
    Check(g.Final!.Hand.Contains(GhostOgre) && g.Final.Hand.Contains(SkullMeister), "hand traps kept");

    Console.WriteLine("\n   Both engines: Checkker + Problem + Opposition + PSY-Framegear Delta + Dominus Purge");
    var both = Plan(Build(gen, new[] { Checkker, Problem, Opposition, PsyFramegearDelta, DominusPurge }));
    Print("Genesys", both);
    int bothNs = Index(both, s => s.Kind == StepKind.NormalSummon);
    int firstMonsterOnField = Index(both, s => s.Kind is StepKind.ProblemIgnition or StepKind.Synchro or StepKind.BrilliantMoveGy);
    Check(bothNs < 0 || firstMonsterOnField < 0 || bothNs < firstMonsterOnField, "if Checkker is used, it goes before any Angelechy monster hits the field");

    Console.WriteLine("\n   Angelechy-only hand under Droll-style search lock: Opposition, Verdict, Ghost Ogre, Skull Meister, Typhoon");
    var locked = Build(gen, new[] { Opposition, Verdict, GhostOgre, SkullMeister, Typhoon });
    locked.SearchLocked = true;
    var l = Plan(locked);
    Print("Genesys, search-locked", l);
    Check(l.Steps.All(s => s.Kind is not (StepKind.StrategyScore or StepKind.PathfinderTribute or StepKind.DisturbanceGy)), "no Deck search is planned while searches are dead");
}

// ---------------------------------------------------------------- 3. Going second into interaction
Console.WriteLine("\n3. Going second vs Exosister board: Mikailis, face-up Martha, 2 set S/T; hand Problem, Opposition, Strategy Score, Typhoon, Ghost Ogre");
{
    OppTarget[] board =
    {
        new() { Value = 8.0, Atk = 2800, Monster = true, Column = 2 },                   // Exosister Mikailis
        new() { Value = 8.5, Atk = 1800, Monster = true, Column = 1, Exo = true },       // Exosister Martha (face-up)
        new() { Value = 4.5, Monster = false, Column = 2, FaceUp = false },
        new() { Value = 4.5, Monster = false, Column = 3, FaceUp = false }
    };
    var g = Plan(Build(gen, new[] { Problem, Opposition, StrategyScore, Typhoon, GhostOgre }, opp: board, oppGraveSt: 4), Matchup.Exosister, canAttack: true);
    Print("Genesys", g);
    int removeMartha = Index(g, s => s.Kind is StepKind.MonsterEffect or StepKind.Synchro or StepKind.DoomedDragon);
    int firstGy = Index(g, s => s.Kind is StepKind.VerdictGy or StepKind.DisturbanceGy or StepKind.StrategyScoreGy or StepKind.CheckkerGy or StepKind.TrapTuneGy or StepKind.BrilliantMoveGy);
    Check(g.Final!.Opp.Count(o => o.Monster) < 2, "the line removes at least one of their monsters");
    Check(firstGy < 0 || g.Final!.ExoTransforms == 0 || removeMartha >= 0, "no free Exosister Xyz without a removal in the same line");

    Console.WriteLine("\n   Re-plan after a negation: Problem's ignition was negated (Problem stays, discard spent, P_IGN used)");
    var after = Build(gen, new[] { Opposition, StrategyScore, GhostOgre }, grave: new[] { Typhoon }, field: Problem, used: new[] { "P_IGN" }, opp: board, oppGraveSt: 4);
    var r = Plan(after, Matchup.Exosister, canAttack: true);
    Print("Genesys, re-planned", r);
    Check(r.Steps.All(s => s.Kind != StepKind.ProblemIgnition), "the negated ignition is not planned again");
    Check(r.Steps.Count > 0 && r.Steps[0].Kind is StepKind.Opposition or StepKind.StrategyScore, "continues with the remaining starter (Opposition / Strategy Score)");

    Console.WriteLine("\n   Re-plan after Ghost Ogre on Checkker (Checkker destroyed, NS + its tribute spent)");
    var ogre = Build(gen, new[] { Verdict, Opposition, SkullMeister, PsyFramegearDelta }, grave: new[] { Checkker }, used: new[] { "NS", "CHK1" });
    var o2 = Plan(ogre);
    Print("Genesys, re-planned", o2);
    Check(o2.Steps.All(s => s.Kind is not (StepKind.NormalSummon or StepKind.CheckkerTribute)), "no second Normal Summon / tribute");
}

// ---------------------------------------------------------------- 4. Exosister: moving a card out of our GY
Console.WriteLine("\n4. Exosister transformation (face-up Martha on their field, Verdict in our GY)");
{
    OppTarget MarthaTarget() => new() { Value = 8.5, Atk = 1800, Monster = true, Column = 0, Exo = true };
    string[] used = { "P_IGN", "SS1", "OPP", "LDLOCK" };

    // 4a: a banisher is ready -> remove the Exosister first, then take the GY play.
    var a = Build(gen, new[] { StrategyScore }, grave: new[] { Verdict }, placed: new[] { Bastion, Shatranga }, field: Problem,
        mons: new[] { new SimMonster { Id = Destrier } }, opp: new[] { MarthaTarget() }, used: used);
    var pa = Plan(a, Matchup.Exosister);
    Print("4a banisher ready", pa);
    int banish = Index(pa, s => s.Kind == StepKind.MonsterEffect);
    int gyA = Index(pa, s => s.Kind == StepKind.VerdictGy);
    Check(banish >= 0 && (gyA < 0 || banish < gyA), "banishes Martha before moving Verdict out of the GY");
    Check(pa.Final!.ExoTransforms == 0, "no Exosister Xyz given");

    // 4b: nothing answers it (Destrier's search already used, no banisher) and the GY play is small -> hold Verdict in the GY.
    var b = Build(gen, new[] { StrategyScore }, grave: new[] { Verdict }, placed: new[] { Bastion, Shatranga }, field: Problem,
        opp: new[] { MarthaTarget() }, used: used.Concat(new[] { "BAST_T", "SHAT_T", "DEST_T" }).ToArray());
    var pb = Plan(b, Matchup.Exosister);
    Print("4b no answer", pb);
    Check(Index(pb, s => s.Kind == StepKind.VerdictGy) < 0, "defers Verdict (GY): one more piece is not worth a free Xyz");

    // 4c: the GY play reaches 5 Angelechy Monster Cards with a ready set Verdict (banish all their cards), Ogre in hand.
    var c = Build(gen, new[] { StrategyScore, GhostOgre }, grave: new[] { Verdict }, placed: new[] { Bastion, Shatranga, Destrier }, field: Problem,
        mons: new[] { new SimMonster { Id = Enlisted, Negated = true } },
        opp: new[] { MarthaTarget(), new() { Value = 8.0, Atk = 2800, Monster = true, Column = 3 }, new() { Value = 4.5, Monster = false, Column = 1, FaceUp = false } },
        used: used.Concat(new[] { "BAST_T", "SHAT_T", "DEST_T" }).ToArray(), sets: new[] { new SimSet { Id = Verdict, Ready = true } });
    var pc = Plan(c, Matchup.Exosister);
    Print("4c GY play wins the game state", pc);
    int gyC = Index(pc, s => s.Kind == StepKind.VerdictGy);
    int wipe = Index(pc, s => s.Kind == StepKind.VerdictActivate);
    Check(gyC >= 0 && wipe > gyC, "provokes the Xyz: Verdict (GY) to 5 cards, then the set Verdict banishes their whole field (Xyz included)");

    // 4d: same as 4b on the Advanced model, for reference (fixed penalty).
    var pd = Plan(Build(adv, new[] { StrategyScore }, grave: new[] { Verdict }, placed: new[] { Bastion, Shatranga }, field: Problem,
        opp: new[] { MarthaTarget() }, used: used.Concat(new[] { "BAST_T", "SHAT_T", "DEST_T" }).ToArray()), Matchup.Exosister, advancedExoPenalty: 1.8);

    // 4f: provoke-and-answer: no banisher ready, but the GY play itself leads to one (Destrier search -> Brilliant Move -> Shatranga).
    var f = Build(gen, new[] { StrategyScore }, grave: new[] { Verdict }, placed: new[] { Bastion, Shatranga }, field: Problem,
        opp: new[] { MarthaTarget() }, used: used.Concat(new[] { "BAST_T", "SHAT_T" }).ToArray());
    var pf = Plan(f, Matchup.Exosister);
    Print("4f GY play that finds its own answer", pf);
    Check(pf.Final!.ExoTransforms == 0 || pf.Final.Opp.Count(o => o.Monster && o.Value > 0) == 0, "if it provokes the Xyz, the same line removes it");
    Print("4d Advanced model (reference)", pd);

    // 4e: opponent's turn, End Phase-style check: Disturbance (GY) search with a live Exosister and no answer.
    var e = Build(gen, new[] { SkullMeister }, grave: new[] { Disturbance }, placed: new[] { Bastion, Shatranga }, field: Problem,
        opp: new[] { MarthaTarget() }, used: used);
    var pe = Plan(e, Matchup.Exosister, opponentTurn: true);
    Print("4e their turn, Disturbance (GY)", pe);
    Check(Index(pe, s => s.Kind == StepKind.DisturbanceGy) < 0, "holds Disturbance (GY) on their turn rather than feeding an Xyz for a search");
}

// ---- Shared interruption detector (BotTest/Game/AI/Brains/InterruptionTracker.cs) ----
{
    Console.WriteLine("\n== Shared interruption detector");
    const int Ash = 14558127, Impermanence = 10045474, TyphoonCard = 14883228, Droll = 94145021, Unlisted = 99999990;
    const int ExoMartha = 37343995, ExoMikailis = 42741437;
    OmegaBotWrapper.Struct.DynamicCard Card(int id, OmegaBotWrapper.Enum.CardType type, bool faceUp = true, byte seq = 0) => new()
    {
        ID = id, Type = (int)type, Position = (byte)(faceUp ? 0x1 : 0x8),
        CurrentCoordinates = new OmegaBotWrapper.Struct.CardCoordinate { Controller = 1, Sequence = seq }
    };
    var M = OmegaBotWrapper.Enum.CardType.Monster; var T = OmegaBotWrapper.Enum.CardType.Trap; var S = OmegaBotWrapper.Enum.CardType.Spell;
    BotTest.Game.AI.Brains.InterruptionObservation Obs(int turn, int hand, OmegaBotWrapper.Struct.DynamicCard[]? mons = null,
        OmegaBotWrapper.Struct.DynamicCard[]? spells = null, OmegaBotWrapper.Struct.DynamicCard[]? grave = null,
        OmegaBotWrapper.Struct.DynamicCard[]? banished = null, int[]? myHand = null, bool myTurn = true, bool newTurn = false,
        bool idle = true, bool chained = false) => new()
    {
        Turn = turn, MyTurn = myTurn, NewTurn = newTurn, AtIdle = idle, OppHandCount = hand,
        OppMonsters = mons ?? Array.Empty<OmegaBotWrapper.Struct.DynamicCard>(), OppSpells = spells ?? Array.Empty<OmegaBotWrapper.Struct.DynamicCard>(),
        OppGrave = grave ?? Array.Empty<OmegaBotWrapper.Struct.DynamicCard>(), OppBanished = banished ?? Array.Empty<OmegaBotWrapper.Struct.DynamicCard>(),
        MyHand = myHand ?? Array.Empty<int>(), OpponentChained = chained, AfterStep = "test step"
    };
    BotTest.Game.AI.Brains.InterruptionTracker New() => new(id => $"#{id}", id => IsAngelechy(id), new[] { Droll });
    var none = Array.Empty<OmegaBotWrapper.Struct.DynamicCard>();

    var t = New();
    t.Observe(Obs(3, 5));
    var ev = t.Observe(Obs(3, 4, grave: new[] { Card(Ash, M) }));
    Check(ev.Count == 1 && ev[0].CardId == Ash && ev[0].Source == BotTest.Game.AI.Brains.InterruptionSource.Hand, "hand trap from the hand (Ash): one Hand event with the card");

    t = New();
    t.Observe(Obs(3, 5, spells: new[] { Card(0, T, faceUp: false, seq: 1) }));
    ev = t.Observe(Obs(3, 5, grave: new[] { Card(Impermanence, T) }));
    Check(ev.Count == 1 && ev[0].CardId == Impermanence && ev[0].Source == BotTest.Game.AI.Brains.InterruptionSource.SetCard, "set Impermanence activated: one SetCard event");

    t = New();
    t.Observe(Obs(3, 5, spells: new[] { Card(0, T, faceUp: false, seq: 1) }));
    t.ExpectOpponentRemoval();
    ev = t.Observe(Obs(3, 5, grave: new[] { Card(Impermanence, T) }));
    Check(ev.Count == 0, "their set card destroyed by our Typhoon: not an interruption");

    t = New();
    t.Observe(Obs(3, 5, mons: new[] { Card(ExoMartha, M) }));
    ev = t.Observe(Obs(3, 5, banished: new[] { Card(ExoMartha, M) }));
    Check(ev.Count == 0, "their face-up monster banished by us: not an interruption");

    t = New();
    t.Observe(Obs(3, 5, mons: new[] { Card(Enlisted, M) }));
    ev = t.Observe(Obs(3, 5, mons: new[] { Card(Enlisted, M), Card(ExoMikailis, M, seq: 2) }));
    Check(ev.Count == 1 && ev[0].CardId == ExoMikailis && ev[0].Source == BotTest.Game.AI.Brains.InterruptionSource.Summon,
        "Exosister Xyz summoned on our turn: one Summon event; our Enlisted on their field is ignored");

    // Seen live: our Dark Magical Curtain ("each player can Special Summon") let them summon Dimension Shifter from the hand.
    const int Shifter = 91800273;
    t = New();
    t.Observe(Obs(3, 6));
    t.ExpectOpponentSummon();
    ev = t.Observe(Obs(3, 5, mons: new[] { Card(Shifter, M) }, idle: false));
    Check(ev.Count == 0 && t.TakeGrantedSummons().SequenceEqual(new[] { Shifter }), "their summon through our Curtain: not an interruption, reported as their pick");
    t.Observe(Obs(3, 5, mons: new[] { Card(Shifter, M) }));
    ev = t.Observe(Obs(3, 4, mons: new[] { Card(Shifter, M), Card(ExoMikailis, M, seq: 2) }));
    Check(ev.Count == 1 && ev[0].CardId == ExoMikailis, "back at Idle the expectation is gone: a later summon of theirs is an interruption again");
    t = New();
    t.Observe(Obs(3, 6));
    t.ExpectOpponentSummon();
    t.Observe(Obs(3, 6));
    ev = t.Observe(Obs(3, 5, mons: new[] { Card(ExoMikailis, M) }));
    Check(ev.Count == 1, "they declined the Curtain summon: the unused expectation does not hide their next summon");

    t = New();
    t.Observe(Obs(3, 5));
    ev = t.Observe(Obs(3, 4));
    Check(ev.Count == 1 && ev[0].CardId == 0 && ev[0].Source == BotTest.Game.AI.Brains.InterruptionSource.Hand, "card left their hand and is not public yet: Hand event without a card");

    t = New();
    t.Observe(Obs(3, 4, grave: new[] { Card(Unlisted, M) }));
    ev = t.Observe(Obs(3, 5, grave: new[] { Card(Unlisted, M) }));
    Check(ev.Count == 0, "their hand grows from an effect already seen (Mulcharmy draw, seen live): no new event");

    t = New();
    t.Observe(Obs(3, 5));
    ev = t.Observe(Obs(3, 4, grave: new[] { Card(Unlisted, M) }));
    Check(ev.Count == 1 && ev[0].CardId == Unlisted, "card the bots do not know: still reported");

    t = New();
    t.Observe(Obs(3, 5, chained: false));
    ev = t.Observe(Obs(3, 5, chained: true));
    Check(ev.Count == 0, "engine says they chained but nothing moved (seen live: our Seneschal resolving on their field): no event");

    t = New();
    t.Observe(Obs(2, 5, myTurn: false));
    ev = t.Observe(Obs(2, 3, grave: new[] { Card(Ash, M) }, myTurn: false));
    Check(ev.Count == 0, "their own turn: nothing is reported");

    t = New();
    t.Observe(Obs(2, 5, myTurn: false));
    ev = t.Observe(Obs(3, 5, grave: new[] { Card(Unlisted, S) }, newTurn: true));
    Check(ev.Count == 0, "first decision of our turn: their End Phase moves are not interruptions");

    t = New();
    t.Observe(Obs(4, 7, myTurn: false));
    ev = t.Observe(Obs(5, 6, grave: new[] { Card(Unlisted, M) }, newTurn: true));
    Check(ev.Count == 0, "their End Phase hand-size discard seen at our first decision (seen live): no event");

    t = New();
    t.Observe(Obs(4, 6, myTurn: false));
    ev = t.Observe(Obs(5, 5, grave: new[] { Card(Ash, M) }, newTurn: true));
    Check(ev.Count == 1 && ev[0].CardId == Ash, "a known hand trap at our first decision (Draw Phase) is still reported");

    // Live duel 2026-11-18 (Blitzclique vs Labrynth): one play must be one event.
    const int Arias = 73602965, LadyLabrynth = 81497285, AshtrasHowl = 91444835, BlackRoseMoonlight = 33698022, MechBeastToken = 37654624;
    t = New();
    t.Observe(Obs(1, 5));
    ev = t.Observe(Obs(1, 3, spells: new[] { Card(0, T, faceUp: false, seq: 1) }, grave: new[] { Card(Arias, M) }));
    Check(ev.Count == 1 && ev[0].CardId == Arias, "Arias sends itself and Sets a Trap from the hand: one event, not Arias + a hidden hand card");

    t = New();
    t.Observe(Obs(5, 1));
    ev = t.Observe(Obs(5, 0, mons: new[] { Card(LadyLabrynth, M) }));
    Check(ev.Count == 1 && ev[0].CardId == LadyLabrynth, "Lady Labrynth Special Summoned from the hand: one event");

    t = New();
    t.Observe(Obs(3, 0, mons: new[] { Card(MechBeastToken, M) }, spells: new[] { Card(0, T, faceUp: false, seq: 2) }));
    ev = t.Observe(Obs(3, 0, mons: new[] { Card(BlackRoseMoonlight, M) }, grave: new[] { Card(AshtrasHowl, T), Card(MechBeastToken, M) }));
    Check(ev.Count == 1 && ev[0].CardId == AshtrasHowl, "Ashtra's Howl Synchro Summons Black Rose Moonlight Dragon: one event (the Trap), the Synchro is its result");

    // Live duel 2026-11-18 (2nd), our turn 9: Trap Trick -> Big Welcome banished from the Deck -> the Set Big
    // Welcome activated -> Lady Labrynth summoned from the Deck. Two real activations, not four.
    const int TrapTrick = 80101899, BigWelcome = 92714517;
    t = New();
    t.Observe(Obs(9, 1, spells: new[] { Card(0, T, faceUp: false, seq: 1) }));
    ev = t.Observe(Obs(9, 1, grave: new[] { Card(TrapTrick, T) }));
    Check(ev.Count == 1 && ev[0].CardId == TrapTrick, "Trap Trick activated from the field: one event");
    ev = t.Observe(Obs(9, 1, spells: new[] { Card(0, T, faceUp: false, seq: 2) }, grave: new[] { Card(TrapTrick, T) }, banished: new[] { Card(BigWelcome, T) }));
    Check(ev.Count == 0, "Trap Trick resolving (a Big Welcome banished from the Deck, another Set): not a new interruption");
    ev = t.Observe(Obs(9, 1, grave: new[] { Card(TrapTrick, T), Card(BigWelcome, T) }, banished: new[] { Card(BigWelcome, T) }));
    Check(ev.Count == 1 && ev[0].CardId == BigWelcome, "the Set Big Welcome activated: one event");
    ev = t.Observe(Obs(9, 1, mons: new[] { Card(LadyLabrynth, M) }, grave: new[] { Card(TrapTrick, T), Card(BigWelcome, T) }, banished: new[] { Card(BigWelcome, T) }));
    Check(ev.Count == 0, "Lady Labrynth summoned from the Deck by Big Welcome: its resolution, no new event");

    t = New();
    t.Observe(Obs(3, 2));
    ev = t.Observe(Obs(3, 2, mons: new[] { Card(BlackRoseMoonlight, M) }, grave: new[] { Card(Unlisted, M) }));
    Check(ev.Count == 1 && ev[0].CardId == Unlisted, "nothing seen yet this turn, only a Deck move and a summon: one event, the Deck move");

    t = new BotTest.Game.AI.Brains.InterruptionTracker(id => $"#{id}", id => id == MechBeastToken, new[] { Droll });
    t.Observe(Obs(3, 0));
    ev = t.Observe(Obs(3, 0, mons: new[] { Card(MechBeastToken, M) }));
    Check(ev.Count == 0, "our Coulomb token placed on their field: not their summon");

    t = New();
    t.Observe(Obs(3, 5));
    ev = t.Observe(Obs(3, 4, grave: new[] { Card(Droll, M) }));
    Check(ev.Count == 1 && t.SearchLocked, "known lock card (Droll) activated: searches locked");

    t = New();
    t.Observe(Obs(3, 5, myHand: new[] { Problem, Checkker }));
    t.ExpectSearch("StrategyScore add Verdict", new[] { Problem, Checkker }, inferLock: false);
    t.Observe(Obs(3, 5, myHand: new[] { Problem, Checkker }));
    Check(!t.SearchLocked && t.FrustratedSearch != null, "Angelechy: a missing addition alone is not a lock");

    // Client 26_12_29-21_35_15: after Prosperity, Strategy Score and Opposition.
    int[] held = { GhostMourner, EffectVeiler, DrollAndLockBird, GhostOgre };
    var temporary = new SimMonster { Id = Bastion, Temp = true, Negated = true, Seq = 2 };
    var stalled = Build(adv, held, grave: new[] { PotOfProsperity, StrategyScore, Opposition, Verdict },
        placed: new[] { Castellan }, mons: new[] { temporary }, used: new[] { "SS1", "OPP", "CAST_T", "SEN_T", "LDLOCK" });
    stalled.SenOnOpp = true;
    stalled.NoDraw = true;
    stalled.Extra[Seneschal] = 0;
    foreach (var id in new[] { Legatia, Kusanagi, Destrier }) stalled.Extra[id] = Math.Max(0, stalled.Ex(id) - 1);
    var corrected = Plan(stalled);
    Print("21:35 Verdict after Opposition", corrected);
    Check(!corrected.Steps.Any(x => x.Kind == StepKind.VerdictGy && x.CostSends.Contains(Bastion)),
        "21:35 do not send temporary Bastion for Verdict");
    var onlyGift = Build(adv, held, grave: new[] { Verdict, BrilliantMove }, mons: new[] { temporary });
    Check(!Plan(onlyGift).Steps.Any(x => x.Kind is StepKind.VerdictGy or StepKind.BrilliantMoveGy),
        "no GY follow-up available from a body returning to the Extra Deck");
    var legal = Build(adv, held, grave: new[] { Verdict }, mons: new[] { temporary }, placed: new[] { Castellan });
    var replacement = AngelechyPlanner.Plan(legal, new PlanContext(), x => x.Kind == StepKind.VerdictGy);
    Check(replacement.First?.CostSends.SingleOrDefault() == Castellan && replacement.Path[1].Grave.Contains(Castellan) &&
        replacement.Path[1].Mons.Any(m => m.Temp && m.Id == Bastion), "21:35 use placed Castellan instead and keep the temporary body");
    t = New();
    legal.BanishInstead = true;
    Check(AngelechyPlanner.Plan(legal, new PlanContext(), x => x.Kind == StepKind.VerdictGy).First == null,
        "Verdict cannot complete a GY send under a banishment replacement");
    t.Observe(Obs(1, 5, myHand: held));
    t.ExpectSearch("Verdict -> Bastion -> Shatranga -> e4", held, inferLock: false);
    t.Observe(Obs(1, 5, myHand: held));
    Check(!t.SearchLocked && t.FrustratedSearch != null, "21:35 missing Shatranga trigger leaves later searches available");
    t.ExpectSearch("Terraforming", held, inferLock: false);
    t.Observe(Obs(1, 5, myHand: held.Append(Problem).ToArray()));
    Check(!t.SearchLocked && t.FrustratedSearch == null, "later addition succeeds after a failed sequence");
    t.Observe(Obs(1, 4, grave: new[] { Card(Droll, M) }));
    Check(t.SearchLocked, "a real Droll still blocks later searches");
    t.Observe(Obs(2, 4, grave: new[] { Card(Droll, M) }, newTurn: true, myTurn: false));
    Check(!t.SearchLocked, "Droll expires at the turn boundary");

    // 26_12_29-21_31_36: two discards before the first idle, then a draw after each add.
    var pressure = new AngelechySearchPressure();
    var opening = new[] { Card(42141493, M), Card(47605577, M) };
    pressure.Observe(1, true, 3, opening);
    var taxed = new PlanContext { AddPenalty = pressure.AddPenalty };
    var firstHand = Build(adv, new[] { StrategyScore, EndgameProblem, AshBlossom, StrategyScore, Terraforming });
    var route = AngelechyPlanner.Plan(firstHand, taxed);
    Print("21:31 search pressure", route);
    Check(taxed.AddPenalty > 0 && route.Final!.NonDrawAdds > 0 &&
        Math.Abs(AngelechyPlanner.Evaluate(route.Final, new PlanContext()) - route.BestScore -
            route.Final.NonDrawAdds * taxed.AddPenalty) < 0.0001,
        "21:31 searches stay available and charge once per actual non-draw add");
    Check(taxed.With(100, false).AddPenalty == taxed.AddPenalty &&
        AngelechyPlanner.Evaluate(firstHand, taxed) == AngelechyPlanner.Evaluate(firstHand, new PlanContext()),
        "robust replans preserve the penalty without charging for cards already in hand");
    pressure.Observe(2, false, 4, opening);
    Check(pressure.AddPenalty == 0, "search pressure expires even with Squeeze in the GY");
    pressure = new AngelechySearchPressure();
    pressure.Observe(1, true, 4, opening);
    Check(pressure.AddPenalty == 0, "immediate draw mode does not tax subsequent searches");
    pressure = new AngelechySearchPressure();
    pressure.Observe(1, true, 4, opening.Take(1).ToArray());
    Check(pressure.AddPenalty == 0, "summon draws alone do not penalize searches");
    opening[1].Reason = 0x40;
    pressure.Observe(1, true, 3, opening);
    Check(pressure.AddPenalty == 0, "sending Squeeze by effect is not activating it");
    opening[1].Reason = 0x80;
    pressure.Observe(1, true, 2, opening);
    Check(pressure.AddPenalty > 0, "mid-turn discard as cost can start search pressure");
    int firstAdd = route.Steps.FindIndex(step => step.Searches.Count > 0);
    var failed = AngelechyPlanner.Interrupt(route.Path[firstAdd], route.Path[firstAdd + 1], route.Steps[firstAdd]);
    Check(failed.NonDrawAdds == 0, "an interrupted action does not feed a draw");

    t = New();
    t.Observe(Obs(3, 5, myHand: new[] { Problem }));
    t.ExpectSearch("StrategyScore add Verdict", new[] { Problem });
    t.Observe(Obs(3, 5, myHand: new[] { Problem, Verdict }));
    Check(!t.SearchLocked, "search added the card: not locked");

    t = New();
    t.Observe(Obs(3, 5, myHand: new[] { Problem }));
    t.ExpectSearch("StrategyScore add Verdict", new[] { Problem });
    t.Observe(Obs(3, 4, grave: new[] { Card(Ash, M) }, myHand: new[] { Problem }, idle: false));
    t.Observe(Obs(3, 4, grave: new[] { Card(Ash, M) }, myHand: new[] { Problem }));
    Check(!t.SearchLocked, "search negated by Ash: negated, not locked");

    t = New();
    t.Observe(Obs(3, 5, myHand: new[] { Problem }));
    t.ExpectSearch("StrategyScore add Verdict", new[] { Problem });
    t.NoteAddToHandPrompt();
    t.Observe(Obs(3, 5, myHand: new[] { Problem }));
    Check(!t.SearchLocked, "we were asked which card to add: the search works");
}

// ---- Opponent model (BotTest/Game/AI/Opponent/OpponentModel.cs) ----
{
    Console.WriteLine("\n== Opponent model");
    var csv = "/Applications/YGO Omega/YGO Omega.app/Contents/Files/Backup/Decks_latest.csv";
    if (File.Exists(csv))
    {
        foreach (var (name, profile) in new[] { ("Exosisters", BotTest.Game.AI.Opponent.OpponentProfiles.Exosister), ("Sky Striker", BotTest.Game.AI.Opponent.OpponentProfiles.SkyStriker) })
        {
            var row = File.ReadLines(csv).Skip(1).Select(l => l.Split(',')).FirstOrDefault(c => c[0] == name);
            if (row == null) { Console.WriteLine($"   SKIP  {name} not in the backup"); continue; }
            var ids = BotTest.Decks.DeckHash.Decode(row[1]).MainAndExtra;
            var counted = ids.Where(id => BotTest.Game.AI.Opponent.OpponentKnowledge.KindOf(id) != BotTest.Game.AI.Opponent.InterruptionKind.None)
                .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
            bool same = counted.Count == profile.Interruptions.Count && counted.All(pair => profile.Interruptions.GetValueOrDefault(pair.Key) == pair.Value);
            Check(same, $"{name} profile matches the interruptions in Omega's backup ({string.Join(", ", counted.Select(p => $"{BotTest.Game.AI.Opponent.OpponentKnowledge.NameOf(p.Key)} x{p.Value}"))})");
        }
    }
    else
        Console.WriteLine("   SKIP  Omega backup not found");

    const int AshId = 14558127;
    var kAsh = BotTest.Game.AI.Opponent.InterruptionKind.DeckAccess;
    var m = new BotTest.Game.AI.Opponent.OpponentModel();
    m.Observe(BotTest.Game.AI.Opponent.Matchup.SkyStriker, 5, 0, Array.Empty<int>());
    double p5 = m.Chance(kAsh);
    m.Observe(BotTest.Game.AI.Opponent.Matchup.SkyStriker, 1, 0, Array.Empty<int>());
    double p1 = m.Chance(kAsh);
    m.Observe(BotTest.Game.AI.Opponent.Matchup.SkyStriker, 0, 0, Array.Empty<int>());
    double p0 = m.Chance(kAsh);
    Check(p5 > p1 && p1 > 0 && p0 == 0, $"Sky Striker Ash chance falls with their hand: 5 cards {p5:0.00}, 1 card {p1:0.00}, 0 cards {p0:0.00}");
    var m2 = new BotTest.Game.AI.Opponent.OpponentModel();
    m2.Observe(BotTest.Game.AI.Opponent.Matchup.SkyStriker, 5, 0, new[] { AshId, AshId });
    Check(m2.Chance(kAsh) < p5, $"two Ash already in their GY lowers the chance ({m2.Chance(kAsh):0.00} < {p5:0.00})");
    var m3 = new BotTest.Game.AI.Opponent.OpponentModel();
    m3.Observe(BotTest.Game.AI.Opponent.Matchup.Exosister, 5, 0, Array.Empty<int>());
    Check(m3.Chance(kAsh) == 0 && m3.Chance(BotTest.Game.AI.Opponent.InterruptionKind.GyEffect) > 0,
        $"the Exosister list plays no Ash but Skull Meister / Dimension Shifter (GY {m3.Chance(BotTest.Game.AI.Opponent.InterruptionKind.GyEffect):0.00})");
}

// ---- Robust planning (opponent model + RobustLineSelector) ----
{
    Console.WriteLine("\n== Robust planning");
    BotTest.Game.AI.Planning.LineAssessment<Sim, PlanStep> Robust(string title, Sim root, Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double> chances, out PlanResult main, out long ms)
    {
        var ctx = new PlanContext();
        main = AngelechyPlanner.Plan(root, ctx);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var cands = AngelechyPlanner.Candidates(root, ctx, main, 3, 3000);
        var adapter = new AngelechyRobustAdapter(ctx, 3000);
        var ranked = BotTest.Game.AI.Planning.RobustLineSelector.Rank(adapter, cands, chances);
        ms = watch.ElapsedMilliseconds;
        Console.WriteLine($"  {title}: plain best opens with '{main.First?.Describe()}' ({main.BestScore:0.0}); robust work {ms} ms");
        foreach (var a in ranked)
            Console.WriteLine("     " + a.Describe(st => st.Describe()));
        return ranked[0];
    }
    var K = (BotTest.Game.AI.Opponent.InterruptionKind k, double p) => new Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double> { [k] = p };
    var none = new Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double>();
    int[] baitHand = { Problem, StrategyScore, Opposition, Verdict, GhostOgre };

    var b1 = Robust("likely Ash", Build(gen, baitHand), K(BotTest.Game.AI.Opponent.InterruptionKind.DeckAccess, 0.6), out var main1, out long ms1);
    Check(main1.First?.Kind == StepKind.ActivateField && b1.Line.Steps[0].Kind == StepKind.StrategyScore,
        "likely Ash: opens with Strategy Score as bait instead of going straight into Problem");
    var immediate = b1.Outcomes.Single(o => o.StepIndex == 0);
    var held = b1.Outcomes.Single(o => o.StepIndex > 0);
    Check(immediate.Value > 15, "immediate Ash on Strategy Score still leaves a real board");
    Check(held.StepLabel.Contains("ProblemIgnition") && held.Value < immediate.Value,
        "patient Ash skips the bait to stop Problem in the middle of the line");
    Check(Math.Abs(held.Chance - 0.21) < 1e-8 && Math.Abs(immediate.Chance + held.Chance - 0.6) < 1e-8,
        "waiting redistributes the original chance without adding a second Ash");
    Check(ms1 < 1500, $"robust choice costs {ms1} ms (< 1500)");

    var b2 = Robust("empty hand / nothing likely", Build(gen, baitHand), none, out var main2, out _);
    Check(b2.Line.Steps[0].Describe() == main2.First?.Describe(), "nothing likely: same opening as the plain planner");

    var b3 = Robust("likely Droll", Build(gen, baitHand), K(BotTest.Game.AI.Opponent.InterruptionKind.SearchLock, 0.6), out var main3, out _);
    var dRank = b3.Outcomes.FirstOrDefault();
    Check(b3.RobustValue >= b3.FullValue - 0.6 * (b3.FullValue - (dRank?.Value ?? b3.FullValue)) - 1e-6 && b3.Line.Steps[0].Kind != StepKind.StrategyScore,
        "likely Droll: avoids opening with the search that leaves the most searches behind it");

    Check(AngelechyVariant.Advanced.RobustPlanning && AngelechyVariant.Genesys.RobustPlanning, "robust planning is on for both lists (Advanced and Genesys)");
    var a1 = Robust("Advanced: Problem + Opening to e4 + Foolish Burial, likely Ash", Build(adv, new[] { Problem, OpeningToE4, StrategyScore, FoolishBurialGoods, GhostMourner }),
        K(BotTest.Game.AI.Opponent.InterruptionKind.DeckAccess, 0.6), out var amain, out long ams);
    Check(a1.Line.Steps.Count > 0 && a1.Outcomes.Count > 0 && a1.RobustValue <= a1.FullValue && ams < 1500,
        $"Advanced: candidates are tagged and judged against Ash ({a1.Line.Steps[0].Describe()}, {ams} ms)");
    var a2 = Robust("Advanced, nothing likely", Build(adv, new[] { Problem, OpeningToE4, StrategyScore, FoolishBurialGoods, GhostMourner }), none, out var amain2, out _);
    Check(a2.Line.Steps[0].Describe() == amain2.First?.Describe(), "Advanced, nothing likely: same opening as the plain planner");

    var b4 = Robust("Checkker + Tune/Disturbance, likely Ash", Build(gen, new[] { Checkker, TraptantalizingTune, Verdict, Disturbance, Typhoon }), K(BotTest.Game.AI.Opponent.InterruptionKind.DeckAccess, 0.6), out _, out _);
    var hit4 = b4.Outcomes.FirstOrDefault(o => o.StepLabel.StartsWith("CheckkerTribute"));
    Check(hit4 != null && hit4.Value >= b4.FullValue - 0.5, "Ash on Checkker with a second route in hand (Tune -> Disturbance -> Problem): the line barely loses value");
    var b5 = Robust("Checkker alone, likely Ash", Build(gen, new[] { Checkker, Typhoon, GhostOgre, SkullMeister, PsyFramegearDelta }), K(BotTest.Game.AI.Opponent.InterruptionKind.DeckAccess, 0.6), out _, out _);
    var hit5 = b5.Outcomes.FirstOrDefault(o => o.StepLabel.StartsWith("CheckkerTribute"));
    Check(hit5 != null && hit5.Value < b5.FullValue - 3, "Ash on Checkker with no other route: the tribute is paid and the line collapses");
}

// Client replay 26_11_18-10_51_08, turn 2 (opening hand, no hidden opponent identities).
{
    var root = Build(gen, new[] { DominusPurge, TraptantalizingTune, FoolishBurialGoods, PsyFrameDriver, SkullMeister });
    var plan = Plan(root, Matchup.Exosister, canAttack: true);
    Check(plan.First?.Kind == StepKind.FoolishBurial && plan.Steps.Any(x => x.Kind == StepKind.DisturbanceGy),
        "replay: Foolish Burial Goods gives access to Disturbance before using the discard");
}

// The four set cards from turn 2 are anonymous. Run this with an unknown matchup.
{
    var backRow = Enumerable.Range(0, 4).Select(column => new OppTarget
        { Column = column, FaceUp = false, SetSpellTrap = true, Value = 4.5 }).ToArray();
    var ctx = new PlanContext { CanAttackAfter = true };
    var adapter = new AngelechyRobustAdapter(ctx, 3000);
    var noKnownResponses = new Dictionary<InterruptionKind, double>();
    var root = Build(gen, new[] { DominusPurge, TraptantalizingTune, PsyFrameDriver, SkullMeister },
        banished: new[] { Disturbance }, field: Problem, opp: backRow, used: new[] { "FBG", "DIST2" });
    var main = AngelechyPlanner.Plan(root, ctx);
    var ranked = adapter.Rank(AngelechyPlanner.Candidates(root, ctx, main, 3, 3000), noKnownResponses);
    foreach (var result in ranked)
        Console.WriteLine("   Replay after Problem activates: " + result.Describe(step => step.Describe()));
    Check(ranked.Select(r => r.Line.Steps[0]).Where(s => s.Kind == StepKind.ProblemIgnition)
            .Select(s => s.Discard).ToHashSet().SetEquals(new[] { DominusPurge, TraptantalizingTune }),
        "the replay compares both legal Problem costs even when the clean plans favor one");
    var ignition = ranked.First(r => r.Line.Steps[0].Kind == StepKind.ProblemIgnition).Line;
    var stopped = AngelechyRobustAdapter.InterruptProblemRemoval(root, ignition.Steps[0]);
    Check(stopped.Field == 0 && stopped.Mons.Count == 0 && stopped.Placed.Count == 0 &&
          stopped.Used.Contains("P_IGN") && stopped.InGrave(ignition.Steps[0].Discard) &&
          !stopped.InHand(ignition.Steps[0].Discard) && stopped.OppSetCount == 3 &&
          !stopped.Used.Contains("BAST_T") && !stopped.Used.Contains("DEST_T"),
        "generic field removal spends the discard and the opposing set without resolving Problem");

    root = Build(gen, new[] { DominusPurge, TraptantalizingTune, PsyFrameDriver, SkullMeister },
        grave: new[] { Disturbance }, opp: backRow, used: new[] { "FBG" });
    main = AngelechyPlanner.Plan(root, ctx);
    ranked = adapter.Rank(AngelechyPlanner.Candidates(root, ctx, main, 3, 3000), noKnownResponses);
    foreach (var result in ranked)
        Console.WriteLine("   Replay before Disturbance: " + result.Describe(step => step.Describe()));
    Check(main.First?.Searches.Contains(Problem) == true &&
          ranked[0].Line.Steps[0] is { Kind: StepKind.DisturbanceGy } search && search.Searches.Contains(Opposition),
        "four anonymous sets make the replay search for Opposition before exposing a discard to field removal");

    foreach (var matchup in new[] { Matchup.Unknown, Matchup.Exosister })
    {
        var profile = new OpponentModel(OpponentProfiles.ForGenesys);
        profile.Observe(matchup, handCount: 0, setSpellTraps: 4, publicIds: new[] { 23153227, 7477101, Martha, Elis, 77675029 });
        var replayContext = new PlanContext { Matchup = matchup, CanAttackAfter = true };
        var replayMain = AngelechyPlanner.Plan(root, replayContext);
        var replayRank = new AngelechyRobustAdapter(replayContext, 3000)
            .Rank(AngelechyPlanner.Candidates(root, replayContext, replayMain, 3, 3000), profile.Chances());
        Check(replayRank[0].Line.Steps[0] is { Kind: StepKind.DisturbanceGy } reply && reply.Searches.Contains(Opposition),
            $"replay order with the live forecast for {matchup}: {replayRank[0].Describe(step => step.Describe())}");
    }

    foreach (var target in root.Opp)
    {
        target.FaceUp = true;
        target.SetSpellTrap = false;
    }
    var clearMain = AngelechyPlanner.Plan(root, ctx);
    var clearRank = new AngelechyRobustAdapter(ctx, 3000)
        .Rank(AngelechyPlanner.Candidates(root, ctx, clearMain, 3, 3000), noKnownResponses);
    Check(clearRank[0].Line.Steps[0].Searches.Contains(Problem) && clearRank[0].Outcomes.Count == 0,
        "without face-down responses, the same hand searches for Problem");

    // If Problem is already the play, a discarded Disturbance can become a fresh starter.
    root = Build(gen, new[] { DominusPurge, Disturbance }, field: Problem,
        opp: Enumerable.Range(0, 4).Select(column => new OppTarget
            { Column = column, FaceUp = false, SetSpellTrap = true, Value = 4.5 }).ToArray());
    main = AngelechyPlanner.Plan(root, ctx);
    ranked = new AngelechyRobustAdapter(ctx, 3000)
        .Rank(AngelechyPlanner.Candidates(root, ctx, main, 3, 3000), noKnownResponses);
    var costs = ranked.Where(r => r.Line.Steps[0].Kind == StepKind.ProblemIgnition)
        .ToDictionary(r => r.Line.Steps[0].Discard);
    Check(ranked[0].Line.Steps[0] is { Kind: StepKind.ProblemIgnition, Discard: Disturbance } &&
          costs[Disturbance].Outcomes[0].Value > costs[DominusPurge].Outcomes[0].Value,
        "Problem discards Disturbance when its graveyard search gives a recovery that Purge cannot");
}
// 26_11_18-10_51_08, turns 4 and 6.
{
    var root = Build(gen, new[] { PsyFrameDriver, SkullMeister, TraptantalizingTune, Typhoon },
        opp: new[] { new OppTarget { Monster = true, Atk = 2500 }, new OppTarget { Monster = true, Atk = 2300 } });
    var plan = Plan(root, Matchup.Exosister, canAttack: true);
    Check(plan.First?.Kind == StepKind.TrapTune && plan.First.Discard == Typhoon && plan.BestScore > plan.StopScore + 0.15,
        "dig for a starter with Tune instead of setting Typhoon without a target");
    root.SearchLocked = true;
    Check(!Plan(root).Steps.Any(s => s.Kind == StepKind.TrapTune), "no draw under Droll");
    root.SearchLocked = false;
    root.NoDraw = true;
    Check(!Plan(root).Steps.Any(s => s.Kind == StepKind.TrapTune), "no draw after Prosperity");
    var skull = new OmegaBotWrapper.Struct.DynamicCard { ID = SkullMeister, Level = 4 };
    var driver = new OmegaBotWrapper.Struct.DynamicCard { ID = PsyFrameDriver, Level = 6, Defense = 2500 };
    var attackers = new[] { new OmegaBotWrapper.Struct.DynamicCard { ID = 59242457, Attack = 2800,
        Position = (byte)OmegaBotWrapper.Enum.CardPosition.FaceUpAttack } };
    var hand = new[] { skull, driver };
    Check(BotTest.Game.AI.Planning.BattleDamage.EmergencySet(hand, hand, attackers, 0, 3200).ID == SkullMeister,
        "Magnifica threatens two attacks, set Skull Meister without tributing");
    Check(BotTest.Game.AI.Planning.BattleDamage.EmergencySet(null, hand, attackers, 0, 3200).ID == 0,
        "never invent a legal monster set");
    foreach (var id in new[] { 23153227, 7477101 })
        Check(OpponentKnowledge.TryGet(id, out var k) && k.Archetype == Matchup.Unknown && k.Role == ThreatRole.EngineAccess &&
            k.Value - 3.8 >= 3, "Seventh search clears the observed Purge threshold without assuming Exosister");
}

{
    var board = Build(gen, Array.Empty<int>(), opp: new[] { new OppTarget { Id = 59242457, Monster = true, Atk = 2800, Value = 5 } });
    var context = new PlanContext { MyLp = 5000 };
    double exposed = AngelechyPlanner.Evaluate(board, context);
    board.Opp[0].Disabled = true;
    Check(AngelechyPlanner.Evaluate(board, context) > exposed + 20, "disabling the second attack removes lethal pressure");
    Check(context.With(100, true).MyLp == 5000 && board.Clone().Opp[0].Disabled, "recoveries preserve LP and negations");
    board.Opp.Clear();
    board.Draws = 1;
    board.Deck = new() { [Problem] = 3 };
    double live = AngelechyPlanner.Evaluate(board, context);
    board.Deck = new() { [Verdict] = 3 };
    Check(AngelechyPlanner.Evaluate(board, context) < live, "remaining engine density changes draw value");
}

// A removal must free its actual zone before Opposition places Seneschal.
{
    var field = Enumerable.Range(0, 5).Select(column => new OppTarget
    {
        Monster = true, Column = column, Value = column == 1 ? 9 : 0
    }).ToArray();
    var root = Build(gen, new[] { Opposition }, mons: new[] { new SimMonster { Id = Shatranga } }, opp: field);
    var context = new PlanContext();
    var plan = AngelechyPlanner.Plan(root, context, s => s.Kind == StepKind.MonsterEffect);
    var afterRemoval = plan.Path.Skip(1).FirstOrDefault();
    var afterOpposition = plan.Path.FirstOrDefault(s => s.Used.Contains("OPP"));
    Check(afterRemoval?.OppFreeZones.SequenceEqual(new[] { 3 }) == true &&
          afterOpposition is { SenColumn: 1, OppFreeZones.Count: 0 },
        "removal on a full board lets Opposition give Seneschal in the column that opened");

    field[1].Value = 0;
    var extraMonster = new OppTarget { Monster = true, Emz = true, Column = 1, Value = 9 };
    root = Build(gen, new[] { Opposition }, mons: new[] { new SimMonster { Id = Shatranga } },
        opp: field.Append(extraMonster).ToArray());
    plan = AngelechyPlanner.Plan(root, context, s => s.Kind == StepKind.MonsterEffect);
    Check(plan.Path.Skip(1).FirstOrDefault() is { OppFreeZones.Count: 0 } &&
          plan.Steps.All(s => s.Kind != StepKind.Opposition),
        "removing an Extra Monster Zone occupant does not open a Main Monster Zone");
}

// Client replay 26_12_29-18_55_07. Keep the matchup unknown and give the defensive policy
// only the monsters and remaining LP visible at the particular battle window.
{
    DynamicCard Card(int id, CardLocation location, byte slot = 0, byte controller = 1,
        int attack = 0, int defense = 0, CardPosition position = CardPosition.FaceUpAttack,
        CardType type = CardType.Monster) => new()
    {
        ID = id, Attack = attack, Defense = defense, Position = (byte)position, Type = (int)type,
        CurrentCoordinates = new CardCoordinate { Controller = controller, Location = (byte)location, Sequence = slot }
    };

    // Standard Angelechy, 26_12_29-23_33_56. No matchup or hidden hand supplied.
    var cielo = Card(73090586, CardLocation.MonsterZone, 5, 0, 2100,
        type: CardType.Monster | CardType.Xyz | CardType.Effect);
    var outside = cielo;
    outside.CurrentCoordinates.Sequence = 3;
    var disabled = cielo;
    disabled.Status = (int)OmegaBotWrapper.Enum.Status.Disabled;
    var secondZone = cielo;
    secondZone.CurrentCoordinates.Sequence = 6;
    Check(AngelechyInteraction.Unaffected(cielo) && AngelechyInteraction.ReplacesSearch(secondZone) &&
        !AngelechyInteraction.Unaffected(outside) && !AngelechyInteraction.ReplacesSearch(disabled),
        "23:33 live Cielo needs an Extra Monster Zone, even after detaching the last material");
    var noCards = Array.Empty<DynamicCard>();
    Check(!AngelechyBotBrain.ChaliceTarget(cielo, new[] { cielo }, false) &&
        AngelechyBotBrain.ChaliceTarget(outside, new[] { outside }, false) &&
        AngelechyBotBrain.RemovalChoice(new[] { cielo }, noCards, true, true, 8000, false) == SantaClaws,
        "do not negate or destroy immune Cielo, tribute remains available");
    // 23:48:34. At the end of T1 the two Cielos and Lapi represent 4900,
    // including the possible position change. Only use the known board and hand size.
    var veil = Card(EffectVeiler, CardLocation.Hand, controller: 1);
    veil.Level = 1;
    var effectType = CardType.Monster | CardType.Effect;
    var mainCielo = Card(75934716, CardLocation.MonsterZone, 2, 0, 2100, type: effectType);
    mainCielo.Level = 7;
    var lapi = Card(47828069, CardLocation.MonsterZone, 1, 0, 700,
        position: CardPosition.FaceUpDefence, type: effectType);
    var developed = new[] { cielo, mainCielo, lapi };
    var pressure48 = AngelechyBotBrain.EstimateRisk(developed, noCards, 5, true);
    Check(pressure48 is { Visible: 4900, Extended: 8500, ExtraBodies: 2, WithBlocker: 7800 },
        "23:48 separate 4900 public damage from a lethal two-attacker extension");
    Check(AngelechyBotBrain.RiskBlocker(new[] { veil }, new[] { veil }, developed, noCards, 5, 8000).ID == EffectVeiler &&
        AngelechyBotBrain.RiskBlocker(noCards, new[] { veil }, developed, noCards, 5, 8000).ID == 0 &&
        AngelechyBotBrain.RiskBlocker(new[] { veil }, new[] { veil }, developed, noCards, 0, 8000).ID == 0,
        "23:48 set a legal blocker on T1 only when it changes projected survival");
    var spent = new HashSet<(int, byte)>();
    var nextCielo = mainCielo;
    nextCielo.CurrentCoordinates.Sequence = 3;
    var pending48 = developed.Append(nextCielo).ToArray();
    DynamicCard PickVeiler(DynamicCard[] board, DynamicCard[] fresh, DynamicCard source = default,
        bool mainOne = true, bool exposed = true) =>
        AngelechyBotBrain.ChooseVeiler(board, fresh, source, false,
            AngelechyBotBrain.EstimateRisk(board, noCards, 4, false), 8000, exposed, mainOne, spent);
    Check(BattleWindow.Same(PickVeiler(pending48, new[] { nextCielo }), nextCielo) &&
        PickVeiler(developed, noCards).ID == 0 && PickVeiler(developed, new[] { cielo }, cielo).ID == 0,
        "23:48 if Veiler is held, use the fresh main-zone copy, never guess an old target or target immune Xyz");
    // 23:59:22: Ghost Ogre stopped Problem, then their first Main Phase began on an empty board.
    Check(AngelechyBotBrain.RiskBlocker(new[] { veil }, new[] { veil }, noCards, noCards, 4, 8000).ID == 0,
        "23:59 keep Veiler on an empty board with no visible pressure");
    Check(PickVeiler(new[] { mainCielo }, new[] { mainCielo }).ID == mainCielo.ID &&
        PickVeiler(new[] { mainCielo }, noCards, mainCielo).ID == mainCielo.ID,
        "23:59 first main-deck Cielo is a proactive option even without a chain source, or a confirmed response");
    var disabledBody = mainCielo;
    disabledBody.Status = (int)OmegaBotWrapper.Enum.Status.Disabled;
    Check(PickVeiler(new[] { disabledBody }, new[] { disabledBody }).ID == 0 &&
        PickVeiler(new[] { mainCielo }, new[] { mainCielo }, mainOne: false).ID == 0 &&
        PickVeiler(new[] { mainCielo }, noCards, Card(998866, CardLocation.Grave)).ID == 0,
        "avoid disabled targets, speculative Main2 negation and off-field sources");
    spent.Add((mainCielo.ID, mainCielo.CurrentCoordinates.Sequence));
    Check(PickVeiler(pending48, noCards, mainCielo).ID == 0 &&
        BattleWindow.Same(PickVeiler(pending48, noCards, nextCielo), nextCielo),
        "preserve a second Veiler for another copy even at high damage risk");
    var anonymous = Card(99001234, CardLocation.MonsterZone, 0, 0, 1900, type: effectType);
    Check(PickVeiler(new[] { anonymous }, new[] { anonymous }).ID == anonymous.ID &&
        PickVeiler(new[] { anonymous }, new[] { anonymous }, exposed: false).ID == 0,
        "generic proactive Veiler depends on exposure, not deck identity");
    var aim = new BotTest.Game.AI.Brains.InterruptionTracker(id => id.ToString());
    aim.Aim(EffectVeiler, nextCielo);
    Check(aim.TargetIndex(EffectVeiler, new[] { mainCielo, cielo, nextCielo }, DHint.TARGET, 1) == 2,
        "Veiler target survives a reordered Omega prompt with two copies and the immune Xyz");
    var alreadyCovered = mainCielo;
    alreadyCovered.Negator = new CardCoordinate { Location = (byte)CardLocation.SpellZone };
    Check(!AngelechyBotBrain.VeilerLegal(alreadyCovered, false),
        "do not add Veiler to an already negated link");
    var riskBoard = Build(adv, new[] { EffectVeiler }, opp: new[] {
        new OppTarget { Monster = true, Atk = 2400, Column = 2 },
        new OppTarget { Monster = true, Atk = 2500, Column = 1 } });
    Check(AngelechyPlanner.Evaluate(riskBoard, new PlanContext { OppHandCount = 5 }) <
        AngelechyPlanner.Evaluate(riskBoard, new PlanContext { OppHandCount = 0 }),
        "a live opponent hand changes planning before we reach the defensive set decision");
    var full = Enumerable.Range(0, 5).Select(i => Card(99001240+i, CardLocation.MonsterZone, (byte)i, 0, 1500)).ToArray();
    Check(AngelechyBotBrain.EstimateRisk(full, noCards, 6, true).ExtraBodies == 0,
        "a full main monster zone gets no speculative extra bodies");
    var immune = new OppTarget { Id = cielo.ID, Monster = true, Emz = true, Column = 1, Atk = 2100, Value = 9,
        Unaffected = AngelechyInteraction.Unaffected(cielo), ReplacesSearch = AngelechyInteraction.ReplacesSearch(cielo) };
    var replay = Build(adv, new[] { StrategyScore, FoolishBurialGoods, BrilliantMove, Verdict },
        placed: new[] { Destrier }, opp: new[] { immune }, used: new[] { "OPP", "DEST_T", "SEN_T" });
    replay.SenOnOpp = true;
    replay.SenColumn = 4;
    var replayLine = AngelechyPlanner.Plan(replay, new PlanContext { AddPenalty = 0.6 });
    Print("23:33 after Cielo", replayLine);
    Check(replayLine.Steps.All(x => x.Searches.Count == 0) && replayLine.Final!.Opp.Any(o => o.Id == cielo.ID),
        "23:33 after Cielo no guaranteed Problem or fictitious removal");
    foreach (var kind in new[] { StepKind.StrategyScore, StepKind.DisturbanceGy })
    {
        var root = Build(adv, new[] { StrategyScore }, grave: new[] { Disturbance }, opp: new[] { immune });
        // Inspect legal successors even if stopping is preferable to spending a starter.
        var choice = AngelechyPlanner.Expand(root, new PlanContext()).First(state => state.Steps[0].Kind == kind);
        Check(choice.Steps[0].ReplacementDraw && choice.Draws == 1 &&
            choice.NonDrawAdds == 0 && !choice.InHand(Problem) &&
            choice.Dk(Problem) == root.Dk(Problem), $"23:33 {kind} models a draw, no Squeeze tax or known card");
    }
    var clear = Build(adv, new[] { StrategyScore });
    var normalSearch = AngelechyPlanner.Expand(clear, new PlanContext()).First(x => x.Steps[0].Kind == StepKind.StrategyScore);
    Check(normalSearch.Draws == 0 && normalSearch.NonDrawAdds == 1 && normalSearch.Steps[0].Searches.Count == 1,
        "normal searches resume when the replacement leaves play");
    var bodyPair = new[] { new SimMonster { Id = Destrier, Seq = 2 }, new SimMonster { Id = Shatranga, Seq = 1 } };
    var board = Build(adv, new[] { EffectVeiler, AshBlossom }, grave: new[] { Verdict }, mons: bodyPair,
        opp: new[] { immune }, used: new[] { "DEST_T", "BM1", "BM2", "OPP", "SS1", "DIST2" });
    var verdict = AngelechyPlanner.Plan(board, new PlanContext(), x => x.Kind == StepKind.VerdictGy && x.Places.Contains(Shatranga));
    Check(verdict.First?.ReplacementDraw == true && verdict.Path[1].Draws == 1 && !verdict.Path[1].InHand(OpeningToE4),
        "23:33 Verdict into Shatranga cannot promise Opening to e4");
    Check(AngelechyPlanner.Plan(board, new PlanContext(), x => x.Kind == StepKind.MonsterEffect).First == null,
        "23:33 Shatranga and Destrier both skip the immune target");
    board.SenOnOpp = true;
    board.SenColumn = 4;
    var redirect = AngelechyPlanner.Plan(board, new PlanContext(), x => x.Kind == StepKind.MonsterEffect);
    Check(redirect.First != null && !redirect.Path[1].SenOnOpp && redirect.Path[1].Opp.Single().Id == cielo.ID,
        "23:33 remove their 3000 ATK Seneschal instead of Cielo");
    var memory = new BanishAttempts();
    var other = Card(99887766, CardLocation.MonsterZone, 3, 0, 3000);
    var visible = new[] { other };
    memory.Aim(other);
    memory.Observe(visible, false, false, false);
    Check(!memory.Avoid(other) && memory.Observe(visible, true, false, false) == other.ID && memory.Avoid(other),
        "a surviving anonymous target is suppressed only after resolution");
    var resisted = new OppTarget { Id = other.ID, Monster = true, Column = 1, Atk = 3000, Value = 9, AvoidBanish = memory.Avoid(other) };
    var retry = Build(adv, Array.Empty<int>(), mons: bodyPair, opp: new[] { resisted });
    Check(!AngelechyPlanner.Expand(retry, new PlanContext()).Any(x => x.Steps[0].Kind == StepKind.MonsterEffect),
        "a second piece does not retry the same failed banish against an unknown target");
    var sameName = other;
    sameName.CurrentCoordinates.Sequence = 2;
    Check(!memory.Avoid(sameName), "another copy in a different slot remains eligible");
    memory.Observe(noCards, false, false, false);
    Check(!memory.Avoid(other), "leaving the field clears the failure");
    memory.Aim(other);
    memory.Observe(visible, true, true, false);
    Check(!memory.Avoid(other), "an intervening response is not evidence of immunity");
    memory.Aim(other);
    memory.Observe(visible, true, false, false);
    memory.Observe(visible, true, false, true);
    Check(!memory.Avoid(other), "new turn clears failed banishes");

    const int arianna = 1225009, lovely = 2347656, susanoo = 17020474;
    var replayHands = new[]
    {
        new[] { DominusSpark, SkullMeister, GhostOgre, BookOfEclipse, DominusSpark },
        new[] { DominusSpark, SkullMeister, GhostOgre, BookOfEclipse, DominusSpark, Disturbance },
        new[] { DominusSpark, SkullMeister, BookOfEclipse, DominusSpark, Disturbance, Disturbance }
    };
    Check(replayHands.All(hand => Plan(Build(gen, hand)).First == null),
        "18:55 replay turns 2, 4 and 6 have no starter");
    var bookInHand = Card(BookOfEclipse, CardLocation.Hand, type: CardType.Spell);
    var sparkInHand = Card(DominusSpark, CardLocation.Hand, type: CardType.Trap);
    var setBook = Card(BookOfEclipse, CardLocation.SpellZone, position: CardPosition.FaceDownDefence, type: CardType.Spell);
    var setSpark = Card(DominusSpark, CardLocation.SpellZone, slot: 1, position: CardPosition.FaceDownDefence, type: CardType.Trap);
    Check(AngelechyBotBrain.SurvivalSet(new[] { sparkInHand, bookInHand }, Array.Empty<DynamicCard>()).ID == BookOfEclipse &&
          AngelechyBotBrain.SurvivalSet(new[] { sparkInHand, bookInHand }, new[] { setBook }).ID == DominusSpark &&
          AngelechyBotBrain.SurvivalSet(new[] { sparkInHand }, new[] { setSpark }).ID == 0,
        "stall sets the legal Book first, then one Spark, without setting duplicates");

    var lovelyOnField = Card(lovely, CardLocation.MonsterZone, 2, controller: 0, attack: 2900);
    var ariannaOnField = Card(arianna, CardLocation.MonsterZone, 1, controller: 0, attack: 1600);
    // 19:43:39, T2 and T4. Reconstruct the two idle decisions independently.
    var ariane = Card(75730490, CardLocation.MonsterZone, 1, 0, 1800);
    var arias = Card(73602965, CardLocation.MonsterZone, 4, 0, 1500);
    var empty = Array.Empty<DynamicCard>();
    var t2 = new[] { ariane, lovelyOnField };
    var t4 = new[] { lovelyOnField, arias };
    Check(AngelechyBotBrain.RemovalChoice(t2, empty, true, false, 8000, false) == Raigeki &&
          AngelechyBotBrain.RemovalChoice(t4, empty, true, false, 300, false) == Raigeki,
        "19:43 Raigeki clears 4700 on T2 or 4400 on T4 if still available");
    // 19:17:08. Only backrow at first, then the Seneschal we gave them.
    var gift = Card(Seneschal, CardLocation.MonsterZone, 0, 0, 2500);
    Check(AngelechyBotBrain.RemovalChoice(empty, new[] { setBook }, true, true, 8000, false) == 0 &&
          AngelechyBotBrain.RemovalChoice(new[] { gift }, empty, true, true, 8000, true) == 0,
        "19:17 keep Santa and both Raigekis for a real threat");
    Check(AngelechyBotBrain.RemovalChoice(t2, empty, true, true, 8000, false) == Raigeki &&
          AngelechyBotBrain.RemovalChoice(t2, empty, false, true, 8000, false) == SantaClaws &&
          AngelechyBotBrain.SantaIndex(t2, t2, empty) == 1 &&
          AngelechyBotBrain.SantaIndex(new[] { ariane }, t2, empty) == 0,
        "19:43 alternate hand prefers wipe, otherwise tribute Lovely within legal choices");
    var boss = Card(54701958, CardLocation.MonsterZone, 3, 0, 3800);
    Check(AngelechyBotBrain.RemovalChoice(new[] { boss }, empty, true, true, 8000, false) == SantaClaws &&
          AngelechyBotBrain.RemovalChoice(new[] { boss }, empty, true, false, 8000, false) == 0,
        "avoid spending Raigeki into destruction protection");
    var searcher = Card(arianna, CardLocation.MonsterZone, 3, 0, 1600, type: CardType.Monster | CardType.Effect);
    Check(AngelechyBotBrain.ChaliceTarget(searcher, t2.Append(searcher), false) &&
          !AngelechyBotBrain.ChaliceTarget(searcher, t2, false) &&
          !AngelechyBotBrain.ChaliceTarget(default, t2, false) &&
          !AngelechyBotBrain.ChaliceTarget(setBook, t2, false),
        "19:43 alternate Chalice on T3 needs a confirmed enemy monster still present");
    Check(AngelechyPlanner.SetValue(Build(gen, new[] { ForbiddenChalice }), ForbiddenChalice) >
          AngelechyPlanner.HandValue(Build(gen, new[] { ForbiddenChalice }), ForbiddenChalice, new PlanContext()),
        "19:43 T4 prepare drawn Chalice for their turn");
    Check(AngelechyBotBrain.ChaliceGivesLethal(searcher, new BattleWindow(new[] { searcher }, empty, 2000)) &&
          !AngelechyBotBrain.ChaliceGivesLethal(searcher, new BattleWindow(new[] { searcher }, empty, 2001)),
        "Chalice must not turn a 1600 attack into lethal at 2000 LP");
    var openT5 = new BattleWindow(new[] { lovelyOnField, ariannaOnField }, Array.Empty<DynamicCard>(), 8000);
    var sparkOnly = AngelechyBotBrain.ChooseSurvivalResponse(openT5, new[] { sparkInHand, sparkInHand }, true, true, _ => true);
    Check(openT5.Damage == 4500 && sparkOnly is { Index: 0, Target.ID: lovely, RemainingDamage: 1600 },
        "turn 5 Spark protects the open field at 8000 LP, targeting Lovely before Ashtra's Domain appears");
    Check(AngelechyBotBrain.ChooseSurvivalResponse(openT5, new[] { sparkInHand }, false, true, _ => true) == null,
        "the same nonlethal pressure does not spend hand Spark while the engine is active");

    var susanooOnField = Card(susanoo, CardLocation.MonsterZone, 2, controller: 0, attack: 3300, type: CardType.Synchro);
    ariannaOnField.Attacked = true;
    susanooOnField.Attacked = true; // Omega can mark an attack in progress as already spent.
    var t5BeforeLastAttack = new BattleWindow(new[] { ariannaOnField, susanooOnField }, Array.Empty<DynamicCard>(),
        3500, susanooOnField);
    Check(AngelechyBotBrain.ChooseSurvivalResponse(t5BeforeLastAttack, new[] { sparkInHand }, true, true, _ => true)
        is { Target.ID: susanoo, RemainingDamage: 0 }, "turn 5 Spark can still stop the final 3300-point direct attack");

    ariannaOnField.Attacked = false;
    susanooOnField.Attacked = false;
    var skull = Card(SkullMeister, CardLocation.MonsterZone, defense: 400, position: CardPosition.FaceDownDefence);
    var t7 = new BattleWindow(new[] { ariannaOnField, susanooOnField }, new[] { skull }, 200);
    Check(t7.Lethal && AngelechyBotBrain.ChooseSurvivalResponse(t7, new[] { setSpark, setBook }, true, true, _ => true)
        is { Index: 1, RemainingDamage: 0 }, "at 200 LP, the Book set on turn 6 covers both attackers");
    Check(AngelechyBotBrain.ChooseSurvivalResponse(t7, new[] { bookInHand }, true, true, _ => true) == null,
        "the opponent's turn cannot use Book from the hand");

    var link = Card(1, CardLocation.MonsterZone, 0, controller: 0, attack: 2500, type: CardType.Link);
    var linkOnly = new BattleWindow(new[] { link }, Array.Empty<DynamicCard>(), 2000);
    Check(AngelechyBotBrain.ChooseSurvivalResponse(linkOnly, new[] { setBook, setSpark, sparkInHand }, true, false, _ => true)
        is { Index: 1, Target.ID: 1, RemainingDamage: 0 }, "Book cannot turn a Link face-down, so a set Spark takes the attack");
    Check(AngelechyBotBrain.ChooseSurvivalResponse(linkOnly, new[] { setSpark }, true, false, _ => false) == null,
        "Spark does not pick a publicly untargetable attacker");
}

// Replay 26_12_29-19_31_06, turn 4. Daruma flipped both of these monsters on turn 2.
{
    DynamicCard SetMonster(int id, byte slot, int index) => new()
    {
        ID = id, BaseAttack = 3000, Defense = 2500,
        Position = (byte)CardPosition.FaceDownDefence,
        CurrentCoordinates = new CardCoordinate { Location = (byte)CardLocation.MonsterZone, Sequence = slot },
        ActionIndex = new[] { -1, -1, index }
    };
    var bodies = new[] { SetMonster(Shatranga, 0, 0), SetMonster(Bastion, 2, 1) };
    var enemies = new[]
    {
        new OppTarget { Monster = true, FaceUp = false, Column = 1, Value = 7 },
        new OppTarget { Monster = true, FaceUp = false, Column = 4, Value = 3.5 },
        new OppTarget { Monster = true, Column = 2, Value = 5, Atk = 1500, AttackPosition = false }
    };
    var visibleEnemies = enemies.Select(enemy => new DynamicCard
    {
        ID = enemy.FaceUp ? 73602965 : 0, Attack = enemy.Atk,
        Position = (byte)(enemy.FaceUp ? CardPosition.FaceUpDefence : CardPosition.FaceDownDefence),
        CurrentCoordinates = new CardCoordinate
        {
            Controller = 1, Location = (byte)CardLocation.MonsterZone, Sequence = (byte)(4 - enemy.Column)
        }
    }).ToArray();
    var root = Build(gen, Array.Empty<int>(), placed: new[] { Bastion, Destrier }, opp: enemies,
        mons: bodies.Select(card => new SimMonster
        {
            Id = card.ID, Seq = card.CurrentCoordinates.Sequence, FaceDown = true, Defense = card.Defense
        }).ToArray());
    var ctx = new PlanContext { CanAttackAfter = true, MyLp = 8000, OppLp = 5500 };
    Check(root.AngelechyMonsterCards == 2 &&
          AngelechyPlanner.Plan(root, ctx, step => step.Kind == StepKind.MonsterEffect).First == null,
        "Daruma replay: neither face-down monster has an available effect or counts toward Verdict");

    var header = new OmegaBotWrapper.States.BotStateHeader { CurrentTurn = 4, CurrentPhase = (int)DuelPhase.Main1 };
    var data = new OmegaBotWrapper.States.IdleCmdData { ReposableCards = bodies, CanBattlePhase = true };
    var positionPlanner = new PositionPlanner();
    var trace = new List<string>();
    var action = positionPlanner.Choose(header, data, bodies, visibleEnemies, 8000, 5500,
        (_, _) => 0, (_, _) => false, trace.Add,
        flipEffectGain: body => AngelechyPlanner.FlipEffectGain(root, ctx, body.CurrentCoordinates.Sequence, body.Attack));
    Check(action is { Action: MainAction.Repos, Index: 0 } && trace.Any(s => s.Contains("useful monster effect")) &&
          root.Mons.All(monster => monster.FaceDown),
        "Daruma replay: Flip Summon Shatranga in Main Phase 1 for removal, then re-read the actual board");

    var materialRoot = Build(gen, Array.Empty<int>(), mons: new[]
    {
        new SimMonster { Id = Enlisted }, new SimMonster { Id = Bastion, FaceDown = true, Defense = 2500 }
    });
    Check(AngelechyPlanner.Plan(materialRoot, ctx, step => step.Kind == StepKind.Synchro).First == null,
        "face-down Bastion cannot be planned as Synchro material");
    materialRoot.Mons.Single(monster => monster.Id == Bastion).FaceDown = false;
    Check(AngelechyPlanner.Plan(materialRoot, ctx, step => step.Kind == StepKind.Synchro).First?.Kind == StepKind.Synchro,
        "Bastion can become Synchro material once flipped");
    root.Opp.Clear();
    Check(AngelechyPlanner.FlipEffectGain(root, ctx, 0, 3000) == 0,
        "no early flip for removal without a valid target");

    positionPlanner.Reset();
    root.Opp = enemies.ToList();
    data.ReposableCards = Array.Empty<DynamicCard>();
    Check(positionPlanner.Choose(header, data, bodies, Array.Empty<DynamicCard>(), 8000, 5500,
        (_, _) => 0, (_, _) => false, _ => { },
        flipEffectGain: body => AngelechyPlanner.FlipEffectGain(root, ctx, body.CurrentCoordinates.Sequence, body.Attack)) == null,
        "no flip without permission from Omega");
}

Console.WriteLine(failures == 0 ? "\nAll scenario checks passed." : $"\n{failures} scenario check(s) FAILED.");
return failures == 0 ? 0 : 1;
