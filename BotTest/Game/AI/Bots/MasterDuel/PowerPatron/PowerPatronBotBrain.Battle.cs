using BotTest.Game.AI.Opponent;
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
        public override async Task<BattleCmdResponse> OnBattleCmdAsync(DecisionContext<BattleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var attackers = (state.AttackableCards ?? Array.Empty<DynamicCard>()).Where(c => !c.Attacked).ToList();
            var blockers = view.OppMonsters.ToList();
            int pending = attackers.Sum(c => c.Attack);

            if (attackers.Count == 0)
                return LeaveBattle(state, header, "no attacker left");

            if (blockers.Count == 0)
            {
                var direct = attackers.OrderByDescending(c => c.Attack).First();
                Log(header, pending >= view.OppLp ? "LETHAL" : "ATTACK", pending >= view.OppLp
                    ? $"Open field: {pending} damage vs {view.OppLp} LP, attacking with everything."
                    : $"Direct attack with {Name(direct)} ({direct.Attack}).");
                _hasPlannedAttackTarget = false;
                return direct.DeclareAttack();
            }

            if (Planning.BattleDamage.Lethal(attackers, blockers, view.OppLp, (a, b) => TradeScore(a, b, view)) is { } lethal)
            {
                _plannedAttackTarget = lethal.Target;
                _hasPlannedAttackTarget = true;
                Log(header, "LETHAL", $"Projected {lethal.Damage} vs {view.OppLp} LP: #{lethal.Attacker.ID} attacks #{lethal.Target.ID}.");
                return lethal.Attacker.DeclareAttack();
            }

            var plan = attackers
                .SelectMany(a => blockers.Select(t => new { Attacker = a, Target = t, Score = TradeScore(a, t, view) }))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();
            if (plan != null)
            {
                _plannedAttackTarget = plan.Target;
                _hasPlannedAttackTarget = true;
                Log(header, "ATTACK", $"{Name(plan.Attacker)} ({plan.Attacker.Attack}) attacks {Describe(plan.Target)} (score {plan.Score:0}).");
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
            int defense = masked.ID == 0 ? 2000 : target.IsAttack() ? target.Attack : target.Defense;
            if (LunalightRules.BattleIndestructible(masked.ID) && !target.IsDisabled())
                return 0; // Lunalight Cat Dancer / Utopic Future: not destroyed by battle
            // Graflare survives its first battle each turn.
            bool survives = attacker.IsCode(Graflare);
            if (attacker.Attack <= defense && !(survives && attacker.Attack == defense))
                return 0;
            if (masked.ID == 0 && attacker.Attack < 2500)
                return 0;
            double score = 100 + ThreatOf(masked, view) * 10 + (attacker.Attack - defense) / 100.0;
            if (target.IsAttack())
                score += 20;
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
