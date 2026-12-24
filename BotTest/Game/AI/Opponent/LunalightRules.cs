using OmegaBotWrapper;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Opponent
{
    /// <summary>
    /// Battle rules of the user's "Lunalight Meta" list shared by every bot (card texts read from the Omega DB,
    /// 2026-11-26). Only public cards are used; a negated monster gives no protection.
    /// </summary>
    public static class LunalightRules
    {
        public const int CatDancer = 51777272, PantherDancer = 97165977, UtopicFuture = 65305468, UtopicDracoFuture = 26973555;

        /// <summary>
        /// Our attack cannot destroy this monster: Lunalight Cat Dancer and both Utopic Futures ("cannot be destroyed by
        /// battle"). Panther Dancer is not one of them: its protection covers our monsters during their Main Phase 1.
        /// Utopic Future also stops the battle damage, so attacking it gains nothing.
        /// </summary>
        public static bool BattleIndestructible(DynamicCard card) =>
            card.ID > 0 && card.IsFaceup() && !card.IsDisabled() && card.IsCode(CatDancer, UtopicFuture, UtopicDracoFuture);

        /// <summary>Same check by id, for code that only has the id (face-up, not negated).</summary>
        public static bool BattleIndestructible(int cardId) => cardId is CatDancer or UtopicFuture or UtopicDracoFuture;
    }
}
