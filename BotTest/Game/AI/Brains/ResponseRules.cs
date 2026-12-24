namespace BotTest.Game.AI.Brains
{
    /// <summary>
    /// Rules shared by the deck brains when deciding whether an interruption answers an opponent activation.
    /// They came from live duels (Blitzclique vs Labrynth, 2026-11-18) and apply to every scoring brain.
    /// </summary>
    public static class ResponseRules
    {
        /// <summary>
        /// "Their board is close to lethal" raises the threat only on their turn: our answers last one turn, and on our
        /// turn their attackers cannot attack (seen live: the bonus fired in our Draw Phase and Imperm was spent on a
        /// monster they bounced right after).
        /// </summary>
        public static bool LethalBonusApplies(bool opponentTurn, double opponentAttack, double myLp) => opponentTurn && opponentAttack + 2500 >= myLp;

        /// <summary>
        /// Omega offers Ash only when the activation adds, summons or sends from the Deck, so an activation we cannot
        /// identify that Ash can answer is at least engine access (seen live: both Ash held through Labrynth's
        /// turn-1 searches as "activation not visible").
        /// </summary>
        public static double DeckAccessFloor(double threat, bool activatorKnown, bool ashOffered) =>
            !activatorKnown && ashOffered ? Math.Max(threat, 6.5) : threat;
    }
}
