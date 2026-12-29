using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Planning;

internal static class DefensiveSimulator
{
    internal readonly record struct Threat(int Attack, int Id = 0, bool Disabled = false, bool HasMaterial = false);
    internal readonly record struct Block(int Power, bool AttackPosition = false, bool Immune = false);

    internal static Threat Enemy(DynamicCard c) => new(c.Attack, c.ID, c.IsDisabled(), c.Overlays?.Length > 0);
    internal static Block Ally(DynamicCard c) => new(c.IsAttack() ? c.Attack : c.Defense, c.IsAttack(),
        c.IsFaceup() && !c.IsDisabled() && Opponent.LunalightRules.BattleIndestructible(c.ID));

    internal static int Visible(IEnumerable<DynamicCard> opponents, IEnumerable<DynamicCard> defenders) =>
        Incoming(opponents.Where(c => c.IsFaceup() && c.IsAttack()).Select(Enemy), defenders.Select(Ally));

    // Visible counterattack next turn, including public defenders that can switch to attack.
    // Hidden cards, future summons and attacks from monsters already leaving are excluded.
    internal static IEnumerable<Threat> NextHits(IEnumerable<DynamicCard> opponents) =>
        opponents.Where(c => c.IsFaceup() && !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed))
            .Select(Enemy);

    internal static int NextTurn(IEnumerable<DynamicCard> opponents, IEnumerable<DynamicCard> defenders) =>
        Incoming(NextHits(opponents), defenders.Where(c => !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed)).Select(Ally));

    internal static double RemovalGain(DynamicCard target, IEnumerable<DynamicCard> opponents,
        IEnumerable<DynamicCard> defenders, int lp, bool karmaelSpent = false)
    {
        if (lp <= 0 || !target.IsFaceup() || target.ID <= 0) return 0;
        var field = opponents.ToArray();
        int slot = Array.FindIndex(field, c => c.ID == target.ID && c.CurrentCoordinates.Equals(target.CurrentCoordinates));
        if (slot < 0 || field[slot].HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed)) return 0;
        int before = NextTurn(field, defenders);
        int after = NextTurn(field.Where((_, i) => i != slot), defenders);
        double saved = Math.Max(0, before - after) / 1000.0;
        var c = field[slot];
        double live = c.IsDisabled() || c.Overlays?.Length is not > 0 ? 0 :
            c.IsCode(ChainResolution.Karmael) ? (karmaelSpent ? 0 : 3) : 0.5;
        return saved + live + (before >= lp && after < lp ? 12 : 0);
    }

    // Last comparison after each deck has evaluated its engine and Extra Deck.
    internal static IdleCmdResponse? EmptyField(IdleCmdData state, IEnumerable<DynamicCard> opponents,
        int lp, int enemyLp, bool battle, out string reason)
    {
        var board = opponents.ToArray();
        var hits = NextHits(board).ToArray();
        int open = Incoming(hits, Array.Empty<Block>());
        double best = 0;
        IdleCmdResponse? action = null;
        var normals = state.SummonableCards ?? Array.Empty<DynamicCard>();
        var sets = state.MonsterSetableCards ?? Array.Empty<DynamicCard>();
        reason = $"hold, incoming={open}, normal={normals.Length}, set={sets.Length}, special={state.SpecialSummonableCards?.Length ?? 0}, activate={state.ActivableCards?.Length ?? 0}";
        foreach (var (card, set) in sets.Select(c => (c, true)).Concat(normals.Select(c => (c, false))))
        {
            if (card.ID <= 0 || card.Level is < 1 or > 4 || (card.CurrentCoordinates.Location & (int)CardLocation.Hand) == 0) continue;
            int command = (int)(set ? MainAction.SetMonster : MainAction.Summon);
            if (card.ActionIndex == null || card.ActionIndex.Length <= command || card.ActionIndex[command] < 0) continue;
            int power = set ? card.Defense : card.Attack;
            var blocker = new[] { new Block(power, !set) };
            int after = Incoming(hits, blocker);
            // A possible removal is a choice, not an already resolved effect.
            int unopposed = Incoming(hits.Select(h => h with { HasMaterial = false }), blocker);
            bool lastChance = lp > 0 && after >= lp && unopposed < lp;
            int direct = !set && battle && board.Length == 0 ? Math.Max(0, power) : 0;
            bool finish = enemyLp > 0 && direct >= enemyLp;
            bool saves = lp > 0 && open >= lp && after < lp;
            bool reactive = card.IsCode(59438930, 14558127, 14558128, 58916810) ||
                Opponent.OpponentKnowledge.TryGet(card.ID, out var info) && info.Role == Opponent.ThreatRole.HandTrap;
            if (!finish && !saves && !lastChance && (reactive || direct == 0 && open - after < 1000)) continue;
            double score = (finish ? 50000 : 0) + (saves ? 20000 : 0) + direct + open - after +
                (lastChance ? 10000 + open - unopposed : 0) + power * 0.01 - (reactive ? 100 : 0);
            if (score <= best) continue;
            best = score;
            action = set ? card.SetMonster() : card.NormalSummon();
            reason = $"{(set ? "set" : "summon")} {card.ID}, incoming={open}->{after}, without removal={unopposed}, direct={direct}";
        }
        return action;
    }

    internal readonly record struct Exposure(int Current, int Lost, int Taken, int Saved)
    {
        internal int Risk => Math.Max(0, Lost - Current);
    }

    // Branches use only public bodies. Control change is an upper bound, never a prediction.
    internal static Exposure TargetLoss(IEnumerable<DynamicCard> opponents, IEnumerable<DynamicCard> allies,
        DynamicCard target, DynamicCard removed = default)
    {
        var attackers = opponents.Where(c => c.IsFaceup() && !c.Attacked &&
            !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed)).ToArray();
        var defenders = allies.ToArray();
        var rest = defenders.Where(c => !c.CurrentCoordinates.Equals(target.CurrentCoordinates)).Select(Ally).ToArray();
        var hits = attackers.Select(Enemy).ToArray();
        int current = Incoming(hits, defenders.Select(Ally));
        int lost = Incoming(hits, rest);
        int taken = target.IsAttack() && !target.Attacked ? Incoming(hits.Append(Enemy(target)), rest) : lost;
        int saved = Incoming(attackers.Where(c => removed.ID <= 0 || !c.CurrentCoordinates.Equals(removed.CurrentCoordinates))
            .Select(Enemy), rest);
        return new(current, lost, taken, saved);
    }

    internal static double TargetPressure(DynamicCard source, IEnumerable<DynamicCard> opponents,
        IEnumerable<DynamicCard> allies, int lp, ref string why)
    {
        var victim = allies.Where(c => ChainResolution.Threatened(source, c)).OrderByDescending(c => c.Attack).FirstOrDefault();
        if (victim.ID <= 0) return 0;
        var risk = TargetLoss(opponents, allies, victim);
        why += $", targeted {victim.ID}: incoming {risk.Current}, without defender {risk.Lost}, control-change ceiling {risk.Taken}";
        return risk.Lost >= lp && lp > risk.Current ? 10 : Math.Min(8, 4 + risk.Risk / 1000.0);
    }

    internal static bool PreferDefense(IEnumerable<DynamicCard> opponents, IEnumerable<DynamicCard> allies, int lp, int atk, int def)
    {
        if (lp <= 0) return false;
        var hits = NextHits(opponents).ToArray();
        var board = allies.Select(Ally).ToArray();
        int risk = Incoming(hits, board.Append(new Block(atk, true)));
        return risk >= lp && Incoming(hits, board.Append(new Block(def))) < risk;
    }

    // Compare the proposed normal summon with legal sets before committing the summon.
    internal static DynamicCard SaferSet(IEnumerable<DynamicCard>? legal, DynamicCard normal,
        IEnumerable<DynamicCard> opponents, IEnumerable<DynamicCard> allies, int lp)
    {
        if (normal.ID <= 0 || lp <= 0 || normal.Level > 4) return default;
        var hits = NextHits(opponents).ToArray();
        var board = allies.Select(Ally).ToArray();
        int risk = Incoming(hits, board.Append(new Block(normal.Attack, true)));
        if (risk < lp) return default;
        return (legal ?? Array.Empty<DynamicCard>()).Where(c => c.ID > 0 && c.Level is > 0 and <= 4)
            .Select(c => (Card: c, Damage: Incoming(hits, board.Append(new Block(c.Defense)))))
            .Where(x => x.Damage < risk).OrderBy(x => x.Damage).ThenByDescending(x => x.Card.ID == normal.ID)
            .Select(x => x.Card).FirstOrDefault();
    }

    // Maximize visible damage. A failed attack never unlocks direct attacks.
    // Small boards explore attack order too. Bound larger boards by clearing with weak hits first.
    internal static int Incoming(IEnumerable<Threat> enemies, IEnumerable<Block> allies, bool stopOne = false)
    {
        var hits = new List<(int Atk, int Pierce)>();
        int removals = 0;
        foreach (var e in enemies)
        {
            if (!e.Disabled && e.Id == 59242457 && e.HasMaterial) removals++;
            if (e.Attack <= 0) continue;
            int pierce = !e.Disabled && e.Id == 55410871 ? 2 : 0;
            hits.Add((e.Attack, pierce));
            if (!e.Disabled && e.Id is 54701958 or 59242457 or 24550676) hits.Add((e.Attack, pierce));
        }
        if (hits.Count == 0) return 0;
        hits.Sort();
        if (stopOne) hits.RemoveAt(hits.Count - 1);
        var board = allies.Take(7).ToArray();
        if (board.Length == 0 || removals >= board.Length) return hits.Sum(h => h.Atk);
        var memo = new Dictionary<(int, int, int), int>();
        int Best(int remaining, int field, int remove)
        {
            if (remaining == 0) return 0;
            var key = (remaining, field, remove);
            if (memo.TryGetValue(key, out int value)) return value;
            if (remove > 0)
            {
                for (int j = 0; j < board.Length; j++)
                    if ((field & (1 << j)) != 0)
                        value = Math.Max(value, Best(remaining, field ^ (1 << j), remove - 1));
            }
            for (int i = 0; i < hits.Count && remove == 0; i++)
            {
                if ((remaining & (1 << i)) == 0) continue;
                int next = remaining ^ (1 << i);
                var h = hits[i];
                if (field == 0) return h.Atk + Best(next, 0, 0);
                value = Math.Max(value, Best(next, field, 0));
                for (int j = 0; j < board.Length; j++)
                {
                    if ((field & (1 << j)) == 0) continue;
                    var b = board[j];
                    int delta = h.Atk - Math.Max(0, b.Power);
                    if (delta < 0 || delta == 0 && !b.AttackPosition) continue;
                    int damage = delta * (b.AttackPosition ? 1 : h.Pierce);
                    value = Math.Max(value, damage + Best(next, b.Immune ? field : field ^ (1 << j), 0));
                }
                if (hits.Count > 5) break;
            }
            return memo[key] = value;
        }
        return Best((1 << hits.Count) - 1, (1 << board.Length) - 1, removals);
    }
}
