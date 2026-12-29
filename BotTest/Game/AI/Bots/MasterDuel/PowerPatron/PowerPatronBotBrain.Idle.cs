using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    public sealed partial class PowerPatronBotBrain
    {
        private sealed record IdleCandidate(double Score, string Label, string Reason, Func<IdleCmdResponse> Execute);

        /// <summary>Main Phase actions that add a card from the Deck to the hand (a lock is detected if they add nothing).</summary>
        private static readonly HashSet<string> SearchingActions = new()
        {
            "Terminus", "Artmage Vandalism", "Ars Magna Corruption (hand)", "Ars Magna Finite (hand)", "Citrinitas search",
            "Acropolis search", "Graflareio", "Theorealized Medius (hand)"
        };

        private bool _secondTurnAssessed;
        private IdleCmdData _idleState;
        private bool _measuredInvestment;

        private readonly Planning.PositionPlanner _positions = new();
        private IdleCmdResponse? PositionAction(IdleCmdData state, View view, BotStateHeader header, bool finishing) =>
            _positions.Choose(header, state, view.MyMonsters, view.OppMonsters, view.MyLp, view.OppLp,
                (a, target) => TradeScore(a, target, view), (card, board) =>
                Planning.PositionPlanner.Pair(card, board, view.MyExtra),
                reason => Log(header, "POSITION", reason), finishing);

        public override async Task<IdleCmdResponse> OnIdleCmdAsync(DecisionContext<IdleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            if (_botPlayer != header.CurrentPlayer)
            {
                _botPlayer = header.CurrentPlayer;
                _lastOppPublic = new HashSet<int>();
            }

            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            if (_tracker.ObserveProgress(header.CurrentTurn, view.OppLp, view.MyMonsters))
                Log(header, "RECOVERY", $"Stalled turns {_tracker.StalledTurns}, board lost {_tracker.Rebuilding}. Reassessing development.");
            int lethalDamage = Planning.BattleDamage.MainPhaseLethal(header, state, view.MyMonsters,
                view.OppMonsters, view.OppLp, (a, t) => TradeScore(a, t, view));
            if (lethalDamage > 0)
            {
                Log(header, "LETHAL", $"Main Phase: {lethalDamage} visible damage vs {view.OppLp} LP, go to battle.");
                return MainAction.ToBattlePhase;
            }
            _idleState = state;
            _chainPendings.Clear();
            if (!_idleSeen)
            {
                _idleSeen = true;
                _wentFirst = header.CurrentTurn <= 1;
            }

            if (_idleActions < MaxIdleActionsPerTurn && PositionAction(state, view, header, false) is { } setup)
                return setup;
            if (++_idleActions > MaxIdleActionsPerTurn)
            {
                Log(header, "SAFETY", "Idle action cap reached, leaving the Main Phase.");
                return LeaveMainPhase(state, view, header);
            }

            if (_idleActions == 1)
            {
                _secondTurnAssessed = false;
                Log(header, "TURN", $"Own turn {(_wentFirst == true ? "(went first)" : "(went second)")} | LP {view.MyLp} vs {view.OppLp} | hand: {string.Join("; ", view.Hand.Select(Name))} | " +
                    $"opp field: {view.OppField.Count()} card(s) (threat {OppFieldThreat(view):0.0}), opp hand {view.OppHandCount} | matchup {_matchup} | likely interruptions: {_opponentModel.Explain()}");
            }

            if (!_secondTurnAssessed && view.OppField.Any())
            {
                _secondTurnAssessed = true;
                AssessOpponentBoard(view, header);
            }

            var plan = CurrentPlan(view, header);
            double nibiru = NibiruCovered(view) ? 0 : _opponentModel.Chance(Opponent.InterruptionKind.SummonCount);
            var candidates = BuildIdleCandidates(state, view, header, plan)
                .Select(c => c with { Score = c.Score + (_tracker.Recovery > 0 && (c.Label.StartsWith("Normal Summon ") ||
                    c.Label.StartsWith("Special Summon ") || c.Label == "Pendulum Summon") && c.Score > 0
                    ? 6 * _tracker.Recovery : 0) + (c.Label == $"Special Summon {Name(NonFinito)}" && _summons.Count < 4 && RemainingInDeck(view, Impasto) > 0
                    ? 30 * nibiru : _summons.Count >= 4 && (c.Label.StartsWith("Special Summon ") || c.Label == "Pendulum Summon")
                    ? -55 * nibiru : 0) }).Where(c => c.Score > 0).OrderByDescending(c => c.Score).ToList();
            if (candidates.Count > 0)
            {
                var chosen = candidates[0];
                if (header.CurrentTurn > 1 && chosen.Label.StartsWith("Normal Summon "))
                {
                    var normal = (state.SummonableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => chosen.Label == $"Normal Summon {Name(c)}");
                    var safe = Planning.DefensiveSimulator.SaferSet(state.MonsterSetableCards, normal, view.OppMonsters, view.MyMonsters, view.MyLp);
                    if (safe.ID > 0)
                    {
                        _normalSummonUsed = true;
                        Log(header, "DEFENSE", $"Set {Name(safe.ID)} instead of exposing lethal damage in attack position.");
                        return safe.SetMonster();
                    }
                }

                string alternatives = string.Join("; ", candidates.Skip(1).Take(2).Select(c => $"{c.Label} ({c.Score:0})"));
                Log(header, "PLAY", $"{chosen.Label} (score {chosen.Score:0}): {chosen.Reason}" + (alternatives.Length > 0 ? $" | next: {alternatives}" : ""));
                _opponentModel.NotePlay(header.CurrentTurn, SearchingActions.Contains(chosen.Label)
                    ? Planning.StepTags.Engine | Planning.StepTags.DeckSearch : Planning.StepTags.None);
                if (SearchingActions.Contains(chosen.Label))
                    _tracker.ExpectSearch(chosen.Label, view.Hand.Select(card => card.ID).ToList());
                return chosen.Execute();
            }

            if (!_normalSummonUsed && header.CurrentTurn > 1)
            {
                var blocker = Planning.BattleDamage.EmergencySet(state.MonsterSetableCards, view.Hand, view.OppMonsters, view.MyMonsters, view.MyLp);
                if (blocker.ID > 0)
                {
                    _normalSummonUsed = true;
                    Log(header, "SET", $"Defend with {Name(blocker.ID)}.");
                    return blocker.SetMonster();
                }
            }
            return LeaveMainPhase(state, view, header);
        }

        /// <summary>
        /// Going second (or into an established board): name the piece that stops our line, decide how to force or
        /// remove it, and only then how much to invest.
        /// </summary>
        private void AssessOpponentBoard(View view, BotStateHeader header)
        {
            var blockers = view.OppField.Select(card => (Card: card, Threat: ThreatOf(card, view))).Where(x => x.Threat >= 4).OrderByDescending(x => x.Threat).ToList();
            int sets = view.OppSpells.Count(card => card.IsFacedown());
            var faceUpEffects = view.OppMonsters.Count(card => card.IsFaceup() && card.HasType(CardType.Effect) && !card.IsDisabled());
            string main = blockers.Count > 0 ? Name(blockers[0].Card) : "nothing visible";
            var answers = new List<string>();
            if (sets > 0) answers.Add($"Graflare / Corruption / Mediclius for {sets} set card(s), or bait them with Pendulum Treasure first");
            if (faceUpEffects > 0) answers.Add("Finmel / Mediclius negate the face-up monsters, Junora negates everything on Synchro Summon, S:P Little Knight banishes one");
            answers.Add("Nerva turns our next Artmage monster effect into a board wipe");
            // Measured when they likely still hold an interruption for our turn (shared opponent model), not just a big hand.
            _measuredInvestment = blockers.Count >= 3 && (_opponentModel.ChanceAny() >= 0.5 || view.OppHandCount >= 4);
            Log(header, "ASSESS", $"Opponent board: {blockers.Count} relevant card(s), main blocker {main}; {sets} set S/T, {faceUpEffects} live effect monster(s). " +
                $"Answers: {string.Join("; ", answers)}. Investment: {(_measuredInvestment ? "measured (they keep a full hand: break the board, keep hand traps)" : "full")}.");
        }

        private IEnumerable<IdleCandidate> BuildIdleCandidates(IdleCmdData state, View view, BotStateHeader header, RoutePlan plan)
        {
            bool goingSecondTurn = _wentFirst == false && header.CurrentTurn <= 2;
            bool oppHasBoard = view.OppField.Any();
            bool monsterEffectsLocked = _beyondLock && !_pendulumSummoned;
            bool exoRisk = ExosisterGraveTrigger(view);
            double punish = _summonPunished && _summons.Count - (_normalSummonUsed ? 1 : 0) >= 3 ? 20 : 0;

            // ---------------- 1. Removal first when the opponent has a board ----------------
            if (oppHasBoard)
            {
                foreach (var removal in RemovalCandidates(state, view, header, goingSecondTurn))
                    yield return removal;
            }

            // ---------------- 2. Access to the connection point (Medius the Pure) ----------------
            if (plan.TreasureTarget != 0 && TryOffer(state, PendulumTreasure, CardLocation.Hand, -1, out var treasure))
                yield return new IdleCandidate(93, "Pendulum Treasure", $"route {plan.Route}: {Name(plan.TreasureTarget)} face-up in the Extra Deck",
                    () => { MarkUsed(PendulumTreasure, 0); return ActivateNoMark(treasure, PendulumTreasure, Pending.Treasure); });

            if (TryOffer(state, Terminus, CardLocation.Hand, 0, out var terminus))
            {
                bool wantMedius = plan.TerminusAdd == MediusThePure && !view.InHand(MediusThePure) && !Used(MediusThePure, 0) && !_normalSummonUsed;
                double score = wantMedius ? 92 : _beyondLock || view.MyExtra.Any(c => c.IsFaceup() && c.IsCode(PatronPendulums)) ? 73 : 34;
                if (_searchLocked) score = 12;
                yield return new IdleCandidate(score, "Terminus", wantMedius ? "send a Power Patron to the GY, add Medius (connection point)"
                    : $"send Nervedo to the GY (Vidolium revives it), add {Name(plan.TerminusAdd)}",
                    () => Activate(terminus, Terminus, 0, Pending.Terminus));
            }

            if (TryOffer(state, Vandalism, CardLocation.Hand, -1, out var vandalism) && !view.OnMyField(Vandalism))
            {
                double score = plan.Route == Route.VandalismToMedius ? 91 : view.Hand.Any(c => c.IsCode(Graflare, Finmel)) ? 58 : 30;
                yield return new IdleCandidate(score, "Artmage Vandalism", "adds Medius on activation and stays face-up as an Artmage card",
                    () => ActivateNoMark(vandalism, Vandalism, Pending.Vandalism));
            }

            if (!monsterEffectsLocked)
            {
                bool arsRoute = plan.Route is Route.ArsMagnaToMedius or Route.ArsMagnaOnly;
                if (TryOffer(state, ArsCorruption, CardLocation.Hand, 0, out var corruption))
                    yield return new IdleCandidate(arsRoute ? 90 : 52, "Ars Magna Corruption (hand)", "banish: search an Ars Magna S/T (Citrinitas -> Medius); returns on our Xyz/Link Summon" +
                        (view.MonsterOnField(TheorealizedMedius) ? ", and the face-up banish triggers Theorealized Medius" : ""),
                        () => Activate(corruption, ArsCorruption, 0, Pending.ArsSearch));
                if (TryOffer(state, ArsFinite, CardLocation.Hand, 0, out var finite))
                    yield return new IdleCandidate(arsRoute ? 89 : 51, "Ars Magna Finite (hand)", "banish: search Corruption / Division; returns on our Fusion/Link Summon",
                        () => Activate(finite, ArsFinite, 0, Pending.ArsSearch));
                if (TryOffer(state, ArsDivision, CardLocation.Hand, 0, out var division))
                {
                    bool target = view.MyBanished.Concat(view.MyGrave).Any(c => c.IsCode(ArsFinite, ArsCorruption));
                    if (target && view.FreeMonsterZones > 0)
                        yield return new IdleCandidate(47, "Ars Magna Division (hand)", "banish: Special Summon a banished Ars Magna (Lv8 body, another Type)",
                            () => Activate(division, ArsDivision, 0, Pending.ArsSummon));
                }
            }

            if (TryOffer(state, Citrinitas, CardLocation.Hand, -1, out var citrinitas) && !view.OnMyField(Citrinitas))
                yield return new IdleCandidate(plan.Route == Route.ArsMagnaToMedius ? 88 : 56, "Ars Magna Citrinitas", "Artmage + DoomZ + Elfnote card on the field (enables Graflare / Finmel / Past Lull); its search comes next",
                    () => ActivateNoMark(citrinitas, Citrinitas, Pending.None));
            if (TryOffer(state, Citrinitas, CardLocation.SpellZone, 1, out var citSearch) && !_searchLocked)
                yield return new IdleCandidate(87, "Citrinitas search", Used(MediusThePure, 0) || view.InHand(MediusThePure) ? "search an Ars Magna monster" : "search Medius (connection point)",
                    () => Activate(citSearch, Citrinitas, 1, Pending.CitrinitasSearch));

            if (TryOffer(state, PastLull, CardLocation.Hand, 0, out var lull))
            {
                bool trigger = !Used(MediusThePure, 0) && !_mediusConnectionBroken && !view.MonsterOnField(MediusThePure);
                yield return new IdleCandidate(trigger ? 89 : 38, "Theorealize Past Lull", trigger ? "Special Summon Medius from the Deck; the opponent cannot respond to the summon"
                    : "Medius body from the Deck (its effect is spent): material / another DARK Fairy", () => Activate(lull, PastLull, 0, Pending.PastLull));
            }

            // ---------------- 3. Normal Summon ----------------
            if (!_normalSummonUsed || view.OnMyField(Acropolis))
            {
                foreach (var card in state.SummonableCards ?? Array.Empty<DynamicCard>())
                {
                    double score = 0;
                    string reason = "";
                    if (card.IsCode(MediusThePure))
                    {
                        score = !Used(MediusThePure, 0) && !_mediusConnectionBroken ? 86 : 28;
                        reason = score > 50 ? "Medius: Special Summon Nervedo from the Deck (connection point of every engine)" : "Medius body, its effect is spent this turn";
                    }
                    else if (card.IsCode(ArtmagePowerPatron))
                    {
                        score = plan.Route == Route.ArtmagePatronHand ? 85 : view.MonsterOnField(MediusThePure) ? 60 : 24;
                        reason = "Artmage Power Patron: its quick Fusion (Non-Finito / Diactorus) and its GY search";
                    }
                    else if (card.IsCode(TheorealizedMedius) && !view.ControlPatronCard)
                    {
                        score = 20;
                        reason = "a DARK Fairy body";
                    }
                    else if (view.MyMonsters.Count == 0 && !card.IsCode(HandTraps) && !_normalSummonUsed)
                    {
                        score = 10;
                        reason = "no line left and an empty field: keep a body";
                    }

                    if (score > 0)
                        yield return new IdleCandidate(score, $"Normal Summon {Name(card)}", reason, () => NormalSummon(card));
                }
            }

            // ---------------- 4. Power Patron chain ----------------
            foreach (var summon in ExtraDeckCandidates(state, view, header, goingSecondTurn))
                yield return summon with { Score = summon.Score - punish };

            if (!monsterEffectsLocked)
            {
                foreach (var effect in MonsterEffectCandidates(state, view, header, plan, exoRisk))
                    yield return effect with { Score = effect.Score - (effect.Label.Contains("Special Summon") ? punish : 0) };
            }

            foreach (var scale in ScaleCandidates(state, view, header))
                yield return scale;

            if (plan.TreasureTarget == 0 && TryOffer(state, PendulumTreasure, CardLocation.Hand, -1, out var lateTreasure))
            {
                // Late Treasure: Vidolium face-up searches a Power Patron card, Nervedo face-up summons from the Deck.
                bool vidoliumValue = RemainingInDeck(view, Vidolium) > 0 && !Used(Vidolium, 3);
                bool nervedoValue = RemainingInDeck(view, Nervedo) > 0 && !Used(Nervedo, 2) && view.FreeMonsterZones > 0;
                bool baitFirst = goingSecondTurn && view.OppSpells.Any(c => c.IsFacedown()) && _idleActions <= 2;
                if ((vidoliumValue || nervedoValue) && (Used(MediusThePure, 0) || _mediusConnectionBroken || baitFirst))
                    yield return new IdleCandidate(baitFirst ? 80 : 50, "Pendulum Treasure", (baitFirst ? "bait their set card with a cheap activation before committing the starter; " : "") +
                        (nervedoValue ? "Nervedo face-up: Special Summon from the Deck" : "Vidolium face-up: search a Power Patron card"),
                        () => { MarkUsed(PendulumTreasure, 0); return ActivateNoMark(lateTreasure, PendulumTreasure, Pending.Treasure); });
            }

            if (TryOffer(state, Acropolis, CardLocation.Hand, -1, out var acropolis) && !view.HasFieldSpell)
                yield return new IdleCandidate(view.MonsterOnField(Nerva) || view.ExtraAvailable(Nerva) ? 45 : 30, "Artmage Acropolis", "a card in the Field Zone keeps Nerva safe from destruction; extra Normal Summon of Medius",
                    () => ActivateNoMark(acropolis, Acropolis, Pending.None));
            if (TryOffer(state, Acropolis, CardLocation.SpellZone, -1, out var acroSearch) && !_searchLocked && Used(MediusThePure, 0))
            {
                int target = AcropolisTarget(view);
                bool lockOk = view.MonsterOnField(Nervedo) || !view.MyMonsters.Any() || plan.Route is Route.ArtmagePatronHand or Route.Preserve;
                if (target != 0 && lockOk && view.Hand.Any(c => c.HasType(CardType.Spell) || c.HasType(CardType.Trap)))
                    yield return new IdleCandidate(26, "Acropolis search", $"discard a spent S/T, declare {Name(target)} (Summon lock: Artmage / Medius / Extra Deck only)",
                        () => { _announceWanted = target; return ActivateNoMark(acroSearch, Acropolis, Pending.Acropolis); });
            }

            // ---------------- 5. Sets ----------------
            foreach (var set in SetCandidates(state, view, header))
                yield return set;
        }

        private IEnumerable<IdleCandidate> RemovalCandidates(IdleCmdData state, View view, BotStateHeader header, bool goingSecond)
        {
            double bonus = goingSecond ? 6 : 0;
            int setCards = view.OppSpells.Count(c => c.IsFacedown());
            double bestSpell = view.OppSpells.Select(c => RemovalScore(c, view)).DefaultIfEmpty(0).Max();
            double monsterThreat = view.OppMonsters.Where(c => c.IsFaceup() && c.HasType(CardType.Effect) && !c.IsDisabled()).Sum(c => ThreatOf(c, view));

            if (TryOffer(state, Graflare, CardLocation.MonsterZone, 1, out var graflare) && bestSpell >= 3)
                yield return new IdleCandidate(92 + bonus, "Graflare destroy", $"destroy their best Spell/Trap first (value {bestSpell:0.0}, {setCards} set)",
                    () => Activate(graflare, Graflare, 1, Pending.Removal));
            if (TryOffer(state, ArsCorruption, CardLocation.MonsterZone, -1, out var corruption) && bestSpell >= 3 && view.ControlPatronLink)
                yield return new IdleCandidate(90 + bonus, "Corruption banish S/T", "banish their Spells/Traps (one per Power Patron Link)",
                    () => ActivateNoMark(corruption, ArsCorruption, Pending.Removal));
            if (TryOffer(state, Finmel, CardLocation.MonsterZone, 1, out var finmel) && monsterThreat >= 5)
                yield return new IdleCandidate(91 + bonus, "Finmel negate", $"negate every face-up opponent monster (threat {monsterThreat:0.0}) and halve their ATK",
                    () => Activate(finmel, Finmel, 1, Pending.Removal));
            if (TryOffer(state, Mediclius, CardLocation.MonsterZone, 0, out var mediclius) && monsterThreat >= 4)
                yield return new IdleCandidate(90 + bonus, "Mediclius negate", $"negate their face-up monsters (threat {monsterThreat:0.0}), halve ATK",
                    () => Activate(mediclius, Mediclius, 0, Pending.Removal));
            if (TryOffer(state, SpLittleKnight, CardLocation.MonsterZone, 0, out var knight))
            {
                double best = view.OppField.Select(c => RemovalScore(c, view)).DefaultIfEmpty(0).Max();
                if (best >= 4)
                    yield return new IdleCandidate(86 + bonus, "S:P Little Knight banish", $"banish their best card (value {best:0.0})", () => Activate(knight, SpLittleKnight, 0, Pending.Removal));
            }
            if (TryOffer(state, ArsFinite, CardLocation.MonsterZone, -1, out var finite) && view.ControlPatronLink)
            {
                double best = view.OppMonsters.Select(c => RemovalScore(c, view)).DefaultIfEmpty(0).Max();
                if (best >= 4)
                    yield return new IdleCandidate(85 + bonus, "Finite banish", "banish their best monster", () => ActivateNoMark(finite, ArsFinite, Pending.Removal));
            }
            if (TryOffer(state, DoomZBreakDiactorus, CardLocation.MonsterZone, -1, out var doomz))
                yield return new IdleCandidate(70 + bonus, "DoomZ Break destroy", "destroy a DoomZ card of ours, then their best monster", () => ActivateNoMark(doomz, DoomZBreakDiactorus, Pending.Removal));
            if (TryOffer(state, Graflareio, CardLocation.MonsterZone, 1, out var graflareio))
                yield return new IdleCandidate(72 + bonus, "Graflareio", "detach: search a DoomZ S/T, then destroy their best card", () => Activate(graflareio, Graflareio, 1, Pending.Removal));
            if (TryOffer(state, Jupredo, CardLocation.SpellZone, 0, out var jupredoP))
            {
                double best = view.OppField.Select(c => RemovalScore(c, view)).DefaultIfEmpty(0).Max();
                if (best >= 5)
                    yield return new IdleCandidate(74 + bonus, "Jupredo (scale)", "destroy itself + a spent Power Patron, then destroy their best card (Jupredo returns to the Extra Deck face-up)",
                        () => Activate(jupredoP, Jupredo, 0, Pending.Removal));
            }
        }

        private IEnumerable<IdleCandidate> ExtraDeckCandidates(IdleCmdData state, View view, BotStateHeader header, bool goingSecond)
        {
            foreach (var card in state.SpecialSummonableCards ?? Array.Empty<DynamicCard>())
            {
                var location = (CardLocation)card.CurrentCoordinates.Location;
                if ((location & CardLocation.SpellZone) != 0)
                {
                    // Pendulum Summon (offered on the scale card).
                    // Master Rule 5: face-up Extra Deck monsters only reach the Extra Monster Zone or zones a Link points to.
                    int extraZones = (view.MyMonsters.Any(c => c.CurrentCoordinates.Sequence >= 5) ? 0 : 1) + (view.MyMonsters.Any(c => c.IsFaceup() && c.HasType(CardType.Link)) ? 2 : 0);
                    int fromExtra = Math.Min(extraZones, view.MyExtra.Count(c => c.IsFaceup() && c.IsCode(Nervedo, Jupredo, Junoldo)));
                    int targets = fromExtra + PendulumHandTargets(view);
                    if (targets > 0 && view.FreeMonsterZones > 0)
                        yield return new IdleCandidate(_beyondLock ? 84 : 76, "Pendulum Summon", $"{targets} target(s) from the face-up Extra Deck / hand" + (_beyondLock ? ", lifts Beyond the Pendulum's monster-effect lock" : ""),
                            () => { _pending = Pending.PendulumSummon; _pendulumSummoned = true; _beyondLock = false; return card.SpecialSummon(); });
                    continue;
                }

                int id = card.ID;
                double score = 0;
                string reason = "";
                switch (id)
                {
                    case NonFinito:
                        score = RemainingInDeck(view, Impasto) > 0 ? 85 : 60;
                        reason = "discard a S/T + tribute a Lv7+ Artmage: Non-Finito Sets Impasto (hand-trap insurance), the tributed Pendulum goes face-up to the Extra Deck";
                        break;
                    case BeyondThePendulum:
                        score = CanSearchBeyond(view) && !Used(BeyondThePendulum, 0) ? 78 : 0;
                        reason = "Link with the spent Medius + a Pendulum: search the missing scale, Pendulum Summon after";
                        break;
                    case GustavMax:
                        score = 66;
                        reason = "two spent Lv10 Pendulums -> Gustav Max, then Gustav Rocket (monster negate)";
                        break;
                    case GustavRocket:
                        bool fodder = view.Hand.Any(c => KeepValue(c, view, header) <= 3.5);
                        score = fodder ? 69 : 40;
                        reason = "upgrade Gustav Max (discard a spent card): quick monster negate + destroy";
                        break;
                    case Mediclius:
                        int spent = view.MyMonsters.Count(c => c.IsFaceup() && KeepValue(c, view, header) <= 4);
                        score = spent >= 2 ? 64 : 0;
                        reason = "Link-3 payoff from spent materials: negate on our turn, unaffected, banish all on theirs";
                        break;
                    case PurificationPowerPatron:
                        bool ppInGrave = view.MyGrave.Any(c => c.IsCode(PatronCards));
                        bool theoInDeck = RemainingInDeck(view, Theorealize) + RemainingInDeck(view, PastLull) > 0;
                        score = ppInGrave && theoInDeck && !_searchLocked ? 58 : 20;
                        reason = "Link-2 from spent bodies: search a Theorealize card, quick Link later";
                        break;
                    case Nerva:
                        score = view.MonsterOnField(Nerva) ? 0 : 63;
                        reason = "Tribute 3 monsters with different Types: Nerva (turns an Artmage effect into a wipe)";
                        break;
                    case SpLittleKnight:
                        double best = view.OppField.Select(c => RemovalScore(c, view)).DefaultIfEmpty(0).Max();
                        score = best >= 5 ? 55 + (goingSecond ? 6 : 0) : 0;
                        reason = $"banish their best card on summon (value {best:0.0})";
                        break;
                    case Junora:
                        double faceUp = view.OppField.Where(c => c.IsFaceup()).Sum(c => ThreatOf(c, view));
                        score = faceUp >= 6 ? 57 : 0;
                        reason = $"Synchro Summon negates every face-up opponent card (threat {faceUp:0.0})";
                        break;
                    case TitanicGalaxy:
                        score = 45;
                        reason = "two Lv8 Ars Magna: Spell negate on their turn";
                        break;
                    case DoomZBreakDiactorus:
                        score = goingSecond && view.OppMonsters.Any() ? 48 : 0;
                        reason = "two Lv4 Medius: destroy a monster";
                        break;
                    case Graflareio:
                        score = 40;
                        reason = "DoomZ Xyz upgrade: search + destroy";
                        break;
                    case ArtmageDiactorus:
                    case Dragostapelia:
                        score = 50;
                        reason = "Fusion body with an interruption";
                        break;
                }

                // Never feed finished interruption pieces (Nerva, Non-Finito, Rocket, Diactorus, Mediclius) to a summon:
                // the summon needs enough spent bodies of its own.
                if (score > 0 && id is not (NonFinito or GustavRocket) && !EnoughSpentMaterials(id, view, header))
                {
                    Log(header, "HOLD", $"{Name(id)} skipped: it would use a finished piece as material.");
                    score = 0;
                }

                if (score > 0)
                    yield return new IdleCandidate(score, $"Special Summon {Name(id)}", reason, () => { _summonTarget = id; _pending = Pending.Material; return card.SpecialSummon(); });
            }
        }

        private bool EnoughSpentMaterials(int id, View view, BotStateHeader header)
        {
            var spent = view.MyMonsters.Where(c => c.IsFaceup() && KeepValue(c, view, header) <= 5.5).ToList();
            return id switch
            {
                Nerva => spent.Select(c => c.Race).Distinct().Count() >= 3,
                Mediclius => spent.Count >= 2 && spent.Any(c => c.IsExtraCard()),
                PurificationPowerPatron => spent.Count(c => !c.HasType(CardType.Link)) >= 2,
                GustavMax => spent.Count(c => c.Level == 10 && !c.IsExtraCard()) >= 2,
                TitanicGalaxy => spent.Count(c => c.Level == 8 && !c.IsExtraCard()) >= 2,
                DoomZBreakDiactorus => spent.Count(c => c.Level == 4 && !c.IsExtraCard()) >= 2,
                BeyondThePendulum or SpLittleKnight => spent.Count >= 2,
                Junora => spent.Count >= 3,
                _ => true
            };
        }

        private IEnumerable<IdleCandidate> MonsterEffectCandidates(IdleCmdData state, View view, BotStateHeader header, RoutePlan plan, bool exoRisk)
        {
            // Artmage Power Patron quick Fusion on our Main Phase.
            if (TryOffer(state, ArtmagePowerPatron, CardLocation.MonsterZone, 0, out var patron))
            {
                int target = view.MonsterOnField(MediusThePure) && view.ExtraAvailable(ArtmageDiactorus) ? ArtmageDiactorus
                    : view.ExtraAvailable(NonFinito) && (view.Hand.Concat(view.MyMonsters).Any(c => !c.IsCode(ArtmagePowerPatron) && !c.IsCode(NonFinito) && c.IsCode(ArtmageMonsters))) ? NonFinito
                    : view.ExtraAvailable(Nerva) ? Nerva : 0;
                if (target != 0)
                    yield return new IdleCandidate(79, "Artmage Power Patron Fusion", $"Fusion Summon {Name(target)}; Patron in the GY searches an Artmage S/T",
                        () => { _summonTarget = target; return Activate(patron, ArtmagePowerPatron, 0, Pending.PatronFusion); });
            }

            if (TryOffer(state, Nervedo, CardLocation.MonsterZone, 1, out var nervedo) && !view.MonsterOnField(Nerva) && view.ExtraAvailable(Nerva))
            {
                bool nonFinitoPossible = (state.SpecialSummonableCards ?? Array.Empty<DynamicCard>()).Any(c => c.IsCode(NonFinito));
                yield return new IdleCandidate(nonFinitoPossible ? 40 : 72, "Nervedo -> Nerva", "banish the top 3 face-down, destroy Nervedo: Nerva from the Extra Deck, Nervedo face-up in the Extra Deck",
                    () => Activate(nervedo, Nervedo, 1, Pending.None));
            }

            if (TryOffer(state, Vidolium, CardLocation.SpellZone, 0, out var vidolium))
            {
                bool revive = view.MyGrave.Concat(view.Hand).Any(c => c.IsCode(Nervedo, Jupredo, Junoldo, TheorealizedMedius, ArtmagePowerPatron)) && view.FreeMonsterZones > 0;
                bool searchLeft = !Used(Vidolium, 3) && (RemainingInDeck(view, TheorealizedMedius) + RemainingInDeck(view, Terminus) + RemainingInDeck(view, Nervedo) > 0);
                if (revive && (_pendulumSummoned || !view.Hand.Any(c => c.IsCode(Nervedo, Jupredo, Junoldo))))
                    yield return new IdleCandidate(68, "Vidolium (scale)", "destroy itself: Special Summon a Power Patron from the GY" + (searchLeft ? "; face-up in the Extra Deck it searches a Power Patron card" : ""),
                        () => Activate(vidolium, Vidolium, 0, Pending.VidoliumEffect));
            }

            if (TryOffer(state, TheorealizedMedius, CardLocation.Hand, 0, out var theo) && view.FreeMonsterZones > 0)
                yield return new IdleCandidate(67, "Theorealized Medius (hand)", "a Power Patron card is on the field: Special Summon it, search a Theorealize S/T",
                    () => Activate(theo, TheorealizedMedius, 0, Pending.TheoMediusSearch));

            if (TryOffer(state, Graflare, CardLocation.Hand, 0, out var graflare) && view.FreeMonsterZones > 0)
                yield return new IdleCandidate(62, "Graflare (hand)", $"we control an Artmage card: Special Summon (Dragon, {view.DistinctTypes + 1} Types), Set an Artmage Spell",
                    () => Activate(graflare, Graflare, 0, Pending.GraflareSet));
            if (TryOffer(state, Finmel, CardLocation.Hand, 0, out var finmel) && view.FreeMonsterZones > 0)
                yield return new IdleCandidate(61, "Finmel (hand)", $"we control an Artmage card: Special Summon (Warrior, Lv7 Artmage for Non-Finito), draw 1",
                    () => Activate(finmel, Finmel, 0, Pending.None));

            if (TryOffer(state, MediusThePure, CardLocation.Grave, 1, out var mediusGy) && view.FreeMonsterZones > 0)
            {
                var fodder = view.Hand.Concat(view.MyMonsters.Where(c => c.IsFaceup() && !c.IsCode(MediusThePure)))
                    .Where(c => c.HasType(CardType.Monster)).OrderBy(c => KeepValue(c, view, header)).FirstOrDefault();
                if (fodder.ID > 0 && KeepValue(fodder, view, header) <= 3.5 && !exoRisk)
                    yield return new IdleCandidate(55, "Medius (GY)", $"shuffle {Name(fodder)} into the Deck, Special Summon Medius (DARK Fairy / Link material)",
                        () => Activate(mediusGy, MediusThePure, 1, Pending.MediusGrave));
            }

            if (TryOffer(state, ArsDivision, CardLocation.MonsterZone, 2, out var divDraw) && view.MyGrave.Any(c => c.IsCode(ArsMagnaMonsters) || c.IsCode(Citrinitas, Philosophorum)) && !exoRisk)
                yield return new IdleCandidate(42, "Division draw", "banish an Ars Magna from the GY: draw 1", () => Activate(divDraw, ArsDivision, 2, Pending.None));

            if (TryOffer(state, Junoldo, CardLocation.SpellZone, -1, out var junoldoP) && view.FreeMonsterZones >= 0)
            {
                // Junoldo's scale effect is a trigger (handled in the chain); nothing to do from Idle.
            }

            if (TryOffer(state, NonFinito, CardLocation.MonsterZone, 1, out _))
            {
                // Non-Finito's Fusion is once per opponent's turn: never offered on our turn.
            }
        }

        private static bool LowScale(int id) => id is Nervedo or Jupredo or Junoldo;

        internal static bool CanCompleteScales(IEnumerable<int> available, Func<int, int> remaining, bool summoned)
        {
            if (summoned) return false;
            bool low = available.Any(LowScale), high = available.Contains(Vidolium);
            // Beyond adds just one card. Terminus is not a guaranteed second scale.
            return (low && !high && remaining(Vidolium) > 0) ||
                (high && !low && PatronPendulums.Any(id => LowScale(id) && remaining(id) > 0));
        }

        private bool CanSearchBeyond(View view) =>
            !_searchLocked && view.MyLp > 2500 && CanCompleteScales(
                view.Hand.Concat(view.MySpells.Where(c => c.IsFaceup() && c.HasType(CardType.Pendulum))).Select(OwnId),
                id => RemainingInDeck(view, id), _pendulumSummoned);

        private static int PendulumHandTargets(View view)
        {
            int reserved = view.MySpells.Any(c => c.IsFaceup() && LowScale(OwnId(c))) ? 0 : 1;
            return view.Hand.Count(c => c.IsCode(MediusThePure, TheorealizedMedius, Finmel, Graflare)) +
                Math.Max(0, view.Hand.Count(c => LowScale(OwnId(c))) - reserved);
        }

        private IEnumerable<IdleCandidate> ScaleCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            var scales = view.MySpells.Where(c => c.IsFaceup() && c.HasType(CardType.Pendulum)).ToList();
            bool haveLow = scales.Any(c => c.IsCode(Nervedo, Jupredo, Junoldo));
            bool haveHigh = scales.Any(c => c.IsCode(Vidolium));
            int pendulumTargets = view.MyExtra.Count(c => c.IsFaceup() && c.IsCode(Nervedo, Jupredo, Junoldo)) + PendulumHandTargets(view);
            bool needed = _beyondLock || pendulumTargets >= 1;

            foreach (var card in state.ActivableCards ?? Array.Empty<DynamicCard>())
            {
                if ((card.CurrentCoordinates.Location & (byte)CardLocation.Hand) == 0 || !card.HasType(CardType.Pendulum))
                    continue;
                int id = card.ID;
                bool low = id is Nervedo or Jupredo or Junoldo;
                bool high = id == Vidolium;
                bool otherHalfInHand = low ? view.Hand.Any(c => c.IsCode(Vidolium)) : view.Hand.Any(c => c.IsCode(Nervedo, Jupredo, Junoldo));
                bool completes = (low && (haveHigh || otherHalfInHand)) || (high && (haveLow || otherHalfInHand));
                if ((low && haveLow) || (high && haveHigh) || !completes || !needed)
                    continue;
                // Junoldo is the preferred low scale (draw 2 when a Power Patron is Special Summoned); Nervedo's scale negates a hand trap.
                double score = 74 + (id == Junoldo ? 2 : id == Vidolium ? 1 : id == Nervedo ? 0.5 : 0);
                yield return new IdleCandidate(score, $"Scale {Name(id)}", $"Pendulum scales 1 + 11 for {pendulumTargets} target(s)" + (id == Junoldo ? ", draws 2 on our next Power Patron summon" : ""),
                    () => ActivateCard(card));
            }

            // A Power Patron Pendulum as a scale is also "a Power Patron card on the field" for Theorealized Medius, and
            // Jupredo / Junoldo are DoomZ / Elfnote cards for Past Lull.
            if (view.InHand(TheorealizedMedius) && !view.ControlPatronCard)
            {
                var enabler = (state.ActivableCards ?? Array.Empty<DynamicCard>()).FirstOrDefault(c => (c.CurrentCoordinates.Location & (byte)CardLocation.Hand) != 0 && c.IsCode(Jupredo, Junoldo, Nervedo));
                if (enabler.ID > 0)
                    yield return new IdleCandidate(70, $"Scale {Name(enabler)}", "a Power Patron card on the field lets Theorealized Medius Special Summon itself (and Jupredo / Junoldo enable Past Lull)",
                        () => ActivateCard(enabler));
            }
        }

        private IEnumerable<IdleCandidate> SetCandidates(IdleCmdData state, View view, BotStateHeader header)
        {
            if (view.FreeSpellZones == 0)
                yield break;
            var settable = state.SpellSetableCards ?? Array.Empty<DynamicCard>();
            int[] order = { Impasto, InfiniteImpermanence, Philosophorum };
            foreach (int id in order)
            {
                var card = settable.FirstOrDefault(c => c.IsCode(id));
                if (card.ID == 0)
                    continue;
                // Keep Imperm in hand when the opponent already has face-up monsters on our turn (hand activation).
                if (id == InfiniteImpermanence && view.FreeSpellZones <= 1)
                    continue;
                yield return new IdleCandidate(22 - Array.IndexOf(order, id), $"Set {Name(id)}", "interaction for the opponent's turn", () => card.SetSpellTrap());
                yield break;
            }
        }

        private int AcropolisTarget(View view)
        {
            if (RemainingInDeck(view, Graflare) > 0 && !view.InHand(Graflare) && !view.MonsterOnField(Graflare)) return Graflare;
            if (RemainingInDeck(view, Finmel) > 0 && !view.InHand(Finmel) && !view.MonsterOnField(Finmel)) return Finmel;
            if (RemainingInDeck(view, ArtmagePowerPatron) > 0 && !view.InHand(ArtmagePowerPatron)) return ArtmagePowerPatron;
            return 0;
        }

        private IdleCmdResponse LeaveMainPhase(IdleCmdData state, View view, BotStateHeader header)
        {
            if (_idleActions <= MaxIdleActionsPerTurn && PositionAction(state, view, header, true) is { } move)
                return move;
            if (_idleActions <= MaxIdleActionsPerTurn && !view.MyMonsters.Any() && view.FreeMonsterZones > 0)
            {
                var fallback = Planning.DefensiveSimulator.EmptyField(state, view.OppMonsters, view.MyLp, view.OppLp,
                    header.CurrentTurn > 1 && state.CanBattlePhase && (DuelPhase)header.CurrentPhase == DuelPhase.Main1, out var reason);
                Log(header, "EMPTY", reason);
                if (fallback is { } rescue) return rescue;
            }
            if ((DuelPhase)header.CurrentPhase == DuelPhase.Main1 && state.CanBattlePhase && header.CurrentTurn > 1)
            {
                bool anyAttack = view.MyMonsters.Any(card => card.IsFaceup() && card.IsAttack() && card.Attack > 0);
                if (anyAttack)
                {
                    Log(header, "PHASE", "Main Phase 1 done, entering the Battle Phase.");
                    return MainAction.ToBattlePhase;
                }
            }

            Log(header, "PHASE", $"Ending the turn. Board: {string.Join("; ", view.MyField.Where(card => card.ID > 0).Select(Name))} | hand {view.Hand.Count} ({string.Join(", ", view.Hand.Select(Name))}).");
            return MainAction.ToEndPhase;
        }

        #region Activation helpers

        private IdleCmdResponse NormalSummon(DynamicCard card)
        {
            if (!(card.IsCode(MediusThePure) && _normalSummonUsed))
                _normalSummonUsed = true;
            return card.NormalSummon();
        }

        private IdleCmdResponse Activate(DynamicCard card, int cardId, int effect, Pending pending)
        {
            _pending = pending;
            _pendingCard = cardId;
            MarkUsed(cardId, effect);
            _attempts[Key(cardId, effect)] = _attempts.GetValueOrDefault(Key(cardId, effect)) + 1;
            int index = ValidActionIndex(card, cardId, effect);
            if (index >= 0)
                return (MainAction.Activate, (ushort)index);
            return card.MainActivateFromIndex();
        }

        /// <summary>
        /// Omega keeps stale entries in a card's activation list (seen live: Pendulum Treasure carried Graflare's old
        /// hand-summon index, so "activate Treasure" summoned Graflare). An entry is trusted only when its description
        /// belongs to this card (or is generic) and matches the global description list at that action index.
        /// </summary>
        private int ValidActionIndex(DynamicCard card, int cardId, int effect)
        {
            var descriptions = _idleState.ActivableDescriptions ?? Array.Empty<int>();
            int found = -1;
            foreach (var entry in card.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>())
            {
                int k = entry.ActionIndex, d = entry.ActionDescription;
                // 1160 = "activate as a Pendulum scale": only a Pendulum card can own it (seen live: Citrinitas carried
                // Vidolium's 1160 entry and activating "Citrinitas" placed Vidolium in the Pendulum Zone).
                if (d == 1160 && !card.HasType(CardType.Pendulum))
                    continue;
                bool belongs = effect >= 0 ? d == Key(cardId, effect) : d == 0 || d / 16 == cardId || d < 10000;
                bool consistent = descriptions.Length == 0 || (k >= 0 && k < descriptions.Length && descriptions[k] == d);
                if (belongs && consistent)
                    found = k; // the card's own entry is the last one in every trace seen live
            }
            return found;
        }

        private IdleCmdResponse ActivateCard(DynamicCard card)
        {
            int index = ValidActionIndex(card, card.ID, -1);
            return index >= 0 ? (MainAction.Activate, (ushort)index) : card.MainActivateFromIndex();
        }

        private IdleCmdResponse ActivateNoMark(DynamicCard card, int cardId, Pending pending)
        {
            _attempts[Key(cardId, -1)] = _attempts.GetValueOrDefault(Key(cardId, -1)) + 1;
            _pending = pending;
            _pendingCard = cardId;
            return ActivateCard(card);
        }

        /// <summary>
        /// A legal activation for the card (Omega lists only legal ones). effect >= 0 requires that description;
        /// location filters where the card is. Given up after two attempts in the same turn (negated / cancelled).
        /// </summary>
        private bool TryOffer(IdleCmdData state, int cardId, CardLocation location, int effect, out DynamicCard card)
        {
            card = default;
            if (_attempts.GetValueOrDefault(Key(cardId, effect)) >= 2)
                return false;

            foreach (var candidate in state.ActivableCards ?? Array.Empty<DynamicCard>())
            {
                if (!candidate.IsCode(cardId))
                    continue;
                if (location != CardLocation.None && (candidate.CurrentCoordinates.Location & (int)location) == 0)
                    continue;
                if (ValidActionIndex(candidate, cardId, effect) < 0)
                    continue;
                card = candidate;
                return true;
            }
            return false;
        }

        #endregion
    }
}
