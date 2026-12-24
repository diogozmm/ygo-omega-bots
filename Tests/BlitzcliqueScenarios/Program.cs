using OmegaBotWrapper.States;
using BotTest.Game.AI.Brains;
using OmegaBotWrapper.Struct;
using OmegaBotWrapper.Enum;
using BotTest.Decks;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using BotTest.Web;

// Offline scenarios for the Blitzclique brain (Advanced + Genesys): registration, the action profiles used by
// robust scoring, and the ordering RobustScoring gives against likely interruptions. They do not talk to Omega.
//   DOTNET_ROLL_FORWARD=Major dotnet run --project Tests/BlitzcliqueScenarios

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"   {(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}

Console.WriteLine("0. Registration / decklists");
{
    var names = DeckCatalog.Definitions.Select(d => d.DeckName).ToList();
    foreach (var (deck, variant) in new[] { (MasterDuelDeck.Blitzclique, BlitzcliqueVariant.Advanced), (MasterDuelDeck.BlitzcliqueGenesys, BlitzcliqueVariant.Genesys) })
    {
        Check(names.Contains(variant.Name), $"selector lists \"{variant.Name}\"");
        // Alternate-art printings in the export code (Omega lists them with the original as alias).
        var alias = new Dictionary<int, int> { [14558128] = 14558127, [81439174] = 81439173 };
        var ids = DeckHash.Decode(DeckManager.GetDeckHash(deck)).MainAndExtra.Select(id => alias.GetValueOrDefault(id, id)).ToList();
        bool counts = variant.MainDeck.All(pair => ids.Count(id => id == pair.Key) == pair.Value);
        Check(counts && variant.MainDeck.Values.Sum() == 40, $"{variant.Name}: every Main Deck count in the variant matches the registered code (40 cards)");
        Check(variant.RobustPlanning, $"{variant.Name}: robust ordering is on");
    }
}

Console.WriteLine("\n1. Action profiles");
{
    var (pot, _, potLocked) = BlitzcliqueBotBrain.ActionProfile("Pot of Extravagance");
    Check(StepTagRules.Hits(InterruptionKind.DeckAccess, pot) && !StepTagRules.Hits(InterruptionKind.SearchLock, pot) && potLocked,
        "Pot of Extravagance: Ash stops its draw, Droll does not, and it is never pushed back (start of Main Phase 1 only)");
    var (coulomb, coulombLoss, _) = BlitzcliqueBotBrain.ActionProfile("Coulomb effect");
    Check(StepTagRules.Hits(InterruptionKind.DeckAccess, coulomb) && StepTagRules.Hits(InterruptionKind.SearchLock, coulomb) && StepTagRules.Hits(InterruptionKind.FieldActivation, coulomb) && coulombLoss > 0,
        "Coulomb effect: a Deck search on the field (Ash, Droll, Ghost Ogre)");
    var (surge, _, _) = BlitzcliqueBotBrain.ActionProfile("Surge (hand)");
    Check(!StepTagRules.Hits(InterruptionKind.DeckAccess, surge) && !StepTagRules.Hits(InterruptionKind.MonsterEffect, surge),
        "Surge from the hand: no modeled interruption stops the reveal effect itself");
    var (stroke, _, _) = BlitzcliqueBotBrain.ActionProfile("Return Stroke (GY)");
    Check(StepTagRules.Hits(InterruptionKind.GyEffect, stroke), "Return Stroke in the GY: Skull Meister / Ghost Belle territory");
}

ScoredOption Opt(string label, double score)
{
    var (tags, loss, locked) = BlitzcliqueBotBrain.ActionProfile(label);
    return new ScoredOption(label, score, tags, loss, locked);
}

Console.WriteLine("\n2. Robust ordering");
{
    var options = new[] { Opt("Coulomb effect", 76), Opt("Alternator search", 75), Opt("Surge (hand)", 70) };
    var none = RobustScoring.Rank(options, new Dictionary<InterruptionKind, double>());
    Check(none[0].Option.Label == "Coulomb effect" && none.All(c => !c.Changed), "nothing likely: the brain's own order stands");

    var ash = RobustScoring.Rank(options, new Dictionary<InterruptionKind, double> { [InterruptionKind.DeckAccess] = 0.4 });
    Console.WriteLine("     " + string.Join(" | ", ash.Select(c => $"{c.Option.Label} {c.Option.Score:0}->{c.Adjusted:0.0} {string.Join(";", c.Notes)}")));
    Check(ash[0].Option.Label == "Alternator search", "likely Ash: Alternator's search goes first as bait, Coulomb's search after it");

    var droll = RobustScoring.Rank(new[] { Opt("Alternator search", 76), Opt("Coulomb effect", 75) }, new Dictionary<InterruptionKind, double> { [InterruptionKind.SearchLock] = 0.4 });
    Check(droll[0].Option.Label == "Coulomb effect", "likely Droll: the more valuable search (Coulomb) resolves first");

    var potFirst = RobustScoring.Rank(new[] { Opt("Pot of Extravagance", 100), Opt("Link Apple", 95) }, new Dictionary<InterruptionKind, double> { [InterruptionKind.DeckAccess] = 0.9 });
    Check(potFirst[0].Option.Label == "Pot of Extravagance", "Pot of Extravagance keeps its slot even when Ash is very likely (timing-locked)");

    var lone = RobustScoring.Rank(new[] { Opt("Coulomb effect", 76), Opt("Surge (hand)", 70) }, new Dictionary<InterruptionKind, double> { [InterruptionKind.DeckAccess] = 0.6 });
    Check(lone.All(c => !c.Changed), "a single exposed action is not pushed back (it is hit whenever it is played)");

    var skull = RobustScoring.Rank(new[] { Opt("Return Stroke (GY)", 66), Opt("Alternator (GY)", 60) }, new Dictionary<InterruptionKind, double> { [InterruptionKind.GyEffect] = 0.5 });
    Check(skull[0].Option.Label == "Return Stroke (GY)" || skull[0].Adjusted >= skull[1].Adjusted, "GY effects: ranked by expected loss when Skull Meister is likely");
}

Console.WriteLine("\n3. Opponent model for Blitzclique matchups");
{
    var m = new OpponentModel();
    m.Observe(Matchup.SkyStriker, 5, 1, Array.Empty<int>());
    Check(m.Chance(InterruptionKind.DeckAccess) > 0.3 && m.Chance(InterruptionKind.SearchLock) > 0, $"Sky Striker, 5 cards + 1 set: {m.Explain()}");
    m.Observe(Matchup.Exosister, 5, 0, Array.Empty<int>());
    Check(m.Chance(InterruptionKind.DeckAccess) == 0, "Exosister list: no Ash, so Coulomb's search is not pushed back against it");
}

Console.WriteLine("\n4. Live duel 2026-11-18 vs Labrynth");
{
    const int Ash = 14558127, Arias = 73602965, BlackRoseMoonlight = 33698022, AshtrasDomain = 37839434, Imperm = 10045474;

    // Turn 5: their only card was Lady Labrynth (no Set card), no destruction yet, no destroyer in hand.
    Check(BlitzcliqueBotBrain.WhiskerSearchValue(alreadyHeld: false, usableThisTurn: false) < 7,
        "Coulomb search with no Blitzclique destruction possible this turn: Whisker (dead) ranks below a live Surge (7)");
    Check(BlitzcliqueBotBrain.WhiskerSearchValue(alreadyHeld: false, usableThisTurn: true) > 7,
        "after a Blitzclique destruction Whisker is still the best search");

    Check(BlitzcliqueBotBrain.OpenerHitBy("Coulomb effect", Ash) == "Coulomb", "Ash on Coulomb's search: Coulomb is penalised");
    Check(BlitzcliqueBotBrain.OpenerHitBy("Coulomb effect", BlitzcliqueCardId.MechbeastToken) == null, "our own Mech Beast Token: no penalty");
    Check(BlitzcliqueBotBrain.OpenerHitBy("Coulomb effect", Arias) == null && BlitzcliqueBotBrain.OpenerHitBy("Grain (hand)", BlackRoseMoonlight) == null,
        "Arias / an Ashtra Synchro are not negations of the play: no penalty");
    Check(BlitzcliqueBotBrain.OpenerHitBy("Activate Coulomb", Ash) == null, "activating the Field Spell is not an opener key");

    // Turn 3: Black Rose Moonlight Dragon (Synchro on our turn, opponent hand 0) bounces Emi; Imperm Set, Purge Set.
    Check(OpponentKnowledge.TryGet(BlackRoseMoonlight, out var brmd), "Black Rose Moonlight Dragon is known");
    double threat = brmd.Value + 0.5; // + "Extra Deck monster summoned on our turn"
    double need = BlitzcliqueBotBrain.ResponseThresholdFor(0, false, 2, threat, opponentTurn: false, opponentHand: 0, out string why);
    Check(threat - 2.5 >= need, $"Imperm answers Black Rose Moonlight Dragon's bounce on our turn (net {threat - 2.5:0.0} vs {need:0.0}: {why})");
    double fullHand = BlitzcliqueBotBrain.ResponseThresholdFor(0, false, 2, 4.5, opponentTurn: false, opponentHand: 5, out _);
    Check(4.5 - 2.5 < fullHand, "an unknown Main Deck monster on our turn against a full hand: Imperm is still held");

    // Turn 5 Draw Phase: Big Welcome (a Trap) activated; Imperm would only hit a side monster.
    Check(BlitzcliqueBotBrain.ImpermanenceFit(false, false, opponentTurn: false, strongSideTarget: true) == 0,
        "our turn, activation is not a monster: no side-target Imperm");
    Check(BlitzcliqueBotBrain.ImpermanenceFit(false, false, opponentTurn: true, strongSideTarget: true) > 0,
        "their turn: a side-target Imperm on a strong monster is still allowed");
    Check(!BlitzcliqueBotBrain.LethalBonusApplies(false, 2400, 4600) && BlitzcliqueBotBrain.LethalBonusApplies(true, 2400, 4600),
        "'close to lethal' counts only on their turn");

    var labrynth = OpponentProfiles.For(Matchup.Labrynth);
    Check(labrynth.Interruptions[Ash] == 3 && labrynth.Interruptions[Imperm] == 3 && labrynth.Interruptions[AshtrasDomain] == 1,
        "Labrynth Meta profile: 3 Ash, 3 Imperm, 1 Ashtra's Domain");
    Check(OpponentKnowledge.ArchetypeOf(Arias) == Matchup.Labrynth && OpponentKnowledge.ArchetypeOf(92714517) == Matchup.Labrynth,
        "Arias and Big Welcome identify the Labrynth matchup");
    Check(OpponentKnowledge.KindOf(AshtrasDomain) == InterruptionKind.SpellTrapNegate, "Ashtra's Domain negates Spell/Trap effects");
    // Live duel 2026-11-18 (2nd), turn 3: Steppleader activated with nothing Set, negated by Ashtra's Domain.
    var meta = new OpponentModel();
    meta.Observe(Matchup.Labrynth, 0, 2, Array.Empty<int>());
    Check(BlitzcliqueBotBrain.SetFirstAgainstDomain(false, true, meta.Chance(InterruptionKind.SpellTrapNegate), true),
        "Labrynth with a Set card and nothing Set on our side: Set a card before activating Spells");
    Check(!BlitzcliqueBotBrain.SetFirstAgainstDomain(true, true, 0.3, true), "we already control a face-down card: Domain is dead, no change");
    Check(!BlitzcliqueBotBrain.SetFirstAgainstDomain(false, false, 0.3, true), "they have no Set Spell/Trap: Domain cannot be there");
    Check(!BlitzcliqueBotBrain.SetFirstAgainstDomain(false, true, 0.3, spellToActivate: false),
        "no Spell left to activate (live: 2 Ash, 2 Purge, Imperm, Alternator): Sets keep their normal order");

    // Live duel 2026-11-18 (3rd), their turn 1: Ash offered on Ashtrashen / Mikumari, but the card was not visible.
    double unseen = BlitzcliqueBotBrain.DeckAccessFloor(4.0, activatorKnown: false, ashOffered: true);
    double baseNeed = BlitzcliqueBotBrain.ResponseThresholdFor(0, false, 4, unseen, opponentTurn: true, opponentHand: 5, out _);
    Check(unseen - 2.5 >= baseNeed, $"unseen activation that Ash can answer: Ash is used (net {unseen - 2.5:0.0} vs {baseNeed:0.0})");
    Check(BlitzcliqueBotBrain.DeckAccessFloor(4.0, activatorKnown: false, ashOffered: false) == 4.0, "no Ash offered: the unseen estimate stays");
    Check(BlitzcliqueBotBrain.DeckAccessFloor(3.0, activatorKnown: true, ashOffered: true) == 3.0, "a known card keeps its own value");

    // Live duel 2026-11-18 (1st), turn 3: Grain targeted a Set Ashtra's Howl, which was chained (Synchro) and
    // Grain resolved with nothing. A spent Coulomb (1.2) resolves for sure and comes back from the GY.
    Check(BlitzcliqueBotBrain.SetTargetValue(4.5, Matchup.Labrynth) < 1.2,
        "Labrynth: a Set Spell/Trap target ranks below our spent Coulomb as Grain / Emi target");
    Check(BlitzcliqueBotBrain.SetTargetValue(4.5, Matchup.SkyStriker) == 4.5, "other matchups: Set targets keep their value");

    // One Ash on Coulomb in our turn 1: by our turn 9 (4 more own turns) the penalty is almost gone.
    var negations = new Dictionary<string, double> { ["Coulomb"] = 1 };
    BlitzcliqueBotBrain.DecayOpenerNegations(negations);
    Check(Math.Abs(negations["Coulomb"] - 0.5) < 1e-9, "one own turn later the Coulomb penalty is halved (12 -> 6 points)");
    for (int turn = 0; turn < 3; turn++)
        BlitzcliqueBotBrain.DecayOpenerNegations(negations);
    Check(!negations.ContainsKey("Coulomb"), "four own turns later it is dropped");

    var lunaGenesys = OpponentProfiles.ForGenesys(Matchup.Lunalight);
    Check(!lunaGenesys.Interruptions.ContainsKey(Ash) && lunaGenesys.Interruptions[59438930] == 2 && lunaGenesys.Interruptions[73642296] == 2 && lunaGenesys.Interruptions[24508238] == 2,
        "Lunalight Genesys profile: no Ash, 2 Ghost Ogre, 2 Ghost Belle, 2 D.D. Crow");
    Check(OpponentProfiles.For(Matchup.Lunalight).Interruptions[Ash] == 3, "Advanced brains keep the Lunalight Meta profile (3 Ash)");

    // WF Azamina Genesys (user list, 2026-11-24).
    const int Elz = 61980241, Tales = 99289828, WhiteSaint = 85065943, Silvera = 41924516;
    OmegaBotWrapper.Struct.DynamicCard Wf(int id, int type, int race, byte location = 0x04, int status = 0) => new()
    {
        ID = id, Type = type, Race = race, Position = 0x1, Status = status,
        CurrentCoordinates = new OmegaBotWrapper.Struct.CardCoordinate { Controller = 1, Location = location }
    };
    foreach (var profile in new[] { OpponentProfiles.For(Matchup.WhiteForest), OpponentProfiles.ForGenesys(Matchup.WhiteForest) })
        Check(profile.Interruptions.Count == 3 && profile.Interruptions[67750322] == 3 && profile.Interruptions[24508238] == 3 && profile.Interruptions[25789292] == 3,
            "White Forest profile: 3 Skull Meister, 3 D.D. Crow, 3 Chalice, nothing else");
    Check(OpponentKnowledge.ArchetypeOf(Elz) == Matchup.WhiteForest && OpponentKnowledge.ArchetypeOf(Tales) == Matchup.WhiteForest && OpponentKnowledge.ArchetypeOf(72270339) == Matchup.Unknown,
        "Elzette and Tales identify White Forest; Diabellstar alone (played in other decks) does not");
    var wfModel = new OpponentModel(OpponentProfiles.ForGenesys);
    wfModel.Observe(Matchup.WhiteForest, 5, 0, Array.Empty<int>());
    Check(wfModel.Chance(InterruptionKind.DeckAccess) == 0 && wfModel.Chance(InterruptionKind.GyEffect) > 0.4 && wfModel.Chance(InterruptionKind.MonsterEffect) > 0.2,
        $"White Forest: searches are safe, GY effects and monster effects are not ({wfModel.Explain()})");
    var silvera = Wf(Silvera, 0x3021, 0x2);
    var rciela = Wf(WhiteForestRules.Rciela, 0x3021, 0x2);
    var negatedRciela = rciela; negatedRciela.Status = 0x1;
    var blackRose = Wf(73580471, 0x2021, 0x2000);
    Check(WhiteForestRules.IndestructibleByEffects(silvera, new[] { silvera, rciela }) && WhiteForestRules.IndestructibleByEffects(rciela, new[] { rciela }),
        "Rciela protects their Spellcaster Synchros, herself included");
    Check(!WhiteForestRules.IndestructibleByEffects(silvera, new[] { silvera }) && !WhiteForestRules.IndestructibleByEffects(silvera, new[] { silvera, negatedRciela })
        && !WhiteForestRules.IndestructibleByEffects(blackRose, new[] { blackRose, rciela }), "no Rciela, Rciela negated, or a Dragon Synchro: not protected");
    var illusionSynchro = Wf(5800323, 0x3021, 0x2000000);
    Check(WhiteForestRules.IndestructibleByEffects(illusionSynchro, new[] { illusionSynchro, rciela }), "Rciela protects Illusion Synchros too");
    var witch = Wf(WhiteForestRules.WhiteWitch, 0x21, 0x2000000);
    var queen = Wf(14307929, 0x2021, 0x2000000);
    Check(WhiteForestRules.IndestructibleByEffects(blackRose, new[] { blackRose, witch, queen }) && !WhiteForestRules.IndestructibleByEffects(blackRose, new[] { blackRose, witch }),
        "White Witch protects their monsters only with 2+ Diabell monsters");
    Check(WhiteForestRules.IndestructibleByEffects(Wf(WhiteForestRules.Azamina, 0x2000061, 0x2000000), Array.Empty<OmegaBotWrapper.Struct.DynamicCard>()), "Azamina is never destroyed by effects");
    var saint = Wf(WhiteSaint, 0x61, 0x2000000);
    Check(OpponentKnowledge.Untargetable(WhiteSaint, false) && WhiteForestRules.ReflectsBattleDamage(new[] { saint }) && !WhiteForestRules.ReflectsBattleDamage(new[] { silvera }),
        "Saint Azamina: untargetable, reflects battle damage");
    Check(WhiteForestRules.AdjustAttack(200, 3000, 1000, true, 3000, true) == 0 && WhiteForestRules.AdjustAttack(200, 3000, 2500, true, 8000, true) is > 0 and < 200
        && WhiteForestRules.AdjustAttack(200, 3000, 1000, false, 3000, true) == 200 && WhiteForestRules.AdjustAttack(200, 3000, 1000, true, 3000, false) == 200,
        "Saint on the field: no attack whose reflected damage costs half our LP; DEF targets and other boards are unchanged");
    double WfThreat(double threat, ThreatRole role, OmegaBotWrapper.Struct.DynamicCard card, params OmegaBotWrapper.Struct.DynamicCard[] field) =>
        WhiteForestRules.AdjustThreat(threat, role, card, field, new List<string>());
    Check(WfThreat(6, ThreatRole.EngineAccess, Wf(Tales, 0x2, 0, 0x10, 0x10000)) == 2, "Tales on the chain from the GY only Sets itself: ignored");
    Check(WfThreat(6, ThreatRole.EngineAccess, Wf(Tales, 0x2, 0, 0x10)) == 6.5, "Tales just sent to the GY, not on the chain: the cost of a monster effect");
    Check(WfThreat(7, ThreatRole.EngineAccess, Wf(Elz, 0x21, 0x2)) == 8.5 && WfThreat(7, ThreatRole.EngineAccess, Wf(Elz, 0x21, 0x2), silvera) == 7
        && WfThreat(5, ThreatRole.Extender, Wf(24779554, 0x1021, 0x2), silvera) == 4, "engine before the first Synchro / Fusion counts more, extenders after it count less");

    var sky = new OpponentModel();
    sky.Observe(Matchup.SkyStriker, 3, 2, Array.Empty<int>());
    Check(!BlitzcliqueBotBrain.SetFirstAgainstDomain(false, true, sky.Chance(InterruptionKind.SpellTrapNegate), true), "a list without Ashtra's Domain: no change");

    var labrynthGenesys = OpponentProfiles.ForGenesys(Matchup.Labrynth);
    Check(!labrynthGenesys.Interruptions.ContainsKey(Ash) && !labrynthGenesys.Interruptions.ContainsKey(Imperm) && labrynthGenesys.Interruptions[AshtrasDomain] == 2,
        "Labrynth Genesys profile (Genesys brains): no Ash / Imperm, 2 Ashtra's Domain");
    var genesysModel = new OpponentModel(OpponentProfiles.ForGenesys);
    genesysModel.Observe(Matchup.Labrynth, 5, 1, Array.Empty<int>());
    Check(genesysModel.Chance(InterruptionKind.DeckAccess) == 0 && genesysModel.Chance(InterruptionKind.GyEffect) > 0,
        $"Blitzclique Genesys vs Labrynth Genesys: Coulomb's search is not baited against Ash, GY effects are ({genesysModel.Explain()})");
    Check(OpponentKnowledge.ProtectedWhileTheyHaveASet.Contains(81497285), "Lady Labrynth is protected while they control a Set card");
    Check(OpponentKnowledge.Untargetable(81497285, theyHaveASet: true) && !OpponentKnowledge.Untargetable(81497285, theyHaveASet: false)
        && OpponentKnowledge.IndestructibleByEffects(81497285, true) && !OpponentKnowledge.IndestructibleByEffects(81497285, false),
        "shared rule (every bot): Lady Labrynth cannot be targeted or destroyed only while they have a Set card");
    Check(OpponentKnowledge.Untargetable(24550676, theyHaveASet: false), "shared rule keeps the Lunalight Dancers untargetable");
}

Console.WriteLine("\n5. Stale attacker entries (shared wrapper, live duel 2026-11-18, 4th)");
{
    OmegaBotWrapper.Struct.DynamicCard Attacker(int id, int atk, byte zone, int index) => new()
    {
        ID = id, Attack = atk, ActionIndex = new[] { -1, index, -1, -1 },
        CurrentCoordinates = new OmegaBotWrapper.Struct.CardCoordinate { Controller = 0, Location = 0x04, Sequence = zone }
    };
    const int Surge = 22912101, Whisker = 85523502, Grain = 84401954;
    var first = new[] { Attacker(Surge, 2300, 1, 0), Attacker(Whisker, 3500, 2, 1) };
    var attacked = new Dictionary<int, int> { [2] = Whisker }; // Whisker attacked from zone 2

    // Omega's next prompt: Whisker again (zone 2, 3500), with index 0 = Surge's attack.
    var state = new OmegaBotWrapper.States.BattleCmdData { AttackableCards = new[] { Attacker(Whisker, 3500, 2, 0) } };
    int repaired = OmegaBotWrapper.BotResponseValidator.RepairStaleAttackers(ref state, first, attacked, 0);
    var entry = state.AttackableCards[0];
    Check(repaired == 1 && entry.ID == Surge && entry.Attack == 2300 && entry.CurrentCoordinates.Sequence == 1 && entry.ActionIndex[1] == 0,
        "the repeated Whisker entry becomes Surge (2300, zone 1) with the prompt's own attack index");

    var real = new OmegaBotWrapper.States.BattleCmdData { AttackableCards = new[] { Attacker(Surge, 2300, 1, 0) } };
    Check(OmegaBotWrapper.BotResponseValidator.RepairStaleAttackers(ref real, first, attacked, 0) == 0 && real.AttackableCards[0].ID == Surge,
        "a correct prompt is left as it is");

    var summoned = new OmegaBotWrapper.States.BattleCmdData { AttackableCards = new[] { Attacker(Grain, 1700, 2, 0) } };
    Check(OmegaBotWrapper.BotResponseValidator.RepairStaleAttackers(ref summoned, first, attacked, 0) == 0 && summoned.AttackableCards[0].ID == Grain,
        "a new monster summoned into the zone that attacked is real, not stale");

    var twice = new OmegaBotWrapper.States.BattleCmdData { AttackableCards = new[] { Attacker(Surge, 2300, 1, 0), Attacker(Whisker, 3500, 2, 1) } };
    Check(OmegaBotWrapper.BotResponseValidator.RepairStaleAttackers(ref twice, first, attacked, 0) == 0 && twice.AttackableCards[1].ID == Whisker,
        "no attacker missing from the prompt (a monster that attacks twice): nothing is rewritten");
}

Console.WriteLine("\n6. Lunalight Meta (Advanced, backup of 2026-11-26)");
{
    OmegaBotWrapper.Struct.DynamicCard Opp(int id, int status = 0) => new()
    {
        ID = id, Type = 0x41, Position = 0x1, Status = status,
        CurrentCoordinates = new OmegaBotWrapper.Struct.CardCoordinate { Controller = 1, Location = 0x04 }
    };
    var meta = OpponentProfiles.For(Matchup.Lunalight);
    Check(meta.DeckSize == 41 && meta.Interruptions[14558127] == 3 && meta.Interruptions[42141493] == 3 && meta.Interruptions[84192580] == 3 && meta.Interruptions[94145021] == 1,
        "Lunalight Meta profile: 3 Ash, 3 Fuwalos, 3 Purulia, 1 Droll in 41 cards");
    var model = new OpponentModel();
    model.Observe(Matchup.Lunalight, 5, 0, Array.Empty<int>());
    Check(model.Chance(InterruptionKind.DeckAccess) > 0.3 && model.Chance(InterruptionKind.SummonDraw) > 0.5 && model.Chance(InterruptionKind.SearchLock) > 0,
        $"Lunalight Meta, 5 cards: Ash, the Mulcharmys and Droll are all expected ({model.Explain()})");
    Check(LunalightRules.BattleIndestructible(Opp(LunalightRules.CatDancer)) && LunalightRules.BattleIndestructible(Opp(LunalightRules.UtopicFuture))
        && LunalightRules.BattleIndestructible(Opp(LunalightRules.UtopicDracoFuture)), "Cat Dancer and both Utopic Futures are not destroyed by battle");
    Check(!LunalightRules.BattleIndestructible(Opp(LunalightRules.PantherDancer)) && !LunalightRules.BattleIndestructible(Opp(LunalightRules.CatDancer, 0x0001)),
        "Panther Dancer can be destroyed by battle (its text protects our monsters); a negated Cat Dancer too");
    Check(OpponentKnowledge.IndestructibleByEffects(LunalightRules.UtopicDracoFuture, false) && OpponentKnowledge.IndestructibleByEffects(LunalightRules.UtopicFuture, false)
        && OpponentKnowledge.IndestructibleByEffects(LunalightRules.PantherDancer, false) && !OpponentKnowledge.IndestructibleByEffects(LunalightRules.CatDancer, false),
        "effect destruction: the Utopic Futures and Panther Dancer survive it, Cat Dancer does not");
    Check(OpponentKnowledge.Untargetable(54701958, false) && OpponentKnowledge.Untargetable(88753594, false) && !OpponentKnowledge.Untargetable(LunalightRules.PantherDancer, false),
        "Liger and Sabre Dancer are untargetable; Panther Dancer is not");
    Check(new[] { 81439173, 65305468, 26973555, 4063756, 8809344 }.All(id => OpponentKnowledge.TryGet(id, out _)),
        "the Meta list's generic cards are known (Foolish Burial, Utopic Future, Utopic Draco Future, Mediclius, Nyarla)");
}

// Client replay 26_11_26-23_10_22, turn 2. Scores and alternatives from the decision log.
{
    var model = new OpponentModel();
    model.Observe(Matchup.Lunalight, 1, 0, Array.Empty<int>());
    var options = new[] { Opt("Activate Coulomb", 92), Opt("Breakaway (bounce + destroy)", 74), Opt("Breakaway (place trap)", 38) };
    Check(RobustScoring.Rank(options, model.Chances())[0].Index == 0, "replay: establish Coulomb before Breakaway");
    var plays = new[] { Opt("Coulomb effect", 76), Opt("Alternator search", 75) };
    var ash = new Dictionary<InterruptionKind, double> { [InterruptionKind.DeckAccess] = 1 };
    Check(RobustScoring.Rank(plays, ash, holdChance: 0)[0].Index == 1, "immediate Ash: lead with the cheaper search");
    Check(RobustScoring.Rank(plays, ash, holdChance: 1)[0].Index == 0, "patient Ash: bait cannot protect Coulomb");
    ash[InterruptionKind.FieldActivation] = 1;
    Check(RobustScoring.Rank(plays, ash)[0].Index == 0, "two guaranteed answers: neither search protects the other");

    var tiny = new OpponentModel(_ => new OpponentProfile("test", 4, new Dictionary<int, int> { [14558127] = 1, [10045474] = 1 }));
    tiny.Observe(Matchup.Unknown, 1, 0, Array.Empty<int>());
    Check(ResponseScenario.Build(tiny.Chances(), 0).All(x => x.Second == 0), "one hidden card never creates two interruptions");
    tiny.Observe(Matchup.Unknown, 2, 0, Array.Empty<int>());
    var scenarios = ResponseScenario.Build(tiny.Chances(), 0).ToList();
    Check(Math.Abs(scenarios.Single(x => x.Second != 0).Probability - 1.0 / 6) < 1e-8 &&
          Math.Abs(scenarios.Sum(x => x.Probability) - tiny.ChanceAny()) < 1e-8, "joint probability without replacement, no double counting");
}
{
    var model = new OpponentModel();
    const StepTags search = StepTags.Engine | StepTags.DeckSearch;
    double initial = model.HoldChance;
    model.NotePlay(1, search);
    model.NotePlay(1, search);
    var ash = new InterruptionEvent(1, 14558127, "Ash", InterruptionSource.Hand, null);
    model.Observe(Matchup.Unknown, 4, 0, Array.Empty<int>(), new[] { ash });
    Check(model.HoldChance > initial, "a late Ash increases the prediction of a held response");
    model.Reset();
    Check(model.HoldChance == initial, "a new duel forgets the previous opponent");
    model.NotePlay(1, search);
    model.NotePlay(3, search);
    model.Observe(Matchup.Unknown, 4, 0, Array.Empty<int>(), new[] { ash with { Turn = 3 } });
    Check(model.HoldChance < initial, "an unused window from an earlier turn is discarded");
}

{
    DynamicCard Body(int id, int atk, int def = 0) => new() { ID = id, Attack = atk, Defense = def,
        Position = (byte)(def == 0 ? CardPosition.FaceUpAttack : CardPosition.FaceUpDefence) };
    var bodies = new[] { Body(1, 3000), Body(2, 1500) };
    var wall = new[] { Body(3, 0, 1400) };
    var win = BattleDamage.Lethal(bodies, wall, 3000, (a, b) => a.Attack);
    Check(win?.Attacker.ID == 2 && win?.Damage == 3000, "use the weaker attacker on defence and save 3000 for direct damage");
    Check(BattleDamage.Lethal(bodies, wall, 3001, (a, b) => 1) == null, "no piercing damage assumed");
    Check(BattleDamage.Lethal(bodies, new[] { Body(3, 1000), Body(4, 3500) }, 2000, (a, b) => 1)?.Damage == 2000,
        "lethal through an attack-position monster without clearing the board");
    Check(BattleDamage.Lethal(bodies, new[] { Body(WhiteForestRules.SaintAzamina, 1000) }, 1, (a, b) => 1) == null,
        "reflected damage is never counted as lethal");
    Check(BattleDamage.Lethal(bodies, wall, 1, (a, b) => 0) == null, "deck-specific trade veto is respected");
}
// Labrynth 26_11_18-21_07_15 and Lunalight 26_11_26-23_10_22.
{
    DynamicCard Attack(int id, int atk) => new() { ID = id, Attack = atk, Position = (byte)CardPosition.FaceUpAttack };
    var ash = new DynamicCard { ID = BlitzcliqueCardId.AshBlossom, Level = 3 };
    var lab = new[] { Attack(1, 2400), Attack(2, 3000) };
    Check(BattleDamage.EmergencySet(new[] { ash }, new[] { ash, ash }, lab, 0, 8000).ID == ash.ID, "set a duplicate Ash on an empty board");
    Check(BattleDamage.EmergencySet(new[] { ash }, new[] { ash }, lab, 0, 8000).ID == 0, "save the only Ash outside lethal");
    Check(BattleDamage.EmergencySet(new[] { ash }, new[] { ash }, lab, 1, 600).ID == ash.ID, "Grain alone cannot block two attacks at 600 LP");
    var luna = new[] { Attack(54701958, 3800), Attack(81196066, 2000) };
    var wolf = new DynamicCard { ID = 47705572 };
    Check(BattleDamage.DirectPressure(luna, 0) == 9600 && BlitzcliqueBotBrain.ExposesLethal(1, false, wolf, luna, 8000),
        "do not return the last Crackle for Wolf into Liger Dancer");
    Check(!BlitzcliqueBotBrain.ExposesLethal(1, false, luna[1], luna, 8000) &&
        BlitzcliqueBotBrain.ExposesLethal(1, false, luna[1], luna, 7500),
        "only discount the removed attacker when estimating the remaining damage");
    Check(!BlitzcliqueBotBrain.ExposesLethal(1, true, wolf, luna, 8000) && !BlitzcliqueBotBrain.ExposesLethal(2, false, wolf, luna, 8000),
        "keep Breakaway available with Emi recursion or another blocker");
}

{
    int Damage(int id, bool disabled, bool material, params DefensiveSimulator.Block[] board) =>
        DefensiveSimulator.Incoming(new[] { new DefensiveSimulator.Threat(3000, id, disabled, material) }, board);
    Check(Damage(59242457, false, false, new DefensiveSimulator.Block(3000)) == 0, "equal DEF holds against both attacks");
    Check(Damage(59242457, false, true, new DefensiveSimulator.Block(3000)) == 6000, "Magnifica detaches to clear the blocker");
    Check(Damage(59242457, true, true, new DefensiveSimulator.Block(2000)) == 0, "disabled boss loses both removal and second attack");
    Check(Damage(55410871, false, false, new DefensiveSimulator.Block(1000)) == 4000, "double piercing against low DEF");
    Check(Damage(54701958, false, false, new DefensiveSimulator.Block(1000, true, true)) == 4000, "battle immunity retains the blocker but takes both differences");
    Check(SummonTracker.Limit(3, 1, 3, 0.5, false) == 1 && SummonTracker.Limit(3, 1, 3, 0.5, true) == 3,
        "unprotected optional summons stay below five, protected summons continue");
    var tracker = new SummonTracker();
    DynamicCard Body(byte zone) => new() { ID = 123, Position = (byte)CardPosition.FaceUpAttack, CurrentCoordinates = new CardCoordinate { Sequence = zone } };
    tracker.Observe(new[] { Body(1) }, true);
    tracker.Observe(new[] { Body(2) }, false);
    tracker.Observe(new[] { Body(2), Body(3), Body(4) }, false);
    tracker.Observe(new[] { Body(2), Body(3), Body(4) }, false);
    Check(tracker.Count == 2, "ignore moves and repeated snapshots, count two new copies");
    var combo = new BlitzcliqueComboPlanner {
        Hand = { BlitzcliqueCardId.HideoutCoulomb, BlitzcliqueCardId.WhiskerBlitzclique },
        Deck = { [BlitzcliqueCardId.EmiBlitzclique] = 1 },
        Targets = { new(true, true, 5) }
    };
    var outcome = combo.Forecast("Activate Coulomb");
    Check(outcome.Line.Contains("Coulomb effect → Emi trigger → Whisker"), "Coulomb search opens Emi and Whisker");
    Check(combo.Hand.Count == 2 && combo.Targets.Count == 1 && combo.Used.Count == 0, "combo branches preserve the original state");
    combo.Locked = true;
    Check(!combo.Forecast("Activate Coulomb").Line.Contains("Emi"), "Droll prevents the Coulomb search");
    combo.Locked = false;
    combo.Hand = new() { BlitzcliqueCardId.SurgeBlitzclique };
    Check(!combo.Forecast("Surge (hand)").Line.Contains("Emi"), "a newly summoned Surge misses the preceding destruction");
    combo.Field.Add(BlitzcliqueCardId.SurgeBlitzclique);
    combo.Targets.Add(new(false, false, 4));
    Check(combo.Forecast("Surge (hand)").Line.Contains("Emi"), "an existing Surge can search Emi after destruction");
}


{
    DynamicCard Boss(int id, byte zone, params int[] materials) => new() {
        ID = id, Attack = 2600, Position = (byte)CardPosition.FaceUpAttack, Overlays = materials,
        CurrentCoordinates = new CardCoordinate { Controller = 1, Sequence = zone, Location = (byte)CardLocation.MonsterZone }
    };
    var karma = Boss(77675029, 2, 43863925, 16474916);
    var spent = Boss(77675029, 2);
    var tracker = new InterruptionTracker(OpponentKnowledge.NameOf);
    tracker.Observe(new InterruptionObservation { MyTurn = true, Turn = 2, NewTurn = true, OppMonsters = new[] { karma } });
    var material = new DynamicCard { ID = 43863925, CurrentCoordinates = new CardCoordinate { Controller = 1, Location = (byte)CardLocation.Grave } };
    var snapshot = new InterruptionObservation { MyTurn = true, Turn = 2, OpponentChained = true, OppMonsters = new[] { spent }, OppGrave = new[] { material } };
    var seen = tracker.Observe(snapshot);
    Check(seen.Count == 1 && seen[0].CardId == karma.ID && tracker.Activator.ID == karma.ID,
        "00:50 Karmael spends materials, Stella is not the source");
    Check(tracker.Observe(snapshot).Count == 0, "repeat snapshot does not spend a second interruption");
    foreach (bool delayed in new[] { false, true })
    {
        var leaving = new InterruptionTracker(OpponentKnowledge.NameOf);
        leaving.Observe(new InterruptionObservation { MyTurn = true, Turn = 4, NewTurn = true, OppMonsters = new[] { karma } });
        if (delayed) leaving.Observe(new InterruptionObservation { MyTurn = true, Turn = 4 });
        var second = material;
        second.ID = 16474916;
        var gone = leaving.Observe(new InterruptionObservation { MyTurn = true, Turn = 4, AtIdle = true, OppGrave = new[] { material, second } });
        Check(gone.Count == 0 && leaving.Activator.ID == 0, $"17:22 Xyz leaves with both materials, delayed={delayed}");
    }
    var sophia = Boss(5352328, 1);
    sophia.Status = (int)Status.Chaining;
    var martha = Boss(37343995, 0);
    tracker.Observe(new InterruptionObservation { Turn = 5, NewTurn = true, OppMonsters = new[] { martha } });
    tracker.Observe(new InterruptionObservation { Turn = 5, OpponentChained = true, OppMonsters = new[] { martha, sophia } });
    Check(tracker.Activator.ID == sophia.ID, "00:55 Ghost Ogre answers Sophia, not Martha");
    martha.Status = (int)Status.Chaining;
    tracker.Observe(new InterruptionObservation { Turn = 5, OpponentChained = true, OppMonsters = new[] { martha, sophia } });
    Check(tracker.Activator.ID == martha.ID, "new link takes priority over old chain flags");
    tracker.Reset();
    tracker.Observe(new InterruptionObservation { Turn = 5, OpponentChained = true, OppMonsters = new[] { martha, sophia } });
    Check(tracker.Activator.ID == 0, "ambiguous simultaneous flags do not fabricate an activator");
    Check(BlitzcliqueBotBrain.LiveKarmael(new[] { karma }, 1, false) && !BlitzcliqueBotBrain.LiveKarmael(new[] { spent }, 1, false)
        && !BlitzcliqueBotBrain.LiveKarmael(new[] { karma }, 0, false), "Karmael needs material and a returnable card");
    Check(BlitzcliqueBotBrain.ReturnRisk(91800273, 1) > BlitzcliqueBotBrain.ReturnRisk(91800273, 4)
        && BlitzcliqueBotBrain.ReturnRisk(79858629, 4) < BlitzcliqueBotBrain.ReturnRisk(77913594, 4),
        "avoid enabling Shifter or returning Pax over Irene");
    var grain = new DynamicCard { ID = 84401954, Attack = 1200, Defense = 100, Level = 2 };
    Check(DefensiveSimulator.SaferSet(new[] { grain }, grain, new[] { karma }, Array.Empty<DynamicCard>(), 1300).ID == grain.ID,
        "00:59 set Grain at 1300 instead of taking lethal in attack");
    Check(DefensiveSimulator.SaferSet(new[] { grain }, grain, new[] { karma }, Array.Empty<DynamicCard>(), 8000).ID == 0,
        "safe attack position leaves the combo alone");
    var opening = new BlitzcliqueComboPlanner {
        Hand = { 68625623, 27412542, 48770333, 433377, 59438930 }, Deck = { [68625623] = 2, [53417695] = 1 }, DingirsuAvailable = true
    };
    Check(opening.Forecast("Set Prison").Line.Contains("Kamra (hand)"), "00:44 first hand sets Prison to start Kamra");
    opening.Targets.Add(new(true, true, 6));
    Check(opening.Forecast("Set Prison").Line.Contains("Extra:"), "two Level 8 bodies reach Dingirsu");
    opening.HandOnly = true;
    Check(!opening.Forecast("Set Prison").Line.Contains("Extra:"), "Blitzclique lock prevents recruitment and Xyz");
    Check(BlitzcliqueBotBrain.Fodder(53417695, true, true, false) > BlitzcliqueBotBrain.Fodder(53417695, false, true, false),
        "only a set Escape can recruit");
    Check(BlitzcliqueBotBrain.ExtraScore(48739166, true, true, false, false, false) == 0 &&
        BlitzcliqueBotBrain.ExtraScore(48739166, true, true, false, true, false) > 0, "ARK needs attack-position special summon");
    var request = new OmegaBotWrapper.States.SelectSumData { Sum = 6, MustBeExactValue = true, Minimum = 2, Maximum = 2,
        SelectableCards = new[] { new DynamicCard { ID = 59438930, OpParam1 = 3 }, new DynamicCard { ID = 58916810, OpParam1 = 3 }, new DynamicCard { ID = 84401954, OpParam1 = 2 } } };
    Check(BlitzcliqueBotBrain.SynchroMaterials(request, 42566602)?.SequenceEqual(new byte[] {0, 1}) == true, "Coral Dragon uses exactly six levels");
    Check(new[] {68625623,27412542,53417695,21501961,48770333}.All(BlitzcliqueVariant.AllOwnCards.Contains),
        "all five new Main Deck cards have named rules");
}

{
    var variant = BlitzcliqueVariant.Genesys with { MainDeck = new Dictionary<int, int> {
        [68625623] = 3, [27412542] = 3, [53417695] = 1, [84401954] = 3, [22912101] = 3, [64049762] = 3 } };
    var brain = new BlitzcliqueBotBrain(new BotTest.Game.AI.Heuristics.WindBotInspiredCardEvaluator(),
        new OmegaBotWrapper.Heuristics.DefaultBoardEvaluator(), variant: variant);
    DynamicCard Card(int id, CardLocation location = CardLocation.Hand, byte controller = 0) => new() {
        ID = id, Position = (byte)CardPosition.FaceUpAttack, Level = 4, CurrentCoordinates = new CardCoordinate { Controller = controller, Location = (byte)location },
        ActionActivateIndex = new[] { new ActivationCardIndex { ActionDescription = id * 16, ActionIndex = 0 } }
    };
    var header = new BotStateHeader { CurrentTurn = 4, CurrentPhase = (int)DuelPhase.Main1 };
    var view = new BlitzcliqueBotBrain.View { Hand = { Card(27412542), Card(68625623), Card(5318639) }, MyLp = 2900, OppLp = 3400,
        OppSpells = { Card(52335937, CardLocation.SpellZone, 1) }, Extra = new[] { 93854893 } };
    var state = new IdleCmdData { SpellSetableCards = new[] { view.Hand[0], view.Hand[2] }, ActivableCards = view.Hand.ToArray() };
    var firstPlay = brain.RankActions(state, view, header);
    Check(firstPlay.Ranking[0].Option.Label == "Set Prison", "16:57 Kamra and Prison beat spending MST and passing");
    view.Hand.RemoveAt(0);
    var set = Card(27412542, CardLocation.SpellZone);
    set.Position = (byte)CardPosition.FaceDownDefence;
    view.MySpells.Add(set);
    state.ActivableCards = view.Hand.ToArray();
    state.SpellSetableCards = Array.Empty<DynamicCard>();
    Check(brain.RankActions(state, view, header).Ranking[0].Option.Label == "Kamra (hand)", "after setting Prison, activate Kamra");
    var boss = Card(77675029, CardLocation.MonsterZone, 1);
    boss.Overlays = new[] { 43863925, 16474916 };
    view.MySpells.Clear();
    view.OppMonsters.Add(boss);
    view.OppGrave.Add(Card(91800273, CardLocation.Grave, 1));
    view.Hand = new() { Card(22912101), Card(64049762), Card(27412542) };
    state = new IdleCmdData { ActivableCards = view.Hand.ToArray(), SummonableCards = new[] { view.Hand[0] } };
    Check(brain.RankActions(state, view, header).Ranking[0].Option.Label.StartsWith("Normal Summon"), "00:50 use normal summon into Breakaway before Shifter can return");
    const int coulomb = 37654623, alt = 59921227, kamra = 68625623;
    DynamicCard Body(int id, int atk)
    {
        var c = Card(id, CardLocation.MonsterZone);
        c.Type = (int)CardType.Monster; c.Race = (int)CardRace.Thunder;
        c.Attack = atk; c.BaseAttack = atk - 500;
        return c;
    }
    var field = Card(coulomb, CardLocation.SpellZone);
    view = new BlitzcliqueBotBrain.View { MyLp = 300, OppLp = 6400, MySpells = { field, Card(alt, CardLocation.SpellZone) },
        MyMonsters = { Body(85523502, 3500), Body(kamra, 2500), Body(11895663, 1400) } };
    state = new IdleCmdData { CanBattlePhase = true };
    int Damage() => BattleDamage.MainPhaseLethal(header, state, view.MyMonsters, view.OppMonsters, view.OppLp, (_, _) => 1);
    Check(Damage() == 7400, "17:22 use current Coulomb stats exactly once, attack for 7400 vs 6400");
    Check(brain.HoldBoard(view), "keep follow-up behind Whisker and interaction against an empty board");
    state.CanBattlePhase = false;
    Check(Damage() == 0, "respect unavailable Battle Phase");
    state.CanBattlePhase = true;
    header.CurrentPhase = (int)DuelPhase.Main2;
    Check(Damage() == 0, "do not re-enter battle from Main 2");
    header.CurrentPhase = (int)DuelPhase.Main1;
    var tired = view.MyMonsters[2]; tired.Attacked = true; view.MyMonsters[2] = tired;
    Check(Damage() == 0, "do not count spent attackers");
    view.MyMonsters[2] = Body(11895663, 1400);
    var blocker = Body(1234, 1000);
    view.OppMonsters.Add(blocker);
    Check(Damage() == 6400 && !brain.HoldBoard(view), "exact lethal through a visible blocker");
    blocker.Position = (byte)CardPosition.FaceDownDefence; view.OppMonsters[0] = blocker;
    Check(Damage() == 0, "hidden defense prevents speculative lethal");
    var vadis = Card(77891946, CardLocation.SpellZone, 1);
    vadis.Type = (int)CardType.Trap;
    Check(BlitzcliqueBotBrain.Expiring(vadis), "Whisker avoids resolved Vadis");
    vadis.Type |= (int)CardType.Continuous;
    Check(!BlitzcliqueBotBrain.Expiring(vadis), "continuous traps remain valuable targets");
    view.Hand.AddRange(new[] { Card(kamra), Card(alt), Card(alt) });
    state.SpellSetableCards = new[] { view.Hand[1] };
    state.ActivableCards = new[] { view.Hand[0] };
    view.MySpells.RemoveAt(1);
    Check(brain.RankActions(state, view, header).Ranking.FirstOrDefault()?.Option.Label == "Set spare Alternator", "17:22 arm Kamra before destroying Coulomb");
    var trap = Card(alt, CardLocation.SpellZone); trap.Position = (byte)CardPosition.FaceDownDefence;
    view.Hand.RemoveAt(1); view.MySpells.Add(trap);
    Check(brain.KamraCost(trap, view) > 0 && brain.KamraCost(field, view) < 0, "Kamra keeps the field boost and uses a spare trap");
    view.Hand.RemoveAt(1);
    Check(brain.KamraCost(trap, view) < 0, "protect the only Alternator");
    view.MyMonsters.Add(Body(123, 500)); view.MyMonsters.Add(Body(124, 500));
    Check(brain.UnsafeToken(view), "no token at 300 LP with full zones and no removal");

    var line = new BlitzcliqueComboPlanner { Coulomb = true, Hand = { kamra, 30945251 },
        Targets = { new(false, true, 0.4, coulomb), new(true, true, 5) }, Used = { coulomb * 16 + 1 } };
    var path = line.Forecast("Kamra (hand)").Line;
    Check(path.Contains("Kamra (hand) → Overvolt → Activate Coulomb") && !path.Contains("Coulomb effect"),
        "later Blitz destruction recovers and reactivates Coulomb without a second search");
    line.GraveRisk = true;
    Check(!line.Forecast("Kamra (hand)").Line.Contains("Activate Coulomb"), "respect Exosister GY risk");
    line.GraveRisk = false; line.Hand.Remove(30945251);
    Check(!line.Forecast("Kamra (hand)").Line.Contains("Activate Coulomb"), "Kamra alone cannot recover Coulomb");
    line.Hand = new() { 30945251 }; line.Targets.RemoveAt(1);
    Check(!line.Forecast("Overvolt").Line.Contains("Activate Coulomb"), "Coulomb cannot recover from its own destruction");
}
Console.WriteLine(failures == 0 ? "\nAll scenario checks passed." : $"\n{failures} scenario check(s) FAILED.");
return failures == 0 ? 0 : 1;
