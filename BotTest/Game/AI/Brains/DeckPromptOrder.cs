using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Brains
{
    /// <summary>
    /// Repairs the labels of a "pick from the Deck" prompt. Seen live (6 of 6 Dark Magical Curtain searches of 2026-11-20,
    /// checked against the Omega replays): when an effect asks for a second Deck card, Omega lists the cards of an earlier
    /// prompt instead of the legal ones, but the answer's index still refers to the legal list. That list is sorted Traps,
    /// Spells, Monsters, then by descending id (Traps before Spells is inferred; the rest was observed).
    /// </summary>
    public static class DeckPromptOrder
    {
        /// <summary>Spell/Trap ids in the order of Omega's legal list.</summary>
        public static List<int> Sort(IEnumerable<int> spellTraps, Func<int, bool> isTrap) =>
            spellTraps.OrderByDescending(id => isTrap(id) ? 1 : 0).ThenByDescending(id => id).ToList();

        /// <summary>
        /// The prompt with corrected ids and types, or null to keep it: every label is legal, a card is not in the Deck,
        /// or the number of options is not the number of legal cards (then the order cannot be trusted).
        /// </summary>
        /// <param name="legal">Every legal copy left in the Deck (one entry per copy).</param>
        public static DynamicCard[]? Repair(DynamicCard[] offered, IReadOnlyCollection<int> legal, Func<int, bool> isTrap)
        {
            if (offered.Length == 0 || offered.Length != legal.Count ||
                offered.Any(c => ((CardLocation)c.CurrentCoordinates.Location & CardLocation.Deck) == 0) ||
                offered.Select(c => c.ID).Order().SequenceEqual(legal.Order()))
                return null;
            var order = Sort(legal, isTrap);
            var repaired = (DynamicCard[])offered.Clone();
            for (int i = 0; i < repaired.Length; i++)
            {
                repaired[i].ID = order[i];
                repaired[i].Alias = 0;
                repaired[i].Type = (int)(isTrap(order[i]) ? CardType.Trap : CardType.Spell);
            }
            return repaired;
        }
    }
}
