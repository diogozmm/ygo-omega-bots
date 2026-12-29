using OmegaBotWrapper.States;
using Routes = BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueExtraRoutes;
using BC = BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;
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
    var staleWhisker = new DynamicCard { ID = Whisker, ActionActivateIndex = new[] {
        new ActivationCardIndex { ActionIndex = 2, ActionDescription = BC.Breakaway * 16 },
        new ActivationCardIndex { ActionIndex = 1, ActionDescription = Whisker * 16 } } };
    var battle = new BattleCmdData { ActivableCards = new[] { staleWhisker }, ActivableDescriptions = new[] { Whisker * 16 },
        AttackableCards = first.ToArray(), CanMainPhaseTwo = true, CanEndPhase = true };
    battle.AttackableCards[0].CanDirectAttack = true;
    OmegaBotWrapper.BotResponseValidator.SanitizeBattleCmd(ref battle, 0);
    Check(battle.ActivableCards.Single().ActionActivateIndex.Single().ActionIndex == 0, "14:58 Whisker remapped from stale Main Phase index 1 to only Battle index 0");
    BattleCmdResponse Validate(BattleAction action, ushort index) =>
        OmegaBotWrapper.BotResponseValidator.ValidateBattleCmd((action, index), battle, 0);
    Check(Validate(BattleAction.Activate, 0).Action == BattleAction.Activate, "valid activation survives");
    Check(Validate(BattleAction.Activate, 1).Action == BattleAction.Attack && Validate(BattleAction.Attack, 9).Index == 0,
        "invalid activation or attacker falls back to legal direct attack");
    battle.AttackableCards[0].CanDirectAttack = false;
    Check(Validate(BattleAction.Attack, 9).Action == BattleAction.ToMainPhaseTwo, "no blind attack into a blocker");
    battle.ActivableCards = new[] { staleWhisker };
    battle.ActivableDescriptions = new[] { BC.Breakaway * 16 };
    OmegaBotWrapper.BotResponseValidator.SanitizeBattleCmd(ref battle, 0);
    Check(battle.ActivableCards.Length == 0, "foreign effect not reassigned to Whisker");
    battle.AttackableCards = new[] { Attacker(Grain, 1700, 0, 3) };
    battle.ActivableCards = new[] { new DynamicCard { ID = 12345678, ActionActivateIndex = new[] {
        new ActivationCardIndex { ActionIndex = 0, ActionDescription = 12345678 * 16 },
        new ActivationCardIndex { ActionIndex = 1, ActionDescription = 12345678 * 16 + 1 } } } };
    battle.ActivableDescriptions = new[] { 12345678 * 16, 12345678 * 16 + 1 };
    OmegaBotWrapper.BotResponseValidator.SanitizeBattleCmd(ref battle, 0);
    Check(Validate(BattleAction.Activate, 1).Index == 1 && battle.ActivableCards.Single().ActionActivateIndex.Length == 2,
        "multiple legitimate effects on a non-Blitz card");
    Check(battle.AttackableCards.Single().ActionIndex[1] == 0, "stale single attacker gets index zero");
    battle.AttackableCards = new[] { Attacker(Grain, 1700, 0, 1), Attacker(Surge, 2300, 1, 7) };
    battle.ActivableCards = new[] { staleWhisker };
    battle.ActivableDescriptions = Array.Empty<int>();
    OmegaBotWrapper.BotResponseValidator.SanitizeBattleCmd(ref battle, 0);
    Check(battle.AttackableCards[0].ActionIndex[1] == 1 && battle.AttackableCards[1].ActionIndex[1] == 0,
        "preserve known attack index while repairing the other");
    Check(battle.ActivableCards.Single().ActionActivateIndex.Single().ActionIndex == 0,
        "14:58 single activation still works without descriptions");
    var wire27 = new DynamicCard { ID = Whisker, ActionActivateIndex = new[] {
        new ActivationCardIndex { ActionDescription = Whisker * 16 + 1, ActionIndex = 2 } } };
    Check(OmegaBotWrapper.BotActionUtilities.BattleEffectIndex(wire27, Whisker * 16) == -1,
        "do not replace Whisker hand summon with field effect");
    Check(OmegaBotWrapper.BotActionUtilities.BattleEffectIndex(wire27, Whisker * 16 + 1) == 2,
        "retain battle wire index despite filtered offers");
    var duplicate27 = new DynamicCard { ID = 1234, ActionActivateIndex = new[] { new ActivationCardIndex { ActionIndex = 0 } } };
    battle.ActivableCards = new[] { duplicate27, duplicate27 };
    battle.ActivableDescriptions = new[] { 0, 0 };
    OmegaBotWrapper.BotResponseValidator.SanitizeBattleCmd(ref battle, 0);
    Check(battle.ActivableCards.Length == 0 && Validate(BattleAction.Activate, 0).Action != BattleAction.Activate,
        "ambiguous generic battle index cannot be sent");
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
    var directedTracker = new InterruptionTracker(OpponentKnowledge.NameOf);
    var actor = Boss(42741437, 2); var receiver = Boss(77675029, 3);
    directedTracker.Observe(new InterruptionObservation { Turn = 3, NewTurn = true, OppMonsters = new[] { actor, receiver } });
    actor.ChainOnlyOwnTargets = new[] { receiver.CurrentCoordinates };
    receiver.CurrentChainTargets = new[] { actor.CurrentCoordinates };
    directedTracker.Observe(new InterruptionObservation { Turn = 3, OpponentChained = true, OppMonsters = new[] { receiver, actor } });
    Check(directedTracker.Activator.ID == actor.ID, "outgoing target outranks reciprocal target metadata");
    directedTracker.Observe(new InterruptionObservation { Turn = 3, AtIdle = true, OppMonsters = new[] { receiver, actor } });
    Check(directedTracker.Activator.ID == 0, "idle clears previous activator");
    var sophia = Boss(5352328, 1);
    sophia.Status = (int)Status.Chaining;
    var martha = Boss(37343995, 0);
    tracker.Observe(new InterruptionObservation { Turn = 5, NewTurn = true, OppMonsters = new[] { martha } });
    tracker.Observe(new InterruptionObservation { Turn = 5, OpponentChained = true, OppMonsters = new[] { martha, sophia } });
    Check(tracker.Activator.ID == sophia.ID, "00:55 Ghost Ogre answers Sophia, not Martha");
    martha.Status = (int)Status.Chaining;
    tracker.Observe(new InterruptionObservation { Turn = 5, OpponentChained = true, OppMonsters = new[] { martha, sophia } });
    Check(tracker.Activator.ID == martha.ID, "new link takes priority over old chain flags");
    int window = tracker.ResponseWindow;
    tracker.Observe(new InterruptionObservation { Turn = 5, OpponentChained = true, OppMonsters = new[] { sophia, martha } });
    Check(tracker.Activator.ID == martha.ID && tracker.ResponseWindow == window, "same chain keeps newest link across repeated prompts");
    martha.Status = 0;
    tracker.Observe(new InterruptionObservation { Turn = 5, OpponentChained = true, OppMonsters = new[] { martha, sophia } });
    Check(tracker.Activator.ID == sophia.ID, "previous link visible after newest resolves");
    martha.Status = (int)Status.Chaining;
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
        Hand = { 68625623, 27412542, 48770333, 433377, 59438930 }, Deck = { [68625623] = 2, [53417695] = 1 }, Extra = new[] { 93854893 }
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
        [58916810] = 2, [68625623] = 3, [27412542] = 3, [53417695] = 1, [84401954] = 3, [22912101] = 3, [64049762] = 3 } };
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
    var pax = Card(77913594, CardLocation.SpellZone, 1);
    pax.Type = (int)(CardType.Spell | CardType.QuickPlay);
    var empty = Array.Empty<DynamicCard>();
    Check(!ChainResolution.Evaluate(pax, Card(64049762), empty, 0).Useful, "10:47 Breakaway cannot prevent Pax searching and summoning");
    Check(ChainResolution.Evaluate(pax, Card(23526128), empty, 0).Useful, "Return Stroke can negate Pax");
    var continuous = Card(52335937, CardLocation.SpellZone, 1);
    continuous.Type = (int)(CardType.Spell | CardType.Continuous);
    Check(ChainResolution.Evaluate(continuous, Card(64049762), empty, 0).Adjustment > 0, "removing Betrayal before resolution stops its field effect");
    boss = Card(77675029, CardLocation.MonsterZone, 1);
    boss.Overlays = new[] { 37343995, 43863925 };
    var ogre = Card(59438930); ogre.Type = (int)CardType.Monster;
    var chalice = Card(25789292); chalice.Type = (int)(CardType.Spell | CardType.QuickPlay);
    Check(!ChainResolution.Evaluate(boss, ogre, new[] { boss }, 1).Useful, "10:57 Karmael can replace Ghost Ogre");
    Check(ChainResolution.Evaluate(boss, chalice, new[] { boss }, 1).Useful, "Chalice bypasses Karmael");
    Check(ChainResolution.Evaluate(boss, ogre, new[] { boss }, 1, true).Useful, "spent replacement no longer blocks removal");
    var mag = Card(59242457, CardLocation.MonsterZone, 1);
    mag.Overlays = new[] { 42741437 };
    Check(ChainResolution.SwapTarget(mag) == 42741437, "10:57 Magnifica can swap to attached Mikailis");
    Check(ChainResolution.Identify(default, new[] { ogre }, new[] { mag }, new[] { pax }).ID == mag.ID,
        "Ghost Ogre prompt narrows the field to the only eligible source");
    Check(ChainResolution.Identify(default, new[] { ogre }, new[] { mag, boss }, empty).ID == 0,
        "ambiguous source stays unknown");
    var tracker26 = new InterruptionTracker(OpponentKnowledge.NameOf);
    tracker26.Observe(new InterruptionObservation { Turn = 3, NewTurn = true, OppMonsters = new[] { mag, boss } });
    boss.ChainOnlyOwnTargets = new[] { field.CurrentCoordinates };
    tracker26.Observe(new InterruptionObservation { Turn = 3, OpponentChained = true, OppMonsters = new[] { mag, boss } });
    Check(tracker26.Activator.ID == boss.ID, "new outgoing target reveals the source without a chaining flag");
    var escapeLine = new BlitzcliqueComboPlanner { Hand = { 22912101, 30945251 }, Targets = { new(true, true, 5, 0, 42741437) } };
    Check(escapeLine.Forecast("Surge (hand)").Line.Contains("Overvolt"), "forecast keeps a second removal for the replacement Xyz");
    var orphan = new BlitzcliqueBotBrain.View { MySpells = { Card(433377, CardLocation.SpellZone), Card(alt, CardLocation.SpellZone) },
        Hand = { Card(30945251), Card(21501961), ogre } };
    Check(brain.StarterlessSearch(orphan), "10:57 convert spare engine resources into Crackle before the opponent starts");
    orphan.Hand.Add(Card(58916810));
    Check(!brain.StarterlessSearch(orphan), "do not search a redundant Crackle");
    Check(BlitzcliqueBotBrain.EmergencyThreshold(4, 2500, 3200) <= 3.5 &&
        BlitzcliqueBotBrain.EmergencyThreshold(4, 2500, 8000) == 4, "spend last interruption under pressure, preserve at high LP");
    var resolve = new ChainResolution.Link(ChainResolution.Effect.Resolve);
    var removal = new ChainResolution.Link(ChainResolution.Effect.Remove, 0);
    var replace = new ChainResolution.Link(ChainResolution.Effect.Replace, 1);
    Check(!ChainResolution.Resolve(resolve, removal).Stopped, "destroying a monster does not negate its effect");
    Check(!ChainResolution.Resolve(resolve, removal, replace).Removed, "replacement resolves before destruction");
    Check(ChainResolution.Resolve(resolve, removal, replace, new(ChainResolution.Effect.Negate, 2)).Removed,
        "fourth link negates the replacement and restores removal");
    DynamicCard Monster(int id)
    {
        var c = Card(id, CardLocation.MonsterZone);
        c.Level = (sbyte)Routes.Body.Of(id).Level;
        c.Type = (int)CardType.Monster;
        return c;
    }
    var emptyField = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000,
        MyMonsters = { Monster(kamra), Monster(kamra) }, Extra = new[] { BC.Dingirsu, BC.Drastrius } };
    var xyz = new IdleCmdData { SpecialSummonableCards = new[] { Card(BC.Dingirsu, CardLocation.Extra) } };
    string First(IdleCmdData cmd, BlitzcliqueBotBrain.View v) =>
        brain.RankActions(cmd, v, header).Ranking.FirstOrDefault()?.Option.Label ?? "";
    Check(First(xyz, emptyField).Contains("Dingirsu"), "13:53 defensive Dingirsu with two Kamra on empty opposing field");
    Check(First(new IdleCmdData(), emptyField) == "", "never execute a summon missing from Omega offers");
    emptyField.Hand.Add(Card(BC.Escape));
    xyz.SpellSetableCards = emptyField.Hand.ToArray();
    Check(First(xyz, emptyField) == "Set Escape", "keep live Kamra plus Escape interaction instead of consuming both");
    emptyField.Hand.Clear();
    emptyField.MyMonsters.Add(Monster(kamra));
    xyz = new IdleCmdData { SpecialSummonableCards = new[] { Card(BC.Dingirsu, CardLocation.Extra), Card(BC.Drastrius, CardLocation.Extra) } };
    Check(First(xyz, emptyField).Contains("Drastrius"), "three Level 8 bodies choose a monster negate before passing");
    var opener = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000, Extra = emptyField.Extra,
        Hand = { Card(BC.ReturnStroke), Card(kamra), Card(BC.MysticalSpaceTyphoon), Card(BC.Escape), Card(BC.Prison) } };
    var openingCmd = new IdleCmdData { SpellSetableCards = opener.Hand.ToArray(), ActivableCards = opener.Hand.ToArray() };
    Check(First(openingCmd, opener) == "Set Prison", "13:53 preserve Escape when either set card can recruit");
    boss.Overlays = new[] { 43863925, 16474916 };
    var stuck = new BlitzcliqueBotBrain.View { MyLp = 3800, OppLp = 8800, Hand = { Card(BC.Steppleader), chalice },
        OppGrave = { Card(43863925, CardLocation.Grave, 1) }, OppMonsters = { boss, mag } };
    var stuckCmd = new IdleCmdData { ActivableCards = stuck.Hand.ToArray(), SpellSetableCards = new[] { chalice } };
    Check(!brain.RankActions(stuckCmd, stuck, header).Actions.Any(a => a.Label == "Chalice on Karmael"),
        "13:53 save Chalice without a follow-up");
    stuck.Hand.Add(Card(BC.SurgeBlitzclique)); stuckCmd.ActivableCards = stuck.Hand.ToArray();
    Check(First(stuckCmd, stuck) == "Chalice on Karmael", "protect a real follow-up against Karmael");
    var second28 = new BotStateHeader { CurrentTurn = 2, CurrentPhase = (int)DuelPhase.Main1 };
    var hidden28 = Card(0, CardLocation.SpellZone, 1); hidden28.Position = (byte)CardPosition.FaceDownDefence;
    var breaker28 = Card(BC.MysticalSpaceTyphoon);
    var grain28 = Card(BC.GrainBlitzclique); grain28.Type = (int)CardType.Monster; grain28.Race = (int)CardRace.Thunder;
    grain28.Attack = 1200; grain28.Level = 2;
    var board28 = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000, OppMonsters = { mag, boss },
        OppGrave = { Card(43863925, CardLocation.Grave, 1) }, OppSpells = { hidden28 },
        Hand = { grain28, breaker28, Card(BC.HideoutCoulomb) } };
    var cmd28 = new IdleCmdData { ActivableCards = new[] { breaker28, board28.Hand[2] }, SummonableCards = new[] { grain28 }, CanBattlePhase = true };
    string Opening28() => brain.RankActions(cmd28, board28, second28).Ranking.First().Option.Label;
    Check(Opening28() == "Mystical Space Typhoon", "second into Karmael, Magnifica and possible Returnia: clear set before committing");
    cmd28.ActivableCards = new[] { board28.Hand[2] };
    Check(Opening28() != "Mystical Space Typhoon", "cannot spend a breaker missing from current offers");
    board28.Hand.Add(chalice); board28.Hand.Add(Card(BC.SurgeBlitzclique));
    cmd28.ActivableCards = board28.Hand.ToArray();
    Check(Opening28() == "Chalice on Karmael", "protect follow-up from known replacement before blind removal");
    var tribute28 = new BlitzcliqueComboPlanner { KarmaelLive = true, Hand = { BC.ThunderKing },
        Targets = { new(true, true, 8, SwapInto: 42741437, EnemyId: 59242457) } };
    Check(tribute28.Play("Thunder King tribute", BC.ThunderKing) && tribute28.KarmaelLive,
        "tributing Magnifica alone cannot turn off Karmael");
    var clear28 = new BlitzcliqueComboPlanner { KarmaelLive = true, Hand = { BC.ThunderKing },
        Targets = { new(true, true, 8, SwapInto: 42741437, EnemyId: 59242457), new(true, true, 8, EnemyId: 77675029) } };
    Check(clear28.Play("Thunder King tribute", BC.ThunderKing) && !clear28.KarmaelLive &&
        clear28.Targets.Any(x => x.EnemyId == 59242457), "tribute live Karmael before a replaceable payoff");
    var hand28 = new BlitzcliqueComboPlanner { FutureRoutes = true, Hand = { BC.ThunderKing, BC.Steppleader, BC.EmiBlitzclique, BC.GhostOgre, BC.GrainBlitzclique },
        Targets = { new(true, true, 8, EnemyId: 77675029) } };
    Check(hand28.Forecast("Thunder King tribute").Line == "", "12:23 skip gifting Thunder King without follow-up removal");
    hand28.Hand.Add(BC.PairBear);
    Check(hand28.Forecast("Thunder King tribute").Line.StartsWith("Thunder King tribute"), "usable Pair Bear permits tribute");
    hand28.Used.Add(BC.PairBear * 16);
    Check(hand28.Forecast("Thunder King tribute").Line == "", "spent Pair Bear cannot clear gift");
    var surge28 = new BlitzcliqueComboPlanner { FutureRoutes = true, Hand = { BC.ThunderKing, BC.SurgeBlitzclique },
        Targets = { new(true, true, 8, EnemyId: 42741437) } };
    Check(surge28.Play("Surge (hand)", BC.SurgeBlitzclique) && surge28.Field.Contains(BC.ThunderKing) &&
        surge28.Hand.Contains(BC.SurgeBlitzclique), "12:27 keep Thunder King as own attacker after Surge");
    var unguarded28 = TurnOutlook.From(0, 0, 0, new[] { 3000, 1200 }, 4000);
    var protected28 = TurnOutlook.From(1, 1, 1, new[] { 3000, 1200 }, 4000);
    Check(unguarded28.Counterattack == 1200 && protected28.Counterattack == 4200 &&
        protected28.Value() > unguarded28.Value(), "counterattack after a forced response rewards protection and follow-up");
    Check(protected28.Value() > (protected28 with { Blocked = true }).Value(), "do not count an open-field finish through a blocker");
    var reserve28 = new BlitzcliqueComboPlanner { Grave = { BC.ReturnStroke, BC.EmiBlitzclique },
        Hand = { BC.GhostOgre, BC.GhostOgre, BC.Prison }, Field = { BC.SurgeBlitzclique }, StrokeReady = true };
    Check(reserve28.NextTurn() is { Answers: 2, Starters: 1, Recoveries: 1 }, "count distinct interactions, grave recovery and retained starter");
    reserve28.GraveRisk = true;
    Check(reserve28.NextTurn().Recoveries == 0, "do not rely on unsafe grave access");
    var tuner = Card(BC.GhostOgre); tuner.Level = 3; tuner.Type = (int)(CardType.Monster | CardType.Tuner);
    var ladder = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000, Hand = { tuner, Card(BC.Overvolt) },
        Extra = new[] { BC.PrimaDonna, BC.CoralDragon, BC.Gymir, BC.Shatranga },
        MyMonsters = { Monster(BC.SurgeBlitzclique), Monster(BC.CrackleBlitzclique) }, OppMonsters = { mag } };
    var ladderCmd = new IdleCmdData { SummonableCards = new[] { tuner }, ActivableCards = new[] { ladder.Hand[1] } };
    Check(First(ladderCmd, ladder).StartsWith("Normal Summon"), "use Ogre before Overvolt closes the Extra Deck");
    ladder.MyMonsters.Add(Monster(BC.GhostOgre)); ladder.Hand.RemoveAt(0);
    ladderCmd = new IdleCmdData { SpecialSummonableCards = new[] { Card(BC.PrimaDonna, CardLocation.Extra) } };
    var intermediate = brain.RankActions(ladderCmd, ladder, header).Actions;
    Check(intermediate.Any(a => a.Reason.Contains("Prima Donna") && a.Reason.Contains("Gymir")), "offered intermediate leads to WATER Synchro");
    var eight = Monster(BC.Kamra);
    var rank8 = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000, MyMonsters = { eight, eight },
        Extra = emptyField.Extra, OppMonsters = { mag }, Hand = { Card(BC.SurgeBlitzclique) } };
    Check(First(new IdleCmdData { SpecialSummonableCards = new[] { Card(BC.Dingirsu, CardLocation.Extra) },
        ActivableCards = rank8.Hand.ToArray() }, rank8).Contains("Dingirsu"), "non-targeting send before Surge against Magnifica");
    var whisker = Card(BC.WhiskerBlitzclique); whisker.Race = (int)CardRace.Thunder; whisker.Type = (int)CardType.Monster;
    var finishWhisker = whisker; finishWhisker.Attack = 3000;
    var finishCrackle = finishWhisker; finishCrackle.ID = BC.CrackleBlitzclique; finishCrackle.Attack = 1500;
    var finisherView = new BlitzcliqueBotBrain.View { OppLp = 5800, Hand = { finishWhisker, finishCrackle },
        MySpells = { Card(BC.HideoutCoulomb, CardLocation.SpellZone) } };
    var ding = Monster(BC.Dingirsu); ding.Attack = 2600;
    var surgeBody = Monster(BC.SurgeBlitzclique); surgeBody.Attack = 2300;
    finisherView.MyMonsters.AddRange(new[] { ding, surgeBody });
    var finishCmd = new IdleCmdData { CanBattlePhase = true, ActivableCards = new[] { finishWhisker } };
    Check(First(finishCmd, finisherView) == "Whisker (hand)" && brain.WhiskerFinish(finisherView, 4900).Count == 1,
        "14:58 close in Main Phase with one Whisker, preserving Crackle");
    finisherView.OppLp = 10000;
    Check(brain.WhiskerFinish(finisherView, 4900) == (2, 5500), "two Thunder monsters when both required");
    finisherView.OppMonsters.Add(boss); finisherView.OppGrave.Add(Card(16474916, CardLocation.Grave, 1));
    Check(brain.MainFinish(finisherView, finishCmd, header) == 0, "live Karmael prevents false Whisker lethal");
    Check(!brain.SafeEndEffect(finisherView, finishWhisker), "14:55 hold voluntary Whisker through Karmael in End Phase");
    finisherView.OppMonsters.Clear();
    Check(brain.SafeEndEffect(finisherView, finishWhisker), "release Whisker once replacement is gone");
    // 23:17 opening and recovery decisions. Each next prompt represents a confirmed resolution.
    var night = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000, OppHandCount = 4, BanishInstead = true,
        Hand = { tuner, chalice, chalice }, MyMonsters = { Monster(BC.CrackleBlitzclique) },
        Extra = new[] { BC.CoralDragon, BC.Brionac, BC.Gymir } };
    var openingNight = new IdleCmdData { SummonableCards = new[] { tuner }, SpellSetableCards = new[] { chalice } };
    Check(First(openingNight, night).StartsWith("Normal Summon"), "23:11 turn stranded Ogre into a tuner before setting both Chalices");
    night.Hand.Remove(tuner); night.MyMonsters.Add(Monster(BC.GhostOgre));
    Check(First(new IdleCmdData { SpecialSummonableCards = night.Extra.Take(2).Select(i => Card(i, CardLocation.Extra)).ToArray() }, night)
        .Contains("Coral"), "future Coral pressure on empty field under Shifter");
    Check(First(new IdleCmdData(), night) == "", "no invented Synchro command");
    var faceDownChalice = Card(BC.ForbiddenChalice, CardLocation.SpellZone);
    faceDownChalice.Position = (byte)CardPosition.FaceDownDefence;
    night.MySpells.Add(faceDownChalice);
    Check(First(new IdleCmdData { SpellSetableCards = new[] { chalice } }, night) == "", "reserve second Chalice against Twin Twisters");
    night.MyLp = 1800;
    Check(!BlitzcliqueBotBrain.ReserveDuplicate(night, BC.ForbiddenChalice), "critical LP: do not withhold needed defense");
    night.MyLp = 8000;
    var trackerNight = new InterruptionTracker(OpponentKnowledge.NameOf);
    Check(!trackerNight.ObserveProgress(1, 8000, night.MyMonsters), "opening is not a stalled turn");
    night.MyMonsters.Clear();
    Check(trackerNight.ObserveProgress(3, 8000, night.MyMonsters) && trackerNight.Rebuilding, "recover after losing the board");
    int pressureNight = trackerNight.Recovery;
    Check(!trackerNight.ObserveProgress(3, 8000, night.MyMonsters) && trackerNight.Recovery == pressureNight,
        "repeated prompts within one turn do not inflate pressure");
    trackerNight.ObserveProgress(5, 8000, night.MyMonsters);
    trackerNight.ObserveProgress(7, 8000, night.MyMonsters);
    Check(trackerNight.Recovery == 3, "bounded escalation across empty turns");
    trackerNight.ObserveProgress(9, 6000, night.MyMonsters);
    Check(trackerNight.Recovery == 0, "damage resets stagnation");
    trackerNight.ObserveProgress(11, 6000, night.MyMonsters);
    trackerNight.ObserveProgress(11, 6000, new[] { ding });
    Check(trackerNight.Recovery == 0, "rebuilding the field resets pressure immediately");
    trackerNight.Reset();
    Check(!trackerNight.ObserveProgress(1, 8000, night.MyMonsters), "no rematch carry-over");
    var reboot = new BlitzcliqueBotBrain(new BotTest.Game.AI.Heuristics.WindBotInspiredCardEvaluator(),
        new OmegaBotWrapper.Heuristics.DefaultBoardEvaluator(), variant: variant);
    night.BanishInstead = false;
    night.Hand = new() { tuner, Card(BC.Kamra) }; night.MySpells.Clear();
    var hidden = Card(0, CardLocation.SpellZone, 1);
    hidden.Position = (byte)CardPosition.FaceDownDefence;
    night.OppSpells.Add(hidden);
    reboot.ObserveRecovery(1, night); reboot.ObserveRecovery(3, night); reboot.ObserveRecovery(5, night);
    var recoverCmd = new IdleCmdData { CanBattlePhase = true, SummonableCards = new[] { tuner } };
    Check(reboot.RankActions(recoverCmd, night, header).Ranking.FirstOrDefault()?.Option.Label.StartsWith("Normal Summon") == true,
        "23:14 T5 convert Ogre to a Kamra draw after empty turns");
    var loneAlt = Card(BC.Alternator, CardLocation.SpellZone);
    night.MySpells.Add(loneAlt);
    recoverCmd.ActivableCards = new[] { night.Hand[1] };
    var rankedNight = reboot.RankActions(recoverCmd, night, header);
    Check(rankedNight.Ranking.FirstOrDefault()?.Option.Label == "Kamra (hand)" && reboot.KamraCost(loneAlt, night) > 0,
        "23:14 T7 use face-up Alternator for Kamra with no other starter");
    Check(rankedNight.Forecasts.Any(x => x.Line.Contains("Alternator (GY)")), "simulate the trap payment and subsequent grave search");
    night.BanishInstead = true;
    Check(reboot.KamraCost(loneAlt, night) < 0, "Shifter removes the grave search from valuation");
    night.BanishInstead = false;
    night.OppLp = 1400;
    Check(First(new IdleCmdData { CanBattlePhase = true, SummonableCards = new[] { finishCrackle } },
        new BlitzcliqueBotBrain.View { MyLp = 5000, OppLp = 1400, Hand = { finishCrackle } }).StartsWith("Normal Summon"),
        "use the last Crackle for direct lethal instead of holding it");
    var cheapFinish = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 1400, Hand = { finishWhisker, finishCrackle } };
    Check(First(new IdleCmdData { CanBattlePhase = true, SummonableCards = new[] { finishCrackle },
        ActivableCards = new[] { finishWhisker } }, cheapFinish).StartsWith("Normal Summon"),
        "avoid hand-only lock when a normal summon wins");
    var token = Monster(123456); token.Type = (int)(CardType.Normal | CardType.Monster);
    var liveEffect = Monster(654321); liveEffect.Type = (int)(CardType.Monster | CardType.Effect);
    Check(ChainResolution.Identify(default, new[] { finishCrackle }, new[] { token, liveEffect }, empty).ID == liveEffect.ID,
        "a vanilla monster cannot be the source of a monster effect");
    var aim = new InterruptionTracker(OpponentKnowledge.NameOf);
    var targetMag = mag;
    targetMag.CurrentCoordinates = new CardCoordinate { Controller = 1, Location = (byte)CardLocation.MonsterZone, Sequence = 2 };
    aim.Aim(BC.ForbiddenChalice, targetMag);
    Check(aim.TargetIndex(BC.ForbiddenChalice, new[] { tuner }, DHint.TARGET, 1) < 0, "cost prompt preserves intended enemy");
    Check(aim.TargetIndex(BC.ForbiddenChalice, new[] { boss, targetMag }, DHint.DISABLE, 1) == 1, "14:33 Chalice follows Magnifica over Karmael");
    Check(aim.TargetIndex(BC.ForbiddenChalice, new[] { targetMag }, DHint.DISABLE, 1) < 0, "target consumed once");
    var kas = targetMag; kas.ID = 78135091; kas.Alias = 78135071;
    aim.Aim(BC.InfiniteImpermanence, kas);
    var original = kas; original.ID = kas.Alias; original.Alias = 0;
    Check(aim.TargetIndex(BC.InfiniteImpermanence, new[] { boss, original }, DHint.TARGET, 1) == 1, "14:24 match Kaspitell across printings");
    aim.Aim(BC.ForbiddenChalice, targetMag);
    Check(aim.TargetIndex(BC.ForbiddenChalice, new[] { mag, kas }, DHint.FACEUP, 1) < 0, "same name elsewhere and replacement in old zone both require rescoring");
    var own = new[] { whisker, Card(BC.HideoutCoulomb), Card(BC.Steppleader) };
    Check(BlitzcliqueBotBrain.WhiskerTargets(own, 0, 2, _ => true, _ => 10).Count == 0, "14:28 skip optional self-destruction");
    Check(BlitzcliqueBotBrain.WhiskerTargets(own, 1, 2, _ => true, _ => 10).Single() == 2, "mandatory destruction preserves Whisker and Coulomb");
    var replay = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000,
        Hand = { Card(kamra), Card(BC.Steppleader), Card(BC.Breakaway), tuner, Card(BC.HideoutCoulomb) },
        Extra = new[] { BC.CoralDragon, BC.Brionac }, OppGrave = { Card(91800273, CardLocation.Grave, 1) } };
    var trackedShifter = new ShifterWindow();
    void ObserveReplay(int turn)
    {
        trackedShifter.Observe(turn, replay.OppGrave, replay.OppMonsters);
        replay.BanishInstead = trackedShifter.Active(turn);
    }
    ObserveReplay(1);
    var offered = new[] { BC.EmiBlitzclique, BC.CrackleBlitzclique };
    var search = brain.SearchRoute(replay, offered, true);
    Check(replay.BanishInstead && search.Id == BC.CrackleBlitzclique && search.Line.Contains("Coral"), "14:33 plan Crackle + Ogre into Coral under Shifter");
    Check(brain.SearchRoute(replay, offered.Take(1), true).Id == 0, "cannot search an absent Crackle");
    replay.OppMonsters.Add(Monster(BC.SurgeBlitzclique));
    Check(brain.SearchRoute(replay, offered, false, replay.Hand[1]).Id == 0, "Alternator cannot spend its required Steppleader");
    Check(brain.SearchRoute(replay, offered, false, replay.Hand[2]).Id == BC.CrackleBlitzclique, "Alternator keeps both Synchro materials");
    var stepField = Card(BC.Steppleader, CardLocation.SpellZone);
    stepField.ActionActivateIndex = new[] { new ActivationCardIndex { ActionDescription = BC.Steppleader * 16 + 1, ActionIndex = 0 } };
    var crackleHand = Card(BC.CrackleBlitzclique); crackleHand.Level = 3;
    crackleHand.Type = (int)CardType.Monster; crackleHand.Race = (int)CardRace.Thunder;
    replay.MySpells.Add(stepField);
    replay.Hand = new() { tuner, crackleHand, Card(BC.Breakaway) };
    Check(First(new IdleCmdData { ActivableCards = new[] { stepField }, SummonableCards = new[] { tuner, crackleHand } }, replay)
        == "Steppleader effect", "14:33 deploy Crackle before spending Normal Summon");
    var onlyGrain = Card(BC.GrainBlitzclique);
    onlyGrain.Type = (int)CardType.Monster; onlyGrain.Race = (int)CardRace.Thunder; onlyGrain.Attack = 1200;
    var opening27 = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000,
        Hand = { onlyGrain, Card(BC.Kamra), Card(BC.Alternator), Card(25789292) }, MySpells = { stepField } };
    var offer27 = new IdleCmdData { ActivableCards = new[] { stepField }, SummonableCards = new[] { onlyGrain } };
    Check(First(offer27, opening27) == "Steppleader effect", "11:56 preserve normal summon and deploy last Thunder via Steppleader");
    offer27.ActivableCards = Array.Empty<DynamicCard>();
    Check(First(offer27, opening27).StartsWith("Normal Summon"), "replan when Steppleader disappears");
    var counter = Card(998877, CardLocation.MonsterZone, 1); counter.Attack = 3100;
    counter.Position = (byte)CardPosition.FaceUpDefence;
    var weak27 = Card(998878, CardLocation.MonsterZone, 1); weak27.Attack = 500;
    var targets27 = new[] { counter, weak27 };
    var bare27 = Array.Empty<DynamicCard>();
    Check(DefensiveSimulator.NextTurn(targets27, bare27) == 3600 &&
        DefensiveSimulator.Visible(targets27, bare27) == 500, "separate next-turn attackers from current attacks");
    Check(DefensiveSimulator.RemovalGain(counter, targets27, bare27, 3000) >
        DefensiveSimulator.RemovalGain(weak27, targets27, bare27, 3000) + 10, "prefer the removal that prevents lethal");
    Check(BattleDamage.EmergencySet(new[] { onlyGrain }, new[] { onlyGrain }, targets27, bare27, 3000).ID == onlyGrain.ID,
        "set to prevent lethal from a visible defender next turn");
    var spare27 = Card(BC.PairBear);
    var recover27 = new BlitzcliqueBotBrain.View { MyLp = 2400, OppLp = 5000, OppMonsters = { counter },
        Hand = { spare27, Card(BC.Kamra) } };
    Check(!brain.RebuildWithPair(recover27, false), "preserve last live removal");
    recover27.Hand.Add(spare27);
    Check(First(new IdleCmdData { SpellSetableCards = new[] { spare27 } }, recover27) == "Set spare Pair Bear",
        "rebuild with spare spell and stranded Kamra");
    recover27.Hand.RemoveAt(2);
    var fuel27 = Card(BC.PairBear, CardLocation.SpellZone); fuel27.Position = (byte)CardPosition.FaceDownDefence;
    recover27.MySpells.Add(fuel27);
    Check(First(new IdleCmdData { ActivableCards = new[] { recover27.Hand[1] } }, recover27) == "Kamra (hand)",
        "recheck Kamra after setting spare");
    var evidence27 = new ChainEvidence();
    var set27 = Card(0, CardLocation.SpellZone, 1); set27.Position = (byte)CardPosition.FaceDownDefence;
    evidence27.Observe(new InterruptionObservation { AtIdle = true, OppSpells = new[] { set27 } });
    var flip27 = Card(1234567, CardLocation.SpellZone, 1);
    var other27 = Card(7654321, CardLocation.SpellZone, 1); other27.CurrentCoordinates.Sequence = 1;
    evidence27.Observe(new InterruptionObservation { NewTurn = true, OpponentChained = true, OppSpells = new[] { flip27, other27 } });
    Check(evidence27.Source.ID == flip27.ID, "track previously set zone across a turn boundary");
    evidence27.Observe(new InterruptionObservation { AtIdle = true, OppSpells = new[] { flip27 } });
    Check(evidence27.Source.ID == 0, "idle clears prior chain");
    replay.MySpells.Clear(); replay.Hand.Remove(crackleHand);
    replay.MyMonsters.Add(Monster(BC.CrackleBlitzclique));
    Check(First(new IdleCmdData { SummonableCards = new[] { tuner } }, replay).StartsWith("Normal Summon"), "Ogre remains usable as a tuner");
    replay.MyMonsters.Add(Monster(BC.GhostOgre)); replay.Hand.Remove(tuner);
    Check(First(new IdleCmdData { SpecialSummonableCards = replay.Extra.Select(i => Card(i, CardLocation.Extra)).ToArray() }, replay)
        .Contains("Coral"), "under Shifter prefer Coral to Brionac requiring a discard to grave");
    replay.MyMonsters.Clear();
    ObserveReplay(2);
    Check(replay.BanishInstead, "Shifter persists on following turn");
    ObserveReplay(3);
    Check(!replay.BanishInstead, "Shifter in grave does not renew itself");
    var gibrine = Card(5530780, CardLocation.MonsterZone, 1);
    gibrine.Attack = 2100; targetMag.Attack = 2800;
    gibrine.Type = targetMag.Type = (int)(CardType.Monster | CardType.Xyz);
    replay.OppMonsters = new() { gibrine, targetMag };
    Check(BlitzcliqueBotBrain.DamageAfter(replay, gibrine, BC.GhostOgre) == 7200, "Gibrine destruction leaves two boosted Magnifica attacks");
    replay.OppMonsters.Remove(gibrine);
    Check(BlitzcliqueBotBrain.DamageAfter(replay, targetMag, BC.ForbiddenChalice) == 3200, "Chalice stops second attack but adds 400 ATK");
    var cyclone = Card(8267140, CardLocation.SpellZone, 1);
    var stroke = Card(BC.ReturnStroke, CardLocation.SpellZone);
    replay.MySpells.Add(stroke);
    cyclone.CurrentChainTargets = new[] { stroke.CurrentCoordinates };
    Check(BlitzcliqueBotBrain.CycloneThreat(cyclone, replay) == 10, "Cyclone targeting Return Stroke is urgent");
    var twin28 = Card(43898403, CardLocation.SpellZone, 1);
    twin28.Type = (int)(CardType.Spell | CardType.QuickPlay);
    var alt28 = Card(BC.Alternator, CardLocation.SpellZone); alt28.CurrentCoordinates.Sequence = 1;
    var mst28 = Card(BC.MysticalSpaceTyphoon, CardLocation.SpellZone); mst28.CurrentCoordinates.Sequence = 2;
    var defenses28 = new[] { stroke, alt28, mst28 };
    double Loss28(bool banish = false) => ChainResolution.TwisterThreat(twin28, defenses28, banish, out _);
    Check(OpponentKnowledge.NameOf(twin28.ID) == "Twin Twisters" && Loss28() == 5, "Twin Twisters: unknown targets remain uncertain");
    twin28.ChainOnlyOwnTargets = new[] { stroke.CurrentCoordinates, alt28.CurrentCoordinates };
    Check(Loss28() < Loss28(true), "Twin Twisters: grave value disappears under Shifter");
    twin28.ChainOnlyOwnTargets = new[] { mst28.CurrentCoordinates, alt28.CurrentCoordinates };
    Check(Loss28() == 7, "Twin Twisters: two live targets count separately");
    defenses28[2].Status = (int)Status.Chaining;
    Check(Loss28() == 3, "Twin Twisters: resolving one-shot card is expendable");
    twin28.ChainOnlyOwnTargets = new[] { hidden28.CurrentCoordinates };
    Check(Loss28() == 0, "Twin Twisters: same slot on opposite controller does not threaten our card");
    twin28.ChainOnlyOwnTargets = null!;
    defenses28[0].CurrentChainTargets = new[] { twin28.CurrentCoordinates };
    Check(Loss28() == 3, "Twin Twisters: recover target from incoming edge");
    var tracking28 = new ChainEvidence();
    var stella28 = Card(43863925, CardLocation.MonsterZone, 1);
    stella28.Type = (int)(CardType.Monster | CardType.Effect); stella28.CurrentCoordinates.Sequence = 3;
    var martha28 = Card(37343995, CardLocation.MonsterZone, 1); martha28.Type = stella28.Type;
    tracking28.Observe(new InterruptionObservation { AtIdle = true, OppMonsters = new[] { martha28 } });
    tracking28.Observe(new InterruptionObservation { OpponentChained = true, OppMonsters = new[] { martha28, stella28 } });
    Check(tracking28.PossibleMonster.ID == stella28.ID && tracking28.Source.ID == 0, "Stella after Martha is a hypothesis, not targeting permission");
    tracking28.Observe(new InterruptionObservation { OpponentChained = true, OppSpells = new[] { twin28 },
        OppMonsters = new[] { martha28, stella28 }, OurField = defenses28 });
    Check(tracking28.Source.ID == twin28.ID && tracking28.PossibleMonster.ID == 0, "unique reverse edge displaces unconfirmed Stella");
    var pilot = new BlitzcliqueBotBrain(new BotTest.Game.AI.Heuristics.WindBotInspiredCardEvaluator(),
        new OmegaBotWrapper.Heuristics.DefaultBoardEvaluator(), variant: BlitzcliqueVariant.Genesys);
    var leader29 = Card(BC.Steppleader, CardLocation.SpellZone);
    leader29.Type = (int)(CardType.Spell | CardType.Continuous);
    var board29 = new BlitzcliqueBotBrain.View { MyLp = 5500, OppLp = 8000, MySpells = { leader29 }, Hand = { Card(BC.Kamra) } };
    Check(pilot.KamraCost(leader29, board29) == 3, "13:22 Steppleader without a Thunder can pay for Kamra");
    board29.MyMonsters.AddRange(new[] { Monster(BC.GrainBlitzclique), Monster(BC.EmiBlitzclique) });
    Check(pilot.KamraCost(leader29, board29) == 13, "13:22 both live searches raise the value of destroying Steppleader");
    board29.Hand.Add(Card(BC.ThunderKing));
    Check(pilot.KamraCost(leader29, board29) < 0, "keep a live Steppleader for Thunder King");
    var sim29 = new BlitzcliqueComboPlanner { FutureRoutes = true, BanishInstead = true, Leader = true,
        Field = { BC.EmiBlitzclique, BC.GrainBlitzclique }, Hand = { BC.Kamra },
        Targets = { new(false, true, 5, BC.Steppleader) }, Deck = { [BC.Alternator] = 1, [BC.Breakaway] = 1 } };
    Check(sim29.Play("Kamra (hand)", BC.Kamra) && !sim29.Leader && sim29.Grave.Count == 0 &&
        sim29.Hand.Contains(BC.Alternator) && sim29.Hand.Contains(BC.Breakaway), "Kamra triggers Emi and Grain even under banishment");
    var mik29 = Card(42741437, CardLocation.MonsterZone, 1);
    mik29.Attack = 2500; mik29.Type = stella28.Type;
    tuner.ActionIndex = new[] { 0, -1, -1, 0 };
    var rebuild29 = new BlitzcliqueBotBrain.View { MyLp = 5500, OppLp = 8000,
        OppMonsters = { mik29 }, Hand = { tuner, Card(BC.Kamra), Card(BC.ThunderKing) } };
    var (choices29, _, ranks29) = pilot.RankActions(new IdleCmdData { SummonableCards = new[] { tuner } }, rebuild29, header);
    var route29 = ranks29.Count > 0 && ranks29[0].Adjusted > 0 ? choices29[ranks29[0].Index] : null;
    Check(pilot.OgreRecovery(rebuild29) && route29?.Reason.StartsWith("prepare Kamra") == true, "13:22 T4 prepare Ogre against Mikailis");
    route29?.Execute();
    rebuild29.Hand.Remove(tuner); rebuild29.MyMonsters.Add(Monster(BC.GhostOgre));
    Check(pilot.RankActions(new IdleCmdData { ActivableCards = new[] { rebuild29.Hand[0] } }, rebuild29, header)
        .Ranking.FirstOrDefault()?.Option.Label == "Kamra (hand)", "13:22 T4 actually follow through with Kamra");
    var chalice29 = Card(BC.ForbiddenChalice, CardLocation.SpellZone);
    chalice29.CurrentCoordinates.Sequence = 3; chalice29.Position = (byte)CardPosition.FaceDownDefence;
    mik29.ChainOnlyOwnTargets = new[] { chalice29.CurrentCoordinates };
    Check(ChainResolution.Threatened(mik29, chalice29) && !ChainResolution.Threatened(mik29, alt28), "only the targeted Chalice gets priority");
    var ogre29 = ChainResolution.Evaluate(mik29, tuner, new[] { mik29 }, 0);
    Check(ogre29.RemovesBody && !ogre29.StopsEffect && ChainResolution.Evaluate(mik29, chalice29, new[] { mik29 }, 0).StopsEffect,
        "Ogre removes Mikailis but only Chalice stops the effect");
    var negate29 = ChainResolution.Evaluate(mik29, chalice29, new[] { mik29 }, 0);
    Check(ChainResolution.ResponsePriority(negate29, mik29, chalice29) > ChainResolution.ResponsePriority(negate29, mik29, alt28),
        "use threatened negate before an equivalent safe one");
    var evidence29 = new ChainEvidence();
    var persistent29 = leader29; persistent29.CurrentCoordinates.Controller = 1;
    evidence29.Observe(new InterruptionObservation { AtIdle = true, OppSpells = new[] { persistent29 } });
    evidence29.Observe(new InterruptionObservation { NewTurn = true, OpponentChained = true, OppSpells = new[] { persistent29 }, OppMonsters = new[] { martha28, stella28 } });
    Check(evidence29.Source.ID == 0 && ChainResolution.Identify(persistent29, new[] { tuner }, new[] { martha28, stella28 }, new[] { persistent29 }).ID == 0,
        "13:22 T5 old continuous spell cannot identify an ambiguous Ogre prompt");
    var marked29 = martha28; marked29.Status = (int)Status.Chaining;
    Check(ChainResolution.Identify(persistent29, new[] { tuner }, new[] { marked29, stella28 }, new[] { persistent29 }).ID == marked29.ID,
        "fresh chain marker beats stale continuous spell");
    var set29 = new IdleCmdData { MonsterSetableCards = new[] { tuner } };
    Check(DefensiveSimulator.EmptyField(set29, new[] { mik29 }, 5500, 8000, false, out _) == null &&
        DefensiveSimulator.EmptyField(set29, new[] { mik29 }, 2000, 8000, false, out _) != null, "hold Ogre unless blocking prevents visible lethal");
    var late30 = new ShifterWindow();
    late30.Observe(2, 1, 0, false);
    Check(late30.Active(2) && !late30.Active(3), "13:46 T2 first sample after an unseen opening does not extend Shifter");
    Check(late30.Reconcile(2, new[] { tuner }) && !late30.Active(2), "a legal Ogre cost supersedes an inferred lock");
    late30.Reset();
    late30.Observe(2, 0, 0, false);
    late30.Observe(2, 1, 0, true);
    Check(!late30.Reconcile(2, new[] { tuner }) && late30.Active(3), "a response before resolution cannot clear a fresh Shifter");
    late30.Observe(2, 1, 0, false, negated: true);
    Check(!late30.Active(3), "negated Shifter does not linger");
    var mag30 = Card(59242457, CardLocation.MonsterZone, 1);
    mag30.Attack = 2800; mag30.Overlays = new[] { 42741437 };
    Check(DefensiveSimulator.EmptyField(set29, new[] { mag30 }, 4400, 5200, false, out var block30) != null &&
        block30.Contains("without removal=2800"), "13:51 force Magnifica to remove the blocker rather than concede two attacks");
    var body30 = finishWhisker; body30.CurrentCoordinates.Location = (byte)CardLocation.MonsterZone;
    body30.CurrentCoordinates.Sequence = 2;
    var attacker30 = Card(85115736, CardLocation.MonsterZone, 1);
    attacker30.Type = (int)(CardType.Monster | CardType.Effect); attacker30.Attack = 1500;
    var hostile30 = Card(98338152, CardLocation.SpellZone, 1);
    hostile30.Type = (int)(CardType.Spell | CardType.QuickPlay);
    hostile30.ChainOnlyOwnTargets = new[] { body30.CurrentCoordinates };
    var rescue30 = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000, MyMonsters = { body30 },
        OppMonsters = { attacker30 }, OppSpells = { hostile30 } };
    Check(ChainResolution.CostRelief(hostile30, body30, DHint.RTOHAND, 1) > 0 &&
        ChainResolution.CostRelief(hostile30, body30, DHint.RTOHAND, 0) == 0 &&
        ChainResolution.CostRelief(hostile30, body30, DHint.DESTROY, 1) == 0,
        "targeted body is a preferred mandatory payment, never an automatic sacrifice");
    var risk30 = DefensiveSimulator.TargetLoss(rescue30.OppMonsters, rescue30.MyMonsters, body30, attacker30);
    Check(risk30.Taken == 4500 && risk30.Lost == 1500 && risk30.Saved == 0,
        "17:45 compare control change, loss of defender and removal after paying cost");
    foreach (var list30 in new[] { BlitzcliqueVariant.Advanced, BlitzcliqueVariant.Genesys })
    {
        var bot30 = new BlitzcliqueBotBrain(new BotTest.Game.AI.Heuristics.WindBotInspiredCardEvaluator(),
            new OmegaBotWrapper.Heuristics.DefaultBoardEvaluator(), variant: list30);
        var evade30 = bot30.BreakawayEscape(rescue30, hostile30);
        Check(evade30.Cost.ID == BC.WhiskerBlitzclique && evade30.Destroy.ID == attacker30.ID && evade30.Value >= 4,
            list30.Name + " protect targeted Whisker and remove the other attacker");
        var unknown30 = hostile30; unknown30.ChainOnlyOwnTargets = null!;
        Check(bot30.BreakawayEscape(rescue30, unknown30).Cost.ID == 0, list30.Name + " no dodge without a target");
        var opening30 = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 7200,
            MyMonsters = { eight }, Hand = { finishWhisker, tuner } };
        Check(bot30.RankActions(finishCmd, opening30, header).Actions.Any(a => a.Label == "Whisker (hand)"),
            list30.Name + " use Whisker for damage without destruction targets");
        Check(bot30.PrepareAlternator(opening30, false), list30.Name + " convert stranded Whisker to Crackle with a blocker");
        opening30.Hand.Add(finishCrackle);
        Check(!bot30.PrepareAlternator(opening30, true), list30.Name + " do not fetch a redundant Crackle");
    }
    Check(BlitzcliqueBotBrain.WhiskerCount(new double[] {100, 2, 1}, 3, 1, 1, false, false) == 1 &&
        BlitzcliqueBotBrain.WhiskerCount(new double[] {100, 2, 1}, 3, 0, 1, false, false) == 2 &&
        BlitzcliqueBotBrain.WhiskerCount(new double[] {100, 7, 6}, 3, 0, 3, true, false) == 3,
        "compare one, two and three Whisker bodies with a live negate or additional destruction");
    var group30 = new BlitzcliqueComboPlanner { Hand = { BC.WhiskerBlitzclique, BC.SurgeBlitzclique, BC.EmiBlitzclique },
        Field = { BC.GrainBlitzclique }, Free = 2, Targets = { new(true, true, 4) } };
    Check(group30.Play("Whisker (hand)", BC.WhiskerBlitzclique) && group30.Free == 0 &&
        group30.Hand.SequenceEqual(new[] { BC.SurgeBlitzclique }), "forecast Whisker keeps live Surge over spent Emi within two zones");
    DynamicCard Enemy31(int id, int atk, byte zone)
    {
        var c = Card(id, CardLocation.MonsterZone, 1);
        c.Attack = atk; c.CurrentCoordinates.Sequence = zone;
        c.Type = (int)(CardType.Monster | CardType.Effect);
        return c;
    }
    var emi31 = Monster(BC.EmiBlitzclique);
    emi31.Race = (int)CardRace.Thunder; emi31.Attack = 900; emi31.Defense = 300;
    var ari31 = Enemy31(1225009, 1600, 1);
    var lovely31 = Enemy31(2347656, 2900, 2);
    var yoa31 = Enemy31(1710647, 2400, 3);
    var defense31 = new BlitzcliqueBotBrain.View { MyLp = 8000, OppLp = 8000,
        MyMonsters = { emi31 }, OppMonsters = { ari31, lovely31, yoa31 } };
    var action31 = pilot.BattleBreakaway(defense31);
    Check(action31.Before == 6000 && action31.Cost.ID == BC.EmiBlitzclique &&
        action31.First.ID == lovely31.ID && action31.Follow.ID == yoa31.ID && action31.After == 0 &&
        action31.AfterCost == 4000, "18:03 protect Emi, remove Lovely, then Yoa and rebuild in defense");
    var altered31 = new BlitzcliqueBotBrain.View { MyLp = 8000, OppMonsters = { ari31 } };
    Check(BlitzcliqueBotBrain.FollowUpTarget(altered31).ID == ari31.ID,
        "reselect remaining attacker after the predicted second target leaves");
    altered31.OppMonsters.Clear();
    Check(BlitzcliqueBotBrain.FollowUpTarget(altered31).ID == 0, "never pin a vanished attacker");
    var protected31 = new BlitzcliqueBotBrain.View { MyLp = 8000, MyMonsters = { emi31 },
        OppMonsters = { ari31, Enemy31(24550676, 3500, 2) } };
    var cautious31 = pilot.BattleBreakaway(protected31);
    Check(cautious31.Follow.ID == 0 && cautious31.After == cautious31.AfterCost &&
        cautious31.First.ID != 24550676, "do not count an immune target as a second destruction or a revived blocker");
    var token31 = Enemy31(BC.MechbeastToken, 1700, 1);
    var enemy31 = Enemy31(73602965, 1200, 4);
    var ogre31 = Monster(BC.GhostOgre); ogre31.Defense = 1800;
    ogre31.Position = (byte)CardPosition.FaceDownDefence; ogre31.CurrentCoordinates.Sequence = 3;
    emi31.Position = (byte)CardPosition.FaceUpDefence; emi31.Defense = 800;
    ari31.CurrentCoordinates.Sequence = 2; ari31.Attack = 1300; yoa31.Attack = 2100;
    var last31 = new BlitzcliqueBotBrain.View { MyLp = 2000, OppLp = 8000, MyMonsters = { emi31, ogre31 },
        MySpells = { leader29, Card(BC.Alternator, CardLocation.SpellZone) },
        OppMonsters = { token31, ari31, yoa31, enemy31 } };
    Check(pilot.PrepareAlternator(last31, false), "18:09 ready Crackle using Steppleader despite two defenders");
    var line31 = pilot.BattleBreakaway(last31);
    Check(line31.Before >= 2000 && line31.After < 2000 && line31.Follow.ID != line31.First.ID,
        "18:10 two different removals produce a survival line before the first attack");
    yoa31.Attacked = true; last31.OppMonsters[2] = yoa31;
    last31.MyMonsters.Remove(ogre31); last31.Attacker = token31; last31.Defender = emi31;
    var delayed31 = pilot.BattleBreakaway(last31);
    Check(delayed31.Before == 3000 && delayed31.After < 2000 && delayed31.First.ID != yoa31.ID &&
        delayed31.Follow.ID != yoa31.ID, "18:10 recalculate after Ogre falls, ignore spent Yoa");
    token31.Attacked = true;
    var active31 = new BattleWindow(new[] { token31, yoa31 }, Array.Empty<DynamicCard>(), 1400, token31);
    Check(active31.Damage == 1700 && active31.After(token31) == 0 && active31.After(blockers: 1) == 0,
        "declared attack still counts once when engine already marks attacker spent");
    var lastThunder31 = new BlitzcliqueBotBrain.View { MyLp = 8000, MyMonsters = { emi31 },
        OppMonsters = { ari31 }, Attacker = ari31, Defender = emi31 };
    Check(pilot.BattleBreakaway(lastThunder31).Cost.ID == BC.EmiBlitzclique,
        "save the final Thunder from the declared attack even when LP are safe");
    last31.MyMonsters.Clear();
    Check(pilot.BattleBreakaway(last31).First.ID == 0, "no destruction mode without a Thunder payment");
    var tokenRisk31 = new BlitzcliqueBotBrain.View { MyLp = 3000, OppMonsters = { ari31 } };
    var tokenImpact31 = BlitzcliqueBotBrain.TokenRisk(tokenRisk31, true);
    Check(tokenImpact31.Lethal && tokenImpact31.Material && tokenImpact31.Added == 2000,
        "token creates lethal above 2000 LP and can supply Synchro material");
    foreach (int id31 in new[] { 1225009, 38114652, 1710647 })
    {
        var track31 = new InterruptionTracker(OpponentKnowledge.NameOf);
        var field31 = new[] { lovely31, Enemy31(id31, 1800, 3) };
        track31.Observe(new InterruptionObservation { Turn = 2, NewTurn = true, OppMonsters = new[] { lovely31 } });
        track31.Observe(new InterruptionObservation { Turn = 2, OppMonsters = field31 });
        track31.Observe(new InterruptionObservation { Turn = 2, OppMonsters = field31, OpponentChained = true });
        string why31 = "";
        Check(track31.Activator.ID == 0 && track31.PossibleMonster.ID == id31 &&
            track31.SummonThreat(new[] { tuner }, ref why31) > 0 &&
            track31.SummonThreat(new[] { chalice29 }, ref why31) == 0, $"infer summon trigger {id31} without guessing targeted removal");
        track31.Observe(new InterruptionObservation { Turn = 2, OppMonsters = field31, OpponentChained = true });
        Check(track31.PossibleMonster.ID == 0, "expire unconfirmed summon evidence");
    }
    var spentBoss = boss; spentBoss.Overlays = Array.Empty<int>();
    Check(!BlitzcliqueBotBrain.LiveKarmael(new[] { spentBoss }, 2, false), "re-evaluate Karmael after last detach");
    rank8.OppMonsters.Clear(); rank8.Hand = new() { whisker, Card(BC.Steppleader) };
    Check(First(new IdleCmdData { ActivableCards = rank8.Hand.ToArray(), SpecialSummonableCards =
        new[] { Card(BC.Dingirsu, CardLocation.Extra) } }, rank8) == "Activate Steppleader", "hold two Level 8s to bring out a third for Drastrius");
}
{
    var pool = new[] { BC.Shatranga, BC.AngelechyEnlisted, BC.Packbit, BC.Gymir, BC.PrimaDonna, BC.Archethys,
        BC.CoralDragon, BC.Brionac, BC.AlbaLenatus, BC.Dingirsu, BC.Drastrius, BC.SilentArk };
    var bodies = new[] { BC.GhostOgre, BC.CrackleBlitzclique, BC.SurgeBlitzclique }.Select(Routes.Body.Of).ToArray();
    var requiredPath = Routes.Search(bodies, pool, id => id == BC.Gymir ? 120 : 50,
        required: new[] { BC.CrackleBlitzclique, BC.SurgeBlitzclique });
    Check(requiredPath[BC.CoralDragon].Steps.Last() == BC.Gymir && requiredPath[BC.PrimaDonna].Steps.Last() == BC.Gymir,
        "plan a searched body used only in the second Synchro");
    Check(Routes.Search(bodies, pool, _ => 120, required: new[] { BC.CrackleBlitzclique, BC.CrackleBlitzclique }).Count == 0,
        "one copy cannot satisfy two material payments");
    var paths = Routes.Search(bodies, pool, id => id == BC.Gymir ? 120 : 50);
    Check(paths[BC.PrimaDonna].Steps.SequenceEqual(new[] { BC.PrimaDonna, BC.Gymir }) &&
        paths[BC.CoralDragon].Steps.SequenceEqual(new[] { BC.CoralDragon, BC.Gymir }), "both WATER tuner ladders reach Gymir");
    Check(!paths.ContainsKey(BC.Gymir) && paths.ContainsKey(BC.Shatranga), "LIGHT Ogre cannot directly make Gymir");
    Check(Routes.Search(bodies, pool, _ => 100, handOnly: true).Count == 0, "no Extra routes under Blitzclique lock");
    Check(!Routes.Search(bodies, new[] { BC.PrimaDonna }, _ => 90).Values.Any(r => r.Steps.Length > 1),
        "absent Extra copies never appear in a forecast");
    bool Can(int id, params int[] ids) => Routes.Legal(id, ids.Select(Routes.Body.Of).ToArray());
    Check(Can(BC.Dingirsu, BC.Kamra, BC.WhiskerBlitzclique) && !Can(BC.Drastrius, BC.Kamra, BC.Kamra), "Xyz material counts");
    Check(Can(BC.SilentArk, BC.SurgeBlitzclique, BC.SurgeBlitzclique) && !Can(BC.Dingirsu, BC.Dingirsu, BC.Kamra), "ranks are not levels");
    Check(Can(BC.Packbit, BC.GhostOgre, BC.SurgeBlitzclique, BC.EmiBlitzclique) &&
        Can(BC.Archethys, BC.GhostOgre, BC.CrackleBlitzclique, BC.CrackleBlitzclique), "multi-material Synchros");
    Check(Can(BC.Brionac, BC.GhostOgre, BC.CrackleBlitzclique) && !Can(BC.Brionac, BC.GhostOgre, BC.GhostOgre), "exactly one Tuner");
    Check(!Can(BC.AngelechyEnlisted, BC.GhostOgre, BC.EmiBlitzclique) &&
        Routes.Legal(BC.AngelechyEnlisted, new[] { new Routes.Body(1, 1, true, false, false), Routes.Body.Of(BC.EmiBlitzclique) }),
        "Enlisted requires a legal pair at level two");
    Check(Routes.Legal(BC.AlbaLenatus, new[] { Routes.Body.Of(Routes.Albaz) with { Enemy = true }, Routes.Body.Of(BC.CoralDragon) }) &&
        !Can(BC.AlbaLenatus, BC.CoralDragon, BC.Kamra), "contact Fusion requires Albaz and a Dragon");
    var staged = new BlitzcliqueComboPlanner { Field = { BC.Kamra, BC.Kamra }, Hand = { BC.WhiskerBlitzclique },
        Leader = true, Extra = pool };
    Check(staged.Forecast("Steppleader effect").Line.Contains("Drastrius"), "combo planner finds the third Level 8 before locking");
}
{
    var choices = new[] { new ScoredOption("Foolish Burial", 60, StepTags.DeckSend, 6),
        new ScoredOption("Coulomb effect", 64, StepTags.DeckSearch, 14) };
    var chances = new Dictionary<InterruptionKind, double> { [InterruptionKind.DeckAccess] = 0.8 };
    Check(BlitzcliqueBotBrain.Probe(choices, chances, 0, false, 0).Index == 0, "draw out a deck interruption with lower loss, independent of matchup");
    Check(BlitzcliqueBotBrain.Probe(choices, chances, 1, false, 0).Index < 0, "patient opponent: do not assume they take the bait");
    choices[1] = new ScoredOption("Surge (hand)", 68, StepTags.SpecialSummon, 0);
    Check(BlitzcliqueBotBrain.Probe(choices, chances, 0, true, 4).Index == 0, "Karmael probe protects a same-turn follow-up");
    Check(BlitzcliqueBotBrain.Probe(choices, chances, 0, true, 20).Index < 0, "avoid giving back a live Shifter");
    Check(BlitzcliqueBotBrain.Probe(choices.Take(1).ToArray(), chances, 0, true, 4).Index < 0, "no bait without a follow-up");
}
{
    DynamicCard PositionBody(int id, int atk, byte slot, CardPosition position, int index) => new()
    {
        ID = id, Attack = atk, BaseAttack = atk, Defense = 1000, Position = (byte)position,
        CurrentCoordinates = new CardCoordinate { Location = (byte)CardLocation.MonsterZone, Sequence = slot },
        ActionIndex = new[] { -1, -1, index }
    };
    var surge27 = PositionBody(BC.SurgeBlitzclique, 1800, 2, CardPosition.FaceDownDefence, 1);
    var emi27 = PositionBody(BC.EmiBlitzclique, 900, 0, CardPosition.FaceUpAttack, 0);
    var units = new[] { emi27, surge27 };
    var request = new IdleCmdData { ReposableCards = units, CanBattlePhase = true };
    var h = new BotStateHeader { CurrentTurn = 3, CurrentPhase = (int)DuelPhase.Main1 };
    var planner = new PositionPlanner();
    var trace = new List<string>();
    IdleCmdResponse? Decide(int lp, bool exiting, bool material = false, params DynamicCard[] enemy) =>
        planner.Choose(h, request, units, enemy, 800, lp, (_, _) => 1, (_, _) => material, trace.Add, exiting);
    Check(Decide(7200, false) == null, "prepare other plays before nonlethal attack");
    Check(Decide(7200, true) is { Action: MainAction.Repos, Index: 1 }, "10:53 flip Surge before leaving Main 1, retain Emi");
    Check(Decide(7200, true) == null, "no repeated position command on stale prompt");
    planner.Reset();
    Check(Decide(2700, false) is { Index: 1 } && trace.Any(s => s.Contains("lethal 2700")), "900 plus 1800 after flip is lethal");
    planner.Reset();
    Check(Decide(2701, false) == null, "no false lethal over exact projected damage");
    Check(Decide(8000, false, true) is { Index: 1 }, "unlock face-down material before normal plan");
    planner.Reset();
    var enemy27 = PositionBody(9876, 3200, 1, CardPosition.FaceUpAttack, 0);
    Check(Decide(8000, false, true, enemy27) == null, "decline speculative material exposing lethal");
    h.CurrentPhase = (int)DuelPhase.Main2;
    Check(Decide(8000, true, false, enemy27) is { Index: 0 }, "protect Emi from lethal in Main 2");
    planner.Reset();
    h.CurrentPhase = (int)DuelPhase.Main1;
    units[1].Position = (byte)CardPosition.FaceUpDefence;
    Check(Decide(8000, true) is { Index: 1 }, "face-up defense to attack on open field");
    planner.Reset();
    units[1].ActionIndex = new[] { -1, -1, 3 };
    Check(Decide(8000, true) == null && OmegaBotWrapper.BotResponseValidator.ValidateIdleCmd((MainAction.Repos, 3), request, 0).Action != MainAction.Repos,
        "reject a stale out-of-range index before sending");
    units[1].ActionIndex[2] = 0;
    Check(OmegaBotWrapper.BotResponseValidator.ValidateIdleCmd((MainAction.Repos, 0), request, 0).Action != MainAction.Repos,
        "ambiguous duplicate indices never select another monster");
    units[1].ActionIndex[2] = 1;
    Check(OmegaBotWrapper.BotResponseValidator.ValidateIdleCmd((MainAction.Repos, 1), request, 0).Action == MainAction.Repos,
        "permit unique offered reposition index");
    request.ReposableCards = Array.Empty<DynamicCard>();
    Check(Decide(2700, true) == null, "no flip without engine permission");
    var tuner27 = PositionBody(BC.GhostOgre, 0, 3, CardPosition.FaceUpAttack, 0);
    tuner27.Level = 3; tuner27.Type = (int)CardType.Tuner;
    surge27.Level = 4; surge27.Position = (byte)CardPosition.FaceUpAttack;
    var synchro = new DynamicCard { Type = (int)CardType.Synchro, Position = (byte)CardPosition.FaceDownDefence, Level = 7 };
    Check(PositionPlanner.Pair(surge27, new[] { surge27, tuner27 }, new[] { synchro }), "recovered body enables a level seven Synchro");
    synchro.Level = 8;
    Check(!PositionPlanner.Pair(surge27, new[] { surge27, tuner27 }, new[] { synchro }), "mismatched material levels do not justify a flip");
}
Console.WriteLine(failures == 0 ? "\nAll scenario checks passed." : $"\n{failures} scenario check(s) FAILED.");
return failures == 0 ? 0 : 1;
