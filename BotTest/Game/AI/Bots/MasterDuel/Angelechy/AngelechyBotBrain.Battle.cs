using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    public sealed partial class AngelechyBotBrain
    {
        private DynamicCard _plannedAttackTarget;
        private bool _hasPlannedAttackTarget;

        public override async Task<BattleCmdResponse> OnBattleCmdAsync(DecisionContext<BattleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            var attackers = (state.AttackableCards ?? Array.Empty<DynamicCard>()).Where(card => !card.Attacked).ToList();
            var blockers = view.OppMonsters.ToList();

            if (attackers.Count == 0)
                return LeaveBattle(state, header, "no attacker left");

            int onBoard = attackers.Sum(card => card.Attack);
            if (blockers.Count == 0)
            {
                var direct = attackers.OrderByDescending(card => card.Attack).First();
                Log(header, onBoard >= view.OppLp ? "LETHAL" : "ATTACK", onBoard >= view.OppLp
                    ? $"Open field: {onBoard} damage on board vs {view.OppLp} LP, attacking with everything."
                    : $"Direct attack with {Name(direct.ID)} ({direct.Attack}).");
                _hasPlannedAttackTarget = false;
                return direct.DeclareAttack();
            }

            // Our Seneschal on their field: attacking it with an Angelechy negates the attack and takes it back.
            var seneschal = blockers.FirstOrDefault(card => card.IsFaceup() && card.IsCode(Seneschal));
            if (seneschal.ID > 0 && _matchup != Matchup.SkyStriker && !_used.Contains("SEN_STEAL"))
            {
                var angel = attackers.Where(card => IsPiece(card.ID)).OrderBy(card => card.Attack).FirstOrDefault();
                if (angel.ID > 0)
                {
                    _used.Add("SEN_STEAL");
                    _plannedAttackTarget = seneschal;
                    _hasPlannedAttackTarget = true;
                    Log(header, "ATTACK", $"{Name(angel.ID)} targets Seneschal: the attack is negated and Seneschal comes back to our field.");
                    return angel.DeclareAttack();
                }
            }

            if (Planning.BattleDamage.Lethal(attackers, blockers, view.OppLp, (a, b) => TradeScore(a, b, view)) is { } lethal)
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
                Log(header, "ATTACK", $"{Name(plan.Attacker.ID)} ({plan.Attacker.Attack}) attacks {Describe(plan.Target)} (score {plan.Score:0}).");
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
            if (masked.IsCode(Seneschal))
            {
                // Against Sky Striker it is a floodgate in their Main Monster Zone: leave it there.
                // Otherwise a bigger non-Angelechy attacker destroys it (it returns to our Extra Deck).
                if (_matchup == Matchup.SkyStriker || IsPiece(attacker.ID) || attacker.Attack <= 3000)
                    return 0;
                return 150 + (attacker.Attack - 3000) / 100.0;
            }
            if (LunalightRules.BattleIndestructible(masked.ID) && !target.IsDisabled())
                return 0; // Lunalight Cat Dancer / Utopic Future cannot be destroyed by battle
            int defense = masked.ID == 0 ? 2000 : target.IsAttack() ? target.Attack : target.Defense;
            if (attacker.Attack <= defense)
                return 0;
            if (masked.ID == 0 && attacker.Attack < 2500)
                return 0;
            double score = 100 + ThreatOf(masked, view) * 10 + (attacker.Attack - defense) / 100.0;
            if (target.IsAttack())
                score += 20;
            if (attacker.IsCode(Kusanagi))
                score += 15; // attacks every monster once, piercing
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
