using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique
{
    public sealed partial class BlitzcliqueBotBrain
    {
        public override async Task<BattleCmdResponse> OnBattleCmdAsync(DecisionContext<BattleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var attackers = (state.AttackableCards ?? Array.Empty<DynamicCard>()).Where(card => !card.Attacked).ToList();
            var blockers = view.OppMonsters.ToList();
            int pendingDamage = attackers.Sum(card => card.Attack);

            // Whisker from hand during battle: more attackers and fewer blockers. Use it when it creates lethal.
            var whisker = (state.ActivableCards ?? Array.Empty<DynamicCard>())
                .FirstOrDefault(card => card.IsCode(WhiskerBlitzclique) && (card.CurrentCoordinates.Location & (byte)CardLocation.Hand) != 0);
            var lethalLine = Planning.BattleDamage.Lethal(attackers, blockers, view.OppLp, (a, b) => TradeScore(a, b, view));
            if (lethalLine == null && (blockers.Count > 0 || pendingDamage < view.OppLp) && whisker.ID > 0 && !Used(WhiskerBlitzclique, 0) && view.FreeMonsterZones > 0)
            {
                int boost = view.OnMyField(HideoutCoulomb) ? 500 : 0;
                var bodies = view.Hand.Where(IsThunder).OrderByDescending(card => card.Attack).Take(Math.Min(3, view.FreeMonsterZones)).ToList();
                int newDamage = bodies.Sum(card => card.Attack + boost);
                int cleared = Math.Min(bodies.Count, blockers.Count(card => DestroyScore(card, view, false) > 0.1));
                bool whiskerLethal = blockers.Count - cleared <= 0 && pendingDamage + newDamage >= view.OppLp;
                if (whiskerLethal)
                {
                    MarkUsed(WhiskerBlitzclique, 0);
                    _pending = Pending.WhiskerSummon;
                    Log(header, "LETHAL", $"Whisker in the Battle Phase: +{newDamage} damage, clears {cleared} blocker(s), {pendingDamage + newDamage} >= {view.OppLp} LP.");
                    int index = whisker.GetActivationIndexForDescription(Key(WhiskerBlitzclique, 0));
                    return index >= 0 ? (BattleAction.Activate, (ushort)index) : whisker.BattleActivateFromIndex();
                }
            }

            if (attackers.Count == 0)
                return LeaveBattle(state, header, "no attacker left");

            // Lethal check on the current board.
            if (blockers.Count == 0)
            {
                var direct = attackers.OrderByDescending(card => card.Attack).First();
                if (pendingDamage >= view.OppLp)
                    Log(header, "LETHAL", $"Open field: {pendingDamage} damage on board vs {view.OppLp} LP, attacking with everything.");
                else
                    Log(header, "ATTACK", $"Direct attack with {Name(direct)} ({direct.Attack}).");
                _hasPlannedAttackTarget = false;
                return direct.DeclareAttack();
            }

            // Pick the best trade: destroy the highest threat we can beat, keep the strongest attacker for last.
            if (lethalLine is { } lethal)
            {
                _plannedAttackTarget = lethal.Target;
                _hasPlannedAttackTarget = true;
                Log(header, "LETHAL", $"Projected {lethal.Damage} vs {view.OppLp} LP: #{lethal.Attacker.ID} attacks #{lethal.Target.ID}.");
                return lethal.Attacker.DeclareAttack();
            }

            var plan = attackers
                .SelectMany(attacker => blockers.Select(target => new { Attacker = attacker, Target = target, Score = TradeScore(attacker, target, view) }))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();

            if (plan != null)
            {
                _plannedAttackTarget = plan.Target;
                _hasPlannedAttackTarget = true;
                Log(header, "ATTACK", $"{Name(plan.Attacker)} ({plan.Attacker.Attack}) attacks {Name(plan.Target)} (score {plan.Score:0}).");
                return plan.Attacker.DeclareAttack();
            }

            return LeaveBattle(state, header, "no favourable attack, keeping monsters back");
        }

        private BattleCmdResponse LeaveBattle(BattleCmdData state, BotStateHeader header, string reason)
        {
            _hasPlannedAttackTarget = false;
            Log(header, "PHASE", $"Leaving the Battle Phase: {reason}.");
            return state.CanMainPhaseTwo ? BattleAction.ToMainPhaseTwo : BattleAction.ToEndPhase;
        }

        private double TradeScore(DynamicCard attacker, DynamicCard target, View view)
        {
            var masked = Mask(target);
            int defense = masked.ID == 0 ? 2000 : target.IsAttack() ? target.Attack : target.Defense; // face-down: assume a mid-size body

            if (LunalightRules.BattleIndestructible(masked.ID) && !target.IsDisabled())
                return 0; // Lunalight Cat Dancer / Utopic Future cannot be destroyed by battle

            if (attacker.Attack <= defense)
                return 0;
            if (masked.ID == 0 && attacker.Attack < 2500)
                return 0; // do not run a small monster into an unknown face-down

            double score = 100 + ThreatOf(masked, view) * 10 + (attacker.Attack - defense) / 100.0;
            if (target.IsAttack())
                score += 20; // battle damage too
            return WhiteForestRules.AdjustAttack(score, attacker.Attack, defense, target.IsAttack(), view.MyLp, WhiteForestRules.ReflectsBattleDamage(view.OppMonsters));
        }

        private double AttackTargetValue(DynamicCard card, View view)
        {
            if (_hasPlannedAttackTarget && card.ID == _plannedAttackTarget.ID && card.CurrentCoordinates.Sequence == _plannedAttackTarget.CurrentCoordinates.Sequence)
                return 1000;
            return ThreatOf(Mask(card), view);
        }
    }
}
