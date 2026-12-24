using System.IO.Compression;
using BotTest.Decks;
using BotTest.Game.AI.Bots.MasterDuel.PowerPatron;
using BotTest.Web;
using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

// Offline scenarios for the Power Patron route planner. They build public states by hand and check the route the
// planner picks before and after the connection point is interrupted. They do not talk to Omega.
//   DOTNET_ROLL_FORWARD=Major dotnet run --project Tests/PowerPatronScenarios

int failures = 0;
var v = PowerPatronVariant.Advanced;

void Check(bool ok, string what)
{
    Console.WriteLine($"   {(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}

PlanInput State(int[] hand, bool nsUsed = false, string[]? used = null, bool mediusOnField = false, bool searchLocked = false,
    int[]? outOfDeck = null, bool coreInProgress = false)
{
    var s = new PlanInput { Hand = hand.ToList(), NormalSummonAvailable = !nsUsed, MediusOnField = mediusOnField, SearchLocked = searchLocked, CoreInProgress = coreInProgress };
    foreach (var pair in v.MainDeck)
    {
        int known = hand.Count(id => id == pair.Key || (pair.Key == AshBlossom && id == AshBlossomAlt)) + (mediusOnField && pair.Key == MediusThePure ? 1 : 0) +
            (outOfDeck ?? Array.Empty<int>()).Count(id => id == pair.Key);
        s.Deck[pair.Key] = Math.Max(0, pair.Value - known);
    }
    foreach (var id in v.ExtraDeck.Keys)
        s.ExtraAvailable.Add(id);
    foreach (var u in used ?? Array.Empty<string>())
        s.Used.Add(u);
    return s;
}

void Print(string title, RoutePlan plan)
{
    Console.WriteLine($"  {title}: {plan.Describe()}");
    Console.WriteLine($"        considered: {string.Join("; ", plan.Considered.OrderByDescending(o => o.Value).Select(o => $"{o.Route} {o.Value:0.0}"))}");
    if (plan.TreasureTarget != 0 || plan.KeepForOpponent.Count > 0)
        Console.WriteLine($"        Treasure -> {(plan.TreasureTarget == 0 ? "kept" : PowerPatronNames.Of(plan.TreasureTarget))}, Nervedo summons {PowerPatronNames.Of(plan.NervedoSummon)}, keeps [{string.Join(", ", plan.KeepForOpponent.Select(PowerPatronNames.Of))}]");
}

string medius0 = $"{MediusThePure}:0";

// ---------------------------------------------------------------- 0. Registration and decklist
Console.WriteLine("0. Registration / decklist");
{
    var defs = DeckCatalog.Definitions.Select(d => d.DeckName).ToList();
    Check(defs.Contains("Power Patron Ars Magna Artmage"), "selector lists \"Power Patron Ars Magna Artmage\"");
    const string userCode = "M+dv/LaQuUSQn+nM7GxG4cnGLCC8az4XIwzvzZ7LtHzZHIaC6RdYQVhqWRbr/kJNphb5T6x3V25nNmVvZoLhDcr3GGA46HsXMwz/7ZzDyhVewvJOTpCh4qoFU46KAZP21udM+hPbGQWjJ8CxksdMBhiOT89gnZS4kunmqSIWMD47j9FkqyHzVh9tlnNMZ5kVdW8yGh5+w/zRq5E1PDGF+ZVDFMPVCU8ZeZjsGHRnBTKektrPeCH6CQMMbzrJyQLDLmtZWGF4wRQWpt8sFUy6cx/Cce7MkyygcAEA";
    Check(DeckManager.GetDeckHash(MasterDuelDeck.PowerPatron) == userCode, "registered hash is the exact Omega export code");
    var raw = Inflate(userCode);
    int meCount = raw[0], sideCount = raw[1];
    var ids = Enumerable.Range(0, meCount).Select(i => BitConverter.ToInt32(raw, 2 + i * 4)).ToList();
    int main = ids.Count(id => v.MainDeck.ContainsKey(id) || id == AshBlossomAlt), extra = ids.Count(id => v.ExtraDeck.ContainsKey(id));
    Check(main == 40 && extra == 15 && sideCount == 15, $"code decodes to {main} Main / {extra} Extra / {sideCount} Side");
    bool countsMatch = v.MainDeck.All(p => ids.Count(id => id == p.Key || (p.Key == AshBlossom && id == AshBlossomAlt)) == p.Value) && v.ExtraDeck.All(p => ids.Count(id => id == p.Key) == p.Value);
    Check(countsMatch, "every copy count in PowerPatronVariant matches the code");
}

// ---------------------------------------------------------------- 1. Engine access
Console.WriteLine("\n1. Engine access: which hands reach Medius / Power Patron / Ars Magna / Artmage");
{
    var p = PowerPatronPlanner.Plan(State(new[] { MediusThePure, Impasto, AshBlossom, InfiniteImpermanence, GhostOgre }));
    Print("Medius + S/T", p);
    Check(p.Route == Route.MediusCore && p.Value > 11, "Medius + a S/T to discard: core line with Non-Finito / Impasto insurance");

    p = PowerPatronPlanner.Plan(State(new[] { Terminus, AshBlossom, GhostOgre, MulcharmyFuwalos, DrollAndLockBird }));
    Print("Terminus only", p);
    Check(p.Route == Route.TerminusToMedius && p.TerminusAdd == MediusThePure, "Terminus adds Medius (DARK Fairy) to reach the connection point");

    p = PowerPatronPlanner.Plan(State(new[] { ArsCorruption, AshBlossom, GhostOgre, InfiniteImpermanence, MulcharmyFuwalos }));
    Print("Ars Magna only", p);
    Check(p.Route == Route.ArsMagnaToMedius, "Corruption -> Citrinitas -> Medius: Ars Magna reaches the Power Patron engine");

    p = PowerPatronPlanner.Plan(State(new[] { PendulumTreasure, AshBlossom, GhostOgre, InfiniteImpermanence, Theorealize }));
    Print("Treasure only", p);
    Check(p.Route == Route.TreasureToMedius && p.TreasureTarget == Vidolium, "Treasure -> Vidolium (search Terminus) -> Medius");

    p = PowerPatronPlanner.Plan(State(new[] { ArtmagePowerPatron, Nervedo, AshBlossom, GhostOgre, InfiniteImpermanence }));
    Print("Artmage only", p);
    Check(p.Route == Route.ArtmagePatronHand, "Artmage Power Patron + Nervedo: Artmage engine alone (Non-Finito + Impasto)");

    p = PowerPatronPlanner.Plan(State(new[] { PastLull, Citrinitas, AshBlossom, GhostOgre, InfiniteImpermanence }));
    Print("Past Lull + Citrinitas", p);
    Check(p.Route == Route.PastLullToMedius, "Citrinitas (Artmage/DoomZ/Elfnote card) enables Past Lull -> Medius from the Deck");

    p = PowerPatronPlanner.Plan(State(new[] { Terminus, ArsCorruption, AshBlossom, GhostOgre, InfiniteImpermanence }, searchLocked: true));
    Print("Droll resolved (searches dead)", p);
    Check(p.Route is not (Route.TerminusToMedius or Route.ArsMagnaToMedius or Route.ArsMagnaOnly), "no search route after Droll & Lock Bird");
}

// ---------------------------------------------------------------- 2. Two similar hands, connection point interrupted
Console.WriteLine("\n2. Connection point interrupted (Ash Blossom on Medius' Nervedo summon)");
{
    int[] handA = { MediusThePure, PendulumTreasure, AshBlossom, InfiniteImpermanence, GhostOgre };
    int[] handB = { MediusThePure, DrollAndLockBird, AshBlossom, InfiniteImpermanence, GhostOgre };

    var beforeA = PowerPatronPlanner.Plan(State(handA));
    Print("Hand A before", beforeA);
    Check(beforeA.Route == Route.MediusCore && beforeA.TreasureTarget == 0, "A: starts with Medius and keeps Pendulum Treasure as the backup route");

    // After: Medius was Normal Summoned, its effect was used (negated), Medius is on the field.
    int[] afterHandA = handA.Where(id => id != MediusThePure).ToArray();
    var afterA = PowerPatronPlanner.Plan(State(afterHandA, nsUsed: true, used: new[] { medius0 }, mediusOnField: true));
    Print("Hand A after Ash", afterA);
    Check(afterA.Route == Route.TreasureArtmageFusion, "A: re-routes through Treasure -> Nervedo (ED) -> Artmage Power Patron -> Artmage Diactorus");
    Check(afterA.TreasureTarget == Nervedo && afterA.NervedoSummon == ArtmagePowerPatron, "A: Treasure places Nervedo, Nervedo summons Artmage Power Patron");

    var beforeB = PowerPatronPlanner.Plan(State(handB));
    Print("Hand B before", beforeB);
    Check(beforeB.Route == Route.MediusCore, "B: same opening (Medius)");
    int[] afterHandB = handB.Where(id => id != MediusThePure).ToArray();
    var afterB = PowerPatronPlanner.Plan(State(afterHandB, nsUsed: true, used: new[] { medius0 }, mediusOnField: true));
    Print("Hand B after Ash", afterB);
    Check(afterB.Route == Route.Preserve, "B: no route left -> preserve resources");
    Check(afterB.KeepForOpponent.Contains(InfiniteImpermanence) && afterB.KeepForOpponent.Contains(GhostOgre) && afterB.KeepForOpponent.Contains(DrollAndLockBird),
        "B: keeps Impermanence (Set), Ghost Ogre and Droll for the opponent's turn");
    Check(afterB.TreasureTarget == 0, "B: spends nothing else");
}

// ---------------------------------------------------------------- 3. Chain already running
Console.WriteLine("\n3. Core line in progress");
{
    var p = PowerPatronPlanner.Plan(State(new[] { PendulumTreasure, AshBlossom }, nsUsed: true, used: new[] { medius0 }, mediusOnField: true, coreInProgress: true));
    Print("Nervedo / Non-Finito on the field", p);
    Check(p.Route == Route.MediusCore, "keeps continuing the Power Patron chain instead of switching routes");
}

 // ---------------------------------------------------------------- 4. Live regression (duel 3, turn 3)
Console.WriteLine("\n4. Second Medius in hand while the first is still on the field");
{
    var p = PowerPatronPlanner.Plan(State(new[] { MediusThePure, ArtmagePowerPatron, GhostOgre }, mediusOnField: true));
    Print("Medius on field + Medius in hand, new turn", p);
    Check(p.Route == Route.MediusCore, "a Medius already on the field does not block Normal Summoning the one in hand");
}

// ---------------------------------------------------------------- Robust route choice (OpponentModel + RobustLineSelector)
Console.WriteLine("\nR. Robust route choice");
{
    var K = (BotTest.Game.AI.Opponent.InterruptionKind k, double p) => new Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double> { [k] = p };
    void Show(string title, int[] hand, Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double> chances)
    {
        var plain = PowerPatronPlanner.Plan(State(hand));
        var robust = PowerPatronPlanner.Plan(State(hand), chances);
        Console.WriteLine($"  {title}: plain {plain.Route} {plain.Value:0.0} | robust {robust.Route}");
        Console.WriteLine($"        {robust.RobustLog}");
    }
    var ash = K(BotTest.Game.AI.Opponent.InterruptionKind.DeckAccess, 0.6);
    var imp = K(BotTest.Game.AI.Opponent.InterruptionKind.MonsterEffect, 0.6);
    var droll = K(BotTest.Game.AI.Opponent.InterruptionKind.SearchLock, 0.6);
    var none = new Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double>();
    RoutePlan Robust(int[] hand, Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double> chances, string title)
    {
        var r = PowerPatronPlanner.Plan(State(hand), chances);
        Console.WriteLine($"  {title}: {r.Route}\n        {r.RobustLog}");
        return r;
    }
    Check(PowerPatronVariant.Advanced.RobustPlanning, "robust route choice is on");

    int[] patronHand = { MediusThePure, ArtmagePowerPatron, Nervedo, Impasto, AshBlossom };
    Check(PowerPatronPlanner.Plan(State(patronHand)).Route == Route.MediusCore && Robust(patronHand, ash, "Medius + Patron + Nervedo, likely Ash").Route == Route.ArtmagePatronHand,
        "likely Ash and no backup after a negated Medius: plays the Artmage Power Patron route, which Ash cannot stop");
    Check(PowerPatronPlanner.Plan(State(patronHand), none).Route == Route.MediusCore, "nothing likely: same route as the plain planner (Medius core)");

    int[] treasureHand = { MediusThePure, PendulumTreasure, Impasto, GhostOgre, InfiniteImpermanence };
    var t = Robust(treasureHand, ash, "Medius + Treasure, likely Ash");
    Check(t.Route == Route.TreasureToMedius, "likely Ash with Medius + Treasure: Vidolium's search goes first as bait, Medius's effect after it");
    Check(Robust(treasureHand, imp, "Medius + Treasure, likely Impermanence").Route == Route.MediusCore,
        "likely Impermanence: both routes end on Medius's effect, so the stronger core route stays");

    int[] alone = { MediusThePure, Impasto, AshBlossom, InfiniteImpermanence, GhostOgre };
    Check(Robust(alone, ash, "Medius alone, likely Ash").Route == Route.MediusCore, "likely Ash but no other route: still plays Medius (stopping is worse)");
}

// Client replay 26_11_15-11_07_22, turn 1. Ash on Terminus, then Impermanence on Medius.
{
    var hand = new[] { InfiniteImpermanence, Terminus, ArsCorruption, Finmel, DrollAndLockBird };
    var plan = PowerPatronPlanner.Plan(State(hand), new Dictionary<BotTest.Game.AI.Opponent.InterruptionKind, double>
    {
        [BotTest.Game.AI.Opponent.InterruptionKind.DeckAccess] = 1,
        [BotTest.Game.AI.Opponent.InterruptionKind.MonsterEffect] = 1
    });
    Check(plan.RobustLog.Contains("Terminus: add Medius -> MonsterEffect on Medius: SS Nervedo"),
        "replay: after Ash on Terminus the Ars Magna recovery exposes Medius to Impermanence");
    var afterAsh = State(new[] { InfiniteImpermanence, ArsCorruption, Finmel, DrollAndLockBird }, used: new[] { $"{Terminus}:0" }, outOfDeck: new[] { Terminus });
    Check(PowerPatronPlanner.Plan(afterAsh).Route == Route.ArsMagnaToMedius, "replay: pivot to Corruption after losing Terminus");
    var afterBoth = State(new[] { InfiniteImpermanence, Finmel, DrollAndLockBird }, nsUsed: true, mediusOnField: true, used: new[] { medius0, $"{Terminus}:0" });
    Check(PowerPatronPlanner.Plan(afterBoth).Route != Route.MediusCore, "the negated Medius cannot start the core again");
}
// 26_11_14-22_36_06: Beyond found Junoldo, but Terminus did not offer Vidolium.
{
    bool Pair(int[] cards, int inDeck, bool spent = false) =>
        PowerPatronBotBrain.CanCompleteScales(cards, id => id == inDeck ? 1 : 0, spent);
    Check(!Pair(new[] { Terminus }, Vidolium), "Terminus is not a second scale");
    Check(!Pair(new[] { Junoldo }, Nervedo), "two low scales cannot lift the Beyond lock");
    Check(Pair(new[] { Junoldo }, Vidolium) && Pair(new[] { Vidolium }, Jupredo), "complete either half using a remaining copy");
    Check(!Pair(new[] { Vidolium, Junoldo }, Nervedo) && !Pair(new[] { Junoldo }, Vidolium, true),
        "skip the lock with complete scales or after the Pendulum Summon");
    var continuation = PowerPatronPlanner.Plan(State(new[] { Terminus, GhostOgre }, nsUsed: true, coreInProgress: true));
    Check(continuation.TerminusAdd == TheorealizedMedius, "plan the extender offered by Terminus instead of promising Vidolium");
}

{
    var initial = State(new[] { MediusThePure, PendulumTreasure, Junoldo });
    var steps = PowerPatronRobust.StepsFor(Route.MediusCore, initial);
    var state = initial;
    foreach (var step in steps)
    {
        if (step.Label == "Beyond: missing scale")
        {
            var stopped = step.Stopped!(state);
            Check(stopped.Lp == 6800 && !stopped.InHand(Vidolium) && stopped.IsUsed(BeyondThePendulum, 0),
                "stopped Beyond pays 1200 without granting a scale");
        }
        if (step.Label == "Non-Finito: Set Impasto")
            Check(!step.Stopped!(state).ImpastoReady, "negated Non-Finito does not insure the fifth summon");
        state = step.After?.Invoke(state) ?? state;
    }
    Check(state.ImpastoReady && state.PendulumUsed && state.Low && state.High && state.Lp == 6800,
        "Medius reaches Impasto, both scales and the Pendulum Summon");
    Check(steps.Last().Bodies == 2 && state.NervedoUp && state.JupredoUp, "both simultaneous summons count for Nibiru");
    Check(initial.Hand.Count == 3 && !initial.CoreInProgress, "route simulation does not spend the real hand");
    initial.Lp = 1200;
    Check(!PowerPatronRobust.StepsFor(Route.MediusCore, initial).Any(t => t.Label == "Beyond: missing scale"), "never pay the last 1200 LP");
    initial.Lp = 8000; initial.SearchLocked = true;
    Check(!PowerPatronRobust.StepsFor(Route.MediusCore, initial).Any(t => t.Label.StartsWith("Beyond:")), "Droll closes the missing-scale route");
}

Console.WriteLine(failures == 0 ? "\nAll scenario checks passed." : $"\n{failures} scenario check(s) FAILED.");
return failures == 0 ? 0 : 1;

static byte[] Inflate(string hash)
{
    using var input = new MemoryStream(Convert.FromBase64String(hash));
    using var deflate = new DeflateStream(input, CompressionMode.Decompress);
    using var output = new MemoryStream();
    deflate.CopyTo(output);
    return output.ToArray();
}
