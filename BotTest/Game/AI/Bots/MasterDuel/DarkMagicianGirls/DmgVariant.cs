using static BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls.DmgCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    /// <summary>
    /// The user's "Dark Magician Girls Genesys" list (ydke export, 2026-11-17): 40 Main / 9 Extra / 5 Side.
    /// Genesys (Omega banlist 100 "Genesys", cap 100, Link and Pendulum banned): exactly 100 points —
    /// Magicians' Souls 2 x 15, Kuriboh - Multiply! 1 x 10, Dark Magical Curtain 2 x 30; every other card is 0
    /// (the Side Deck adds nothing). Every Deck count used by the brain is read from here.
    /// </summary>
    public sealed record DmgVariant
    {
        public string Name { get; private init; } = "";
        public string Format { get; private init; } = "";
        public string LogPrefix { get; private init; } = "";
        public IReadOnlyDictionary<int, int> MainDeck { get; internal init; } = new Dictionary<int, int>();
        public IReadOnlyDictionary<int, int> ExtraDeck { get; internal init; } = new Dictionary<int, int>();
        public IReadOnlyDictionary<int, int> SideDeck { get; internal init; } = new Dictionary<int, int>();
        /// <summary>Genesys points per card id (Omega DB banlist 100, flagtype 11).</summary>
        public IReadOnlyDictionary<int, int> GenesysPoints { get; private init; } = new Dictionary<int, int>();
        public int GenesysCap { get; private init; }

        /// <summary>Pick the first step against the interruptions the opponent likely holds (RobustLineSelector).</summary>
        public bool RobustPlanning { get; private init; } = true;

        public static readonly DmgVariant Genesys = new()
        {
            Name = "Dark Magician Girls Genesys",
            Format = "Genesys (Omega banlist 'Genesys', 100 points)",
            LogPrefix = "genesys-",
            MainDeck = new Dictionary<int, int>
            {
                [MagiciansSouls] = 2, [DarkMagicianGirl] = 3, [DarkMagicianId] = 3, [PharaohsServant] = 2,
                [Magikuriboh] = 2, [KuribohMultiply] = 1, [KiwiMagicianGirl] = 2, [LemonMagicianGirl] = 2,
                [ChocolateMagicianGirl] = 2, [AppleMagicianGirl] = 2, [BerryMagicianGirl] = 2,
                [DarkBurningAttack] = 2, [DarkMagicalCurtain] = 2, [BondTeacherStudent] = 3, [DarkMagicExpanded] = 2,
                [DarkMagicalCircle] = 1, [MagicalizedFusion] = 1, [Polymerization] = 2, [GreaterPolymerization] = 1,
                [DarkMagicTalisman] = 2, [MagicianNavigation] = 1
            },
            ExtraDeck = new Dictionary<int, int>
            {
                [TheDarkMagicians] = 3, [QuintetMagician] = 3, [MagiMagiGal] = 1, [EbonIllusionMagician] = 2
            },
            SideDeck = new Dictionary<int, int>
            {
                [DarkMagicAttack] = 2, [DarkMagicExpanded] = 1, [MagicalizedFusion] = 2
            },
            GenesysPoints = new Dictionary<int, int>
            {
                [MagiciansSouls] = 15, [KuribohMultiply] = 10, [DarkMagicalCurtain] = 30
            },
            GenesysCap = 100
        };

        /// <summary>Points of Main + Extra + Side.</summary>
        public int TotalPoints => MainDeck.Concat(ExtraDeck).Concat(SideDeck).Sum(pair => pair.Value * GenesysPoints.GetValueOrDefault(pair.Key));
    }
}
