using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Planning;

// Simulate the board after turning a card, then commit just one offered action.
// Omega may open a chain on a Flip Summon, invalidating every following step.
internal sealed class PositionPlanner
{
    private readonly HashSet<(int Zone, int Id)> attempted = new();
    private int turn = -1;
    internal void Reset() { turn = -1; attempted.Clear(); }

    internal IdleCmdResponse? Choose(BotStateHeader header, IdleCmdData state,
        IReadOnlyList<DynamicCard> allies, IReadOnlyList<DynamicCard> enemies, int lp, int enemyLp,
        Func<DynamicCard, DynamicCard, double> trade, Func<DynamicCard, DynamicCard[], bool> material,
        Action<string> log, bool finishing = false, Func<DynamicCard, bool>? guard = null,
        Func<DynamicCard, double>? flipEffectGain = null)
    {
        if (turn != header.CurrentTurn) { attempted.Clear(); turn = header.CurrentTurn; }
        var offers = state.ReposableCards ?? Array.Empty<DynamicCard>();
        if (offers.Length == 0) return null;
        bool battle = header.CurrentTurn > 1 && (DuelPhase)header.CurrentPhase == DuelPhase.Main1 && state.CanBattlePhase;
        var choices = new List<(DynamicCard Offer, DynamicCard Next, int Slot)>();
        foreach (var c in offers)
        {
            var zone = c.CurrentCoordinates;
            int slot = allies.ToList().FindIndex(a => a.CurrentCoordinates.Equals(zone) &&
                (a.ID == c.ID || a.IsCode(c.ID)) && a.Position == c.Position);
            if (!BotActionUtilities.ValidRepos(c, offers) || slot < 0 || c.Attacked ||
                attempted.Contains((zone.Sequence, c.ID)) || c.HasType(CardType.Link) ||
                c.HasStatus(Status.Forbidden | Status.LeaveConfirmed | Status.DestroyConfirmed | Status.Summoning))
            {
                log($"Skip {c.ID} zone {zone.Sequence}: invalid, stale or already attempted.");
                continue;
            }
            var next = allies[slot];
            next.Position = (byte)(c.IsAttack() ? CardPosition.FaceUpDefence : CardPosition.FaceUpAttack);
            if (c.IsFacedown()) next.Attack = Math.Max(c.BaseAttack, Math.Max(c.Attack, next.Attack));
            choices.Add((c, next, slot));
        }
        int before = DefensiveSimulator.NextTurn(enemies, allies);
        var offense = choices.Where(x => !x.Offer.IsAttack() && x.Next.Attack > 0).OrderByDescending(x => x.Next.Attack).ToList();
        var projected = allies.ToArray();
        int lethal = 0;
        if (battle)
            foreach (var x in offense)
            {
                projected[x.Slot] = x.Next;
                lethal = BattleDamage.MainPhaseLethal(header, state, projected, enemies, enemyLp, trade);
                if (lethal > 0) break;
            }

        DynamicCard selected = default;
        double best = 0;
        foreach (var (card, next, slot) in choices)
        {
            var board = allies.ToArray();
            board[slot] = next;
            int after = DefensiveSimulator.NextTurn(enemies, board);
            double score = 0;
            string reason = "keep position";
            if (!card.IsAttack())
            {
                bool safe = lp <= 0 || after < lp || after < before;
                if (lethal > 0 && projected[slot].IsAttack())
                    (score, reason) = (100000 + next.Attack, $"projected lethal {lethal} vs {enemyLp}");
                else if (safe && card.IsFacedown() && material(next, board))
                    (score, reason) = (20000, "unlock Extra Deck material, recheck after flip");
                else if (safe && card.IsFacedown() && flipEffectGain?.Invoke(next) is double gain && gain > 0)
                    (score, reason) = (15000 + Math.Min(gain, 1000), $"unlock a useful monster effect, gain {gain:0.0}");
                else if (finishing && battle && safe && next.Attack > 0 &&
                    (enemies.Count == 0 || enemies.Any(e => e.IsFaceup() && e.ID > 0 &&
                        next.Attack > (e.IsAttack() ? e.Attack : e.Defense) && trade(next, e) > 0)))
                    (score, reason) = (10000 + next.Attack, $"profitable attack with {next.Attack} ATK");
                else if (!safe) reason = "exposes lethal damage";
            }
            else if (finishing && card.IsFaceup() && (!battle || !enemies.Any(e =>
                e.IsFaceup() && card.Attack > (e.IsAttack() ? e.Attack : e.Defense) && trade(card, e) > 0)) &&
                (!battle || enemies.Count > 0 || card.Attack == 0))
            {
                if (after < before && (before >= lp || before - after >= 500 || card.Defense > card.Attack))
                    (score, reason) = (before - after + (before >= lp ? 30000 : 0), $"incoming damage {before} -> {after}");
                else if (!battle && (card.Attack == 0 || guard?.Invoke(card) == true) && after <= before)
                    (score, reason) = (1, "protect utility monster");
            }
            log($"ID {card.ID} zone {card.CurrentCoordinates.Sequence}, index {card.ActionIndex[(int)MainAction.Repos]}: {reason}.");
            if (score > best) { best = score; selected = card; }
        }
        if (best <= 0) return null;
        attempted.Add((selected.CurrentCoordinates.Sequence, selected.ID));
        log($"{selected.ID}: {(selected.IsFacedown() ? "Flip Summon" : selected.IsAttack() ? "defense" : "attack")}.");
        return selected.Reposition();
    }

    // A possible material pair is a planning hint, never permission to issue a summon.
    internal static bool Pair(DynamicCard card, DynamicCard[] board, IEnumerable<DynamicCard> extra) =>
        board.Any(other => !other.CurrentCoordinates.Equals(card.CurrentCoordinates) && other.IsFaceup() &&
            extra.Any(boss => boss.IsFacedown() && card.Level > 0 && other.Level > 0 &&
                (boss.HasType(CardType.Synchro) && card.HasType(CardType.Tuner) != other.HasType(CardType.Tuner) &&
                 card.Level + other.Level == boss.Level ||
                 boss.HasType(CardType.Xyz) && card.Level == other.Level && card.Level == boss.Rank)));
}
