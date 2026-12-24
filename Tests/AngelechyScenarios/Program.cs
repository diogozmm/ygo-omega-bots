using BotTest.Game.AI.Opponent;
using System.IO.Compression;
using BotTest.Decks;
using BotTest.Game.AI.Bots.MasterDuel.Angelechy;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using BotTest.Web;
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
    var taken = sim.Opp.Where(o => o.Monster).Select(o => 4 - o.Column).ToHashSet();
    sim.OppFreeZones = Enumerable.Range(0, 5).Where(z => !taken.Contains(z)).ToList();
    sim.OppFreeMmz = sim.OppFreeZones.Count;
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
    t.ExpectSearch("StrategyScore add Verdict", new[] { Problem, Checkker });
    t.Observe(Obs(3, 5, myHand: new[] { Problem, Checkker }));
    Check(t.SearchLocked, "search resolved, nothing chained, nothing new in hand: searches locked (unknown lock effect)");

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

Console.WriteLine(failures == 0 ? "\nAll scenario checks passed." : $"\n{failures} scenario check(s) FAILED.");
return failures == 0 ? 0 : 1;
