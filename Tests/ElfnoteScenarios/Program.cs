using BotTest.Decks;
using BotTest.Game.AI.Bots.MasterDuel.Elfnote;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using BotTest.Web;
using static BotTest.Game.AI.Bots.MasterDuel.Elfnote.ElfnoteCardId;

// Offline scenarios for the Ars Magna Elfnote planner. They build states by hand and check the line the
// planner (and the robust first-play choice) picks. They do not talk to Omega.
//   DOTNET_ROLL_FORWARD=Major dotnet run --project Tests/ElfnoteScenarios

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"   {(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}

var v = ElfnoteVariant.Advanced;

Sim Build(int[] hand, SimMon[]? mons = null, string[]? used = null, int[]? grave = null, OppTarget[]? opp = null)
{
    var sim = new Sim
    {
        Hand = hand.ToList(), Grave = (grave ?? Array.Empty<int>()).ToList(), Used = new HashSet<string>(used ?? Array.Empty<string>()),
        Opp = (opp ?? Array.Empty<OppTarget>()).ToList()
    };
    foreach (var m in mons ?? Array.Empty<SimMon>())
        sim.Mons.Add(m);
    foreach (var p in v.MainDeck)
    {
        int known = sim.Hand.Count(x => x == p.Key) + sim.Grave.Count(x => x == p.Key) + sim.Mons.Count(m => m.Id == p.Key);
        sim.Deck[p.Key] = Math.Max(0, p.Value - known);
    }
    foreach (var p in v.ExtraDeck)
        sim.Extra[p.Key] = Math.Max(0, p.Value - sim.Mons.Count(m => m.Id == p.Key) - sim.Grave.Count(x => x == p.Key));
    return sim;
}

PlanResult Plan(Sim sim, PlanContext? ctx = null) => ElfnotePlanner.Plan(sim, ctx ?? new PlanContext());

void Print(string title, PlanResult r)
{
    Console.WriteLine($"  {title}: stop {r.StopScore:0.0} vs line {r.BestScore:0.0} ({r.Nodes} nodes)");
    Console.WriteLine("        -> " + (r.Steps.Count == 0 ? "(stop)" : string.Join("\n        -> ", r.Steps.Select(s => s.Describe()))));
    if (r.Final != null)
        Console.WriteLine($"        final: monsters [{string.Join(", ", r.Final.Mons.Select(m => PlanStep.Short(m.Id) + (m.Seq == 2 ? " (center)" : "")))}], " +
            $"Rhapsodia {(r.Final.Rhap ? (r.Final.Used.Contains("RHA0") ? "used" : "live") : "-")}, Citrinitas {r.Final.CitrinitasUp}, hand [{string.Join(", ", r.Final.Hand.Select(PlanStep.Short))}], draws {r.Final.Draws}");
}

int Index(PlanResult r, Func<PlanStep, bool> match) => r.Steps.FindIndex(s => match(s));
bool Has(PlanResult r, StepKind kind, int card = 0) => r.Steps.Any(s => s.Kind == kind && (card == 0 || s.Card == card || s.Choice == card));
int[] Traps = { AshBlossom, GhostOgre, InfiniteImpermanence, Nibiru };

/// <summary>The bot's robust first play for an opponent model (same code path as ElfnoteBotBrain.ChooseRobustLine).</summary>
(PlanStep? First, LineAssessment<Sim, PlanStep>? Best, IReadOnlyList<LineAssessment<Sim, PlanStep>> Ranked, long Ms) Robust(Sim root, OpponentModel model)
{
    var ctx = new PlanContext();
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var plan = ElfnotePlanner.Plan(root.Clone(), ctx);
    var chances = model.Chances();
    if (model.ChanceAny() < 0.05 || chances.Count == 0)
        return (plan.First, null, Array.Empty<LineAssessment<Sim, PlanStep>>(), watch.ElapsedMilliseconds);
    var candidates = ElfnotePlanner.Candidates(root, ctx, plan, 4, 2500);
    var ranked = RobustLineSelector.Rank(new ElfnoteRobustAdapter(ctx, 2000), candidates, chances);
    watch.Stop();
    return (ranked[0].Line.Steps[0], ranked[0], ranked, watch.ElapsedMilliseconds);
}

OpponentModel Model(Matchup matchup, int hand)
{
    var m = new OpponentModel();
    m.Observe(matchup, hand, 0, Array.Empty<int>());
    return m;
}

// ---------------------------------------------------------------- 0. Registration and decklist
Console.WriteLine("0. Registration / decklist");
{
    var def = DeckCatalog.Definitions.FirstOrDefault(d => d.DeckName == "Ars Magna Elfnote");
    Check(def != null && def.FormatId == "MasterDuel" && def.DeckId == MasterDuelDeck.ArsMagnaElfnote.ToString(), "selector lists 'Ars Magna Elfnote' under Master Duel");
    var decoded = DeckHash.Decode(DeckManager.GetDeckHash(MasterDuelDeck.ArsMagnaElfnote));
    int Original(int id) => id == AshBlossomAlt ? AshBlossom : id;
    var mainExtra = decoded.MainAndExtra.Select(Original).ToList();
    int main = mainExtra.Count(v.MainDeck.ContainsKey), extra = mainExtra.Count(v.ExtraDeck.ContainsKey);
    Check(main == 41 && extra == 15 && decoded.Side.Count == 15, $"hash decodes to {main} Main / {extra} Extra / {decoded.Side.Count} Side");
    Check(v.MainDeck.All(p => mainExtra.Count(id => id == p.Key) == p.Value) && v.ExtraDeck.All(p => mainExtra.Count(id => id == p.Key) == p.Value),
        "every copy count in ElfnoteCardId matches the registered hash (alt-art Ash compared as Ash)");
    Check(decoded.MainAndExtra.Contains(AshBlossomAlt), "the hash keeps the alt-art Ash id 14558128 from the export");
    Check(mainExtra.Count(id => id == DrollAndLockBird) <= 1 && mainExtra.Count(id => id == Terminus) <= 1, "Advanced limits: Droll and Terminus at 1 (banlist TCG 19.10.2026)");
}

// ---------------------------------------------------------------- 1. Main openings
Console.WriteLine("\n1. Lucina + 4 hand traps (user line 1: Lucina -> Patron -> Strelitzia -> Fortuna -> Rhapsodia -> Purification -> Theorealized Medius -> Past Lull)");
{
    var r = Plan(Build(new[] { Lucina }.Concat(Traps).ToArray()));
    Print("going first", r);
    Check(r.Steps.Count > 0 && r.Steps[0].Kind == StepKind.SummonProc && r.Steps[0].Card == Lucina, "opens with Lucina's procedure in the center");
    Check(Index(r, s => s.Kind == StepKind.LucinaSearch && s.Choice == ElfnotePatron) >= 0, "Lucina searches Elfnote Power Patron");
    Check(Index(r, s => s.Kind == StepKind.NormalSummon && s.Card == ElfnotePatron) > Index(r, s => s.Kind == StepKind.LucinaSearch), "the Normal Summon puts the Patron on the field");
    Check(Has(r, StepKind.Synchro, Strelitzia) && Has(r, StepKind.TPatronMaterial), "Lucina + Patron make Strelitzia and the Patron searches from the GY");
    Check(Has(r, StepKind.FortunaPlace), "Fortuna places Rhapsodia");
    int link = Index(r, s => s.Kind == StepKind.Link && s.Card == PurificationPowerPatron);
    Check(link > 0 && Index(r, s => s.Kind == StepKind.TPurification && s.Choice == TheorealizedMedius) > link, "Purification searches Theorealized Medius");
    Check(Index(r, s => s.Kind == StepKind.PastLull) > Index(r, s => s.Kind == StepKind.TheoSummon && s.Choice == PastLull), "Theorealized Medius adds Past Lull, Past Lull summons Medius the Pure");
    Check(Has(r, StepKind.TTheoBanish), "a face-up banish makes Theorealized Medius add an Ars Magna card");
    int ns = Index(r, s => s.Kind == StepKind.NormalSummon);
    int firstLink = Index(r, s => s.Kind == StepKind.Link);
    Check(!r.Steps.Take(Math.Max(0, firstLink)).Any(s => s.Kind == StepKind.Link), "no Link while Elfnote Power Patron is face-up (lock respected by construction)");
    Check(r.Final!.Hand.Count(Traps.Contains) == 4, "all 4 hand traps kept for the opponent's turn");
    Check(r.Final.Mons.Count >= 3, "ends with 3+ monsters");
    _ = ns;
}

Console.WriteLine("\n2. Medius the Pure + 4 hand traps (user line 2: Medius -> Patron -> Pluto -> Medius revives -> Purification -> Theorealized Medius)");
{
    var r = Plan(Build(new[] { MediusThePure }.Concat(Traps).ToArray()));
    Print("going first", r);
    Check(r.Steps.Count >= 3 && r.Steps[0].Kind == StepKind.NormalSummon && r.Steps[0].Card == MediusThePure, "Normal Summons Medius");
    Check(r.Steps[1].Kind == StepKind.TMedius && r.Steps[1].Choice == ElfnotePatron && r.Steps[1].Option, "Medius Special Summons Elfnote Power Patron from the Deck");
    Check(Index(r, s => s.Kind == StepKind.Synchro && s.Card == Pluto) == 2, "Medius + Patron make Pluto");
    Check(Has(r, StepKind.MediusGrave), "Medius revives itself from the GY");
    Check(Has(r, StepKind.Link, PurificationPowerPatron) && Has(r, StepKind.TPurification, TheorealizedMedius), "Purification searches Theorealized Medius");
    Check(Has(r, StepKind.TTheoBanish), "the Ars Magna part follows");
    Check(r.Final!.Hand.Count(Traps.Contains) == 4, "hand traps kept");
}

Console.WriteLine("\n3. Hand that only reaches one engine: Fortuna + 4 hand traps");
{
    var r = Plan(Build(new[] { Fortuna }.Concat(Traps).ToArray()));
    Print("going first", r);
    Check(Has(r, StepKind.SummonProc, Fortuna) && Has(r, StepKind.FortunaPlace), "Fortuna to the center places Rhapsodia");
    Check(!r.Steps.Any(s => s.Kind is StepKind.Synchro or StepKind.Link), "no Synchro / Link is invented without a Tuner or a second monster");
    Check(r.Final!.Hand.Count(Traps.Contains) == 4, "hand traps kept");
}

// ---------------------------------------------------------------- 4. Replanning after a negation
Console.WriteLine("\n4. Replanning after negation");
{
    // Lucina's search was hit by Ash: Lucina is in the center, LUC0 spent. Medius in hand.
    var lucina = new SimMon { Id = Lucina, Seq = 2 };
    var r = Plan(Build(new[] { MediusThePure, GhostOgre, InfiniteImpermanence, Nibiru }, mons: new[] { lucina }, used: new[] { "PROC" + Lucina, "LUC0" }));
    Print("Lucina's search negated, Medius in hand", r);
    Check(r.Steps.Count > 0 && r.Steps[0].Kind == StepKind.NormalSummon && r.Steps[0].Card == MediusThePure, "re-plans through Medius the Pure");
    Check(!Has(r, StepKind.LucinaSearch), "never re-plans the spent Lucina search");

    // Medius' trigger was negated by Impermanence: Medius on the field, MED0 spent, Lucina in hand.
    var medius = new SimMon { Id = MediusThePure, Seq = 1, Negated = true };
    var r2 = Plan(Build(new[] { Lucina, GhostOgre, AshBlossom, Nibiru }, mons: new[] { medius }, used: new[] { "MED0" }));
    var sim2 = Build(new[] { Lucina, GhostOgre, AshBlossom, Nibiru }, mons: new[] { medius }, used: new[] { "MED0" });
    sim2.NsUsed = true;
    r2 = Plan(sim2);
    Print("Medius negated after its Normal Summon, Lucina in hand", r2);
    Check(Has(r2, StepKind.SummonProc, Lucina) && Has(r2, StepKind.LucinaSearch), "falls back to the Lucina engine");
    Check(!Has(r2, StepKind.TMedius), "the negated Medius trigger is not planned again");
    Check(!r2.Steps.Any(s => s.Kind == StepKind.NormalSummon), "no second Normal Summon");
}

// ---------------------------------------------------------------- 5. Droll
Console.WriteLine("\n5. Droll & Lock Bird resolved: searches dead");
{
    var sim = Build(new[] { Lucina, MediusThePure, GhostOgre, AshBlossom, Nibiru });
    sim.SearchLocked = true;
    var r = Plan(sim);
    Print("search-locked", r);
    var line = ElfnotePlanner.LineOf(r);
    Check(line != null && line.Steps.All(s => (s.Tags & StepTags.DeckSearch) == 0), "no step adds a card from the Deck");
    Check(r.Steps.Any(s => s.Kind == StepKind.TMedius && s.Option), "Deck summons (Medius -> Patron) still run");
    Check(r.Final!.Mons.Count >= 2, "still builds a board from summons");
}

// ---------------------------------------------------------------- 6. Likely hand trap vs empty hand
Console.WriteLine("\n6. Robust first play: Lucina + Medius + Ghost Ogre + Ash + Nibiru");
{
    int[] hand = { Lucina, MediusThePure, GhostOgre, AshBlossom, Nibiru };
    var plain = Plan(Build(hand));
    Print("plain best line", plain);
    Check(plain.First?.Kind == StepKind.NormalSummon && plain.First.Card == MediusThePure, "without interruptions the best line opens with Medius the Pure");
    var empty = Robust(Build(hand), Model(Matchup.SkyStriker, 0));
    Check(empty.Best == null && empty.First?.Describe() == plain.First?.Describe(), $"opponent with an empty hand: the opening does not change ({empty.First?.Describe()})");
    var sky = Robust(Build(hand), Model(Matchup.SkyStriker, 6));
    Console.WriteLine("        Sky Striker, 6 cards:\n          " + string.Join("\n          ", sky.Ranked.Select(a => a.Describe(s => s.Describe()))));
    Check(sky.First?.Kind == StepKind.SummonProc && sky.First.Card == Lucina, $"Ash / Impermanence likely: opens with Lucina instead ({sky.First?.Describe()})");
    var medius = sky.Ranked.First(a => a.Line.Steps[0].Card == MediusThePure);
    var lucina = sky.Ranked.First(a => a.Line.Steps[0].Card == Lucina);
    Check(medius.Outcomes.Any(o => o.Kind == InterruptionKind.DeckAccess && o.StepLabel.StartsWith("TMedius")), "the Medius opening loses the line to Ash on its trigger");
    var ashOnly = RobustLineSelector.Assess(new ElfnoteRobustAdapter(new PlanContext(), 2000), lucina.Line,
        new Dictionary<InterruptionKind, double> { [InterruptionKind.DeckAccess] = 1 }, new RobustOptions { HoldChance = 0 });
    Check(lucina.Outcomes.Any(o => o.StepLabel.Contains("-> MonsterEffect on TMedius") && o.Value < ashOnly.RobustValue),
        "after Ash on Lucina a second interruption can still stop the Medius recovery");
    Check(ashOnly.Outcomes.Single().StepLabel.StartsWith("LucinaSearch") && ashOnly.RobustValue >= lucina.FullValue - 1.5,
        "Lucina's search is the bait: Ash on it costs little, Medius is still in hand");
    Check(sky.Ms < 1500, $"robust choice under 1.5 s ({sky.Ms} ms)");
}

// ---------------------------------------------------------------- 7. Matchups
Console.WriteLine("\n7. Matchups: same hand vs Sky Striker (Ash / Nibiru / Droll / Impermanence) and Lunalight (Fuwalos / Purulia / Ash / Droll)");
{
    int[] hand = { Lucina, MediusThePure, GhostOgre, AshBlossom, Nibiru };
    var sky = Robust(Build(hand), Model(Matchup.SkyStriker, 6));
    var luna = Robust(Build(hand), Model(Matchup.Lunalight, 6));
    Console.WriteLine($"        Sky Striker: {Model(Matchup.SkyStriker, 6).Explain()}\n          " + string.Join("\n          ", sky.Ranked.Select(a => a.Describe(s => s.Describe()))));
    Console.WriteLine($"        Lunalight:   {Model(Matchup.Lunalight, 6).Explain()}\n          " + string.Join("\n          ", luna.Ranked.Select(a => a.Describe(s => s.Describe()))));
    var skyChances = Model(Matchup.SkyStriker, 6).Chances();
    var lunaChances = Model(Matchup.Lunalight, 6).Chances();
    Check(skyChances.ContainsKey(InterruptionKind.SummonCount) && !lunaChances.ContainsKey(InterruptionKind.SummonCount), "Nibiru only counts against Sky Striker");
    Check(lunaChances.GetValueOrDefault(InterruptionKind.SummonDraw) > 0.5, "Lunalight: Fuwalos / Purulia likely (each summon gives them a card)");
    Check(sky.Best!.Outcomes.Any(o => o.Kind == InterruptionKind.SummonCount), "Sky Striker: the line is judged against Nibiru on the 5th summon");
    Check(luna.Best!.Outcomes.Any(o => o.Kind == InterruptionKind.SummonDraw), "Lunalight: the line is judged against Mulcharmy draws");
    Check(sky.Ms < 1500 && luna.Ms < 1500, $"both choices under 1.5 s ({sky.Ms} / {luna.Ms} ms)");
}

// Client replay 26_11_15-12_19_22, turn 1.
{
    var result = Robust(Build(new[] { MediusThePure, Nibiru, Terminus, Vidolium, Regina }), Model(Matchup.Unknown, 5));
    Check(result.First?.Kind == StepKind.Terminus && result.Best!.Line.Steps.Any(s => s.Kind == StepKind.TMedius),
        "replay: open Terminus before the Medius trigger");
    Check(result.Ms < 1500, $"replay decision under 1.5 s ({result.Ms} ms)");
}
// 26_11_15-12_19_22: Omega offered Archethys, but none of the projected Links.
{
    var offered = ElfnoteBotBrain.SummonFilter(null, new[] { new OmegaBotWrapper.Struct.DynamicCard { ID = Archethys } });
    var root = Build(Array.Empty<int>(), mons: new[] { new SimMon { Id = MediusThePure, Seq = 0, BanishOnLeave = true },
        new SimMon { Id = Pluto, Seq = 1 } }, used: new[] { "MED0", "MED1" });
    var result = ElfnotePlanner.Plan(root, new PlanContext(), offered);
    Check(result.First?.Kind == StepKind.Synchro && result.First.Card == Archethys, "pick the offered Synchro on the first planning pass");
    Check(new[] { PurificationPowerPatron, SpLittleKnight, DharcGloomy }.All(id => !offered(new PlanStep { Kind = StepKind.Link, Card = id })),
        "exclude all three unavailable Links together");
    Check(offered(new PlanStep { Kind = StepKind.Terminus, Card = Terminus }), "summon availability does not suppress spells");
    var kagari = new OmegaBotWrapper.Struct.DynamicCard { ID = 63288574 };
    var grave = new[] { new OmegaBotWrapper.Struct.DynamicCard { ID = 26077387 } };
    Check(ElfnoteBotBrain.OpensFieldForRaye(kagari, 1, grave), "12_11_58: keep the last S:P against Kagari with Raye in the GY");
    Check(!ElfnoteBotBrain.OpensFieldForRaye(kagari, 2, grave) &&
        !ElfnoteBotBrain.OpensFieldForRaye(kagari, 1, Array.Empty<OmegaBotWrapper.Struct.DynamicCard>()), "allow removal behind a blocker or without Raye");
}

{
    var zones = new Sim();
    zones.EnemyZone(6, 0);
    Check(zones.Place(PurificationPowerPatron)?.Seq == 6, "opposing extra zone mirrored before Link summon");
    Check(zones.LinkZone() == 3, "Purification opens only the column below it");
    zones.Mons.Add(new SimMon { Id = Lucina, Seq = 3 });
    Check(zones.LinkZone() == -1, "an unrelated empty main zone is illegal");
    zones.EnemyZone(6, 64);
    Check(zones.Clone().LinkZone() == 2, "opponent top-left arrow opens our center");
    zones.Opp.Add(new OppTarget { Monster = true, Seq = 6, Markers = 64, Value = 5 });
    ElfnotePlanner.RemoveBest(zones, o => o.Monster, 1);
    Check(zones.LinkZone() == -1 && zones.EnemyExtraMask == 0, "removed enemy Link stops opening the center");
    var locked = Build(Array.Empty<int>());
    locked.JunoldoScale = true;
    locked.Pending.Add(new Trig(StepKind.TJunoldo, Junoldo));
    locked.Pending.Add(new Trig(StepKind.TArchethys, Archethys, 2));
    var lockedPlan = ElfnotePlanner.Plan(locked, new PlanContext { SearchLocked = true });
    Check(!lockedPlan.Steps.Any(t => t.Kind is StepKind.TJunoldo or StepKind.TArchethys), "Droll blocks both draw triggers");
    var expired = new PlanContext { Deadline = 1 };
    Check(expired.With(100, false).Expired && ElfnotePlanner.Plan(Build(new[] { Lucina }), expired).First == null,
        "replans inherit a single expired decision deadline");
}

Console.WriteLine(failures == 0 ? "\nAll scenarios passed." : $"\n{failures} check(s) failed.");
return failures == 0 ? 0 : 1;
