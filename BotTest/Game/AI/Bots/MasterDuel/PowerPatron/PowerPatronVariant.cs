using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    /// <summary>
    /// The user's list (Omega export code in DeckManager). Copy counts are only used to know what can still
    /// be searched or summoned from the Deck: deck order is never read.
    /// </summary>
    public sealed record PowerPatronVariant
    {
        public string Name { get; private init; } = "";
        public string Format { get; private init; } = "";
        public string LogPrefix { get; private init; } = "";
        public IReadOnlyDictionary<int, int> MainDeck { get; internal init; } = new Dictionary<int, int>();
        public IReadOnlyDictionary<int, int> ExtraDeck { get; internal init; } = new Dictionary<int, int>();

        /// <summary>Choose routes against the interruptions the opponent likely holds (shared OpponentModel + RobustLineSelector).</summary>
        public bool RobustPlanning { get; private init; } = true;

        public static readonly PowerPatronVariant Advanced = new()
        {
            Name = "Power Patron Ars Magna Artmage",
            Format = "TCG Advanced (user list, 40 Main / 15 Extra / 15 Side)",
            MainDeck = new Dictionary<int, int>
            {
                [Graflare] = 1, [Finmel] = 1, [ArtmagePowerPatron] = 1,
                [Vidolium] = 2, [Nervedo] = 3, [Jupredo] = 1, [Junoldo] = 1,
                [MediusThePure] = 2, [TheorealizedMedius] = 1,
                [ArsFinite] = 1, [ArsDivision] = 1, [ArsCorruption] = 1,
                [MulcharmyFuwalos] = 3, [AshBlossom] = 3, [GhostOgre] = 3, [DrollAndLockBird] = 1,
                [Acropolis] = 1, [Vandalism] = 1, [Citrinitas] = 1, [PastLull] = 1, [Theorealize] = 1, [Terminus] = 1,
                [PendulumTreasure] = 3, [InfiniteImpermanence] = 3, [Philosophorum] = 1, [Impasto] = 1
            },
            ExtraDeck = new Dictionary<int, int>
            {
                [NonFinito] = 2, [ArtmageDiactorus] = 1, [Nerva] = 1, [Dragostapelia] = 1, [TitanicGalaxy] = 1,
                [DoomZBreakDiactorus] = 1, [Graflareio] = 1, [GustavRocket] = 1, [GustavMax] = 1, [Junora] = 1,
                [PurificationPowerPatron] = 1, [Mediclius] = 1, [BeyondThePendulum] = 1, [SpLittleKnight] = 1
            }
        };

        public static readonly HashSet<int> AllOwnCards = new(Advanced.MainDeck.Keys.Concat(Advanced.ExtraDeck.Keys).Append(AshBlossomAlt));
    }
}
