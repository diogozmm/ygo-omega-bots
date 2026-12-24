namespace BotTest.Game.AI.Opponent
{
    /// <summary>How many copies of each interruption an opponent list runs (Main Deck only).</summary>
    public sealed record OpponentProfile(string Name, int DeckSize, IReadOnlyDictionary<int, int> Interruptions);

    /// <summary>
    /// Interruption counts of the opponent lists we practice against. The Exosister and Sky Striker entries were
    /// counted from the user's lists in Omega's deck backup
    /// (/Applications/YGO Omega/YGO Omega.app/Contents/Files/Backup/Decks_latest.csv, 2026-11-14; decode with
    /// <see cref="BotTest.Decks.DeckHash"/> and recount when the lists change). Lunalight was counted from the
    /// user's "Lunalight Meta" list (2026-11-15). Unknown decks use a
    /// generic competitive profile: about 10 interruptions in 40 cards.
    /// </summary>
    public static class OpponentProfiles
    {
        private const int Ash = 14558127, Impermanence = 10045474, Veiler = 97268402, GhostOgre = 59438930, Droll = 94145021,
            Fuwalos = 42141493, Purulia = 84192580, Nibiru = 27204311, SkullMeister = 67750322, DimensionShifter = 91800273, Chalice = 25789292,
            AshtrasDomain = 37839434, GhostBelle = 73642296, DDCrow = 24508238;

        public static readonly OpponentProfile Exosister = new("Exosisters (user list)", 40, new Dictionary<int, int>
        {
            [SkullMeister] = 2, [DimensionShifter] = 1, [Chalice] = 2, [Impermanence] = 1
        });

        /// <summary>
        /// User's Genesys Exosister list (Omega deck "Exosister Genesys"; in the backup of 2026-11-15 it is still named
        /// "Exosister Full", 40 Main): 3 Dimension Shifter, 3 Forbidden Chalice. Its other disruption (Book of Lunar
        /// Eclipse, Dragged Down into the Grave, Twin Twisters, Cosmic Cyclone, Dark Hole, Returnia) is not an
        /// <see cref="InterruptionKind"/> of our line. Brains of Genesys lists pick it through <see cref="ForGenesys"/>.
        /// </summary>
        public static readonly OpponentProfile ExosisterGenesys = new("Exosister Genesys (user list)", 40, new Dictionary<int, int>
        {
            [DimensionShifter] = 3, [Chalice] = 3
        });

        public static readonly OpponentProfile SkyStriker = new("Sky Striker (user list)", 40, new Dictionary<int, int>
        {
            [Ash] = 3, [Nibiru] = 2, [Droll] = 1, [Impermanence] = 3
        });

        /// <summary>User's "Lunalight Meta" list (Decks_latest.csv, counted 2026-11-15; 41 Main). The older "Lunalight" list runs 1 Ash / 1 Veiler / 2 Impermanence instead.</summary>
        public static readonly OpponentProfile Lunalight = new("Lunalight (user list 'Lunalight Meta')", 41, new Dictionary<int, int>
        {
            [Ash] = 3, [Fuwalos] = 3, [Purulia] = 3, [Droll] = 1
        });

        /// <summary>
        /// User's "Labrynth Meta" list (Labrynth + Ashtra, 40 Main / 15 Extra). It is not in the backup of 2026-11-17,
        /// so it was decoded from the Deck0 export code inside the Omega replay
        /// (Files/Replays/Client/26_11_18-14_04_50.bytes: raw deflate of a BSON document) on 2026-11-18.
        /// Its other disruption (Daruma Karma Cannon, Terrors of the Overroot, Black Goat Laughs, Big Welcome's
        /// bounce, Black Rose Dragon) is not an <see cref="InterruptionKind"/> of our line.
        /// </summary>
        public static readonly OpponentProfile Labrynth = new("Labrynth (user list 'Labrynth Meta')", 40, new Dictionary<int, int>
        {
            [Ash] = 3, [Impermanence] = 3, [AshtrasDomain] = 1
        });

        /// <summary>
        /// User's "Labrynth Genesys" list (Omega export Files/Exports/Decks-134395079623831030.csv, counted 2026-11-18;
        /// 40 Main / 15 Extra): no Ash or Impermanence, 2 Skull Meister, 1 Ghost Ogre, 2 Ashtra's Domain. Its other
        /// disruption (Dogmatika Punishment, Daruma Karma Cannon, Terrors of the Overroot, Black Goat Laughs) is not an
        /// <see cref="InterruptionKind"/> of our line.
        /// </summary>
        public static readonly OpponentProfile LabrynthGenesys = new("Labrynth Genesys (user list)", 40, new Dictionary<int, int>
        {
            [SkullMeister] = 2, [GhostOgre] = 1, [AshtrasDomain] = 2
        });

        /// <summary>
        /// User's "Lunalight Genesys" list (Omega export Files/Exports/Decks-134395079623831030.csv, counted 2026-11-18;
        /// 40 Main): no Ash, 2 Ghost Ogre, 2 Ghost Belle, 2 D.D. Crow. Its other disruption (Silver Hound, Mystical Space
        /// Typhoon, Dark Hole) is not an <see cref="InterruptionKind"/> of our line.
        /// </summary>
        public static readonly OpponentProfile LunalightGenesys = new("Lunalight Genesys (user list)", 40, new Dictionary<int, int>
        {
            [GhostOgre] = 2, [GhostBelle] = 2, [DDCrow] = 2
        });

        /// <summary>
        /// User's "WF Azamina Genesys" list (read from Omega's Files/Player.data, DeckList, 2026-11-24; 40 Main / 15 Extra):
        /// no Ash, 3 Skull Meister, 3 D.D. Crow, 3 Forbidden Chalice. Its other disruption (Scourge, Beware, Aphes, Woes,
        /// Book of Eclipse, Morrian, the Synchros / Fusions) is not an <see cref="InterruptionKind"/> of our line.
        /// </summary>
        public static readonly OpponentProfile WhiteForestGenesys = new("WF Azamina Genesys (user list)", 40, new Dictionary<int, int>
        {
            [SkullMeister] = 3, [DDCrow] = 3, [Chalice] = 3
        });

        public static readonly OpponentProfile Generic = new("generic competitive deck", 40, new Dictionary<int, int>
        {
            [Ash] = 3, [Impermanence] = 2, [Veiler] = 1, [GhostOgre] = 1, [Droll] = 1, [Fuwalos] = 1, [Nibiru] = 1
        });

        public static OpponentProfile For(Matchup matchup) => matchup switch
        {
            Matchup.Exosister => Exosister,
            Matchup.SkyStriker => SkyStriker,
            Matchup.Lunalight => Lunalight,
            Matchup.Labrynth => Labrynth,
            Matchup.WhiteForest => WhiteForestGenesys, // the user's only White Forest list
            _ => Generic
        };

        /// <summary>Profiles of the user's Genesys lists (falls back to <see cref="For"/>).</summary>
        public static OpponentProfile ForGenesys(Matchup matchup) => matchup switch
        {
            Matchup.Exosister => ExosisterGenesys,
            Matchup.Labrynth => LabrynthGenesys,
            Matchup.Lunalight => LunalightGenesys,
            _ => For(matchup)
        };
    }
}
