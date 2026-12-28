using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls.DmgCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    public sealed partial class DmgBotBrain
    {
        public override async Task<BattleCmdResponse> OnBattleCmdAsync(DecisionContext<BattleCmdData> context, CancellationToken ct = default)
        {
            var header = context.Header;
            var view = await BeginDecisionAsync(context, ct);
            var state = context.StateData;
            _intent = null;
            var attackers = (state.AttackableCards ?? Array.Empty<DynamicCard>()).Where(c => !c.Attacked).ToList();
            var blockers = view.OppMonsters.ToList();
            int onBoard = attackers.Sum(c => c.Attack);

            // Battle tricks for lethal: Dark Magic Expanded (+1000 to a DARK Spellcaster) or Kiwi (+300 per Magician Girl name to our Girls).
            if (blockers.Count == 0 && attackers.Count > 0 && onBoard < view.OppLp)
            {
                var activable = state.ActivableCards ?? Array.Empty<DynamicCard>();
                var expanded = activable.FirstOrDefault(c => c.IsCode(DarkMagicExpanded));
                int expandedIndex = BotActionUtilities.BattleEffectIndex(expanded);
                if (expandedIndex >= 0 && onBoard + 1000 >= view.OppLp && attackers.Any(c => c.HasAttribute(CardAttribute.Dark) && c.HasRace(CardRace.Spellcaster)))
                {
                    Log(header, "LETHAL", $"Dark Magic Expanded: {onBoard} + 1000 >= {view.OppLp} LP.");
                    _respondingWith = DarkMagicExpanded;
                    _intent = new PlanStep(StepKind.Expanded, DarkMagicExpanded, X: attackers.Where(c => c.HasAttribute(CardAttribute.Dark)).OrderByDescending(c => c.Attack).First().ID);
                    return (BattleAction.Activate, (ushort)expandedIndex);
                }
                var kiwi = activable.FirstOrDefault(c => c.IsCode(KiwiMagicianGirl) && IsInHand(c));
                int girls = attackers.Count(c => MagicianGirls.Contains(c.ID));
                int names = view.MyMonsters.Concat(view.MyGrave).Concat(view.OppGrave).Where(c => MagicianGirls.Contains(c.ID)).Select(c => c.ID).Append(KiwiMagicianGirl).Distinct().Count();
                int kiwiIndex = BotActionUtilities.BattleEffectIndex(kiwi);
                if (kiwiIndex >= 0 && girls > 0 && onBoard + girls * 300 * names >= view.OppLp)
                {
                    Log(header, "LETHAL", $"Kiwi: {girls} Magician Girl attacker(s) +{300 * names} each, {onBoard + girls * 300 * names} >= {view.OppLp} LP.");
                    _respondingWith = KiwiMagicianGirl;
                    return (BattleAction.Activate, (ushort)kiwiIndex);
                }
            }

            if (attackers.Count == 0)
                return LeaveBattle(state, header, "no attacker left");

            if (blockers.Count == 0)
            {
                // Ebon Illusion banishes on a Dark Magician attack: attack with DM first to use it.
                var direct = attackers.OrderByDescending(c => c.IsCode(DarkMagicianId) ? 1 : 0).ThenByDescending(c => c.Attack).First();
                Log(header, onBoard >= view.OppLp ? "LETHAL" : "ATTACK", onBoard >= view.OppLp ? $"Open field: {onBoard} damage vs {view.OppLp} LP." : $"Direct attack with {CardName(direct.ID)} ({direct.Attack}).");
                _hasPlannedAttackTarget = false;
                return direct.DeclareAttack();
            }

            var ebonLive = view.MyMonsters.Any(c => c.IsFaceup() && c.IsCode(EbonIllusionMagician)) && !_used.Contains("EBON2");
            var dm = attackers.FirstOrDefault(c => c.IsCode(DarkMagicianId));
            if (ebonLive && dm.ID > 0)
            {
                // The banish resolves at the attack declaration: aim the attack at what is left afterwards.
                _used.Add("EBON2");
                var target = blockers.Where(b => Mask(b).ID == 0 || dm.Attack > Power(b)).OrderByDescending(b => ThreatOf(Mask(b))).FirstOrDefault();
                _plannedAttackTarget = target;
                _hasPlannedAttackTarget = target.ID > 0 || target.Position != 0;
                Log(header, "ATTACK", "Dark Magician attacks first: Ebon Illusion banishes 1 of their cards on the declaration.");
                return dm.DeclareAttack();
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
                Log(header, "ATTACK", $"{CardName(plan.Attacker.ID)} ({plan.Attacker.Attack}) attacks {Describe(plan.Target)} (score {plan.Score:0}).");
                return plan.Attacker.DeclareAttack();
            }
            return LeaveBattle(state, header, "no favourable attack, keeping monsters back");
        }

        private static int Power(DynamicCard target) => target.IsFacedown() ? 1500 : target.IsAttack() ? target.Attack : target.Defense;

        private BattleCmdResponse LeaveBattle(BattleCmdData state, BotStateHeader header, string reason)
        {
            _hasPlannedAttackTarget = false;
            Log(header, "PHASE", $"Leaving the Battle Phase: {reason}.");
            return state.CanMainPhaseTwo ? BattleAction.ToMainPhaseTwo : BattleAction.ToEndPhase;
        }

        private double TradeScore(DynamicCard attacker, DynamicCard target, View view)
        {
            var masked = Mask(target);
            int defense = masked.ID == 0 ? 1500 : target.IsAttack() ? target.Attack : target.Defense;
            if (LunalightRules.BattleIndestructible(masked.ID) && !target.IsDisabled())
                return 0; // Lunalight Cat Dancer / Utopic Future cannot be destroyed by battle
            if (attacker.Attack <= defense)
                return 0;
            if (masked.ID == 0 && attacker.Attack < 2000)
                return 0; // do not run a small Girl into an unknown face-down
            double score = 100 + ThreatOf(masked) * 10 + (attacker.Attack - defense) / 100.0;
            if (target.IsAttack())
                score += 20;
            return WhiteForestRules.AdjustAttack(score, attacker.Attack, defense, target.IsAttack(), view.MyLp, WhiteForestRules.ReflectsBattleDamage(view.OppMonsters));
        }

        private double AttackTargetValue(DynamicCard card)
        {
            if (_hasPlannedAttackTarget && card.ID == _plannedAttackTarget.ID && card.CurrentCoordinates.Sequence == _plannedAttackTarget.CurrentCoordinates.Sequence)
                return 1000;
            return ThreatOf(Mask(card));
        }
    }
}
