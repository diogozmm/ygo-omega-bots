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
        private int _finishBodies;
        private bool _clearForLethal;

        // Use only bodies that can actually occupy an open zone. Prefer the smallest lethal group.
        internal (int Count, int Damage) WhiskerFinish(View v, int pending, int max = 3)
        {
            if (v.OppLp <= 0 || pending >= v.OppLp && v.OppMonsters.Count == 0 || Used(WhiskerBlitzclique, 0) || !v.InHand(WhiskerBlitzclique) ||
                LiveKarmael(v.OppMonsters, v.OppGrave.Count, _karmaelSpent) ||
                v.OppMonsters.Any(c => !c.IsFaceup() || DestroyScore(c, v, false) < 1 ||
                    Planning.ChainResolution.CanSwap(c))) return default;
            int boost = v.MySpells.Any(c => c.IsCode(HideoutCoulomb) && c.IsFaceup() && !c.IsDisabled()) ? 500 : 0;
            int damage = 0, count = 0;
            foreach (var body in v.Hand.Where(IsThunder).OrderByDescending(c => c.Attack).Take(Math.Min(max, v.FreeMonsterZones)))
            {
                damage += body.Attack + boost;
                if (++count >= v.OppMonsters.Count && pending + damage >= v.OppLp) return (count, damage);
            }
            return default;
        }

        internal int MainFinish(View v, IdleCmdData state, BotStateHeader header)
        {
            if (!GenesysRoutes || !state.CanBattlePhase || header.CurrentTurn <= 1 ||
                (DuelPhase)header.CurrentPhase != DuelPhase.Main1 ||
                !TryActivableFrom(state, WhiskerBlitzclique, CardLocation.Hand, 0, out _)) return 0;
            int pending = DirectDamage(v);
            return WhiskerFinish(v, pending).Count;
        }

        public override async Task<BattleCmdResponse> OnBattleCmdAsync(DecisionContext<BattleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            _clearForLethal = false;
            _finishBodies = 0;
            var attackers = (state.AttackableCards ?? Array.Empty<DynamicCard>()).Where(card => !card.Attacked).ToList();
            var blockers = view.OppMonsters.ToList();
            int pendingDamage = attackers.Sum(card => card.Attack);

            // Whisker from hand during battle: more attackers and fewer blockers. Use it when it creates lethal.
            var whisker = (state.ActivableCards ?? Array.Empty<DynamicCard>())
                .FirstOrDefault(card => card.IsCode(WhiskerBlitzclique) && (card.CurrentCoordinates.Location & (byte)CardLocation.Hand) != 0);
            int handEffect = BotActionUtilities.BattleEffectIndex(whisker, Key(WhiskerBlitzclique, 0));
            var lethalLine = Planning.BattleDamage.Lethal(attackers, blockers, view.OppLp, (a, b) => TradeScore(a, b, view));
            if (lethalLine == null && (blockers.Count > 0 || pendingDamage < view.OppLp) && handEffect >= 0 && !Used(WhiskerBlitzclique, 0) && view.FreeMonsterZones > 0)
            {
                var (count, newDamage) = WhiskerFinish(view, pendingDamage);
                if (count > 0)
                {
                    int cleared = blockers.Count;
                    _clearForLethal = true;
                    _finishBodies = count;
                    _pendingCard = WhiskerBlitzclique;
                    MarkUsed(WhiskerBlitzclique, 0);
                    _pending = Pending.WhiskerSummon;
                    Log(header, "LETHAL", $"Whisker in the Battle Phase: +{newDamage} damage, clears {cleared} blocker(s), {pendingDamage + newDamage} >= {view.OppLp} LP.");
                    return (BattleAction.Activate, (ushort)handEffect);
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
