using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Opponent
{
    /// <summary>
    /// White Forest / Azamina rules shared by every bot (card texts read from the Omega DB, 2026-11-24). Only public
    /// cards are used; a negated monster gives no protection.
    /// </summary>
    public static class WhiteForestRules
    {
        public const int Rciela = 77313225, WhiteWitch = 60145298, SaintAzamina = 85065943, Azamina = 17749468;

        /// <summary>"Diabell" monsters (Diabellstar, Vengeance, the two Diabellze, Diabell Queen).</summary>
        private static readonly HashSet<int> DiabellMonsters = new() { 72270339, 23151193, WhiteWitch, 53765052, 14307929 };

        /// <summary>"If this card is sent to the GY to activate a monster effect: You can Set this card."</summary>
        private static readonly HashSet<int> SetsItselfAsCost = new() { 99289828, 3496543, 93723936, 35778533, 62995268, 39491690 };

        private static bool Active(DynamicCard card, int id) => card.IsFaceup() && card.IsCode(id) && !card.IsDisabled();

        /// <summary>Our effects cannot destroy this monster because of what they control now (Azamina, Rciela, White Witch).</summary>
        public static bool IndestructibleByEffects(DynamicCard card, IEnumerable<DynamicCard> oppMonsters)
        {
            if (card.ID <= 0 || !card.IsFaceup() || ((CardLocation)card.CurrentCoordinates.Location & CardLocation.MonsterZone) == 0)
                return false;
            if (Active(card, Azamina))
                return true;
            var field = oppMonsters.Where(c => c.IsFaceup()).ToList();
            if (card.HasType(CardType.Synchro) && (card.HasRace(CardRace.Spellcaster) || (card.Race & IllusionRace) != 0) && field.Any(c => Active(c, Rciela)))
                return true;
            return field.Any(c => Active(c, WhiteWitch)) && field.Count(c => DiabellMonsters.Contains(c.ID)) >= 2;
        }

        private const int IllusionRace = 0x2000000;

        /// <summary>Saint Azamina: battle damage they would take is dealt to us instead.</summary>
        public static bool ReflectsBattleDamage(IEnumerable<DynamicCard> oppMonsters) => oppMonsters.Any(c => Active(c, SaintAzamina));

        /// <summary>
        /// Score of an attack once Saint Azamina is considered: an attack whose reflected damage costs half of our LP or
        /// more is never worth it; a smaller one pays 5 points per 100 LP.
        /// </summary>
        public static double AdjustAttack(double score, int attack, int defense, bool targetInAttack, int myLp, bool reflects)
        {
            if (!reflects || !targetInAttack || score <= 0)
                return score;
            int damage = Math.Max(0, attack - defense);
            return damage * 2 >= myLp ? 0 : score - 20 - damage / 20.0;
        }

        /// <summary>Matchup adjustment of an activation's threat.</summary>
        public static double AdjustThreat(double threat, ThreatRole role, DynamicCard activator, IEnumerable<DynamicCard> oppMonsters, List<string> reasons)
        {
            bool inGrave = ((CardLocation)activator.CurrentCoordinates.Location & CardLocation.Grave) != 0;
            if (inGrave && SetsItselfAsCost.Contains(activator.ID))
            {
                if (activator.HasStatus(Status.Chaining))
                {
                    reasons.Add("only Sets itself from the GY");
                    return 2;
                }
                // Not on the chain itself: it was sent as the cost of a monster effect (Elzette, Astellar, Rucia, Rciela).
                reasons.Add("cost of a White Forest monster effect");
                return Math.Max(threat, 6.5);
            }

            bool payoff = oppMonsters.Any(c => c.IsFaceup() && (c.HasType(CardType.Synchro) || c.HasType(CardType.Fusion)));
            if (!payoff && role is (ThreatRole.EngineAccess or ThreatRole.Enabler))
            {
                reasons.Add("White Forest engine before their first Synchro / Fusion");
                return threat + 1.5;
            }
            if (payoff && role == ThreatRole.Extender)
            {
                reasons.Add("only extends an established board");
                return threat - 1;
            }
            return threat;
        }
    }
}
