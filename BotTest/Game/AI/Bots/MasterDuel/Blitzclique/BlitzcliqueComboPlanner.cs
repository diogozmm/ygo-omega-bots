using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;
using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique;

// Only the first action is executed. Rebuild from the duel after each resolution.
internal sealed class BlitzcliqueComboPlanner
{
    internal sealed record Target(bool Monster, bool FaceUp, double Value, int Own = 0);
    internal List<int> Hand = new(), Field = new(), Grave = new();
    internal List<Target> Targets = new();
    internal Dictionary<int, int> Deck = new();
    internal HashSet<int> Used = new();
    internal bool Locked, Destroyed, Coulomb, Leader, Normal, EmiPending;
    internal int Free = 5, SpellZones = 5, EnemyFree = 5, Summons;
    internal double Nibiru, DrawRisk;
    internal bool HandOnly, DingirsuAvailable, KarmaelLive;
    internal bool GraveRisk, AvoidToken, SpareTrap;
    private bool coulombJustLost;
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
            if (!Ready(id, 1)) continue;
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

    private bool SendTrap()
    {
        int id = new[] { ReturnStroke, Alternator }.FirstOrDefault(i => Deck.GetValueOrDefault(i) > 0);
        if (id == 0) return false;
        Deck[id]--; Grave.Add(id); gain += 0.6;
        return true;
    }

    private bool Destroy(Func<Target, bool> legal)
    {
        var target = Targets.Where(legal).MaxBy(t => t.Value);
        if (target == null) return false;
        Targets.Remove(target);
        if (target.Own == 0)
        {
            if (target.Monster) EnemyFree++;
        }
        else
        {
            Grave.Add(target.Own);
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

    private IEnumerable<(string Label, int Card)> Actions()
    {
        if (SpellZones > 0 && Hand.Contains(Prison) && Ready(Prison) && !Locked)
            yield return ("Prison search", Prison);
        if (SpellZones > 0 && Hand.Contains(Kamra) && Ready(Kamra))
            foreach (int set in new[] { Prison, Escape })
                if (Hand.Contains(set)) yield return (set == Prison ? "Set Prison" : "Set Escape", set);
        if (SpareTrap && SpellZones > 0 && Free > 0 && Hand.Contains(Kamra) && Ready(Kamra) &&
            Hand.Contains(Alternator) && Targets.Any(t => t.Own == 0 && t.Value >= 1))
            yield return ("Set spare Alternator", Alternator);
        if (Free > 0 && Hand.Contains(Kamra) && Ready(Kamra) && Targets.Any(t => t.Own is Prison or Escape or VortexTrooper or Alternator or HideoutCoulomb))
            yield return ("Kamra (hand)", Kamra);
        if (DingirsuAvailable && !HandOnly && Field.Count(i => i is Kamra or WhiskerBlitzclique) >= 2 && Targets.Any(t => t.Own == 0))
            yield return ("Extra: " + OpponentKnowledge.NameOf(Dingirsu), Dingirsu);
        if (Hand.Contains(PairBear) && Ready(PairBear) && SpellZones > 0 && Targets.Any(t => t.Monster && t.Own == 0))
            yield return ("Pair Bear Scare!!", PairBear);
        if (Hand.Contains(ThunderKing) && Targets.Any(t => t.Monster && t.Own == 0))
            yield return ("Thunder King tribute", ThunderKing);
        if (EmiPending && Hand.Contains(EmiBlitzclique) && Free > 0) yield return ("Emi trigger", EmiBlitzclique);
        if (Hand.Contains(HideoutCoulomb) && !Coulomb) yield return ("Activate Coulomb", HideoutCoulomb);
        if (Coulomb && !AvoidToken && EnemyFree > 0 && !Locked && Ready(HideoutCoulomb, 1)) yield return ("Coulomb effect", HideoutCoulomb);
        if (!Leader && SpellZones > 0 && Hand.Contains(Steppleader)) yield return ("Activate Steppleader", Steppleader);
        if (Grave.Contains(ReturnStroke) && Grave.Contains(EmiBlitzclique) && Ready(ReturnStroke, 2)) yield return ("Return Stroke (GY)", ReturnStroke);
        if (SpellZones > 0 && Hand.Contains(Overvolt) && Ready(Overvolt)) yield return ("Overvolt", Overvolt);
        if (SpellZones > 0 && Hand.Contains(Breakaway) && Ready(Breakaway) && Field.Any(Thunder.Contains))
            yield return ("Breakaway (bounce + destroy)", Breakaway);
        if (Free == 0) yield break;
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

    private bool Play(string label, int id)
    {
        EmiPending = false; // the optional trigger window closes on the next open action
        if (KarmaelLive && label is "Surge (hand)" or "Grain (hand)" or "Emi trigger" or "Kamra (hand)" or "Prison search" or "Pair Bear Scare!!" or "Overvolt")
        {
            KarmaelLive = false;
            Spend(id);
            if (id is Prison or PairBear or Overvolt) { Hand.Remove(id); Grave.Add(id); }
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
                Hand.Remove(id); Grave.Add(id); Spend(id); break;
            case "Kamra (hand)":
                int fuel = Targets.Where(t => t.Own is Prison or Escape or VortexTrooper or Alternator or HideoutCoulomb).MaxBy(t => t.Value)!.Own;
                if (!Destroy(t => t.Own == fuel)) return false;
                Spend(id); Summon(id); Triggers(false); Recruit(fuel);
                if (fuel is Escape or Alternator) Destroy(t => t.Own == 0);
                break;
            case "Pair Bear Scare!!":
                if (!Destroy(t => t.Monster && t.Own == 0)) return false;
                Spend(id); Hand.Remove(id); Triggers(false); gain -= 1; break;
            case "Thunder King tribute":
                var tribute = Targets.Where(t => t.Monster && t.Own == 0).MaxBy(t => t.Value)!;
                Targets.Remove(tribute); Hand.Remove(id); KarmaelLive = false;
                Targets.Add(new(true, true, 5)); gain += tribute.Value - 6;
                if (++Summons == 5) gain -= 14 * Nibiru;
                break;
            case var _ when id == Dingirsu:
                for (int i = 0; i < 2; i++) Field.Remove(Field.Contains(Kamra) ? Kamra : WhiskerBlitzclique);
                Field.Add(id); Free++; DingirsuAvailable = false;
                if (++Summons == 5) gain -= 14 * Nibiru;
                // Send, not destruction. No Blitzclique triggers.
                Destroy(t => t.Own == 0); break;
            case "Activate Coulomb":
                Coulomb = true; Hand.Remove(id); gain += Field.Count * 0.5; break;
            case "Coulomb effect":
                if (!Search(EmiBlitzclique, SurgeBlitzclique, WhiskerBlitzclique, GrainBlitzclique)) return false;
                Spend(id, 1); EnemyFree--; Targets.Add(new(true, true, 1)); gain -= 1;
                if (++Summons == 5) gain -= 14 * Nibiru;
                break;
            case "Activate Steppleader": Leader = true; Hand.Remove(id); SpellZones--; break;
            case "Steppleader effect":
                Spend(Steppleader, 1); Summon(id); Leader = false; SpellZones++; Grave.Add(Steppleader); Triggers(); break;
            case "Return Stroke (GY)":
                Spend(id, 2); Grave.Remove(id); Grave.Remove(EmiBlitzclique); Add(EmiBlitzclique); break;
            case "Breakaway (bounce + destroy)":
                if (!Destroy(_ => true)) return false;
                int back = Field.Contains(EmiBlitzclique) ? EmiBlitzclique : Field.First(Thunder.Contains);
                Field.Remove(back); Free++; Add(back); Hand.Remove(id); Grave.Add(id); Spend(id); Triggers(); break;
            case "Overvolt":
                if (!Destroy(t => t.FaceUp)) return false;
                Spend(id); Hand.Remove(id); Grave.Add(id); Triggers(); break;
            case "Whisker (hand)":
                Spend(id); HandOnly = true;
                int count = Planning.SummonTracker.Limit(Math.Min(3, Math.Min(Free, Hand.Count(Thunder.Contains))), 1, Summons, Nibiru, false);
                Summon(id);
                for (int i = 1; i < count; i++) Summon(Hand.First(Thunder.Contains));
                int removed = 0;
                while (removed < count && Destroy(_ => true)) removed++;
                if (removed > 0) Triggers();
                break;
            case "Surge (hand)": case "Grain (hand)": case "Emi trigger":
                if (!Destroy(t => id == EmiBlitzclique || t.Monster == (id == SurgeBlitzclique))) return false;
                Spend(id); HandOnly = true;
                // Only monsters already present when the target was destroyed can trigger.
                int body = Hand.Where(Thunder.Contains).OrderByDescending(t => t == id || !Ready(t)).First();
                Triggers();
                Summon(body);
                if (!Hand.Contains(EmiBlitzclique)) EmiPending = false;
                break;
            default: Normal = true; Summon(id, false); break;
        }
        return true;
    }

    internal (double Bonus, string Line) Forecast(string first)
    {
        int nodes = 0;
        double best = double.NegativeInfinity;
        string line = "";
        void Visit(BlitzcliqueComboPlanner s, int depth, string path)
        {
            if (depth > 0 && s.gain > best) { best = s.gain; line = path; }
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
        HandOnly = _handOnly, DingirsuAvailable = v.Extra.Contains(Dingirsu),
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
                c.IsCode(Alternator) && c.IsFacedown() && SpareAlternator(v)))
            .Select(c => new BlitzcliqueComboPlanner.Target(
            (c.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) != 0, c.IsFaceup(),
            IsMine(c) && c.IsCode(Alternator) ? 3 : DestroyScore(c, v, true), IsMine(c) ? c.ID : 0))
            .Where(t => t.Value > 0).ToList()
    };
}
