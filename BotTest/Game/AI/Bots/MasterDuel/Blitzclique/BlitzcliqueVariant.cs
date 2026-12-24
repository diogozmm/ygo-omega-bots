using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique
{
    /// <summary>
    /// One Blitzclique list. Every decision is shared; a variant only says which cards (and how many copies)
    /// the Main Deck runs, so "what can still be searched" is counted from the right list. Cards a list does not
    /// run never show up as legal actions, so their candidates simply never fire.
    /// </summary>
    public sealed record BlitzcliqueVariant
    {
        public string Name { get; private init; } = "";

        /// <summary>Banlist / room the list is built for (logged at duel start).</summary>
        public string Format { get; private init; } = "";

        /// <summary>Decision-log file prefix (duel-{prefix}yyyyMMdd...).</summary>
        public string LogPrefix { get; private init; } = "";

        public IReadOnlyDictionary<int, int> MainDeck { get; internal init; } = new Dictionary<int, int>();

        /// <summary>Order the scored actions against the interruptions the opponent likely holds (shared RobustScoring).</summary>
        public bool RobustPlanning { get; private init; } = true;

        public static readonly BlitzcliqueVariant Advanced = new()
        {
            Name = "Blitzclique",
            Format = "TCG Advanced (banlist TCG 19.10.2026)",
            MainDeck = new Dictionary<int, int>
            {
                [SurgeBlitzclique] = 3, [CrackleBlitzclique] = 3, [WhiskerBlitzclique] = 3, [EmiBlitzclique] = 1, [GrainBlitzclique] = 3,
                [AshBlossom] = 3, [GhostOgre] = 3, [DrollAndLockBird] = 1,
                [HideoutCoulomb] = 3, [Breakaway] = 3, [Steppleader] = 1, [PotOfExtravagance] = 3, [FoolishBurial] = 1,
                [InfiniteImpermanence] = 3, [DominusPurge] = 3, [Alternator] = 2, [ReturnStroke] = 1
            }
        };

        /// <summary>
        /// Genesys list (Omega banlist "Genesys", 100-point cap: exactly 100 with the Side Deck, 88 Main + Extra).
        /// Extra Deck is 3 Toxic Boxfish: Link Apple banishes one (never a Link, so Apple always discards + draws)
        /// and the banished Boxfish negates a face-up opponent card. Pot of Extravagance, Foolish Burial,
        /// Ash / Droll / Imperm / Purge are gone; Popperup is the discard outlet, Overvolt a second Spell starter,
        /// Lava Golem / Vortex Trooper / MST / Chalice the rest of the interaction.
        /// </summary>
        public static readonly BlitzcliqueVariant Genesys = new()
        {
            Name = "Blitzclique Genesys",
            Format = "Genesys (Omega banlist 'Genesys', 100 points)",
            LogPrefix = "genesys-",
            MainDeck = new Dictionary<int, int>
            {
                [EmiBlitzclique] = 2, [GrainBlitzclique] = 3, [CrackleBlitzclique] = 2, [SurgeBlitzclique] = 3, [WhiskerBlitzclique] = 2,
                [LinkApple] = 3, [VortexTrooper] = 1, [GhostOgre] = 2, [SkullMeister] = 2, [LavaGolem] = 3,
                [HideoutCoulomb] = 2, [Breakaway] = 3, [Steppleader] = 2, [Overvolt] = 1, [PerformapalPopperup] = 1,
                [MysticalSpaceTyphoon] = 3, [ForbiddenChalice] = 2, [Alternator] = 2, [ReturnStroke] = 1
            }
        };

        /// <summary>Every own card id either list runs (names in the log, alias resolution, own-effect checks).</summary>
        public static readonly HashSet<int> AllOwnCards = new(Advanced.MainDeck.Keys.Concat(Genesys.MainDeck.Keys).Append(ToxicBoxfish).Concat(Names.Keys));
    }
}
