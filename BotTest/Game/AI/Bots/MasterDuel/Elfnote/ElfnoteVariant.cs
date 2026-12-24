namespace BotTest.Game.AI.Bots.MasterDuel.Elfnote
{
    /// <summary>
    /// The user's Ars Magna Elfnote list (ydke export in DeckManager). Copy counts only say what can still be
    /// searched or summoned from the Deck: deck order is never read.
    /// </summary>
    public sealed record ElfnoteVariant
    {
        public string Name { get; private init; } = "";
        public string Format { get; private init; } = "";
        public IReadOnlyDictionary<int, int> MainDeck { get; internal init; } = new Dictionary<int, int>();
        public IReadOnlyDictionary<int, int> ExtraDeck { get; internal init; } = new Dictionary<int, int>();

        /// <summary>Choose the first play against the interruptions the opponent likely holds (OpponentModel + RobustLineSelector).</summary>
        public bool RobustPlanning { get; private init; } = true;

        public static readonly ElfnoteVariant Advanced = new()
        {
            Name = "Ars Magna Elfnote",
            Format = "TCG Advanced (banlist TCG 19.10.2026; Droll and Terminus at 1)",
            MainDeck = ElfnoteCardId.MainDeck,
            ExtraDeck = ElfnoteCardId.ExtraDeck
        };
    }
}
