using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;
using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique;

// Only the first action is executed. Rebuild from the duel after each resolution.
internal sealed class BlitzcliqueComboPlanner
{
    private const int Karmael = Planning.ChainResolution.Karmael;
    internal sealed record Target(bool Monster, bool FaceUp, double Value, int Own = 0, int SwapInto = 0, int EnemyId = 0);
    internal List<int> Hand = new(), Field = new(), Grave = new();
    internal List<Target> Targets = new();
    internal Dictionary<int, int> Deck = new();
    internal HashSet<int> Used = new();
    internal bool Locked, Destroyed, Coulomb, Leader, Normal, EmiPending;
    internal int Free = 5, SpellZones = 5, EnemyFree = 5, Summons;
    internal double Nibiru, DrawRisk;
    internal bool HandOnly, KarmaelLive, OgreFuel, FutureRoutes;
    internal int Recovery, OppLp, BackrowAnswers;
    internal bool StrokeReady;

    internal Planning.TurnOutlook NextTurn()
    {
        int thunders = Field.Count(Thunder.Contains);
        int answers = BackrowAnswers + (StrokeReady && thunders > 0 ? 1 : 0) + (Field.Contains(WhiskerBlitzclique) && thunders >= 2 ? 1 : 0)
            + Hand.Distinct().Count(id => id is GhostOgre or AshBlossom || id == CrackleBlitzclique && Free > 0)
            + (Hand.Contains(Escape) && Field.Contains(Kamra) && SpellZones > 0 ? 1 : 0);
        int starters = Hand.Distinct().Count(id => id is HideoutCoulomb or Prison or SurgeBlitzclique or GrainBlitzclique ||
            id == Steppleader && Hand.Any(Thunder.Contains));
        int recoveries = GraveRisk ? 0 : Grave.Distinct().Count(id =>
            id == Alternator && Deck.GetValueOrDefault(HideoutCoulomb) > 0 ||
            id == ReturnStroke && Grave.Any(Thunder.Contains) ||
            id is Breakaway or HideoutCoulomb && (thunders > 0 || starters > 0));
        return Planning.TurnOutlook.From(answers, starters, recoveries, Field.Select(id =>
            (id switch { WhiskerBlitzclique => 3000, SurgeBlitzclique => 1800, GrainBlitzclique => 1200,
                EmiBlitzclique => 900, CrackleBlitzclique => 1500, ThunderKing => 3300, Kamra => 2000, _ => 0 }) +
                (Coulomb && Thunder.Contains(id) ? 500 : 0)), OppLp, Targets.Any(t => t.Own == 0 && t.Monster));
    }
    internal int[] Extra = Array.Empty<int>();
    internal bool ArkTarget;
    internal bool GraveRisk, AvoidToken, SpareTrap;
    private bool coulombJustLost, escaped;
    private double gain;
    private static readonly int[] Thunder = { SurgeBlitzclique, GrainBlitzclique, EmiBlitzclique, CrackleBlitzclique, WhiskerBlitzclique, ThunderKing };
    private bool Ready(int id, int effect = 0) => !Used.Contains(id * 16 + effect);
    private bool Spend(int id, int effect = 0) => Used.Add(id * 16 + effect);
    private BlitzcliqueComboPlanner Copy()
    {
        var c = (BlitzcliqueComboPlanner)MemberwiseClone();
        c.Hand = new(Hand); c.Field = new(Field); c.Grave = new(Grave);
        c.Targets = new(Targets); c.Deck = new(Deck); c.Used = new(Used);
        return c;
    }

    private void Add(int id)
    {
        Hand.Add(id);
        if (id == EmiBlitzclique && Ready(id)) EmiPending = true;
        gain += 1.5;
    }

    private bool Search(params int[] order)
    {
        if (Locked) return false;
        int id = order.FirstOrDefault(i => Deck.GetValueOrDefault(i) > 0);
        if (id == 0) return false;
        Deck[id]--;
        Add(id);
        return true;
    }

    private void Triggers(bool blitz = true)
    {
        Destroyed |= blitz;
        // Only copies already in the GY when this destruction happened can return.
        if (blitz && !GraveRisk && Ready(HideoutCoulomb, 2) &&
            Grave.Count(i => i == HideoutCoulomb) > (coulombJustLost ? 1 : 0))
        {
            Spend(HideoutCoulomb, 2);
            Grave.Remove(HideoutCoulomb);
            Add(HideoutCoulomb);
        }
        coulombJustLost = false;
        if (blitz && Leader && Ready(Steppleader) && Grave.Any(Thunder.Contains))
        {
            int back = Grave.Contains(EmiBlitzclique) ? EmiBlitzclique : Grave.First(Thunder.Contains);
            Spend(Steppleader); Grave.Remove(back); Add(back);
        }
        foreach (int id in Field.Distinct())
        {
            if (!Ready(id, 1) || Locked && id != CrackleBlitzclique) continue;
            bool used = id switch
            {
                SurgeBlitzclique => Search(EmiBlitzclique, WhiskerBlitzclique, GrainBlitzclique, CrackleBlitzclique),
                GrainBlitzclique => Search(Overvolt, Breakaway, Steppleader, HideoutCoulomb),
                EmiBlitzclique => Search(ReturnStroke, Alternator),
                CrackleBlitzclique => SendTrap(),
                _ => false
            };
            if (used) Spend(id, 1);
        }
    }

    internal int PreferredSearch;
    internal bool BanishInstead;
    private void ToGrave(int id)
    {
        if (!BanishInstead) Grave.Add(id);
    }

    private bool SendTrap()
    {
        if (BanishInstead) return false;
        int id = new[] { ReturnStroke, Alternator }.FirstOrDefault(i => Deck.GetValueOrDefault(i) > 0);
        if (id == 0) return false;
        Deck[id]--; ToGrave(id); gain += 0.6;
        return true;
    }

    private bool Destroy(Func<Target, bool> legal, bool targeted = true)
    {
        escaped = false;
        var target = Targets.Where(legal).MaxBy(t => t.Value);
        if (target == null) return false;
        Targets.Remove(target);
        if (targeted && target.SwapInto != 0)
        {
            // Magnifica returns its attached Xyz. The original target is gone, so
            // the destruction and any summon conditional on it both fail.
            escaped = true;
            Targets.Add(new(true, true, 8, EnemyId: target.SwapInto));
            KarmaelLive |= target.SwapInto == 77675029;
            gain -= 3;
            return false;
        }
        if (target.Own == 0)
        {
            if (target.Monster) EnemyFree++;
            if (target.EnemyId == Karmael && !Targets.Any(t => t.EnemyId == Karmael)) KarmaelLive = false;
        }
        else
        {
            ToGrave(target.Own);
            if (target.Monster) { Field.Remove(target.Own); Free++; }
            if (target.Own is Prison or Escape or Alternator) SpellZones++;
            if (target.Own == HideoutCoulomb)
            {
                Coulomb = false;
                coulombJustLost = true;
                gain -= 0.5 * Field.Count;
            }
            if (target.Own == Steppleader) { Leader = false; SpellZones++; }
            if (target.Own == VortexTrooper && !Locked) gain += 1;
        }
        gain += Math.Clamp(target.Value, 0, 6);
        return true;
    }

    private void Recruit(int resource)
    {
        if (HandOnly || Free <= 0 || resource is not (Prison or Escape) || !Ready(resource, 1) || Deck.GetValueOrDefault(Kamra) <= 0) return;
        Spend(resource, 1);
        Deck[Kamra]--;
        Field.Add(Kamra);
        Free--;
        gain += 3 - 2 * DrawRisk;
        if (++Summons == 5) gain -= 14 * Nibiru;
    }

    private void Summon(int id, bool special = true)
    {
        Hand.Remove(id); Field.Add(id); Free--;
        gain += 1 + (Coulomb ? 0.5 : 0) - (special ? 2 * DrawRisk : 0);
        if (++Summons == 5) gain -= 14 * Nibiru;
    }

    private bool KamraMaterial(Target t) =>
        t.Own is Prison or Escape or VortexTrooper or GhostOgre or Alternator or PairBear or HideoutCoulomb ||
        FutureRoutes && t.Own == Steppleader && t.Value > 0 &&
        (!Ready(Steppleader, 1) || !Hand.Any(Thunder.Contains)) &&
        (GraveRisk || BanishInstead || !Ready(Steppleader) || !Grave.Any(Thunder.Contains));

    private IEnumerable<(string Label, int Card)> Actions()
    {
        if (SpellZones > 0 && Hand.Contains(Prison) && Ready(Prison) && !Locked)
            yield return ("Prison search", Prison);
        if (SpellZones > 0 && Hand.Contains(Kamra) && Ready(Kamra))
            foreach (int set in new[] { Prison, Escape })
                if (Hand.Contains(set) && !Targets.Any(t => t.Own is Prison or Escape) && !(set == Escape && Hand.Contains(Prison) && Ready(Prison, 1))) yield return (set == Prison ? "Set Prison" : "Set Escape", set);
        if (SpareTrap && SpellZones > 0 && Free > 0 && Hand.Contains(Kamra) && Ready(Kamra) &&
            Hand.Contains(Alternator) && Targets.Any(t => t.Own == 0 && t.Value >= 1))
            yield return ("Set spare Alternator", Alternator);
        if (Free > 0 && Hand.Contains(Kamra) && Ready(Kamra) && Targets.Any(KamraMaterial))
            yield return ("Kamra (hand)", Kamra);
        if (FutureRoutes && SpellZones > 0 && Hand.Contains(MysticalSpaceTyphoon) &&
            Targets.Any(t => t.Own == 0 && !t.Monster && t.Value >= 4))
            yield return ("Mystical Space Typhoon", MysticalSpaceTyphoon);
        if (Hand.Contains(PairBear) && Ready(PairBear) && SpellZones > 0 && Targets.Any(t => t.Monster && t.Own == 0))
            yield return ("Pair Bear Scare!!", PairBear);
        if (Hand.Contains(ThunderKing) && Targets.Any(t => t.Monster && t.Own == 0) &&
            (!FutureRoutes || BlitzcliqueBotBrain.CanClearGift(Hand, Field.Any(Thunder.Contains), Free, SpellZones, Ready)))
            yield return ("Thunder King tribute", ThunderKing);
        if (EmiPending && Hand.Contains(EmiBlitzclique) && Free > 0) yield return ("Emi trigger", EmiBlitzclique);
        if (Hand.Contains(HideoutCoulomb) && !Coulomb) yield return ("Activate Coulomb", HideoutCoulomb);
        if (Coulomb && !AvoidToken && EnemyFree > 0 && !Locked && Ready(HideoutCoulomb, 1)) yield return ("Coulomb effect", HideoutCoulomb);
        if (!Leader && SpellZones > 0 && Hand.Contains(Steppleader)) yield return ("Activate Steppleader", Steppleader);
        if (!Locked && !GraveRisk && Grave.Contains(Alternator) && Ready(Alternator, 2))
            yield return ("Alternator (GY)", Alternator);
        if (Grave.Contains(ReturnStroke) && Grave.Contains(EmiBlitzclique) && Ready(ReturnStroke, 2)) yield return ("Return Stroke (GY)", ReturnStroke);
        if (SpellZones > 0 && Hand.Contains(Overvolt) && Ready(Overvolt)) yield return ("Overvolt", Overvolt);
        if (SpellZones > 0 && Hand.Contains(Breakaway) && Ready(Breakaway) && Field.Any(Thunder.Contains))
            yield return ("Breakaway (bounce + destroy)", Breakaway);
        if (Free == 0) yield break;
        if (!Normal && Hand.Contains(GhostOgre) && (Extra.Length > 0 && !HandOnly && Field.Count > 0 || OgreFuel))
            yield return ($"Normal Summon {OpponentKnowledge.NameOf(GhostOgre)}", GhostOgre);
        foreach (int id in Hand.Where(Thunder.Contains).Distinct())
        {
            if (Leader && Ready(Steppleader, 1)) yield return ("Steppleader effect", id);
            if (id is not (WhiskerBlitzclique or ThunderKing) && !Normal) yield return ($"Normal Summon {OpponentKnowledge.NameOf(id)}", id);
            if (!Ready(id)) continue;
            if (id == SurgeBlitzclique) yield return ("Surge (hand)", id);
            if (id == GrainBlitzclique) yield return ("Grain (hand)", id);
            if (id == WhiskerBlitzclique && Destroyed) yield return ("Whisker (hand)", id);
        }
    }

    internal bool Play(string label, int id)
    {
        EmiPending = false; // the optional trigger window closes on the next open action
        if (KarmaelLive && label is "Surge (hand)" or "Grain (hand)" or "Emi trigger" or "Whisker (hand)" or "Kamra (hand)" or "Prison search" or "Pair Bear Scare!!" or "Overvolt")
        {
            KarmaelLive = false;
            Spend(id);
            if (id is Prison or PairBear or Overvolt) { Hand.Remove(id); ToGrave(id); }
            gain -= 5;
            return true;
        }
        switch (label)
        {
            case "Set spare Alternator":
                SpareTrap = false;
                Hand.Remove(id); SpellZones--; Targets.Add(new(false, false, 3, id)); break;
            case "Set Prison": case "Set Escape":
                Hand.Remove(id); SpellZones--; Targets.Add(new(false, false, 4, id)); break;
            case "Prison search":
                if (!(Hand.Contains(Kamra) ? Search(Escape, Kamra) : Search(Kamra, Escape))) return false;
                Hand.Remove(id); ToGrave(id); Spend(id); break;
            case "Kamra (hand)":
                var payment = Targets.Where(KamraMaterial).MaxBy(t => t.Value);
                if (payment == null || !Destroy(t => t == payment)) return false;
                int fuel = payment.Own;
                Spend(id); Summon(id); Triggers(false); Recruit(fuel);
                if (fuel is GhostOgre or VortexTrooper && !Locked) gain += 1.5;
                if (fuel is Escape or Alternator) Destroy(t => t.Own == 0, targeted: false);
                break;
            case "Mystical Space Typhoon":
                if (!Destroy(t => t.Own == 0 && !t.Monster && t.Value >= 4)) return false;
                Hand.Remove(id); ToGrave(id); gain -= 1;
                break;
            case "Pair Bear Scare!!":
                if (!Destroy(t => t.Monster && t.Own == 0, targeted: false)) return false;
                Spend(id); Hand.Remove(id); Triggers(false); gain -= 1; break;
            case "Thunder King tribute":
                var tribute = Targets.Where(t => t.Monster && t.Own == 0).MaxBy(t => KarmaelLive && t.EnemyId == Karmael ? 30 : t.SwapInto != 0 ? 29 : t.Value)!;
                Targets.Remove(tribute); Hand.Remove(id);
                if (tribute.EnemyId == Karmael && !Targets.Any(t => t.EnemyId == Karmael)) KarmaelLive = false;
                Targets.Add(new(true, true, 5, EnemyId: ThunderKing)); gain += tribute.Value - 6;
                if (++Summons == 5) gain -= 14 * Nibiru;
                break;
            case "Activate Coulomb":
                Coulomb = true; Hand.Remove(id); gain += Field.Count * 0.5; break;
            case "Coulomb effect":
                if (!Search(PreferredSearch, EmiBlitzclique, SurgeBlitzclique, WhiskerBlitzclique, GrainBlitzclique, CrackleBlitzclique)) return false;
                Spend(id, 1); EnemyFree--; Targets.Add(new(true, true, 1)); gain -= 1;
                if (++Summons == 5) gain -= 14 * Nibiru;
                break;
            case "Activate Steppleader":
                Leader = true; Hand.Remove(id); SpellZones--;
                if (FutureRoutes) Targets.Add(new(false, true, 1, Steppleader));
                break;
            case "Steppleader effect":
                Spend(Steppleader, 1); Summon(id);
                Targets.RemoveAll(t => t.Own == Steppleader);
                Leader = false; SpellZones++; ToGrave(Steppleader); Triggers(); break;
            case "Alternator (GY)":
                if (!Search(Coulomb || Hand.Contains(HideoutCoulomb) ? 0 : HideoutCoulomb, Breakaway, Steppleader, Overvolt)) return false;
                Spend(Alternator, 2); Grave.Remove(Alternator); break;
            case "Return Stroke (GY)":
                Spend(id, 2); Grave.Remove(id); Grave.Remove(EmiBlitzclique); Add(EmiBlitzclique); break;
            case "Breakaway (bounce + destroy)":
                if (!Destroy(_ => true) && !escaped) return false;
                int back = Field.Contains(EmiBlitzclique) ? EmiBlitzclique : Field.First(Thunder.Contains);
                Field.Remove(back); Free++; Add(back); Hand.Remove(id); ToGrave(id); Spend(id);
                if (!escaped) Triggers();
                break;
            case "Overvolt":
                if (!Destroy(t => t.FaceUp) && !escaped) return false;
                HandOnly = true; Spend(id); Hand.Remove(id); ToGrave(id);
                if (!escaped) Triggers();
                break;
            case "Whisker (hand)":
                Spend(id); HandOnly = true;
                if (Free <= 0 || !Hand.Contains(id)) return false;
                var group = Hand.Where(Thunder.Contains).Select(t => (Id: t, Score: t switch
                {
                    WhiskerBlitzclique => 100.0, EmiBlitzclique or ThunderKing => 8,
                    CrackleBlitzclique when Ready(t) => 3,
                    SurgeBlitzclique when Ready(t) && Targets.Any(x => x.Monster) => 2,
                    GrainBlitzclique when Ready(t) && Targets.Any(x => !x.Monster) => 2,
                    _ => 7
                })).OrderByDescending(x => x.Score).ToArray();
                int count = BlitzcliqueBotBrain.WhiskerCount(group.Select(x => x.Score).ToArray(), Free,
                    Field.Count(Thunder.Contains), Targets.Count(t => t.Own == 0 && t.Value >= 1), true, DrawRisk >= 1);
                count = Planning.SummonTracker.Limit(count, 1, Summons, Nibiru, false);
                foreach (var unit in group.Take(count)) Summon(unit.Id);
                int removed = 0;
                while (removed < count && Destroy(t => t.Own == 0 && t.Value >= 1, targeted: false)) removed++;
                if (removed > 0) Triggers();
                break;
            case "Surge (hand)": case "Grain (hand)": case "Emi trigger":
                if (!Destroy(t => id == EmiBlitzclique || t.Monster == (id == SurgeBlitzclique)))
                {
                    if (!escaped) return false;
                    HandOnly = true; Spend(id);
                    break;
                }
                Spend(id); HandOnly = true;
                // Only monsters already present when the target was destroyed can trigger.
                int body = FutureRoutes && !KarmaelLive && Hand.Contains(ThunderKing) ? ThunderKing :
                    Hand.Where(Thunder.Contains).OrderByDescending(t => t == id || !Ready(t)).First();
                Triggers();
                Summon(body);
                if (!Hand.Contains(EmiBlitzclique)) EmiPending = false;
                break;
            default:
                Normal = true; Summon(id, false);
                if (id == GhostOgre && OgreFuel) Targets.Add(new(true, true, 1, GhostOgre));
                break;
        }
        return true;
    }

    internal (double Bonus, string Line) Forecast(string first)
    {
        double baseline = FutureRoutes ? NextTurn().Value() : 0;
        int nodes = 0;
        double best = double.NegativeInfinity;
        string line = "";
        var memo = new Dictionary<string, BlitzcliqueExtraRoutes.Route?>();
        void Visit(BlitzcliqueComboPlanner s, int depth, string path)
        {
            double score = s.gain;
            if (depth > 0 && FutureRoutes)
                score += Math.Clamp((s.NextTurn().Value() - baseline) * 1.5, -3, 3);
            if (depth > 0 && score > best) { best = score; line = path; }
            // Compare ending the combo here with converting the current materials
            // before a hand effect closes the Extra Deck. Never assume a removal
            // destroys a card or awards a Blitzclique trigger.
            if (depth > 0 && !s.HandOnly && s.Field.Count >= 2 && s.Extra.Length > 0)
            {
                bool enemy = s.Targets.Any(t => t.Own == 0 && t.Monster);
                bool board = s.Targets.Any(t => t.Own == 0);
                bool reserve = s.Hand.Contains(Escape) || s.Targets.Any(t => t.Own == Escape);
                string key = $"{enemy}/{board}/{reserve}/{s.Hand.Count > 0}/" + string.Join(",", s.Field.Order());
                if (!memo.TryGetValue(key, out var route))
                {
                    route = BlitzcliqueExtraRoutes.Search(s.Field.Select(BlitzcliqueExtraRoutes.Body.Of), s.Extra,
                        id => id == Dingirsu && reserve && !board || id == Brionac && s.BanishInstead ? 0 :
                            Math.Max(BlitzcliqueBotBrain.ExtraScore(id, enemy, board, s.Hand.Count > 0, s.ArkTarget, s.Locked),
                                s.FutureRoutes && !board ? BlitzcliqueBotBrain.FutureSynchro(id, s.BanishInstead, s.Hand.Count > 0,
                                    s.Extra.Contains(Gymir) && s.Hand.Contains(id == CoralDragon ? SurgeBlitzclique : CrackleBlitzclique), s.Recovery) : 0),
                        budget: 64).Values.MaxBy(r => r.Score);
                    memo[key] = route;
                }
                if (route != null)
                {
                    double value = s.gain + route.Score / 14 - route.Steps.Length * 2 * s.DrawRisk;
                    if (s.Summons < 5 && s.Summons + route.Steps.Length >= 5) value -= 14 * s.Nibiru;
                    if (value > best) { best = value; line = path + " → " + route.Line; }
                }
            }
            if (depth >= 7) return;
            foreach (var (label, id) in s.Actions())
            {
                if (depth == 0 && label != first) continue;
                if (++nodes > 384) break;
                var next = s.Copy();
                if (next.Play(label, id)) Visit(next, depth + 1, depth == 0 ? label : path + " → " + label);
            }
        }
        Visit(this, 0, "");
        return (line == "" ? 0 : Math.Clamp(best, -14, 18), line);
    }
}

public sealed partial class BlitzcliqueBotBrain
{
    private BlitzcliqueComboPlanner Combo(View v) => new()
    {
        Hand = v.Hand.Select(c => c.ID).ToList(), Grave = v.MyGrave.Select(c => c.ID).ToList(),
        Field = v.MyMonsters.Where(c => c.IsFaceup() && !c.IsDisabled()).Select(c => c.ID).ToList(),
        Deck = _deck.Keys.ToDictionary(id => id, id => RemainingInDeck(v, id)), Used = new(_usedEffects),
        Recovery = RecoveryPressure, FutureRoutes = GenesysRoutes, OppLp = v.OppLp,
        BackrowAnswers = v.MySpells.Count(c => !c.IsDisabled() && c.IsCode(ForbiddenChalice, InfiniteImpermanence, MysticalSpaceTyphoon)),
        StrokeReady = v.MySpells.Any(c => !c.IsDisabled() && c.IsCode(ReturnStroke)),
        OgreFuel = OgreRecovery(v),
        BanishInstead = v.BanishInstead, HandOnly = _handOnly, Extra = v.Extra,
        ArkTarget = v.OppMonsters.Any(c => c.IsFaceup() && c.IsSpecialSummoned && c.IsAttack()),
        KarmaelLive = LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent),
        GraveRisk = ExosisterGraveTrigger(v), AvoidToken = UnsafeToken(v),
        SpareTrap = SpareAlternator(v) && !v.MySpells.Any(c => c.IsCode(Alternator) && c.IsFacedown()),
        Locked = _searchLocked, Normal = _normalSummonUsed, Destroyed = _blitzDestroyPicked,
        Coulomb = v.OnMyField(HideoutCoulomb), Leader = v.OnMyField(Steppleader),
        Free = v.FreeMonsterZones, SpellZones = Math.Max(0, 5 - v.MySpells.Count(c => c.CurrentCoordinates.Sequence < 5)),
        EnemyFree = Math.Max(0, 5 - v.OppMonsters.Count(c => c.CurrentCoordinates.Sequence < 5)),
        Summons = _summons.Count, Nibiru = _opponentModel.Chance(InterruptionKind.SummonCount),
        DrawRisk = _summonPunished ? 1 : _opponentModel.Chance(InterruptionKind.SummonDraw),
        Targets = v.OppField.Where(c => !OpponentKnowledge.IndestructibleByEffects(c, v.OppMonsters, v.OppSpells))
            .Concat(v.MyField.Where(c => c.IsCode(VortexTrooper, HideoutCoulomb, Steppleader, Prison, Escape) ||
                c.IsCode(Alternator, GhostOgre, PairBear) && KamraCost(c, v) > 0))
            .Select(c => new BlitzcliqueComboPlanner.Target(
            (c.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) != 0, c.IsFaceup(),
            v.MyField.Contains(c) && c.IsCode(Alternator, GhostOgre, PairBear, HideoutCoulomb, Steppleader) ? KamraCost(c, v) : DestroyScore(c, v, true),
            v.MyField.Contains(c) ? c.ID : 0,
            Planning.ChainResolution.SwapTarget(c), v.MyField.Contains(c) ? 0 : c.ID))
            .Where(t => t.Value > 0).ToList()
    };
}
